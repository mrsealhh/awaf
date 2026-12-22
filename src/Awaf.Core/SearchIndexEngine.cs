namespace Awaf.Core;

/// <summary>
/// In-memory matching over <see cref="FilenameIndex"/> snapshots. The index precomputes ordinal-uppercase names in one
/// flat buffer so each query scans contiguous memory with ordinal span comparisons instead of allocating or doing
/// culture-aware case folding per entry. Matching, scoring, filtering, truncation and ordering are identical to a
/// direct scan.
/// </summary>
internal static class SearchIndexEngine
{
    const int CancellationCheckMask = 0x3FF;

    public static SearchOutcome Search(
        FilenameIndex index,
        SearchQuery query,
        bool includeHidden,
        int maxResults,
        TimeSpan elapsed,
        CancellationToken ct)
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

        var hits = new List<SearchHit>();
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
                hits.Add(new SearchHit(ToFileEntry(item, root, ref cachedRelative, ref cachedFolder), item.RelativeFolder, 0));
                if (hits.Count >= maxResults)
                {
                    truncated = true;
                    break;
                }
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
                hits.Add(new SearchHit(ToFileEntry(item, root, ref cachedRelative, ref cachedFolder), item.RelativeFolder, score));
                if (hits.Count >= maxResults)
                {
                    truncated = true;
                    break;
                }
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
                hits.Add(new SearchHit(ToFileEntry(item, root, ref cachedRelative, ref cachedFolder), item.RelativeFolder, score));
                if (hits.Count >= maxResults)
                {
                    truncated = true;
                    break;
                }
            }
        }

        FileSearchService.SortHits(hits);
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
