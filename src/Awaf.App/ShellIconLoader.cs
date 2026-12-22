using System.Diagnostics;
using Awaf.Core;

namespace Awaf.App;

/// <summary>
/// Per-store background queue for Shell icon requests. The UI thread only enqueues lightweight request descriptors and
/// keeps rendering glyph fallbacks; one low-priority background worker resolves them FIFO (visible rows first),
/// deduplicating queued and in-flight keys and bounding the queue. Every completion bumps
/// <see cref="AwafStore.ShellIconVersion"/> on the UI thread so subscribed views swap glyphs for real icons.
/// Disposing cancels pending requests and suppresses late notifications.
/// </summary>
internal sealed class ShellIconLoader : IDisposable
{
    /// <summary>Maximum queued (not yet started) requests; overflow requests are dropped and retried on a later rebuild.</summary>
    public const int MaxQueue = 256;

    readonly AwafStore _store;
    readonly object _gate = new();
    readonly Queue<ShellIconRequest> _queue = new();
    readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    readonly Thread _worker;
    bool _disposed;
    bool _inFlight;
    int _resolved;
    int _dropped;
    int _canceled;
    int _deduped;
    int _queueHighWater;
    long _lastNotifyTick;

    /// <summary>Minimum interval between UI version bumps while a long queue is draining (still notifies immediately when idle).</summary>
    const int NotifyCoalesceMs = 50;

    public ShellIconLoader(AwafStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _worker = new Thread(WorkerMain) { IsBackground = true, Name = "Awaf.ShellIcons", Priority = ThreadPriority.BelowNormal };
        _worker.Start();
    }

    /// <summary>Requests waiting in the queue (excludes the one currently resolving, if any).</summary>
    public int PendingCount
    {
        get { lock (_gate) return _queue.Count; }
    }

    public bool IsWorkerAlive => _worker.IsAlive;
    public int ResolvedCount => Volatile.Read(ref _resolved);
    public int DroppedCount => Volatile.Read(ref _dropped);
    public int DedupedCount => Volatile.Read(ref _deduped);
    public int CanceledCount => Volatile.Read(ref _canceled);
    public int QueueHighWater => Volatile.Read(ref _queueHighWater);

    public bool IsDisposed
    {
        get { lock (_gate) return _disposed; }
    }

    /// <summary>
    /// Enqueues a request unless its key is already queued/in-flight. Returns true when newly queued; false when
    /// deduplicated, dropped by the bounded queue, or disposed.
    /// </summary>
    public bool Enqueue(ShellIconRequest request)
    {
        lock (_gate)
        {
            if (_disposed) return false;
            if (!_pending.Add(request.Key))
            {
                _deduped++;
                return false;
            }
            if (_queue.Count >= MaxQueue)
            {
                // Bounded queue: drop the newest request; rebuilds triggered by earlier completions retry it later.
                _pending.Remove(request.Key);
                _dropped++;
                return false;
            }
            _queue.Enqueue(request);
            if (_queue.Count > _queueHighWater) _queueHighWater = _queue.Count;
            Monitor.PulseAll(_gate);
            return true;
        }
    }

    void WorkerMain()
    {
        while (true)
        {
            ShellIconRequest request;
            lock (_gate)
            {
                while (!_disposed && _queue.Count == 0) Monitor.Wait(_gate);
                if (_disposed) return;
                request = _queue.Dequeue();
                _inFlight = true;
            }

            try
            {
                _ = ShellIconService.ResolveRequest(request, out _);
            }
            catch
            {
                // Resolve already swallows native failures into the failed-key cache; never let the worker die.
            }

            bool disposedNow;
            bool notifyNow = false;
            lock (_gate)
            {
                _inFlight = false;
                _pending.Remove(request.Key);
                disposedNow = _disposed;
                if (!disposedNow)
                {
                    _resolved++;
                    // Batch UI invalidations while many icons are resolving (O(n) rebuilds instead of O(n^2)) but notify
                    // immediately as soon as the queue drains so single icons appear on the very next frame.
                    long now = Environment.TickCount64;
                    if (_queue.Count == 0 || now - _lastNotifyTick >= NotifyCoalesceMs)
                    {
                        _lastNotifyTick = now;
                        notifyNow = true;
                    }
                }
                else
                {
                    _canceled++;
                }
                Monitor.PulseAll(_gate);
            }
            if (notifyNow)
            {
                try { _store.NotifyShellIconResolved(); }
                catch { /* late notification after host/store teardown must never take down the worker */ }
            }
        }
    }

    /// <summary>Test/diagnostic helper: waits until the queue is drained and no request is in flight.</summary>
    internal bool WaitForIdle(int timeoutMs = 5000)
    {
        var watch = Stopwatch.StartNew();
        lock (_gate)
        {
            while (_queue.Count > 0 || _inFlight)
            {
                int remaining = timeoutMs - (int)watch.ElapsedMilliseconds;
                if (remaining <= 0) return false;
                Monitor.Wait(_gate, remaining);
            }
            return true;
        }
    }

    /// <summary>Drops queued requests (for example when the Shell-icon setting is turned off) without disposing the worker.</summary>
    public void CancelPending()
    {
        lock (_gate)
        {
            if (_disposed || _queue.Count == 0) return;
            _canceled += _queue.Count;
            _queue.Clear();
            _pending.Clear();
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Cancels queued and in-flight work; late completions are ignored and never notify the store.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _canceled += _queue.Count;
            _queue.Clear();
            _pending.Clear();
            Monitor.PulseAll(_gate);
        }
        if (Thread.CurrentThread != _worker)
        {
            try { _worker.Join(500); } catch { }
        }
    }
}
