using Awaf.Core;

namespace Awaf.App;

/// <summary>
/// Defers creation/start of the notification-area icon until after the window has presented its first frame, so the
/// hidden Win32 message window, icon extraction and Shell_NotifyIcon work never sit on the startup critical path.
/// While the tray is pending, <see cref="AwafStore.TrayHostDeferred"/> keeps minimize-to-tray from hiding the window
/// without an icon to restore it. All scheduling is idempotent and a Dispose before the timer fires cancels cleanly.
/// </summary>
public sealed class DeferredTrayController : IDisposable
{
    readonly AwafStore _store;
    readonly Func<TrayIconService> _factory;
    readonly Action<Action, int>? _scheduleOverride;
    readonly object _gate = new();
    Timer? _timer;
    long _dueTick;
    bool _hasDeadline;
    TrayIconService? _tray;
    bool _started;
    bool _disposed;
    int _startCount;

    /// <param name="store">Owning store; receives tray availability updates.</param>
    /// <param name="factory">Creates the tray service (called at most once on the UI thread).</param>
    /// <param name="scheduleOverride">Test seam replacing the timer: receives (callback, delayMs) and is expected to invoke the callback when the delay elapses.</param>
    public DeferredTrayController(AwafStore store, Func<TrayIconService> factory, Action<Action, int>? scheduleOverride = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _scheduleOverride = scheduleOverride;
    }

    public bool IsStarted
    {
        get { lock (_gate) return _started && !_disposed; }
    }

    public bool HasPendingStart
    {
        get { lock (_gate) return !_disposed && !_started && _hasDeadline; }
    }

    /// <summary>Number of times the factory was started (0 or 1).</summary>
    public int StartCount => Volatile.Read(ref _startCount);

    /// <summary>Delay requested for the pending start, or null when nothing is scheduled.</summary>
    public int? PendingDelayMs
    {
        get { lock (_gate) return !_disposed && !_started && _hasDeadline ? (int)Math.Max(0, _dueTick - Environment.TickCount64) : null; }
    }

    /// <summary>Currently started tray service (null before start or after dispose).</summary>
    public TrayIconService? Service
    {
        get { lock (_gate) return _tray; }
    }

    /// <summary>
    /// Requests a deferred start after <paramref name="delayMs"/>. Calling again before the deadline only reschedules when
    /// the new deadline is earlier, so repeated activation signals never stack timers or start the tray twice.
    /// </summary>
    public void Schedule(int delayMs = 120)
    {
        int delay = Math.Max(0, delayMs);
        Action<Action, int>? overrideScheduler = null;
        lock (_gate)
        {
            if (_disposed || _started) return;
            long due = Environment.TickCount64 + delay;
            if (_hasDeadline && due >= _dueTick) return;
            _dueTick = due;
            _hasDeadline = true;
            if (_scheduleOverride is not null)
            {
                overrideScheduler = _scheduleOverride;
            }
            else
            {
                _timer?.Dispose();
                _timer = new Timer(_ => _store.PostToUi(StartNow), null, delay, Timeout.Infinite);
            }
        }
        // Invoke the test seam outside the lock so it may fire synchronously or from a test-controlled scheduler.
        overrideScheduler?.Invoke(StartNow, delay);
    }

    /// <summary>Starts the tray service now (UI thread; also used by the test timer seam).</summary>
    internal void StartNow()
    {
        TrayIconService? tray = null;
        lock (_gate)
        {
            if (_disposed || _started) return;
            _started = true;
            _hasDeadline = false;
            _timer?.Dispose();
            _timer = null;
        }
        try
        {
            tray = _factory();
            _store.AttachTrayService(tray);
            // Never block the UI thread for tray readiness; the tray thread signals readiness on its own.
            tray.Start(waitForReady: false);
        }
        catch (Exception ex)
        {
            AppPaths.Log("tray-start", ex);
            if (tray is not null)
            {
                try { _store.DetachTrayService(tray); } catch { }
                try { tray.Dispose(); } catch { }
            }
            lock (_gate)
            {
                if (!_disposed) _started = false;
            }
            return;
        }
        bool disposeNow;
        lock (_gate)
        {
            disposeNow = _disposed;
            if (!disposeNow) _tray = tray;
        }
        if (disposeNow)
        {
            try { _store.DetachTrayService(tray); } catch { }
            try { tray?.Dispose(); } catch { }
            return;
        }
        Interlocked.Increment(ref _startCount);
        _store.SetTrayAvailable(true);
        StartupTrace.Mark("tray-started");
    }

    public void Dispose()
    {
        TrayIconService? tray;
        bool hadPendingOrStarted;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _hasDeadline = false;
            _timer?.Dispose();
            _timer = null;
            tray = _tray;
            _tray = null;
            hadPendingOrStarted = _started || tray is not null;
            _started = true;
        }
        if (tray is not null)
        {
            try { _store.DetachTrayService(tray); } catch { }
            try { tray.Dispose(); } catch { }
        }
        if (hadPendingOrStarted) _store.SetTrayAvailable(false);
    }
}
