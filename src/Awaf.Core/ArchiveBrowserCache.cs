using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Awaf.Core;

public sealed record ArchiveCacheResult(bool Succeeded, string? FilePath, string? Error, bool Cached)
{
    public static ArchiveCacheResult Failure(string error) => new(false, null, error, false);
}

/// <summary>
/// Bounded LRU temp cache for archive entries extracted for preview, Quick Look and shell open.
/// Files live under %TEMP%\Awaf\archive-cache in a per-session folder and keep the original extension
/// (prefixed by a SHA-256 key of archive path + entry path + archive size/mtime) so existing preview
/// classification works unchanged. Evicted entries and files are deleted; Dispose removes the session folder.
/// </summary>
public sealed class ArchiveBrowserCache : IDisposable
{
    public const int DefaultMaxEntries = 16;
    public const long DefaultMaxTotalBytes = 32L * 1024 * 1024;
    public const long PreviewMaxEntryBytes = 32L * 1024 * 1024;
    public const long OpenMaxEntryBytes = 256L * 1024 * 1024;

    public static string DefaultBaseDirectory => Path.Combine(Path.GetTempPath(), "Awaf", "archive-cache");

    sealed class CacheEntry
    {
        public required string Key;
        public required string FilePath;
        public required long Size;
        public long LastUsedTicks;
    }

    readonly object _gate = new();
    readonly object _extractGate = new();
    readonly Dictionary<string, LinkedListNode<CacheEntry>> _map = new(StringComparer.Ordinal);
    readonly LinkedList<CacheEntry> _lru = new();
    readonly string _directory;
    readonly int _maxEntries;
    readonly long _maxTotalBytes;
    long _totalBytes;
    int _hits;
    int _misses;
    int _evictions;
    bool _disposed;

    public ArchiveBrowserCache(string? directory = null, int maxEntries = DefaultMaxEntries, long maxTotalBytes = DefaultMaxTotalBytes)
    {
        if (maxEntries < 1) throw new ArgumentOutOfRangeException(nameof(maxEntries));
        if (maxTotalBytes < 1) throw new ArgumentOutOfRangeException(nameof(maxTotalBytes));
        _maxEntries = maxEntries;
        _maxTotalBytes = maxTotalBytes;
        if (string.IsNullOrWhiteSpace(directory))
        {
            string baseDirectory = DefaultBaseDirectory;
            PruneStaleDirectories(baseDirectory);
            _directory = Path.Combine(baseDirectory, "s-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..12]);
        }
        else
        {
            _directory = Path.GetFullPath(directory);
        }
    }

    public string DirectoryPath => _directory;
    public int MaxEntries => _maxEntries;
    public long MaxTotalBytes => _maxTotalBytes;
    public int Count { get { lock (_gate) return _map.Count; } }
    public long TotalBytes { get { lock (_gate) return _totalBytes; } }
    public int Hits { get { lock (_gate) return _hits; } }
    public int Misses { get { lock (_gate) return _misses; } }
    public int Evictions { get { lock (_gate) return _evictions; } }

    public IReadOnlyList<string> TrackedFiles
    {
        get { lock (_gate) return _lru.Select(node => node.FilePath).ToArray(); }
    }

    /// <summary>
    /// Returns a cached temp path for the entry or extracts it with <see cref="ArchiveService.ExtractEntry"/>
    /// bounded by <paramref name="maxBytes"/>. Throws <see cref="OperationCanceledException"/> when cancelled.
    /// </summary>
    public ArchiveCacheResult GetOrExtract(string archivePath, string entryPath, long maxBytes = PreviewMaxEntryBytes, CancellationToken ct = default)
    {
        if (maxBytes < 1) return ArchiveCacheResult.Failure(Awaf.Core.Loc.T("条目大小上限必须大于 0。"));
        lock (_extractGate)
        {
            ct.ThrowIfCancellationRequested();
            string archiveFull;
            try { archiveFull = PathUtil.NormalizeOrThrow(archivePath); }
            catch (Exception ex) { return ArchiveCacheResult.Failure(Awaf.Core.Loc.T("压缩包路径无效：") + ex.Message); }
            string entryNormalized = NormalizeEntryPath(entryPath);
            if (entryNormalized.Length == 0) return ArchiveCacheResult.Failure(Awaf.Core.Loc.T("未指定要提取的条目。"));

            FileInfo info;
            try
            {
                info = new FileInfo(archiveFull);
                if (!info.Exists) return ArchiveCacheResult.Failure(Awaf.Core.Loc.T($"找不到压缩包“{Path.GetFileName(archiveFull)}”。"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return ArchiveCacheResult.Failure(Awaf.Core.Loc.T("无法读取压缩包：") + ex.Message);
            }

            string key = BuildKey(archiveFull, entryNormalized, info.Length, SafeLastWriteTicks(info));
            lock (_gate)
            {
                if (_disposed) return ArchiveCacheResult.Failure(Awaf.Core.Loc.T("归档缓存已释放。"));
                if (_map.TryGetValue(key, out var existingNode))
                {
                    if (File.Exists(existingNode.Value.FilePath))
                    {
                        TouchLocked(existingNode);
                        _hits++;
                        return new ArchiveCacheResult(true, existingNode.Value.FilePath, null, true);
                    }
                    RemoveNodeLocked(existingNode);
                }
                _misses++;
            }

            string extension = SafeExtension(entryNormalized);
            string destination = Path.Combine(_directory, key[..24] + extension);
            ArchiveEntryExtractResult extracted;
            try
            {
                Directory.CreateDirectory(_directory);
                extracted = ArchiveService.ExtractEntry(archiveFull, entryNormalized, destination, maxBytes, ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                TryDeleteFile(destination);
                return ArchiveCacheResult.Failure(Awaf.Core.Loc.T("无法写入归档缓存：") + ex.Message);
            }
            if (!extracted.Succeeded || !File.Exists(destination))
            {
                TryDeleteFile(destination);
                string error = string.IsNullOrWhiteSpace(extracted.Message) ? Awaf.Core.Loc.T("无法提取归档条目。") : extracted.Message;
                return ArchiveCacheResult.Failure(error);
            }

            long size = extracted.BytesWritten;
            if (size < 0) size = 0;
            lock (_gate)
            {
                if (_disposed)
                {
                    TryDeleteFile(destination);
                    return ArchiveCacheResult.Failure(Awaf.Core.Loc.T("归档缓存已释放。"));
                }
                if (_map.TryGetValue(key, out var raceNode))
                {
                    if (File.Exists(raceNode.Value.FilePath))
                    {
                        TouchLocked(raceNode);
                        _hits++;
                        TryDeleteFile(destination);
                        return new ArchiveCacheResult(true, raceNode.Value.FilePath, null, true);
                    }
                    RemoveNodeLocked(raceNode);
                }
                var node = new LinkedListNode<CacheEntry>(new CacheEntry
                {
                    Key = key,
                    FilePath = destination,
                    Size = size,
                    LastUsedTicks = Environment.TickCount64,
                });
                _lru.AddLast(node);
                _map[key] = node;
                _totalBytes += size;
                EvictLocked(key);
                if (_map.TryGetValue(key, out var kept) && File.Exists(kept.Value.FilePath))
                    return new ArchiveCacheResult(true, kept.Value.FilePath, null, false);
                return ArchiveCacheResult.Failure(Awaf.Core.Loc.T("归档缓存写入后条目已被清理。"));
            }
        }
    }

    /// <summary>Deletes every cached temp file tracked by this cache instance.</summary>
    public void Clear()
    {
        string[] files;
        lock (_gate)
        {
            files = _lru.Select(node => node.FilePath).ToArray();
            _lru.Clear();
            _map.Clear();
            _totalBytes = 0;
        }
        foreach (string file in files) TryDeleteFile(file);
    }

    public void Dispose()
    {
        lock (_extractGate)
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
            }
            Clear();
            try
            {
                if (Directory.Exists(_directory) && !Directory.EnumerateFileSystemEntries(_directory).Any())
                    Directory.Delete(_directory, recursive: false);
            }
            catch
            {
                // Best-effort cleanup of the per-session temp folder.
            }
        }
        GC.SuppressFinalize(this);
    }

    static long SafeLastWriteTicks(FileInfo info)
    {
        try { return info.LastWriteTimeUtc.Ticks; } catch { return 0; }
    }

    static string BuildKey(string archiveFull, string entryPath, long length, long lastWriteTicks)
    {
        string fingerprint = archiveFull.ToUpperInvariant() + "\n" + entryPath + "\n" +
            length.ToString(CultureInfo.InvariantCulture) + "\n" + lastWriteTicks.ToString(CultureInfo.InvariantCulture);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint))).ToLowerInvariant();
    }

    static string NormalizeEntryPath(string? entryPath)
    {
        string raw = (entryPath ?? "").Replace('\\', '/').Trim('/');
        if (raw.Length == 0) return "";
        return string.Join('/', raw.Split('/', StringSplitOptions.RemoveEmptyEntries));
    }

    static string SafeExtension(string entryPath)
    {
        string name = entryPath;
        int slash = name.LastIndexOf('/');
        if (slash >= 0) name = name[(slash + 1)..];
        string extension = "";
        try { extension = Path.GetExtension(name); } catch { }
        if (extension.Length is < 2 or > 24) return "";
        for (int i = 1; i < extension.Length; i++)
        {
            char c = extension[i];
            if (!char.IsLetterOrDigit(c)) return "";
        }
        return extension;
    }

    void TouchLocked(LinkedListNode<CacheEntry> node)
    {
        node.Value.LastUsedTicks = Environment.TickCount64;
        _lru.Remove(node);
        _lru.AddLast(node);
    }

    void RemoveNodeLocked(LinkedListNode<CacheEntry> node)
    {
        _lru.Remove(node);
        _map.Remove(node.Value.Key);
        _totalBytes -= node.Value.Size;
        if (_totalBytes < 0) _totalBytes = 0;
        TryDeleteFile(node.Value.FilePath);
    }

    void EvictLocked(string keepKey)
    {
        var node = _lru.First;
        while (node is not null && (_map.Count > _maxEntries || _totalBytes > _maxTotalBytes))
        {
            var next = node.Next;
            if (_map.Count <= 1 && node.Value.Key == keepKey) break;
            _evictions++;
            RemoveNodeLocked(node);
            node = next;
        }
    }

    static void TryDeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            try { File.SetAttributes(path, FileAttributes.Normal); } catch { }
            File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup of temp files.
        }
    }

    static void PruneStaleDirectories(string baseDirectory)
    {
        try
        {
            if (!Directory.Exists(baseDirectory)) return;
            DateTime cutoff = DateTime.UtcNow - TimeSpan.FromHours(24);
            foreach (string directory in Directory.EnumerateDirectories(baseDirectory, "s-*"))
            {
                try
                {
                    if (Directory.GetLastWriteTimeUtc(directory) > cutoff) continue;
                    Directory.Delete(directory, recursive: true);
                }
                catch
                {
                    // In-use or locked stale folders are left for a later cleanup.
                }
            }
        }
        catch
        {
            // Cache pruning is best effort only.
        }
    }
}
