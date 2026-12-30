using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Diagnostics returned by <see cref="AwafStore.ReleaseMemoryNow"/>.</summary>
public readonly record struct MemoryReleaseSummary(
    bool Trimmed,
    int ThumbnailEntriesReleased,
    int PreviewEntriesReleased,
    int ListingEntriesReleased,
    int ArchiveEntriesReleased,
    int FolderSizeEntriesReleased,
    int JournalItemsReleased,
    bool BackgroundWorkCancelled,
    long ManagedHeapBytesBefore,
    long ManagedHeapBytesAfter);

/// <summary>
/// Explicit release, release-after-use and tray-idle memory policy. Caches always refill lazily on demand;
/// clearing them never clears selection, tabs, view preferences or current listing rows.
/// </summary>
public sealed partial class AwafStore
{
    volatile bool _trayIdle;
    volatile bool _memoryReleaseInProgress;
    bool _trayIdleBackdropSuspended;
    long _memoryReleaseCount;
    long _lastMemoryReleaseTick;
    int _postUseTrimRequestCount;
    int _postUseTrimDeferredCount;
    int _trayIdleEnterCount;
    int _trayIdleLeaveCount;
    MemoryReleaseSummary _lastMemoryRelease;

    /// <summary>True while the window is hidden to the tray and idle release is active.</summary>
    public bool IsTrayIdle => _trayIdle;

    /// <summary>Number of completed <see cref="ReleaseMemoryNow"/> calls.</summary>
    public long MemoryReleaseCount => Interlocked.Read(ref _memoryReleaseCount);

    /// <summary>Environment tick of the last <see cref="ReleaseMemoryNow"/> call.</summary>
    public long LastMemoryReleaseTick => Interlocked.Read(ref _lastMemoryReleaseTick);

    /// <summary>Summary of the most recent <see cref="ReleaseMemoryNow"/> call.</summary>
    public MemoryReleaseSummary LastMemoryRelease => _lastMemoryRelease;

    /// <summary>Number of coalesced post-use trim requests issued after heavy overlays/search/tasks finished.</summary>
    public int PostUseTrimRequestCount => Volatile.Read(ref _postUseTrimRequestCount);

    /// <summary>Number of post-use trim requests skipped because another heavy overlay/task/search was still active.</summary>
    public int PostUseTrimDeferredCount => Volatile.Read(ref _postUseTrimDeferredCount);

    public int TrayIdleEnterCount => Volatile.Read(ref _trayIdleEnterCount);
    public int TrayIdleLeaveCount => Volatile.Read(ref _trayIdleLeaveCount);

    /// <summary>
    /// True while an overlay, modal, running search or queued/running operation is still using memory.
    /// Coalesced background trims must not run until this clears; explicit <see cref="ReleaseMemoryNow"/> ignores it.
    /// </summary>
    internal bool HasActiveHeavyMemoryWork
    {
        get
        {
            if (_disposed) return false;
            if (QuickLookOpen.Peek() || TaskCenterOpen.Peek() || HistoryOpen.Peek() ||
                QuickSearchOpen.Peek() || CommandOpen.Peek() || SettingsOpen.Peek() ||
                ContextMenu.Peek() is not null || TabMenu.Peek() is not null || Dialog.Peek() is not null)
                return true;
            if (Search.Peek() is { Running: true }) return true;
            if (QuickSearchLoading.Peek()) return true;
            if (_historyBusy) return true;
            lock (_queueLock)
            {
                if (_tasks.Count > 0) return true;
            }
            return false;
        }
    }

    /// <summary>Background (coalesced) trim gate consulted by <see cref="RuntimeMemory"/>; hidden tray idle may trim aggressively.</summary>
    internal bool ShouldDeferBackgroundMemoryTrim => !_disposed && !_trayIdle && HasActiveHeavyMemoryWork;

    /// <summary>
    /// Explicit release: cancels pending loads/previews/search/quick-search/Shell icon work, clears thumbnail,
    /// preview, archive temp, folder-size, operation-journal snapshot and listing caches, then runs the synchronous
    /// aggressive trim pipeline (managed GC compaction + working-set trim). Safe headless, when disposed, and repeatedly.
    /// The styled backdrop is handled by tray idle (and is not cleared by an explicit trim).
    /// </summary>
    public MemoryReleaseSummary ReleaseMemoryNow()
    {
        if (_disposed) return default;
        _memoryReleaseInProgress = true;
        try
        {
            return ReleaseMemoryNowCore();
        }
        finally
        {
            _memoryReleaseInProgress = false;
        }
    }

    MemoryReleaseSummary ReleaseMemoryNowCore()
    {
        if (_disposed) return default;

        bool backgroundWorkCancelled = false;
        if (_loadCts is not null) { backgroundWorkCancelled = true; try { CancelLoad(); } catch { } }
        if (_previewCts is not null) { backgroundWorkCancelled = true; try { CancelPreview(); } catch { } }
        if (_quickCts is not null) { backgroundWorkCancelled = true; try { CancelQuick(); } catch { } }
        if (_columnLoadCts is not null) { backgroundWorkCancelled = true; try { CancelColumnLoad(); } catch { } }
        try
        {
            if (Search.Peek() is { Running: true })
            {
                backgroundWorkCancelled = true;
                CancelSearchInternal(clearState: true);
            }
            else if (_searchCts is not null)
            {
                CancelSearchCts();
            }
        }
        catch { }
        try
        {
            if (_quickSearchCts is not null || QuickSearchLoading.Peek() || QuickSearchIndexing.Peek())
            {
                backgroundWorkCancelled = true;
                CancelQuickSearchInternal();
                if (QuickSearchLoading.Peek()) QuickSearchLoading.Value = false;
                if (QuickSearchIndexing.Peek()) QuickSearchIndexing.Value = false;
                QuickSearchVersion.Value++;
            }
        }
        catch { }
        try { ReleasePreviewPayloads(); } catch { }
        try { CancelPendingShellIcons(); } catch { }
        if (ThumbnailLoadsInFlight > 0) backgroundWorkCancelled = true;

        int thumbnails = ThumbnailCacheCount;
        int previews = PreviewImageCacheCount;
        int listings = ListingCacheCount;
        int archives = ArchiveCacheEntryCount + NestedArchiveCacheEntryCount;
        int folderSizes = FolderSizeCacheCount;
        int journalItems = OperationJournalSnapshotItemCount;
        long heapBefore = SafeManagedHeapBytes();

        try { ClearThumbnails(); } catch { }
        try { SuspendIndexWorker(force: true); } catch { }
        try { InvalidateFolderSizes(); } catch { }
        try { TrimMemory(trimSearchIndex: true); } catch { }
        bool trimmed = false;
        try { trimmed = RuntimeMemory.TrimNow(aggressive: true, trimSearchIndex: true, coalesce: false, releaseAll: true); } catch { }

        long heapAfter = SafeManagedHeapBytes();
        var summary = new MemoryReleaseSummary(
            trimmed, thumbnails, previews, listings, archives, folderSizes, journalItems,
            backgroundWorkCancelled, heapBefore, heapAfter);
        _lastMemoryRelease = summary;
        Interlocked.Exchange(ref _lastMemoryReleaseTick, Environment.TickCount64);
        Interlocked.Increment(ref _memoryReleaseCount);
        return summary;
    }

    /// <summary>
    /// Hidden-to-tray idle release: stops folder/library watchers, cancels pending work, releases the decoded
    /// backdrop bitmap (preserving its saved path), clears caches and trims render caches/working set.
    /// Idempotent and safe headless. Call from HideWindowToTray (or tests); restore with <see cref="LeaveTrayIdle"/>.
    /// </summary>
    public void EnterTrayIdle()
    {
        if (_disposed || _trayIdle) return;
        _trayIdle = true;
        Interlocked.Increment(ref _trayIdleEnterCount);

        try { StopWatching(); } catch { }
        try { StopLibraryWatchers(); } catch { }
        try { _libraryOrigins.Clear(); } catch { }

        if (_loadCts is not null) { try { CancelLoad(); } catch { } }
        if (_previewCts is not null) { try { CancelPreview(); } catch { } }
        if (_quickCts is not null) { try { CancelQuick(); } catch { } }
        if (_columnLoadCts is not null) { try { CancelColumnLoad(); } catch { } }
        try
        {
            if (Search.Peek() is { Running: true }) CancelSearchInternal(clearState: true);
        }
        catch { }
        try
        {
            if (_quickSearchCts is not null || QuickSearchLoading.Peek() || QuickSearchIndexing.Peek())
            {
                CancelQuickSearchInternal();
                if (QuickSearchLoading.Peek()) QuickSearchLoading.Value = false;
                if (QuickSearchIndexing.Peek()) QuickSearchIndexing.Value = false;
                QuickSearchVersion.Value++;
            }
        }
        catch { }
        try { ReleasePreviewPayloads(); } catch { }
        try { CancelPendingShellIcons(); } catch { }
        try { SuspendBackdropForTrayIdleCore(); } catch { }
        try { ClearThumbnails(); } catch { }
        try { SuspendIndexWorker(); } catch { }
        try { InvalidateFolderSizes(); } catch { }
        try { TrimMemory(trimSearchIndex: true); } catch { }
        try { RuntimeMemory.TrimNow(aggressive: true, trimSearchIndex: true, coalesce: false, releaseAll: true); } catch { }
    }

    /// <summary>
    /// Restores from tray idle: resumes the saved styled backdrop, restarts the folder/library watcher for the
    /// current location and lazily refreshes preview/listing if needed. Idempotent and safe headless.
    /// </summary>
    public void LeaveTrayIdle()
    {
        if (_disposed || !_trayIdle) return;
        _trayIdle = false;
        Interlocked.Increment(ref _trayIdleLeaveCount);

        try { RestoreBackdropForTrayIdleCore(); } catch { }

        try
        {
            string folder = CurrentFolder;
            bool realFolder = folder.Length > 0 && Directory.Exists(folder);
            if (realFolder)
            {
                UpdateWatcher(folder);
            }
            else if (IsLibraryView)
            {
                IReadOnlyList<string>? sources = LibraryListing.Peek()?.Sources;
                if ((sources is null || sources.Count == 0) && ActiveLibraryId is { } id && FindLibrary(id) is { } collection)
                    sources = collection.Directories;
                if (sources is { Count: > 0 }) UpdateLibraryWatchers(sources);
            }

            if (!IsHome && ShowPreview.Peek()) RefreshPreviewForSelection();
            if (realFolder && Watching.Peek()) ScheduleWatchRefresh();
            else if (IsLibraryView && HasActiveLibraryWatchers) ScheduleLibraryWatchRefresh();
        }
        catch { }
    }

    /// <summary>
    /// Schedules a single coalesced background trim after a heavy overlay closes, search finishes/cancels,
    /// or a queued operation drains. Skipped while another heavy overlay/task/search is still active and while
    /// hidden tray idle (already trimmed aggressively). Headless/no-host scheduling is a no-op in RuntimeMemory.
    /// </summary>
    internal void SchedulePostUseMemoryTrim()
    {
        if (_disposed || _trayIdle || _memoryReleaseInProgress) return;
        if (HasActiveHeavyMemoryWork)
        {
            Interlocked.Increment(ref _postUseTrimDeferredCount);
            return;
        }
        Interlocked.Increment(ref _postUseTrimRequestCount);
        _ = RuntimeMemory.RequestTrim(trimSearchIndex: false, delayMs: MemoryBudget.PostUseTrimDelayMs, coalesce: true);
    }

    void SuspendBackdropForTrayIdleCore()
    {
        if (SolidMode.Peek()) return;
        if (_backdropService.CurrentSource is null && !_backdropService.HasCached) return;
        _backdropService.Clear();
        _trayIdleBackdropSuspended = true;
    }

    /// <summary>
    /// Drops transient preview/Quick Look payloads (file bytes, document summaries, highlighted text) while preserving
    /// tabs, selection, listing rows and view preferences. Visible panes reload lazily on the next selection change.
    /// </summary>
    void ReleasePreviewPayloads()
    {
        if (QuickLookOpen.Peek()) CloseQuickLook();
        else if (QuickLook.Value.Data is not null || QuickLook.Value.Loading)
            QuickLook.Value = new PreviewTargetState(null, false);
        if (Preview.Value.Data is not null || Preview.Value.Loading)
            Preview.Value = new PreviewTargetState(null, false);
    }

    void RestoreBackdropForTrayIdleCore()
    {
        if (!_trayIdleBackdropSuspended) return;
        _trayIdleBackdropSuspended = false;
        if (_disposed || SolidMode.Peek()) return;
        if (_backdropService.CurrentSource is not null) return;
        string path = BackdropImagePath.Peek();
        if (path.Length == 0) return;
        if (_backdropService.TryLoad(path, out BackdropImageInfo? info, out _) && info is not null)
        {
            BackdropVersion.Value++;
            ThemeRuntime.ApplyDynamicTheme(this);
            return;
        }
        // The file vanished or became invalid while hidden: mirror RefreshBackdrop's silent fallback.
        _backdropService.Clear();
        BackdropImagePath.Value = "";
        ThemeBackdropDraft.Value = "";
        BackdropError.Value = "";
        BackdropVersion.Value++;
        ThemeRuntime.ApplyDynamicTheme(this);
    }

    static long SafeManagedHeapBytes()
    {
        try { return GC.GetTotalMemory(false); } catch { return 0; }
    }
}
