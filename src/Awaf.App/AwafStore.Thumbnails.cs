using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    // ---- Thumbnail / preview image memory budgets -------------------------------------------------------

    // Lowered solid-mode budgets (also the default profile) keep the worst-case decoded-image footprint bounded while
    // still covering multiple screens of thumbnails and recent previews; caches are LRU and lazily refill on demand.
    // Styled mode uses the slightly larger but still reduced MemoryBudget.Styled caps and trims on mode switch.
    public const int MaxThumbnailCacheEntries = MemoryBudget.SolidThumbnailCacheMaxEntries;
    public const long MaxThumbnailCacheBytes = MemoryBudget.SolidThumbnailCacheMaxBytes;
    public const int MaxPendingThumbnailEntries = MemoryBudget.SolidPendingThumbnailMaxEntries;
    public const long MaxPendingThumbnailBytes = MemoryBudget.SolidPendingThumbnailMaxBytes;
    public const int MaxThumbnailFailures = 512;
    public const int MaxPreviewImageEntries = MemoryBudget.SolidPreviewImageMaxEntries;
    public const long MaxPreviewImageBytes = MemoryBudget.SolidPreviewImageMaxBytes;
    public const int MaxConcurrentThumbnailLoads = 4;
    public const long MaxThumbnailFileBytes = 16L * 1024 * 1024;

    readonly object _thumbGate = new();
    readonly ThumbnailMemoryCache<string, ImageSource> _thumbSources =
        new(MaxThumbnailCacheEntries, MaxThumbnailCacheBytes, StringComparer.OrdinalIgnoreCase);
    readonly ThumbnailMemoryCache<string, byte[]> _thumbBytes =
        new(MaxPendingThumbnailEntries, MaxPendingThumbnailBytes, StringComparer.OrdinalIgnoreCase);
    readonly ThumbnailMemoryCache<string, ImageSource> _previewImageSources =
        new(MaxPreviewImageEntries, MaxPreviewImageBytes, StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> _thumbLoading = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _thumbFailed = new(StringComparer.OrdinalIgnoreCase);
    readonly Queue<string> _thumbFailedOrder = new();
    readonly SemaphoreSlim _thumbLoadGate = new(MaxConcurrentThumbnailLoads, MaxConcurrentThumbnailLoads);
    CancellationTokenSource? _thumbCts;
    int _thumbGeneration;
    int _thumbnailLoadsInFlight;

    /// <summary>Test hook replacing the off-thread file read while keeping the real gate, cancellation and caches.</summary>
    internal Func<string, byte[]>? ThumbnailFileReader { get; set; }

    // ---- Read-only diagnostics (tests and benchmarks) ---------------------------------------------------

    public int ThumbnailCacheCount { get { lock (_thumbGate) return _thumbSources.Count; } }
    public long ThumbnailCacheBytes { get { lock (_thumbGate) return _thumbSources.Bytes; } }
    public int ThumbnailCacheMaxEntries { get { lock (_thumbGate) return _thumbSources.MaxEntries; } }
    public long ThumbnailCacheMaxBytes { get { lock (_thumbGate) return _thumbSources.MaxBytes; } }
    public int PendingThumbnailCount { get { lock (_thumbGate) return _thumbBytes.Count; } }
    public long PendingThumbnailBytes { get { lock (_thumbGate) return _thumbBytes.Bytes; } }
    public int PendingThumbnailMaxEntries { get { lock (_thumbGate) return _thumbBytes.MaxEntries; } }
    public long PendingThumbnailMaxBytes { get { lock (_thumbGate) return _thumbBytes.MaxBytes; } }
    public int PreviewImageCacheCount { get { lock (_thumbGate) return _previewImageSources.Count; } }
    public long PreviewImageCacheBytes { get { lock (_thumbGate) return _previewImageSources.Bytes; } }
    public int PreviewImageMaxEntries { get { lock (_thumbGate) return _previewImageSources.MaxEntries; } }
    public long PreviewImageMaxBytes { get { lock (_thumbGate) return _previewImageSources.MaxBytes; } }
    public int ThumbnailFailureCount { get { lock (_thumbGate) return _thumbFailed.Count; } }
    public int ThumbnailLoadsInFlight => Volatile.Read(ref _thumbnailLoadsInFlight);
    public int ThumbnailGeneration { get { lock (_thumbGate) return _thumbGeneration; } }

    /// <summary>True once a thumbnail load has lazily created its cancellation source (cleared by ClearThumbnails/Dispose).</summary>
    internal bool ThumbnailCancellationAllocated { get { lock (_thumbGate) return _thumbCts is not null; } }

    // ---- Preview images ---------------------------------------------------------------------------------

    public ImageSource? PreviewImage(PreviewData data)
    {
        if (data.ImageBytes is null || data.ImageBytes.Length == 0) return null;
        lock (_thumbGate)
        {
            if (_disposed) return null;
            if (_previewImageSources.TryGet(data.Path, out var existing)) return existing;
        }
        ImageSource source;
        try
        {
            source = ImageSource.FromBytes(data.ImageBytes, "awaf-preview:" + data.Path.ToLowerInvariant());
        }
        catch
        {
            return null;
        }
        long estimate = ThumbnailMemoryEstimator.EstimateDecodedBytes(data.ImageBytes);
        lock (_thumbGate)
        {
            if (!_disposed) _previewImageSources.Add(data.Path, source, estimate);
        }
        return source;
    }

    // ---- Thumbnails -------------------------------------------------------------------------------------

    public ImageSource? ThumbnailFor(FileEntry entry)
    {
        if (Locations.IsArchive(entry.Path)) return null;
        if (ViewMode.Peek() is Awaf.App.ViewMode.Details or Awaf.App.ViewMode.List or Awaf.App.ViewMode.Columns ||
            entry.IsDirectory || entry.Size <= 0 || entry.Size > MaxThumbnailFileBytes) return null;
        if (!FileClassifier.IsPreviewableRasterImage(entry.Name)) return null;

        byte[]? pending = null;
        int generation;
        string path = entry.Path;
        bool decodePending = false;
        bool startLoad = false;
        CancellationToken loadToken = default;

        lock (_thumbGate)
        {
            if (_disposed) return null;
            if (_thumbFailed.Contains(path)) return null;
            if (_thumbSources.TryGet(path, out var cached)) return cached;

            generation = _thumbGeneration;
            if (_thumbBytes.TryRemove(path, out pending))
            {
                decodePending = true;
                // Decode below, outside the lock so the UI thread never holds the gate while creating ImageSource.
            }
            else
            {
                if (!_thumbLoading.TryGetValue(path, out int loadingGeneration) || loadingGeneration != generation)
                {
                    _thumbLoading[path] = generation;
                    _thumbCts ??= new CancellationTokenSource();
                    loadToken = _thumbCts.Token;
                    startLoad = true;
                }
            }
        }

        if (startLoad)
        {
            _ = LoadThumbnailAsync(path, generation, loadToken);
            return null;
        }
        if (!decodePending) return null;
        return DecodeThumbnail(path, pending!, generation);
    }

    ImageSource? DecodeThumbnail(string path, byte[] bytes, int generation)
    {
        ImageSource source;
        try
        {
            source = ImageSource.FromBytes(bytes, "awaf-thumb:" + path.ToLowerInvariant());
        }
        catch (Exception)
        {
            lock (_thumbGate)
            {
                if (!_disposed && generation == _thumbGeneration) MarkThumbnailFailedLocked(path);
            }
            return null;
        }
        long estimate = ThumbnailMemoryEstimator.EstimateDecodedBytes(bytes);
        lock (_thumbGate)
        {
            if (!_disposed && generation == _thumbGeneration) _thumbSources.Add(path, source, estimate);
        }
        return source;
    }

    async Task LoadThumbnailAsync(string path, int generation, CancellationToken ct)
    {
        bool acquired = false;
        bool counted = false;
        try
        {
            await _thumbLoadGate.WaitAsync(ct).ConfigureAwait(false);
            acquired = true;
            if (ct.IsCancellationRequested || _disposed || !IsThumbnailLoadCurrent(generation)) return;
            if (!IsThumbnailViewActive()) return;

            Interlocked.Increment(ref _thumbnailLoadsInFlight);
            counted = true;

            Func<string, byte[]>? reader = ThumbnailFileReader;
            byte[] bytes = await Task.Run(() => reader is not null ? reader(path) : ReadThumbnailBytesFromDisk(path), ct).ConfigureAwait(false);
            await SwitchToUiThread();

            lock (_thumbGate)
            {
                if (_disposed || generation != _thumbGeneration || ct.IsCancellationRequested || !IsThumbnailViewActive()) return;
                if (!_thumbBytes.Add(path, bytes, bytes.Length))
                {
                    MarkThumbnailFailedLocked(path);
                    return;
                }
                ThumbnailVersion.Value++;
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (Exception)
        {
            lock (_thumbGate)
            {
                if (!_disposed && generation == _thumbGeneration && !ct.IsCancellationRequested && IsThumbnailViewActive())
                    MarkThumbnailFailedLocked(path);
            }
        }
        finally
        {
            if (counted) Interlocked.Decrement(ref _thumbnailLoadsInFlight);
            if (acquired)
            {
                try { _thumbLoadGate.Release(); }
                catch (ObjectDisposedException) { }
            }
            lock (_thumbGate)
            {
                if (_thumbLoading.TryGetValue(path, out int current) && current == generation)
                    _thumbLoading.Remove(path);
            }
        }
    }

    bool IsThumbnailLoadCurrent(int generation)
    {
        lock (_thumbGate) return generation == _thumbGeneration;
    }

    bool IsThumbnailViewActive() => ViewMode.Peek() is Awaf.App.ViewMode.Icons or Awaf.App.ViewMode.Photos;

    static byte[] ReadThumbnailBytesFromDisk(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("Thumbnail source not found.", path);
        long length = info.Length;
        if (length <= 0 || length > MaxThumbnailFileBytes)
            throw new IOException("Thumbnail source exceeds the 16 MB limit or is empty.");
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length == 0 || bytes.Length > MaxThumbnailFileBytes)
            throw new IOException("Thumbnail source exceeds the 16 MB limit or is empty.");
        return bytes;
    }

    void MarkThumbnailFailedLocked(string path)
    {
        if (!_thumbFailed.Add(path)) return;
        _thumbFailedOrder.Enqueue(path);
        while (_thumbFailed.Count > MaxThumbnailFailures)
        {
            string oldest = _thumbFailedOrder.Dequeue();
            _thumbFailed.Remove(oldest);
        }
    }

    internal void ClearThumbnails()
    {
        CancellationTokenSource? previous = null;
        lock (_thumbGate)
        {
            if (_disposed) return;
            _thumbGeneration++;
            previous = _thumbCts;
            _thumbCts = null;
            _thumbBytes.Clear();
            _thumbSources.Clear();
            _previewImageSources.Clear();
            _thumbLoading.Clear();
            _thumbFailed.Clear();
            _thumbFailedOrder.Clear();
        }
        CancelAndDispose(previous);
        ThumbnailVersion.Value++;
    }

    /// <summary>Drops cached decoded preview images (visible nodes keep their own ImageSource references).</summary>
    internal void ClearPreviewImageCache()
    {
        lock (_thumbGate)
        {
            if (_disposed) return;
            _previewImageSources.Clear();
        }
    }

    /// <summary>
    /// Releases cached decoded thumbnail/preview references without touching selection, listings or visible nodes
    /// (those keep their own ImageSource references). Called when the window is minimized and available to hosts
    /// that need an explicit trim; safe to call repeatedly and after dispose.
    /// </summary>
    public void TrimMemory() => TrimMemory(trimSearchIndex: false);

    /// <summary>
    /// Releases image/preview caches, archive temp caches, folder-size values, pending operation-journal snapshots and
    /// completed task payloads; optionally the process-wide filename index cache and pending Shell icon work too.
    /// Visible UI nodes keep their own references; everything refills lazily on demand.
    /// </summary>
    public void TrimMemory(bool trimSearchIndex)
    {
        if (_disposed) return;
        lock (_thumbGate)
        {
            if (_disposed) return;
            _thumbBytes.Clear();
            _thumbSources.Clear();
            _previewImageSources.Clear();
        }
        CancelPendingShellIcons();
        ReleaseArchiveCaches();
        ReleaseOperationJournalSnapshots();
        TrimTaskHistoryPayloads();
        _listingCache.Clear();
        if (trimSearchIndex) FileIndexService.TrimIndexCache(0);
        // Any coalesced release also stops the isolated index worker: it respawns lazily from the persisted index.
        try { SuspendIndexWorker(); } catch { }
    }

    /// <summary>Clears cached preview images and archive temp cache entries when navigating away from a folder.</summary>
    internal void ReleaseTransientImageCachesForNavigation()
    {
        ClearPreviewImageCache();
        ReleaseArchiveCaches();
    }

    /// <summary>
    /// Applies the active solid/styled thumbnail and preview image budgets. Shrinking evicts least-recently-used
    /// entries immediately; growing refills lazily on demand.
    /// </summary>
    internal void ApplyThumbnailMemoryBudget(MemoryBudgetProfile profile)
    {
        lock (_thumbGate)
        {
            if (_disposed) return;
            _thumbSources.SetBudget(profile.ThumbnailCacheMaxEntries, profile.ThumbnailCacheMaxBytes);
            _thumbBytes.SetBudget(profile.PendingThumbnailMaxEntries, profile.PendingThumbnailMaxBytes);
            _previewImageSources.SetBudget(profile.PreviewImageMaxEntries, profile.PreviewImageMaxBytes);
        }
    }

    void DisposeThumbnailMemory()
    {
        CancellationTokenSource? previous;
        lock (_thumbGate)
        {
            _thumbGeneration++;
            previous = _thumbCts;
            _thumbCts = null;
            _thumbBytes.Clear();
            _thumbSources.Clear();
            _previewImageSources.Clear();
            _thumbLoading.Clear();
            _thumbFailed.Clear();
            _thumbFailedOrder.Clear();
        }
        CancelAndDispose(previous);
        try { _thumbLoadGate.Dispose(); } catch { }
    }

    static void CancelAndDispose(CancellationTokenSource? cts)
    {
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
        try { cts.Dispose(); } catch { }
    }
}
