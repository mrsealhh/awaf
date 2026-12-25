using Awaf.App;
using AwAUI;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class Issue8SelectionTests
{
    static AwafStore NewStore(string? indexDirectory = null)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false, indexDirectory: indexDirectory);
    }

    static void Send(HeadlessApp app, RawPointerEventType type, Point p, PointerButtons changed, PointerButtons buttons, KeyModifiers mods = KeyModifiers.None)
    {
        app.Window.SendPointer(new RawPointerEvent(type, PointerType.Mouse, 1, p, changed, buttons, mods, TimeSpan.Zero, 0.5f, 0, 0));
    }

    static Point P(double x, double y) => new((float)x, (float)y);

    static void KeyDown(HeadlessApp app, PhysicalKey key, KeyModifiers mods, bool repeat)
    {
        app.Window.SendKey(new RawKeyEvent(RawKeyEventType.Down, key, mods, repeat, 0, TimeSpan.Zero));
        app.Window.SendKey(new RawKeyEvent(RawKeyEventType.Up, key, mods, false, 0, TimeSpan.Zero));
        app.Pump(1);
    }

    static string MakeFiles(TempWorkspace ws, string name, int count)
    {
        string dir = ws.Dir(name);
        for (int i = 0; i < count; i++)
            ws.Write($"{name}/item-{i:D2}.txt", "x");
        return dir;
    }

    static void AssertClean(HeadlessApp app)
    {
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public async Task ShiftArrowAndPage_RepeatedKeyEvents_ExtendSelectionFromAnchorAndTrackCursor()
    {
        using var ws = new TempWorkspace("issue8-repeat");
        string dir = MakeFiles(ws, "list", 30);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(dir));
        app.Pump(2);
        var rows = store.CurrentRows;
        Assert.Equal(30, rows.Count);

        Assert.True(store.SelectPath(rows[0].Path));
        app.Pump(2);

        // First Shift+Down extends to row 1; repeated key-down events must keep extending.
        KeyDown(app, PhysicalKey.ArrowDown, KeyModifiers.Shift, repeat: false);
        KeyDown(app, PhysicalKey.ArrowDown, KeyModifiers.Shift, repeat: true);
        KeyDown(app, PhysicalKey.ArrowDown, KeyModifiers.Shift, repeat: true);
        Assert.Equal(4, store.SelectionCount);
        for (int i = 0; i < 4; i++) Assert.True(store.IsSelected(rows[i].Path));

        // Shift+Up shrinks the range from the active cursor while keeping the anchor.
        KeyDown(app, PhysicalKey.ArrowUp, KeyModifiers.Shift, repeat: true);
        Assert.Equal(3, store.SelectionCount);
        Assert.True(store.IsSelected(rows[0].Path));
        Assert.True(store.IsSelected(rows[1].Path));
        Assert.True(store.IsSelected(rows[2].Path));

        Assert.True(store.SelectPath(rows[0].Path));
        app.Pump(2);
        KeyDown(app, PhysicalKey.PageDown, KeyModifiers.Shift, repeat: false);
        Assert.Equal(10, store.SelectionCount);
        KeyDown(app, PhysicalKey.PageDown, KeyModifiers.Shift, repeat: true);
        Assert.Equal(19, store.SelectionCount);
        Assert.True(store.IsSelected(rows[18].Path));
        KeyDown(app, PhysicalKey.PageUp, KeyModifiers.Shift, repeat: true);
        Assert.Equal(10, store.SelectionCount);
        Assert.True(store.IsSelected(rows[9].Path));
        Assert.False(store.IsSelected(rows[10].Path));

        // Non-shift navigation continues from the active cursor after an extended range.
        KeyDown(app, PhysicalKey.ArrowDown, KeyModifiers.None, repeat: false);
        Assert.Equal(rows[10].Path, store.SelectedEntries().Single().Path);
        AssertClean(app);
    }

    [Theory]
    [InlineData("details")]
    [InlineData("list")]
    [InlineData("icons")]
    [InlineData("photos")]
    public async Task MarqueeDrag_FromBlankArea_SelectsIntersectingItems_ThenClickSuppressionExpires(string mode)
    {
        using var ws = new TempWorkspace("issue8-marquee-" + mode);
        string dir = MakeFiles(ws, "list", 4);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, height: 900);
        Assert.True(app.Navigate(dir));
        store.SetViewMode(mode switch
        {
            "list" => ViewMode.List,
            "icons" => ViewMode.Icons,
            "photos" => ViewMode.Photos,
            _ => ViewMode.Details,
        });
        app.Pump(4);

        var scroll = app.RequireById("file-scroll");
        var bounds = scroll.BoundingRect;
        Assert.True(bounds.Height > 80, $"scroll bounds too small: {bounds}");
        var rowEls = store.CurrentRows.Select((e, i) =>
        {
            string id = mode == "icons" ? "icon-" + i : mode == "photos" ? "photo-" + i : mode == "list" ? "list-item-" + i : "row-" + i;
            return app.RequireById(id);
        }).ToList();
        double maxItemBottom = rowEls.Max(e => e.BoundingRect.Y + e.BoundingRect.Height);
        double blankY = Math.Min(bounds.Y + bounds.Height - 6, maxItemBottom + 24);
        Assert.True(blankY > maxItemBottom + 4, $"no blank area below items: bounds={bounds}, maxBottom={maxItemBottom}, blankY={blankY}");

        Point start = P(bounds.X + bounds.Width - 8, blankY);
        Point end = P(bounds.X + 2, rowEls[0].BoundingRect.Y + 2);
        // Ensure the press really targets blank scroll background, not an item.
        Send(app, RawPointerEventType.Move, start, PointerButtons.None, PointerButtons.None);
        Send(app, RawPointerEventType.Down, start, PointerButtons.Left, PointerButtons.Left);
        app.Pump(1);
        Assert.False(store.IsMarqueeActive);
        for (int step = 1; step <= 4; step++)
        {
            double t = step / 4.0;
            Send(app, RawPointerEventType.Move, P(start.X + (end.X - start.X) * t, start.Y + (end.Y - start.Y) * t), PointerButtons.None, PointerButtons.Left);
            app.Pump(1);
        }
        Assert.True(store.IsMarqueeActive);
        var box = app.RequireById("marquee-box");
        Assert.DoesNotContain("display:none", box.GetAttribute("style") ?? "");
        Assert.All(store.CurrentRows, e => Assert.True(store.IsSelected(e.Path), $"{e.Name} should be selected by marquee"));

        Send(app, RawPointerEventType.Up, end, PointerButtons.Left, PointerButtons.None);
        app.Pump(3);
        Assert.False(store.IsMarqueeActive);
        Assert.Contains("display:none", app.RequireById("marquee-box").GetAttribute("style") ?? "");
        Assert.Equal(4, store.SelectionCount);

        // The synthetic post-drag click must not clear; a fresh blank click should.
        Send(app, RawPointerEventType.Move, start, PointerButtons.None, PointerButtons.None);
        Send(app, RawPointerEventType.Down, start, PointerButtons.Left, PointerButtons.Left);
        Send(app, RawPointerEventType.Up, start, PointerButtons.Left, PointerButtons.None);
        app.Pump(3);
        Assert.Equal(0, store.SelectionCount);
        AssertClean(app);
    }

    [Fact]
    public async Task MarqueeDrag_CtrlAddsToExistingSelection_AndPlainDragReplacesIt()
    {
        using var ws = new TempWorkspace("issue8-marquee-ctrl");
        string dir = MakeFiles(ws, "list", 6);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, height: 900);
        Assert.True(app.Navigate(dir));
        app.Pump(3);
        var rows = store.CurrentRows;
        Assert.True(store.SelectPath(rows[0].Path));
        app.Pump(2);

        var scroll = app.RequireById("file-scroll");
        var bounds = scroll.BoundingRect;
        var lastEl = app.RequireById("row-5");
        var row4El = app.RequireById("row-4");
        double blankY = Math.Min(bounds.Y + bounds.Height - 6, lastEl.BoundingRect.Y + lastEl.BoundingRect.Height + 24);
        Assert.True(blankY > lastEl.BoundingRect.Y + lastEl.BoundingRect.Height + 4);
        Point start = P(bounds.X + 40, blankY);
        Point end = P(bounds.X + bounds.Width - 20, row4El.BoundingRect.Y + 2);

        Send(app, RawPointerEventType.Move, start, PointerButtons.None, PointerButtons.None, KeyModifiers.Control);
        Send(app, RawPointerEventType.Down, start, PointerButtons.Left, PointerButtons.Left, KeyModifiers.Control);
        app.Pump(1);
        for (int step = 1; step <= 4; step++)
        {
            double t = step / 4.0;
            Send(app, RawPointerEventType.Move, P(start.X + (end.X - start.X) * t, start.Y + (end.Y - start.Y) * t),
                PointerButtons.None, PointerButtons.Left, KeyModifiers.Control);
            app.Pump(1);
        }
        Assert.Contains(rows[0].Path, store.SelectedEntries().Select(e => e.Path));
        Assert.Contains(rows[4].Path, store.SelectedEntries().Select(e => e.Path));
        Assert.Contains(rows[5].Path, store.SelectedEntries().Select(e => e.Path));
        Assert.Equal(3, store.SelectionCount);
        Send(app, RawPointerEventType.Up, end, PointerButtons.Left, PointerButtons.None, KeyModifiers.Control);
        app.Pump(3);
        Assert.Equal(3, store.SelectionCount);

        // A plain marquee replaces the whole selection.
        var currentLast = app.RequireById("row-5");
        double blankY2 = Math.Min(bounds.Y + bounds.Height - 6, currentLast.BoundingRect.Y + currentLast.BoundingRect.Height + 24);
        Point start2 = P(bounds.X + 40, blankY2);
        Point end2 = P(bounds.X + bounds.Width - 20, app.RequireById("row-2").BoundingRect.Y + 2);
        Send(app, RawPointerEventType.Move, start2, PointerButtons.None, PointerButtons.None);
        Send(app, RawPointerEventType.Down, start2, PointerButtons.Left, PointerButtons.Left);
        app.Pump(1);
        for (int step = 1; step <= 4; step++)
        {
            double t = step / 4.0;
            Send(app, RawPointerEventType.Move, P(start2.X + (end2.X - start2.X) * t, start2.Y + (end2.Y - start2.Y) * t), PointerButtons.None, PointerButtons.Left);
            app.Pump(1);
        }
        Send(app, RawPointerEventType.Up, end2, PointerButtons.Left, PointerButtons.None);
        app.Pump(3);
        Assert.Equal(4, store.SelectionCount);
        Assert.False(store.IsSelected(rows[0].Path));
        Assert.True(store.IsSelected(rows[2].Path));
        Assert.True(store.IsSelected(rows[3].Path));
        Assert.True(store.IsSelected(rows[4].Path));
        Assert.True(store.IsSelected(rows[5].Path));
        AssertClean(app);
    }

    [Fact]
    public async Task MarqueeDrag_SecondaryPane_SelectsItsOwnRowsAndKeepsPrimarySelection()
    {
        using var ws = new TempWorkspace("issue8-marquee-secondary");
        string left = MakeFiles(ws, "left", 3);
        string right = MakeFiles(ws, "right", 6);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, width: 1500, height: 900);
        Assert.True(app.Navigate(left));
        store.ToggleDualPane();
        app.Pump(2);
        var nav = store.NavigateSecondaryAsync(right);
        Assert.True(app.WaitUntil(() => nav.IsCompleted, 8000));
        await nav;
        app.Pump(4);
        var rows = store.SecondaryRows;
        Assert.Equal(6, rows.Count);
        Assert.True(store.SelectPath(store.CurrentRows[0].Path));
        app.Pump(2);

        var scroll = app.RequireById("secondary-file-scroll");
        var bounds = scroll.BoundingRect;
        var lastRow = app.RequireById("secondary-row-5");
        double blankY = Math.Min(bounds.Y + bounds.Height - 6, lastRow.BoundingRect.Y + lastRow.BoundingRect.Height + 24);
        Assert.True(blankY > lastRow.BoundingRect.Y + lastRow.BoundingRect.Height + 4, $"no secondary blank area: {bounds}, last={lastRow.BoundingRect}");
        Point start = P(bounds.X + 30, blankY);
        Point end = P(bounds.X + bounds.Width - 20, app.RequireById("secondary-row-2").BoundingRect.Y + 2);
        Send(app, RawPointerEventType.Move, start, PointerButtons.None, PointerButtons.None);
        Send(app, RawPointerEventType.Down, start, PointerButtons.Left, PointerButtons.Left);
        app.Pump(1);
        for (int step = 1; step <= 4; step++)
        {
            double t = step / 4.0;
            Send(app, RawPointerEventType.Move, P(start.X + (end.X - start.X) * t, start.Y + (end.Y - start.Y) * t), PointerButtons.None, PointerButtons.Left);
            app.Pump(1);
        }
        Send(app, RawPointerEventType.Up, end, PointerButtons.Left, PointerButtons.None);
        app.Pump(3);
        Assert.Equal(4, store.SecondarySelectionCount);
        for (int i = 2; i <= 5; i++) Assert.True(store.IsSecondarySelected(rows[i].Path));
        Assert.Equal(1, store.SelectionCount);
        Assert.False(store.IsSecondarySelected(store.CurrentRows[0].Path));
        AssertClean(app);
    }
}
