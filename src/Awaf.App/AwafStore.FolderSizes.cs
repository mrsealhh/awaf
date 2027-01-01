using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Asynchronous, bounded folder-size cache used by the Details size column (primary + secondary panes).
/// Visible folder rows request a size; calculations run off the UI thread with a small concurrency gate and
/// are cancelled on navigation. Cached values are cleared on explicit refresh so mutations are reflected.
/// </summary>
public sealed partial class AwafStore
{
    public const int MaxFolderSizeCacheEntries = 1024;
    public const int MaxConcurrentFolderSizeCalculations = 2;

    sealed record FolderSizeCacheEntry(long Bytes, bool Truncated, bool Failed);

    readonly object _folderSizeGate = new();
    readonly Dictionary<string, FolderSizeCacheEntry> _folderSizeCache = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _folderSizeInFlight = new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim _folderSizeSemaphore = new(MaxConcurrentFolderSizeCalculations, MaxConcurrentFolderSizeCalculations);
    CancellationTokenSource _folderSizeCts = new();
    int _folderSizeGeneration;

    /// <summary>Bumped when a folder-size calculation completes or the cache is cleared so file rows rebuild.</summary>
    public State<int> FolderSizeVersion { get; } = new(0);

    /// <summary>Number of folder total sizes currently cached (diagnostics/tests).</summary>
    public int FolderSizeCacheCount { get { lock (_folderSizeGate) return _folderSizeCache.Count; } }

    /// <summary>Number of folder total-size calculations queued or running (diagnostics/tests).</summary>
    public int FolderSizeInFlightCount { get { lock (_folderSizeGate) return _folderSizeInFlight.Count; } }

    /// <summary>Display text for the size column: file size directly, folder total size asynchronously.</summary>
    public string SizeDisplay(FileEntry entry)
    {
        if (!entry.IsDirectory) return Formatting.Size(entry.Size);
        return FolderSizeDisplay(entry.Path, entry.IsReparsePoint);
    }

    public string? SizeTooltip(FileEntry entry)
    {
        if (!entry.IsDirectory) return null;
        if (!ComputeFolderSizes.Peek()) return Awaf.Core.Loc.T("已关闭文件夹大小计算（可在 设置 → 浏览 中开启）");
        lock (_folderSizeGate)
        {
            if (_folderSizeCache.TryGetValue(entry.Path, out var cached))
            {
                if (cached.Failed) return Awaf.Core.Loc.T("无法计算文件夹大小");
                string prefix = cached.Truncated ? Awaf.Core.Loc.T("至少 ") : "";
                return Awaf.Core.Loc.T($"文件夹总大小：{prefix}{Formatting.Size(cached.Bytes)}");
            }
        }
        return Awaf.Core.Loc.T("正在后台计算文件夹总大小…");
    }

    /// <summary>Properties dialog text for a folder; triggers a background calculation when not cached yet.</summary>
    public string FolderSizePropertyText(string path)
    {
        if (!ComputeFolderSizes.Peek()) return Awaf.Core.Loc.T("—（已关闭文件夹大小计算）");
        string text = FolderSizeDisplay(path, isReparsePoint: false);
        if (text == Awaf.Core.Loc.T("计算中…")) return Awaf.Core.Loc.T("正在后台计算…");
        if (text == "—") return Awaf.Core.Loc.T("—（无法计算）");
        return text + Awaf.Core.Loc.T("（文件夹）");
    }

    string FolderSizeDisplay(string path, bool isReparsePoint)
    {
        if (!ComputeFolderSizes.Peek() || string.IsNullOrWhiteSpace(path) || isReparsePoint ||
            path.StartsWith("awaf://", StringComparison.OrdinalIgnoreCase))
            return "—";
        lock (_folderSizeGate)
        {
            if (_folderSizeCache.TryGetValue(path, out var cached))
                return cached.Failed ? "—" : (cached.Truncated ? "≥ " : "") + Formatting.Size(cached.Bytes);
            if (_folderSizeInFlight.Contains(path)) return Awaf.Core.Loc.T("计算中…");
            _folderSizeInFlight.Add(path);
        }
        StartFolderSizeCalculation(path);
        return Awaf.Core.Loc.T("计算中…");
    }

    void StartFolderSizeCalculation(string path)
    {
        int generation;
        CancellationToken token;
        lock (_folderSizeGate)
        {
            generation = _folderSizeGeneration;
            token = _folderSizeCts.Token;
        }
        _ = RunFolderSizeAsync(path, generation, token);
    }

    async Task RunFolderSizeAsync(string path, int generation, CancellationToken ct)
    {
        bool acquired = false;
        try
        {
            await _folderSizeSemaphore.WaitAsync(ct).ConfigureAwait(false);
            acquired = true;
            var result = await FolderSizeService.CalculateAsync(path, ct).ConfigureAwait(false);
            await SwitchToUiThread();
            if (_disposed) return;
            bool drained;
            lock (_folderSizeGate)
            {
                _folderSizeInFlight.Remove(path);
                if (generation == _folderSizeGeneration)
                {
                    StoreFolderSizeLocked(path, new FolderSizeCacheEntry(result.Bytes, result.Truncated, result.Errors.Count > 0 && result.FileCount == 0 && result.DirectoryCount == 0 && !result.Truncated));
                    FolderSizeVersion.Value++;
                }
                drained = _folderSizeInFlight.Count == 0;
            }
            if (drained) SchedulePostUseMemoryTrim();
        }
        catch (OperationCanceledException)
        {
            bool drained;
            lock (_folderSizeGate)
            {
                _folderSizeInFlight.Remove(path);
                drained = _folderSizeInFlight.Count == 0;
            }
            if (drained) SchedulePostUseMemoryTrim();
        }
        catch (Exception)
        {
            try { await SwitchToUiThread(); } catch { }
            if (_disposed) return;
            bool drained;
            lock (_folderSizeGate)
            {
                _folderSizeInFlight.Remove(path);
                if (generation == _folderSizeGeneration)
                {
                    StoreFolderSizeLocked(path, new FolderSizeCacheEntry(0, false, true));
                    FolderSizeVersion.Value++;
                }
                drained = _folderSizeInFlight.Count == 0;
            }
            if (drained) SchedulePostUseMemoryTrim();
        }
        finally
        {
            if (acquired)
            {
                try { _folderSizeSemaphore.Release(); }
                catch (ObjectDisposedException) { }
            }
        }
    }

    void StoreFolderSizeLocked(string path, FolderSizeCacheEntry entry)
    {
        if (_folderSizeCache.Count >= MaxFolderSizeCacheEntries && !_folderSizeCache.ContainsKey(path))
        {
            // Bound the cache: drop the first inserted quarter (cheap and deterministic; values are re-computable).
            int drop = Math.Max(1, MaxFolderSizeCacheEntries / 4);
            foreach (string key in _folderSizeCache.Keys.Take(drop).ToArray())
                _folderSizeCache.Remove(key);
        }
        _folderSizeCache[path] = entry;
    }

    /// <summary>Cancels in-flight folder-size work (navigation) while keeping already-computed cache entries.</summary>
    public void CancelFolderSizeRequests()
    {
        CancellationTokenSource? old;
        lock (_folderSizeGate)
        {
            _folderSizeGeneration++;
            _folderSizeInFlight.Clear();
            old = _folderSizeCts;
            _folderSizeCts = new CancellationTokenSource();
        }
        if (old is not null)
        {
            try { old.Cancel(); } catch { }
            try { old.Dispose(); } catch { }
        }
    }

    /// <summary>Clears cached folder sizes and cancels in-flight calculations (refresh/mutation).</summary>
    public void InvalidateFolderSizes()
    {
        bool hadCache;
        lock (_folderSizeGate) hadCache = _folderSizeCache.Count > 0;
        CancelFolderSizeRequests();
        lock (_folderSizeGate) _folderSizeCache.Clear();
        if (hadCache) FolderSizeVersion.Value++;
    }

    /// <summary>Releases folder-size caches and in-flight work on store disposal.</summary>
    void DisposeFolderSizes()
    {
        CancellationTokenSource? old;
        lock (_folderSizeGate)
        {
            _folderSizeGeneration++;
            _folderSizeCache.Clear();
            _folderSizeInFlight.Clear();
            old = _folderSizeCts;
            _folderSizeCts = new CancellationTokenSource();
        }
        if (old is not null)
        {
            try { old.Cancel(); } catch { }
            try { old.Dispose(); } catch { }
        }
        try { _folderSizeSemaphore.Dispose(); } catch { }
    }
}
