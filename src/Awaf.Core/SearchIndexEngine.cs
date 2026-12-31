using System.Buffers;
using System.Text;

namespace Awaf.Core;

/// <summary>
/// In-memory matching over compact columnar <see cref="FilenameIndex"/> snapshots (mapped typed columns + distinct
/// UTF-8 name pool), plus optional small overlay upserts. Results are the globally best <c>maxResults</c> matches.
/// </summary>
internal static class SearchIndexEngine
{
    const int CancellationCheckMask = 0x3FF;
    const int HiddenFlags = 2 | 4 | 16;
    const int NameChunkSize = 32768;
    const int EntryChunkSize = 32768;

    // Tunable thresholds exposed to tests; production defaults favor parallel scans for large indexes.
    internal static int ParallelNameThreshold = 131072;
    internal static int ParallelEntryThreshold = 500000;

    readonly struct BaseCandidate
    {
        public readonly int Index;
        public readonly int Score;

        public BaseCandidate(int index, int score)
        {
            Index = index;
            Score = score;
        }
    }

    sealed class BestFirstComparer : IComparer<SearchHit>
    {
        public static readonly BestFirstComparer Instance = new();

        public int Compare(SearchHit? x, SearchHit? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return 1;
            if (y is null) return -1;
            int c = x.Score.CompareTo(y.Score);
            if (c != 0) return c;
            c = Depth(x.RelativeFolder).CompareTo(Depth(y.RelativeFolder));
            if (c != 0) return c;
            c = NaturalStringComparer.Instance.Compare(x.Entry.Name, y.Entry.Name);
            if (c != 0) return c;
            c = string.Compare(x.RelativeFolder, y.RelativeFolder, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
            c = string.Compare(x.Entry.Name, y.Entry.Name, StringComparison.Ordinal);
            if (c != 0) return c;
            c = x.Entry.Size.CompareTo(y.Entry.Size);
            if (c != 0) return c;
            c = x.Entry.Modified.Ticks.CompareTo(y.Entry.Modified.Ticks);
            if (c != 0) return c;
            c = x.Entry.Created.Ticks.CompareTo(y.Entry.Created.Ticks);
            if (c != 0) return c;
            return ((int)x.Entry.Kind).CompareTo((int)y.Entry.Kind);
        }

        static int Depth(string relativeFolder)
        {
            if (relativeFolder.Length == 0) return 0;
            int depth = 1;
            for (int i = 0; i < relativeFolder.Length; i++)
                if (relativeFolder[i] == Path.DirectorySeparatorChar) depth++;
            return depth;
        }
    }

    sealed class WorstFirstComparer : IComparer<SearchHit>
    {
        public static readonly WorstFirstComparer Instance = new();
        public int Compare(SearchHit? x, SearchHit? y) => -BestFirstComparer.Instance.Compare(x, y);
    }

    sealed class BaseCandidateComparer : IComparer<BaseCandidate>
    {
        readonly IndexEntryView _view;

        public BaseCandidateComparer(in IndexEntryView view) => _view = view;

        public int Compare(BaseCandidate x, BaseCandidate y)
        {
            if (x.Index == y.Index) return 0;
            int c = x.Score.CompareTo(y.Score);
            if (c != 0) return c;

            uint folderXId = _view.FolderId(x.Index);
            uint folderYId = _view.FolderId(y.Index);
            ReadOnlySpan<byte> folderXUtf8 = _view.FolderUtf8(folderXId);
            ReadOnlySpan<byte> folderYUtf8 = _view.FolderUtf8(folderYId);
            c = FolderDepthUtf8(folderXUtf8).CompareTo(FolderDepthUtf8(folderYUtf8));
            if (c != 0) return c;

            uint nameXRef = _view.NameRef(x.Index);
            uint nameYRef = _view.NameRef(y.Index);
            ReadOnlySpan<byte> nameXUtf8 = _view.NameUtf8(nameXRef);
            ReadOnlySpan<byte> nameYUtf8 = _view.NameUtf8(nameYRef);
            if (!TryCompareNaturalUtf8(nameXUtf8, nameYUtf8, out c))
                c = CompareNaturalFallback(_view, nameXRef, nameYRef);
            if (c != 0) return c;

            if (!TryCompareOrdinalIgnoreCaseUtf8(folderXUtf8, folderYUtf8, out c))
                c = CompareFolderFallback(_view, folderXId, folderYId);
            if (c != 0) return c;
            if (!TryCompareOrdinalUtf8(nameXUtf8, nameYUtf8, out c))
                c = CompareNameOrdinalFallback(_view, nameXRef, nameYRef);
            if (c != 0) return c;
            c = _view.Size(x.Index).CompareTo(_view.Size(y.Index));
            if (c != 0) return c;
            c = _view.ModifiedTicks(x.Index).CompareTo(_view.ModifiedTicks(y.Index));
            if (c != 0) return c;
            c = _view.CreatedTicks(x.Index).CompareTo(_view.CreatedTicks(y.Index));
            if (c != 0) return c;
            return ((int)_view.Kind(x.Index)).CompareTo((int)_view.Kind(y.Index));
        }
    }

    readonly struct BaseScanner : ITopKScanner<BaseCandidate>
    {
        readonly FilenameIndex _index;
        readonly IndexEntryView _view;
        readonly sbyte[]? _nameScores;
        readonly CompiledSearchFilter _filter;
        readonly FilenameIndexOverlay? _overlay;
        readonly bool _hasTerms;
        readonly bool _includeHidden;
        readonly bool _hasFilters;

        public BaseScanner(
            FilenameIndex index,
            in IndexEntryView view,
            sbyte[]? nameScores,
            in CompiledSearchFilter filter,
            bool hasTerms,
            bool includeHidden,
            bool hasFilters,
            FilenameIndexOverlay? overlay)
        {
            _index = index;
            _view = view;
            _nameScores = nameScores;
            _filter = filter;
            _hasTerms = hasTerms;
            _includeHidden = includeHidden;
            _hasFilters = hasFilters;
            _overlay = overlay;
        }

        public bool TryGet(int i, out BaseCandidate candidate)
        {
            candidate = default;
            int score = 0;
            if (_hasTerms)
            {
                int mapped = _nameScores![_view.NameRef(i)];
                if (mapped < 0) return false;
                score = mapped;
            }
            if (!_includeHidden && (_view.Flags(i) & HiddenFlags) != 0) return false;
            if (_hasFilters && !_filter.Matches(_index.GetEntry(i))) return false;
            if (_overlay is not null && OverridesBase(i)) return false;
            candidate = new BaseCandidate(i, score);
            return true;
        }

        bool OverridesBase(int i)
        {
            string name = _view.GetNameString(_view.NameRef(i));
            string folder = _view.GetFolderString(_view.FolderId(i));
            return _overlay!.OverridesBase(folder, name);
        }
    }

    public static SearchOutcome Search(
        FilenameIndex index,
        SearchQuery query,
        bool includeHidden,
        int maxResults,
        TimeSpan elapsed,
        CancellationToken ct,
        FilenameIndexOverlay? overlay = null)
    {
        ct.ThrowIfCancellationRequested();
        if (query.IsEmpty)
            return new SearchOutcome(index.Root, query.Raw, [], index.DirectoriesScanned, false, elapsed, null, FromIndex: true);

        IndexEntryView view = index.View;
        string root = index.Root;
        bool truncated = index.Truncated;
        int termCount = query.Terms.Count;
        bool hasFilters = query.HasFilters;
        CompiledSearchFilter filter = hasFilters ? CompiledSearchFilter.Compile(query) : default;

        int limit = maxResults > 0 ? maxResults : 1;
        bool legacyZeroLimit = maxResults <= 0;
        bool hasOverlay = overlay is { IsEmpty: false };
        int count = view.EntryCount;

        sbyte[]? nameScores = null;
        int matchedNames = 0;
        int matchedNameCount = 0;
        BaseCandidate[] baseCandidates;
        long matched;

        try
        {
            if (termCount > 0)
            {
                int distinctCount = view.DistinctNameCount;
                if (distinctCount > 0)
                {
                    string[] terms = new string[termCount];
                    ulong queryMask = 0;
                    for (int t = 0; t < termCount; t++)
                    {
                        string term = query.Terms[t];
                        terms[t] = term;
                        queryMask |= NameMask.ComputeQuery(term.AsSpan());
                    }
                    nameScores = ArrayPool<sbyte>.Shared.Rent(distinctCount);
                    Array.Fill(nameScores, (sbyte)-1, 0, distinctCount);

                    if (distinctCount >= ParallelNameThreshold)
                    {
                        ParallelRanges.ForEachChunk(distinctCount, NameChunkSize, (start, end) =>
                        {
                            int localMatches = 0;
                            for (int r = start; r < end; r++)
                            {
                                if ((r & CancellationCheckMask) == 0) ct.ThrowIfCancellationRequested();
                                int score = ScoreNameRef(in view, (uint)r, queryMask, termCount, terms);
                                if (score < 0) continue;
                                nameScores[r] = (sbyte)score;
                                localMatches++;
                            }
                            if (localMatches > 0) Interlocked.Add(ref matchedNameCount, localMatches);
                        }, ct);
                        matchedNames = matchedNameCount > 0 ? 1 : 0;
                    }
                    else
                    {
                        int localMatches = 0;
                        for (int r = 0; r < distinctCount; r++)
                        {
                            if ((r & CancellationCheckMask) == 0) ct.ThrowIfCancellationRequested();
                            int score = ScoreNameRef(in view, (uint)r, queryMask, termCount, terms);
                            if (score < 0) continue;
                            nameScores[r] = (sbyte)score;
                            localMatches++;
                        }
                        matchedNameCount = localMatches;
                        matchedNames = localMatches > 0 ? 1 : 0;
                    }
                }
            }

            if (legacyZeroLimit)
            {
                var scanner = new BaseScanner(index, view, nameScores, filter, termCount > 0, includeHidden, hasFilters, overlay);
                bool found = false;
                BaseCandidate first = default;
                if (termCount == 0 || matchedNames != 0)
                {
                    for (int i = 0; i < count; i++)
                    {
                        if ((i & CancellationCheckMask) == 0) ct.ThrowIfCancellationRequested();
                        if (scanner.TryGet(i, out BaseCandidate candidate))
                        {
                            first = candidate;
                            found = true;
                            break;
                        }
                    }
                }
                else
                {
                    ct.ThrowIfCancellationRequested();
                }
                baseCandidates = found ? [first] : [];
                matched = found ? 1 : 0;
            }
            else if (termCount > 0 && matchedNames == 0)
            {
                ct.ThrowIfCancellationRequested();
                baseCandidates = [];
                matched = 0;
            }
            else if (count <= 0)
            {
                ct.ThrowIfCancellationRequested();
                baseCandidates = [];
                matched = 0;
            }
            else
            {
                var scanner = new BaseScanner(index, view, nameScores, filter, termCount > 0, includeHidden, hasFilters, overlay);
                var comparer = new BaseCandidateComparer(view);
                int baseLimit = Math.Min(limit, count);
                TopKResult<BaseCandidate> result;
                bool matchesEnoughNames = termCount == 0 || matchedNameCount >= (count + 15) / 16;
                if (count >= ParallelEntryThreshold && baseLimit > 1 && matchesEnoughNames)
                {
                    int chunkSize = Math.Max(EntryChunkSize, count / 4);
                    result = ParallelTopK.Scan<BaseCandidate, BaseScanner>(count, baseLimit, comparer, scanner, chunkSize, ct);
                }
                else
                    result = SequentialTopK.Scan<BaseCandidate, BaseScanner>(count, baseLimit, comparer, scanner, ct);
                baseCandidates = result.Items;
                matched = result.MatchedCount;
            }
        }
        finally
        {
            if (nameScores is not null) ArrayPool<sbyte>.Shared.Return(nameScores);
        }

        var best = new PriorityQueue<SearchHit, SearchHit>(WorstFirstComparer.Instance);
        for (int i = 0; i < baseCandidates.Length; i++)
        {
            BaseCandidate candidate = baseCandidates[i];
            SearchHit hit = ToHitBase(view, root, candidate.Index, candidate.Score);
            best.Enqueue(hit, hit);
        }

        var cachedRelative = (string?)null;
        var cachedFolder = (string?)null;
        if (hasOverlay && !(legacyZeroLimit && baseCandidates.Length > 0))
        {
            foreach (IndexEntry entry in overlay!.Upserts.Values)
            {
                ct.ThrowIfCancellationRequested();
                if (!includeHidden && entry.IsEffectivelyHidden) continue;
                int score;
                if (termCount == 0) score = 0;
                else
                {
                    score = query.ScoreName(entry.Name);
                    if (score < 0) continue;
                }
                if (hasFilters && !filter.Matches(entry)) continue;
                ConsiderOverlay(entry, entry.RelativeFolder, score);
                if (legacyZeroLimit && best.Count >= 1) break;
            }
        }

        void ConsiderOverlay(in IndexEntry item, string relativeFolder, int score)
        {
            matched++;
            if (best.Count < limit)
            {
                SearchHit hit = new(ToFileEntry(item, root, ref cachedRelative, ref cachedFolder), relativeFolder, score);
                best.Enqueue(hit, hit);
                return;
            }
            best.TryPeek(out SearchHit? worst, out _);
            if (worst is null) return;
            if (CompareOverlay(in item, relativeFolder, score, worst) < 0)
            {
                _ = best.Dequeue();
                SearchHit hit = new(ToFileEntry(item, root, ref cachedRelative, ref cachedFolder), relativeFolder, score);
                best.Enqueue(hit, hit);
            }
        }

        var hits = new List<SearchHit>(best.Count);
        while (best.Count > 0) hits.Add(best.Dequeue());
        FileSearchService.SortHits(hits);
        truncated = truncated || (legacyZeroLimit ? hits.Count > 0 : matched >= limit);
        return new SearchOutcome(
            root, query.Raw, hits, index.DirectoriesScanned, truncated, elapsed, null, FromIndex: true,
            FilterSummary: hasFilters ? query.FilterSummary : null,
            FilterLabels: hasFilters ? query.FilterLabels : null,
            Warnings: query.Warnings.Count > 0 ? query.Warnings : null);
    }

    static int ScoreNameRef(in IndexEntryView view, uint nameRef, ulong queryMask, int termCount, string[] terms)
    {
        if (!NameMask.CouldMatch(queryMask, view.NameMask(nameRef))) return -1;
        ReadOnlySpan<byte> utf8 = view.NameUtf8(nameRef);
        if (termCount == 1) return NameMatcher.ScoreSingleUtf8(utf8, terms[0].AsSpan());
        return NameMatcher.ScoreMultipleUtf8(utf8, terms.AsSpan());
    }

    static SearchHit ToHitBase(in IndexEntryView view, string root, int i, int score)
    {
        uint nameRef = view.NameRef(i);
        string name = view.GetNameString(nameRef);
        string folder = view.GetFolderString(view.FolderId(i));
        byte f = view.Flags(i);
        bool isDir = (f & 1) != 0;
        string fullFolder = folder.Length == 0 ? root : Path.Combine(root, folder);
        string path = Path.Combine(fullFolder, name);
        string? extension = isDir ? null : Path.GetExtension(name);
        FileEntry entry = new(path, name, extension, isDir, (f & 2) != 0, (f & 4) != 0, (f & 8) != 0,
            view.Size(i), new DateTime(view.ModifiedTicks(i)), new DateTime(view.CreatedTicks(i)), view.Kind(i), null);
        return new SearchHit(entry, folder, score);
    }

    static int FolderDepthUtf8(ReadOnlySpan<byte> relativeFolder)
    {
        if (relativeFolder.IsEmpty) return 0;
        byte separator = (byte)Path.DirectorySeparatorChar;
        int depth = 1;
        for (int i = 0; i < relativeFolder.Length; i++)
            if (relativeFolder[i] == separator) depth++;
        return depth;
    }

    static bool TryCompareNaturalUtf8(ReadOnlySpan<byte> x, ReadOnlySpan<byte> y, out int result)
    {
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            byte a = x[i], b = y[j];
            if (a >= 0x80 || b >= 0x80)
            {
                result = 0;
                return false;
            }
            if (IsAsciiDigit(a) && IsAsciiDigit(b))
            {
                int ai = i, bj = j;
                while (ai < x.Length && x[ai] == (byte)'0') ai++;
                while (bj < y.Length && y[bj] == (byte)'0') bj++;
                int ae = ai;
                while (ae < x.Length && IsAsciiDigit(x[ae])) ae++;
                int be = bj;
                while (be < y.Length && IsAsciiDigit(y[be])) be++;
                int alen = ae - ai, blen = be - bj;
                if (alen != blen)
                {
                    result = alen.CompareTo(blen);
                    return true;
                }
                for (int k = 0; k < alen; k++)
                {
                    if (x[ai + k] != y[bj + k])
                    {
                        result = x[ai + k].CompareTo(y[bj + k]);
                        return true;
                    }
                }
                int zeroA = ai - i, zeroB = bj - j;
                if (zeroA != zeroB)
                {
                    result = zeroA.CompareTo(zeroB);
                    return true;
                }
                i = ae;
                j = be;
                continue;
            }
            byte ua = FoldAsciiByte(a), ub = FoldAsciiByte(b);
            if (ua != ub)
            {
                result = ua.CompareTo(ub);
                return true;
            }
            i++;
            j++;
        }
        result = (x.Length - i).CompareTo(y.Length - j);
        return true;
    }

    static bool TryCompareOrdinalIgnoreCaseUtf8(ReadOnlySpan<byte> x, ReadOnlySpan<byte> y, out int result)
    {
        int length = Math.Min(x.Length, y.Length);
        for (int i = 0; i < length; i++)
        {
            byte a = x[i], b = y[i];
            if (a >= 0x80 || b >= 0x80)
            {
                result = 0;
                return false;
            }
            byte ua = FoldAsciiByte(a), ub = FoldAsciiByte(b);
            if (ua != ub)
            {
                result = ua.CompareTo(ub);
                return true;
            }
        }
        result = x.Length.CompareTo(y.Length);
        return true;
    }

    static bool TryCompareOrdinalUtf8(ReadOnlySpan<byte> x, ReadOnlySpan<byte> y, out int result)
    {
        int length = Math.Min(x.Length, y.Length);
        for (int i = 0; i < length; i++)
        {
            byte a = x[i], b = y[i];
            if (a >= 0x80 || b >= 0x80)
            {
                result = 0;
                return false;
            }
            if (a != b)
            {
                result = a.CompareTo(b);
                return true;
            }
        }
        result = x.Length.CompareTo(y.Length);
        return true;
    }

    static bool IsAsciiDigit(byte value) => (uint)(value - (byte)'0') <= 9u;

    static byte FoldAsciiByte(byte value) =>
        (uint)(value - (byte)'a') <= (uint)('z' - 'a') ? (byte)(value - 32) : value;

    static int CompareNaturalFallback(in IndexEntryView view, uint nameRefX, uint nameRefY)
    {
        Span<char> nameBufferX = stackalloc char[1024];
        Span<char> nameBufferY = stackalloc char[1024];
        ReadOnlySpan<char> nameX = DecodeName(view, nameRefX, nameBufferX, out _);
        ReadOnlySpan<char> nameY = DecodeName(view, nameRefY, nameBufferY, out _);
        return NaturalStringComparer.Instance.Compare(nameX, nameY);
    }

    static int CompareFolderFallback(in IndexEntryView view, uint folderXId, uint folderYId)
    {
        Span<char> folderBufferX = stackalloc char[1024];
        Span<char> folderBufferY = stackalloc char[1024];
        ReadOnlySpan<char> folderX = DecodeFolder(view, folderXId, folderBufferX, out _);
        ReadOnlySpan<char> folderY = DecodeFolder(view, folderYId, folderBufferY, out _);
        return folderX.CompareTo(folderY, StringComparison.OrdinalIgnoreCase);
    }

    static int CompareNameOrdinalFallback(in IndexEntryView view, uint nameRefX, uint nameRefY)
    {
        Span<char> nameBufferX = stackalloc char[1024];
        Span<char> nameBufferY = stackalloc char[1024];
        ReadOnlySpan<char> nameX = DecodeName(view, nameRefX, nameBufferX, out _);
        ReadOnlySpan<char> nameY = DecodeName(view, nameRefY, nameBufferY, out _);
        return nameX.SequenceCompareTo(nameY);
    }

    static ReadOnlySpan<char> DecodeName(in IndexEntryView view, uint nameRef, Span<char> buffer, out string? longName)
    {
        longName = null;
        ReadOnlySpan<byte> utf8 = view.NameUtf8(nameRef);
        if (utf8.Length <= buffer.Length)
        {
            int length = Encoding.UTF8.GetChars(utf8, buffer);
            return buffer[..length];
        }
        longName = view.GetNameString(nameRef);
        return longName.AsSpan();
    }

    static ReadOnlySpan<char> DecodeFolder(in IndexEntryView view, uint folderId, Span<char> buffer, out string? longFolder)
    {
        longFolder = null;
        ReadOnlySpan<byte> utf8 = view.FolderUtf8(folderId);
        if (utf8.Length <= buffer.Length)
        {
            int length = Encoding.UTF8.GetChars(utf8, buffer);
            return buffer[..length];
        }
        longFolder = view.GetFolderString(folderId);
        return longFolder.AsSpan();
    }

    static int CompareOverlay(in IndexEntry item, string relativeFolder, int score, SearchHit worst)
    {
        int c = score.CompareTo(worst.Score);
        if (c != 0) return c;
        c = Depth(relativeFolder).CompareTo(Depth(worst.RelativeFolder));
        if (c != 0) return c;
        c = NaturalStringComparer.Instance.Compare(item.Name, worst.Entry.Name);
        if (c != 0) return c;
        c = string.Compare(relativeFolder, worst.RelativeFolder, StringComparison.OrdinalIgnoreCase);
        if (c != 0) return c;
        c = string.Compare(item.Name, worst.Entry.Name, StringComparison.Ordinal);
        if (c != 0) return c;
        c = item.Size.CompareTo(worst.Entry.Size);
        if (c != 0) return c;
        c = item.ModifiedTicks.CompareTo(worst.Entry.Modified.Ticks);
        if (c != 0) return c;
        c = item.CreatedTicks.CompareTo(worst.Entry.Created.Ticks);
        if (c != 0) return c;
        return ((int)item.Kind).CompareTo((int)worst.Entry.Kind);
    }

    static int Depth(string relativeFolder)
    {
        if (relativeFolder.Length == 0) return 0;
        int depth = 1;
        for (int i = 0; i < relativeFolder.Length; i++)
            if (relativeFolder[i] == Path.DirectorySeparatorChar) depth++;
        return depth;
    }

    static FileEntry ToFileEntry(in IndexEntry item, string root, ref string? cachedRelative, ref string? cachedFolder)
    {
        string relative = item.RelativeFolder;
        string folder;
        if (relative.Length == 0) folder = root;
        else if (cachedFolder is not null && (ReferenceEquals(relative, cachedRelative) || string.Equals(relative, cachedRelative, StringComparison.Ordinal)))
            folder = cachedFolder;
        else { folder = Path.Combine(root, relative); cachedRelative = relative; cachedFolder = folder; }
        string path = Path.Combine(folder, item.Name);
        string? extension;
        if (item.IsDirectory) extension = null;
        else if (item.Extension is { Length: > 0 } storedExtension && item.Name.EndsWith(storedExtension, StringComparison.Ordinal))
            extension = storedExtension;
        else extension = Path.GetExtension(item.Name);
        return new FileEntry(path, item.Name, extension, item.IsDirectory, item.IsHidden, item.IsSystem, item.IsReparsePoint,
            item.Size, item.Modified, item.Created, item.Kind, null);
    }

    readonly struct CompiledSearchFilter
    {
        readonly ulong _kindMask;
        readonly string[]? _extensions;
        readonly SearchSizeFilter? _size;
        readonly SearchModifiedFilter? _modified;
        readonly bool _hasKinds;
        readonly bool _hasExtensions;
        CompiledSearchFilter(ulong kindMask, bool hasKinds, string[]? extensions, SearchSizeFilter? size, SearchModifiedFilter? modified)
        {
            _kindMask = kindMask; _hasKinds = hasKinds; _extensions = extensions;
            _hasExtensions = extensions is { Length: > 0 }; _size = size; _modified = modified;
        }
        public static CompiledSearchFilter Compile(SearchQuery query)
        {
            ulong kindMask = 0;
            IReadOnlyList<FileKind> kinds = query.Kinds;
            for (int i = 0; i < kinds.Count; i++)
            {
                uint value = (uint)(int)kinds[i];
                if (value < 64) kindMask |= 1UL << (int)value;
            }
            IReadOnlyList<string> extensions = query.Extensions;
            var arr = extensions.Count == 0 ? null : new string[extensions.Count];
            for (int i = 0; i < extensions.Count; i++) arr![i] = extensions[i];
            return new CompiledSearchFilter(kindMask, kinds.Count > 0, arr, query.Size, query.Modified);
        }
        public bool Matches(in IndexEntry item)
        {
            if (_hasKinds)
            {
                uint kind = (uint)(int)item.Kind;
                if (kind >= 64 || (_kindMask & (1UL << (int)kind)) == 0) return false;
            }
            if (_hasExtensions)
            {
                if (item.IsDirectory || string.IsNullOrEmpty(item.Extension)) return false;
                bool found = false;
                for (int i = 0; i < _extensions!.Length; i++)
                    if (string.Equals(item.Extension, _extensions[i], StringComparison.OrdinalIgnoreCase)) { found = true; break; }
                if (!found) return false;
            }
            if (_size is not null && (item.IsDirectory || !_size.Matches(item.Size))) return false;
            if (_modified is not null && !_modified.Matches(item.Modified)) return false;
            return true;
        }
    }
}
