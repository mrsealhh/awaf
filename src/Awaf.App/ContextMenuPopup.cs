using System.Runtime.InteropServices;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Hosts menu popups in a real top-level window so menus are never clipped by the main window.</summary>
public interface IContextMenuHost
{
    bool IsVisible { get; }
    void ShowAtCursor();
    void ShowAt(int screenX, int screenY);
    void Hide();
    void CloseWindow();
}

internal interface IContextMenuWindow
{
    bool IsVisible { get; }
    bool IsClosed { get; }
    bool Topmost { get; set; }
    event Action? Closed;
    event Action? Deactivated;
    void MoveAndResize(Point position, Size size);
    void Show();
    void Hide();
    void Activate();
    void Close();
}

sealed class AwAuiContextMenuWindow : IContextMenuWindow
{
    readonly Window _window;

    public AwAuiContextMenuWindow(Node content, Size size, Point position, Window? owner = null)
    {
        _window = new Window(new WindowOptions
        {
            Title = "Awaf",
            Size = size,
            Position = position,
            Resizable = false,
            Decorations = WindowDecorations.None,
            ShowInTaskbar = false,
            ShowActivated = true,
            CanActivate = true,
            Topmost = true,
            Icon = AppIcon.WindowBitmap,
            StartupLocation = WindowStartupLocation.Manual,
            TextAntialiasing = TextAntialiasingMode.Auto,
        });
        if (owner is not null && !ReferenceEquals(owner, _window))
            _window.Owner = owner;
        _window.Content = content;
        _window.Closed += _ => Closed?.Invoke();
        _window.Deactivated += _ => Deactivated?.Invoke();
    }

    public bool IsVisible => _window.IsVisible;
    public bool IsClosed => _window.IsClosed;
    public bool Topmost { get => _window.Topmost; set => _window.Topmost = value; }
    public event Action? Closed;
    public event Action? Deactivated;
    public void MoveAndResize(Point position, Size size)
    {
        _window.Resize(size);
        _window.Position = position;
    }
    public void Show() => _window.Show();
    public void Hide() => _window.Hide();
    public void Activate() => _window.Activate();
    public void Close() => _window.Close();
}

/// <summary>Root component rendered inside the popup menu window (file/background/place menus and tab menus).</summary>
public sealed class ContextMenuWindowRoot : Component
{
    readonly AwafStore _store;
    readonly Ref<Element> _rootRef = new();

    public ContextMenuWindowRoot(AwafStore store) => _store = store;

    protected override string? GlobalStyleSheet => AppStyles.Css;

    protected override void OnMount()
    {
        base.OnMount();
        _rootRef.Current?.Focus();
    }

    protected override Node Build()
    {
        var store = _store;
        var tabMenu = store.TabMenu.Value;
        if (tabMenu is not null)
        {
            var tabItems = TabContextMenuOverlay.BuildTabMenuItems(store, tabMenu);
            if (tabItems.Count == 0) return new Div { Class = (ClassValue)"ctx-popup-root" };
            var tabPanel = TabContextMenuOverlay.BuildTabMenuPanel(store, tabMenu, popup: true, tabItems);
            return BuildPopupRoot(store, tabPanel, Awaf.Core.Loc.T("标签页菜单"));
        }

        var menu = store.ContextMenu.Value;
        if (menu is null) return new Div { Class = (ClassValue)"ctx-popup-root" };
        var items = ContextMenuOverlay.BuildMenuItems(store, menu, out _);
        var panel = ContextMenuOverlay.BuildMenuPanel(store, menu, popup: true, items);
        return BuildPopupRoot(store, panel, menu.OnEmpty ? Awaf.Core.Loc.T("背景菜单") : Awaf.Core.Loc.T("文件菜单"));
    }

    Node BuildPopupRoot(AwafStore store, Div panel, string label)
    {
        var root = new Div
        {
            Ref = _rootRef,
            Id = "ctx-popup-root",
            TabIndex = 0,
            Class = (ClassValue)(ThemeRuntime.ScopeClass(store) + " ctx-popup-root"),
            OnPointerDown = e =>
            {
                if (!ReferenceEquals(e.Target, e.CurrentTarget)) return;
                e.PreventDefault();
                e.StopPropagation();
                store.DismissActiveMenuFromPopup();
            },
            OnClick = e =>
            {
                if (!ReferenceEquals(e.Target, e.CurrentTarget)) return;
                store.DismissActiveMenuFromPopup();
            },
            OnKeyDown = e =>
            {
                if (!e.Key.Equals("Escape", StringComparison.OrdinalIgnoreCase)) return;
                e.PreventDefault();
                e.StopPropagation();
                store.DismissActiveMenuFromPopup();
            },
            Children = [panel],
        };
        root.Attributes["role"] = "menu";
        root.Attributes["aria-label"] = label;
        return root;
    }
}

/// <summary>
/// Creates a borderless topmost AwAUI popup window sized exactly to the menu card at the cursor,
/// clamped/flipped inside the monitor work area. Losing activation closes the menu without touching the main
/// window content. The window is opaque (software rendering does not composite per-pixel transparency), so the
/// card fills the whole window and DWM supplies the rounded outer corners on Windows 11.
/// </summary>
public sealed class ContextMenuHost : IContextMenuHost
{
    const uint SpiGetWorkArea = 0x0030;
    const int SmCxScreen = 0;
    const int SmCyScreen = 1;
    const uint MonitorDefaultToNearest = 2;
    internal const double MenuWidth = 336;
    const double MenuMaxHeight = 760;

    readonly AwafStore _store;
    readonly Func<Size, Point, IContextMenuWindow> _windowFactory;
    readonly Func<int, int, TrayMenuPlacementContext> _contextProvider;
    IContextMenuWindow? _window;
    bool _shown;
    bool _closed;

    public ContextMenuHost(AwafStore store) : this(store, null, null) { }

    internal ContextMenuHost(AwafStore store, Func<Size, Point, IContextMenuWindow>? windowFactory,
        Func<int, int, TrayMenuPlacementContext>? contextProvider = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _windowFactory = windowFactory ?? ((size, position) => new AwAuiContextMenuWindow(new ContextMenuWindowRoot(_store), size, position, _store.HostWindow));
        _contextProvider = contextProvider ?? DefaultContext;
    }

    public bool IsVisible => !_closed && _shown && _window is { IsVisible: true };

    public void ShowAtCursor()
    {
        if (GetCursorPos(out POINT pt)) ShowAt(pt.X, pt.Y);
        else ShowAt(100, 100);
    }

    public void ShowAt(int screenX, int screenY)
    {
        if (_closed) return;
        var dispatcher = _store.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Post(() => ShowAt(screenX, screenY));
            return;
        }
        if (_closed) return;

        var tabMenu = _store.TabMenu.Peek();
        ContextMenuState? menu = null;
        NodeList items;
        if (tabMenu is not null)
        {
            items = TabContextMenuOverlay.BuildTabMenuItems(_store, tabMenu);
        }
        else
        {
            menu = _store.ContextMenu.Peek();
            if (menu is null) return;
            items = ContextMenuOverlay.BuildMenuItems(_store, menu, out _);
        }
        if (items.Count == 0)
        {
            HideCore();
            return;
        }

        double measured = ContextMenuOverlay.MeasureMenuHeight(_store, items);
        var context = _contextProvider(screenX, screenY);
        double scale = context.Scale > 0 ? context.Scale : 1.0;
        var work = context.WorkArea;
        double availHeight = Math.Max(120, (work.Bottom - work.Top) / scale - 16);
        double cardHeight = Math.Min(Math.Min(MenuMaxHeight, Math.Max(120, measured)), availHeight);
        var size = new Size((float)MenuWidth, (float)Math.Ceiling(cardHeight));
        var cardPosition = TrayMenuLayout.Place(screenX, screenY, scale, size.Width, size.Height, work);
        var position = new Point((float)cardPosition.X, (float)cardPosition.Y);

        // Always create a fresh popup window for the current menu state; closing the previous one first
        // keeps stale content and activation hooks from leaking into the next menu.
        var previous = _window;
        _window = null;
        _shown = false;
        if (previous is not null && !previous.IsClosed)
        {
            try { previous.Close(); } catch { }
        }
        if (_closed) return;

        var created = _windowFactory(size, position);
        created.Closed += () =>
        {
            if (!ReferenceEquals(_window, created)) return;
            _window = null;
            _shown = false;
            DismissActiveMenu();
        };
        created.Deactivated += () =>
        {
            if (!_shown || !ReferenceEquals(_window, created)) return;
            DismissActiveMenu();
        };
        _window = created;
        created.MoveAndResize(position, size);
        created.Topmost = true;
        if (!created.IsVisible) created.Show();
        created.Activate();
        _shown = true;
    }

    public void Hide()
    {
        if (!_shown && _window is null) return;
        var dispatcher = _store.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Post(Hide);
            return;
        }
        HideCore();
    }

    public void CloseWindow()
    {
        var dispatcher = _store.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Post(CloseWindow);
            return;
        }
        _closed = true;
        HideCore();
    }

    void HideCore()
    {
        _shown = false;
        var window = _window;
        _window = null;
        if (window is null || window.IsClosed) return;
        try { window.Close(); } catch { }
    }

    void DismissActiveMenu()
    {
        if (_store.TabMenu.Peek() is not null) _store.CloseTabMenu();
        else if (_store.ContextMenu.Peek() is not null) _store.CloseContextMenu();
    }

    static TrayMenuPlacementContext DefaultContext(int screenX, int screenY) =>
        new(GetDpiScale(), GetWorkArea(screenX, screenY));

    static double GetDpiScale()
    {
        if (!OperatingSystem.IsWindows()) return 1.0;
        try
        {
            uint dpi = GetDpiForSystem();
            return dpi >= 72 ? dpi / 96.0 : 1.0;
        }
        catch { return 1.0; }
    }

    static TrayWorkArea GetWorkArea(int screenX, int screenY)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                IntPtr monitor = MonitorFromPoint(new POINT { X = screenX, Y = screenY }, MonitorDefaultToNearest);
                if (monitor != IntPtr.Zero)
                {
                    var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
                    if (GetMonitorInfoW(monitor, ref info) && info.rcWork.Right > info.rcWork.Left && info.rcWork.Bottom > info.rcWork.Top)
                        return new TrayWorkArea(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom);
                }
                if (SystemParametersInfoW(SpiGetWorkArea, 0, out RECT rect, 0) && rect.Right > rect.Left && rect.Bottom > rect.Top)
                    return new TrayWorkArea(rect.Left, rect.Top, rect.Right, rect.Bottom);
            }
            catch { }
        }
        return new TrayWorkArea(0, 0, Math.Max(1024, GetSystemMetrics(SmCxScreen)), Math.Max(768, GetSystemMetrics(SmCyScreen)));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public uint cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, out RECT pvParam, uint fWinIni);
}
