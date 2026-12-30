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
    readonly AutoResetEvent _refreshSignal = new(false);
    readonly CancellationTokenSource _disposeCts = new();
    readonly Timer? _idleTimer;
    Thread? _refreshThread;
    RefreshJob? _currentJob;
    long _lastActivityTick;
    long _trimGeneration;
    int _activeOperations;
    int _disposed;

    public IndexWorkerEngine(IndexWorkerOptions? options = null)
    {
        _options = (options ?? new IndexWorkerOptions()).Clone();
        _options.Validate();
        _lastActivityTick = Environment.TickCount64;
        if (_options.IdleTrim > TimeSpan.Zero)
            _idleTimer = new Timer(OnIdleTimer, null, Timeout.Infinite, Timeout.Infinite);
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
    }

    sealed class RefreshJob
    {
        public required string Root;
        public bool Full;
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
        lock (_gate)
        {
            if (_roots.TryGetValue(fullRoot, out var existing) && existing.Index is not null)
            {
                existing.LastUsedTick = Environment.TickCount64;
                index = existing.Index;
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
                        index = existing.Index;
                    }
                }
                if (index is null)
                {
                    FilenameIndex? loaded = null;
                    try { loaded = FilenameIndex.TryLoad(fullRoot, _options.IndexDirectory, out _); }
                    catch { loaded = null; }

                    if (loaded is not null)
                    {
                        UsnState? loadedUsn = null;
                        string? usnReason;
                        if (!_options.EnableUsn)
                        {
                            usnReason = "已通过 --no-usn 禁用。";
                        }
                        else if (NtfsUsnIndex.IsCandidateRoot(fullRoot, out string candidateReason))
                        {
                            loadedUsn = UsnState.TryLoad(fullRoot, _options.IndexDirectory, out string usnLoadError);
                            usnReason = loadedUsn is null
                                ? (string.IsNullOrEmpty(usnLoadError) ? "USN 状态文件不可用。" : usnLoadError)
                                : null;
                        }
                        else
                        {
                            usnReason = candidateReason;
                        }
                        lock (_gate)
                        {
                            var runtime = GetOrCreateRuntimeLocked(fullRoot);
                            runtime.Index = loaded;
                            runtime.Persisted = true;
                            runtime.LastError = null;
                            runtime.CacheWarning = null;
                            runtime.Usn = loadedUsn;
                            runtime.UsnAvailable = loadedUsn is not null;
                            runtime.UsnUnavailableReason = loadedUsn is not null ? null : usnReason;
                            runtime.LastUsnSyncTicks = loadedUsn?.SyncedAtUtcTicks ?? 0;
                            runtime.LastUsedTick = Environment.TickCount64;
                            StartWatcherLocked(runtime);
                            EnforceCacheLimitsLocked();
                        }
                        index = loaded;
                    }
                    else
                    {
                        FilenameIndex? built = null;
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
                        ct.ThrowIfCancellationRequested();
                        bool saved = false;
                        string? saveError = null;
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
                        lock (_gate)
                        {
                            var runtime = GetOrCreateRuntimeLocked(fullRoot);
                            runtime.Index = built;
                            runtime.Persisted = saved;
                            runtime.LastError = saveError;
                            runtime.CacheWarning = null;
                            runtime.Usn = builtUsn;
                            runtime.UsnAvailable = builtUsn is not null;
                            runtime.UsnUnavailableReason = builtUsn is not null ? null : usnUnavailableReason;
                            runtime.LastUsnSyncTicks = builtUsn?.SyncedAtUtcTicks ?? 0;
                            runtime.LastUsedTick = Environment.TickCount64;
                            StartWatcherLocked(runtime);
                            EnforceCacheLimitsLocked();
                        }
                        index = built;
                        builtInThisCall = true;
                    }
                }
            }
            finally
            {
                gate.Release();
            }
        }

        ct.ThrowIfCancellationRequested();
        bool stale = !builtInThisCall && (index.Truncated || !index.IsFresh(DateTime.UtcNow, _options.Ttl));
        if (stale)
        {
            // Correctness over fast-but-wrong: a stale, truncated or partial snapshot must never be presented as
            // the final answer ("no matches") while a background refresh is still running. That is especially
            // harmful right after files were created outside the app or when a legacy scan snapshot was cut off.
            // Catch up first (USN journal delta when available, otherwise full rebuild/scan) and then search it.
            try
            {
                RefreshAsync(fullRoot, full: true, progress, ct).GetAwaiter().GetResult();
                lock (_gate)
                {
                    if (_roots.TryGetValue(fullRoot, out var refreshed) && refreshed.Index is not null)
                        index = refreshed.Index;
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

        SearchOutcome outcome;
        try
        {
            outcome = FileSearchService.SearchIndex(index, parsed, includeHidden, maxResults, sw.Elapsed, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            outcome = FileSearchService.Search(fullRoot, parsed, includeHidden, maxResults, ct: ct);
        }
        return new IndexWorkerSearchResult(outcome, GetState(fullRoot));
    }

    // ---- Refresh ---------------------------------------------------------------------------------------

    /// <summary>Requests a refresh for <paramref name="root"/> and waits for that refresh job to finish.</summary>
    public async Task<IndexWorkerRefreshResult> RefreshAsync(
        string root,
        bool full = true,
        IProgress<IndexBuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        string fullRoot = PathUtil.NormalizeOrThrow(root);
        Touch();
        var job = new RefreshJob
        {
            Root = fullRoot,
            Full = full,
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
        CancellationToken jobToken = job.Cancellation.Token;
        try
        {
            if (jobToken.IsCancellationRequested)
            {
                job.Completion.TrySetCanceled(jobToken);
                return;
            }
            FilenameIndex? snapshot;
            UsnState? usnState = null;
            lock (_gate)
            {
                doFull = job.Full;
                dirtyFolders = [];
                snapshot = null;
                if (_roots.TryGetValue(job.Root, out var runtime))
                {
                    snapshot = runtime.Index;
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
                        snapshot = runtime.Index;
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

            if (doFull)
            {
                state = RefreshFull(job, snapshot, usnState);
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
            FinishRefreshJob(job);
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

    IndexRootState RefreshFull(RefreshJob job, FilenameIndex? previousIndex = null, UsnState? previousUsn = null, bool allowIncremental = true)
    {
        var progress = WrapProgress(job.Root, job.Progress);
        CancellationToken ct = job.Cancellation.Token;
        FilenameIndex built;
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
        if (job.Generation == Volatile.Read(ref _trimGeneration))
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
            runtime.Index = built;
            runtime.Persisted = saved;
            runtime.LastError = saveError;
            runtime.CacheWarning = null;
            runtime.Usn = newUsn;
            runtime.UsnAvailable = newUsn is not null;
            runtime.UsnUnavailableReason = newUsn is not null ? null : usnUnavailableReason;
            runtime.LastUsnSyncTicks = newUsn?.SyncedAtUtcTicks ?? 0;
            runtime.LastUsedTick = Environment.TickCount64;
            StartWatcherLocked(runtime);
            state = GetStateLocked(job.Root, DateTime.UtcNow);
            EnforceCacheLimitsLocked();
        }
        return state;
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
            return RefreshFull(job, snapshot, usnState, allowIncremental: false);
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
        job.Cancellation.Token.ThrowIfCancellationRequested();
        bool saved = false;
        string? saveError = null;
        if (job.Generation == Volatile.Read(ref _trimGeneration))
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
            runtime.Index = updated;
            runtime.Persisted = saved;
            runtime.LastError = saveError;
            runtime.CacheWarning = null;
            runtime.Usn = newUsn;
            runtime.UsnAvailable = newUsn is not null;
            runtime.UsnUnavailableReason = newUsn is not null ? null : usnAvailableReason;
            runtime.LastUsnSyncTicks = newUsn?.SyncedAtUtcTicks ?? 0;
            runtime.LastUsedTick = Environment.TickCount64;
            StartWatcherLocked(runtime);
            state = GetStateLocked(job.Root, DateTime.UtcNow);
            EnforceCacheLimitsLocked();
        }
        return state;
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
                (runtime.DirtyFull || runtime.DirtyFolders.Count > 0))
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
        bool fresh = runtime.Index is not null && runtime.Index.IsFresh(useNow, _options.Ttl);
        bool refreshing = _pendingRefreshCounts.GetValueOrDefault(root) > 0;
        int dirtyCount;
        lock (_gate) { dirtyCount = runtime.DirtyFull ? Math.Max(1, runtime.DirtyFolders.Count) : runtime.DirtyFolders.Count; }
        string state = runtime.Index is not null
            ? (fresh ? "fresh" : "stale")
            : (refreshing ? "building" : "missing");
        string engineMode = runtime.Usn is not null
            ? "usn"
            : runtime.Watcher is not null ? "watcher" : "scan";
        string? lastError = runtime.LastError;
        if (!string.IsNullOrEmpty(runtime.CacheWarning))
            lastError = string.IsNullOrEmpty(lastError) ? runtime.CacheWarning : lastError + " " + runtime.CacheWarning;
        return new IndexRootState(
            runtime.Root,
            state,
            fresh,
            refreshing,
            runtime.Index is not null,
            runtime.Index?.BuiltAtUtc.Ticks ?? 0,
            runtime.Index?.EntryCount ?? 0,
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
                runtime.Index = null;
                runtime.Persisted = false;
                runtime.LastError = null;
                runtime.CacheWarning = null;
                runtime.Usn = null;
                runtime.UsnAvailable = false;
                runtime.UsnUnavailableReason = null;
                runtime.LastUsnSyncTicks = 0;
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
            ArmWatchTimerLocked(runtime, _options.WatchDebounceMs);
        }
    }

    void ArmWatchTimerLocked(RootRuntime runtime, int delayMs)
    {
        if (_disposed != 0) return;
        if (runtime.WatchTimer is null)
        {
            runtime.WatchTimer = new Timer(static state =>
            {
                var (engine, root) = ((IndexWorkerEngine, string))state!;
                engine.OnWatchTimer(root);
            }, (this, runtime.Root), Timeout.Infinite, Timeout.Infinite);
        }
        try { runtime.WatchTimer.Change(Math.Max(10, delayMs), Timeout.Infinite); }
        catch { }
    }

    void OnWatchTimer(string root)
    {
        bool hasDirty;
        lock (_gate)
        {
            if (_disposed != 0 || !_roots.TryGetValue(root, out var runtime)) return;
            if (_pendingRefreshCounts.GetValueOrDefault(root) > 0) return; // FinishRefreshJob rearms if work remains.
            hasDirty = runtime.DirtyFull || runtime.DirtyFolders.Count > 0;
        }
        if (hasDirty) ScheduleBackgroundIncrementalRefresh(root);
    }

    void DisposeWatcherLocked(RootRuntime runtime, ref int watcherCount)
    {
        if (runtime.WatchTimer is not null)
        {
            try { runtime.WatchTimer.Dispose(); } catch { }
            runtime.WatchTimer = null;
        }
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
            victim.Index = null;
            victim.Persisted = false;
            victim.CacheWarning = null;
            victim.Usn = null;
            victim.UsnAvailable = false;
            victim.UsnUnavailableReason = null;
            victim.LastUsnSyncTicks = 0;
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
                runtime.Index = null;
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
