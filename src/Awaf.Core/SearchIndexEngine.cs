namespace Awaf.Core;

/// <summary>
/// In-memory matching over <see cref="FilenameIndex"/> snapshots. The index precomputes ordinal-uppercase names in one
/// flat buffer so each query scans contiguous memory with ordinal span comparisons instead of allocating or doing
/// culture-aware case folding per entry. Matching and scoring are identical to a direct scan, while results are the
/// globally best <c>maxResults</c> matches (exact name, then prefix, then contains; shallow/canonical tie-breaks)
/// rather than whatever happened to appear first in index order.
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

    /// <summary>Inverted best-first comparer: PriorityQueue dequeues the worst retained candidate first.</summary>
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
        {
            return new SearchOutcome(index.Root, query.Raw, [], index.DirectoriesScanned, false, elapsed, null, FromIndex: true);
        }

        IndexEntry[] entries = index.EntryArray;
        char[] normalizedChars = index.NormalizedNames;
        int[] offsets = index.NameOffsets;
        string root = index.Root;
        bool truncated = index.Truncated;
        int termCount = query.Terms.Count;
        bool hasFilters = query.HasFilters;

        string[] upperTerms = termCount == 0 ? [] : new string[termCount];
        for (int i = 0; i < termCount; i++)
            upperTerms[i] = NormalizeUpper(query.Terms[i]);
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
        int count = entries.Length;
        string? cachedRelative = null;
        string? cachedFolder = null;

        if (termCount == 0)
        {
            // Filter-only query: no name matching is required, score is always 0.
            for (int i = 0; i < count; i++)
            {
                if ((i & CancellationCheckMask) == 0) ct.ThrowIfCancellationRequested();
                IndexEntry item = entries[i];
                if (!includeHidden && item.IsEffectivelyHidden) continue;
                if (hasFilters && !filter.Matches(item)) continue;
                if (hasOverlay && overlay!.OverridesBase(item.RelativeFolder, item.Name)) continue;
                ConsiderCandidate(item, item.RelativeFolder, 0, i);
                if (legacyZeroLimit && best.Count >= 1) break;
            }
        }
        else if (termCount == 1)
        {
            // Single term: exact-name (0), prefix (1), contains (2).
            ReadOnlySpan<char> term = firstTerm.AsSpan();
            int termLength = term.Length;
            for (int i = 0; i < count; i++)
            {
                if ((i & CancellationCheckMask) == 0) ct.ThrowIfCancellationRequested();
                ReadOnlySpan<char> name = new(normalizedChars, offsets[i], offsets[i + 1] - offsets[i]);
                int found = name.IndexOf(term);
                if (found < 0) continue;
                int score = found == 0 ? (name.Length == termLength ? 0 : 1) : 2;
                IndexEntry item = entries[i];
                if (!includeHidden && item.IsEffectivelyHidden) continue;
                if (hasFilters && !filter.Matches(item)) continue;
                if (hasOverlay && overlay!.OverridesBase(item.RelativeFolder, item.Name)) continue;
                ConsiderCandidate(item, item.RelativeFolder, score, i);
                if (legacyZeroLimit && best.Count >= 1) break;
            }
        }
        else
        {
            // Multiple terms: every term must occur (AND); exact phrase (0), first-term prefix (1), otherwise 2.
            ReadOnlySpan<char> first = firstTerm.AsSpan();
            ReadOnlySpan<char> joinedSpan = joined.AsSpan();
            for (int i = 0; i < count; i++)
            {
                if ((i & CancellationCheckMask) == 0) ct.ThrowIfCancellationRequested();
                ReadOnlySpan<char> name = new(normalizedChars, offsets[i], offsets[i + 1] - offsets[i]);
                bool allFound = true;
                for (int t = 0; t < termCount; t++)
                {
                    if (name.IndexOf(upperTerms[t].AsSpan()) < 0)
                    {
                        allFound = false;
                        break;
                    }
                }
                if (!allFound) continue;
                int score = name.SequenceEqual(joinedSpan) ? 0 : name.StartsWith(first) ? 1 : 2;
                IndexEntry item = entries[i];
                if (!includeHidden && item.IsEffectivelyHidden) continue;
                if (hasFilters && !filter.Matches(item)) continue;
                if (hasOverlay && overlay!.OverridesBase(item.RelativeFolder, item.Name)) continue;
                ConsiderCandidate(item, item.RelativeFolder, score, i);
                if (legacyZeroLimit && best.Count >= 1) break;
            }
        }

        if (hasOverlay && !(legacyZeroLimit && best.Count >= 1))
        {
            foreach (IndexEntry entry in overlay!.Upserts.Values)
            {
                ct.ThrowIfCancellationRequested();
                if (!includeHidden && entry.IsEffectivelyHidden) continue;
                int score;
                if (termCount == 0)
                {
                    score = 0;
                }
                else
                {
                    score = query.ScoreName(entry.Name);
                    if (score < 0) continue;
                }
                if (hasFilters && !filter.Matches(entry)) continue;
                ConsiderCandidate(entry, entry.RelativeFolder, score, -1);
                if (legacyZeroLimit && best.Count >= 1) break;
            }
        }

        var hits = new List<SearchHit>(best.Count);
        while (best.Count > 0) hits.Add(best.Dequeue());
        FileSearchService.SortHits(hits);
        truncated = truncated || (legacyZeroLimit ? hits.Count > 0 : matched >= limit);
        return new SearchOutcome(
            root,
            query.Raw,
            hits,
            index.DirectoriesScanned,
            truncated,
            elapsed,
            null,
            FromIndex: true,
            FilterSummary: hasFilters ? query.FilterSummary : null,
            FilterLabels: hasFilters ? query.FilterLabels : null,
            Warnings: query.Warnings.Count > 0 ? query.Warnings : null);

        void ConsiderCandidate(in IndexEntry item, string relativeFolder, int score, int indexPosition)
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
            if (CompareCandidate(in item, relativeFolder, score, worst) < 0)
            {
                _ = best.Dequeue();
                SearchHit hit = new(ToFileEntry(item, root, ref cachedRelative, ref cachedFolder), relativeFolder, score);
                best.Enqueue(hit, hit);
            }
        }
    }

    static int CompareCandidate(in IndexEntry item, string relativeFolder, int score, SearchHit worst)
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

    /// <summary>Builds the public entry while reusing the folder path for consecutive hits and the stored extension when its original casing matches.</summary>
    static FileEntry ToFileEntry(in IndexEntry item, string root, ref string? cachedRelative, ref string? cachedFolder)
    {
        string relative = item.RelativeFolder;
        string folder;
        if (relative.Length == 0)
        {
            folder = root;
        }
        else if (cachedFolder is not null && (ReferenceEquals(relative, cachedRelative) || string.Equals(relative, cachedRelative, StringComparison.Ordinal)))
        {
            folder = cachedFolder;
        }
        else
        {
            folder = Path.Combine(root, relative);
            cachedRelative = relative;
            cachedFolder = folder;
        }

        string path = Path.Combine(folder, item.Name);
        string? extension;
        if (item.IsDirectory)
            extension = null;
        else if (item.Extension is { Length: > 0 } storedExtension && item.Name.EndsWith(storedExtension, StringComparison.Ordinal))
            extension = storedExtension;
        else
            extension = Path.GetExtension(item.Name);

        return new FileEntry(
            path,
            item.Name,
            extension,
            item.IsDirectory,
            item.IsHidden,
            item.IsSystem,
            item.IsReparsePoint,
            item.Size,
            item.Modified,
            item.Created,
            item.Kind,
            null);
    }

    /// <summary>Compiled structured filters evaluating the same rules as <see cref="SearchQuery.MatchesValues"/> without per-entry hash lookups.</summary>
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
            _kindMask = kindMask;
            _hasKinds = hasKinds;
            _extensions = extensions;
            _hasExtensions = extensions is { Length: > 0 };
            _size = size;
            _modified = modified;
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
            var extensionArray = extensions.Count == 0 ? null : new string[extensions.Count];
            for (int i = 0; i < extensions.Count; i++)
                extensionArray![i] = extensions[i];

            return new CompiledSearchFilter(kindMask, kinds.Count > 0, extensionArray, query.Size, query.Modified);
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
                string[] extensions = _extensions!;
                bool found = false;
                for (int i = 0; i < extensions.Length; i++)
                {
                    if (string.Equals(item.Extension, extensions[i], StringComparison.OrdinalIgnoreCase))
                    {
                        found = true;
                        break;
                    }
                }
                if (!found) return false;
            }
            if (_size is not null)
            {
                if (item.IsDirectory || !_size.Matches(item.Size)) return false;
            }
            if (_modified is not null && !_modified.Matches(item.Modified)) return false;
            return true;
        }
    }

    static string NormalizeUpper(string value)
    {
        if (value.Length == 0) return value;
        return string.Create(value.Length, value, static (destination, source) =>
        {
            for (int i = 0; i < source.Length; i++)
            {
                char c = source[i];
                destination[i] = char.IsAscii(c)
                    ? (c >= 'a' && c <= 'z' ? (char)(c - 32) : c)
                    : char.ToUpperInvariant(c);
            }
        });
    }
}
