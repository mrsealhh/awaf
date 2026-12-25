using System.Diagnostics;
using Awaf.App;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class VirtualScrollTests
{
    const string TinyPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAYAAADED76LAAAAXElEQVR42hXKMQEDQQgAsJPyUpCCFKQgBSk4acOQLe+9+n0ESdEMy3ufQJAUzbDfhRAIkqIZNi6kQJAUzbB5oQSCpGiGrQstECRFM2xfGIEgKZph58IKBEnRDMsf+pGXwU1D2IUAAAAASUVORK5CYII=";
    static readonly byte[] TinyPng = Convert.FromBase64String(TinyPngBase64);

    static AwafStore NewStore(string? indexDirectory = null)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false, indexDirectory: indexDirectory);
    }

    static FileEntry[] SyntheticEntries(string root, int count, string prefix = "item")
    {
        var entries = new FileEntry[count];
        DateTime now = DateTime.Now;
        for (int i = 0; i < count; i++)
        {
            string name = $"{prefix}-{i:D5}.txt";
            entries[i] = new FileEntry(
                Path.Combine(root, name), name, ".txt", false, false, false, false,
                100 + i, now.AddMinutes(-i), now, FileKind.Text, null);
        }
        return entries;
    }

    static void InjectListing(AwafStore store, FileEntry[] entries)
    {
        var listing = store.Listing.Peek();
        store.Listing.Value = listing with
        {
            AllEntries = entries,
            Entries = entries,
            Loading = false,
            Error = null,
            LoadedAt = DateTime.Now,
        };
        store.ResetFileScrollWindow();
    }

    static (AwafStore Store, HeadlessApp App, string Folder) StartSynthetic(TempWorkspace ws, int count, string? indexDir = null)
    {
        string folder = ws.Dir("profile/big");
        var store = NewStore(indexDir);
        var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        InjectListing(store, SyntheticEntries(folder, count));
        app.Pump(3);
        return (store, app, folder);
    }

    static void AssertClean(HeadlessApp app)
    {
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        Assert.Null(app.LastError);
        Assert.Null(app.LastWarning);
    }

    static List<Element> Rows(HeadlessApp app, string cls = "file-row") =>
        app.Descendants().Where(e => e.HasClass(cls)).ToList();

    // ---- Pure window math ------------------------------------------------------------------------------

    [Fact]
    public void WindowMath_DetailsTopMiddleEnd_ClampsAndPreservesFullExtent()
    {
        const int total = 10_000;
        const double stride = VirtualWindowMath.DetailsRowStride;
        const double viewport = 720;

        var top = VirtualWindowMath.Compute(total, 0, viewport, 1, stride, 38, 0, 3, virtualize: true);
        Assert.True(top.Windowed);
        Assert.Equal(0, top.Start);
        Assert.InRange(top.Count, 10, VirtualWindowMath.WindowCapItems);
        Assert.Equal(0, top.TopSpacerPx);
        Assert.True(top.BottomSpacerPx > 0);
        Assert.Equal(total * stride, top.TopSpacerPx + top.Count * stride + top.BottomSpacerPx, 3);

        double midOffset = 5_000 * stride + 3;
        var middle = VirtualWindowMath.Compute(total, midOffset, viewport, 1, stride, 38, 0, 3, virtualize: true);
        Assert.True(middle.Start <= 5_000);
        Assert.True(middle.End >= 5_001);
        Assert.InRange(middle.Count, 10, VirtualWindowMath.WindowCapItems);
        Assert.Equal(0, middle.Start % VirtualWindowMath.OverscanRows);
        Assert.Equal(middle.Start * stride, middle.TopSpacerPx, 3);
        Assert.Equal((total - middle.End) * stride, middle.BottomSpacerPx, 3);
        Assert.Equal(total * stride, middle.TopSpacerPx + middle.Count * stride + middle.BottomSpacerPx, 3);

        var end = VirtualWindowMath.Compute(total, 1_000_000, viewport, 1, stride, 38, 0, 3, virtualize: true);
        Assert.Equal(total, end.End);
        Assert.Equal(0, end.BottomSpacerPx);
        Assert.True(end.TopSpacerPx > 0);
        Assert.InRange(end.Count, 10, VirtualWindowMath.WindowCapItems);
        Assert.Equal(total * stride, end.TopSpacerPx + end.Count * stride + end.BottomSpacerPx, 3);
    }

    [Fact]
    public void WindowMath_SmallListAndZeroRows_AreNotWindowed()
    {
        var small = VirtualWindowMath.Compute(50, 9_000, 720, 1, 40, 38, 0, 3, virtualize: true);
        Assert.False(small.Windowed);
        Assert.Equal(0, small.Start);
        Assert.Equal(50, small.Count);
        Assert.Equal(0, small.TopSpacerPx);
        Assert.Equal(0, small.BottomSpacerPx);

        var empty = VirtualWindowMath.Compute(0, 0, 720, 1, 40, 38, 0, 3, virtualize: true);
        Assert.Equal(0, empty.Count);
        Assert.Equal(0, empty.Total);
        Assert.False(empty.Windowed);
    }

    [Fact]
    public void WindowMath_ListColumnsAndGapAdjustedSpacers_PreserveFlowExtent()
    {
        Assert.Equal(3, VirtualWindowMath.ListColumnsFor(840, compact: false));
        Assert.Equal(4, VirtualWindowMath.ListColumnsFor(1080, compact: false));
        Assert.Equal(4, VirtualWindowMath.ListColumnsFor(950, compact: true));

        const int total = 1_000;
        const int columns = 3;
        const double stride = VirtualWindowMath.ListRowStride;
        const double height = VirtualWindowMath.ListItemHeight;
        const double gap = VirtualWindowMath.ListGapY;
        const double padding = 15;
        var middle = VirtualWindowMath.Compute(total, stride * 300 + padding, 720, columns, stride, height, gap, padding, virtualize: true);
        Assert.True(middle.Windowed);
        Assert.Equal(0, middle.Start % columns);
        int totalLines = (total + columns - 1) / columns;
        int startLine = middle.Start / columns;
        int endLine = (middle.End + columns - 1) / columns;
        int renderedLines = endLine - startLine;
        // The flex flow height is top spacer (+ adjacent gap) + visible lines/gaps + bottom spacer (+ adjacent gap).
        double fullHeight = totalLines * height + (totalLines - 1) * gap;
        double renderedHeight = renderedLines * height + Math.Max(0, renderedLines - 1) * gap;
        if (startLine > 0) renderedHeight += gap + middle.TopSpacerPx;
        if (endLine < totalLines) renderedHeight += gap + middle.BottomSpacerPx;
        Assert.Equal(fullHeight, renderedHeight, 3);
        Assert.True(Math.Abs(middle.TopSpacerPx - (startLine * stride - (startLine > 0 ? gap : 0))) < 0.01);
    }

    [Fact]
    public void WindowMath_DetailsStride_MatchesSolidAndStyledCssRowHeights()
    {
        // Styled: 38px row + 2px margin = 40px; solid: 34px + 1px = 35px; compact stays 30px + 1px = 31px.
        Assert.Equal(40, VirtualWindowMath.DetailsStride(compact: false, solid: false));
        Assert.Equal(38, VirtualWindowMath.DetailsHeight(compact: false, solid: false));
        Assert.Equal(3, VirtualWindowMath.DetailsTopPadding(compact: false, solid: false));
        Assert.Equal(35, VirtualWindowMath.DetailsStride(compact: false, solid: true));
        Assert.Equal(34, VirtualWindowMath.DetailsHeight(compact: false, solid: true));
        Assert.Equal(2, VirtualWindowMath.DetailsTopPadding(compact: false, solid: true));
        Assert.Equal(31, VirtualWindowMath.DetailsStride(compact: true, solid: false));
        Assert.Equal(31, VirtualWindowMath.DetailsStride(compact: true, solid: true));

        using var store = NewStore();
        store.SetDensity("compact");
        Assert.Equal(31, store.ComputeFileWindowSnapshot(5_000, 0).RowStride, 3);
        store.SetDensity("comfortable");
        Assert.Equal(35, store.ComputeFileWindowSnapshot(5_000, 0).RowStride, 3);
        store.SetSolidMode(false);
        Assert.Equal(40, store.ComputeFileWindowSnapshot(5_000, 0).RowStride, 3);
    }

    [Fact]
    public void WindowMath_QuantizesWindowUpdates_ToOverscanChunks()
    {
        const double stride = VirtualWindowMath.DetailsRowStride;
        int previousStart = -1;
        int updates = 0;
        for (int pixel = 0; pixel <= 2000; pixel += 10)
        {
            var window = VirtualWindowMath.Compute(10_000, pixel, 720, 1, stride, 38, 0, 3, virtualize: true);
            if (window.Start != previousStart)
            {
                previousStart = window.Start;
                updates++;
            }
        }
        // 2000px is 50 rows; quantized every 8 rows means only a handful of window origins, not per row/pixel.
        Assert.InRange(updates, 1, 10);
    }

    // ---- Headless Details virtualization ---------------------------------------------------------------

    [Fact]
    public void DetailsHugeFolder_RendersBoundedWindowAndSpacers_NotAllRows()
    {
        using var ws = new TempWorkspace("vs-huge-details");
        var (store, app, _) = StartSynthetic(ws, 5_000);
        using var _store = store;
        using var _app = app;
        AssertClean(app);

        var window = store.FileWindow.Peek();
        Assert.True(window.Virtualized);
        Assert.True(window.Windowed);
        Assert.Equal(5_000, window.Total);
        Assert.Equal(0, window.Start);
        Assert.InRange(window.Count, 10, VirtualWindowMath.WindowCapItems);
        Assert.Equal(0, window.TopSpacerPx);
        Assert.True(window.BottomSpacerPx > 0);

        var rows = Rows(app);
        Assert.InRange(rows.Count, 10, VirtualWindowMath.WindowCapItems);
        Assert.Equal(window.Count, store.WindowCount);
        Assert.Equal(window.Count, rows.Count);
        Assert.NotNull(app.FindById("row-0"));
        Assert.NotNull(app.FindById("row-" + (window.Count - 1)));
        Assert.Null(app.FindById("row-" + window.Count));
        Assert.Null(app.FindById("load-more-btn"));

        var topSpacer = app.RequireById("file-window-top");
        var bottomSpacer = app.RequireById("file-window-bottom");
        Assert.InRange(Math.Abs(topSpacer.BoundingRect.Height - window.TopSpacerPx), 0, 2);
        Assert.InRange(Math.Abs(bottomSpacer.BoundingRect.Height - window.BottomSpacerPx), 0, 2);
        Assert.Null(app.FindById("load-more-btn"));

        var controller = store.FileScrollController;
        bool solid = store.SolidMode.Peek();
        double padding = VirtualWindowMath.DetailsTopPadding(compact: false, solid) + VirtualWindowMath.DetailsBottomPadding(compact: false);
        double expectedContent = 5_000 * window.RowStride + padding;
        Assert.InRange(Math.Abs(controller.ContentSize.Height - expectedContent), 0, 6);
        Assert.True(controller.MaxOffset.Y > expectedContent - controller.ViewportSize.Height - 10);
        AssertClean(app);
    }

    [Fact]
    public void DetailsHugeFolder_ScrollMiddleAndEnd_RendersCorrectRowsAndSpacers()
    {
        using var ws = new TempWorkspace("vs-scroll-details");
        var (store, app, _) = StartSynthetic(ws, 5_000);
        using var _store = store;
        using var _app = app;

        double midOffset = 2_000 * store.FileWindow.Peek().RowStride;
        store.ScrollFileTo(midOffset);
        app.Pump(3);
        var mid = store.FileWindow.Peek();
        Assert.True(mid.Windowed);
        Assert.InRange(mid.Start, 1_900, 2_001);
        Assert.True(mid.End > 2_000);
        Assert.True(mid.TopSpacerPx > 0);
        Assert.True(mid.BottomSpacerPx > 0);
        Assert.NotNull(app.FindById("row-" + mid.Start));
        Assert.NotNull(app.FindById("row-" + (mid.End - 1)));
        Assert.Null(app.FindById("row-0"));
        Assert.Null(app.FindById("row-" + mid.End));
        Assert.Equal(mid.Count, Rows(app).Count);
        Assert.InRange(Math.Abs(app.RequireById("file-window-top").BoundingRect.Height - mid.TopSpacerPx), 0, 2);
        Assert.InRange(Math.Abs(app.RequireById("file-window-bottom").BoundingRect.Height - mid.BottomSpacerPx), 0, 2);

        store.ScrollFileTo(double.MaxValue);
        app.Pump(3);
        var end = store.FileWindow.Peek();
        Assert.Equal(5_000, end.End);
        Assert.Equal(0, end.BottomSpacerPx);
        Assert.True(end.TopSpacerPx > 0);
        Assert.NotNull(app.FindById("row-4999"));
        Assert.NotNull(app.FindById("row-" + end.Start));
        Assert.Null(app.FindById("row-" + (end.Start - 1)));
        Assert.Equal(end.Count, Rows(app).Count);
        Assert.Contains("height:0px;", app.RequireById("file-window-bottom").InlineStyle ?? "");
        AssertClean(app);
    }

    [Fact]
    public void DetailsHugeFolder_HeadlessWheelScroll_UpdatesWindowThroughOnScroll()
    {
        using var ws = new TempWorkspace("vs-wheel");
        var (store, app, _) = StartSynthetic(ws, 3_000);
        using var _store = store;
        using var _app = app;

        var scrollElement = app.Descendants().First(e => e.HasClass("file-scroll"));
        var center = scrollElement.BoundingRect.Center;
        app.Window.WheelNotches(center, 30f);
        app.Pump(8);

        Assert.True(store.FileScrollOffsetY > 0);
        var window = store.FileWindow.Peek();
        Assert.True(window.Start > 0);
        Assert.Equal(window.Count, Rows(app).Count);
        Assert.NotNull(app.FindById("row-" + window.Start));
        Assert.NotNull(app.FindById("row-" + (window.End - 1)));
        Assert.Null(app.FindById("row-0"));
        AssertClean(app);
    }

    [Fact]
    public void DetailsHugeFolder_LastRowSelectableOpenableAndQuickLookable()
    {
        using var ws = new TempWorkspace("vs-last-row");
        string data = ws.Dir("profile/data");
        const int fileCount = 140;
        for (int i = 0; i < fileCount; i++) ws.Write($"profile/data/item-{i:D3}.txt", "content " + i);
        ws.Dir("profile/data/zzz-folder");
        using var store = NewStore(ws.Dir("profile/index"));
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        store.ToggleFoldersFirst();
        app.Pump(3);
        var rows = store.CurrentRows;
        Assert.Equal(fileCount + 1, rows.Count);
        Assert.Equal("zzz-folder", rows[^1].Name);
        Assert.True(rows.Count > VirtualWindowMath.VirtualizeThreshold);

        app.PressKey(PhysicalKey.End);
        app.Pump(3);
        Assert.Equal(rows[^1].Path, store.SelectedEntries().Single().Path);
        var window = store.FileWindow.Peek();
        Assert.Equal(rows.Count, window.End);
        Assert.NotNull(app.FindById("row-" + (rows.Count - 1)));
        Assert.True(store.FileScrollOffsetY > 0);

        app.PressKey(PhysicalKey.Enter);
        Assert.True(app.WaitUntil(() => string.Equals(store.Listing.Peek().Path, rows[^1].Path, StringComparison.OrdinalIgnoreCase) && !store.Listing.Peek().Loading));
        app.Pump(3);
        Assert.Equal(rows[^1].Path, store.ActiveTabModel.Location);
        AssertClean(app);
    }

    [Fact]
    public void DetailsHugeFolder_LastFileQuickLookAndContextMenu_WorkOnRenderedWindowRow()
    {
        using var ws = new TempWorkspace("vs-window-row");
        string data = ws.Dir("profile/data");
        const int fileCount = 140;
        for (int i = 0; i < fileCount; i++) ws.Write($"profile/data/item-{i:D3}.txt", "content " + i);
        using var store = NewStore(ws.Dir("profile/index"));
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        app.PressKey(PhysicalKey.End);
        app.Pump(3);
        var last = store.CurrentRows[^1];
        Assert.Equal(last.Path, store.SelectedEntries().Single().Path);
        Assert.NotNull(app.FindById("row-" + (fileCount - 1)));

        app.PressKey(PhysicalKey.Space);
        Assert.True(store.QuickLookOpen.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Path == last.Path));
        app.PressKey(PhysicalKey.Escape);
        app.Pump(2);
        Assert.False(store.QuickLookOpen.Peek());

        app.RightClick(app.RequireById("row-" + (fileCount - 1)));
        app.Pump(2);
        Assert.NotNull(store.ContextMenu.Peek());
        Assert.Equal(last.Path, store.ContextMenu.Peek()!.Entry?.Path);
        app.PressKey(PhysicalKey.Escape);
        AssertClean(app);
    }

    [Fact]
    public void DetailsKeyboardNavigation_HomeEndPageShiftCtrlA_AutoScrollsWindowAndSelectsAllFullRows()
    {
        using var ws = new TempWorkspace("vs-keys");
        var (store, app, _) = StartSynthetic(ws, 2_000);
        using var _store = store;
        using var _app = app;
        var rows = store.CurrentRows;
        store.SelectPath(rows[0].Path);
        app.Pump(2);
        Assert.Equal(0, store.FileWindow.Peek().Start);

        app.PressKey(PhysicalKey.ArrowDown);
        Assert.Equal(rows[1].Path, store.SelectedEntries().Single().Path);
        app.PressKey(PhysicalKey.PageDown);
        Assert.Equal(rows[10].Path, store.SelectedEntries().Single().Path);
        app.PressKey(PhysicalKey.ArrowDown, KeyModifiers.Shift);
        Assert.Equal(2, store.SelectionCount);
        Assert.True(store.IsSelected(rows[10].Path) && store.IsSelected(rows[11].Path));
        // PageUp moves from the active cursor (rows[11]), not the range anchor (rows[10]).
        app.PressKey(PhysicalKey.PageUp);
        Assert.Equal(rows[2].Path, store.SelectedEntries().Single().Path);

        app.PressKey(PhysicalKey.End);
        app.Pump(3);
        Assert.Equal(rows[^1].Path, store.SelectedEntries().Single().Path);
        Assert.Equal(2_000, store.FileWindow.Peek().End);
        Assert.NotNull(app.FindById("row-1999"));
        Assert.True(store.FileScrollOffsetY > 0);

        app.PressKey(PhysicalKey.PageUp);
        app.Pump(3);
        Assert.Equal(rows[^10].Path, store.SelectedEntries().Single().Path);
        Assert.True(store.IsSelected(rows[^10].Path));

        app.PressKey(PhysicalKey.Home);
        app.Pump(3);
        Assert.Equal(rows[0].Path, store.SelectedEntries().Single().Path);
        Assert.Equal(0, store.FileWindow.Peek().Start);
        Assert.Equal(0, store.FileScrollOffsetY, 3);
        Assert.NotNull(app.FindById("row-0"));

        app.PressKey(PhysicalKey.ArrowDown, KeyModifiers.Control);
        app.PressKey(PhysicalKey.KeyA, KeyModifiers.Control);
        app.Pump(2);
        Assert.Equal(2_000, store.SelectionCount);
        Assert.All(rows, e => Assert.True(store.IsSelected(e.Path)));

        var statusTexts = app.Descendants().OfType<TextElement>().Select(t => t.Content ?? "").ToList();
        Assert.Contains(statusTexts, t => t.Contains(Formatting.Count(2_000), StringComparison.Ordinal));
        Assert.Contains(statusTexts, t => t.Contains("已选 2000 项", StringComparison.Ordinal));
        AssertClean(app);
    }

    // ---- List virtualization ---------------------------------------------------------------------------

    [Fact]
    public void ListHugeFolder_RendersBoundedWrappedWindowWithSpacers()
    {
        using var ws = new TempWorkspace("vs-list");
        var (store, app, _) = StartSynthetic(ws, 600);
        using var _store = store;
        using var _app = app;
        store.SetViewMode(ViewMode.List);
        app.Pump(4);
        AssertClean(app);

        var window = store.FileWindow.Peek();
        Assert.True(window.Virtualized);
        Assert.True(window.Windowed);
        Assert.Equal(600, window.Total);
        Assert.InRange(window.Columns, 1, 8);
        Assert.Equal(0, window.Start);
        Assert.InRange(window.Count, window.Columns * 5, VirtualWindowMath.WindowCapItems + window.Columns);

        var items = Rows(app, "list-item");
        Assert.Equal(window.Count, items.Count);
        Assert.NotNull(app.FindById("list-item-0"));
        Assert.Null(app.FindById("list-item-" + window.Count));
        Assert.Null(app.FindById("load-more-btn"));
        Assert.NotNull(app.FindById("file-window-top"));
        Assert.NotNull(app.FindById("file-window-bottom"));

        // The CSS wrapped grid must produce exactly the column count used by the window math for the first line.
        var firstItems = items.Take(window.Columns).ToList();
        Assert.All(firstItems, e => Assert.InRange(e.BoundingRect.Y, firstItems[0].BoundingRect.Y - 1, firstItems[0].BoundingRect.Y + 1));
        if (window.Count > window.Columns)
        {
            var next = items[window.Columns];
            Assert.True(next.BoundingRect.Y > firstItems[0].BoundingRect.Y + 10);
        }
        Assert.InRange(Math.Abs(app.RequireById("file-window-bottom").BoundingRect.Height - window.BottomSpacerPx), 0, 3);
        AssertClean(app);
    }

    [Fact]
    public void ListHugeFolder_ScrollMiddleEndAndKeyboardEnd_StayBoundedAndAligned()
    {
        using var ws = new TempWorkspace("vs-list-scroll");
        var (store, app, _) = StartSynthetic(ws, 800);
        using var _store = store;
        using var _app = app;
        store.SetViewMode(ViewMode.List);
        app.Pump(4);
        int columns = store.FileWindow.Peek().Columns;

        store.ScrollFileTo(100 * VirtualWindowMath.ListRowStride);
        app.Pump(3);
        var mid = store.FileWindow.Peek();
        Assert.True(mid.Windowed);
        Assert.Equal(0, mid.Start % columns);
        Assert.True(mid.Start > 0 && mid.End < 800);
        Assert.Equal(mid.Count, Rows(app, "list-item").Count);
        Assert.NotNull(app.FindById("list-item-" + mid.Start));
        Assert.Null(app.FindById("list-item-" + (mid.Start - 1)));
        Assert.NotNull(app.FindById("file-window-top"));
        Assert.NotNull(app.FindById("file-window-bottom"));

        app.PressKey(PhysicalKey.End);
        app.Pump(3);
        Assert.Equal(store.CurrentRows[^1].Path, store.SelectedEntries().Single().Path);
        var end = store.FileWindow.Peek();
        Assert.Equal(800, end.End);
        Assert.Equal(0, end.BottomSpacerPx);
        Assert.NotNull(app.FindById("list-item-799"));
        Assert.Equal(end.Count, Rows(app, "list-item").Count);
        AssertClean(app);
    }

    // ---- Filters, sort, search, library, view switching, resize ----------------------------------------

    [Fact]
    public void FilterAndSort_ResetWindowAndScrollOffset_AndKeepVisibleSelection()
    {
        using var ws = new TempWorkspace("vs-filter");
        var (store, app, folder) = StartSynthetic(ws, 600);
        using var _store = store;
        using var _app = app;
        var entries = SyntheticEntries(folder, 300, "alpha")
            .Concat(SyntheticEntries(folder, 300, "beta"))
            .ToArray();
        Array.Sort(entries, (a, b) => string.CompareOrdinal(a.Name, b.Name));
        InjectListing(store, entries);
        app.Pump(2);

        store.SelectPath(entries[0].Path);
        app.Pump(2);
        store.ScrollFileTo(200 * store.FileWindow.Peek().RowStride);
        app.Pump(3);
        Assert.True(store.WindowStart > 0);

        store.SetFilter("alpha");
        app.Pump(3);
        Assert.Equal(300, store.CurrentRows.Count);
        Assert.Equal(0, store.WindowStart);
        Assert.Equal(0, store.FileScrollOffsetY, 3);
        Assert.Single(store.SelectedEntries());
        Assert.Equal(entries[0].Path, store.SelectedEntries().Single().Path);
        Assert.True(store.IsFileWindowed);
        Assert.InRange(Rows(app).Count, 10, VirtualWindowMath.WindowCapItems);

        store.ScrollFileTo(150 * store.FileWindow.Peek().RowStride);
        app.Pump(3);
        Assert.True(store.WindowStart > 0);
        store.SetSort(SortColumn.Size, descending: true);
        app.Pump(3);
        Assert.Equal(0, store.WindowStart);
        Assert.Equal(0, store.FileScrollOffsetY, 3);
        Assert.Equal(entries[0].Path, store.SelectedEntries().Single().Path);
        AssertClean(app);
    }

    [Fact]
    public void SearchResults_OverWindowLimit_UseVirtualizedDetailsWithoutLoadMore()
    {
        using var ws = new TempWorkspace("vs-search");
        string data = ws.Dir("profile/data");
        var store = NewStore(ws.Dir("profile/index"));
        using var _store = store;
        using var app = HeadlessApp.Start(store);
        using var _app = app;
        Assert.True(app.Navigate(data));
        app.Pump(2);
        var hits = SyntheticEntries(data, 450, "match")
            .Select((e, i) => new SearchHit(e, i % 2 == 0 ? "" : "sub", 0))
            .ToArray();
        var outcome = new SearchOutcome(data, "match", hits, 1, false, TimeSpan.FromMilliseconds(5), null, FromIndex: true);
        var state = new SearchState { Root = data, Query = "match", Running = false, Outcome = outcome };
        store.Search.Value = state;
        store.ResetFileScrollWindow();
        app.Pump(4);

        Assert.Equal(450, store.CurrentRows.Count);
        Assert.Equal(450, store.WindowTotal);
        Assert.True(store.IsFileWindowed);
        var window = store.FileWindow.Peek();
        Assert.InRange(Rows(app).Count, 10, VirtualWindowMath.WindowCapItems);
        Assert.Equal(window.Count, Rows(app).Count);
        Assert.NotNull(app.FindById("search-banner"));
        Assert.NotNull(app.FindById("row-0"));
        Assert.Null(app.FindById("load-more-btn"));

        store.ScrollFileTo(double.MaxValue);
        app.Pump(3);
        Assert.Equal(450, store.WindowEnd);
        Assert.NotNull(app.FindById("row-449"));
        Assert.NotNull(app.FindById("search-banner"));
        Assert.Null(app.FindById("load-more-btn"));
        AssertClean(app);
    }

    [Fact]
    public void LibraryDetails_LargeAggregate_VirtualizesAndKeepsOriginColumn()
    {
        using var ws = new TempWorkspace("vs-library");
        string source = ws.Dir("profile/source");
        const int count = 150;
        for (int i = 0; i < count; i++) ws.Write($"profile/source/lib-{i:D3}.txt", "doc " + i);
        using var store = NewStore(ws.Dir("profile/index"));
        using var app = HeadlessApp.Start(store);
        while (store.GetLibrary("documents") is { } lib && lib.Directories.Count > 0)
            Assert.True(store.RemoveLibraryDirectoryAt("documents", 0));
        Assert.True(store.AddLibraryDirectory("documents", source, out string error), error);
        _ = store.OpenLibrary("documents");
        Assert.True(app.WaitUntil(() => store.LibraryListing.Peek() is { Loading: false } listing && listing.CollectionId == "documents" && listing.LoadedAt != DateTime.MinValue));
        app.Pump(4);

        var rows = store.CurrentRows;
        Assert.Equal(count, rows.Count);
        Assert.Equal("documents", store.ActiveLibraryId);
        Assert.True(store.IsFileWindowed);
        var window = store.FileWindow.Peek();
        Assert.Equal(count, window.Total);
        Assert.InRange(Rows(app).Count, 10, VirtualWindowMath.WindowCapItems);
        Assert.Equal(window.Count, Rows(app).Count);
        Assert.Null(app.FindById("load-more-btn"));
        Assert.Contains(app.Descendants(), e => e.HasClass("cell-location"));
        Assert.NotNull(app.FindById("library-crumbs"));

        store.ScrollFileTo(double.MaxValue);
        app.Pump(3);
        Assert.Equal(count, store.WindowEnd);
        Assert.NotNull(app.FindById("row-" + (count - 1)));
        Assert.Null(app.FindById("load-more-btn"));
        AssertClean(app);
    }

    [Fact]
    public void SwitchingViews_ResetsWindowAndScrollOffset_Cleanly()
    {
        using var ws = new TempWorkspace("vs-switch");
        var (store, app, _) = StartSynthetic(ws, 800);
        using var _store = store;
        using var _app = app;
        store.ScrollFileTo(200 * store.FileWindow.Peek().RowStride);
        app.Pump(3);
        Assert.True(store.WindowStart > 0);
        Assert.True(store.FileScrollOffsetY > 0);

        store.SetViewMode(ViewMode.Icons);
        app.Pump(4);
        Assert.Equal(0, store.WindowStart);
        Assert.NotNull(app.FindById("icon-0"));
        Assert.Null(app.FindById("row-0"));
        Assert.Null(app.FindById("load-more-btn"));
        Assert.True(store.IsFileWindowed);
        Assert.Equal(store.WindowCount, Rows(app, "icon-card").Count);
        Assert.InRange(Rows(app, "icon-card").Count, 1, VirtualWindowMath.WindowCapItems + 8);

        store.SetViewMode(ViewMode.List);
        app.Pump(4);
        Assert.Equal(0, store.WindowStart);
        Assert.Equal(0, store.FileScrollOffsetY, 3);
        Assert.NotNull(app.FindById("list-item-0"));
        Assert.True(store.IsFileWindowed);
        Assert.InRange(Rows(app, "list-item").Count, 1, VirtualWindowMath.WindowCapItems + 8);

        store.ScrollFileTo(150 * VirtualWindowMath.ListRowStride);
        app.Pump(3);
        Assert.True(store.WindowStart > 0);
        store.SetViewMode(ViewMode.Details);
        app.Pump(4);
        Assert.Equal(0, store.WindowStart);
        Assert.Equal(0, store.FileScrollOffsetY, 3);
        Assert.NotNull(app.FindById("row-0"));
        Assert.Null(app.FindById("list-item-0"));
        AssertClean(app);
    }

    [Fact]
    public void IconsPhotosAndColumns_VirtualizeLargeFoldersWithBoundedNodes()
    {
        using var ws = new TempWorkspace("vs-grid-paging");
        var (store, app, _) = StartSynthetic(ws, 1_000);
        using var _store = store;
        using var _app = app;

        store.SetViewMode(ViewMode.Icons);
        app.Pump(5);
        var iconWindow = store.FileWindow.Peek();
        Assert.True(iconWindow.Virtualized);
        Assert.True(iconWindow.Windowed);
        Assert.Equal(1_000, iconWindow.Total);
        Assert.InRange(iconWindow.Columns, 1, 12);
        Assert.InRange(iconWindow.Count, iconWindow.Columns, VirtualWindowMath.WindowCapItems + iconWindow.Columns);
        var iconCards = Rows(app, "icon-card");
        Assert.Equal(iconWindow.Count, iconCards.Count);
        Assert.NotNull(app.FindById("icon-0"));
        Assert.Null(app.FindById("icon-" + iconWindow.Count));
        Assert.Null(app.FindById("load-more-btn"));
        Assert.NotNull(app.FindById("file-window-top"));
        Assert.NotNull(app.FindById("file-window-bottom"));
        var firstIconLine = iconCards.Take(iconWindow.Columns).ToList();
        Assert.All(firstIconLine, e => Assert.InRange(e.BoundingRect.Y, firstIconLine[0].BoundingRect.Y - 1, firstIconLine[0].BoundingRect.Y + 1));
        if (iconWindow.Count > iconWindow.Columns)
            Assert.True(iconCards[iconWindow.Columns].BoundingRect.Y > firstIconLine[0].BoundingRect.Y + 10);

        store.SetViewMode(ViewMode.Photos);
        app.Pump(5);
        var photoWindow = store.FileWindow.Peek();
        Assert.True(photoWindow.Virtualized);
        Assert.True(photoWindow.Windowed);
        Assert.Equal(1_000, photoWindow.Total);
        Assert.InRange(photoWindow.Columns, 1, 8);
        Assert.InRange(photoWindow.Count, photoWindow.Columns, VirtualWindowMath.WindowCapItems + photoWindow.Columns);
        Assert.Equal(photoWindow.Count, Rows(app, "photo-card").Count);
        Assert.NotNull(app.FindById("photo-0"));
        Assert.Null(app.FindById("load-more-btn"));
        Assert.NotNull(app.FindById("file-window-top"));
        Assert.NotNull(app.FindById("file-window-bottom"));

        store.SetViewMode(ViewMode.Columns);
        app.Pump(5);
        var rootWindow = store.GetColumnWindow(0);
        Assert.True(rootWindow.Virtualized);
        Assert.True(rootWindow.Windowed);
        Assert.Equal(1_000, rootWindow.Total);
        Assert.Equal(0, rootWindow.Start);
        Assert.InRange(rootWindow.Count, 10, VirtualWindowMath.WindowCapItems + 8);
        Assert.Equal(rootWindow.Count, Rows(app, "column-row").Count);
        Assert.NotNull(app.FindById("column-0-row-0"));
        Assert.NotNull(app.FindById("column-0-row-" + (rootWindow.Count - 1)));
        Assert.Null(app.FindById("column-0-row-" + rootWindow.Count));
        Assert.Null(app.FindById("load-more-btn"));
        Assert.NotNull(app.FindById("column-0-window-top"));
        Assert.NotNull(app.FindById("column-0-window-bottom"));
        Assert.Null(app.FindById("file-window-top"));
        AssertClean(app);
    }

    [Fact]
    public void LegacyVisibleLimit_StateRemainsApiCompatible()
    {
        using var store = NewStore();
        Assert.Equal(400, store.VisibleLimit.Peek());
        store.ShowMoreRows();
        Assert.Equal(800, store.VisibleLimit.Peek());
        store.ShowMoreRows();
        Assert.Equal(1_200, store.VisibleLimit.Peek());
    }

    [Fact]
    public void SmallFolder_DetailsAndListRemainUnwindowed_WithoutSpacers()
    {
        using var ws = new TempWorkspace("vs-small");
        string data = ws.Dir("profile/data");
        for (int i = 0; i < 12; i++) ws.Write($"profile/data/small-{i:D2}.txt", "x");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        Assert.False(store.IsFileWindowed);
        Assert.Equal(0, store.WindowStart);
        Assert.Equal(12, Rows(app).Count);
        Assert.NotNull(app.FindById("row-11"));
        Assert.Null(app.FindById("file-window-top"));
        Assert.Null(app.FindById("file-window-bottom"));
        Assert.Null(app.FindById("load-more-btn"));

        store.SetViewMode(ViewMode.List);
        app.Pump(4);
        Assert.False(store.IsFileWindowed);
        Assert.Equal(12, Rows(app, "list-item").Count);
        Assert.NotNull(app.FindById("list-item-11"));
        Assert.Null(app.FindById("file-window-top"));
        Assert.Null(app.FindById("file-window-bottom"));

        store.SetViewMode(ViewMode.Icons);
        app.Pump(4);
        Assert.False(store.IsFileWindowed);
        Assert.Equal(12, Rows(app, "icon-card").Count);
        Assert.NotNull(app.FindById("icon-11"));
        Assert.Null(app.FindById("file-window-top"));
        Assert.Null(app.FindById("file-window-bottom"));

        store.SetViewMode(ViewMode.Photos);
        app.Pump(4);
        Assert.False(store.IsFileWindowed);
        Assert.Equal(12, Rows(app, "photo-card").Count);
        Assert.NotNull(app.FindById("photo-11"));
        Assert.Null(app.FindById("file-window-top"));
        Assert.Null(app.FindById("file-window-bottom"));
        AssertClean(app);
    }

    [Fact]
    public void EmptyFolderAndListingStates_RemainUnchangedWithoutWindowSpacers()
    {
        using var ws = new TempWorkspace("vs-states");
        string data = ws.Dir("profile/empty");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        Assert.Contains(app.Descendants().OfType<TextElement>(), t => t.Content == "此文件夹为空");
        Assert.Null(app.FindById("row-0"));
        Assert.Null(app.FindById("file-window-top"));

        var listing = store.Listing.Peek();
        store.Listing.Value = listing with { Loading = false, Error = "denied", Entries = [], AllEntries = [] };
        store.ResetFileScrollWindow();
        app.Pump(3);
        Assert.Contains(app.Descendants().OfType<TextElement>(), t => t.Content == "无法访问此文件夹");
        Assert.Null(app.FindById("file-window-top"));
        Assert.Equal(0, store.WindowCount);
        AssertClean(app);
    }

    [Fact]
    public void ViewportResize_RecomputesDetailsWindowAndListColumns()
    {
        using var ws = new TempWorkspace("vs-resize");
        var (store, app, _) = StartSynthetic(ws, 2_000);
        using var _store = store;
        using var _app = app;
        int tallCount = store.WindowCount;
        Assert.True(tallCount >= 10);
        Assert.InRange(Rows(app).Count, 10, VirtualWindowMath.WindowCapItems);

        app.Window.Resize(new Size(1440, 520), 1.0);
        app.Pump(6);
        int shortCount = store.WindowCount;
        Assert.True(shortCount < tallCount, $"expected shorter viewport window ({shortCount}) < tall ({tallCount})");
        Assert.Equal(shortCount, Rows(app).Count);
        Assert.NotNull(app.FindById("row-0"));
        AssertClean(app);

        store.SetViewMode(ViewMode.List);
        app.Pump(5);
        int narrowColumns = store.FileWindow.Peek().Columns;
        app.Window.Resize(new Size(1900, 900), 1.0);
        app.Pump(6);
        int wideColumns = store.FileWindow.Peek().Columns;
        Assert.True(wideColumns >= narrowColumns);
        Assert.Equal(wideColumns, store.FileWindow.Peek().Columns);
        Assert.Equal(store.WindowCount, Rows(app, "list-item").Count);
        AssertClean(app);
    }

    [Fact]
    public void CompactDensity_UsesCompactRowStrideAndStaysBounded()
    {
        using var ws = new TempWorkspace("vs-compact");
        var (store, app, _) = StartSynthetic(ws, 500);
        using var _store = store;
        using var _app = app;
        store.SetDensity("compact");
        app.Pump(4);
        var window = store.FileWindow.Peek();
        bool solid = store.SolidMode.Peek();
        Assert.Equal(VirtualWindowMath.DetailsStride(compact: true, solid), window.RowStride, 3);
        Assert.Equal(0, window.Start);
        Assert.InRange(Rows(app).Count, 10, VirtualWindowMath.WindowCapItems);
        var row0 = app.RequireById("row-0");
        Assert.InRange(row0.BoundingRect.Height, 29, 31);
        store.SetDensity("comfortable");
        app.Pump(4);
        Assert.Equal(VirtualWindowMath.DetailsStride(compact: false, solid), store.FileWindow.Peek().RowStride, 3);
        AssertClean(app);
    }

    // ---- Grid (Icons / Photos) and Columns virtualization ----------------------------------------------

    [Fact]
    public void WindowMath_IconAndPhotoGrids_UseCardWidthsAndGapAdjustedSpacers_PreserveExtent()
    {
        Assert.Equal(5, VirtualWindowMath.IconColumnsFor(800, compact: false));
        Assert.Equal(6, VirtualWindowMath.IconColumnsFor(800, compact: true));
        Assert.Equal(3, VirtualWindowMath.PhotoColumnsFor(800, compact: false));
        Assert.Equal(4, VirtualWindowMath.PhotoColumnsFor(800, compact: true));

        const int total = 5_000;
        const int columns = 5;
        double stride = VirtualWindowMath.IconStride(false);
        double height = VirtualWindowMath.IconHeight(false);
        double gap = VirtualWindowMath.IconGapVertical(false);
        double padding = VirtualWindowMath.IconTopPadding(false);
        var middle = VirtualWindowMath.Compute(total, stride * 400 + padding, 720, columns, stride, height, gap, padding, virtualize: true);
        Assert.True(middle.Windowed);
        Assert.Equal(0, middle.Start % columns);
        int totalLines = (total + columns - 1) / columns;
        int startLine = middle.Start / columns;
        int endLine = (middle.End + columns - 1) / columns;
        int renderedLines = endLine - startLine;
        double fullHeight = totalLines * height + (totalLines - 1) * gap;
        double renderedHeight = renderedLines * height + Math.Max(0, renderedLines - 1) * gap;
        if (startLine > 0) renderedHeight += gap + middle.TopSpacerPx;
        if (endLine < totalLines) renderedHeight += gap + middle.BottomSpacerPx;
        Assert.Equal(fullHeight, renderedHeight, 3);
        Assert.InRange(middle.Count, columns, VirtualWindowMath.WindowCapItems + columns);

        // Many grid columns on an ultrawide viewport must still cover every visible line.
        var wide = VirtualWindowMath.Compute(5_000, stride * 10 + padding, 720, columns: 30, stride, height, gap, padding, virtualize: true);
        Assert.True(wide.Start <= 10 * 30);
        Assert.True(wide.End >= 15 * 30);
    }

    [Fact]
    public void IconsHugeFolder_RendersBoundedGrid_ScrollsMiddleAndEnd_PreservesExtent()
    {
        using var ws = new TempWorkspace("vs-icons-huge");
        var (store, app, _) = StartSynthetic(ws, 5_000);
        using var _store = store;
        using var _app = app;
        store.SetViewMode(ViewMode.Icons);
        app.Pump(5);
        AssertClean(app);

        var window = store.FileWindow.Peek();
        Assert.True(window.Virtualized);
        Assert.True(window.Windowed);
        Assert.Equal(5_000, window.Total);
        Assert.Equal(0, window.Start);
        Assert.Equal(0, window.TopSpacerPx);
        Assert.True(window.BottomSpacerPx > 0);
        int columns = window.Columns;
        Assert.InRange(columns, 1, 12);
        int totalLines = (5_000 + columns - 1) / columns;
        double expectedHeight = 3 + 7 + 12 + 16 + totalLines * VirtualWindowMath.IconHeight(false) +
            (totalLines - 1) * VirtualWindowMath.IconGapVertical(false);
        var controller = store.FileScrollController;
        Assert.InRange(Math.Abs(controller.ContentSize.Height - expectedHeight), 0, 8);
        Assert.True(controller.MaxOffset.Y > expectedHeight - controller.ViewportSize.Height - 10);

        var topCards = Rows(app, "icon-card");
        Assert.Equal(window.Count, topCards.Count);
        Assert.InRange(topCards.Count, columns, VirtualWindowMath.WindowCapItems + columns);
        int topNodes = app.Descendants().Count();
        Assert.True(topNodes < 3_000, "5000 icons rendered too many nodes: " + topNodes);
        Assert.NotNull(app.FindById("icon-0"));
        Assert.Null(app.FindById("icon-" + window.Count));
        Assert.Null(app.FindById("load-more-btn"));
        Assert.InRange(Math.Abs(app.RequireById("file-window-top").BoundingRect.Height - window.TopSpacerPx), 0, 3);
        Assert.InRange(Math.Abs(app.RequireById("file-window-bottom").BoundingRect.Height - window.BottomSpacerPx), 0, 3);

        store.ScrollFileTo(400 * VirtualWindowMath.IconStride(false));
        app.Pump(3);
        var mid = store.FileWindow.Peek();
        Assert.True(mid.Windowed);
        Assert.True(mid.Start > 0 && mid.End < 5_000);
        Assert.Equal(mid.Count, Rows(app, "icon-card").Count);
        Assert.NotNull(app.FindById("icon-" + mid.Start));
        Assert.Null(app.FindById("icon-" + (mid.Start - 1)));
        Assert.NotNull(app.FindById("icon-" + (mid.End - 1)));
        Assert.Null(app.FindById("icon-" + mid.End));
        Assert.InRange(Math.Abs(app.RequireById("file-window-top").BoundingRect.Height - mid.TopSpacerPx), 0, 3);
        Assert.InRange(Math.Abs(app.RequireById("file-window-bottom").BoundingRect.Height - mid.BottomSpacerPx), 0, 3);

        store.ScrollFileTo(double.MaxValue);
        app.Pump(3);
        var end = store.FileWindow.Peek();
        Assert.Equal(5_000, end.End);
        Assert.Equal(0, end.BottomSpacerPx);
        Assert.True(end.TopSpacerPx > 0);
        Assert.NotNull(app.FindById("icon-4999"));
        Assert.Null(app.FindById("icon-0"));
        Assert.Equal(end.Count, Rows(app, "icon-card").Count);
        AssertClean(app);
        Console.WriteLine($"virtual-scroll-metrics icons 5000: cols={columns} topCards={topCards.Count} topNodes={topNodes} midCards={mid.Count} midStart={mid.Start} midEnd={mid.End} endCards={end.Count}");
    }

    [Fact]
    public void PhotosHugeFolder_RendersBoundedGrid_ScrollsMiddleAndKeyboardEnd()
    {
        using var ws = new TempWorkspace("vs-photos-huge");
        var (store, app, _) = StartSynthetic(ws, 5_000);
        using var _store = store;
        using var _app = app;
        store.SetViewMode(ViewMode.Photos);
        app.Pump(5);
        AssertClean(app);

        var window = store.FileWindow.Peek();
        Assert.True(window.Virtualized);
        Assert.True(window.Windowed);
        Assert.Equal(5_000, window.Total);
        Assert.Equal(0, window.Start);
        Assert.InRange(window.Count, window.Columns, VirtualWindowMath.WindowCapItems + window.Columns);
        var topCards = Rows(app, "photo-card");
        Assert.Equal(window.Count, topCards.Count);
        var firstPhotoLine = topCards.Take(window.Columns).ToList();
        Assert.All(firstPhotoLine, e => Assert.InRange(e.BoundingRect.Y, firstPhotoLine[0].BoundingRect.Y - 1, firstPhotoLine[0].BoundingRect.Y + 1));
        if (topCards.Count > window.Columns)
            Assert.True(topCards[window.Columns].BoundingRect.Y > firstPhotoLine[0].BoundingRect.Y + 10);
        int topNodes = app.Descendants().Count();
        Assert.True(topNodes < 3_000, "5000 photos rendered too many nodes: " + topNodes);
        Assert.Null(app.FindById("load-more-btn"));

        store.ScrollFileTo(400 * VirtualWindowMath.PhotoStride(false));
        app.Pump(3);
        var mid = store.FileWindow.Peek();
        Assert.True(mid.Windowed);
        Assert.True(mid.Start > 0 && mid.End < 5_000);
        Assert.Equal(mid.Count, Rows(app, "photo-card").Count);
        Assert.NotNull(app.FindById("photo-" + mid.Start));
        Assert.Null(app.FindById("photo-" + (mid.Start - 1)));
        Assert.NotNull(app.FindById("file-window-top"));
        Assert.NotNull(app.FindById("file-window-bottom"));

        var rows = store.CurrentRows;
        app.PressKey(PhysicalKey.End);
        app.Pump(3);
        Assert.Equal(rows[^1].Path, store.SelectedEntries().Single().Path);
        var end = store.FileWindow.Peek();
        Assert.Equal(5_000, end.End);
        Assert.NotNull(app.FindById("photo-4999"));
        Assert.True(store.FileScrollOffsetY > 0);
        Assert.Equal(end.Count, Rows(app, "photo-card").Count);
        AssertClean(app);
        Console.WriteLine($"virtual-scroll-metrics photos 5000: cols={window.Columns} topCards={window.Count} topNodes={topNodes} midCards={mid.Count} midStart={mid.Start} midEnd={mid.End} endCards={end.Count}");
    }

    [Fact]
    public void ColumnsHugeFolder_RootColumnWindowed_ScrollsAndKeyboardEnd_UsesFullExtent()
    {
        using var ws = new TempWorkspace("vs-columns-huge");
        var (store, app, _) = StartSynthetic(ws, 5_000);
        using var _store = store;
        using var _app = app;
        store.SetViewMode(ViewMode.Columns);
        app.Pump(5);
        AssertClean(app);

        var root = store.GetColumnWindow(0);
        Assert.True(root.Virtualized);
        Assert.True(root.Windowed);
        Assert.Equal(5_000, root.Total);
        Assert.Equal(0, root.Start);
        Assert.InRange(root.Count, 10, VirtualWindowMath.WindowCapItems + 8);
        var rendered = Rows(app, "column-row");
        Assert.Equal(root.Count, rendered.Count);
        Assert.NotNull(app.FindById("column-0-row-0"));
        Assert.NotNull(app.FindById("column-0-row-" + (root.Count - 1)));
        Assert.Null(app.FindById("column-0-row-" + root.Count));
        Assert.Null(app.FindById("load-more-btn"));
        Assert.Null(app.FindById("file-window-top"));
        Assert.InRange(Math.Abs(app.RequireById("column-0-window-top").BoundingRect.Height - root.TopSpacerPx), 0, 3);
        Assert.InRange(Math.Abs(app.RequireById("column-0-window-bottom").BoundingRect.Height - root.BottomSpacerPx), 0, 3);

        var controller = store.ColumnScrollController(0);
        double expectedHeight = 5 + 8 + 5_000 * VirtualWindowMath.ColumnRowStride;
        Assert.InRange(Math.Abs(controller.ContentSize.Height - expectedHeight), 0, 8);
        int topNodes = app.Descendants().Count();
        Assert.True(topNodes < 3_000, "5000 columns rendered too many nodes: " + topNodes);

        store.ScrollColumnTo(0, 2_000 * VirtualWindowMath.ColumnRowStride);
        app.Pump(3);
        var mid = store.GetColumnWindow(0);
        Assert.True(mid.Windowed);
        Assert.InRange(mid.Start, 1_900, 2_001);
        Assert.True(mid.End > 2_000 && mid.End < 5_000);
        Assert.Equal(mid.Count, Rows(app, "column-row").Count);
        Assert.NotNull(app.FindById("column-0-row-" + mid.Start));
        Assert.Null(app.FindById("column-0-row-" + (mid.Start - 1)));
        Assert.NotNull(app.FindById("column-0-row-" + (mid.End - 1)));
        Assert.Null(app.FindById("column-0-row-" + mid.End));
        Assert.InRange(Math.Abs(app.RequireById("column-0-window-top").BoundingRect.Height - mid.TopSpacerPx), 0, 3);
        Assert.InRange(Math.Abs(app.RequireById("column-0-window-bottom").BoundingRect.Height - mid.BottomSpacerPx), 0, 3);

        var rows = store.CurrentRows;
        app.PressKey(PhysicalKey.End);
        app.Pump(3);
        Assert.Equal(rows[^1].Path, store.SelectedEntries().Single().Path);
        var end = store.GetColumnWindow(0);
        Assert.Equal(5_000, end.End);
        Assert.Equal(0, end.BottomSpacerPx);
        Assert.NotNull(app.FindById("column-0-row-4999"));
        Assert.Equal(end.Count, Rows(app, "column-row").Count);
        Assert.True(store.ColumnScrollOffsetY(0) > 0);
        AssertClean(app);
        Console.WriteLine($"virtual-scroll-metrics columns 5000: topRows={root.Count} topNodes={topNodes} midRows={mid.Count} midStart={mid.Start} midEnd={mid.End} endRows={end.Count}");
    }

    [Fact]
    public void ColumnsHugeFolder_HeadlessWheelScroll_UpdatesRootWindowThroughOnScroll()
    {
        using var ws = new TempWorkspace("vs-columns-wheel");
        var (store, app, _) = StartSynthetic(ws, 3_000);
        using var _store = store;
        using var _app = app;
        store.SetViewMode(ViewMode.Columns);
        app.Pump(5);

        var scrollElement = app.Descendants().First(e => e.HasClass("column-scroll"));
        var center = scrollElement.BoundingRect.Center;
        app.Window.WheelNotches(center, 30f);
        app.Pump(8);

        Assert.True(store.ColumnScrollOffsetY(0) > 0);
        var window = store.GetColumnWindow(0);
        Assert.True(window.Start > 0);
        Assert.Equal(window.Count, Rows(app, "column-row").Count);
        Assert.NotNull(app.FindById("column-0-row-" + window.Start));
        Assert.NotNull(app.FindById("column-0-row-" + (window.End - 1)));
        Assert.Null(app.FindById("column-0-row-0"));
        AssertClean(app);
    }

    [Fact]
    public void ColumnsChildPane_WindowsLargeDirectoryAndScrollsIndependently()
    {
        using var ws = new TempWorkspace("vs-columns-child");
        string root = ws.Dir("cols/root");
        ws.Write("cols/root/readme.txt", "r");
        ws.Dir("cols/root/Big");
        for (int i = 0; i < 180; i++) ws.Write($"cols/root/Big/f{i:D3}.txt", "x");
        using var store = NewStore(ws.Dir("cols/index"));
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(root));
        store.SetViewMode(ViewMode.Columns);
        string big = Path.Combine(root, "Big");
        Assert.True(store.SelectPath(big));
        Assert.True(app.WaitUntil(() =>
        {
            var panes = store.Columns.Peek().Panes;
            return panes.Count == 1 && !panes[0].Loading && panes[0].Path == big;
        }));
        app.Pump(5);

        var pane = store.Columns.Peek().Panes[0];
        Assert.Equal(180, pane.Entries.Count);
        var window = store.GetColumnWindow(1);
        Assert.True(window.Virtualized);
        Assert.True(window.Windowed);
        Assert.Equal(180, window.Total);
        Assert.Equal(0, window.Start);
        Assert.InRange(window.Count, 10, VirtualWindowMath.WindowCapItems + 8);
        var childRows = Rows(app, "column-row").Where(e => (e.Id ?? "").StartsWith("column-1-row-", StringComparison.Ordinal)).ToList();
        Assert.Equal(window.Count, childRows.Count);
        Assert.NotNull(app.FindById("column-1-row-0"));
        Assert.Null(app.FindById("column-1-row-" + window.Count));
        Assert.Null(app.FindById("load-more-btn"));
        Assert.NotNull(app.FindById("column-1-window-top"));
        Assert.NotNull(app.FindById("column-1-window-bottom"));
        var controller = store.ColumnScrollController(1);
        double expectedHeight = 5 + 8 + 180 * VirtualWindowMath.ColumnRowStride;
        Assert.InRange(Math.Abs(controller.ContentSize.Height - expectedHeight), 0, 8);

        store.ScrollColumnTo(1, 80 * VirtualWindowMath.ColumnRowStride);
        app.Pump(3);
        var mid = store.GetColumnWindow(1);
        Assert.True(mid.Windowed);
        Assert.True(mid.Start > 0 && mid.End < 180);
        var childMid = Rows(app, "column-row").Where(e => (e.Id ?? "").StartsWith("column-1-row-", StringComparison.Ordinal)).ToList();
        Assert.Equal(mid.Count, childMid.Count);
        Assert.NotNull(app.FindById("column-1-row-" + mid.Start));
        Assert.Null(app.FindById("column-1-row-" + (mid.Start - 1)));
        Assert.NotNull(app.FindById("column-1-row-" + (mid.End - 1)));
        Assert.InRange(Math.Abs(app.RequireById("column-1-window-top").BoundingRect.Height - mid.TopSpacerPx), 0, 3);
        Assert.InRange(Math.Abs(app.RequireById("column-1-window-bottom").BoundingRect.Height - mid.BottomSpacerPx), 0, 3);

        var rootWindow = store.GetColumnWindow(0);
        Assert.Equal(0, rootWindow.Start);
        Assert.NotNull(app.FindById("column-0-row-0"));
        Assert.Equal(0, store.ColumnScrollOffsetY(0), 3);
        AssertClean(app);
        Console.WriteLine($"virtual-scroll-metrics columns child 180: topRows={window.Count} midRows={mid.Count} midStart={mid.Start} midEnd={mid.End}");
    }

    [Fact]
    public void IconsHugeFolder_Thumbnails_LoadOnlyForVisibleWindowCards()
    {
        using var ws = new TempWorkspace("vs-icons-thumbs");
        string folder = ws.Dir("thumbs/big");
        using var store = NewStore(ws.Dir("thumbs/index"));
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        using var _store = store;
        using var _app = app;
        store.SetViewMode(ViewMode.Icons);
        app.Pump(4);

        var gate = new object();
        var requested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        store.ThumbnailFileReader = path =>
        {
            lock (gate) requested.Add(path);
            return TinyPng;
        };
        DateTime now = DateTime.Now;
        var entries = Enumerable.Range(0, 5_000).Select(i =>
        {
            string name = $"img-{i:D5}.png";
            return new FileEntry(Path.Combine(folder, name), name, ".png", false, false, false, false,
                128, now, now, FileKind.Image, null);
        }).ToArray();
        InjectListing(store, entries);
        app.Pump(4);

        var window = store.FileWindow.Peek();
        Assert.True(window.Windowed);
        Assert.True(app.WaitUntil(() =>
        {
            lock (gate) return requested.Count > 0;
        }));
        app.Pump(3);
        int initialRequests;
        lock (gate) initialRequests = requested.Count;
        Assert.InRange(initialRequests, 1, window.Count + window.Columns * 4);
        Assert.True(initialRequests < 300, "thumbnail requests were not bounded: " + initialRequests);
        lock (gate) Assert.DoesNotContain(entries[^1].Path, requested);

        store.ScrollFileTo(double.MaxValue);
        app.Pump(4);
        Assert.True(app.WaitUntil(() =>
        {
            lock (gate) return requested.Contains(entries[^1].Path);
        }));
        int endRequests;
        lock (gate) endRequests = requested.Count;
        Assert.True(endRequests < 600, "scrolling requested too many thumbnails: " + endRequests);
        AssertClean(app);
        Console.WriteLine($"virtual-scroll-metrics icon thumbnails 5000: initialRequests={initialRequests} endRequests={endRequests} visibleCards={window.Count}");
    }

    [Fact]
    public void SearchResults_IconsView_VirtualizesWithoutLoadMoreAndScrollsEnd()
    {
        using var ws = new TempWorkspace("vs-search-icons");
        string data = ws.Dir("profile/search-icons");
        using var store = NewStore(ws.Dir("profile/index"));
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(2);
        store.SetViewMode(ViewMode.Icons);
        app.Pump(4);
        var hits = SyntheticEntries(data, 450, "hit")
            .Select((e, i) => new SearchHit(e, i % 2 == 0 ? "" : "sub", 0))
            .ToArray();
        var outcome = new SearchOutcome(data, "hit", hits, 1, false, TimeSpan.FromMilliseconds(5), null, FromIndex: true);
        store.Search.Value = new SearchState { Root = data, Query = "hit", Running = false, Outcome = outcome };
        store.ResetFileScrollWindow();
        app.Pump(4);

        Assert.Equal(450, store.WindowTotal);
        Assert.True(store.IsFileWindowed);
        var window = store.FileWindow.Peek();
        Assert.True(window.Windowed);
        Assert.Equal(window.Count, Rows(app, "icon-card").Count);
        Assert.NotNull(app.FindById("search-banner"));
        Assert.Null(app.FindById("load-more-btn"));

        store.ScrollFileTo(double.MaxValue);
        app.Pump(3);
        Assert.Equal(450, store.WindowEnd);
        Assert.NotNull(app.FindById("icon-449"));
        Assert.NotNull(app.FindById("search-banner"));
        Assert.Null(app.FindById("load-more-btn"));
        AssertClean(app);
    }

    // ---- Performance diagnostics -----------------------------------------------------------------------

    [Fact]
    public void TenThousandRows_DetailsWindowRemainsBoundedWithHonestMetrics()
    {
        using var ws = new TempWorkspace("vs-10k");
        string folder = ws.Dir("profile/big");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        var entries = SyntheticEntries(folder, 10_000);
        InjectListing(store, entries);
        app.Pump(3);

        var rowsAtTop = Rows(app);
        int nodesAtTop = app.Descendants().Count();
        Assert.InRange(rowsAtTop.Count, 10, VirtualWindowMath.WindowCapItems);
        Assert.True(nodesAtTop < 3_000, "10k folder rendered too many UI nodes: " + nodesAtTop);
        Assert.Equal(10_000, store.CurrentRows.Count);

        var sw = Stopwatch.StartNew();
        store.ScrollFileTo(5_000 * store.FileWindow.Peek().RowStride);
        app.Pump(3);
        sw.Stop();
        var rowsMid = Rows(app);
        int nodesMid = app.Descendants().Count();
        Assert.InRange(rowsMid.Count, 10, VirtualWindowMath.WindowCapItems);
        Assert.True(nodesMid < 3_000, "middle window rendered too many UI nodes: " + nodesMid);
        Assert.NotNull(app.FindById("row-" + store.WindowStart));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), "window jump took too long: " + sw.Elapsed);
        AssertClean(app);

        Console.WriteLine($"virtual-scroll-metrics 10000 rows: topRows={rowsAtTop.Count} topNodes={nodesAtTop} midRows={rowsMid.Count} midNodes={nodesMid} jumpMs={sw.Elapsed.TotalMilliseconds:0.0}");
    }
}
