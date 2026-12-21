using System.Diagnostics;

namespace Awaf.Core;

/// <summary>
/// Coordinates persistent filename indexes with <see cref="FileSearchService"/>.
/// A fresh index (within TTL) answers searches without enumerating the file system. A stale or missing index is
/// rebuilt by a full breadth-first rescan (which detects added, removed and changed entries) and atomically
/// replaced; while a rebuild is in progress the previous index file stays intact. Any index failure falls back
/// to a direct scan so search keeps working.
/// </summary>
public static class FileIndexService
{
    /// <summary>Runs <see cref="SearchUsingIndex"/> on a background thread.</summary>
    public static Task<SearchOutcome> SearchUsingIndexAsync(
        string root,
        string query,
        bool includeHidden = false,
        int maxResults = 1000,
        IProgress<IndexBuildProgress>? progress = null,
        string? indexDirectory = null,
        TimeSpan? ttl = null,
        int maxEntries = FilenameIndex.DefaultMaxEntries,
        int maxDirectories = FilenameIndex.DefaultMaxDirectories,
        int maxDepth = FilenameIndex.DefaultMaxDepth,
        CancellationToken ct = default)
    {
        return Task.Run(
            () => SearchUsingIndex(root, query, includeHidden, maxResults, progress, indexDirectory, ttl, maxEntries, maxDirectories, maxDepth, ct),
            ct);
    }

    /// <summary>
    /// Searches <paramref name="root"/> using its persistent filename index when possible. Builds/refreshes the
    /// index (reporting <paramref name="progress"/>) when missing or older than <paramref name="ttl"/>
    /// (default 10 minutes), then queries it in memory. Falls back to a direct scan when the root is invalid or
    /// missing, or when loading/building/saving the index fails.
    /// </summary>
    public static SearchOutcome SearchUsingIndex(
        string root,
        string query,
        bool includeHidden = false,
        int maxResults = 1000,
        IProgress<IndexBuildProgress>? progress = null,
        string? indexDirectory = null,
        TimeSpan? ttl = null,
        int maxEntries = FilenameIndex.DefaultMaxEntries,
        int maxDirectories = FilenameIndex.DefaultMaxDirectories,
        int maxDepth = FilenameIndex.DefaultMaxDepth,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var sw = Stopwatch.StartNew();
        if (!SearchQuery.TryParse(query, out SearchQuery parsed, out _))
            return FileSearchService.Search(root, query, includeHidden, maxResults, ct: ct);

        string fullRoot;
        try { fullRoot = PathUtil.NormalizeOrThrow(root); }
        catch
        {
            return FileSearchService.Search(root, parsed, includeHidden, maxResults, ct: ct);
        }

        if (!Directory.Exists(fullRoot))
            return FileSearchService.Search(fullRoot, parsed, includeHidden, maxResults, ct: ct);

        string directory = string.IsNullOrWhiteSpace(indexDirectory) ? FilenameIndex.DefaultDirectory : indexDirectory!;
        TimeSpan window = ttl ?? FilenameIndex.DefaultTtl;
        FilenameIndex? index = null;
        try
        {
            FilenameIndex? existing = FilenameIndex.TryLoad(fullRoot, directory, out _);
            if (existing is not null && existing.IsFresh(DateTime.UtcNow, window))
            {
                index = existing;
            }
            else
            {
                ct.ThrowIfCancellationRequested();
                FilenameIndex built = FilenameIndex.Build(fullRoot, maxEntries, maxDirectories, maxDepth, progress, ct);
                ct.ThrowIfCancellationRequested();
                try
                {
                    built.Save(directory);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Persisting is best-effort: the freshly built in-memory index is still usable.
                }
                index = built;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Any index problem (unreadable/invalid index, failed build, unexpected metadata error) must never
            // break search: fall back to a direct scan below.
            index = null;
        }

        if (index is not null)
            return FileSearchService.SearchIndex(index, parsed, includeHidden, maxResults, sw.Elapsed, ct);

        return FileSearchService.Search(fullRoot, parsed, includeHidden, maxResults, ct: ct);
    }
}
