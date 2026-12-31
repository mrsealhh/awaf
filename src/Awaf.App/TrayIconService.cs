using System.Runtime.InteropServices;
using Awaf.Core;

namespace Awaf.App;

/// <summary>Commands exposed by the notification-area icon, its card menu and left-click action.</summary>
public enum TrayCommand
{
    ShowWindow,
    QuickSearch,
    TaskCenter,
    History,
    CheckUpdates,
    Exit,
    ReleaseMemory,
    Settings,
    ToggleWindow,
}

public enum TrayNotifyAction
{
    None,
    ShowWindow,
    ContextMenu,
    /// <summary>Legacy value; tray icon notifications never toggle/hide anymore (explicit menu commands still do).</summary>
    ToggleWindow,
}

public sealed record TrayMenuItem(uint Id, string Label, TrayCommand Command, bool SeparatorBefore = false,
    string Icon = "", bool Danger = false, string? Hint = null);

/// <summary>Pure description of the tray popup menu (shared by the custom card menu, Win32 fallback and headless tests).</summary>
public static class TrayMenu
{
    public const uint IdShow = 1;
    public const uint IdQuickSearch = 2;
    public const uint IdTaskCenter = 3;
    public const uint IdHistory = 4;
    public const uint IdCheckUpdates = 5;
    public const uint IdExit = 6;
    public const uint IdReleaseMemory = 7;
    public const uint IdSettings = 8;

    public static IReadOnlyList<TrayMenuItem> Items =>
    [
        new(IdShow, Awaf.Core.Loc.T("显示/隐藏窗口"), TrayCommand.ToggleWindow, Icon: "window"),
        new(IdQuickSearch, Awaf.Core.Loc.T("快速搜索 (Ctrl+Shift+S)"), TrayCommand.QuickSearch, Icon: "search"),
        new(IdTaskCenter, Awaf.Core.Loc.T("任务中心 (Ctrl+Shift+J)"), TrayCommand.TaskCenter, Icon: "tasks"),
        new(IdHistory, Awaf.Core.Loc.T("操作历史 (Ctrl+Shift+O)"), TrayCommand.History, Icon: "history"),
        new(IdReleaseMemory, Awaf.Core.Loc.T("释放内存"), TrayCommand.ReleaseMemory, Icon: "memory"),
        new(IdCheckUpdates, Awaf.Core.Loc.T("检查更新"), TrayCommand.CheckUpdates, Icon: "update"),
        new(IdSettings, Awaf.Core.Loc.T("设置"), TrayCommand.Settings, Icon: "settings"),
        new(IdExit, Awaf.Core.Loc.T("退出 Awaf"), TrayCommand.Exit, SeparatorBefore: true, Icon: "power", Danger: true),
    ];

    public static TrayCommand? CommandForId(uint id)
    {
        foreach (var item in Items)
            if (item.Id == id) return item.Command;
        return null;
    }

    /// <summary>Resolves labels that depend on live window state (the first action toggles show/hide).</summary>
    public static IReadOnlyList<TrayMenuItem> ResolveItems(bool windowHidden)
    {
        var resolved = new TrayMenuItem[Items.Count];
        for (int i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            resolved[i] = item.Command == TrayCommand.ToggleWindow
                ? item with { Label = windowHidden ? Awaf.Core.Loc.T("显示 Awaf") : Awaf.Core.Loc.T("隐藏到托盘"), Hint = windowHidden ? Awaf.Core.Loc.T("恢复并激活主窗口") : Awaf.Core.Loc.T("隐藏主窗口到系统托盘") }
                : item;
        }
        return resolved;
    }
}

/// <summary>Pure notification-event classification for NOTIFYICON_VERSION_4 (plus legacy fallbacks).</summary>
public static class TrayNotify
{
    public const int WM_LBUTTONUP = 0x0202;
    public const int WM_LBUTTONDBLCLK = 0x0203;
    public const int WM_RBUTTONUP = 0x0205;
    public const int WM_CONTEXTMENU = 0x007B;
    public const int NIN_SELECT = 0x0400;
    public const int NIN_KEYSELECT = 0x0401;

    public static TrayNotifyAction Classify(int mouseMessage)
    {
        // Left click / keyboard select / double click only restore and activate the window. NOTIFYICON_VERSION_4
        // can deliver several of these for one gesture (NIN_SELECT, WM_LBUTTONUP, WM_LBUTTONDBLCLK); every one maps
        // to the idempotent show action so repeated notifications can never hide or flicker the window.
        if (mouseMessage is NIN_SELECT or NIN_KEYSELECT or WM_LBUTTONUP or WM_LBUTTONDBLCLK)
            return TrayNotifyAction.ShowWindow;
        if (mouseMessage is WM_CONTEXTMENU or WM_RBUTTONUP)
            return TrayNotifyAction.ContextMenu;
        return TrayNotifyAction.None;
    }
}

/// <summary>
/// System tray icon backed by a dedicated hidden top-level message window on a background STA thread
/// (its own GetMessage/DispatchMessage loop). It does not depend on AwAUI's message loop; callbacks are
/// marshalled onto the AwAUI UI thread through <see cref="AwafStore.PostToUi"/>.
/// The non-native mode is a headless test seam: it keeps the same state transitions and command dispatch
/// without touching Win32.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    public const string Tooltip = "Awaf — Orbit through your files";
    public const int MaxTooltipLength = 127;
    const string WindowClassName = "AwafTrayHiddenWindow";
    const uint TrayIconId = 1;
    const uint WM_TRAYICON = 0x8000 + 41;
    const uint WM_TRAY_SYNC = 0x8000 + 42;
    const uint WM_TRAY_TIP = 0x8000 + 43;
    const uint WM_CLOSE = 0x0010;
    const uint WM_NULL = 0x0000;

    const uint NIM_ADD = 0x00000000;
    const uint NIM_MODIFY = 0x00000001;
    const uint NIM_DELETE = 0x00000002;
    const uint NIM_SETVERSION = 0x00000004;

    const uint NIF_MESSAGE = 0x00000001;
    const uint NIF_ICON = 0x00000002;
    const uint NIF_TIP = 0x00000004;
    const uint NIF_SHOWTIP = 0x00000080;
    const uint NOTIFYICON_VERSION_4 = 4;

    const uint MF_STRING = 0x00000000;
    const uint MF_SEPARATOR = 0x00000800;
    const uint TPM_RETURNCMD = 0x0100;
    const uint TPM_RIGHTBUTTON = 0x0002;
    const uint TPM_NONOTIFY = 0x0080;

    readonly AwafStore _store;
    readonly bool _native;
    readonly Action<Action> _uiDispatch;
    readonly object _lifeLock = new();
    readonly ManualResetEventSlim _ready = new(false);

    Thread? _thread;
    bool _started;
    bool _disposed;
    volatile bool _desiredEnabled;
    volatile bool _iconVisible;
    int _taskbarRebuildCount;
    IntPtr _trayHwnd;
    uint _taskbarCreatedMessage;
    IntPtr _hicon;
    bool _ownsIcon;
    bool _iconAdded;
    string _tooltip = Tooltip;
    WndProcDelegate? _wndProc;

    public TrayIconService(AwafStore store, bool native = true, Action<Action>? uiDispatch = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _native = native;
        _uiDispatch = uiDispatch ?? (action => _store.PostToUi(action));
        _desiredEnabled = store.EnableTrayIcon.Peek();
    }

    public bool IsNativeMode => _native;
    public bool IsIconVisible => _iconVisible;
    public int TaskbarRebuildCount => Volatile.Read(ref _taskbarRebuildCount);
    public IntPtr MessageWindowHandle => _trayHwnd;
    public string TooltipText => Volatile.Read(ref _tooltip) ?? Tooltip;

    /// <summary>
    /// Receives right-click screen coordinates (physical pixels). Wired by the store when a custom card menu host is
    /// attached; when null the tray service keeps the plain Win32 TrackPopupMenu fallback.
    /// </summary>
    public Action<int, int>? MenuRequested { get; set; }

    /// <summary>Updates the notification-area tooltip immediately (or on the tray thread when native).</summary>
    public void UpdateTooltip(string? text)
    {
        if (_disposed) return;
        string value = string.IsNullOrWhiteSpace(text) ? Tooltip : text!.Trim();
        if (value.Length > MaxTooltipLength) value = value[..MaxTooltipLength];
        if (string.Equals(Volatile.Read(ref _tooltip), value, StringComparison.Ordinal)) return;
        Volatile.Write(ref _tooltip, value);
        if (!_native || !OperatingSystem.IsWindows()) return;
        IntPtr hwnd = _trayHwnd;
        if (hwnd != IntPtr.Zero) PostMessageW(hwnd, WM_TRAY_TIP, IntPtr.Zero, IntPtr.Zero);
    }

    public void Start(bool waitForReady = true)
    {
        lock (_lifeLock)
        {
            if (_disposed || _started) return;
            _started = true;
            _desiredEnabled = _store.EnableTrayIcon.Peek();
            _store.TrayEnabledChanged += OnStoreTrayEnabledChanged;
        }

        if (!_native || !OperatingSystem.IsWindows())
        {
            _iconVisible = _desiredEnabled;
            SignalReady();
            return;
        }

        _thread = new Thread(TrayThreadMain) { IsBackground = true, Name = "Awaf.Tray", Priority = ThreadPriority.BelowNormal };
        try { _thread.SetApartmentState(ApartmentState.STA); } catch { }
        _thread.Start();
        // Deferred desktop startup uses waitForReady:false so no caller ever blocks on icon extraction / Shell_NotifyIcon.
        if (waitForReady) _ready.Wait(TimeSpan.FromSeconds(2));
    }

    /// <summary>True once the native tray thread signaled readiness (or the non-native seam was started).</summary>
    internal bool IsReady
    {
        get { try { return _ready.IsSet; } catch (ObjectDisposedException) { return false; } }
    }

    void SignalReady()
    {
        try { _ready.Set(); }
        catch (ObjectDisposedException) { }
    }

    void OnStoreTrayEnabledChanged() => SyncEnabled();

    /// <summary>Applies <see cref="AwafStore.EnableTrayIcon"/> to the tray icon (add/remove).</summary>
    public void SyncEnabled()
    {
        if (_disposed) return;
        bool enabled = _store.EnableTrayIcon.Peek();
        _desiredEnabled = enabled;
        if (!_native || !OperatingSystem.IsWindows())
        {
            _iconVisible = enabled;
            return;
        }
        IntPtr hwnd = _trayHwnd;
        if (hwnd != IntPtr.Zero) PostMessageW(hwnd, WM_TRAY_SYNC, enabled ? (IntPtr)1 : IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Handles an Explorer restart (TaskbarCreated broadcast): re-adds the icon if enabled.</summary>
    public void HandleTaskbarCreated()
    {
        if (_disposed) return;
        Interlocked.Increment(ref _taskbarRebuildCount);
        if (!_native || !OperatingSystem.IsWindows())
        {
            if (_desiredEnabled) _iconVisible = true;
            return;
        }
        _iconAdded = false;
        if (_desiredEnabled && _trayHwnd != IntPtr.Zero) AddIconCore();
        else _iconVisible = false;
    }

    /// <summary>
    /// Runs one tray command on the UI thread. Menu clicks, tray left clicks and tests all funnel through here.
    /// Hidden-window overlays are preceded by a restore so quick search/task center/history are visible.
    /// </summary>
    public void Dispatch(TrayCommand command)
    {
        if (_disposed) return;
        _uiDispatch(() =>
        {
            if (_disposed) return;
            _store.ExecuteTrayCommand(command);
        });
    }

    public void Dispose()
    {
        lock (_lifeLock)
        {
            if (_disposed) return;
            _disposed = true;
            _store.TrayEnabledChanged -= OnStoreTrayEnabledChanged;
        }
        MenuRequested = null;
        try { _store.CloseTrayMenu(); } catch { }

        if (_native && OperatingSystem.IsWindows())
        {
            Thread? thread = _thread;
            if (thread is not null && thread.IsAlive)
            {
                // The window handle may not exist yet if Dispose races the tray thread's startup; keep posting WM_CLOSE
                // while the thread finishes creating its hidden window instead of blocking for the full join timeout.
                long deadline = Environment.TickCount64 + 2000;
                while (thread.IsAlive && Environment.TickCount64 < deadline)
                {
                    IntPtr hwnd = _trayHwnd;
                    if (hwnd != IntPtr.Zero) PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    thread.Join(15);
                }
            }
        }
        _iconVisible = false;
        _ready.Dispose();
    }

    // ---- Native tray thread ----------------------------------------------------------------------------

    void TrayThreadMain()
    {
        IntPtr hInstance = IntPtr.Zero;
        try
        {
            _wndProc = WindowProc;
            hInstance = GetModuleHandleW(null);
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = hInstance,
                lpszClassName = WindowClassName,
            };
            if (RegisterClassExW(ref wc) == 0)
            {
                AppPaths.Log("tray-class", "RegisterClassExW failed: " + Marshal.GetLastWin32Error().ToString(System.Globalization.CultureInfo.InvariantCulture));
                return;
            }

            _trayHwnd = CreateWindowExW(0, WindowClassName, "Awaf.Tray", 0, 0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
            if (_trayHwnd == IntPtr.Zero)
            {
                AppPaths.Log("tray-window", "CreateWindowExW failed: " + Marshal.GetLastWin32Error().ToString(System.Globalization.CultureInfo.InvariantCulture));
                UnregisterClassW(WindowClassName, hInstance);
                return;
            }

            _taskbarCreatedMessage = RegisterWindowMessageW("Taskbar Created");
            // Dispose may have raced window creation (deferred start); quit immediately instead of entering the loop.
            if (_disposed)
            {
                PostQuitMessage(0);
                return;
            }
            _hicon = LoadTrayIcon(out _ownsIcon);
            if (_desiredEnabled) AddIconCore();
            SignalReady();

            while (GetMessageW(out MSG msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("tray-thread", ex);
        }
        finally
        {
            DeleteIconCore();
            if (_hicon != IntPtr.Zero)
            {
                if (_ownsIcon) DestroyIcon(_hicon);
                _hicon = IntPtr.Zero;
            }
            if (_trayHwnd != IntPtr.Zero)
            {
                DestroyWindow(_trayHwnd);
                _trayHwnd = IntPtr.Zero;
            }
            if (hInstance != IntPtr.Zero) UnregisterClassW(WindowClassName, hInstance);
            SignalReady();
        }
    }

    IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (_taskbarCreatedMessage != 0 && msg == _taskbarCreatedMessage)
            {
                HandleTaskbarCreated();
                return IntPtr.Zero;
            }
            switch (msg)
            {
                case WM_CLOSE:
                    PostQuitMessage(0);
                    return IntPtr.Zero;
                case WM_TRAY_SYNC:
                    if (wParam != IntPtr.Zero)
                    {
                        if (!_iconAdded) AddIconCore();
                    }
                    else
                    {
                        DeleteIconCore();
                    }
                    return IntPtr.Zero;
                case WM_TRAY_TIP:
                    if (_iconAdded) ModifyTooltipCore();
                    return IntPtr.Zero;
                case WM_TRAYICON:
                {
                    int mouseMessage = (int)((long)lParam & 0xFFFF);
                    HandleNotifyMessage(mouseMessage);
                    return IntPtr.Zero;
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("tray-wndproc", ex);
        }
        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    /// <summary>
    /// Test seam mirroring the WM_TRAYICON WindowProc branch: classifies one notification mouse message and dispatches
    /// the show/context-menu action. Left clicks never reach the window toggle command.
    /// </summary>
    internal void HandleNotifyMessage(int mouseMessage)
    {
        if (_disposed) return;
        TrayNotifyAction action = TrayNotify.Classify(mouseMessage);
        if (action == TrayNotifyAction.ShowWindow) Dispatch(TrayCommand.ShowWindow);
        else if (action == TrayNotifyAction.ContextMenu) ShowContextMenu();
    }

    void ShowContextMenu()
    {
        if (MenuRequested is { } presenter)
        {
            if (GetCursorPos(out POINT cursor))
            {
                try
                {
                    presenter(cursor.X, cursor.Y);
                    return;
                }
                catch (Exception ex)
                {
                    AppPaths.Log("tray-menu-present", ex);
                }
            }
        }
        // Fallback: plain Win32 popup (used when no custom menu host is attached, e.g. previews/headless).
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        try
        {
            foreach (var item in TrayMenu.Items)
            {
                if (item.SeparatorBefore) AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);
                AppendMenuW(menu, MF_STRING, (UIntPtr)item.Id, item.Label);
            }
            SetMenuDefaultItem(menu, TrayMenu.IdShow, 0);
            if (!GetCursorPos(out POINT pt)) return;
            SetForegroundWindow(_trayHwnd);
            int cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY, pt.X, pt.Y, _trayHwnd, IntPtr.Zero);
            PostMessageW(_trayHwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);
            if (cmd > 0 && TrayMenu.CommandForId((uint)cmd) is { } command) Dispatch(command);
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    void AddIconCore()
    {
        if (_trayHwnd == IntPtr.Zero || _iconAdded) return;
        var data = NewNotifyData(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        if (!Shell_NotifyIconW(NIM_ADD, ref data))
        {
            AppPaths.Log("tray-icon-add", "Shell_NotifyIconW(NIM_ADD) failed; will retry on TaskbarCreated.");
            _iconVisible = false;
            return;
        }
        _iconAdded = true;
        // Switch to NOTIFYICON_VERSION_4 so callback lParam carries NIN_SELECT/WM_CONTEXTMENU events.
        var version = NewNotifyData(0);
        version.uTimeoutOrVersion = NOTIFYICON_VERSION_4;
        Shell_NotifyIconW(NIM_SETVERSION, ref version);
        _iconVisible = true;
    }

    void ModifyTooltipCore()
    {
        if (_trayHwnd == IntPtr.Zero || !_iconAdded) return;
        var data = NewNotifyData(NIF_TIP | NIF_SHOWTIP);
        Shell_NotifyIconW(NIM_MODIFY, ref data);
    }

    void DeleteIconCore()
    {
        if (_iconAdded && _trayHwnd != IntPtr.Zero)
        {
            var data = NewNotifyData(0);
            Shell_NotifyIconW(NIM_DELETE, ref data);
        }
        _iconAdded = false;
        _iconVisible = false;
    }

    NOTIFYICONDATAW NewNotifyData(uint flags) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _trayHwnd,
        uID = TrayIconId,
        uFlags = flags,
        uCallbackMessage = WM_TRAYICON,
        hIcon = _hicon,
        szTip = TooltipText,
        szInfo = "",
        szInfoTitle = "",
    };

    static IntPtr LoadTrayIcon(out bool ownsIcon)
    {
        ownsIcon = false;
        foreach (string? candidate in EnumerateIconSources())
        {
            if (string.IsNullOrWhiteSpace(candidate) || !File.Exists(candidate)) continue;
            try
            {
                if (ExtractIconExW(candidate, 0, out IntPtr large, out IntPtr small, 1) > 0)
                {
                    IntPtr chosen = large != IntPtr.Zero ? large : small;
                    if (large != IntPtr.Zero && small != IntPtr.Zero) DestroyIcon(small);
                    if (chosen != IntPtr.Zero)
                    {
                        ownsIcon = true;
                        return chosen;
                    }
                }
            }
            catch (Exception ex)
            {
                AppPaths.Log("tray-icon", ex);
            }
        }
        // Shared system application icon; must not be destroyed.
        return LoadIconW(IntPtr.Zero, (IntPtr)32512);
    }

    static IEnumerable<string?> EnumerateIconSources()
    {
        string? process = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(process)) yield return process;
        string baseDir = AppContext.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(baseDir))
        {
            yield return Path.Combine(baseDir, "Awaf.exe");
            yield return Path.Combine(baseDir, "Awaf.dll");
        }
        if (!string.IsNullOrWhiteSpace(process))
        {
            string? dir = Path.GetDirectoryName(process);
            if (dir is not null)
            {
                yield return Path.Combine(dir, "Awaf.exe");
                yield return Path.Combine(dir, "Awaf.dll");
            }
        }
    }

    // ---- Win32 interop ---------------------------------------------------------------------------------

    delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool UnregisterClassW(string lpClassName, IntPtr hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern void PostQuitMessage(int nExitCode);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern uint ExtractIconExW(string lpszFile, int nIconIndex, out IntPtr phiconLarge, out IntPtr phiconSmall, uint nIcons);

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    static extern bool SetMenuDefaultItem(IntPtr hMenu, uint uItem, uint fByPos);

    [DllImport("user32.dll")]
    static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern int TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out POINT lpPoint);
}
