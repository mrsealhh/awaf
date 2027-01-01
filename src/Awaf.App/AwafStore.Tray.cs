using Awaf.Core;
using AwAUI.Platform;
using AwAUI.Threading;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    // ---- Tray & window state ---------------------------------------------------------------------------

    readonly Queue<Action> _pendingUiActions = new();
    readonly object _pendingUiLock = new();
    WindowPlacementSettings? _windowPlacement;
    bool _handlingTrayHide;
    bool _forceClose;
    TrayIconService? _trayService;
    ITrayMenuHost? _trayMenuHost;

    public State<bool> EnableTrayIcon { get; } = new(true);
    public State<bool> MinimizeToTray { get; } = new(false);
    public State<bool> CloseToTray { get; } = new(true);
    public State<bool> TrayMenuOpen { get; } = new(false);
    public State<int> TrayMenuIndex { get; } = new(0);
    public State<int> RecentVersion { get; } = new(0);

    /// <summary>
    /// Set by the desktop host when tray startup is deferred past the first frame. In that window the tray icon does
    /// not exist yet, so minimize-to-tray must keep minimizing normally instead of hiding the window unreachably.
    /// Headless/preview stores leave this false and keep the historical immediate behaviour.
    /// </summary>
    public bool TrayHostDeferred { get; set; }

    /// <summary>True once the deferred tray service has actually started; toggled by <see cref="DeferredTrayController"/>.</summary>
    public bool TrayAvailable { get; private set; }

    /// <summary>Whether minimizing to the notification area is currently safe (tray exists when startup defers it).</summary>
    public bool CanHideToTray => !TrayHostDeferred || TrayAvailable;

    public void SetTrayAvailable(bool available)
    {
        if (_disposed) return;
        TrayAvailable = available;
    }

    /// <summary>True while the main window is hidden to the notification area.</summary>
    public bool IsHiddenToTray { get; private set; }

    /// <summary>Set once the tray "退出" command has been triggered (real exit).</summary>
    public bool ExitRequested { get; private set; }

    /// <summary>Diagnostic counter incremented whenever the tray asks to restore the main window.</summary>
    public int TrayShowCount { get; private set; }

    /// <summary>Raised when the tray "退出" command is dispatched; the desktop host closes its window.</summary>
    public event Action? ExitRequestedByTray;

    /// <summary>Raised when <see cref="EnableTrayIcon"/> changes so the tray icon can be added/removed.</summary>
    public event Action? TrayEnabledChanged;

    void ApplyTraySettings(AwafSettings s)
    {
        EnableTrayIcon.Value = s.EnableTrayIcon;
        MinimizeToTray.Value = s.MinimizeToTray;
        CloseToTray.Value = s.CloseToTray;
        _windowPlacement = s.WindowPlacement?.Copy();
    }

    void WriteTraySettings(AwafSettings s)
    {
        s.EnableTrayIcon = EnableTrayIcon.Peek();
        s.MinimizeToTray = MinimizeToTray.Peek();
        s.CloseToTray = CloseToTray.Peek();
        s.WindowPlacement = _windowPlacement?.Copy();
    }

    public void SetEnableTrayIcon(bool enabled)
    {
        if (_disposed || EnableTrayIcon.Peek() == enabled) return;
        EnableTrayIcon.Value = enabled;
        if (!enabled)
        {
            CloseTrayMenu();
            if (IsHiddenToTray) ShowWindowFromTray();
        }
        Persist();
        try { TrayEnabledChanged?.Invoke(); } catch (Exception ex) { AppPaths.Log("tray-settings", ex); }
    }

    public void ToggleEnableTrayIcon() => SetEnableTrayIcon(!EnableTrayIcon.Peek());

    public void SetMinimizeToTray(bool enabled)
    {
        if (_disposed || MinimizeToTray.Peek() == enabled) return;
        MinimizeToTray.Value = enabled;
        if (!enabled && IsHiddenToTray) ShowWindowFromTray();
        Persist();
    }

    public void ToggleMinimizeToTray() => SetMinimizeToTray(!MinimizeToTray.Peek());

    public void SetCloseToTray(bool enabled)
    {
        if (_disposed || CloseToTray.Peek() == enabled) return;
        CloseToTray.Value = enabled;
        Persist();
    }

    public void ToggleCloseToTray() => SetCloseToTray(!CloseToTray.Peek());

    /// <summary>Thread/UI dispatcher accessor used by the tray menu host to marshal onto the UI thread.</summary>
    public IDispatcher? Dispatcher => DispatcherOverride ?? _uiRoot?.Host?.Dispatcher;

    /// <summary>Test seam: overrides the UI dispatcher used to marshal tray/menu work.</summary>
    internal IDispatcher? DispatcherOverride { get; set; }

    public void AttachTrayService(TrayIconService service)
    {
        if (_disposed || service is null) return;
        _trayService = service;
        if (_trayMenuHost is not null) service.MenuRequested = ShowTrayMenuAt;
        RefreshTrayTooltip();
    }

    public void DetachTrayService(TrayIconService service)
    {
        if (ReferenceEquals(_trayService, service))
        {
            _trayService = null;
            service.MenuRequested = null;
        }
    }

    public void AttachTrayMenuHost(ITrayMenuHost host)
    {
        if (_disposed || host is null) return;
        _trayMenuHost = host;
        if (_trayService is not null) _trayService.MenuRequested = ShowTrayMenuAt;
    }

    public void DetachTrayMenuHost(ITrayMenuHost host)
    {
        if (ReferenceEquals(_trayMenuHost, host))
        {
            _trayMenuHost = null;
            if (_trayService is not null) _trayService.MenuRequested = null;
        }
    }

    /// <summary>Pushes the current version/tab/folder/memory summary to the notification-area tooltip.</summary>
    public void RefreshTrayTooltip()
    {
        var service = _trayService;
        if (_disposed || service is null) return;
        service.UpdateTooltip(TrayMenuText.BuildTooltip(TrayMenuStatus.FromStore(this)));
    }

    /// <summary>Shows the custom card menu at the cursor position (physical pixels); marshals to the UI thread.</summary>
    public void ShowTrayMenuAt(int screenX, int screenY)
    {
        if (_disposed) return;
        var dispatcher = Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Post(() => ShowTrayMenuAt(screenX, screenY));
            return;
        }
        if (_disposed) return;
        RefreshTrayTooltip();
        TrayMenuIndex.Value = 0;
        TrayMenuOpen.Value = true;
        try
        {
            _trayMenuHost?.ShowAt(screenX, screenY);
        }
        catch (Exception ex)
        {
            AppPaths.Log("tray-menu-show", ex);
            HideTrayMenuCore();
        }
    }

    /// <summary>Closes the tray menu (Esc, keyboard activation, click-outside or app shutdown).</summary>
    public void CloseTrayMenu()
    {
        if (_disposed) return;
        var dispatcher = Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Post(CloseTrayMenu);
            return;
        }
        HideTrayMenuCore();
    }

    void HideTrayMenuCore()
    {
        if (!TrayMenuOpen.Peek()) return;
        TrayMenuOpen.Value = false;
        try { _trayMenuHost?.Hide(); } catch (Exception ex) { AppPaths.Log("tray-menu-hide", ex); }
    }

    public void MoveTrayMenuSelection(int delta)
    {
        if (_disposed || !TrayMenuOpen.Peek()) return;
        int count = TrayMenu.Items.Count;
        int next = TrayMenuLayout.StepSelection(TrayMenuIndex.Peek(), delta, count);
        if (next != TrayMenuIndex.Peek()) TrayMenuIndex.Value = next;
    }

    public void ActivateTrayMenuSelection()
    {
        if (_disposed || !TrayMenuOpen.Peek()) return;
        ActivateTrayMenuItem(Math.Clamp(TrayMenuIndex.Peek(), 0, Math.Max(0, TrayMenu.Items.Count - 1)));
    }

    /// <summary>Closes the menu then dispatches the action at <paramref name="index"/> in <see cref="TrayMenu.Items"/>.</summary>
    public void ActivateTrayMenuItem(int index)
    {
        if (_disposed) return;
        var items = TrayMenu.Items;
        if (index < 0 || index >= items.Count) return;
        var command = items[index].Command;
        CloseTrayMenu();
        ExecuteTrayCommand(command);
    }

    /// <summary>Executes one tray command directly on the calling (UI) thread.</summary>
    public void ExecuteTrayCommand(TrayCommand command)
    {
        if (_disposed) return;
        switch (command)
        {
            case TrayCommand.ShowWindow:
                ShowWindowFromTray();
                break;
            case TrayCommand.ToggleWindow:
                ToggleWindowFromTray();
                break;
            case TrayCommand.QuickSearch:
                ShowWindowFromTray();
                OpenQuickSearch();
                break;
            case TrayCommand.TaskCenter:
                ShowWindowFromTray();
                OpenTaskCenter();
                break;
            case TrayCommand.History:
                ShowWindowFromTray();
                OpenHistory();
                break;
            case TrayCommand.ReleaseMemory:
                var summary = ReleaseMemoryNow();
                Notify(summary.Trimmed ? Awaf.Core.Loc.T("已释放缓存内存") : Awaf.Core.Loc.T("缓存已清理"), NoticeKind.Success);
                RefreshTrayTooltip();
                break;
            case TrayCommand.CheckUpdates:
                ShowWindowFromTray();
                OpenUpdateDialog();
                break;
            case TrayCommand.Settings:
                ShowWindowFromTray();
                OpenSettings();
                break;
            case TrayCommand.Exit:
                RequestExitFromTray();
                break;
        }
    }

    /// <summary>Left-click / menu toggle: hides a visible window to the tray, otherwise restores and activates it.</summary>
    public void ToggleWindowFromTray()
    {
        if (_disposed) return;
        if (IsHiddenToTray) { ShowWindowFromTray(); return; }
        if (_window is null)
        {
            // Headless/test seam: no native window exists, so toggle the logical hidden state.
            HideWindowToTray();
            RefreshTrayTooltip();
            return;
        }
        if (!_window.IsVisible || _window.WindowState == WindowState.Minimized) ShowWindowFromTray();
        else HideWindowToTray();
        RefreshTrayTooltip();
    }

    /// <summary>
    /// Close-to-tray: called from the close button and the window's user-closing event. Returns true when the close
    /// was cancelled and the window was hidden to a working tray icon; false lets the real close proceed.
    /// </summary>
    public bool TryHideToTrayOnClose()
    {
        if (_disposed || _forceClose || ExitRequested || !CloseToTray.Peek() || !EnableTrayIcon.Peek() || !CanHideToTray)
            return false;
        if (_window is { IsClosed: true }) return false;
        CaptureWindowPlacement();
        Persist();
        CloseTrayMenu();
        HideWindowToTray();
        return IsHiddenToTray;
    }

    /// <summary>Title-bar close button entry: hides to tray when enabled, otherwise performs a real close.</summary>
    public void RequestWindowClose()
    {
        if (_disposed) return;
        if (TryHideToTrayOnClose()) return;
        CloseWindow();
    }

    /// <summary>True while a programmatic real close (update install, tray Exit) bypasses close-to-tray.</summary>
    public bool ForceCloseRequested => _forceClose;

    /// <summary>Hides the main window to the notification area without exiting.</summary>
    public void HideWindowToTray()
    {
        if (_disposed) return;
        // Deferred tray startup: never hide the window before an icon exists to restore it.
        if (!CanHideToTray) return;
        CloseTrayMenu();
        if (_window is not null)
        {
            if (_window.IsClosed) return;
            try
            {
                _handlingTrayHide = true;
                _window.Hide();
                IsHiddenToTray = true;
                if (_window.WindowState == WindowState.Minimized)
                    _window.WindowState = WindowState.Normal;
            }
            catch (Exception ex) { AppPaths.Log("tray-hide", ex); }
            finally { _handlingTrayHide = false; }
            EnterTrayIdle();
            RefreshTrayTooltip();
            return;
        }
        IsHiddenToTray = true;
        EnterTrayIdle();
        RefreshTrayTooltip();
    }

    /// <summary>Shows, restores and activates the main window (used by tray clicks, tray menu and second-instance activation).</summary>
    public void ShowWindowFromTray()
    {
        if (_disposed) return;
        CloseTrayMenu();
        TrayShowCount++;
        bool wasHidden = IsHiddenToTray;
        IsHiddenToTray = false;
        if (wasHidden) LeaveTrayIdle();
        var window = _window;
        if (window is null || window.IsClosed)
        {
            RefreshTrayTooltip();
            return;
        }
        try
        {
            bool wasMinimized = window.WindowState == WindowState.Minimized;
            if (wasMinimized) window.WindowState = WindowState.Normal;
            bool needsShow = wasHidden || wasMinimized || !window.IsVisible;
            if (needsShow) window.Show();
            // Repeated tray notifications (single/double click sequences) are idempotent here: the window is only
            // restored/kept visible and activated, never hidden.
            window.Activate();
            window.BringToFront();
        }
        catch (Exception ex)
        {
            AppPaths.Log("tray-show", ex);
        }
        RefreshTrayTooltip();
    }

    /// <summary>Real exit requested from the tray menu (explicit exit ignores CloseToTray and really closes Awaf).</summary>
    public void RequestExitFromTray()
    {
        if (_disposed) return;
        CloseTrayMenu();
        ExitRequested = true;
        var handler = ExitRequestedByTray;
        if (handler is not null)
        {
            try { handler(); } catch (Exception ex) { AppPaths.Log("tray-exit", ex); }
            return;
        }
        if (_window is not null && !_window.IsClosed) CloseWindow();
    }

    // ---- Window placement ------------------------------------------------------------------------------

    /// <summary>Last captured window placement (clone); null until captured or loaded from settings.</summary>
    public WindowPlacementSettings? SavedWindowPlacement => _windowPlacement?.Copy();

    /// <summary>Normalized placement to apply at startup, or null for legacy profiles (default 1440x900).</summary>
    public WindowPlacementSettings? ResolveStartupWindowPlacement(ScreenRect? virtualScreen = null)
    {
        if (_windowPlacement is null) return null;
        ScreenRect screen = virtualScreen ?? WindowPlacementNative.GetVirtualScreenRect();
        return WindowPlacementRules.Normalize(_windowPlacement, screen);
    }

    /// <summary>Captures the live window bounds/state into memory (persisted on close).</summary>
    public void CaptureWindowPlacement()
    {
        if (_disposed || _window is null || _window.IsClosed) return;
        try
        {
            if (_window.WindowState == WindowState.Minimized) return;
            var placement = _window.GetPlacement();
            if (placement.State == WindowState.Minimized) return;
            int width = (int)Math.Round(placement.Size.Width);
            int height = (int)Math.Round(placement.Size.Height);
            if (width <= 0 || height <= 0) return;
            var raw = new WindowPlacementSettings
            {
                X = (int)Math.Round(placement.Position.X),
                Y = (int)Math.Round(placement.Position.Y),
                Width = width,
                Height = height,
                Maximized = placement.State == WindowState.Maximized || _window.WindowState == WindowState.Maximized,
            };
            _windowPlacement = WindowPlacementRules.NormalizeForStorage(raw);
        }
        catch (Exception ex)
        {
            AppPaths.Log("window-placement-capture", ex);
        }
    }

    /// <summary>Validates against the virtual screen, stores the placement and persists settings.</summary>
    public void SaveWindowPlacement(WindowPlacementSettings placement, ScreenRect? virtualScreen = null)
    {
        if (_disposed || placement is null) return;
        ScreenRect screen = virtualScreen ?? WindowPlacementNative.GetVirtualScreenRect();
        _windowPlacement = WindowPlacementRules.NormalizeForStorage(WindowPlacementRules.Normalize(placement, screen));
        Persist();
    }

    void HookWindowPlacement(Window window)
    {
        window.PositionChanged += _ => CaptureWindowPlacement();
        window.StateChanged += w =>
        {
            if (!_handlingTrayHide && w.WindowState == WindowState.Minimized && MinimizeToTray.Peek() && EnableTrayIcon.Peek() && CanHideToTray)
                HideWindowToTray();
            if (w.WindowState != WindowState.Minimized) CaptureWindowPlacement();
        };
    }

    // ---- Recent cleanup --------------------------------------------------------------------------------

    /// <summary>Clears recent locations and recent files, persists and refreshes Home/sidebar views.</summary>
    public void ClearRecentPlacesAndFiles()
    {
        if (_disposed) return;
        bool hadAny = _recentLocations.Count > 0 || _recentFiles.Count > 0;
        _recentLocations.Clear();
        _recentFiles.Clear();
        RecentVersion.Value++;
        SidebarVersion.Value++;
        TabsVersion.Value++;
        Persist();
        if (hadAny) Notify(Awaf.Core.Loc.T("已清除最近位置与最近文件。"), NoticeKind.Success);
        else Notify(Awaf.Core.Loc.T("没有可清除的最近记录。"), NoticeKind.Info);
    }

    // ---- UI dispatcher & second-instance activation ----------------------------------------------------

    /// <summary>Posts work to the UI dispatcher; queues until the host is registered (early second-instance messages).</summary>
    public void PostToUi(Action action)
    {
        if (_disposed || action is null) return;
        var root = _uiRoot;
        if (root is null)
        {
            lock (_pendingUiLock) _pendingUiActions.Enqueue(action);
            return;
        }
        var dispatcher = root.Host?.Dispatcher;
        if (dispatcher is null)
        {
            action();
            return;
        }
        if (dispatcher.CheckAccess()) action();
        else dispatcher.Post(action);
    }

    void FlushPendingUiActions()
    {
        List<Action> pending;
        lock (_pendingUiLock)
        {
            if (_pendingUiActions.Count == 0) return;
            pending = [.. _pendingUiActions];
            _pendingUiActions.Clear();
        }
        foreach (var action in pending) PostToUi(action);
    }

    /// <summary>Called for a second instance's forwarded command line: restore the window and open the path.</summary>
    public void HandleSecondInstanceActivation(string? path)
    {
        if (_disposed) return;
        StartupTrace.Mark("second-instance-activated");
        if (string.IsNullOrWhiteSpace(path)) ShowWindowFromTray();
        else _ = OpenExternalLocationAsync(path);
    }

    /// <summary>
    /// Opens a folder (or a file's parent folder selecting the file) forwarded from the shell/second instance.
    /// Opens in a new tab so the current workspace is preserved; invalid or missing paths show a friendly notice.
    /// </summary>
    public async Task<bool> OpenExternalLocationAsync(string? rawPath, bool newTab = true)
    {
        if (_disposed) return false;
        ShowWindowFromTray();
        string text = (rawPath ?? "").Trim().Trim('"').Trim();
        if (text.Length == 0) return true;
        if (!PathUtil.TryNormalize(text, null, out string path, out string error))
        {
            Notify(Awaf.Core.Loc.T("无法打开路径：") + error, NoticeKind.Warning);
            return false;
        }
        string? selectPath = null;
        string location = path;
        if (File.Exists(path) && !Directory.Exists(path))
        {
            selectPath = path;
            location = Path.GetDirectoryName(path) ?? "";
        }
        if (location.Length == 0 || (!Locations.IsHome(location) && !Directory.Exists(location)))
        {
            Notify(Awaf.Core.Loc.T($"找不到路径“{path}”。"), NoticeKind.Warning);
            return false;
        }
        if (newTab)
        {
            _tabs.Add(new WorkspaceTab(location));
            ActiveTab.Value = _tabs.Count - 1;
            ResetTransientForNavigation();
            TabsVersion.Value++;
            return await LoadLocationAsync(location, selectPath).ConfigureAwait(true);
        }
        return await NavigateAsync(location, addToHistory: true, forceReload: true, selectPath: selectPath).ConfigureAwait(true);
    }
}
