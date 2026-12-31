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
            DateTime now = DateTime.UtcNow;
            if (TryGetCached(fullRoot, directory, window, now, out FilenameIndex? cachedLease))
            {
                // Hot path: an already-loaded fresh index answers immediately with no disk reads or deserialization.
                index = cachedLease;
            }
            else
            {
                FilenameIndex? existing = FilenameIndex.TryLoad(fullRoot, directory, out _);
                try
                {
                    if (existing is not null && existing.IsFresh(now, window))
                    {
                        index = existing.Acquire();
                        PutCached(fullRoot, directory, existing, hasFile: File.Exists(FilenameIndex.FilePathForRoot(fullRoot, directory)));
                        existing = null;
                    }
                    else
                    {
                        ct.ThrowIfCancellationRequested();
                        FilenameIndex? built = null;
                        try
                        {
                            UsnState? usnState = null;
                            bool usnCandidate = OperatingSystem.IsWindows() && PathUtil.IsDriveRoot(fullRoot) &&
                                NtfsUsnIndex.IsCandidateRoot(fullRoot, out _);
                            if (usnCandidate)
                            {
                                UsnState? existingState = existing is not null ? UsnState.TryLoad(fullRoot, directory, out _) : null;
                                UsnIndexUpdate usnResult = NtfsUsnIndex.TryBuildOrSync(
                                    fullRoot,
                                    existing,
                                    existingState,
                                    maxEntries,
                                    maxDirectories,
                                    maxDepth,
                                    progress,
                                    allowIncremental: existingState is not null,
                                    ct);
                                if (usnResult.Success)
                                {
                                    built = usnResult.Index!;
                                    usnState = usnResult.State;
                                }
                                else
                                {
                                    built = FilenameIndex.Build(fullRoot, maxEntries, maxDirectories, maxDepth, progress, ct);
                                }
                            }
                            else
                            {
                                built = FilenameIndex.Build(fullRoot, maxEntries, maxDirectories, maxDepth, progress, ct);
                            }
                            ct.ThrowIfCancellationRequested();
                            bool saved = false;
                            try
                            {
                                built.Save(directory);
                                saved = true;
                                if (usnState is not null)
                                {
                                    try
                                    {
                                        usnState.Save(directory);
                                    }
                                    catch (Exception ex) when (ex is not OutOfMemoryException)
                                    {
                                        UsnState.DeleteSidecar(fullRoot, directory);
                                    }
                                }
                                else
                                {
                                    UsnState.DeleteSidecar(fullRoot, directory);
                                }
                            }
                            catch (Exception ex) when (ex is not OutOfMemoryException)
                            {
                                // Persisting is best-effort: the freshly built in-memory index is still usable.
                            }
                            index = built.Acquire();
                            PutCached(fullRoot, directory, built, hasFile: saved);
                            built = null;
                        }
                        finally
                        {
                            built?.Dispose();
                        }
                    }
                }
                finally
                {
                    existing?.Dispose();
                }
            }
        }
        catch (OperationCanceledException)
        {
            index?.Dispose();
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Any index problem (unreadable/invalid index, failed build, unexpected metadata error) must never
            // break search: fall back to a direct scan below.
            index?.Dispose();
            index = null;
        }

        if (index is not null)
        {
            try
            {
                return FileSearchService.SearchIndex(index, parsed, includeHidden, maxResults, sw.Elapsed, ct);
            }
            finally
            {
                index.Dispose();
            }
        }

        return FileSearchService.Search(fullRoot, parsed, includeHidden, maxResults, ct: ct);
    }

    // ---- Bounded in-memory hot cache -------------------------------------------------------------------
    // Without this, every indexed search re-read and re-deserialized the whole index file. A small LRU keeps up to
    // 8 roots hot in memory and invalidates an entry if the on-disk index file changes or disappears.

    sealed class CachedIndex
    {
        public required string Root;
        public required string Directory;
        public required string FilePath;
        public required FilenameIndex Index;
        public bool HasFile;
        public long Length;
        public long StampTicks;
        public long LastUsedTicks;
        public long EstimatedBytes;
        public byte[] Prefix = [];
        public byte[] Trailer = [];
    }

    // Process-wide hot cache: bounded entries/bytes so opening many large indexes cannot retain 24 MB+ off the
    // home screen. Cache misses simply reload the persisted index from disk.
    public const int DefaultMaxCachedIndexes = 3;
    public const long DefaultMaxCachedIndexBytes = 24L * 1024 * 1024;
    const int PrefixSampleBytes = 32;
    const int TrailerSampleBytes = 8;
    static readonly object s_cacheGate = new();
    static readonly List<CachedIndex> s_cache = [];
    static int s_maxCachedIndexes = DefaultMaxCachedIndexes;
    static long s_maxCachedIndexBytes = DefaultMaxCachedIndexBytes;

    /// <summary>Number of filename index snapshots currently retained in the process-wide hot cache.</summary>
    public static int CachedIndexCount { get { lock (s_cacheGate) return s_cache.Count; } }

    /// <summary>Test hook exposing the owning cached wrapper without taking a lease.</summary>
    internal static FilenameIndex? GetCachedIndexForTests(string root, string directory)
    {
        lock (s_cacheGate)
        {
            foreach (var item in s_cache)
            {
                if (string.Equals(item.Root, root, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(item.Directory, directory, StringComparison.OrdinalIgnoreCase))
                    return item.Index;
            }
            return null;
        }
    }

    /// <summary>Estimated managed bytes retained by the filename index hot cache.</summary>
    public static long CachedIndexBytes
    {
        get
        {
            lock (s_cacheGate)
            {
                long total = 0;
                for (int i = 0; i < s_cache.Count; i++) total += s_cache[i].EstimatedBytes;
                return total;
            }
        }
    }

    /// <summary>Test hook overriding the bounded hot-cache limits. Call <see cref="ResetCacheLimitsForTests"/> when done.</summary>
    internal static void ConfigureCacheLimitsForTests(int maxIndexes, long maxBytes)
    {
        if (maxIndexes < 1) throw new ArgumentOutOfRangeException(nameof(maxIndexes));
        if (maxBytes < 1) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        lock (s_cacheGate)
        {
            s_maxCachedIndexes = maxIndexes;
            s_maxCachedIndexBytes = maxBytes;
        }
    }

    internal static void ResetCacheLimitsForTests()
    {
        List<FilenameIndex> removed;
        lock (s_cacheGate)
        {
            s_maxCachedIndexes = DefaultMaxCachedIndexes;
            s_maxCachedIndexBytes = DefaultMaxCachedIndexBytes;
            removed = s_cache.Select(item => item.Index).ToList();
            s_cache.Clear();
        }
        foreach (FilenameIndex index in removed) index.Dispose();
    }

    static bool TryGetCached(string root, string directory, TimeSpan window, DateTime utcNow, out FilenameIndex? index)
    {
        index = null;
        long nowTick = Environment.TickCount64;
        FilenameIndex? removed = null;
        lock (s_cacheGate)
        {
            for (int i = 0; i < s_cache.Count; i++)
            {
                var item = s_cache[i];
                if (!string.Equals(item.Root, root, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(item.Directory, directory, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!item.Index.IsFresh(utcNow, window))
                {
                    removed = item.Index;
                    s_cache.RemoveAt(i);
                    break;
                }
                if (item.HasFile)
                {
                    bool valid;
                    try
                    {
                        DateTime stamp = File.GetLastWriteTimeUtc(item.FilePath);
                        valid = stamp.Ticks == item.StampTicks;
                        if (valid)
                        {
                            using var fs = new FileStream(item.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                            valid = fs.Length == item.Length;
                            if (valid)
                            {
                                // Timestamps on some volumes have coarse granularity; sample the header, trailer and
                                // version bytes so an in-place rewrite of the same length within the same tick is
                                // still noticed (and the cache invalidated instead of serving a stale index).
                                Span<byte> prefix = stackalloc byte[PrefixSampleBytes];
                                fs.ReadExactly(prefix);
                                valid = prefix.SequenceEqual(item.Prefix);
                                if (valid)
                                {
                                    fs.Seek(-TrailerSampleBytes, SeekOrigin.End);
                                    Span<byte> trailer = stackalloc byte[TrailerSampleBytes];
                                    fs.ReadExactly(trailer);
                                    valid = trailer.SequenceEqual(item.Trailer);
                                }
                            }
                        }
                    }
                    catch
                    {
                        valid = false;
                    }
                    if (!valid)
                    {
                        removed = item.Index;
                        s_cache.RemoveAt(i);
                        break;
                    }
                }
                item.LastUsedTicks = nowTick;
                index = item.Index.Acquire();
                return true;
            }
        }
        removed?.Dispose();
        return false;
    }

    static void PutCached(string root, string directory, FilenameIndex index, bool hasFile)
    {
        string path = FilenameIndex.FilePathForRoot(root, directory);
        long length = 0, ticks = 0;
        byte[] prefix = [], trailer = [];
        if (hasFile)
        {
            try
            {
                ticks = File.GetLastWriteTimeUtc(path).Ticks;
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                length = fs.Length;
                if (length >= PrefixSampleBytes + TrailerSampleBytes)
                {
                    prefix = new byte[PrefixSampleBytes];
                    trailer = new byte[TrailerSampleBytes];
                    fs.ReadExactly(prefix);
                    fs.Seek(-TrailerSampleBytes, SeekOrigin.End);
                    fs.ReadExactly(trailer);
                }
                else
                {
                    hasFile = false;
                }
            }
            catch
            {
                hasFile = false;
                prefix = [];
                trailer = [];
            }
        }
        long nowTick = Environment.TickCount64;
        long estimatedBytes = index.EstimatedMemoryBytes;
        List<FilenameIndex>? removedIndexes = null;
        bool stored = false;
        lock (s_cacheGate)
        {
            for (int i = s_cache.Count - 1; i >= 0; i--)
            {
                var item = s_cache[i];
                if (!string.Equals(item.Root, root, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(item.Directory, directory, StringComparison.OrdinalIgnoreCase))
                    continue;
                (removedIndexes ??= []).Add(item.Index);
                s_cache.RemoveAt(i);
            }
            long total = 0;
            for (int i = 0; i < s_cache.Count; i++) total += s_cache[i].EstimatedBytes;
            while (s_cache.Count > 0 && (s_cache.Count >= s_maxCachedIndexes || total + estimatedBytes > s_maxCachedIndexBytes))
            {
                int oldest = 0;
                for (int i = 1; i < s_cache.Count; i++)
                    if (s_cache[i].LastUsedTicks < s_cache[oldest].LastUsedTicks) oldest = i;
                total -= s_cache[oldest].EstimatedBytes;
                (removedIndexes ??= []).Add(s_cache[oldest].Index);
                s_cache.RemoveAt(oldest);
            }
            if (estimatedBytes <= s_maxCachedIndexBytes)
            {
                s_cache.Add(new CachedIndex
                {
                    Root = root,
                    Directory = directory,
                    FilePath = path,
                    Index = index,
                    HasFile = hasFile,
                    Length = length,
                    StampTicks = ticks,
                    LastUsedTicks = nowTick,
                    EstimatedBytes = estimatedBytes,
                    Prefix = prefix,
                    Trailer = trailer,
                });
                stored = true;
            }
        }
        if (!stored) index.Dispose();
        if (removedIndexes is not null)
            foreach (FilenameIndex removed in removedIndexes) removed.Dispose();
    }

    /// <summary>Drops all in-memory cached indexes (useful for tests and explicit refresh).</summary>
    public static void ClearIndexCache()
    {
        List<FilenameIndex> removed;
        lock (s_cacheGate)
        {
            removed = s_cache.Select(item => item.Index).ToList();
            s_cache.Clear();
        }
        foreach (FilenameIndex index in removed) index.Dispose();
    }

    /// <summary>Drops only the most-recently-used cached indexes whose total exceeds <paramref name="maxBytes"/>.</summary>
    public static void TrimIndexCache(long maxBytes)
    {
        if (maxBytes < 0) maxBytes = 0;
        List<FilenameIndex> removed = [];
        lock (s_cacheGate)
        {
            long total = 0;
            for (int i = 0; i < s_cache.Count; i++) total += s_cache[i].EstimatedBytes;
            while (s_cache.Count > 0 && total > maxBytes)
            {
                int oldest = 0;
                for (int i = 1; i < s_cache.Count; i++)
                    if (s_cache[i].LastUsedTicks < s_cache[oldest].LastUsedTicks) oldest = i;
                total -= s_cache[oldest].EstimatedBytes;
                removed.Add(s_cache[oldest].Index);
                s_cache.RemoveAt(oldest);
            }
        }
        foreach (FilenameIndex index in removed) index.Dispose();
    }
}
