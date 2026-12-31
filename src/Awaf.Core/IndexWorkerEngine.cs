using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Awaf.Core;

/// <summary>
/// Persistent filename-index engine with stale-while-revalidate queries, a single low-priority background refresh
/// thread and bounded in-memory snapshots. Used both by the isolated <c>--index-worker</c> process and as the
/// in-process fallback of <c>FileIndexWorkerClient</c>.
/// </summary>
public sealed class IndexWorkerEngine : IDisposable
{
    const int MaxDirtyFolders = 4096;
    const int WatcherBufferBytes = 64 * 1024;

    readonly IndexWorkerOptions _options;
    readonly object _gate = new();
    readonly Dictionary<string, RootRuntime> _roots = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> _pendingRefreshCounts = new(StringComparer.OrdinalIgnoreCase);
    readonly Queue<RefreshJob> _refreshQueue = new();
    readonly ConcurrentDictionary<string, SemaphoreSlim> _rootGates = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, byte> _persistQueued = new(StringComparer.OrdinalIgnoreCase);
    readonly object _persistGate = new();
    readonly object _usnGate = new();
    readonly AutoResetEvent _refreshSignal = new(false);
    readonly CancellationTokenSource _disposeCts = new();
    readonly Timer? _idleTimer;
    Timer? _usnIdleTimer;
    Thread? _refreshThread;
    RefreshJob? _currentJob;
    long _lastActivityTick;
    long _trimGeneration;
    int _activeOperations;
    int _disposed;
    int _compactScheduled;
    int _compactForceRequested;
    long _lastCompactTick;

    public IndexWorkerEngine(IndexWorkerOptions? options = null)
    {
        _options = (options ?? new IndexWorkerOptions()).Clone();
        _options.Validate();
        _lastActivityTick = Environment.TickCount64;
        if (_options.IdleTrim > TimeSpan.Zero)
            _idleTimer = new Timer(OnIdleTimer, null, Timeout.Infinite, Timeout.Infinite);
        // Resident mode: drop large per-root USN FileId maps after a short idle period; reload them from the
        // persisted sidecar on demand when the watcher reports another change.
        if (_options.EnableUsn && _options.IdleTrim == TimeSpan.Zero)
            _usnIdleTimer = new Timer(OnUsnIdleTimer, null, 10_000, 10_000);
    }

    void OnUsnIdleTimer(object? state)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        var jobs = new List<RefreshJob>();
        lock (_gate)
        {
            if (_disposed != 0) return;
            long now = Environment.TickCount64;
            foreach (var runtime in _roots.Values)
            {
                if (runtime.Usn is null || !runtime.UsnCapable || runtime.UnloadUsnAfterPersist) continue;
                if (runtime.PendingUsnRefresh || runtime.DirtyFull || runtime.DirtyFolders.Count > 0) continue;
                if (_pendingRefreshCounts.GetValueOrDefault(runtime.Root) > 0) continue;
                if (now - runtime.LastUsnRefreshTick < 30_000) continue;
                runtime.UnloadUsnAfterPersist = true;
                var job = new RefreshJob
                {
                    Root = runtime.Root,
                    Full = false,
                    Persist = false,
                    UnloadUsn = true,
                    Background = true,
                    Completion = new TaskCompletionSource<IndexWorkerRefreshResult>(TaskCreationOptions.RunContinuationsAsynchronously),
                    Cancellation = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token),
                    Generation = _trimGeneration,
                };
                _pendingRefreshCounts[runtime.Root] = _pendingRefreshCounts.GetValueOrDefault(runtime.Root) + 1;
                _refreshQueue.Enqueue(job);
                jobs.Add(job);
            }
            if (jobs.Count > 0)
            {
                EnsureRefreshThreadLocked();
                _refreshSignal.Set();
            }
        }
    }

    public IndexWorkerOptions Options => _options;

    /// <summary>Raised on background/foreground build threads whenever a build or incremental rescan reports progress.</summary>
    public event Action<string, IndexBuildProgress>? ProgressReported;

    /// <summary>Raised after a background/foreground refresh job finishes (successfully or with a recorded error).</summary>
    public event Action<string, IndexRootState>? RefreshCompleted;

    sealed class RootRuntime
    {
        public required string Root;
        public FilenameIndex? Index;
        public bool Persisted;
        public string? LastError;
        public long LastUsedTick;
        public FileSystemWatcher? Watcher;
        public Timer? WatchTimer;
        public readonly HashSet<string> DirtyFolders = new(StringComparer.OrdinalIgnoreCase);
        public bool DirtyFull;
        public UsnState? Usn;
        public bool UsnAvailable;
        public string? UsnUnavailableReason;
        public long LastUsnSyncTicks;
        public string? CacheWarning;
        public long LastValidatedTicks;
        public long WatcherStartedTicks;
        public long LastPersistTicks;
        public bool PendingUsnRefresh;
        public long LastUsnRefreshTick;
        public FilenameIndexOverlay Overlay = FilenameIndexOverlay.Empty;
        public long LastOverlayCompactTick;
        public long WatchDeadlineTick;
        public bool UsnCapable;
        public bool UsnStateDirty;
        public bool UnloadUsnAfterPersist;
    }

    sealed class RefreshJob
    {
        public required string Root;
        public bool Full;
        public bool Persist = true;
        public bool DeltaOnly;
        public bool UnloadUsn;
        public required bool Background;
        public required TaskCompletionSource<IndexWorkerRefreshResult> Completion;
        public required CancellationTokenSource Cancellation;
        public IProgress<IndexBuildProgress>? Progress;
        public long Generation;
        public int Finished;
    }

    sealed class ProgressRelay(Action<IndexBuildProgress> handler) : IProgress<IndexBuildProgress>
    {
        public void Report(IndexBuildProgress value)
        {
            try { handler(value); }
            catch { /* observers must never break indexing */ }
        }
    }

    // ---- Search ----------------------------------------------------------------------------------------

    /// <summary>
    /// Searches using the in-memory/persisted index. A stale snapshot is served immediately and a full refresh is
    /// scheduled on the background refresh thread. Only when no snapshot exists at all does this wait for a build.
    /// Any index failure falls back to a direct scan so search never breaks.
    /// </summary>
    public async Task<IndexWorkerSearchResult> SearchAsync(
        string root,
        string query,
        bool includeHidden = false,
        int maxResults = 1000,
        IProgress<IndexBuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        Touch();
        Interlocked.Increment(ref _activeOperations);
        try
        {
            return await Task.Run(() => SearchCore(root, query, includeHidden, maxResults, progress, ct), ct).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _activeOperations);
            Touch();
        }
    }

    IndexWorkerSearchResult SearchCore(
        string root,
        string query,
        bool includeHidden,
        int maxResults,
        IProgress<IndexBuildProgress>? progress,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var sw = Stopwatch.StartNew();
        if (!SearchQuery.TryParse(query, out SearchQuery parsed, out _))
        {
            var direct = FileSearchService.Search(root, query, includeHidden, maxResults, ct: ct);
            return new IndexWorkerSearchResult(direct, GetState(root));
        }

        string fullRoot;
        try { fullRoot = PathUtil.NormalizeOrThrow(root); }
        catch
        {
            var direct = FileSearchService.Search(root, parsed, includeHidden, maxResults, ct: ct);
            return new IndexWorkerSearchResult(direct, GetState(root));
        }

        if (!Directory.Exists(fullRoot))
        {
            var direct = FileSearchService.Search(fullRoot, parsed, includeHidden, maxResults, ct: ct);
            return new IndexWorkerSearchResult(direct, GetState(fullRoot));
        }

        FilenameIndex? index = null;
        bool builtInThisCall = false;
        bool requiresInitialValidation = false;
        try
        {
            lock (_gate)
            {
                if (_roots.TryGetValue(fullRoot, out var existing) && existing.Index is not null)
                {
                    existing.LastUsedTick = Environment.TickCount64;
                    index = existing.Index.Acquire();
                }
            }

            if (index is null)
            {
                SemaphoreSlim gate = _rootGates.GetOrAdd(fullRoot, static _ => new SemaphoreSlim(1, 1));
                gate.Wait(ct);
                try
                {
                    ct.ThrowIfCancellationRequested();
                    lock (_gate)
                    {
                        if (_roots.TryGetValue(fullRoot, out var existing) && existing.Index is not null)
                        {
                            existing.LastUsedTick = Environment.TickCount64;
                            index = existing.Index.Acquire();
                        }
                    }
                    if (index is null)
                    {
                        FilenameIndex? loaded = null;
                        try { loaded = FilenameIndex.TryLoad(fullRoot, _options.IndexDirectory, out _); }
                        catch { loaded = null; }

                        if (loaded is not null)
                        {
                            string? usnReason;
                            bool usnCapable = false;
                            if (!_options.EnableUsn)
                            {
                                usnReason = "已通过 --no-usn 禁用。";
                            }
                            else if (NtfsUsnIndex.IsCandidateRoot(fullRoot, out string candidateReason))
                            {
                                usnCapable = File.Exists(UsnState.SidecarPathForRoot(fullRoot, _options.IndexDirectory));
                                usnReason = usnCapable ? null : "USN 状态文件不存在。";
                            }
                            else
                            {
                                usnReason = candidateReason;
                            }
                            lock (_gate)
                            {
                                var runtime = GetOrCreateRuntimeLocked(fullRoot);
                                var previousIndex = runtime.Index;
                                runtime.Index = loaded;
                                previousIndex?.Dispose();
                                index = loaded.Acquire();
                                loaded = null;
                                runtime.Persisted = true;
                                runtime.LastError = null;
                                runtime.CacheWarning = null;
                                // Lazy: do not deserialize the large USN map at startup; load it on first change/validation.
                                runtime.Usn = null;
                                runtime.UsnCapable = usnCapable;
                                runtime.UsnAvailable = usnCapable;
                                runtime.UsnUnavailableReason = usnReason;
                                runtime.UsnStateDirty = false;
                                runtime.UnloadUsnAfterPersist = false;
                                runtime.LastUsnSyncTicks = 0;
                                runtime.LastUsedTick = Environment.TickCount64;
                                runtime.LastValidatedTicks = 0;
                                runtime.PendingUsnRefresh = false;
                                runtime.LastUsnRefreshTick = Environment.TickCount64;
                                runtime.Overlay = FilenameIndexOverlay.Empty;
                                runtime.LastOverlayCompactTick = Environment.TickCount64;
                                StartWatcherLocked(runtime);
                                EnforceCacheLimitsLocked();
                            }
                            requiresInitialValidation = true;
                        }
                        else
                        {
                            FilenameIndex? built = null;
                            int builtEntryCount = 0;
                            UsnState? builtUsn = null;
                            string? usnUnavailableReason;
                            bool usnCandidate;
                            if (!_options.EnableUsn)
                            {
                                usnCandidate = false;
                                usnUnavailableReason = "已通过 --no-usn 禁用。";
                            }
                            else if (NtfsUsnIndex.IsCandidateRoot(fullRoot, out string candidateReason))
                            {
                                usnCandidate = true;
                                usnUnavailableReason = null;
                            }
                            else
                            {
                                usnCandidate = false;
                                usnUnavailableReason = candidateReason;
                            }
                            try
                            {
                                if (usnCandidate)
                                {
                                    UsnIndexUpdate usnResult = NtfsUsnIndex.TryBuildOrSync(
                                        fullRoot,
                                        snapshot: null,
                                        state: null,
                                        _options.MaxEntries,
                                        _options.MaxDirectories,
                                        _options.MaxDepth,
                                        WrapProgress(fullRoot, progress),
                                        allowIncremental: true,
                                        ct);
                                    if (usnResult.Success)
                                    {
                                        built = usnResult.Index;
                                        builtUsn = usnResult.State;
                                    }
                                    else
                                    {
                                        usnUnavailableReason = usnResult.Reason ?? "USN 索引不可用。";
                                    }
                                }
                                if (built is null)
                                {
                                    built = FilenameIndex.Build(
                                        fullRoot,
                                        _options.MaxEntries,
                                        _options.MaxDirectories,
                                        _options.MaxDepth,
                                        WrapProgress(fullRoot, progress),
                                        ct);
                                    builtUsn = null;
                                }
                            }
                            catch (OperationCanceledException)
                            {
                                throw;
                            }
                            catch (Exception ex) when (ex is not OutOfMemoryException)
                            {
                                string message = DirectoryLister.FriendlyError(ex);
                                lock (_gate)
                                {
                                    var failed = GetOrCreateRuntimeLocked(fullRoot);
                                    failed.LastError = message;
                                }
                                var direct = FileSearchService.Search(fullRoot, parsed, includeHidden, maxResults, ct: ct);
                                return new IndexWorkerSearchResult(direct, GetState(fullRoot));
                            }
                            try
                            {
                                ct.ThrowIfCancellationRequested();
                                bool saved = false;
                                string? saveError = null;
                                lock (_persistGate)
                                {
                                    try
                                    {
                                        built.Save(_options.IndexDirectory);
                                        saved = true;
                                        if (builtUsn is not null)
                                        {
                                            try
                                            {
                                                builtUsn.Save(_options.IndexDirectory);
                                            }
                                            catch (Exception ex) when (ex is not OutOfMemoryException)
                                            {
                                                UsnState.DeleteSidecar(fullRoot, _options.IndexDirectory);
                                                saveError = "USN 状态保存失败：" + ex.Message;
                                            }
                                        }
                                        else
                                        {
                                            UsnState.DeleteSidecar(fullRoot, _options.IndexDirectory);
                                        }
                                    }
                                    catch (Exception ex) when (ex is not OutOfMemoryException)
                                    {
                                        saveError = "索引保存失败：" + ex.Message;
                                    }
                                }
                                lock (_gate)
                                {
                                    var runtime = GetOrCreateRuntimeLocked(fullRoot);
                                    var previousIndex = runtime.Index;
                                    var created = built!;
                                    builtEntryCount = created.EntryCount;
                                    runtime.Index = created;
                                    built = null;
                                    previousIndex?.Dispose();
                                    index = created.Acquire();
                                    runtime.Persisted = saved;
                                    if (saved) runtime.LastPersistTicks = Environment.TickCount64;
                                    runtime.LastError = saveError;
                                    runtime.CacheWarning = null;
                                    runtime.Usn = builtUsn;
                                    runtime.UsnAvailable = builtUsn is not null;
                                    runtime.UsnUnavailableReason = builtUsn is not null ? null : usnUnavailableReason;
                                    runtime.LastUsnSyncTicks = builtUsn?.SyncedAtUtcTicks ?? 0;
                                    runtime.LastUsedTick = Environment.TickCount64;
                                    runtime.LastValidatedTicks = 0;
                                    runtime.PendingUsnRefresh = false;
                                    runtime.LastUsnRefreshTick = 0;
                                    runtime.Overlay = FilenameIndexOverlay.Empty;
                                    runtime.LastOverlayCompactTick = Environment.TickCount64;
                                    StartWatcherLocked(runtime);
                                    runtime.LastValidatedTicks = DateTime.UtcNow.Ticks;
                                    EnforceCacheLimitsLocked();
                                }
                                builtInThisCall = true;
                            }
                            finally
                            {
                                built?.Dispose();
                            }
                            if (builtEntryCount > 0) ScheduleMemoryCompactIfLarge(builtEntryCount);
                        }
                    }
                }
                finally
                {
                    gate.Release();
                }
            }

            ct.ThrowIfCancellationRequested();
            bool watcherFresh = false;
            bool watcherUnvalidated = false;
            bool dirtyOnly = false;
            bool usnOverlayEligible = false;
            lock (_gate)
            {
                if (_roots.TryGetValue(fullRoot, out var runtime) && runtime.Index is not null)
                {
                    dirtyOnly = runtime.Watcher is not null && !runtime.DirtyFull && runtime.DirtyFolders.Count > 0;
                    watcherUnvalidated = runtime.Watcher is not null && runtime.LastValidatedTicks == 0;
                    watcherFresh = runtime.Watcher is not null && !runtime.DirtyFull && runtime.DirtyFolders.Count == 0 &&
                        runtime.LastValidatedTicks > 0 && runtime.LastValidatedTicks >= runtime.WatcherStartedTicks &&
                        index is not null && runtime.Index.SharesImageWith(index);
                    usnOverlayEligible = (runtime.Usn is not null || runtime.UsnCapable) && !index!.Truncated && !dirtyOnly;
                }
            }
            bool stale = !builtInThisCall && (requiresInitialValidation || watcherUnvalidated || dirtyOnly || index!.Truncated ||
                !(index.IsFresh(DateTime.UtcNow, _options.Ttl) || watcherFresh));
            if (stale)
            {
                // Correctness before answering for initial/truncated/stale cases. USN roots with a complete snapshot use
                // the O(delta) overlay catch-up (no 2M snapshot rebuild); only rejected/truncated scanners fall back to
                // a full refresh. Once validated, watcher dirtiness is handled asynchronously below.
                try
                {
                    if (usnOverlayEligible)
                        CatchUpUsnAsync(fullRoot, ct).GetAwaiter().GetResult();
                    else
                        RefreshForSearchAsync(fullRoot, full: !dirtyOnly, progress, ct).GetAwaiter().GetResult();
                    FilenameIndex? refreshedLease = null;
                    lock (_gate)
                    {
                        if (_roots.TryGetValue(fullRoot, out var refreshed) && refreshed.Index is not null)
                        {
                            refreshed.LastUsedTick = Environment.TickCount64;
                            refreshedLease = refreshed.Index.Acquire();
                        }
                    }
                    if (refreshedLease is not null)
                    {
                        index?.Dispose();
                        index = refreshedLease;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Keep the loaded snapshot as a last-resort fallback; the refresh failure is recorded on the root.
                }
            }

            FilenameIndexOverlay overlay = GetOverlay(fullRoot);
            SearchOutcome outcome;
            try
            {
                outcome = FileSearchService.SearchIndex(index!, parsed, includeHidden, maxResults, sw.Elapsed, overlay, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                outcome = FileSearchService.Search(fullRoot, parsed, includeHidden, maxResults, ct: ct);
            }

            bool pendingUsn = false;
            lock (_gate)
            {
                if (_roots.TryGetValue(fullRoot, out var runtime) && (runtime.Usn is not null || runtime.UsnCapable) && runtime.PendingUsnRefresh)
                    pendingUsn = true;
            }
            if (!builtInThisCall && pendingUsn && outcome.Hits.Count == 0)
            {
                // A new/renamed file may not be in the overlay yet. Zero hits are the only case where a stale answer
                // is likely to be a visible false negative, so replay the tiny journal delta synchronously just then.
                try
                {
                    CatchUpUsnAsync(fullRoot, ct).GetAwaiter().GetResult();
                    FilenameIndex? refreshedLease = null;
                    lock (_gate)
                    {
                        if (_roots.TryGetValue(fullRoot, out var refreshed) && refreshed.Index is not null)
                        {
                            refreshed.LastUsedTick = Environment.TickCount64;
                            refreshedLease = refreshed.Index.Acquire();
                        }
                    }
                    if (refreshedLease is not null)
                    {
                        index?.Dispose();
                        index = refreshedLease;
                    }
                    overlay = GetOverlay(fullRoot);
                    outcome = FileSearchService.SearchIndex(index!, parsed, includeHidden, maxResults, sw.Elapsed, overlay, ct);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Keep the previous complete snapshot result.
                }
            }
            return new IndexWorkerSearchResult(outcome, GetState(fullRoot));
        }
        finally
        {
            index?.Dispose();
        }
    }

    FilenameIndexOverlay GetOverlay(string fullRoot)
    {
        lock (_gate)
            return _roots.TryGetValue(fullRoot, out var runtime) ? runtime.Overlay : FilenameIndexOverlay.Empty;
    }

    // ---- Refresh ---------------------------------------------------------------------------------------

    /// <summary>Requests a refresh for <paramref name="root"/> and waits for that refresh job to finish.</summary>
    public Task<IndexWorkerRefreshResult> RefreshAsync(
        string root,
        bool full = true,
        IProgress<IndexBuildProgress>? progress = null,
        CancellationToken ct = default) =>
        EnqueueRefreshAsync(root, full, progress, persist: true, deltaOnly: false, ct);

    /// <summary>
    /// Query-path catch-up: refresh the in-memory snapshot but defer the multi-second persistence of the index and
    /// USN sidecar to a background task so opening search stays fast.
    /// </summary>
    Task<IndexWorkerRefreshResult> RefreshForSearchAsync(
        string root,
        bool full,
        IProgress<IndexBuildProgress>? progress,
        CancellationToken ct) =>
        EnqueueRefreshAsync(root, full, progress, persist: false, deltaOnly: false, ct);

    /// <summary>O(delta) USN overlay catch-up used for initial validation/zero-hit queries when a sidecar exists.</summary>
    Task<IndexWorkerRefreshResult> CatchUpUsnAsync(string root, CancellationToken ct) =>
        EnqueueRefreshAsync(root, full: false, progress: null, persist: false, deltaOnly: true, ct);

    async Task<IndexWorkerRefreshResult> EnqueueRefreshAsync(
        string root,
        bool full,
        IProgress<IndexBuildProgress>? progress,
        bool persist,
        bool deltaOnly,
        CancellationToken ct)
    {
        ThrowIfDisposed();
        string fullRoot = PathUtil.NormalizeOrThrow(root);
        Touch();
        var job = new RefreshJob
        {
            Root = fullRoot,
            Full = full,
            DeltaOnly = deltaOnly,
            Persist = persist,
            Background = false,
            Completion = new TaskCompletionSource<IndexWorkerRefreshResult>(TaskCreationOptions.RunContinuationsAsynchronously),
            Cancellation = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token),
            Progress = progress,
        };
        lock (_gate)
        {
            job.Generation = _trimGeneration;
            _pendingRefreshCounts[fullRoot] = _pendingRefreshCounts.GetValueOrDefault(fullRoot) + 1;
            _refreshQueue.Enqueue(job);
            EnsureRefreshThreadLocked();
            _refreshSignal.Set();
        }
        using var registration = ct.Register(static state => { try { ((CancellationTokenSource)state!).Cancel(); } catch { } }, job.Cancellation);
        try
        {
            return await job.Completion.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { job.Cancellation.Cancel(); } catch { }
            throw;
        }
    }

    void ScheduleBackgroundFullRefresh(string root)
    {
        lock (_gate)
        {
            if (_disposed != 0) return;
            if (_pendingRefreshCounts.TryGetValue(root, out int pending) && pending > 0) return;
            var job = new RefreshJob
            {
                Root = root,
                Full = true,
                Background = true,
                Completion = new TaskCompletionSource<IndexWorkerRefreshResult>(TaskCreationOptions.RunContinuationsAsynchronously),
                Cancellation = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token),
                Generation = _trimGeneration,
            };
            _pendingRefreshCounts[root] = 1;
            _refreshQueue.Enqueue(job);
            EnsureRefreshThreadLocked();
            _refreshSignal.Set();
        }
    }

    void ScheduleBackgroundUsnDelta(string root)
    {
        lock (_gate)
        {
            if (_disposed != 0) return;
            if (_pendingRefreshCounts.TryGetValue(root, out int pending) && pending > 0) return;
            if (!_roots.TryGetValue(root, out var runtime) || (runtime.Usn is null && !runtime.UsnCapable) || runtime.Index is null) return;
            var job = new RefreshJob
            {
                Root = root,
                Full = false,
                DeltaOnly = true,
                Persist = false,
                Background = true,
                Completion = new TaskCompletionSource<IndexWorkerRefreshResult>(TaskCreationOptions.RunContinuationsAsynchronously),
                Cancellation = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token),
                Generation = _trimGeneration,
            };
            _pendingRefreshCounts[root] = 1;
            _refreshQueue.Enqueue(job);
            EnsureRefreshThreadLocked();
            _refreshSignal.Set();
        }
    }

    void ScheduleBackgroundIncrementalRefresh(string root)
    {
        lock (_gate)
        {
            if (_disposed != 0) return;
            if (_pendingRefreshCounts.TryGetValue(root, out int pending) && pending > 0) return;
            if (!_roots.TryGetValue(root, out var runtime)) return;
            if (runtime.Index is null && !runtime.DirtyFull && runtime.DirtyFolders.Count == 0) return;
            var job = new RefreshJob
            {
                Root = root,
                Full = false,
                Persist = false,
                Background = true,
                Completion = new TaskCompletionSource<IndexWorkerRefreshResult>(TaskCreationOptions.RunContinuationsAsynchronously),
                Cancellation = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token),
                Generation = _trimGeneration,
            };
            _pendingRefreshCounts[root] = 1;
            _refreshQueue.Enqueue(job);
            EnsureRefreshThreadLocked();
            _refreshSignal.Set();
        }
    }

    void EnsureRefreshThreadLocked()
    {
        if (_refreshThread is not null) return;
        _refreshThread = new Thread(RefreshLoop)
        {
            IsBackground = true,
            Name = "Awaf.Index.Refresh",
        };
        try { _refreshThread.Priority = ThreadPriority.BelowNormal; } catch { }
        _refreshThread.Start();
    }

    void RefreshLoop()
    {
        while (true)
        {
            RefreshJob? job;
            lock (_gate)
            {
                if (_refreshQueue.Count == 0)
                {
                    if (_disposed != 0) return;
                    _currentJob = null;
                    job = null;
                }
                else
                {
                    job = _refreshQueue.Dequeue();
                    _currentJob = job;
                }
            }
            if (job is null)
            {
                _refreshSignal.WaitOne(1000);
                continue;
            }
            ProcessJob(job);
            if (Volatile.Read(ref _disposed) != 0 && _refreshQueue.Count == 0) return;
        }
    }

    void ProcessJob(RefreshJob job)
    {
        IndexRootState state;
        bool doFull = true;
        bool noop = false;
        bool trimSkipped = false;
        string[] dirtyFolders = [];
        FilenameIndex? snapshot = null;
        CancellationToken jobToken = job.Cancellation.Token;
        try
        {
            if (jobToken.IsCancellationRequested)
            {
                job.Completion.TrySetCanceled(jobToken);
                return;
            }
            UsnState? usnState = null;
            lock (_gate)
            {
                doFull = job.Full;
                dirtyFolders = [];
                snapshot = null;
                if (_roots.TryGetValue(job.Root, out var runtime))
                {
                    snapshot = runtime.Index?.Acquire();
                    usnState = runtime.Usn;
                    if (doFull || runtime.DirtyFull || runtime.Index is null)
                    {
                        doFull = true;
                        runtime.DirtyFull = false;
                        runtime.DirtyFolders.Clear();
                    }
                    else if (runtime.DirtyFolders.Count > 0)
                    {
                        dirtyFolders = [.. runtime.DirtyFolders];
                        runtime.DirtyFolders.Clear();
                    }
                    else
                    {
                        dirtyFolders = [];
                    }
                }
                else if (!doFull)
                {
                    // Nothing to incrementally update.
                    noop = true;
                }
            }

            if (noop)
            {
                if (!job.Full) WarmLoadPersisted(job.Root);
                FinishRefreshJob(job);
                job.Completion.TrySetResult(new IndexWorkerRefreshResult(GetState(job.Root), false));
                return;
            }
            if (job.Generation != Volatile.Read(ref _trimGeneration) && job.Background)
            {
                FinishRefreshJob(job);
                job.Completion.TrySetResult(new IndexWorkerRefreshResult(GetState(job.Root), true));
                return;
            }

            if (job.UnloadUsn)
            {
                state = UnloadUsnIdle(job);
                FinishRefreshJob(job);
                job.Completion.TrySetResult(new IndexWorkerRefreshResult(GetState(job.Root), false));
                return;
            }

            if (job.DeltaOnly && !doFull && snapshot is not null && (usnState is not null || IsUsnCapable(job.Root)))
            {
                state = ApplyUsnDeltaInMemory(job, snapshot, usnState);
                trimSkipped = job.Generation != Volatile.Read(ref _trimGeneration) && job.Background;
                FinishRefreshJob(job);
                state = GetState(job.Root);
                job.Completion.TrySetResult(new IndexWorkerRefreshResult(state, trimSkipped));
                if (!job.Background)
                {
                    try { RefreshCompleted?.Invoke(job.Root, state); }
                    catch { }
                }
                return;
            }

            if (doFull)
            {
                state = RefreshFull(job, snapshot, usnState, persist: job.Persist);
            }
            else if (snapshot is not null && (dirtyFolders.Length > 0 || usnState is not null))
            {
                // Explicit incremental refresh (full:false) must also advance through the USN journal even
                // when no watcher dirtied a folder, so persisted checkpoints catch up deterministically.
                state = RefreshIncremental(job, snapshot, dirtyFolders, usnState);
            }
            else
            {
                state = GetState(job.Root);
            }
            trimSkipped = job.Generation != Volatile.Read(ref _trimGeneration) && job.Background;
            FinishRefreshJob(job);
            state = GetState(job.Root);
            job.Completion.TrySetResult(new IndexWorkerRefreshResult(state, trimSkipped));
            try { RefreshCompleted?.Invoke(job.Root, state); }
            catch { }
        }
        catch (OperationCanceledException)
        {
            RestoreDirtyFolders(job.Root, doFull, dirtyFolders);
            FinishRefreshJob(job);
            job.Completion.TrySetCanceled(jobToken);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            RestoreDirtyFolders(job.Root, doFull, dirtyFolders);
            string message = DirectoryLister.FriendlyError(ex);
            lock (_gate)
            {
                // Preserve the failure even when no runtime existed yet (for example a refresh of a missing root).
                GetOrCreateRuntimeLocked(job.Root).LastError = message;
            }
            FinishRefreshJob(job);
            IndexRootState failed = GetState(job.Root);
            job.Completion.TrySetResult(new IndexWorkerRefreshResult(failed, false));
            try { RefreshCompleted?.Invoke(job.Root, failed); }
            catch { }
        }
        finally
        {
            snapshot?.Dispose();
            FinishRefreshJob(job);
        }
    }

    bool IsUsnCapable(string root)
    {
        lock (_gate)
            return _roots.TryGetValue(root, out var runtime) && runtime.UsnCapable;
    }

    IndexRootState UnloadUsnIdle(RefreshJob job)
    {
        CancellationToken ct = job.Cancellation.Token;
        lock (_usnGate)
        {
            FilenameIndex? snapshot = null;
            try
            {
                UsnState? usn;
                FilenameIndexOverlay overlay;
                bool dirty;
                bool persisted;
                lock (_gate)
                {
                    if (!_roots.TryGetValue(job.Root, out var runtime) || runtime.Index is null)
                        return GetStateLocked(job.Root, DateTime.UtcNow);
                    if (runtime.Usn is null || !runtime.UsnCapable)
                    {
                        runtime.UnloadUsnAfterPersist = false;
                        return GetStateLocked(job.Root, DateTime.UtcNow);
                    }
                    snapshot = runtime.Index.Acquire();
                    usn = runtime.Usn;
                    overlay = runtime.Overlay;
                    dirty = runtime.UsnStateDirty || !overlay.IsEmpty;
                    persisted = runtime.Persisted;
                }
                if (!overlay.IsEmpty)
                {
                    FilenameIndex compacted = snapshot.ApplyDelta(overlay.ToDelta(), DateTime.UtcNow, _options.MaxEntries);
                    return CommitRefreshedIndex(job, compacted, usn, null);
                }
                if (dirty || !persisted)
                {
                    // Background persist will clear Usn only after the snapshot+sidecar pair is safely on disk.
                    ScheduleBackgroundPersist(job.Root);
                    return GetState(job.Root);
                }
                lock (_gate)
                {
                    if (_roots.TryGetValue(job.Root, out var runtime) && ReferenceEquals(runtime.Usn, usn))
                    {
                        runtime.Usn = null;
                        runtime.UsnAvailable = false;
                        runtime.UsnUnavailableReason = "USN 状态已按需卸载，下次文件变动时自动从边车加载。";
                        runtime.UsnStateDirty = false;
                        runtime.UnloadUsnAfterPersist = false;
                    }
                    return GetStateLocked(job.Root, DateTime.UtcNow);
                }
            }
            finally
            {
                snapshot?.Dispose();
            }
        }
    }

    /// <summary>
    /// Applies a USN journal delta in place to the FileId map and publishes a small immutable overlay. No snapshot
    /// copy, no 2M-entry dictionary copy, no persistence on each change; the overlay is periodically compacted into
    /// a fresh base snapshot and persisted off the query path.
    /// </summary>
    IndexRootState ApplyUsnDeltaInMemory(RefreshJob job, FilenameIndex snapshot, UsnState? passedUsn)
    {
        CancellationToken ct = job.Cancellation.Token;
        bool needsFullRebuild = false;
        lock (_usnGate)
        {
            UsnState? usn = passedUsn;
            if (usn is null)
            {
                // Lazy reload after idle unload; the persisted snapshot and sidecar were written as a matching pair.
                lock (_gate)
                {
                    if (_disposed != 0 || !_roots.TryGetValue(job.Root, out var runtime) || runtime.Index is null ||
                        !runtime.UsnCapable)
                        return GetStateLocked(job.Root, DateTime.UtcNow);
                    if (runtime.Usn is not null) usn = runtime.Usn;
                }
                if (usn is null)
                {
                    UsnState? loaded = UsnState.TryLoad(job.Root, _options.IndexDirectory, out string loadError);
                    if (loaded is null)
                    {
                        needsFullRebuild = true;
                    }
                    else
                    {
                        usn = loaded;
                        lock (_gate)
                        {
                            if (_roots.TryGetValue(job.Root, out var runtime))
                            {
                                runtime.Usn = loaded;
                                runtime.UsnAvailable = true;
                                runtime.UsnUnavailableReason = null;
                            }
                        }
                    }
                }
            }
            if (needsFullRebuild)
                return RefreshFull(job, snapshot, previousUsn: null, allowIncremental: false, persist: true);
            UsnDeltaReadResult read = NtfsUsnIndex.TryReadIncrementalDeltaInPlace(job.Root, usn!, ct);
            if (read.Status == UsnOpenStatus.Unavailable)
            {
                lock (_gate)
                {
                    if (_roots.TryGetValue(job.Root, out var failed))
                    {
                        failed.LastError = read.Reason;
                        failed.PendingUsnRefresh = false;
                    }
                    return GetStateLocked(job.Root, DateTime.UtcNow);
                }
            }
            if (read.Status == UsnOpenStatus.NeedsFullRebuild)
            {
                // The in-place map may be partially mutated; discard it so no background persistence can save it.
                lock (_gate)
                {
                    if (_roots.TryGetValue(job.Root, out var runtime) && ReferenceEquals(runtime.Usn, usn))
                    {
                        runtime.Usn = null;
                        runtime.UsnAvailable = false;
                        runtime.UsnUnavailableReason = read.Reason ?? "USN 增量失败，需要重建。";
                    }
                }
                needsFullRebuild = true;
            }
            else
            {
                FilenameIndexOverlay overlay;
                bool compact;
                lock (_gate)
                {
                    if (_disposed != 0 || !_roots.TryGetValue(job.Root, out var runtime) ||
                        runtime.Index is null || !ReferenceEquals(runtime.Usn, usn))
                    {
                        return GetStateLocked(job.Root, DateTime.UtcNow);
                    }
                    overlay = runtime.Overlay;
                    if (read.Delta is { } delta && (delta.Removals.Count > 0 || delta.Upserts.Count > 0))
                        overlay = overlay.Apply(delta);
                    compact = !overlay.IsEmpty &&
                        (overlay.Count >= 25_000 || Environment.TickCount64 - runtime.LastOverlayCompactTick >= 600_000);
                    if (!compact)
                    {
                        runtime.Overlay = overlay;
                        runtime.PendingUsnRefresh = false;
                        runtime.LastUsnRefreshTick = Environment.TickCount64;
                        runtime.LastValidatedTicks = DateTime.UtcNow.Ticks;
                        runtime.LastError = null;
                        runtime.UsnCapable = true;
                        if (read.Delta is { } applied && (applied.Removals.Count > 0 || applied.Upserts.Count > 0))
                            runtime.UsnStateDirty = true;
                        return GetStateLocked(job.Root, DateTime.UtcNow);
                    }
                }

                FilenameIndex compacted = snapshot.ApplyDelta(overlay.ToDelta(), DateTime.UtcNow, _options.MaxEntries);
                IndexRootState compactedState = CommitRefreshedIndex(job, compacted, usn, null);
                lock (_gate)
                {
                    if (_roots.TryGetValue(job.Root, out var runtime))
                        runtime.LastOverlayCompactTick = Environment.TickCount64;
                }
                return compactedState;
            }
        }
        if (needsFullRebuild)
            return RefreshFull(job, snapshot, previousUsn: null, allowIncremental: false, persist: true);
        return GetState(job.Root);
    }

    /// <summary>
    /// Loads a persisted snapshot + USN sidecar into the worker cache without rebuilding or validating it (used by
    /// warm-up). The first query still catches up/validates before answering.
    /// </summary>
    void WarmLoadPersisted(string root)
    {
        SemaphoreSlim gate = _rootGates.GetOrAdd(root, static _ => new SemaphoreSlim(1, 1));
        if (!gate.Wait(0)) return;
        try
        {
            lock (_gate)
            {
                if (_disposed != 0 || (_roots.TryGetValue(root, out var existing) && existing.Index is not null)) return;
            }
            FilenameIndex? loaded = null;
            try { loaded = FilenameIndex.TryLoad(root, _options.IndexDirectory, out _); }
            catch { loaded = null; }
            if (loaded is null) return;
            bool transferred = false;
            try
            {
                string? usnReason = null;
                bool usnCapable = false;
                if (!_options.EnableUsn)
                {
                    usnReason = "已通过 --no-usn 禁用。";
                }
                else if (NtfsUsnIndex.IsCandidateRoot(root, out string candidateReason))
                {
                    usnCapable = File.Exists(UsnState.SidecarPathForRoot(root, _options.IndexDirectory));
                    usnReason = usnCapable ? null : "USN 状态文件不存在。";
                }
                else
                {
                    usnReason = candidateReason;
                }
                lock (_gate)
                {
                    if (_disposed != 0) return;
                    var runtime = GetOrCreateRuntimeLocked(root);
                    if (runtime.Index is not null) return;
                    runtime.Index = loaded;
                    transferred = true;
                    runtime.Persisted = true;
                    runtime.LastError = null;
                    runtime.CacheWarning = null;
                    runtime.Usn = null;
                    runtime.UsnCapable = usnCapable;
                    runtime.UsnAvailable = usnCapable;
                    runtime.UsnUnavailableReason = usnReason;
                    runtime.UsnStateDirty = false;
                    runtime.UnloadUsnAfterPersist = false;
                    runtime.LastUsnSyncTicks = 0;
                    runtime.LastUsedTick = Environment.TickCount64;
                    runtime.LastValidatedTicks = 0;
                    runtime.PendingUsnRefresh = false;
                    runtime.LastUsnRefreshTick = Environment.TickCount64;
                    runtime.Overlay = FilenameIndexOverlay.Empty;
                    runtime.LastOverlayCompactTick = Environment.TickCount64;
                    StartWatcherLocked(runtime);
                    EnforceCacheLimitsLocked();
                }
            }
            finally
            {
                if (!transferred) loaded?.Dispose();
            }
        }
        finally
        {
            try { gate.Release(); } catch { }
        }
    }

    void RestoreDirtyFolders(string root, bool wasFull, string[] dirtyFolders)
    {
        // Only incremental jobs clear a dirty set they did not finish; restore it so a cancelled/failed update is
        // retried on the next debounce instead of silently dropping watcher changes.
        if (wasFull || dirtyFolders.Length == 0) return;
        lock (_gate)
        {
            if (_disposed != 0 || !_roots.TryGetValue(root, out var runtime)) return;
            foreach (string folder in dirtyFolders) runtime.DirtyFolders.Add(folder);
            ArmWatchTimerLocked(runtime, _options.WatchDebounceMs);
        }
    }

    IndexRootState RefreshFull(RefreshJob job, FilenameIndex? previousIndex = null, UsnState? previousUsn = null, bool allowIncremental = true, bool persist = true)
    {
        var progress = WrapProgress(job.Root, job.Progress);
        CancellationToken ct = job.Cancellation.Token;
        FilenameIndex? built = null;
        bool committed = false;
        try
        {
            UsnState? newUsn = null;
            string? usnUnavailableReason;
            bool usnAttempted = false;
            if (!_options.EnableUsn)
            {
                usnUnavailableReason = "已通过 --no-usn 禁用。";
            }
            else if (NtfsUsnIndex.IsCandidateRoot(job.Root, out string candidateReason))
            {
                usnAttempted = true;
                usnUnavailableReason = null;
            }
            else
            {
                usnUnavailableReason = candidateReason;
            }
            if (usnAttempted)
            {
                UsnIndexUpdate usnResult = NtfsUsnIndex.TryBuildOrSync(
                    job.Root,
                    allowIncremental ? previousIndex : null,
                    allowIncremental ? previousUsn : null,
                    _options.MaxEntries,
                    _options.MaxDirectories,
                    _options.MaxDepth,
                    progress,
                    allowIncremental,
                    ct);
                if (usnResult.Success)
                {
                    built = usnResult.Index!;
                    newUsn = usnResult.State;
                }
                else
                {
                    usnUnavailableReason = usnResult.Reason ?? "USN 索引不可用。";
                    built = FilenameIndex.Build(
                        job.Root,
                        _options.MaxEntries,
                        _options.MaxDirectories,
                        _options.MaxDepth,
                        progress,
                        ct);
                    newUsn = null;
                }
            }
            else
            {
                built = FilenameIndex.Build(
                    job.Root,
                    _options.MaxEntries,
                    _options.MaxDirectories,
                    _options.MaxDepth,
                    progress,
                    ct);
            }
            ct.ThrowIfCancellationRequested();
            bool saved = false;
            string? saveError = null;
            // First-time or truncated rebuilds persist synchronously so a follow-up launch does not rebuild again.
            // Query-time incremental catch-up persists off the query path in the background instead of stalling search
            // for the ~2 s it takes to serialize a 150 MB index + USN sidecar.
            bool saveNow = persist || previousIndex is null || previousIndex.Truncated;
            if (saveNow && job.Generation == Volatile.Read(ref _trimGeneration))
            {
                lock (_persistGate)
                {
                    try
                    {
                        built.Save(_options.IndexDirectory);
                        saved = true;
                        if (newUsn is not null)
                        {
                            try
                            {
                                newUsn.Save(_options.IndexDirectory);
                            }
                            catch (Exception ex) when (ex is not OutOfMemoryException)
                            {
                                UsnState.DeleteSidecar(job.Root, _options.IndexDirectory);
                                saveError = "USN 状态保存失败：" + ex.Message;
                            }
                        }
                        else
                        {
                            UsnState.DeleteSidecar(job.Root, _options.IndexDirectory);
                        }
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        saveError = "索引保存失败：" + ex.Message;
                    }
                }
            }
            IndexRootState state;
            lock (_gate)
            {
                if (job.Generation != _trimGeneration && job.Background)
                {
                    state = GetStateLocked(job.Root, DateTime.UtcNow);
                    return state;
                }
                if (Volatile.Read(ref _disposed) != 0)
                {
                    state = GetStateLocked(job.Root, DateTime.UtcNow);
                    return state;
                }
                var runtime = GetOrCreateRuntimeLocked(job.Root);
                var previous = runtime.Index;
                runtime.Index = built;
                committed = true;
                previous?.Dispose();
                runtime.Persisted = saved || (!saveNow && runtime.Persisted);
                runtime.UsnCapable = newUsn is not null;
                runtime.UsnStateDirty = newUsn is not null && !saved;
                runtime.UnloadUsnAfterPersist = false;
                if (saved) runtime.LastPersistTicks = Environment.TickCount64;
                runtime.LastError = saveError;
                runtime.CacheWarning = null;
                runtime.Usn = newUsn;
                runtime.UsnAvailable = newUsn is not null;
                runtime.UsnUnavailableReason = newUsn is not null ? null : usnUnavailableReason;
                runtime.LastUsnSyncTicks = newUsn?.SyncedAtUtcTicks ?? 0;
                runtime.LastUsedTick = Environment.TickCount64;
                StartWatcherLocked(runtime);
                runtime.LastValidatedTicks = DateTime.UtcNow.Ticks;
                runtime.PendingUsnRefresh = false;
                runtime.LastUsnRefreshTick = Environment.TickCount64;
                runtime.Overlay = FilenameIndexOverlay.Empty;
                runtime.LastOverlayCompactTick = Environment.TickCount64;
                state = GetStateLocked(job.Root, DateTime.UtcNow);
                EnforceCacheLimitsLocked();
            }
            if (!saveNow) ScheduleBackgroundPersist(job.Root);
            ScheduleMemoryCompactIfLarge(state.EntryCount);
            return state;
        }
        finally
        {
            if (!committed) built?.Dispose();
        }
    }

    IndexRootState RefreshIncremental(RefreshJob job, FilenameIndex snapshot, string[] dirtyFolders, UsnState? usnState = null)
    {
        var progress = WrapProgress(job.Root, job.Progress);
        CancellationToken ct = job.Cancellation.Token;
        if (_options.EnableUsn && usnState is not null && NtfsUsnIndex.IsCandidateRoot(job.Root, out _))
        {
            UsnIndexUpdate usnResult = NtfsUsnIndex.TryBuildOrSync(
                job.Root,
                snapshot,
                usnState,
                _options.MaxEntries,
                _options.MaxDirectories,
                _options.MaxDepth,
                progress,
                allowIncremental: true,
                ct);
            if (usnResult.Success)
            {
                return CommitRefreshedIndex(job, usnResult.Index!, usnResult.State, usnAvailableReason: null);
            }
            // Journal changed/wrapped/unavailable: escalate to a full USN or BFS rebuild.
            return RefreshFull(job, snapshot, usnState, allowIncremental: false, persist: job.Persist);
        }
        FilenameIndex updated = snapshot.RescanDirectories(
            dirtyFolders,
            _options.MaxEntries,
            _options.MaxDirectories,
            _options.MaxDepth,
            progress,
            ct);
        return CommitRefreshedIndex(job, updated, newUsn: null, usnAvailableReason: usnState is null ? null : "USN 状态不可用。");
    }

    IndexRootState CommitRefreshedIndex(RefreshJob job, FilenameIndex updated, UsnState? newUsn, string? usnAvailableReason)
    {
        bool committed = false;
        try
        {
            job.Cancellation.Token.ThrowIfCancellationRequested();
            bool saved = false;
            string? saveError = null;
            bool saveNow = job.Persist;
            if (saveNow && job.Generation == Volatile.Read(ref _trimGeneration))
            {
                lock (_persistGate)
                {
                    try
                    {
                        updated.Save(_options.IndexDirectory);
                        saved = true;
                        if (newUsn is not null)
                        {
                            try
                            {
                                newUsn.Save(_options.IndexDirectory);
                            }
                            catch (Exception ex) when (ex is not OutOfMemoryException)
                            {
                                UsnState.DeleteSidecar(job.Root, _options.IndexDirectory);
                                saveError = "USN 状态保存失败：" + ex.Message;
                            }
                        }
                        else
                        {
                            UsnState.DeleteSidecar(job.Root, _options.IndexDirectory);
                        }
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        saveError = "索引保存失败：" + ex.Message;
                    }
                }
            }
            IndexRootState state;
            lock (_gate)
            {
                if (job.Generation != _trimGeneration && job.Background)
                {
                    state = GetStateLocked(job.Root, DateTime.UtcNow);
                    return state;
                }
                if (Volatile.Read(ref _disposed) != 0)
                {
                    state = GetStateLocked(job.Root, DateTime.UtcNow);
                    return state;
                }
                var runtime = GetOrCreateRuntimeLocked(job.Root);
                var previous = runtime.Index;
                runtime.Index = updated;
                committed = true;
                previous?.Dispose();
                runtime.Persisted = saved || (!saveNow && runtime.Persisted);
                runtime.UsnCapable = newUsn is not null || runtime.UsnCapable;
                runtime.UsnStateDirty = newUsn is not null && !saved;
                if (saved) runtime.LastPersistTicks = Environment.TickCount64;
                runtime.LastError = saveError;
                runtime.CacheWarning = null;
                runtime.Usn = newUsn;
                runtime.UsnAvailable = newUsn is not null;
                runtime.UsnUnavailableReason = newUsn is not null ? null : usnAvailableReason;
                runtime.LastUsnSyncTicks = newUsn?.SyncedAtUtcTicks ?? 0;
                runtime.LastUsedTick = Environment.TickCount64;
                StartWatcherLocked(runtime);
                runtime.LastValidatedTicks = DateTime.UtcNow.Ticks;
                runtime.PendingUsnRefresh = false;
                runtime.LastUsnRefreshTick = Environment.TickCount64;
                runtime.Overlay = FilenameIndexOverlay.Empty;
                runtime.LastOverlayCompactTick = Environment.TickCount64;
                state = GetStateLocked(job.Root, DateTime.UtcNow);
                EnforceCacheLimitsLocked();
            }
            if (!saveNow) ScheduleBackgroundPersist(job.Root);
            ScheduleMemoryCompactIfLarge();
            return state;
        }
        finally
        {
            if (!committed) updated.Dispose();
        }
    }

    /// <summary>
    /// Persists the latest in-memory index and USN sidecar off the query path (debounced/coalesced per root).
    /// </summary>
    void ScheduleBackgroundPersist(string root)
    {
        if (_disposed != 0 || !_persistQueued.TryAdd(root, 0)) return;
        _ = Task.Run(async () =>
        {
            FilenameIndex? persistLease = null;
            try
            {
                await Task.Delay(250).ConfigureAwait(false);
                // Coalesce bursts of watcher updates: at most one serialization per root per ~10 seconds.
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    long waitMs;
                    lock (_gate)
                    {
                        if (_disposed != 0 || !_roots.TryGetValue(root, out var runtime) || runtime.Index is null)
                            return;
                        long elapsed = Environment.TickCount64 - runtime.LastPersistTicks;
                        waitMs = runtime.LastPersistTicks > 0 ? Math.Max(0, 10_000 - elapsed) : 0;
                        if (waitMs == 0) break;
                    }
                    if (attempt == 2) break;
                    await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(waitMs, 5000))).ConfigureAwait(false);
                }
                if (_disposed != 0) return;
                lock (_persistGate)
                {
                    lock (_usnGate)
                    {
                        UsnState? usn;
                        lock (_gate)
                        {
                            if (_disposed != 0 || !_roots.TryGetValue(root, out var runtime) || runtime.Index is null)
                                return;
                            // The base snapshot and USN checkpoint must be persisted as one consistent pair; while
                            // overlay deltas are pending the sidecar is ahead of the base snapshot, so defer until
                            // compaction materializes the overlay into a new snapshot.
                            if (!runtime.Overlay.IsEmpty) return;
                            persistLease = runtime.Index.Acquire();
                            usn = runtime.Usn;
                        }
                        FilenameIndex index = persistLease!;
                        bool persistOk = true;
                        try
                        {
                            index.Save(_options.IndexDirectory);
                            if (usn is not null)
                            {
                                try { usn.Save(_options.IndexDirectory); }
                                catch (Exception ex) when (ex is not OutOfMemoryException)
                                {
                                    persistOk = false;
                                    UsnState.DeleteSidecar(root, _options.IndexDirectory);
                                    lock (_gate)
                                    {
                                        if (_roots.TryGetValue(root, out var runtime) &&
                                            runtime.Index is not null && runtime.Index.SharesImageWith(index))
                                        {
                                            runtime.LastError = "USN 状态保存失败：" + ex.Message;
                                            runtime.Persisted = false;
                                        }
                                    }
                                }
                            }
                            else
                            {
                                UsnState.DeleteSidecar(root, _options.IndexDirectory);
                            }
                        }
                        catch (Exception ex) when (ex is not OutOfMemoryException)
                        {
                            persistOk = false;
                            lock (_gate)
                            {
                                if (_roots.TryGetValue(root, out var runtime))
                                {
                                    runtime.LastError = "索引保存失败：" + ex.Message;
                                    runtime.Persisted = false;
                                }
                            }
                        }
                        if (persistOk)
                        {
                            lock (_gate)
                            {
                                if (_roots.TryGetValue(root, out var runtime) &&
                                    runtime.Index is not null && runtime.Index.SharesImageWith(index))
                                {
                                    runtime.Persisted = true;
                                    runtime.LastPersistTicks = Environment.TickCount64;
                                    runtime.UsnStateDirty = false;
                                    if (runtime.UnloadUsnAfterPersist && runtime.Overlay.IsEmpty && runtime.Usn is not null)
                                    {
                                        runtime.Usn = null;
                                        runtime.UsnAvailable = false;
                                        runtime.UsnUnavailableReason = "USN 状态已按需卸载，下次文件变动时自动从边车加载。";
                                        runtime.UnloadUsnAfterPersist = false;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // Persistence is best-effort; in-memory search remains valid and the next save/catch-up retries.
            }
            finally
            {
                persistLease?.Dispose();
                _persistQueued.TryRemove(root, out _);
                ScheduleMemoryCompactIfLarge();
            }
        });
    }

    /// <summary>
    /// Large drive snapshots are rebuilt immutably (entry array + normalized-name buffers). After an incremental
    /// commit the previous snapshot/sidecar copies become LOH garbage; without an explicit compact the worker heap
    /// can climb toward 3 GB even though only ~2 GB is live. Compact only when the heap is actually large and at most
    /// once per ~45 s, off the query/refresh threads.
    /// </summary>
    void ScheduleMemoryCompactIfLarge(int fullBuildEntries = 0)
    {
        if (_disposed != 0) return;
        bool largeBuild = fullBuildEntries >= 100_000;
        if (largeBuild) Interlocked.Exchange(ref _compactForceRequested, 1);
        if (!largeBuild && GC.GetTotalMemory(false) < 384L * 1024 * 1024) return;
        if (Interlocked.Exchange(ref _compactScheduled, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(2000).ConfigureAwait(false);
                if (_disposed != 0) return;
                bool force = Interlocked.Exchange(ref _compactForceRequested, 0) != 0;
                if (!force && Environment.TickCount64 - Interlocked.Read(ref _lastCompactTick) < 45_000) return;
                if (!force && GC.GetTotalMemory(false) < 384L * 1024 * 1024) return;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                try { CompactNativeHeap(); } catch { }
                try { TrimWorkingSetNative(); } catch { }
                Interlocked.Exchange(ref _lastCompactTick, Environment.TickCount64);
            }
            catch
            {
                // Best-effort memory pressure relief.
            }
            finally
            {
                Interlocked.Exchange(ref _compactScheduled, 0);
            }
        });
    }

    void FinishRefreshJob(RefreshJob job)
    {
        if (Interlocked.Exchange(ref job.Finished, 1) != 0) return;
        lock (_gate)
        {
            if (_currentJob == job) _currentJob = null;
            int pending = _pendingRefreshCounts.GetValueOrDefault(job.Root);
            if (pending <= 1) _pendingRefreshCounts.Remove(job.Root);
            else _pendingRefreshCounts[job.Root] = pending - 1;
            if (_disposed == 0 && _roots.TryGetValue(job.Root, out var runtime) &&
                (runtime.DirtyFull || runtime.DirtyFolders.Count > 0 || (runtime.PendingUsnRefresh && (runtime.Usn is not null || runtime.UsnCapable))))
            {
                ArmWatchTimerLocked(runtime, _options.WatchDebounceMs);
            }
            EnforceCacheLimitsLocked();
        }
        try { job.Cancellation.Dispose(); } catch { }
    }

    // ---- Status / trim ---------------------------------------------------------------------------------

    public IReadOnlyList<IndexRootState> GetRootStates()
    {
        lock (_gate)
        {
            DateTime now = DateTime.UtcNow;
            return [.. _roots.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).Select(root => GetStateLocked(root, now))];
        }
    }

    public IndexRootState GetState(string root)
    {
        lock (_gate) return GetStateLocked(root, DateTime.UtcNow);
    }

    /// <summary>Test hook exposing the current owning snapshot wrapper without taking a lease.</summary>
    internal FilenameIndex? GetRootSnapshotForTests(string root)
    {
        lock (_gate)
            return _roots.TryGetValue(root, out var runtime) ? runtime.Index : null;
    }

    public IndexWorkerStatus GetStatus()
    {
        lock (_gate)
        {
            DateTime now = DateTime.UtcNow;
            var states = new List<IndexRootState>(_roots.Count);
            long bytes = 0;
            long lastSync = 0;
            foreach (string root in _roots.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                states.Add(GetStateLocked(root, now));
                if (_roots.TryGetValue(root, out var runtime) && runtime.Index is not null)
                {
                    bytes += runtime.Index.EstimatedMemoryBytes;
                    if (runtime.LastUsnSyncTicks > lastSync) lastSync = runtime.LastUsnSyncTicks;
                }
            }
            return new IndexWorkerStatus(
                Environment.ProcessId,
                _options.IndexDirectory,
                _options.Ttl.TotalSeconds,
                _options.MaxEntries,
                _options.MaxDirectories,
                _options.MaxDepth,
                _options.MaxCachedRoots,
                _options.MaxCachedBytes,
                _roots.Values.Count(r => r.Index is not null),
                bytes,
                GetWorkingSetBytes(),
                states,
                UsnEnabled: _options.EnableUsn,
                LastUsnSyncUtcTicks: lastSync);
        }
    }

    IndexRootState GetStateLocked(string root, DateTime now)
    {
        if (!_roots.TryGetValue(root, out var runtime))
        {
            bool refreshing0 = _pendingRefreshCounts.GetValueOrDefault(root) > 0;
            return new IndexRootState(root, refreshing0 ? "building" : "missing", false, refreshing0, false, 0, 0, 0, false, false, false, 0, null);
        }
        DateTime useNow = now;
        bool watcherFresh = runtime.Watcher is not null && !runtime.DirtyFull && runtime.DirtyFolders.Count == 0 &&
            runtime.LastValidatedTicks > 0 && runtime.LastValidatedTicks >= runtime.WatcherStartedTicks;
        bool fresh = runtime.Index is not null && (runtime.Index.IsFresh(useNow, _options.Ttl) || watcherFresh);
        bool refreshing = _pendingRefreshCounts.GetValueOrDefault(root) > 0;
        int dirtyCount;
        lock (_gate) { dirtyCount = runtime.DirtyFull ? Math.Max(1, runtime.DirtyFolders.Count) : runtime.DirtyFolders.Count; }
        string state = runtime.Index is not null
            ? (fresh ? "fresh" : "stale")
            : (refreshing ? "building" : "missing");
        string engineMode = runtime.Usn is not null || runtime.UsnCapable
            ? "usn"
            : runtime.Watcher is not null ? "watcher" : "scan";
        string? lastError = runtime.LastError;
        if (!string.IsNullOrEmpty(runtime.CacheWarning))
            lastError = string.IsNullOrEmpty(lastError) ? runtime.CacheWarning : lastError + " " + runtime.CacheWarning;
        int entryCount = runtime.Index?.EntryCount ?? 0;
        if (runtime.Index is not null && !runtime.Overlay.IsEmpty)
            entryCount = Math.Max(0, entryCount + runtime.Overlay.Upserts.Count - runtime.Overlay.Removed.Count);
        return new IndexRootState(
            runtime.Root,
            state,
            fresh,
            refreshing,
            runtime.Index is not null,
            runtime.Index?.BuiltAtUtc.Ticks ?? 0,
            entryCount,
            runtime.Index?.DirectoriesScanned ?? 0,
            runtime.Index?.Truncated ?? false,
            runtime.Persisted,
            runtime.Watcher is not null,
            dirtyCount,
            lastError,
            engineMode,
            runtime.UsnAvailable,
            runtime.UsnUnavailableReason,
            runtime.Usn is not null ? runtime.Usn.NextUsn : 0,
            runtime.Usn?.JournalId ?? 0,
            runtime.LastUsnSyncTicks);
    }

    /// <summary>
    /// Releases cached snapshots/watchers, compacts the managed heap and (on Windows) empties the process working set.
    /// The persisted index files stay intact and are reloaded on the next query.
    /// </summary>
    public Task<IndexTrimResult> TrimMemoryAsync(bool trimWorkingSet = true, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        Touch();
        return Task.Run(() => TrimCore(trimWorkingSet, cancelBackground: true), ct);
    }

    IndexTrimResult TrimCore(bool trimWorkingSet, bool cancelBackground)
    {
        int clearedRoots = 0;
        int clearedWatchers = 0;
        lock (_gate)
        {
            _trimGeneration++;
            if (cancelBackground)
            {
                foreach (var queued in _refreshQueue)
                {
                    if (!queued.Background) continue;
                    try { queued.Cancellation.Cancel(); } catch { }
                }
                if (_currentJob is { Background: true } current)
                {
                    try { current.Cancellation.Cancel(); } catch { }
                }
            }
            foreach (var runtime in _roots.Values)
            {
                if (runtime.Index is not null) clearedRoots++;
                var ownedIndex = runtime.Index;
                runtime.Index = null;
                ownedIndex?.Dispose();
                runtime.Persisted = false;
                runtime.LastError = null;
                runtime.CacheWarning = null;
                runtime.Usn = null;
                runtime.UsnAvailable = false;
                runtime.UsnUnavailableReason = null;
                runtime.LastUsnSyncTicks = 0;
                runtime.PendingUsnRefresh = false;
                runtime.Overlay = FilenameIndexOverlay.Empty;
                DisposeWatcherLocked(runtime, ref clearedWatchers);
                runtime.DirtyFolders.Clear();
                runtime.DirtyFull = false;
            }
            _roots.Clear();
        }

        long beforeManaged = GC.GetTotalMemory(false);
        long beforeWorkingSet = GetWorkingSetBytes();
        try
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            CompactNativeHeap();
        }
        catch { }
        if (trimWorkingSet) TrimWorkingSetNative();
        long afterWorkingSet = GetWorkingSetBytes();
        long afterManaged = GC.GetTotalMemory(false);
        return new IndexTrimResult(beforeWorkingSet, afterWorkingSet, beforeManaged, afterManaged, clearedRoots, clearedWatchers);
    }

    // ---- Watchers / incremental dirty tracking ---------------------------------------------------------

    void StartWatcherLocked(RootRuntime runtime)
    {
        if (!_options.EnableWatchers || !OperatingSystem.IsWindows() || runtime.Watcher is not null) return;
        try
        {
            if (!Directory.Exists(runtime.Root)) return;
            var watcher = new FileSystemWatcher(runtime.Root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.CreationTime,
                InternalBufferSize = WatcherBufferBytes,
                Filter = "*",
            };
            watcher.Created += (_, e) => OnWatcherPath(runtime, e.FullPath);
            watcher.Changed += (_, e) => OnWatcherPath(runtime, e.FullPath);
            watcher.Deleted += (_, e) => OnWatcherPath(runtime, e.FullPath);
            watcher.Renamed += (_, e) =>
            {
                OnWatcherPath(runtime, e.OldFullPath);
                OnWatcherPath(runtime, e.FullPath);
            };
            watcher.Error += (_, _) => OnWatcherError(runtime);
            watcher.EnableRaisingEvents = true;
            runtime.Watcher = watcher;
            // The snapshot is not watch-validated until a refresh/catch-up commits while this watcher is running.
            runtime.WatcherStartedTicks = DateTime.UtcNow.Ticks;
            runtime.LastValidatedTicks = 0;
        }
        catch
        {
            // FileSystemWatcher is best-effort; searches still work and stale refreshes still fall back to a full scan.
        }
    }

    void OnWatcherPath(RootRuntime runtime, string fullPath)
    {
        if (Volatile.Read(ref _disposed) != 0 || string.IsNullOrEmpty(fullPath)) return;
        try
        {
            if (PathUtil.IsSameOrDescendant(fullPath, _options.IndexDirectory)) return;
            string relative = Path.GetRelativePath(runtime.Root, fullPath);
            if (relative == ".") relative = "";
            if (relative.StartsWith("..", StringComparison.Ordinal)) return;
            relative = relative.Replace('/', Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar);
            lock (_gate)
            {
                if (_disposed != 0 || !_roots.TryGetValue(runtime.Root, out var current) || !ReferenceEquals(current, runtime)) return;
                if (runtime.Usn is not null || runtime.UsnCapable)
                {
                    // NTFS USN is the authoritative incremental log for drive roots. Watcher bursts only flag the
                    // root; a debounced background job replays the tiny journal delta into an overlay in near real
                    // time (O(delta), no snapshot copy, no synchronous persistence). Queries stay lock-free and fast.
                    runtime.PendingUsnRefresh = true;
                    ArmWatchTimerLocked(runtime, Math.Max(100, _options.WatchDebounceMs));
                    return;
                }
                if (!runtime.DirtyFull)
                {
                    if (runtime.DirtyFolders.Count >= MaxDirtyFolders) runtime.DirtyFull = true;
                    else runtime.DirtyFolders.Add(relative);
                }
                ArmWatchTimerLocked(runtime, _options.WatchDebounceMs);
            }
        }
        catch
        {
            OnWatcherError(runtime);
        }
    }

    void OnWatcherError(RootRuntime runtime)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        lock (_gate)
        {
            if (_disposed != 0 || !_roots.TryGetValue(runtime.Root, out var current) || !ReferenceEquals(current, runtime)) return;
            runtime.DirtyFull = true;
            runtime.DirtyFolders.Clear();
            runtime.LastValidatedTicks = 0;
            // Drop the faulted watcher so the next commit starts a fresh one instead of staying blind.
            int ignored = 0;
            DisposeWatcherLocked(runtime, ref ignored);
            ArmWatchTimerLocked(runtime, _options.WatchDebounceMs);
        }
    }

    void ArmWatchTimerLocked(RootRuntime runtime, int delayMs)
    {
        if (_disposed != 0) return;
        int ms = Math.Max(10, delayMs);
        long due = Environment.TickCount64 + ms;
        // Keep the earliest deadline: under continuous file churn a debounce reset per event would starve updates.
        if (runtime.WatchTimer is not null && runtime.WatchDeadlineTick > 0 && runtime.WatchDeadlineTick <= due) return;
        if (runtime.WatchTimer is null)
        {
            runtime.WatchTimer = new Timer(static state =>
            {
                var (engine, root) = ((IndexWorkerEngine, string))state!;
                engine.OnWatchTimer(root);
            }, (this, runtime.Root), Timeout.Infinite, Timeout.Infinite);
        }
        runtime.WatchDeadlineTick = due;
        try { runtime.WatchTimer.Change(ms, Timeout.Infinite); }
        catch { }
    }

    void OnWatchTimer(string root)
    {
        bool hasDirty = false;
        bool pendingUsn = false;
        lock (_gate)
        {
            if (_disposed != 0 || !_roots.TryGetValue(root, out var runtime)) return;
            runtime.WatchDeadlineTick = 0;
            if (_pendingRefreshCounts.GetValueOrDefault(root) > 0) return; // FinishRefreshJob rearms if work remains.
            hasDirty = runtime.DirtyFull || runtime.DirtyFolders.Count > 0;
            pendingUsn = runtime.PendingUsnRefresh && (runtime.Usn is not null || runtime.UsnCapable);
        }
        if (pendingUsn) ScheduleBackgroundUsnDelta(root);
        else if (hasDirty) ScheduleBackgroundIncrementalRefresh(root);
    }

    void DisposeWatcherLocked(RootRuntime runtime, ref int watcherCount)
    {
        if (runtime.WatchTimer is not null)
        {
            try { runtime.WatchTimer.Dispose(); } catch { }
            runtime.WatchTimer = null;
        }
        runtime.WatchDeadlineTick = 0;
        if (runtime.Watcher is not null)
        {
            watcherCount++;
            try
            {
                runtime.Watcher.EnableRaisingEvents = false;
                runtime.Watcher.Dispose();
            }
            catch { }
            runtime.Watcher = null;
        }
    }

    // ---- Cache limits / helpers ------------------------------------------------------------------------

    RootRuntime GetOrCreateRuntimeLocked(string root)
    {
        if (!_roots.TryGetValue(root, out var runtime))
        {
            runtime = new RootRuntime { Root = root };
            _roots[root] = runtime;
        }
        return runtime;
    }

    void EnforceCacheLimitsLocked()
    {
        while (true)
        {
            int loadedCount = 0;
            long totalBytes = 0;
            RootRuntime? onlyLoaded = null;
            foreach (var runtime in _roots.Values)
            {
                if (runtime.Index is null) continue;
                loadedCount++;
                totalBytes += runtime.Index.EstimatedMemoryBytes;
                onlyLoaded = runtime;
            }
            bool overRoots = loadedCount > _options.MaxCachedRoots;
            bool overBytes = totalBytes > _options.MaxCachedBytes;
            if (!overRoots && !overBytes)
            {
                foreach (var runtime in _roots.Values)
                    if (runtime.Index is not null) runtime.CacheWarning = null;
                break;
            }
            if (loadedCount <= 1)
            {
                // A single root that exceeds the byte budget is kept so a successfully built/refreshed index is
                // never silently discarded due to a config mismatch; surface a clear warning instead.
                if (onlyLoaded is not null && overBytes)
                {
                    onlyLoaded.CacheWarning =
                        $"索引估算内存 {totalBytes} 字节超过缓存上限 {_options.MaxCachedBytes} 字节，已保留当前根索引；请提高 --max-cached-bytes 或降低 --max-entries。";
                }
                break;
            }
            RootRuntime? victim = null;
            bool victimPending = false;
            foreach (var runtime in _roots.Values)
            {
                if (runtime.Index is null) continue;
                bool pending = _pendingRefreshCounts.GetValueOrDefault(runtime.Root) > 0;
                if (victim is null ||
                    (!pending && victimPending) ||
                    (pending == victimPending && runtime.LastUsedTick < victim.LastUsedTick))
                {
                    victim = runtime;
                    victimPending = pending;
                }
            }
            if (victim is null) break;
            var victimIndex = victim.Index;
            victim.Index = null;
            victimIndex?.Dispose();
            victim.Persisted = false;
            victim.CacheWarning = null;
            victim.Usn = null;
            victim.UsnAvailable = false;
            victim.UsnUnavailableReason = null;
            victim.LastUsnSyncTicks = 0;
            victim.PendingUsnRefresh = false;
            victim.Overlay = FilenameIndexOverlay.Empty;
            int ignoredWatchers = 0;
            DisposeWatcherLocked(victim, ref ignoredWatchers);
            victim.DirtyFolders.Clear();
            victim.DirtyFull = false;
            if (!victimPending) _roots.Remove(victim.Root);
        }
    }

    IProgress<IndexBuildProgress>? WrapProgress(string root, IProgress<IndexBuildProgress>? caller)
    {
        if (caller is null && ProgressReported is null) return null;
        return new ProgressRelay(value =>
        {
            if (caller is not null)
            {
                try { caller.Report(value); }
                catch { }
            }
            ProgressReported?.Invoke(root, value);
        });
    }

    void Touch()
    {
        Interlocked.Exchange(ref _lastActivityTick, Environment.TickCount64);
        if (_idleTimer is not null && Volatile.Read(ref _disposed) == 0)
        {
            try { _idleTimer.Change(_options.IdleTrim, Timeout.InfiniteTimeSpan); }
            catch { }
        }
    }

    void OnIdleTimer(object? state)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        TimeSpan remaining;
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            if (_activeOperations > 0 || _pendingRefreshCounts.Count > 0)
            {
                try { _idleTimer?.Change(_options.IdleTrim, Timeout.InfiniteTimeSpan); } catch { }
                return;
            }
            long idleMs = Environment.TickCount64 - Interlocked.Read(ref _lastActivityTick);
            double remainingMs = _options.IdleTrim.TotalMilliseconds - idleMs;
            if (remainingMs > 0)
            {
                remaining = TimeSpan.FromMilliseconds(Math.Max(10, remainingMs));
                try { _idleTimer?.Change(remaining, Timeout.InfiniteTimeSpan); } catch { }
                return;
            }
            if (_roots.Count == 0) return;
        }
        try { TrimCore(trimWorkingSet: true, cancelBackground: false); }
        catch { }
    }

    static long GetWorkingSetBytes()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return process.WorkingSet64;
        }
        catch
        {
            return 0;
        }
    }

    static void CompactNativeHeap()
    {
        if (!OperatingSystem.IsWindows()) return;
        try { _ = HeapCompact(GetProcessHeap(), 0); } catch { }
    }

    internal static bool TrimWorkingSetNative()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try { return EmptyWorkingSet(GetCurrentProcess()); }
        catch { return false; }
    }

    void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { _idleTimer?.Dispose(); } catch { }
        try { _usnIdleTimer?.Dispose(); } catch { }
        try { _disposeCts.Cancel(); } catch { }
        List<RefreshJob> queued = [];
        lock (_gate)
        {
            while (_refreshQueue.Count > 0) queued.Add(_refreshQueue.Dequeue());
            if (_currentJob is not null)
            {
                try { _currentJob.Cancellation.Cancel(); } catch { }
            }
        }
        foreach (var job in queued)
        {
            try { job.Cancellation.Cancel(); } catch { }
            job.Completion.TrySetCanceled();
            lock (_gate)
            {
                int pending = _pendingRefreshCounts.GetValueOrDefault(job.Root);
                if (pending <= 1) _pendingRefreshCounts.Remove(job.Root);
                else _pendingRefreshCounts[job.Root] = pending - 1;
            }
            try { job.Cancellation.Dispose(); } catch { }
        }
        try { _refreshSignal.Set(); } catch { }
        Thread? thread = _refreshThread;
        if (thread is not null && thread != Thread.CurrentThread)
        {
            try { thread.Join(2000); } catch { }
        }
        int ignored = 0;
        lock (_gate)
        {
            foreach (var runtime in _roots.Values)
            {
                DisposeWatcherLocked(runtime, ref ignored);
                var ownedIndex = runtime.Index;
                runtime.Index = null;
                ownedIndex?.Dispose();
                runtime.Usn = null;
            }
            _roots.Clear();
            _pendingRefreshCounts.Clear();
        }
        try { _disposeCts.Dispose(); } catch { }
        try { _refreshSignal.Dispose(); } catch { }
        try { _idleTimer?.Dispose(); } catch { }
    }

    // ---- Win32 ----------------------------------------------------------------------------------------

    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();

    [DllImport("psapi.dll", SetLastError = true)]
    static extern bool EmptyWorkingSet(IntPtr hProcess);

    [DllImport("kernel32.dll")]
    static extern IntPtr GetProcessHeap();

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern UIntPtr HeapCompact(IntPtr hHeap, uint flags);
}
