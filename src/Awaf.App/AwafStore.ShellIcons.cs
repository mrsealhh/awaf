using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    readonly object _shellIconLoaderGate = new();
    ShellIconLoader? _shellIconLoader;

    /// <summary>Bumped on the UI thread whenever a background Shell icon request completes, so views rebuild with real icons.</summary>
    public State<int> ShellIconVersion { get; } = new(0);

    internal ShellIconLoader? ShellIconLoaderForTests
    {
        get { lock (_shellIconLoaderGate) return _shellIconLoader; }
    }

    internal void RequestShellIcon(ShellIconRequest request)
    {
        if (_disposed) return;
        ShellIconLoader loader;
        lock (_shellIconLoaderGate)
        {
            if (_disposed) return;
            loader = _shellIconLoader ??= new ShellIconLoader(this);
        }
        loader.Enqueue(request);
    }

    internal void NotifyShellIconResolved()
    {
        if (_disposed) return;
        lock (_shellIconLoaderGate)
        {
            if (_disposed || _shellIconLoader is null || _shellIconLoader.IsDisposed) return;
        }
        // PostToUi marshals to the UI thread (queues until the host is registered) so views never mutate off-thread.
        PostToUi(() =>
        {
            ShellIconLoader? activeLoader;
            lock (_shellIconLoaderGate)
            {
                if (_disposed || _shellIconLoader is null || _shellIconLoader.IsDisposed) return;
                activeLoader = _shellIconLoader;
            }
            ShellIconVersion.Value++;
            if (activeLoader.PendingCount == 0) SchedulePostUseMemoryTrim();
        });
    }

    void DisposeShellIconLoader()
    {
        ShellIconLoader? loader;
        lock (_shellIconLoaderGate)
        {
            loader = _shellIconLoader;
            _shellIconLoader = null;
        }
        loader?.Dispose();
    }

    /// <summary>Drops queued icon work when the feature is turned off (icons already resolved stay cached).</summary>
    void CancelPendingShellIcons()
    {
        ShellIconLoader? loader;
        lock (_shellIconLoaderGate) loader = _shellIconLoader;
        loader?.CancelPending();
    }

    /// <summary>Toggles real Windows Shell icons for file rows, sidebar places and Home tiles (falls back to glyphs).</summary>
    public bool ToggleShellIcons()
    {
        bool enabled = !UseShellIcons.Peek();
        return SetShellIcons(enabled);
    }

    public bool SetShellIcons(bool enabled)
    {
        if (UseShellIcons.Peek() == enabled) return enabled;
        UseShellIcons.Value = enabled;
        if (!enabled) CancelPendingShellIcons();
        else ShellIconService.ResetEvictionSuppression();
        TabsVersion.Value++;
        SidebarVersion.Value++;
        Persist();
        return enabled;
    }
}
