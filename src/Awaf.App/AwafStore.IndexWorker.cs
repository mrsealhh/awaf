using System.Globalization;
using System.Text;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Wiring between the UI store and the isolated filename-index worker process. The controller stores no index
/// snapshot in the main process when a worker options object is supplied: Quick Search queries are forwarded to
/// <see cref="FileIndexWorkerClient"/> whose worker owns persistent index memory, watchers and incremental refresh.
/// </summary>
public sealed partial class AwafStore
{
    readonly FileIndexWorkerClientOptions? _indexWorkerOptions;
    readonly object _indexWorkerGate = new();
    readonly object _indexDiagnosticsGate = new();
    readonly Dictionary<string, IndexRootState> _indexRootStates = new(StringComparer.OrdinalIgnoreCase);
    FileIndexWorkerClient? _indexWorkerClient;
    Task? _indexDiagnosticsRefreshTask;
    int _indexDiagnosticsAutoRequested;
    int _indexDiagnosticsSeeded;
    int _indexPrewarmStarted;

    public State<IndexDiagnosticsSnapshot> IndexDiagnostics { get; } = new(IndexDiagnosticsSnapshot.Empty);
    public State<int> IndexDiagnosticsVersion { get; } = new(0);
    public State<bool> IndexDiagnosticsRefreshing { get; } = new(false);

    /// <summary>True when this store is configured to use the isolated index worker (production host).</summary>
    public bool HasIndexWorkerClient => _indexWorkerOptions is not null;

    /// <summary>True while the index worker child process is alive.</summary>
    public bool IsIndexWorkerProcessActive => _indexWorkerClient?.IsWorkerProcessRunning == true;

    /// <summary>OS process id of the running index worker, or null.</summary>
    public int? IndexWorkerProcessId => _indexWorkerClient?.WorkerProcessId;

    /// <summary>True when the worker failed to launch and requests transparently use the in-process engine.</summary>
    public bool IsIndexWorkerInProcessFallback => _indexWorkerClient?.IsUsingInProcessFallback == true;

    // ---- Diagnostics -----------------------------------------------------------------------------------

    /// <summary>Live diagnostics snapshot with transport/worker flags resolved from the current client state.</summary>
    public IndexDiagnosticsSnapshot CurrentIndexDiagnostics
    {
        get
        {
            IndexDiagnosticsSnapshot current = IndexDiagnostics.Peek();
            if (Volatile.Read(ref _indexDiagnosticsSeeded) != 0) return current;
            FileIndexWorkerClient? client = _indexWorkerClient;
            return current with
            {
                Transport = ResolveTransport(client),
                HasWorkerClient = _indexWorkerOptions is not null,
                WorkerProcessRunning = client?.IsWorkerProcessRunning == true,
                WorkerProcessId = client?.WorkerProcessId,
                InProcessFallback = client?.IsUsingInProcessFallback == true,
                InProcessRequested = client?.IsInProcessRequested == true,
                Roots = SnapshotRoots(),
            };
        }
    }

    IndexDiagnosticsTransport ResolveTransport(FileIndexWorkerClient? client)
    {
        if (_indexWorkerOptions is null) return IndexDiagnosticsTransport.Direct;
        bool inProcessRequested = client?.IsInProcessRequested ?? _indexWorkerOptions.InProcess;
        if (inProcessRequested) return IndexDiagnosticsTransport.InProcessWorker;
        if (client is null) return IndexDiagnosticsTransport.WorkerIdle;
        if (client.IsUsingInProcessFallback) return IndexDiagnosticsTransport.InProcessFallback;
        return client.IsWorkerProcessRunning ? IndexDiagnosticsTransport.WorkerProcess : IndexDiagnosticsTransport.WorkerIdle;
    }

    IReadOnlyList<IndexRootState> SnapshotRoots()
    {
        lock (_indexDiagnosticsGate)
        {
            return _indexRootStates.Values
                .OrderBy(r => r.Root, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    /// <summary>Kicks off a one-time background diagnostics refresh (UI-thread safe, idempotent).</summary>
    public void EnsureIndexDiagnosticsLoaded()
    {
        if (_disposed) return;
        if (Interlocked.Exchange(ref _indexDiagnosticsAutoRequested, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await SwitchToUiThread();
                if (!_disposed) await RefreshIndexDiagnosticsAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                AppPaths.Log("index-diagnostics-auto", ex);
            }
        });
    }

    /// <summary>Fire-and-forget refresh used by UI buttons (shares the in-flight task).</summary>
    public void RefreshIndexDiagnostics()
    {
        if (_disposed) return;
        _ = RefreshIndexDiagnosticsAsync();
    }

    /// <summary>
    /// Reads the current worker status (or the direct/in-process fallback state) and publishes per-root diagnostics.
    /// Never rebuilds an index; only loads the already-cached worker status snapshot.
    /// </summary>
    public Task RefreshIndexDiagnosticsAsync(CancellationToken ct = default)
    {
        if (_disposed) return Task.CompletedTask;
        lock (_indexDiagnosticsGate)
        {
            if (_indexDiagnosticsRefreshTask is { IsCompleted: false }) return _indexDiagnosticsRefreshTask;
            _indexDiagnosticsRefreshTask = RefreshIndexDiagnosticsCoreAsync(ct);
            return _indexDiagnosticsRefreshTask;
        }
    }

    async Task RefreshIndexDiagnosticsCoreAsync(CancellationToken ct)
    {
        try
        {
            await SwitchToUiThread();
            if (_disposed) return;
            IndexDiagnosticsRefreshing.Value = true;
            IndexDiagnosticsVersion.Value++;

            FileIndexWorkerClient? client = GetIndexWorkerClient();
            IndexWorkerStatus? status = null;
            string? error = null;
            if (client is not null)
            {
                try
                {
                    status = await client.StatusAsync(ct).ConfigureAwait(true);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    error = ex.Message;
                }
            }

            await SwitchToUiThread();
            if (_disposed) return;
            if (status is not null)
            {
                lock (_indexDiagnosticsGate)
                {
                    _indexRootStates.Clear();
                    foreach (IndexRootState root in status.Roots)
                        _indexRootStates[root.Root] = root;
                }
            }
            IndexDiagnosticsSnapshot previous = IndexDiagnostics.Peek();
            IndexDiagnostics.Value = new IndexDiagnosticsSnapshot(
                Transport: ResolveTransport(client),
                HasWorkerClient: _indexWorkerOptions is not null,
                WorkerProcessRunning: client?.IsWorkerProcessRunning == true,
                WorkerProcessId: client?.WorkerProcessId,
                InProcessFallback: client?.IsUsingInProcessFallback == true,
                InProcessRequested: client?.IsInProcessRequested == true,
                Status: status ?? previous.Status,
                Roots: SnapshotRoots(),
                Error: error,
                RefreshedAtUtc: DateTime.UtcNow);
            IndexDiagnosticsVersion.Value++;
        }
        finally
        {
            try { await SwitchToUiThread(); } catch { }
            if (!_disposed)
            {
                IndexDiagnosticsRefreshing.Value = false;
                IndexDiagnosticsVersion.Value++;
            }
        }
    }

    void PublishIndexRootState(IndexRootState state)
    {
        if (_disposed) return;
        lock (_indexDiagnosticsGate) _indexRootStates[state.Root] = state;
        IndexDiagnostics.Value = CurrentIndexDiagnostics;
        IndexDiagnosticsVersion.Value++;
    }

    void PublishLegacySearchRoot(SearchOutcome outcome, bool fromIndex)
    {
        bool loaded = fromIndex && outcome.Error is null;
        string reason = loaded
            ? Awaf.Core.Loc.T("未启用独立索引工作进程，使用目录扫描索引。")
            : (string.IsNullOrWhiteSpace(outcome.Error) ? Awaf.Core.Loc.T("索引不可用，已直接扫描目录。") : Awaf.Core.Loc.T("索引不可用：") + outcome.Error);
        PublishIndexRootState(new IndexRootState(
            Root: outcome.Root,
            State: outcome.Error is null ? (loaded ? "fresh" : "stale") : "stale",
            Fresh: loaded,
            Refreshing: false,
            Loaded: loaded,
            BuiltAtUtcTicks: 0,
            EntryCount: 0,
            DirectoriesScanned: outcome.DirectoriesScanned,
            Truncated: outcome.Truncated,
            Persisted: false,
            WatcherActive: false,
            DirtyFolderCount: 0,
            LastError: outcome.Error,
            EngineMode: "scan",
            UsnAvailable: false,
            UsnUnavailableReason: reason,
            LastUsn: 0,
            JournalId: 0,
            LastSyncUtcTicks: 0));
    }

    /// <summary>Test seam: publishes deterministic diagnostics without spawning a worker or touching disk.</summary>
    internal void SeedIndexDiagnosticsForTests(
        IndexWorkerStatus status,
        IndexDiagnosticsTransport transport = IndexDiagnosticsTransport.WorkerProcess,
        bool? hasWorkerClient = null,
        bool? workerProcessRunning = null,
        int? workerProcessId = null,
        bool inProcessFallback = false,
        bool inProcessRequested = false,
        string? error = null,
        DateTime? refreshedAtUtc = null)
    {
        Volatile.Write(ref _indexDiagnosticsAutoRequested, 1);
        Volatile.Write(ref _indexDiagnosticsSeeded, 1);
        lock (_indexDiagnosticsGate)
        {
            _indexRootStates.Clear();
            foreach (IndexRootState root in status.Roots) _indexRootStates[root.Root] = root;
        }
        IndexDiagnostics.Value = new IndexDiagnosticsSnapshot(
            Transport: transport,
            HasWorkerClient: hasWorkerClient ?? transport != IndexDiagnosticsTransport.Direct,
            WorkerProcessRunning: workerProcessRunning ?? transport == IndexDiagnosticsTransport.WorkerProcess,
            WorkerProcessId: workerProcessId ?? (transport == IndexDiagnosticsTransport.WorkerProcess ? status.Pid : null),
            InProcessFallback: inProcessFallback,
            InProcessRequested: inProcessRequested,
            Status: status,
            Roots: SnapshotRoots(),
            Error: error,
            RefreshedAtUtc: refreshedAtUtc ?? DateTime.UtcNow);
        IndexDiagnosticsRefreshing.Value = false;
        IndexDiagnosticsVersion.Value++;
    }

    /// <summary>Lazily returns the singleton client for this store (null for headless/test stores without options).</summary>
    public FileIndexWorkerClient? GetIndexWorkerClient()
    {
        if (_indexWorkerOptions is null || _disposed) return null;
        lock (_indexWorkerGate)
        {
            if (_disposed) return null;
            return _indexWorkerClient ??= new FileIndexWorkerClient(_indexWorkerOptions);
        }
    }

    /// <summary>
    /// Applies the fast-search residency preference to the worker client and its cache budget. Resident mode keeps
    /// the isolated worker alive after Quick Search closes and across routine memory trims (no repeated process
    /// spawn, index reload or full re-index per query); disabling it restores use-and-discard behavior.
    /// </summary>
    void ApplyIndexResidentPolicy()
    {
        if (_indexWorkerOptions is null) return;
        bool keep = KeepIndexResident.Peek();
        _indexWorkerOptions.UseIndexService = UseIndexService.Peek();
        _indexWorkerOptions.WorkerIdleTimeout = keep ? TimeSpan.Zero : TimeSpan.FromSeconds(10);
        // The engine's own idle trim releases all cached roots/watchers; resident fast search must disable it too.
        _indexWorkerOptions.Worker.IdleTrim = keep
            ? TimeSpan.Zero
            : TimeSpan.FromSeconds(IndexWorkerOptions.DefaultIdleTrimSeconds);
        _indexWorkerOptions.Worker.MaxCachedRoots = keep ? 8 : IndexWorkerOptions.DefaultMaxCachedRoots;
        _indexWorkerOptions.Worker.MaxCachedBytes = keep
            ? 1536L * 1024 * 1024
            : IndexWorkerOptions.DefaultMaxCachedBytes;
    }

    /// <summary>Settings toggle: keep the search index worker warm for Everything-like instant queries.</summary>
    public void ToggleUseIndexService()
    {
        UseIndexService.Value = !UseIndexService.Peek();
        ApplyIndexResidentPolicy();
        Persist();
    }

    public void ToggleUseEverythingEngine()
    {
        UseEverythingEngine.Value = !UseEverythingEngine.Peek();
        Persist();
    }

    public void ToggleKeepIndexResident()
    {
        bool next = !KeepIndexResident.Peek();
        KeepIndexResident.Value = next;
        ApplyIndexResidentPolicy();
        if (!next)
        {
            try { SuspendIndexWorker(force: true); } catch { }
        }
        Persist();
    }

    /// <summary>
    /// Defers background warm-up of fixed-drive indexes into the worker process after startup settles. Does not hold
    /// worker index memory in the UI process; silently skipped when the worker falls back in-process (dev hosts).
    /// </summary>
    public void PrewarmIndexWorker()
    {
        if (_indexWorkerOptions is null || _disposed) return;
        if (Interlocked.Exchange(ref _indexPrewarmStarted, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1500).ConfigureAwait(false);
                if (_disposed) return;
                var client = GetIndexWorkerClient();
                if (client is null) return;
                // Force the worker process to start (or fallback) and skip prewarming in-process fallback to avoid
                // retaining a large index in the main UI process.
                await client.StatusAsync().ConfigureAwait(false);
                if (_disposed || client.IsUsingInProcessFallback || !client.IsWorkerProcessRunning) return;
                var roots = EffectiveQuickSearchRoots(out _);
                foreach (string root in roots)
                {
                    if (_disposed) return;
                    try
                    {
                        // Warm-load the persisted snapshot into the worker cache without rebuilding it; the first
                        // real query still validates/catches up via USN but skips disk deserialization (~2 s/root).
                        await client.RefreshAsync(root, full: false, progress: null, ct: default).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) { return; }
                    catch (Exception ex) when (ex is not OutOfMemoryException) { AppPaths.Log("index-worker-prewarm", ex); }
                }
                if (!KeepIndexResident.Peek())
                {
                    // Legacy low-memory mode: prewarm is only a transient refresher; release the worker immediately.
                    try { client.SuspendForMemory(); } catch { }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                AppPaths.Log("index-worker-prewarm", ex);
            }
        });
    }

    /// <summary>Asks the worker to release cached snapshots/watchers and trim its working set (non-blocking).</summary>
    public void TrimIndexWorkerMemory()
    {
        var client = _indexWorkerClient;
        if (client is null || _disposed) return;
        _ = Task.Run(async () =>
        {
            try { await client.TrimMemoryAsync().ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { AppPaths.Log("index-worker-trim", ex); }
        });
    }

    /// <summary>
    /// Stops the index worker process immediately (or right after any in-flight request completes) so its resident
    /// memory is returned to the OS ("用完即丢"). The next quick-search query lazily respawns a worker from the
    /// persisted index files. Returns true when a running worker was stopped synchronously. When
    /// <see cref="KeepIndexResident"/> is enabled routine trims/Quick Search close keep the worker alive; only an
    /// explicit memory release (force) or disabling the setting stops it.
    /// </summary>
    public bool SuspendIndexWorker(bool force = false)
    {
        if (!force && KeepIndexResident.Peek()) return false;
        var client = _indexWorkerClient;
        if (client is null || _disposed) return false;
        try { return client.SuspendForMemory(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppPaths.Log("index-worker-suspend", ex);
            return false;
        }
    }

    void DisposeIndexWorker()
    {
        FileIndexWorkerClient? client;
        lock (_indexWorkerGate)
        {
            client = _indexWorkerClient;
            _indexWorkerClient = null;
        }
        if (client is null) return;
        try { client.Dispose(); }
        catch (Exception ex) { AppPaths.Log("index-worker-dispose", ex); }
    }
}

/// <summary>How the current store executes filename index queries.</summary>
public enum IndexDiagnosticsTransport
{
    Direct,
    WorkerIdle,
    WorkerProcess,
    InProcessWorker,
    InProcessFallback,
}

/// <summary>Reactive snapshot of the index worker/fallback transport and per-root index diagnostics.</summary>
public sealed record IndexDiagnosticsSnapshot(
    IndexDiagnosticsTransport Transport,
    bool HasWorkerClient,
    bool WorkerProcessRunning,
    int? WorkerProcessId,
    bool InProcessFallback,
    bool InProcessRequested,
    IndexWorkerStatus? Status,
    IReadOnlyList<IndexRootState> Roots,
    string? Error,
    DateTime? RefreshedAtUtc)
{
    public static readonly IndexDiagnosticsSnapshot Empty = new(
        IndexDiagnosticsTransport.Direct, false, false, null, false, false, null,
        Array.Empty<IndexRootState>(), null, null);
}

/// <summary>Pure formatting/aggregation helpers for index diagnostics (unit-testable, UI-agnostic).</summary>
public static class IndexDiagnosticsFormatter
{
    static string CleanLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(text.Length);
        bool space = false;
        foreach (char c in text.Trim())
        {
            if (char.IsControl(c) && c is not '\t') { space = true; continue; }
            if (space)
            {
                if (sb.Length > 0) sb.Append(' ');
                space = false;
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    static string FirstNonEmpty(params string?[] values)
    {
        foreach (string? value in values)
        {
            string clean = CleanLine(value);
            if (clean.Length > 0) return clean;
        }
        return "";
    }

    /// <summary>Compact count formatting used in status lines (1.44M / 368k / 999).</summary>
    public static string FormatCompactCount(int count)
    {
        if (count <= 0) return "0";
        if (count >= 1_000_000)
        {
            string m = (count / 1_000_000d).ToString("0.##", CultureInfo.InvariantCulture).TrimEnd('0').TrimEnd('.');
            return m + "M";
        }
        if (count >= 10_000)
        {
            int k = (int)Math.Round(count / 1000d, MidpointRounding.AwayFromZero);
            if (k >= 1000) return "1M";
            return k.ToString(CultureInfo.InvariantCulture) + "k";
        }
        if (count >= 1_000)
        {
            string k = (count / 1000d).ToString("0.#", CultureInfo.InvariantCulture).TrimEnd('0').TrimEnd('.');
            return k + "k";
        }
        return count.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Compact byte size (KiB/MiB/GiB) for worker status facts.</summary>
    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.##", CultureInfo.InvariantCulture) + " GiB";
        if (bytes >= 1L << 20) return (bytes / (double)(1L << 20)).ToString("0.#", CultureInfo.InvariantCulture) + " MiB";
        if (bytes >= 1L << 10) return (bytes / (double)(1L << 10)).ToString("0.#", CultureInfo.InvariantCulture) + " KiB";
        return bytes.ToString(CultureInfo.InvariantCulture) + " B";
    }

    static bool IsUsn(IndexRootState state) =>
        string.Equals(state.EngineMode, "usn", StringComparison.OrdinalIgnoreCase);

    static string FormatCounts(int entries, int directories)
    {
        bool hasEntries = entries > 0;
        bool hasDirs = directories > 0;
        if (hasEntries && hasDirs)
            return Awaf.Core.Loc.T($"{FormatCompactCount(entries)} 条 / {FormatCompactCount(directories)} 目录");
        if (hasEntries) return Awaf.Core.Loc.T($"{FormatCompactCount(entries)} 条");
        if (hasDirs) return Awaf.Core.Loc.T($"{FormatCompactCount(directories)} 目录");
        return "";
    }

    static IndexRootState? FindRoot(IReadOnlyList<IndexRootState> roots, string root)
    {
        for (int i = 0; i < roots.Count; i++)
            if (string.Equals(roots[i].Root, root, StringComparison.OrdinalIgnoreCase)) return roots[i];
        return null;
    }

    /// <summary>One-line summary for a root: engine/fallback reason, entries/dirs coverage, truncation and error.</summary>
    public static string FormatRootSummary(IndexRootState state)
    {
        if (!state.Loaded || string.Equals(state.State, "missing", StringComparison.OrdinalIgnoreCase))
        {
            string reason = FirstNonEmpty(state.LastError, state.UsnUnavailableReason, Awaf.Core.Loc.T("索引未建立"));
            return Awaf.Core.Loc.T("扫描回退：") + reason;
        }
        bool usn = IsUsn(state);
        string fallback = usn ? "" : CleanLine(state.UsnUnavailableReason);
        var sb = new StringBuilder(128);
        if (usn) sb.Append(Awaf.Core.Loc.T("索引：USN"));
        else if (fallback.Length > 0) sb.Append(Awaf.Core.Loc.T("扫描回退：")).Append(fallback);
        else sb.Append(Awaf.Core.Loc.T("索引：扫描"));
        string counts = FormatCounts(state.EntryCount, state.DirectoriesScanned);
        if (counts.Length > 0) sb.Append(" · ").Append(counts);
        if (state.Truncated) sb.Append(Awaf.Core.Loc.T(" · 索引已截断"));
        if (state.Refreshing) sb.Append(Awaf.Core.Loc.T(" · 更新中"));
        string error = CleanLine(state.LastError);
        if (error.Length > 0 && !string.Equals(error, fallback, StringComparison.Ordinal))
            sb.Append(Awaf.Core.Loc.T(" · 错误：")).Append(error);
        return sb.ToString();
    }

    /// <summary>Verbose per-root detail for tooltips/settings rows.</summary>
    public static string FormatRootDetail(IndexRootState state)
    {
        var parts = new List<string>
        {
            Awaf.Core.Loc.T("状态 ") + (string.IsNullOrWhiteSpace(state.State) ? "unknown" : state.State),
            state.Refreshing ? Awaf.Core.Loc.T("刷新中") : state.Loaded ? Awaf.Core.Loc.T("已加载") : Awaf.Core.Loc.T("未加载"),
            state.Persisted ? Awaf.Core.Loc.T("已持久化") : Awaf.Core.Loc.T("未持久化"),
        };
        if (state.WatcherActive) parts.Add(Awaf.Core.Loc.T("监视中"));
        parts.Add(IsUsn(state) ? Awaf.Core.Loc.T("引擎 USN") : Awaf.Core.Loc.T("引擎 扫描"));
        if (state.UsnAvailable) parts.Add(Awaf.Core.Loc.T("USN 可用"));
        else if (!string.IsNullOrWhiteSpace(state.UsnUnavailableReason)) parts.Add(Awaf.Core.Loc.T("USN 不可用：") + CleanLine(state.UsnUnavailableReason));
        if (state.LastUsn > 0) parts.Add("USN " + state.LastUsn.ToString(CultureInfo.InvariantCulture));
        if (state.JournalId != 0) parts.Add("Journal " + state.JournalId.ToString(CultureInfo.InvariantCulture));
        if (state.BuiltAtUtc is { } built) parts.Add(Awaf.Core.Loc.T("构建 ") + built.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        if (state.LastSyncUtc is { } sync) parts.Add(Awaf.Core.Loc.T("同步 ") + sync.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(state.LastError)) parts.Add(Awaf.Core.Loc.T("错误：") + CleanLine(state.LastError));
        return string.Join(" · ", parts);
    }

    /// <summary>Worker process vs in-process fallback/direct transport label.</summary>
    public static string FormatTransport(IndexDiagnosticsSnapshot snapshot)
    {
        int? pid = snapshot.WorkerProcessId ?? snapshot.Status?.Pid;
        string pidText = pid is > 0 ? " · PID " + pid.Value.ToString(CultureInfo.InvariantCulture) : "";
        return snapshot.Transport switch
        {
            IndexDiagnosticsTransport.WorkerProcess => Awaf.Core.Loc.T("独立索引工作进程") + pidText,
            IndexDiagnosticsTransport.WorkerIdle => Awaf.Core.Loc.T("独立索引工作进程（未运行，按需启动）"),
            IndexDiagnosticsTransport.InProcessWorker => Awaf.Core.Loc.T("进程内索引引擎（InProcess）") + pidText,
            IndexDiagnosticsTransport.InProcessFallback => Awaf.Core.Loc.T("进程内回退（独立工作进程不可用）"),
            _ => Awaf.Core.Loc.T("进程内直接索引（未启用独立索引工作进程）"),
        };
    }

    static string FormatAggregate(int indexedCount, int totalCount, int usnCount, int entries, int directories, string fallback, string error, bool truncated)
    {
        string prefix;
        if (usnCount == indexedCount) prefix = Awaf.Core.Loc.T("索引：USN");
        else if (usnCount == 0) prefix = fallback.Length > 0 ? Awaf.Core.Loc.T("扫描回退：") + fallback : Awaf.Core.Loc.T("索引：扫描");
        else prefix = Awaf.Core.Loc.T("索引：USN + 扫描") + (fallback.Length > 0 ? "（" + fallback + "）" : "");
        var sb = new StringBuilder(prefix);
        string counts = FormatCounts(entries, directories);
        if (counts.Length > 0) sb.Append(" · ").Append(counts);
        if (totalCount > 1) sb.Append(" · ").Append(indexedCount).Append('/').Append(totalCount).Append(Awaf.Core.Loc.T(" 根"));
        if (truncated) sb.Append(Awaf.Core.Loc.T(" · 索引已截断"));
        if (error.Length > 0) sb.Append(Awaf.Core.Loc.T(" · 错误：")).Append(error);
        return sb.ToString();
    }

    /// <summary>
    /// Compact Quick Search diagnostic line: engine (USN / scan fallback), entry/folder coverage, truncation and
    /// clear reasons when roots fall back to direct scanning.
    /// </summary>
    public static string FormatQuickSearchSummary(
        IReadOnlyList<QuickSearchRootStatus> statuses,
        IReadOnlyList<IndexRootState> rootStates,
        bool loading,
        bool indexing,
        int progressDirectories,
        int progressEntries,
        string? error)
    {
        if (loading && (indexing || progressDirectories > 0 || progressEntries > 0))
        {
            string counts = FormatCounts(progressEntries, progressDirectories);
            return counts.Length > 0 ? Awaf.Core.Loc.T("索引：建立中 · ") + counts : Awaf.Core.Loc.T("索引：建立中");
        }
        if (loading && statuses.Count == 0) return Awaf.Core.Loc.T("索引：搜索中…");
        if (statuses.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(error)) return Awaf.Core.Loc.T("索引不可用：") + CleanLine(error);
            var loaded = new List<IndexRootState>();
            foreach (IndexRootState state in rootStates)
                if (state.Loaded) loaded.Add(state);
            if (loaded.Count > 0)
            {
                int entries = 0, dirs = 0, usn = 0;
                bool truncated = false;
                string fallback = "", loadedError = "";
                foreach (IndexRootState state in loaded)
                {
                    if (IsUsn(state)) usn++;
                    else if (fallback.Length == 0) fallback = CleanLine(state.UsnUnavailableReason);
                    entries += Math.Max(0, state.EntryCount);
                    dirs += Math.Max(0, state.DirectoriesScanned);
                    truncated |= state.Truncated;
                    if (loadedError.Length == 0) loadedError = CleanLine(state.LastError);
                }
                return FormatAggregate(loaded.Count, loaded.Count, usn, entries, dirs, fallback, loadedError, truncated);
            }
            return Awaf.Core.Loc.T("索引：尚未建立（输入关键字后按需加载）");
        }

        int indexedCount = 0, totalEntries = 0, totalDirs = 0, usnCount = 0;
        bool anyTruncated = false;
        string firstFallback = "", firstError = "", firstDirectReason = "";
        foreach (QuickSearchRootStatus status in statuses)
        {
            IndexRootState? state = FindRoot(rootStates, status.Root);
            if (status.Indexed && status.Error is null)
            {
                indexedCount++;
                if (state is not null)
                {
                    if (IsUsn(state)) usnCount++;
                    else if (firstFallback.Length == 0) firstFallback = CleanLine(state.UsnUnavailableReason);
                    totalEntries += Math.Max(0, state.EntryCount);
                    totalDirs += state.DirectoriesScanned > 0 ? state.DirectoriesScanned : Math.Max(0, status.DirectoriesScanned);
                    if (state.Truncated) anyTruncated = true;
                    if (firstError.Length == 0) firstError = CleanLine(state.LastError);
                }
                else
                {
                    totalDirs += Math.Max(0, status.DirectoriesScanned);
                }
                if (status.Truncated) anyTruncated = true;
            }
            else
            {
                if (status.Truncated) anyTruncated = true;
                string reason = FirstNonEmpty(
                    status.Error,
                    state?.LastError,
                    state?.UsnUnavailableReason,
                    Awaf.Core.Loc.T("索引不可用，已直接扫描目录。"));
                if (firstDirectReason.Length == 0) firstDirectReason = reason;
            }
        }

        if (indexedCount == statuses.Count)
            return FormatAggregate(indexedCount, statuses.Count, usnCount, totalEntries, totalDirs, firstFallback, firstError, anyTruncated);

        if (indexedCount == 0)
        {
            string reason = firstDirectReason.Length > 0
                ? firstDirectReason
                : FirstNonEmpty(error, Awaf.Core.Loc.T("索引不可用，已直接扫描目录。"));
            var sb = new StringBuilder(Awaf.Core.Loc.T("扫描回退：")).Append(reason);
            if (anyTruncated) sb.Append(Awaf.Core.Loc.T(" · 索引已截断"));
            return sb.ToString();
        }

        {
            string reason = firstDirectReason.Length > 0
                ? firstDirectReason
                : FirstNonEmpty(error, Awaf.Core.Loc.T("部分根目录索引不可用。"));
            var sb = new StringBuilder(Awaf.Core.Loc.T("部分扫描回退：")).Append(reason);
            string counts = FormatCounts(totalEntries, totalDirs);
            if (counts.Length > 0) sb.Append(" · ").Append(counts);
            sb.Append(Awaf.Core.Loc.T(" · 索引命中 ")).Append(indexedCount).Append('/').Append(statuses.Count).Append(Awaf.Core.Loc.T(" 根"));
            if (anyTruncated) sb.Append(Awaf.Core.Loc.T(" · 索引已截断"));
            return sb.ToString();
        }
    }

    /// <summary>Multi-line tooltip/detail for the Quick Search diagnostic line.</summary>
    public static string FormatQuickSearchDetail(IndexDiagnosticsSnapshot snapshot, IReadOnlyList<QuickSearchRootStatus> statuses)
    {
        var sb = new StringBuilder(256);
        sb.Append(Awaf.Core.Loc.T("当前引擎：")).Append(FormatTransport(snapshot));
        if (snapshot.Status is { UsnEnabled: var usnEnabled })
            sb.Append(usnEnabled ? Awaf.Core.Loc.T(" · USN 已启用") : Awaf.Core.Loc.T(" · USN 已禁用"));
        if (!string.IsNullOrWhiteSpace(snapshot.Error))
            sb.Append('\n').Append(Awaf.Core.Loc.T("刷新诊断失败：")).Append(CleanLine(snapshot.Error));

        if (statuses.Count > 0)
        {
            foreach (QuickSearchRootStatus status in statuses)
            {
                IndexRootState? state = FindRoot(snapshot.Roots, status.Root);
                sb.Append('\n').Append(status.Root).Append('：');
                if (state is not null) sb.Append(FormatRootSummary(state));
                else if (!string.IsNullOrWhiteSpace(status.Error)) sb.Append(Awaf.Core.Loc.T("扫描回退：")).Append(CleanLine(status.Error));
                else if (status.Indexed) sb.Append(Awaf.Core.Loc.T("索引命中（")).Append(FormatCompactCount(status.DirectoriesScanned)).Append(Awaf.Core.Loc.T(" 目录）"));
                else sb.Append(Awaf.Core.Loc.T("直接扫描"));
            }
        }
        else if (snapshot.Roots.Count > 0)
        {
            foreach (IndexRootState root in snapshot.Roots.OrderBy(r => r.Root, StringComparer.OrdinalIgnoreCase))
                sb.Append('\n').Append(root.Root).Append('：').Append(FormatRootSummary(root));
        }
        else
        {
            sb.Append('\n').Append(Awaf.Core.Loc.T("尚无索引根诊断。"));
        }
        return sb.ToString();
    }

    /// <summary>Short engine badge for the Quick Search diagnostic line.</summary>
    public static string EngineBadge(IReadOnlyList<QuickSearchRootStatus> statuses, IReadOnlyList<IndexRootState> rootStates, bool contentMode, bool loading)
    {
        if (contentMode) return Awaf.Core.Loc.T("内容扫描");
        if (statuses.Count == 0)
        {
            if (loading) return Awaf.Core.Loc.T("索引");
            foreach (IndexRootState state in rootStates)
                if (state.Loaded && IsUsn(state)) return "USN";
            foreach (IndexRootState state in rootStates)
                if (state.Loaded) return Awaf.Core.Loc.T("扫描");
            return Awaf.Core.Loc.T("索引");
        }
        bool anyIndexed = false, anyUsn = false, allUsn = true;
        foreach (QuickSearchRootStatus status in statuses)
        {
            if (!status.Indexed || status.Error is not null) continue;
            anyIndexed = true;
            IndexRootState? state = FindRoot(rootStates, status.Root);
            if (state is not null && IsUsn(state)) anyUsn = true;
            else allUsn = false;
        }
        if (!anyIndexed) return Awaf.Core.Loc.T("直接扫描");
        if (!anyUsn) return Awaf.Core.Loc.T("扫描");
        return allUsn ? "USN" : Awaf.Core.Loc.T("USN+扫描");
    }
}
