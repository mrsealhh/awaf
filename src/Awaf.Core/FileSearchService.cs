using System.Diagnostics;

namespace Awaf.Core;

public sealed record SearchHit(FileEntry Entry, string RelativeFolder, int Score);

public sealed record SearchOutcome(
    string Root,
    string Query,
    IReadOnlyList<SearchHit> Hits,
    int DirectoriesScanned,
    bool Truncated,
    TimeSpan Elapsed,
    string? Error = null,
    bool FromIndex = false,
    string? FilterSummary = null,
    IReadOnlyList<string>? FilterLabels = null,
    IReadOnlyList<string>? Warnings = null)
{
    public bool HasFilters => FilterLabels is { Count: > 0 };
    public bool HasWarnings => Warnings is { Count: > 0 };
}

/// <summary>
/// Name search under a folder. Runs entirely off the UI thread (the caller wraps it in Task.Run) and never follows
/// directory reparse points, so it cannot walk into cycles or leave the selected root. Queries are parsed by
/// <see cref="SearchQuery"/> so plain terms and structured filters (<c>type:</c>, <c>ext:</c>, <c>size:</c>,
/// <c>modified:</c>) share the same matching, scoring and ordering for direct scans and index queries.
/// </summary>
public static class FileSearchService
{
    static readonly EnumerationOptions s_enumeration = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    public static SearchOutcome Search(
        string root,
        string query,
        bool includeHidden = false,
        int maxResults = 1000,
        int maxDirectories = 50000,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        string fullRoot;
        try { fullRoot = PathUtil.NormalizeOrThrow(root); }
        catch (Exception ex) { return new SearchOutcome(root, query, [], 0, false, sw.Elapsed, ex.Message); }

        if (!SearchQuery.TryParse(query, out SearchQuery parsed, out _))
            return new SearchOutcome(fullRoot, query, [], 0, false, sw.Elapsed);

        return Execute(fullRoot, query, parsed, includeHidden, maxResults, maxDirectories, sw, ct);
    }

    /// <summary>Searches a folder on disk using an already parsed query.</summary>
    public static SearchOutcome Search(
        string root,
        SearchQuery query,
        bool includeHidden = false,
        int maxResults = 1000,
        int maxDirectories = 50000,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var sw = Stopwatch.StartNew();
        string fullRoot;
        try { fullRoot = PathUtil.NormalizeOrThrow(root); }
        catch (Exception ex) { return new SearchOutcome(root, query.Raw, [], 0, false, sw.Elapsed, ex.Message); }
        if (query.IsEmpty)
            return new SearchOutcome(fullRoot, query.Raw, [], 0, false, sw.Elapsed);

        return Execute(fullRoot, query.Raw, query, includeHidden, maxResults, maxDirectories, sw, ct);
    }

    static SearchOutcome Execute(
        string fullRoot,
        string rawQuery,
        SearchQuery query,
        bool includeHidden,
        int maxResults,
        int maxDirectories,
        Stopwatch sw,
        CancellationToken ct)
    {
        if (!Directory.Exists(fullRoot))
            return new SearchOutcome(fullRoot, rawQuery, [], 0, false, sw.Elapsed, Awaf.Core.Loc.T("搜索位置不存在或已被移动。"));

        var hits = new List<SearchHit>();
        var queue = new Queue<string>();
        queue.Enqueue(fullRoot);
        int dirs = 0;
        bool truncated = false;
        string? error = null;

        try
        {
            while (queue.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                if (dirs >= maxDirectories) { truncated = true; break; }
                string dir = queue.Dequeue();
                dirs++;
                foreach (var entry in DirectoryLister.EnumerateChildren(dir, ct))
                {
                    ct.ThrowIfCancellationRequested();
                    bool hidden = entry.IsHidden || entry.IsSystem;
                    if (!includeHidden && hidden) continue;

                    bool isDir = entry.IsDirectory;
                    bool isReparse = entry.IsReparsePoint;

                    int score = query.ScoreName(entry.Name);
                    if (score >= 0 && query.Matches(entry))
                    {
                        string relative = Path.GetRelativePath(fullRoot, dir);
                        if (relative == ".") relative = "";
                        hits.Add(new SearchHit(entry, relative, score));
                        if (hits.Count >= maxResults)
                        {
                            truncated = true;
                            break;
                        }
                    }

                    if (isDir && !isReparse) queue.Enqueue(entry.Path);
                }
                if (truncated) break;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            error = DirectoryLister.FriendlyError(ex);
        }

        SortHits(hits);
        return new SearchOutcome(
            fullRoot,
            rawQuery,
            hits,
            dirs,
            truncated,
            sw.Elapsed,
            error,
            FromIndex: false,
            FilterSummary: query.HasFilters ? query.FilterSummary : null,
            FilterLabels: query.HasFilters ? query.FilterLabels : null,
            Warnings: query.Warnings.Count > 0 ? query.Warnings : null);
    }

    /// <summary>
    /// Searches an in-memory filename index without touching the file system. Matching, scoring, truncation and
    /// ordering are identical to a direct <see cref="Search(string, string, bool, int, int, CancellationToken)"/>.
    /// </summary>
    public static SearchOutcome SearchIndex(
        FilenameIndex index,
        SearchQuery query,
        bool includeHidden = false,
        int maxResults = 1000,
        TimeSpan elapsed = default,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(query);
        return SearchIndexEngine.Search(index, query, includeHidden, maxResults, elapsed, ct);
    }

    /// <summary>Searches the base snapshot plus a small USN overlay without materializing a new snapshot.</summary>
    public static SearchOutcome SearchIndex(
        FilenameIndex index,
        SearchQuery query,
        bool includeHidden,
        int maxResults,
        TimeSpan elapsed,
        FilenameIndexOverlay? overlay,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(query);
        return overlay is null || overlay.IsEmpty
            ? SearchIndexEngine.Search(index, query, includeHidden, maxResults, elapsed, ct)
            : SearchIndexEngine.Search(index, query, includeHidden, maxResults, elapsed, ct, overlay);
    }

    public static SearchOutcome SearchIndex(
        FilenameIndex index,
        string query,
        bool includeHidden = false,
        int maxResults = 1000,
        TimeSpan elapsed = default,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(index);
        var sw = Stopwatch.StartNew();
        if (!SearchQuery.TryParse(query, out SearchQuery parsed, out _))
            return new SearchOutcome(index.Root, query, [], index.DirectoriesScanned, false, elapsed + sw.Elapsed, null, FromIndex: true);
        return SearchIndex(index, parsed, includeHidden, maxResults, elapsed + sw.Elapsed, ct);
    }

    /// <summary>Orders hits by score, then folder depth, then natural name and folder name.</summary>
    public static void SortHits(List<SearchHit> hits)
    {
        hits.Sort(static (a, b) =>
        {
            int c = a.Score.CompareTo(b.Score);
            if (c != 0) return c;
            int depth = Depth(a.RelativeFolder).CompareTo(Depth(b.RelativeFolder));
            if (depth != 0) return depth;
            c = NaturalStringComparer.Instance.Compare(a.Entry.Name, b.Entry.Name);
            if (c != 0) return c;
            c = string.Compare(a.RelativeFolder, b.RelativeFolder, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
            // Deterministic total-order tie-breakers (same score/depth/name/folder duplicates in synthetic indexes).
            c = string.Compare(a.Entry.Name, b.Entry.Name, StringComparison.Ordinal);
            if (c != 0) return c;
            c = a.Entry.Size.CompareTo(b.Entry.Size);
            if (c != 0) return c;
            c = a.Entry.Modified.Ticks.CompareTo(b.Entry.Modified.Ticks);
            if (c != 0) return c;
            c = a.Entry.Created.Ticks.CompareTo(b.Entry.Created.Ticks);
            if (c != 0) return c;
            return ((int)a.Entry.Kind).CompareTo((int)b.Entry.Kind);
        });
    }

    static int Depth(string relativeFolder)
    {
        if (relativeFolder.Length == 0) return 0;
        int depth = 1;
        for (int i = 0; i < relativeFolder.Length; i++)
        {
            if (relativeFolder[i] == Path.DirectorySeparatorChar) depth++;
        }
        return depth;
    }
}
