using Awaf.App;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class MenuPopupTests
{
    static AwafStore NewStore()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false);
    }

    static Element ByClass(HeadlessApp app, string cls) =>
        app.Descendants().First(e => e.Classes.Contains(cls));

    // ---- Native extended-client-area hit testing -------------------------------------------------------

    [Fact]
    public void MainWindowHitTest_TitleBarIsCaption_InputClustersStayClient_AndCaptionButtonsUseNativeCodes()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);

        var brand = ByClass(app, "title-brand");
        var search = app.RequireById("search-input");
        var min = app.RequireById("win-min");
        var max = app.RequireById("win-max");
        var close = app.RequireById("win-close");

        Assert.Equal(WindowHitTestKind.Caption, store.ResolveMainWindowHitTest(brand.BoundingRect.Center));
        Assert.Equal(WindowHitTestKind.Client, store.ResolveMainWindowHitTest(search.BoundingRect.Center));
        Assert.Equal(WindowHitTestKind.MinimizeButton, store.ResolveMainWindowHitTest(min.BoundingRect.Center));
        Assert.Equal(WindowHitTestKind.MaximizeButton, store.ResolveMainWindowHitTest(max.BoundingRect.Center));
        Assert.Equal(WindowHitTestKind.CloseButton, store.ResolveMainWindowHitTest(close.BoundingRect.Center));
        Assert.Equal(WindowHitTestKind.Client, store.ResolveMainWindowHitTest(new Point(500, 300)));

        // Compact density shrinks the title bar; the caption/drag region must follow the new layout.
        store.SetDensity("compact");
        app.Pump(4);
        var compactBrand = ByClass(app, "title-brand");
        Assert.True(compactBrand.BoundingRect.Height > 0);
        Assert.Equal(WindowHitTestKind.Caption, store.ResolveMainWindowHitTest(compactBrand.BoundingRect.Center));
        Assert.Equal(WindowHitTestKind.Client, store.ResolveMainWindowHitTest(app.RequireById("search-input").BoundingRect.Center));
    }

    // ---- Context/tab menu popup host ------------------------------------------------------------------

    sealed class FakeContextMenuWindow : IContextMenuWindow
    {
        public bool IsVisible { get; private set; }
        public bool IsClosed { get; private set; }
        public bool Topmost { get; set; }
        public Size LastSize { get; private set; }
        public Point LastPosition { get; private set; }
        public int ShowCount { get; private set; }
        public int ActivateCount { get; private set; }
        public int CloseCount { get; private set; }
        public event Action? Closed;
        public event Action? Deactivated;

        public void MoveAndResize(Point position, Size size)
        {
            LastPosition = position;
            LastSize = size;
        }

        public void Show()
        {
            ShowCount++;
            IsVisible = true;
        }

        public void Hide() => IsVisible = false;

        public void Activate() => ActivateCount++;

        public void Close()
        {
            if (IsClosed) return;
            CloseCount++;
            IsVisible = false;
            IsClosed = true;
            Closed?.Invoke();
        }

        public void RaiseDeactivated() => Deactivated?.Invoke();
    }

    static (AwafStore Store, ContextMenuHost Host, List<FakeContextMenuWindow> Windows) CreateHost(TrayWorkArea? workArea = null)
    {
        var store = NewStore();
        var windows = new List<FakeContextMenuWindow>();
        var work = workArea ?? new TrayWorkArea(0, 0, 1920, 1080);
        var host = new ContextMenuHost(store, (_, _) =>
        {
            var window = new FakeContextMenuWindow();
            windows.Add(window);
            return window;
        }, (_, _) => new TrayMenuPlacementContext(1.0, work));
        store.AttachContextMenuHost(host);
        return (store, host, windows);
    }

    [Fact]
    public void ContextMenuHost_ShowAt_ClampsAndFlipsInsideWorkArea_AndClosesOnDeactivate()
    {
        var (store, host, windows) = CreateHost();
        using var lease = store;
        var state = new ContextMenuState(900, 500, null, [], true);
        store.ContextMenu.Value = state;

        host.ShowAt(1900, 1060);

        var window = Assert.Single(windows);
        Assert.True(host.IsVisible);
        Assert.True(window.ShowCount >= 1);
        Assert.True(window.ActivateCount >= 1);
        Assert.True(window.Topmost);
        Assert.Equal(ContextMenuHost.MenuWidth, window.LastSize.Width);
        Assert.True(window.LastSize.Height >= 120);
        // Near the bottom-right corner the menu flips left and up and stays inside the work area.
        Assert.InRange(window.LastPosition.X, 8, 1920 - 8 - ContextMenuHost.MenuWidth);
        Assert.InRange(window.LastPosition.Y, 8, 1080 - 8 - window.LastSize.Height);
        Assert.True(window.LastPosition.X < 1900);
        Assert.True(window.LastPosition.Y < 1060);

        window.RaiseDeactivated();
        Assert.Null(store.ContextMenu.Peek());
        Assert.False(host.IsVisible);
        Assert.Equal(1, window.CloseCount);
        Assert.True(window.IsClosed);
    }

    [Fact]
    public void ContextMenuHost_ShowAt_ReplacesPreviousPopupWindow()
    {
        var (store, host, windows) = CreateHost();
        using var lease = store;
        store.ContextMenu.Value = new ContextMenuState(100, 100, null, [], true);
        host.ShowAt(400, 300);
        var first = Assert.Single(windows);
        Assert.True(host.IsVisible);

        store.ContextMenu.Value = new ContextMenuState(200, 120, null, [], true);
        host.ShowAt(500, 320);
        Assert.Equal(2, windows.Count);
        var second = windows[1];
        Assert.True(first.IsClosed);
        Assert.True(second.IsVisible);
        Assert.False(second.IsClosed);
        Assert.True(host.IsVisible);

        host.Hide();
        Assert.False(host.IsVisible);
        Assert.True(second.IsClosed);
    }

    [Fact]
    public void ContextMenuHost_TabMenu_UsesSamePopupWindow_AndDeactivateClosesTabMenu()
    {
        var (store, host, windows) = CreateHost();
        using var lease = store;
        Assert.NotEmpty(store.Tabs);
        store.TabMenu.Value = new TabMenuState(0, 50, 50);

        host.ShowAt(500, 400);

        var window = Assert.Single(windows);
        Assert.True(host.IsVisible);
        Assert.Equal(ContextMenuHost.MenuWidth, window.LastSize.Width);
        Assert.InRange(window.LastSize.Height, 160, 320);
        window.RaiseDeactivated();
        Assert.Null(store.TabMenu.Peek());
        Assert.False(host.IsVisible);
        Assert.Equal(1, window.CloseCount);
    }

    [Fact]
    public void ContextMenuHost_RespectsLimitedWorkAreaHeight()
    {
        var (store, host, windows) = CreateHost(new TrayWorkArea(0, 0, 1280, 420));
        using var lease = store;
        store.ContextMenu.Value = new ContextMenuState(100, 100, null, [], true);
        host.ShowAt(200, 200);

        var window = Assert.Single(windows);
        Assert.InRange(window.LastPosition.Y, 8, 420);
        Assert.True(window.LastPosition.Y + window.LastSize.Height <= 420 - 8 + 0.01);
    }

    [Fact]
    public void MenuMeasurement_CompactDensityIsShorter_TabMenuFitsWithoutOverscan()
    {
        var (store, _host, _windows) = CreateHost();
        using var lease = store;
        var state = new ContextMenuState(0, 0, null, [], true);
        var items = ContextMenuOverlay.BuildMenuItems(store, state, out _);

        store.SetDensity("comfortable");
        double comfortable = ContextMenuOverlay.MeasureMenuHeight(store, items);
        store.SetDensity("compact");
        double compact = ContextMenuOverlay.MeasureMenuHeight(store, items);

        Assert.True(compact < comfortable);
        Assert.True(comfortable - compact >= 20);
        Assert.InRange(compact, 300, 900);

        var tabItems = TabContextMenuOverlay.BuildTabMenuItems(store, new TabMenuState(0, 10, 10));
        Assert.NotEmpty(tabItems);
        double tabHeight = ContextMenuOverlay.MeasureMenuHeight(store, tabItems);
        Assert.InRange(tabHeight, 160, 260);
    }

    [Fact]
    public void OpeningContextMenu_ClearsTabMenuState_AndViceVersa()
    {
        var (store, host, windows) = CreateHost();
        using var lease = store;
        store.TabMenu.Value = new TabMenuState(0, 10, 10);
        store.OpenBackgroundContextMenu(40, 40);
        Assert.Null(store.TabMenu.Peek());
        Assert.NotNull(store.ContextMenu.Peek());
        Assert.NotEmpty(windows);

        store.OpenTabMenu(0, 20, 20);
        Assert.Null(store.ContextMenu.Peek());
        Assert.NotNull(store.TabMenu.Peek());
        Assert.True(host.IsVisible);
        store.CloseTabMenu();
        Assert.Null(store.TabMenu.Peek());
        Assert.False(host.IsVisible);
    }

    [Fact]
    public void HostedMenus_DoNotRenderInlineOverlayInMainWindow()
    {
        var (store, host, windows) = CreateHost();
        using var app = HeadlessApp.Start(store);
        using var storeLease = store;

        store.OpenBackgroundContextMenu(40, 40);
        app.Pump(3);
        Assert.NotNull(host);
        Assert.NotEmpty(windows);
        Assert.Null(app.FindById("bg-view-details"));
        Assert.Null(app.FindById("ctx-popup-root"));
        store.CloseContextMenu();
        app.Pump(2);

        store.OpenTabMenu(0, 20, 20);
        app.Pump(3);
        Assert.Equal(2, windows.Count);
        Assert.Null(app.FindById("tab-menu-close"));
        store.CloseTabMenu();
        app.Pump(2);
        Assert.Equal(0, app.ErrorCount);
    }
}
