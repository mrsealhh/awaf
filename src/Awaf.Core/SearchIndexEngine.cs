using System.Text;

namespace Awaf.Core;

/// <summary>
/// In-memory matching over compact columnar <see cref="FilenameIndex"/> snapshots (mapped typed columns + distinct
/// UTF-8 name pool), plus optional small overlay upserts. Results are the globally best <c>maxResults</c> matches.
/// </summary>
internal static class SearchIndexEngine
{
    const int CancellationCheckMask = 0x3FF;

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
        string[] upperTerms = termCount == 0 ? [] : new string[termCount];
        for (int i = 0; i < termCount; i++) upperTerms[i] = NormalizeUpper(query.Terms[i]);
        string firstTerm = termCount > 0 ? upperTerms[0] : "";
        string joined = termCount switch
        {
            0 => "",
            1 => upperTerms[0],
            _ => string.Join(' ', upperTerms),
        };
        CompiledSearchFilter filter = hasFilters ? CompiledSearchFilter.Compile(query) : default;

        int limit = maxResults > 0 ? maxResults : 1;
        bool legacyZeroLimit = maxResults <= 0;
        bool hasOverlay = overlay is { IsEmpty: false };
        var best = new PriorityQueue<SearchHit, SearchHit>(WorstFirstComparer.Instance);
        long matched = 0;
        int count = view.EntryCount;

        bool Hidden(int i) => (view.Flags(i) & (2 | 4 | 16)) != 0;
        bool FilterMatches(int i) => filter.Matches(index.GetEntry(i));

        void ConsiderBase(int i, int score)
        {
            matched++;
            if (best.Count < limit)
            {
                SearchHit hit = ToHitBase(i, score);
                best.Enqueue(hit, hit);
                return;
            }
            best.TryPeek(out SearchHit? worst, out _);
            if (worst is null) return;
            if (CompareBase(i, score, worst) < 0)
            {
                _ = best.Dequeue();
                SearchHit hit = ToHitBase(i, score);
                best.Enqueue(hit, hit);
            }
        }

        SearchHit ToHitBase(int i, int score)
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

        int CompareBase(int i, int score, SearchHit worst)
        {
            int c = score.CompareTo(worst.Score);
            if (c != 0) return c;
            string folder = view.GetFolderString(view.FolderId(i));
            c = Depth(folder).CompareTo(Depth(worst.RelativeFolder));
            if (c != 0) return c;
            Span<char> compareBuffer = stackalloc char[1024];
            ReadOnlySpan<char> name = DecodeName(view, view.NameRef(i), compareBuffer, out string? longName);
            c = NaturalStringComparer.Instance.Compare(name, worst.Entry.Name);
            if (c != 0) return c;
            c = string.Compare(folder, worst.RelativeFolder, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
            c = name.SequenceCompareTo(worst.Entry.Name.AsSpan());
            if (c != 0) return c;
            _ = longName;
            c = view.Size(i).CompareTo(worst.Entry.Size);
            if (c != 0) return c;
            c = view.ModifiedTicks(i).CompareTo(worst.Entry.Modified.Ticks);
            if (c != 0) return c;
            c = view.CreatedTicks(i).CompareTo(worst.Entry.Created.Ticks);
            if (c != 0) return c;
            return ((int)view.Kind(i)).CompareTo((int)worst.Entry.Kind);
        }

        bool Overrides(int i)
        {
            if (overlay is null) return false;
            string name = view.GetNameString(view.NameRef(i));
            return overlay.OverridesBase(view.GetFolderString(view.FolderId(i)), name);
        }

        if (termCount == 0)
        {
            for (int i = 0; i < count; i++)
            {
                if ((i & CancellationCheckMask) == 0) ct.ThrowIfCancellationRequested();
                if (!includeHidden && Hidden(i)) continue;
                if (hasFilters && !FilterMatches(i)) continue;
                if (hasOverlay && Overrides(i)) continue;
                ConsiderBase(i, 0);
                if (legacyZeroLimit && best.Count >= 1) break;
            }
        }
        else if (termCount == 1)
        {
            ReadOnlySpan<char> term = query.Terms[0].AsSpan();
            int termLength = term.Length;
            Span<char> nameBuffer = stackalloc char[1024];
            string? longName = null;
            for (int i = 0; i < count; i++)
            {
                if ((i & CancellationCheckMask) == 0) ct.ThrowIfCancellationRequested();
                ReadOnlySpan<char> name = DecodeName(view, view.NameRef(i), nameBuffer, out longName);
                int found = name.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                if (found < 0) continue;
                int score = found == 0 ? (name.Length == termLength ? 0 : 1) : 2;
                if (!includeHidden && Hidden(i)) continue;
                if (hasFilters && !FilterMatches(i)) continue;
                if (hasOverlay && Overrides(i)) continue;
                ConsiderBase(i, score);
                if (legacyZeroLimit && best.Count >= 1) break;
            }
        }
        else
        {
            ReadOnlySpan<char> first = query.Terms[0].AsSpan();
            ReadOnlySpan<char> joinedSpan = joined.AsSpan();
            Span<char> nameBuffer = stackalloc char[1024];
            string? longName = null;
            for (int i = 0; i < count; i++)
            {
                if ((i & CancellationCheckMask) == 0) ct.ThrowIfCancellationRequested();
                ReadOnlySpan<char> name = DecodeName(view, view.NameRef(i), nameBuffer, out longName);
                bool allFound = true;
                for (int t = 0; t < termCount; t++)
                {
                    if (name.IndexOf(query.Terms[t].AsSpan(), StringComparison.OrdinalIgnoreCase) < 0) { allFound = false; break; }
                }
                if (!allFound) continue;
                int score = name.Equals(joinedSpan, StringComparison.OrdinalIgnoreCase) ? 0 : name.StartsWith(first, StringComparison.OrdinalIgnoreCase) ? 1 : 2;
                if (!includeHidden && Hidden(i)) continue;
                if (hasFilters && !FilterMatches(i)) continue;
                if (hasOverlay && Overrides(i)) continue;
                ConsiderBase(i, score);
                if (legacyZeroLimit && best.Count >= 1) break;
            }
        }

        var cachedRelative = (string?)null;
        var cachedFolder = (string?)null;
        if (hasOverlay && !(legacyZeroLimit && best.Count >= 1))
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

        static int Depth(string relativeFolder)
        {
            if (relativeFolder.Length == 0) return 0;
            int depth = 1;
            for (int i = 0; i < relativeFolder.Length; i++)
                if (relativeFolder[i] == Path.DirectorySeparatorChar) depth++;
            return depth;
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

    static string NormalizeUpper(string value)
    {
        if (value.Length == 0) return value;
        return string.Create(value.Length, value, static (destination, source) =>
        {
            for (int i = 0; i < source.Length; i++)
            {
                char c = source[i];
                destination[i] = char.IsAscii(c) ? (c >= 'a' && c <= 'z' ? (char)(c - 32) : c) : char.ToUpperInvariant(c);
            }
        });
    }
}
