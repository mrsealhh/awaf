namespace Awaf.Core;

/// <summary>
/// A reusable, thread-safe cooperative pause gate for background file work.
/// <para>
/// <see cref="Pause"/> suspends callers that reach <see cref="WaitIfPaused"/> or <see cref="WaitIfPausedAsync"/>
/// without polling, and <see cref="Resume"/> releases every waiter at once. Passing a cancelled token wakes
/// waiters immediately with <see cref="OperationCanceledException"/> even while the gate is paused.
/// </para>
/// </summary>
public sealed class OperationPauseGate
{
    readonly object _sync = new();
    bool _paused;
    TaskCompletionSource? _resume;

    /// <summary>True while the gate is paused. Reading this property never blocks.</summary>
    public bool IsPaused
    {
        get { lock (_sync) return _paused; }
    }

    /// <summary>Pauses the gate. Returns true when this call changed an active gate to paused.</summary>
    public bool Pause()
    {
        lock (_sync)
        {
            if (_paused) return false;
            _paused = true;
            _resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return true;
        }
    }

    /// <summary>Resumes the gate and releases all current waiters. Returns true when it was paused.</summary>
    public bool Resume()
    {
        TaskCompletionSource? released;
        lock (_sync)
        {
            if (!_paused) return false;
            _paused = false;
            released = _resume;
            _resume = null;
        }
        // Complete outside the lock; RunContinuationsAsynchronously keeps Resume non-reentrant.
        released?.TrySetResult();
        return true;
    }

    /// <summary>Toggles the paused state atomically and returns the resulting state.</summary>
    public bool Toggle()
    {
        TaskCompletionSource? released = null;
        bool paused;
        lock (_sync)
        {
            if (_paused)
            {
                _paused = false;
                released = _resume;
                _resume = null;
                paused = false;
            }
            else
            {
                _paused = true;
                _resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                paused = true;
            }
        }
        released?.TrySetResult();
        return paused;
    }

    /// <summary>Blocks the calling thread while the gate is paused. Cancellation wakes the waiter immediately.</summary>
    public void WaitIfPaused(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        while (true)
        {
            Task? wait;
            lock (_sync)
            {
                if (!_paused)
                {
                    ct.ThrowIfCancellationRequested();
                    return;
                }
                wait = _resume!.Task;
            }
            wait.Wait(ct);
            ct.ThrowIfCancellationRequested();
        }
    }

    /// <summary>Asynchronously waits while the gate is paused. Cancellation wakes the waiter immediately.</summary>
    public async ValueTask WaitIfPausedAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        while (true)
        {
            Task? wait;
            lock (_sync)
            {
                if (!_paused)
                {
                    ct.ThrowIfCancellationRequested();
                    return;
                }
                wait = _resume!.Task;
            }
            await wait.WaitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
    }
}
