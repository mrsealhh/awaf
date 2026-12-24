using Awaf.Core;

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
    FileIndexWorkerClient? _indexWorkerClient;

    /// <summary>True when this store is configured to use the isolated index worker (production host).</summary>
    public bool HasIndexWorkerClient => _indexWorkerOptions is not null;

    /// <summary>True while the index worker child process is alive.</summary>
    public bool IsIndexWorkerProcessActive => _indexWorkerClient?.IsWorkerProcessRunning == true;

    /// <summary>OS process id of the running index worker, or null.</summary>
    public int? IndexWorkerProcessId => _indexWorkerClient?.WorkerProcessId;

    /// <summary>True when the worker failed to launch and requests transparently use the in-process engine.</summary>
    public bool IsIndexWorkerInProcessFallback => _indexWorkerClient?.IsUsingInProcessFallback == true;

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
    /// Defers background warm-up of fixed-drive indexes into the worker process after startup settles. Does not hold
    /// worker index memory in the UI process; silently skipped when the worker falls back in-process (dev hosts).
    /// </summary>
    public void PrewarmIndexWorker()
    {
        if (_indexWorkerOptions is null || _disposed) return;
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
                    try { await client.RefreshAsync(root, full: false, progress: null, ct: default).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                    catch (Exception ex) when (ex is not OutOfMemoryException) { AppPaths.Log("index-worker-prewarm", ex); }
                }
                await client.TrimMemoryAsync().ConfigureAwait(false);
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
    /// persisted index files. Returns true when a running worker was stopped synchronously.
    /// </summary>
    public bool SuspendIndexWorker()
    {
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
