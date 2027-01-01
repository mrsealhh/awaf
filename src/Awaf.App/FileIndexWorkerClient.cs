using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using Awaf.Core;

namespace Awaf.App;

public sealed class FileIndexWorkerClientOptions
{
    public IndexWorkerOptions Worker { get; set; } = new();

    /// <summary>Executable to launch. Defaults to the current process (<see cref="Environment.ProcessPath"/>) with <c>--index-worker</c>.</summary>
    public string? WorkerPath { get; set; }

    /// <summary>Optional full argument override. When null, <see cref="IndexWorkerOptions.ToCommandLineArguments"/> is used.</summary>
    public IReadOnlyList<string>? WorkerArguments { get; set; }

    /// <summary>Test seam for a custom process start configuration (for example a wrapper or fake worker).</summary>
    public Func<ProcessStartInfo>? StartInfoFactory { get; set; }

    /// <summary>Run entirely in-process (explicit opt-in for tests/tools); no worker process is spawned.</summary>
    public bool InProcess { get; set; }

    /// <summary>When the worker cannot start or crashes after restarts, transparently use an in-process engine.</summary>
    public bool InProcessFallback { get; set; } = true;

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(15);
    public TimeSpan SearchTimeout { get; set; } = TimeSpan.FromMinutes(10);
    public int MaxRestartAttempts { get; set; } = 2;
    public TimeSpan RestartDelay { get; set; } = TimeSpan.FromMilliseconds(100);
    public int MaxStderrLines { get; set; } = 64;

    /// <summary>
    /// Idle time with no active request before the worker session is shut down and its process released.
    /// Zero disables idle shutdown. The next request lazily respawns a worker from the persisted index files.
    /// </summary>
    public TimeSpan WorkerIdleTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Prefer the optional persistent named-pipe index service (Awaf.IndexService) when reachable.</summary>
    public bool UseIndexService { get; set; }
    public string ServicePipeName { get; set; } = "awaf-index-v1";

    public void Validate()
    {
        Worker ??= new IndexWorkerOptions();
        Worker.Validate();
        if (RequestTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(RequestTimeout));
        if (SearchTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(SearchTimeout));
        if (MaxRestartAttempts < 0) throw new ArgumentOutOfRangeException(nameof(MaxRestartAttempts));
        if (RestartDelay < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(RestartDelay));
        if (MaxStderrLines < 1) throw new ArgumentOutOfRangeException(nameof(MaxStderrLines));
        if (WorkerIdleTimeout < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(WorkerIdleTimeout));
    }
}

public class FileIndexWorkerException : Exception
{
    public FileIndexWorkerException(string message, string? code = null, Exception? inner = null) : base(message, inner) => Code = code;
    public string? Code { get; }
}

public sealed class FileIndexWorkerUnavailableException(string message, Exception? inner = null) : FileIndexWorkerException(message, "worker_unavailable", inner);

/// <summary>
/// Client for the isolated background filename-index worker process (<c>Awaf.exe --index-worker</c>).
/// The main process holds no index snapshots: queries are sent as newline-delimited JSON over stdin/stdout and
/// answered by the low-priority worker, keeping the UI process small. The worker is spawned lazily on the first
/// call, requests never block the calling thread, and crashes trigger restart then an opt-in in-process fallback.
/// Dispose kills the worker process. Nothing launches a worker unless this client is explicitly used.
/// </summary>
public sealed class FileIndexWorkerClient : IAsyncDisposable, IDisposable
{
    readonly FileIndexWorkerClientOptions _options;
    readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    readonly object _sessionGate = new();
    readonly object _engineGate = new();
    readonly object _progressGate = new();
    readonly Dictionary<string, IProgress<IndexBuildProgress>> _progressByRoot = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<long, PendingRequest> _pending = new();
    readonly SemaphoreSlim _writeGate = new(1, 1);
    WorkerSession? _session;
    IndexWorkerEngine? _inProcessEngine;
    Timer? _idleTimer;
    long _idleArmedEpoch;
    long _requestEpoch;
    long _nextId;
    int _inProcessActive;
    int _activeRequests;
    int _suspendPending;
    int _suspendedCount;
    int _disposed;

    public FileIndexWorkerClient(FileIndexWorkerClientOptions? options = null)
    {
        _options = options ?? new FileIndexWorkerClientOptions();
        _options.Validate();
        if (_options.InProcess) Volatile.Write(ref _inProcessActive, 1);
    }

    public IndexWorkerOptions Options => _options.Worker;

    /// <summary>True when requests are currently served by the in-process fallback engine.</summary>
    public bool IsUsingInProcessFallback => Volatile.Read(ref _inProcessActive) != 0;

    /// <summary>True when the client was explicitly configured to run in-process (tests/tools) rather than fallback.</summary>
    public bool IsInProcessRequested => _options.InProcess;

    /// <summary>Number of worker requests currently in flight across all sessions.</summary>
    public int ActiveRequestCount => Volatile.Read(ref _activeRequests);

    /// <summary>Number of worker process shutdowns triggered by idle timeout, explicit memory release or tray idle.</summary>
    public int SuspendedCount => Volatile.Read(ref _suspendedCount);

    public bool IsWorkerProcessRunning
    {
        get
        {
            lock (_sessionGate)
            {
                if (_session is null) return false;
                return !_session.IsExited;
            }
        }
    }

    public int? WorkerProcessId
    {
        get
        {
            lock (_sessionGate)
            {
                if (_session?.Process is null) return null;
                try { return _session.Process.HasExited ? null : _session.Process.Id; }
                catch { return null; }
            }
        }
    }

    public IReadOnlyList<string> RecentStderr
    {
        get
        {
            lock (_sessionGate)
            {
                if (_session is null) return [];
                lock (_session.ErrorGate) return [.. _session.ErrorTail];
            }
        }
    }

    /// <summary>Raised for background/foreground index refresh completion events from the worker or fallback.</summary>
    public event Action<string, IndexRootState>? RefreshCompleted;

    /// <summary>Test/diagnostic seam: builds the process start info that would be used to launch the worker.</summary>
    internal ProcessStartInfo BuildStartInfo()
    {
        if (_options.StartInfoFactory is not null) return _options.StartInfoFactory();
        string path = !string.IsNullOrWhiteSpace(_options.WorkerPath)
            ? _options.WorkerPath!
            : Environment.ProcessPath ?? throw new FileIndexWorkerUnavailableException(Awaf.Core.Loc.T("无法确定当前可执行文件路径。"));
        var startInfo = new ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        IReadOnlyList<string> args = _options.WorkerArguments ?? _options.Worker.ToCommandLineArguments();
        for (int i = 0; i < args.Count; i++) startInfo.ArgumentList.Add(args[i]);
        return startInfo;
    }

    // ---- Public API ------------------------------------------------------------------------------------

    /// <summary>
    /// Searches using the worker's persistent index. An existing stale index is answered immediately while the worker
    /// refreshes in the background; progress events arrive through <paramref name="progress"/>.
    /// </summary>
    public async Task<SearchOutcome> SearchAsync(
        string root,
        string query,
        bool includeHidden = false,
        int maxResults = 1000,
        IProgress<IndexBuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        IndexWorkerSearchResult result = await SearchDetailedAsync(root, query, includeHidden, maxResults, progress, ct).ConfigureAwait(false);
        return result.Outcome;
    }

    /// <summary>Same as <see cref="SearchAsync"/> but also returns the worker's index state snapshot.</summary>
    public async Task<IndexWorkerSearchResult> SearchDetailedAsync(
        string root,
        string query,
        bool includeHidden = false,
        int maxResults = 1000,
        IProgress<IndexBuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (Volatile.Read(ref _inProcessActive) != 0)
            return await SearchInProcessAsync(root, query, includeHidden, maxResults, progress, ct).ConfigureAwait(false);

        string progressKey = NormalizeProgressKey(root);
        if (progress is not null) RegisterProgress(progressKey, progress);
        try
        {
            IndexWorkerIncoming response = await ExecuteOnWorkerAsync(
                id => IndexWorkerProtocol.SerializeSearch(id, root, query, includeHidden, maxResults),
                _options.SearchTimeout,
                ct).ConfigureAwait(false);
            IndexWorkerSearchResult result = response.Search ?? throw new FileIndexWorkerException(Awaf.Core.Loc.T("工作进程未返回搜索结果。"), "bad_response");
            if (progress is not null && !(result.Index.Refreshing))
                UnregisterProgress(progressKey, progress);
            return result;
        }
        catch (Exception ex) when (ShouldFallback(ex, ct))
        {
            if (progress is not null) UnregisterProgress(progressKey, progress);
            ActivateInProcessFallback();
            return await SearchInProcessAsync(root, query, includeHidden, maxResults, progress, ct).ConfigureAwait(false);
        }
        catch
        {
            if (progress is not null) UnregisterProgress(progressKey, progress);
            throw;
        }
    }

    /// <summary>Returns worker status and per-root index state (or the in-process fallback status).</summary>
    public async Task<IndexWorkerStatus> StatusAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (Volatile.Read(ref _inProcessActive) != 0)
            return GetInProcessEngine().GetStatus();
        try
        {
            IndexWorkerIncoming response = await ExecuteOnWorkerAsync(
                id => IndexWorkerProtocol.SerializeStatus(id),
                _options.RequestTimeout,
                ct).ConfigureAwait(false);
            return response.Status ?? throw new FileIndexWorkerException(Awaf.Core.Loc.T("工作进程未返回状态。"), "bad_response");
        }
        catch (Exception ex) when (ShouldFallback(ex, ct))
        {
            ActivateInProcessFallback();
            return GetInProcessEngine().GetStatus();
        }
    }

    /// <summary>
    /// Waits for an explicit refresh of <paramref name="root"/> (or all known roots when null) to complete.
    /// The worker persists the refreshed snapshot atomically before answering.
    /// </summary>
    public async Task<IndexRootState?> RefreshAsync(
        string? root = null,
        bool full = true,
        IProgress<IndexBuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        IReadOnlyList<IndexRootState> states = await RefreshManyAsync(root, full, progress, ct).ConfigureAwait(false);
        return states.Count > 0 ? states[0] : null;
    }

    public async Task<IReadOnlyList<IndexRootState>> RefreshManyAsync(
        string? root = null,
        bool full = true,
        IProgress<IndexBuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (Volatile.Read(ref _inProcessActive) != 0)
            return await RefreshInProcessAsync(root, full, progress, ct).ConfigureAwait(false);

        string? progressKey = root is null ? null : NormalizeProgressKey(root);
        if (progress is not null && progressKey is not null) RegisterProgress(progressKey, progress);
        try
        {
            IndexWorkerIncoming response = await ExecuteOnWorkerAsync(
                id => IndexWorkerProtocol.SerializeRefresh(id, root, full),
                full ? _options.SearchTimeout : _options.SearchTimeout,
                ct).ConfigureAwait(false);
            IReadOnlyList<IndexRootState> states = response.Indexes ?? (response.Index is null ? [] : [response.Index]);
            if (progress is not null && progressKey is not null) UnregisterProgress(progressKey, progress);
            return states;
        }
        catch (Exception ex) when (ShouldFallback(ex, ct))
        {
            if (progress is not null && progressKey is not null) UnregisterProgress(progressKey, progress);
            ActivateInProcessFallback();
            return await RefreshInProcessAsync(root, full, progress, ct).ConfigureAwait(false);
        }
        catch
        {
            if (progress is not null && progressKey is not null) UnregisterProgress(progressKey, progress);
            throw;
        }
    }

    /// <summary>Asks the worker to release snapshots/watchers, compact GC and trim its working set.</summary>
    public async Task<IndexTrimResult> TrimMemoryAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ClearProgressHandlers();
        if (Volatile.Read(ref _inProcessActive) != 0)
        {
            IndexWorkerEngine? engine;
            lock (_engineGate) engine = _inProcessEngine;
            if (engine is null) return new IndexTrimResult(0, 0, 0, 0, 0, 0);
            return await engine.TrimMemoryAsync(true, ct).ConfigureAwait(false);
        }
        try
        {
            IndexWorkerIncoming response = await ExecuteOnWorkerAsync(
                id => IndexWorkerProtocol.SerializeTrim(id),
                _options.RequestTimeout,
                ct).ConfigureAwait(false);
            return response.Trim ?? throw new FileIndexWorkerException(Awaf.Core.Loc.T("工作进程未返回内存回收结果。"), "bad_response");
        }
        catch (Exception ex) when (ShouldFallback(ex, ct))
        {
            ActivateInProcessFallback();
            return await GetInProcessEngine().TrimMemoryAsync(true, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Stops the running worker process immediately to release its memory. When no request is in flight the process
    /// is killed synchronously and pending work is failed; when a request is still active, shutdown is deferred until it
    /// completes so in-flight callers are never disrupted or forced onto the in-process fallback. The next request
    /// lazily respawns a worker that reloads the persisted index files. Safe to call repeatedly and when no worker exists.
    /// </summary>
    public bool SuspendForMemory()
    {
        if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _inProcessActive) != 0) return false;
        if (!_lifecycleGate.Wait(0))
        {
            if (Volatile.Read(ref _activeRequests) > 0 || IsWorkerProcessRunning)
                Volatile.Write(ref _suspendPending, 1);
            return false;
        }
        try
        {
            if (Volatile.Read(ref _disposed) != 0) return false;
            WorkerSession? session;
            lock (_sessionGate)
            {
                session = _session;
                if (session is null)
                {
                    Volatile.Write(ref _suspendPending, 0);
                    DisposeIdleTimerLocked();
                    return false;
                }
                if (Volatile.Read(ref _activeRequests) > 0)
                {
                    // Let the in-flight request finish normally; ExecuteOnWorkerAsync suspends right after draining.
                    Volatile.Write(ref _suspendPending, 1);
                    return false;
                }
                _session = null;
                DisposeIdleTimerLocked();
                Volatile.Write(ref _suspendPending, 0);
            }
            EndSession(session, kill: true, Awaf.Core.Loc.T("索引工作进程已因内存回收到终止。"));
            Interlocked.Increment(ref _suspendedCount);
            return true;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    // ---- In-process route ------------------------------------------------------------------------------

    IndexWorkerEngine GetInProcessEngine()
    {
        lock (_engineGate)
        {
            ThrowIfDisposed();
            if (_inProcessEngine is not null) return _inProcessEngine;
            var engine = new IndexWorkerEngine(_options.Worker);
            engine.ProgressReported += DispatchProgress;
            engine.RefreshCompleted += OnInProcessRefreshCompleted;
            _inProcessEngine = engine;
            return engine;
        }
    }

    void ActivateInProcessFallback()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        lock (_engineGate)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            if (_inProcessEngine is null)
            {
                var engine = new IndexWorkerEngine(_options.Worker);
                engine.ProgressReported += DispatchProgress;
                engine.RefreshCompleted += OnInProcessRefreshCompleted;
                _inProcessEngine = engine;
            }
            Volatile.Write(ref _inProcessActive, 1);
        }
        WorkerSession? session;
        lock (_sessionGate)
        {
            session = _session;
            _session = null;
            DisposeIdleTimerLocked();
        }
        if (session is not null) EndSession(session, kill: true, Awaf.Core.Loc.T("已切换到进程内索引回退。"));
    }

    async Task<IndexWorkerSearchResult> SearchInProcessAsync(
        string root,
        string query,
        bool includeHidden,
        int maxResults,
        IProgress<IndexBuildProgress>? progress,
        CancellationToken ct)
    {
        IndexWorkerEngine engine = GetInProcessEngine();
        string progressKey = NormalizeProgressKey(root);
        if (progress is not null) RegisterProgress(progressKey, progress);
        try
        {
            IndexWorkerSearchResult result = await engine.SearchAsync(root, query, includeHidden, maxResults, progress: null, ct).ConfigureAwait(false);
            if (progress is not null && !result.Index.Refreshing) UnregisterProgress(progressKey, progress);
            return result;
        }
        catch
        {
            if (progress is not null) UnregisterProgress(progressKey, progress);
            throw;
        }
    }

    async Task<IReadOnlyList<IndexRootState>> RefreshInProcessAsync(
        string? root,
        bool full,
        IProgress<IndexBuildProgress>? progress,
        CancellationToken ct)
    {
        IndexWorkerEngine engine = GetInProcessEngine();
        string? progressKey = root is null ? null : NormalizeProgressKey(root);
        if (progress is not null && progressKey is not null) RegisterProgress(progressKey, progress);
        try
        {
            if (root is not null)
            {
                IndexWorkerRefreshResult result = await engine.RefreshAsync(root, full, progress: null, ct).ConfigureAwait(false);
                return [result.Index];
            }
            var states = new List<IndexRootState>();
            foreach (IndexRootState state in engine.GetRootStates())
            {
                IndexWorkerRefreshResult result = await engine.RefreshAsync(state.Root, full, progress: null, ct).ConfigureAwait(false);
                states.Add(result.Index);
            }
            return states;
        }
        finally
        {
            if (progress is not null && progressKey is not null) UnregisterProgress(progressKey, progress);
        }
    }

    void OnInProcessRefreshCompleted(string root, IndexRootState state)
    {
        RemoveProgressForRoot(root);
        try { RefreshCompleted?.Invoke(root, state); }
        catch { }
    }

    // ---- Worker process transport ----------------------------------------------------------------------

    sealed class PendingRequest(WorkerSession session, TaskCompletionSource<IndexWorkerIncoming> completion)
    {
        public WorkerSession Session { get; } = session;
        public TaskCompletionSource<IndexWorkerIncoming> Completion { get; } = completion;
    }

    sealed class WorkerSession
    {
        public Process? Process;
        public NamedPipeClientStream? Pipe;
        public required StreamWriter Input;
        public required StreamReader Output;
        public required CancellationTokenSource LifeCts;
        public int Ended;
        public readonly Queue<string> ErrorTail = new();
        public readonly object ErrorGate = new();

        public bool IsExited
        {
            get
            {
                if (Ended != 0) return true;
                if (Pipe is not null)
                {
                    try { return !Pipe.IsConnected; } catch { return true; }
                }
                try { return Process is null || Process.HasExited; } catch { return true; }
            }
        }
    }

    bool ShouldFallback(Exception ex, CancellationToken ct) =>
        Volatile.Read(ref _disposed) == 0 &&
        !ct.IsCancellationRequested &&
        _options.InProcessFallback &&
        ex is FileIndexWorkerUnavailableException or TimeoutException;

    async Task<IndexWorkerIncoming> ExecuteOnWorkerAsync(Func<long, string> buildRequest, TimeSpan timeout, CancellationToken ct)
    {
        Interlocked.Increment(ref _activeRequests);
        Interlocked.Increment(ref _requestEpoch);
        DisarmIdleTimer();
        try
        {
            int attempt = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                ThrowIfDisposed();
                WorkerSession session = await EnsureSessionAsync(ct).ConfigureAwait(false);
                try
                {
                    return await SendToSessionAsync(session, buildRequest, timeout, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    EndSession(session, kill: true, Awaf.Core.Loc.T("请求已取消。"));
                    throw;
                }
                catch (TimeoutException)
                {
                    EndSession(session, kill: true, Awaf.Core.Loc.T("工作进程响应超时。"));
                    attempt++;
                    if (attempt > _options.MaxRestartAttempts) throw;
                    if (_options.RestartDelay > TimeSpan.Zero)
                        await Task.Delay(_options.RestartDelay, ct).ConfigureAwait(false);
                }
                catch (FileIndexWorkerUnavailableException)
                {
                    EndSession(session, kill: true, Awaf.Core.Loc.T("索引工作进程已退出。"));
                    attempt++;
                    if (attempt > _options.MaxRestartAttempts) throw;
                    if (_options.RestartDelay > TimeSpan.Zero)
                        await Task.Delay(_options.RestartDelay, ct).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            Interlocked.Increment(ref _requestEpoch);
            if (Interlocked.Decrement(ref _activeRequests) == 0)
            {
                if (Interlocked.Exchange(ref _suspendPending, 0) != 0)
                    _ = Task.Run(() => { try { SuspendForMemory(); } catch { } }, CancellationToken.None);
                else
                    ArmIdleTimerForCurrentSession();
            }
        }
    }

    async Task<WorkerSession> EnsureSessionAsync(CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            WorkerSession? current;
            lock (_sessionGate) current = _session;
            if (current is not null)
            {
                bool exited;
                try { exited = current.IsExited; }
                catch { exited = true; }
                if (!exited) return current;
                EndSession(current, kill: false, Awaf.Core.Loc.T("索引工作进程已退出。"));
            }

            Exception? lastError = null;
            int totalAttempts = 1 + _options.MaxRestartAttempts;
            for (int i = 0; i < totalAttempts; i++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    WorkerSession started = StartSession();
                    lock (_sessionGate) _session = started;
                    return started;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
                {
                    lastError = ex;
                    if (i + 1 < totalAttempts && _options.RestartDelay > TimeSpan.Zero)
                        await Task.Delay(_options.RestartDelay, ct).ConfigureAwait(false);
                }
            }
            throw new FileIndexWorkerUnavailableException(Awaf.Core.Loc.T("无法启动索引工作进程：") + (lastError?.Message ?? Awaf.Core.Loc.T("未知错误")), lastError);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    WorkerSession StartSession()
    {
        if (_options.UseIndexService && !string.IsNullOrWhiteSpace(_options.ServicePipeName))
        {
            try
            {
                var pipe = new NamedPipeClientStream(".", _options.ServicePipeName.Trim(), PipeDirection.InOut, PipeOptions.Asynchronous);
                try { pipe.Connect(200); }
                catch { try { pipe.Dispose(); } catch { } throw; }
                var lifeCts = new CancellationTokenSource();
                StreamWriter pipeInput = new(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
                StreamReader pipeOutput = new(pipe, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, 8192, leaveOpen: true);
                var pipeSession = new WorkerSession
                {
                    Process = null,
                    Pipe = pipe,
                    Input = pipeInput,
                    Output = pipeOutput,
                    LifeCts = lifeCts,
                };
                _ = Task.Run(() => ReadLoopAsync(pipeSession));
                return pipeSession;
            }
            catch
            {
                // Service not installed/running: fall through to the isolated stdio worker.
            }
        }
        ProcessStartInfo startInfo = BuildStartInfo();
        Process? process = Process.Start(startInfo);
        if (process is null) throw new FileIndexWorkerUnavailableException(Awaf.Core.Loc.T("无法启动索引工作进程。"));
        try
        {
            try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
            var lifeCts = new CancellationTokenSource();
            StreamWriter input = new(process.StandardInput.BaseStream, new UTF8Encoding(false), 4096, leaveOpen: true)
            {
                AutoFlush = true,
                NewLine = "\n",
            };
            StreamReader output = new(process.StandardOutput.BaseStream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, 8192, leaveOpen: true);
            var session = new WorkerSession
            {
                Process = process,
                Input = input,
                Output = output,
                LifeCts = lifeCts,
            };
            _ = Task.Run(() => ReadLoopAsync(session));
            _ = Task.Run(() => DrainErrorAsync(session));
            return session;
        }
        catch
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            try { process.Dispose(); } catch { }
            throw;
        }
    }

    async Task<IndexWorkerIncoming> SendToSessionAsync(WorkerSession session, Func<long, string> buildRequest, TimeSpan timeout, CancellationToken ct)
    {
        long id = Interlocked.Increment(ref _nextId);
        var completion = new TaskCompletionSource<IndexWorkerIncoming>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new PendingRequest(session, completion);
        _pending[id] = pending;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            if (session.IsExited) throw new FileIndexWorkerUnavailableException(Awaf.Core.Loc.T("索引工作进程已退出。"));
            string json = buildRequest(id);
            await _writeGate.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
            try
            {
                if (session.IsExited) throw new FileIndexWorkerUnavailableException(Awaf.Core.Loc.T("索引工作进程已退出。"));
                await session.Input.WriteLineAsync(json.AsMemory(), timeoutCts.Token).ConfigureAwait(false);
                await session.Input.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            finally
            {
                _writeGate.Release();
            }
            return await completion.Task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _pending.TryRemove(id, out _);
            throw;
        }
        catch (OperationCanceledException)
        {
            _pending.TryRemove(id, out _);
            throw new TimeoutException(Awaf.Core.Loc.T("索引工作进程响应超时。"));
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            _pending.TryRemove(id, out _);
            throw new FileIndexWorkerUnavailableException(Awaf.Core.Loc.T("无法与索引工作进程通信：") + ex.Message, ex);
        }
        catch
        {
            _pending.TryRemove(id, out _);
            throw;
        }
    }

    async Task ReadLoopAsync(WorkerSession session)
    {
        try
        {
            while (true)
            {
                string? line = await session.Output.ReadLineAsync(session.LifeCts.Token).ConfigureAwait(false);
                if (line is null) break;
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (!IndexWorkerProtocol.TryParseIncoming(line, out IndexWorkerIncoming? incoming, out _) || incoming is null)
                    continue;
                HandleIncoming(session, incoming);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            lock (session.ErrorGate)
            {
                if (session.ErrorTail.Count >= _options.MaxStderrLines) session.ErrorTail.Dequeue();
                session.ErrorTail.Enqueue("read loop: " + ex.Message);
            }
        }
        finally
        {
            EndSession(session, kill: true, Awaf.Core.Loc.T("索引工作进程已退出。"));
        }
    }

    async Task DrainErrorAsync(WorkerSession session)
    {
        if (session.Process is null) return;
        try
        {
            while (true)
            {
                string? line = await session.Process.StandardError.ReadLineAsync(session.LifeCts.Token).ConfigureAwait(false);
                if (line is null) break;
                lock (session.ErrorGate)
                {
                    if (session.ErrorTail.Count >= _options.MaxStderrLines) session.ErrorTail.Dequeue();
                    session.ErrorTail.Enqueue(line);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch { }
    }

    void HandleIncoming(WorkerSession session, IndexWorkerIncoming incoming)
    {
        if (incoming.Kind == "progress")
        {
            if (incoming.Progress is { } progress && incoming.EventRoot is not null)
                DispatchProgress(incoming.EventRoot, progress);
            return;
        }
        if (incoming.Kind == "refresh")
        {
            if (incoming.EventRoot is not null) RemoveProgressForRoot(incoming.EventRoot);
            if (incoming.Index is { } state)
            {
                try { RefreshCompleted?.Invoke(incoming.EventRoot ?? state.Root, state); }
                catch { }
            }
            return;
        }
        if (incoming.Id is null) return;
        if (!_pending.TryRemove(incoming.Id.Value, out PendingRequest? pending)) return;
        if (!ReferenceEquals(pending.Session, session)) return;
        if (incoming.Ok) pending.Completion.TrySetResult(incoming);
        else pending.Completion.TrySetException(new FileIndexWorkerException(incoming.Error ?? Awaf.Core.Loc.T("索引工作进程返回错误。"), incoming.Code));
    }

    // ---- Idle shutdown / timer lifecycle ---------------------------------------------------------------

    void DisarmIdleTimer()
    {
        lock (_sessionGate)
        {
            if (_idleTimer is not null)
            {
                try { _idleTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan); } catch { }
            }
        }
    }

    void ArmIdleTimerForCurrentSession()
    {
        if (_options.WorkerIdleTimeout <= TimeSpan.Zero || Volatile.Read(ref _disposed) != 0) return;
        lock (_sessionGate)
        {
            if (Volatile.Read(ref _disposed) != 0 || _session is null || _session.Ended != 0 || _options.WorkerIdleTimeout <= TimeSpan.Zero)
            {
                if (_session is null || _session.Ended != 0) DisposeIdleTimerLocked();
                return;
            }
            _idleTimer ??= new Timer(static state => ((FileIndexWorkerClient)state!).OnIdleTimer(), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _idleArmedEpoch = Volatile.Read(ref _requestEpoch);
            try { _idleTimer.Change(_options.WorkerIdleTimeout, Timeout.InfiniteTimeSpan); } catch { }
        }
    }

    void DisposeIdleTimerLocked()
    {
        if (_idleTimer is null) return;
        try { _idleTimer.Dispose(); } catch { }
        _idleTimer = null;
    }

    void OnIdleTimer()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        WorkerSession? session;
        long epoch;
        lock (_sessionGate)
        {
            session = _session;
            epoch = _idleArmedEpoch;
            if (session is null || session.Ended != 0) return;
        }
        if (Volatile.Read(ref _activeRequests) != 0) return;
        _ = Task.Run(() => TryIdleShutdownAsync(session, epoch));
    }

    async Task TryIdleShutdownAsync(WorkerSession session, long epoch)
    {
        try
        {
            await _lifecycleGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _disposed) != 0 || _options.WorkerIdleTimeout <= TimeSpan.Zero) return;
                lock (_sessionGate)
                {
                    if (!ReferenceEquals(_session, session) || session.Ended != 0) return;
                    if (Volatile.Read(ref _activeRequests) != 0 || Volatile.Read(ref _requestEpoch) != epoch)
                        return;
                    _session = null;
                    Volatile.Write(ref _suspendPending, 0);
                    DisposeIdleTimerLocked();
                    Interlocked.Increment(ref _suspendedCount);
                }
                EndSession(session, kill: true, Awaf.Core.Loc.T("索引工作进程空闲超时已回收。"));
            }
            finally
            {
                _lifecycleGate.Release();
            }
        }
        catch { }
    }

    void EndSession(WorkerSession session, bool kill, string reason)
    {
        if (Interlocked.Exchange(ref session.Ended, 1) != 0) return;
        lock (_sessionGate)
        {
            if (ReferenceEquals(_session, session))
            {
                _session = null;
                DisposeIdleTimerLocked();
            }
        }
        if (kill && session.Process is not null)
        {
            try
            {
                if (!session.Process.HasExited) session.Process.Kill(entireProcessTree: true);
            }
            catch { }
        }
        try { session.Pipe?.Dispose(); } catch { }
        try { session.LifeCts.Cancel(); } catch { }
        foreach (var pair in _pending)
        {
            if (!ReferenceEquals(pair.Value.Session, session)) continue;
            if (_pending.TryRemove(pair.Key, out PendingRequest? pending))
                pending.Completion.TrySetException(new FileIndexWorkerUnavailableException(reason));
        }
        try { session.Output.Dispose(); } catch { }
        try { session.Input.Dispose(); } catch { }
        try { session.LifeCts.Dispose(); } catch { }
        // Never block a UI request path waiting for process teardown; disposal of the process handle happens once
        // the killed process has actually exited (bounded wait in the background).
        bool disposed = false;
        Process? processToDispose = session.Process;
        if (processToDispose is null) { disposed = true; }
        else
        {
            try
            {
                if (processToDispose.HasExited)
                {
                    processToDispose.Dispose();
                    disposed = true;
                }
            }
            catch { disposed = true; }
        }
        if (!disposed)
        {
            Process process = processToDispose!;
            _ = Task.Run(async () =>
            {
                try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
                catch { }
                try { process.Dispose(); } catch { }
            });
        }
    }

    // ---- Progress / lifecycle --------------------------------------------------------------------------

    static string NormalizeProgressKey(string root)
    {
        try { return PathUtil.NormalizeOrThrow(root); }
        catch { return root ?? ""; }
    }

    void RegisterProgress(string key, IProgress<IndexBuildProgress> progress)
    {
        lock (_progressGate) _progressByRoot[key] = progress;
    }

    void UnregisterProgress(string key, IProgress<IndexBuildProgress> progress)
    {
        lock (_progressGate)
        {
            if (_progressByRoot.TryGetValue(key, out var current) && ReferenceEquals(current, progress))
                _progressByRoot.Remove(key);
        }
    }

    void RemoveProgressForRoot(string root)
    {
        string key = NormalizeProgressKey(root);
        lock (_progressGate)
        {
            if (!_progressByRoot.Remove(key))
            {
                foreach (string existing in _progressByRoot.Keys.ToArray())
                {
                    if (string.Equals(existing, key, StringComparison.OrdinalIgnoreCase))
                        _progressByRoot.Remove(existing);
                }
            }
        }
    }

    void ClearProgressHandlers()
    {
        lock (_progressGate) _progressByRoot.Clear();
    }

    void DispatchProgress(string root, IndexBuildProgress progress)
    {
        IProgress<IndexBuildProgress>? handler;
        lock (_progressGate)
        {
            if (!_progressByRoot.TryGetValue(root, out handler))
            {
                string key = NormalizeProgressKey(root);
                if (!_progressByRoot.TryGetValue(key, out handler))
                {
                    foreach (var pair in _progressByRoot)
                    {
                        if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
                        {
                            handler = pair.Value;
                            break;
                        }
                    }
                }
            }
        }
        if (handler is null) return;
        try { handler.Report(progress); }
        catch { }
    }

    void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        ClearProgressHandlers();
        WorkerSession? session;
        lock (_sessionGate)
        {
            session = _session;
            _session = null;
            DisposeIdleTimerLocked();
        }
        if (session is not null)
        {
            // Kill outside the lock; EndSession fails pending waiters and waits briefly for exit.
            await Task.Run(() => EndSession(session, kill: true, Awaf.Core.Loc.T("索引工作进程客户端已释放。"))).ConfigureAwait(false);
        }
        IndexWorkerEngine? engine;
        lock (_engineGate)
        {
            engine = _inProcessEngine;
            _inProcessEngine = null;
        }
        if (engine is not null)
        {
            await Task.Run(engine.Dispose).ConfigureAwait(false);
        }
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
