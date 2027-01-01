using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Awaf.Core;

public sealed record ArchiveNestedResolveResult(bool Succeeded, string ArchivePath, string? Error, bool Cached)
{
    public static ArchiveNestedResolveResult Failure(string error) => new(false, "", error, false);
}

/// <summary>
/// Bounded LRU temp cache for nested archives opened inside another archive.
/// Each nested archive entry is extracted through <see cref="ArchiveService.ExtractEntry"/> (bounded by
/// 256 MB per nested archive) to a temp file that keeps a recognizable archive suffix
/// (.zip/.tar/.tar.gz/.tgz/.7z/.rar). Keys include the outer archive fingerprint and every chain prefix,
/// so touching the outer archive invalidates stale cached copies. Evicted files are deleted and Dispose
/// removes the per-session folder. Unsafe entry paths are rejected before extraction.
/// </summary>
public sealed class ArchiveNestedCache : IDisposable
{
    public const int MaxArchiveDepth = 8;
    public const long MaxNestedArchiveBytes = 256L * 1024 * 1024;
    public const int DefaultMaxEntries = 12;
    public const long DefaultMaxTotalBytes = 512L * 1024 * 1024;

    public static string DefaultBaseDirectory => Path.Combine(Path.GetTempPath(), "Awaf", "nested-archive-cache");

    sealed class CacheEntry
    {
        public required string Key;
        public required string FilePath;
        public required long Size;
        public long LastUsedTicks;
    }

    readonly object _gate = new();
    readonly object _resolveGate = new();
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

    public ArchiveNestedCache(string? directory = null, int maxEntries = DefaultMaxEntries, long maxTotalBytes = DefaultMaxTotalBytes)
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
    /// Resolves the deepest archive path for the given chain. With no nested links the real outer
    /// archive path is returned unchanged (after existence validation). Every nested archive entry is
    /// extracted to the bounded temp cache; missing/corrupt/oversized links return a friendly error.
    /// </summary>
    public ArchiveNestedResolveResult Resolve(string outerArchivePath, IReadOnlyList<string>? nestedArchivePaths = null, CancellationToken ct = default)
    {
        nestedArchivePaths ??= [];
        if (nestedArchivePaths.Count > MaxArchiveDepth)
            return ArchiveNestedResolveResult.Failure(Awaf.Core.Loc.T($"嵌套归档层级过深（最多支持 {MaxArchiveDepth} 层）。"));

        string outerFull;
        try
        {
            outerFull = PathUtil.NormalizeOrThrow(outerArchivePath);
        }
        catch (Exception ex)
        {
            return ArchiveNestedResolveResult.Failure(Awaf.Core.Loc.T("压缩包路径无效：") + ex.Message);
        }
        if (Directory.Exists(outerFull))
            return ArchiveNestedResolveResult.Failure(Awaf.Core.Loc.T($"路径“{Path.GetFileName(outerFull)}”是文件夹，不是压缩包。"));
        FileInfo info;
        try
        {
            info = new FileInfo(outerFull);
            if (!info.Exists) return ArchiveNestedResolveResult.Failure(Awaf.Core.Loc.T($"找不到压缩包“{Path.GetFileName(outerFull)}”。"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return ArchiveNestedResolveResult.Failure(Awaf.Core.Loc.T("无法读取压缩包：") + ex.Message);
        }
        if (nestedArchivePaths.Count == 0)
            return new ArchiveNestedResolveResult(true, outerFull, null, false);

        ct.ThrowIfCancellationRequested();
        lock (_resolveGate)
        {
            ct.ThrowIfCancellationRequested();
            string[] links = new string[nestedArchivePaths.Count];
            for (int i = 0; i < links.Length; i++)
            {
                string raw = nestedArchivePaths[i] ?? "";
                if (!ArchiveBrowserService.TryNormalizeEntryPath(raw, out string[] segments) || segments.Length == 0)
                    return ArchiveNestedResolveResult.Failure(Awaf.Core.Loc.T($"嵌套归档路径“{raw}”无效。"));
                string normalized = string.Join('/', segments);
                if (!ArchiveBrowserService.IsArchiveFileName(normalized))
                    return ArchiveNestedResolveResult.Failure(Awaf.Core.Loc.T($"“{normalized}”不是支持的归档格式（支持 ZIP、TAR、TAR.GZ/TGZ、GZ、7Z、RAR）。"));
                links[i] = normalized;
            }

            long length = SafeLength(info);
            long mtimeTicks = SafeLastWriteTicks(info);
            string currentPath = outerFull;
            bool allCached = true;
            for (int i = 0; i < links.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                string link = links[i];
                string key = BuildKey(outerFull, length, mtimeTicks, links, i + 1);
                string? cachedPath = null;
                lock (_gate)
                {
                    if (_disposed) return ArchiveNestedResolveResult.Failure(Awaf.Core.Loc.T("归档缓存已释放。"));
                    if (_map.TryGetValue(key, out var existing) && File.Exists(existing.Value.FilePath))
                    {
                        TouchLocked(existing);
                        _hits++;
                        cachedPath = existing.Value.FilePath;
                    }
                    else
                    {
                        if (_map.TryGetValue(key, out var stale)) RemoveNodeLocked(stale);
                        _misses++;
                    }
                }
                if (cachedPath is null)
                {
                    allCached = false;
                    string destination = Path.Combine(_directory, key[..24] + SafeArchiveSuffix(link));
                    ArchiveEntryExtractResult extracted;
                    try
                    {
                        Directory.CreateDirectory(_directory);
                        extracted = ArchiveService.ExtractEntry(currentPath, link, destination, MaxNestedArchiveBytes, ct);
                    }
                    catch (OperationCanceledException) { TryDeleteFile(destination); throw; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                    {
                        TryDeleteFile(destination);
                        return ArchiveNestedResolveResult.Failure(Awaf.Core.Loc.T($"无法打开嵌套归档“{Path.GetFileName(link)}”：{ex.Message}"));
                    }
                    if (!extracted.Succeeded || !File.Exists(destination))
                    {
                        TryDeleteFile(destination);
                        string reason = string.IsNullOrWhiteSpace(extracted.Message) ? Awaf.Core.Loc.T("无法提取嵌套归档。") : extracted.Message;
                        return ArchiveNestedResolveResult.Failure(Awaf.Core.Loc.T($"无法打开嵌套归档“{Path.GetFileName(link)}”：{reason}"));
                    }
                    long size = extracted.BytesWritten;
                    if (size < 0) size = 0;
                    lock (_gate)
                    {
                        if (_disposed)
                        {
                            TryDeleteFile(destination);
                            return ArchiveNestedResolveResult.Failure(Awaf.Core.Loc.T("归档缓存已释放。"));
                        }
                        if (_map.TryGetValue(key, out var race) && File.Exists(race.Value.FilePath))
                        {
                            TouchLocked(race);
                            _hits++;
                            TryDeleteFile(destination);
                            cachedPath = race.Value.FilePath;
                        }
                        else
                        {
                            if (race is not null) RemoveNodeLocked(race);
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
                            {
                                cachedPath = kept.Value.FilePath;
                            }
                            else
                            {
                                return ArchiveNestedResolveResult.Failure(Awaf.Core.Loc.T("嵌套归档缓存写入后条目已被清理。"));
                            }
                        }
                    }
                }
                currentPath = cachedPath!;
            }
            return new ArchiveNestedResolveResult(true, currentPath, null, allCached);
        }
    }

    /// <summary>Deletes every cached nested archive tracked by this cache instance.</summary>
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
        lock (_resolveGate)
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

    static long SafeLength(FileInfo info)
    {
        try { return info.Length; } catch { return 0; }
    }

    static long SafeLastWriteTicks(FileInfo info)
    {
        try { return info.LastWriteTimeUtc.Ticks; } catch { return 0; }
    }

    static string BuildKey(string outerFull, long length, long mtimeTicks, string[] links, int count)
    {
        var builder = new StringBuilder();
        builder.Append(outerFull.ToUpperInvariant()).Append('\n')
            .Append(length.ToString(CultureInfo.InvariantCulture)).Append('\n')
            .Append(mtimeTicks.ToString(CultureInfo.InvariantCulture));
        for (int i = 0; i < count; i++) builder.Append('\n').Append(links[i]);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()))).ToLowerInvariant();
    }

    static string SafeArchiveSuffix(string entryPath)
    {
        string name = entryPath;
        int slash = name.LastIndexOf('/');
        if (slash >= 0) name = name[(slash + 1)..];
        if (name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)) return ".tar.gz";
        string extension = "";
        try { extension = Path.GetExtension(name); } catch { }
        if (extension.Length is < 2 or > 12) return ".bin";
        for (int i = 1; i < extension.Length; i++)
        {
            char c = extension[i];
            if (!char.IsLetterOrDigit(c)) return ".bin";
        }
        return extension.ToLowerInvariant();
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
            if (node.Value.Key == keepKey) { node = next; continue; }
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
