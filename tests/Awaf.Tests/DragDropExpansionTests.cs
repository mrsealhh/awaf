using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Awaf.App;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class DragDropExpansionTests
{
    static AwafStore NewStore(string? settingsPath = null, bool persist = false, bool restoreSession = false, string? recycleBinRootOverride = null)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: persist, settingsPath: settingsPath, restoreSession: restoreSession, autoLoad: false,
            indexDirectory: recycleBinRootOverride is null ? null : Path.Combine(Path.GetTempPath(), "awaf-dd-tests-index"),
            recycleBinRootOverride: recycleBinRootOverride);
    }

    static FileEntry Row(AwafStore store, string name) =>
        store.CurrentRows.First(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    static int RowIndex(AwafStore store, string name) =>
        store.CurrentRows.Select((e, i) => (e, i)).First(x => string.Equals(x.e.Name, name, StringComparison.OrdinalIgnoreCase)).i;

    static string RowId(AwafStore store, string name) => "row-" + RowIndex(store, name);

    static int CrumbIndex(string folder)
    {
        var crumbs = PathUtil.SplitSegments(folder);
        for (int i = 0; i < crumbs.Count; i++)
            if (string.Equals(crumbs[i].Path, folder, StringComparison.OrdinalIgnoreCase)) return i;
        throw new InvalidOperationException("crumb not found for " + folder);
    }

    static void ClearSources(AwafStore store, string id)
    {
        while (store.GetLibrary(id) is { } lib && lib.Directories.Count > 0)
            Assert.True(store.RemoveLibraryDirectoryAt(id, 0));
    }

    // ---- Headless pointer helpers ----------------------------------------------------------------------

    static void Send(HeadlessApp app, RawPointerEventType type, Point p, PointerButtons changed, PointerButtons buttons, KeyModifiers mods = KeyModifiers.None)
    {
        app.Window.SendPointer(new RawPointerEvent(type, PointerType.Mouse, 1, p, changed, buttons, mods, TimeSpan.Zero, 0.5f, 0, 0));
    }

    static Point P(double x, double y) => new((float)x, (float)y);

    static Point Center(HeadlessApp app, string id) => app.RequireById(id).BoundingRect.Center;

    static void PointerDown(HeadlessApp app, Point p, KeyModifiers mods = KeyModifiers.None)
    {
        Send(app, RawPointerEventType.Move, p, PointerButtons.None, PointerButtons.None, mods);
        Send(app, RawPointerEventType.Down, p, PointerButtons.Left, PointerButtons.Left, mods);
        app.Pump(1);
    }

    static void PointerMove(HeadlessApp app, Point p, KeyModifiers mods = KeyModifiers.None)
    {
        Send(app, RawPointerEventType.Move, p, PointerButtons.None, PointerButtons.Left, mods);
    }

    static void PointerUp(HeadlessApp app, Point p, KeyModifiers mods = KeyModifiers.None)
    {
        Send(app, RawPointerEventType.Up, p, PointerButtons.Left, PointerButtons.None, mods);
        app.Pump(2);
    }

    static bool Exists(HeadlessApp app, string className) => app.Descendants().Any(e => e.Classes.Contains(className));

    static async Task<HeadlessApp> StartAsync(AwafStore store, string data, int height = 900)
    {
        var app = HeadlessApp.Start(store, height: height);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        return app;
    }

    static void AwaitUi(HeadlessApp app, Task task, int timeoutMs = 10000)
    {
        app.WaitUntil(() => task.IsCompleted, timeoutMs);
        Assert.True(task.IsCompleted, "UI-thread operation did not complete");
        task.GetAwaiter().GetResult();
    }

    static string MakeData(TempWorkspace ws)
    {
        string data = ws.Dir("root/Data");
        ws.Dir("root/Data/Projects");
        ws.Dir("root/Data/Archive");
        ws.Write("root/Data/Alpha.txt", "alpha");
        ws.Write("root/Data/Beta.txt", "beta");
        ws.Write("root/Data/Projects/inside.txt", "inside");
        return data;
    }

    // ---- A1: Breadcrumb drop targets -------------------------------------------------------------------

    [Fact]
    public async Task CrumbDrop_MoveToAncestor_MovesRefreshesAndUndoesRedoes()
    {
        using var ws = new TempWorkspace("crumb-move");
        string data = MakeData(ws);
        string projects = ws.PathOf("root/Data/Projects");
        int dataCrumb = CrumbIndex(data);
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(projects));
        var inside = Row(store, "inside.txt");
        store.SelectPath(inside.Path);
        Assert.True(store.BeginEntryDrag(inside, P(10, 10)));
        int version = store.DragVersion.Peek();

        Assert.True(store.UpdateEntryDragCrumb(dataCrumb));
        Assert.True(store.DragVersion.Peek() > version);
        Assert.Equal(DragTargetKind.Breadcrumb, store.DragTargetKind);
        Assert.Equal(dataCrumb, store.DragTargetCrumbIndex);
        Assert.Equal(dataCrumb, store.DragHoverCrumbIndex);
        Assert.Equal(data, store.DragTargetPath);
        Assert.True(store.DragTargetValid);
        Assert.Equal(" is-drop-target", store.CrumbDropClass(dataCrumb));
        Assert.Equal("", store.CrumbDropClass(dataCrumb - 1));
        Assert.Contains("移动 1 项", store.DragHint);
        // Same hover + modifiers is stable (no redundant version bumps).
        int stable = store.DragVersion.Peek();
        Assert.True(store.UpdateEntryDragCrumb(dataCrumb));
        Assert.Equal(stable, store.DragVersion.Peek());

        Assert.True(await store.CompleteDropAsync());
        Assert.False(store.IsDraggingEntries);
        Assert.False(File.Exists(Path.Combine(projects, "inside.txt")));
        Assert.Equal("inside", File.ReadAllText(Path.Combine(data, "inside.txt")));
        Assert.Contains(store.TaskHistory, t => t.KindLabel == "移动" && t.Status == OperationTaskStatus.Completed);
        Assert.Equal(OperationKind.Move, store.HistoryEntries[0].Kind);
        // Current folder is the source folder: it refreshes after a move and never navigates to the crumb.
        Assert.Equal(projects, store.ActiveTabModel.Location);
        Assert.DoesNotContain(store.Listing.Peek().Entries, e => e.Name == "inside.txt");
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);
        // After the drag ended, no crumb highlight remains.
        Assert.Equal("", store.CrumbDropClass(dataCrumb));

        await store.UndoAsync();
        Assert.True(File.Exists(Path.Combine(projects, "inside.txt")));
        Assert.False(File.Exists(Path.Combine(data, "inside.txt")));
        Assert.True(store.CanRedo);
        Assert.True(await store.RedoAsync());
        Assert.True(File.Exists(Path.Combine(data, "inside.txt")));
        Assert.False(File.Exists(Path.Combine(projects, "inside.txt")));
    }

    [Fact]
    public async Task CrumbDrop_CopyWithControl_LeavesSourceCreatesCopyAndUndoesRedoes()
    {
        using var ws = new TempWorkspace("crumb-copy");
        string data = MakeData(ws);
        string projects = ws.PathOf("root/Data/Projects");
        int dataCrumb = CrumbIndex(data);
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(projects));
        var inside = Row(store, "inside.txt");
        store.SelectPath(inside.Path);
        Assert.True(store.BeginEntryDrag(inside, P(10, 10), KeyModifiers.Control));
        Assert.True(store.UpdateEntryDragCrumb(dataCrumb, KeyModifiers.Control));
        Assert.True(store.DragCopy);
        Assert.Equal(DragTargetKind.Breadcrumb, store.DragTargetKind);
        Assert.Equal(data, store.DragTargetPath);
        Assert.Contains("复制 1 项", store.DragHint);

        Assert.True(await store.CompleteDropAsync());
        Assert.True(File.Exists(Path.Combine(projects, "inside.txt")));
        Assert.Equal("inside", File.ReadAllText(Path.Combine(data, "inside.txt")));
        Assert.Equal(OperationKind.Copy, store.HistoryEntries[0].Kind);
        Assert.Contains(store.TaskHistory, t => t.KindLabel == "复制" && t.Status == OperationTaskStatus.Completed);
        Assert.Equal("已复制 1 项", store.Notice.Peek()?.Text);
        // Copying out of the current folder leaves its listing untouched.
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "inside.txt");

        await store.UndoAsync();
        Assert.True(File.Exists(Path.Combine(projects, "inside.txt")));
        Assert.False(File.Exists(Path.Combine(data, "inside.txt")));
        Assert.True(await store.RedoAsync());
        Assert.True(File.Exists(Path.Combine(data, "inside.txt")));
    }

    [Fact]
    public async Task CrumbDrop_SameFolderMoveIsNoOp_CopyIsAllowed()
    {
        using var ws = new TempWorkspace("crumb-same");
        string data = MakeData(ws);
        int dataCrumb = CrumbIndex(data);
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var alpha = Row(store, "Alpha.txt");
        store.SelectPath(alpha.Path);
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        store.DismissNotice();

        Assert.False(store.UpdateEntryDragCrumb(dataCrumb));
        Assert.Equal(DragTargetKind.None, store.DragTargetKind);
        Assert.Equal(EntryDropBlock.SameFolderNoop, store.DragBlock);
        Assert.Null(store.DragTargetPath);
        Assert.Equal(dataCrumb, store.DragHoverCrumbIndex);
        Assert.Equal(" is-drop-invalid", store.CrumbDropClass(dataCrumb));
        Assert.Contains("无需移动", store.DragHint);
        Assert.False(await store.CompleteDropAsync());
        Assert.Contains("无需移动", store.Notice.Peek()?.Text);
        Assert.False(store.CanUndo);
        Assert.Empty(store.TaskHistory);

        store.SelectPath(alpha.Path);
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10), KeyModifiers.Control));
        Assert.True(store.UpdateEntryDragCrumb(dataCrumb, KeyModifiers.Control));
        Assert.Equal(DragTargetKind.Breadcrumb, store.DragTargetKind);
        Assert.True(store.DragCopy);
        Assert.Equal(" is-drop-target", store.CrumbDropClass(dataCrumb));
        Assert.True(await store.CompleteDropAsync());
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha - Copy.txt")));
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.Equal("alpha", File.ReadAllText(ws.PathOf("root/Data/Alpha - Copy.txt")));
        await store.UndoAsync();
        Assert.False(File.Exists(ws.PathOf("root/Data/Alpha - Copy.txt")));
    }

    [Fact]
    public async Task CrumbDrop_InvalidIndexAndVirtualViews_AreSafeAndDisabled()
    {
        using var ws = new TempWorkspace("crumb-invalid");
        string data = MakeData(ws);
        string zip = ws.PathOf("Bundle.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("inner.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("zip");
        }
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var alpha = Row(store, "Alpha.txt");
        store.SelectPath(alpha.Path);
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        Assert.False(store.UpdateEntryDragCrumb(-1));
        Assert.False(store.UpdateEntryDragCrumb(999));
        Assert.Equal(EntryDropBlock.NoTarget, store.DragBlock);
        Assert.Null(store.DragTargetPath);
        Assert.False(await store.CompleteDropAsync());
        Assert.Null(store.Notice.Peek());
        Assert.Empty(store.TaskHistory);

        // Archive view: no drags arm and archive crumbs are virtual (no drop attributes in the UI test below).
        Assert.True(await store.OpenArchiveAsync(zip));
        Assert.True(store.IsArchiveView);
        Assert.False(store.BeginEntryDrag(store.CurrentRows[0], P(10, 10)));
        Assert.False(store.UpdateEntryDragCrumb(0));
        Assert.Null(store.DragTargetPath);
    }

    [Fact]
    public async Task HeadlessCrumbDrop_ShowsHighlightMovesAndStaysInSourceFolder()
    {
        using var ws = new TempWorkspace("ui-crumb");
        MakeData(ws);
        string projects = ws.PathOf("root/Data/Projects");
        using var store = NewStore();
        using var app = await StartAsync(store, projects);
        // Deep temporary paths can push the deepest crumbs under the right-hand toolbar; pick the deepest
        // ancestor crumb that is actually hit-testable (visible) like a user would click/drop on.
        var crumbs = PathUtil.SplitSegments(projects);
        int targetCrumb = -1;
        Element? crumb = null;
        string expectedTarget = "";
        for (int i = crumbs.Count - 2; i >= 1; i--)
        {
            string label = i.ToString();
            var candidate = app.Descendants().FirstOrDefault(e => string.Equals(e.GetAttribute("data-crumb-index"), label, StringComparison.Ordinal));
            if (candidate is null) continue;
            var hit = app.Host.Root.Input?.HitTester?.HitTest(candidate.BoundingRect.Center);
            bool hitsCrumb = false;
            for (var cur = hit; cur is not null; cur = cur.Parent)
                if (string.Equals(cur.GetAttribute("data-crumb-index"), label, StringComparison.Ordinal)) { hitsCrumb = true; break; }
            if (!hitsCrumb) continue;
            string normalized;
            try { normalized = PathUtil.NormalizeOrThrow(crumbs[i].Path); } catch { continue; }
            if (!Directory.Exists(normalized) || !PathUtil.IsSameOrDescendant(projects, normalized)) continue;
            targetCrumb = i;
            crumb = candidate;
            expectedTarget = normalized;
            break;
        }
        Assert.True(targetCrumb >= 0, "no hit-testable ancestor breadcrumb found");
        Assert.False(crumb!.HasClass("is-drop-target"));
        var from = Center(app, RowId(store, "inside.txt"));
        var to = crumb.BoundingRect.Center;

        PointerDown(app, from);
        PointerMove(app, P(from.X, from.Y + 10));
        app.Pump(1);
        PointerMove(app, to);
        app.Pump(2);
        Assert.True(store.IsDraggingEntries);
        Assert.Equal(DragTargetKind.Breadcrumb, store.DragTargetKind);
        Assert.Equal(targetCrumb, store.DragTargetCrumbIndex);
        Assert.Equal(expectedTarget, store.DragTargetPath);
        Assert.True(crumb.HasClass("is-drop-target"));
        Assert.NotNull(app.FindById("drag-ghost"));
        Assert.True(Exists(app, "drop-indicator"));

        string moved = Path.Combine(expectedTarget, "inside.txt");
        PointerUp(app, to);
        Assert.True(app.WaitUntil(() => File.Exists(moved) && !store.IsDraggingEntries && store.HistoryEntries.Count > 0));
        app.Pump(3);
        Assert.Equal(projects, store.ActiveTabModel.Location);
        Assert.DoesNotContain(store.Listing.Peek().Entries, e => e.Name == "inside.txt");
        crumb = app.Descendants().FirstOrDefault(e => string.Equals(e.GetAttribute("data-crumb-index"), targetCrumb.ToString(), StringComparison.Ordinal));
        Assert.True(crumb is null || !crumb.HasClass("is-drop-target"));
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);

        app.Click(app.RequireById("toast-action"));
        Assert.True(app.WaitUntil(() => File.Exists(Path.Combine(projects, "inside.txt")) && !File.Exists(moved)));
        app.Pump(2);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    // ---- A2: Sidebar tab drop targets ------------------------------------------------------------------

    static async Task<(AwafStore Store, HeadlessApp App)> StartTwoTabsAsync(TempWorkspace ws, string d1, string d2)
    {
        var store = NewStore();
        var app = HeadlessApp.Start(store, height: 1500);
        Assert.True(app.Navigate(d1));
        AwaitUi(app, store.NewTabAsync(d2));
        AwaitUi(app, store.SwitchTabAsync(0));
        app.Pump(5);
        return (store, app);
    }

    [Fact]
    public async Task TabDrop_MoveToInactiveRealTab_RefreshesSourceStoresPendingSelectAndUndoesRedoes()
    {
        using var ws = new TempWorkspace("tab-drop-move");
        string one = ws.Dir("one");
        string two = ws.Dir("two");
        ws.Write("one/s.txt", "s");
        ws.Write("one/keep.txt", "k");
        string dest = Path.Combine(two, "s.txt");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(one));
        var s = Row(store, "s.txt");
        await store.NewTabAsync(two);
        await store.SwitchTabAsync(0);
        s = Row(store, "s.txt");
        store.SelectPath(s.Path);
        Assert.True(store.BeginEntryDrag(s, P(10, 10)));

        Assert.True(store.UpdateEntryDragTab(1));
        Assert.Equal(DragTargetKind.SidebarTab, store.DragTargetKind);
        Assert.Equal(1, store.DragTargetTabIndex);
        Assert.Equal(1, store.DragHoverTabIndex);
        Assert.Equal(two, store.DragTargetPath);
        Assert.Equal(" is-drop-target", store.TabDropClass(1));
        Assert.Equal("", store.TabDropClass(0));
        Assert.Contains("标签页", store.DragHint);
        Assert.Contains("移动 1 项", store.DragHint);

        Assert.True(await store.CompleteDropAsync());
        Assert.Equal(0, store.ActiveTab.Peek()); // dropping on another tab does not switch to it
        Assert.True(File.Exists(dest));
        Assert.False(File.Exists(Path.Combine(one, "s.txt")));
        Assert.DoesNotContain(store.Listing.Peek().Entries, e => e.Name == "s.txt");
        Assert.True(store.HasPendingTabDrop(1));
        Assert.Equal(dest, store.PendingTabDropSelection(1));
        Assert.Equal(OperationKind.Move, store.HistoryEntries[0].Kind);
        Assert.Contains(store.TaskHistory, t => t.KindLabel == "移动" && t.Status == OperationTaskStatus.Completed);
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);

        // Switching to the target tab reloads the folder and selects the dropped item.
        await store.SwitchTabAsync(1);
        Assert.Equal(1, store.ActiveTab.Peek());
        Assert.Equal(two, store.ActiveTabModel.Location);
        Assert.False(store.HasPendingTabDrop(1));
        Assert.Equal(dest, store.SelectedEntries().Single().Path);
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "s.txt");

        await store.UndoAsync();
        Assert.True(File.Exists(Path.Combine(one, "s.txt")));
        Assert.False(File.Exists(dest));
        Assert.True(store.CanRedo);
        Assert.True(await store.RedoAsync());
        Assert.True(File.Exists(dest));
        Assert.False(File.Exists(Path.Combine(one, "s.txt")));
    }

    [Fact]
    public async Task TabDrop_CopyWithControl_LeavesSourceAndPendingSelectOnTargetTab()
    {
        using var ws = new TempWorkspace("tab-drop-copy");
        string one = ws.Dir("one");
        string two = ws.Dir("two");
        ws.Write("one/s.txt", "s");
        string dest = Path.Combine(two, "s.txt");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(one));
        await store.NewTabAsync(two);
        await store.SwitchTabAsync(0);
        var s = Row(store, "s.txt");
        store.SelectPath(s.Path);
        Assert.True(store.BeginEntryDrag(s, P(10, 10), KeyModifiers.Control));
        Assert.True(store.UpdateEntryDragTab(1, KeyModifiers.Control));
        Assert.True(store.DragCopy);
        Assert.Equal(DragTargetKind.SidebarTab, store.DragTargetKind);
        Assert.Equal(two, store.DragTargetPath);
        Assert.Contains("复制 1 项", store.DragHint);

        Assert.True(await store.CompleteDropAsync());
        Assert.Equal(0, store.ActiveTab.Peek());
        Assert.True(File.Exists(Path.Combine(one, "s.txt")));
        Assert.True(File.Exists(dest));
        Assert.Equal("s", File.ReadAllText(dest));
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "s.txt");
        Assert.Equal(dest, store.PendingTabDropSelection(1));
        Assert.Equal(OperationKind.Copy, store.HistoryEntries[0].Kind);
        Assert.Contains(store.TaskHistory, t => t.KindLabel == "复制" && t.Status == OperationTaskStatus.Completed);

        await store.SwitchTabAsync(1);
        Assert.Equal(dest, store.SelectedEntries().Single().Path);
        await store.UndoAsync();
        Assert.True(File.Exists(Path.Combine(one, "s.txt")));
        Assert.False(File.Exists(dest));
        Assert.True(await store.RedoAsync());
        Assert.True(File.Exists(dest));
    }

    [Fact]
    public async Task TabDrop_SameFolderMoveNoOp_AndCopyRefreshesCurrentAndOtherTab()
    {
        using var ws = new TempWorkspace("tab-drop-same");
        string data = ws.Dir("data");
        ws.Write("data/Alpha.txt", "alpha");
        ws.Write("data/Beta.txt", "beta");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        await store.NewTabAsync(data);
        await store.SwitchTabAsync(0);
        var alpha = Row(store, "Alpha.txt");
        store.SelectPath(alpha.Path);
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        store.DismissNotice();

        // Move onto a tab showing the same folder is a no-op.
        Assert.False(store.UpdateEntryDragTab(1));
        Assert.Equal(DragTargetKind.None, store.DragTargetKind);
        Assert.Equal(EntryDropBlock.SameFolderNoop, store.DragBlock);
        Assert.Equal(1, store.DragHoverTabIndex);
        Assert.Equal(" is-drop-invalid", store.TabDropClass(1));
        Assert.False(await store.CompleteDropAsync());
        Assert.Contains("无需移动", store.Notice.Peek()?.Text);
        Assert.Empty(store.TaskHistory);

        // Ctrl copy onto that tab duplicates in the same folder; the current listing refreshes and selects the copy.
        store.SelectPath(alpha.Path);
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10), KeyModifiers.Control));
        Assert.True(store.UpdateEntryDragTab(1, KeyModifiers.Control));
        Assert.Equal(DragTargetKind.SidebarTab, store.DragTargetKind);
        Assert.Equal(" is-drop-target", store.TabDropClass(1));
        Assert.True(await store.CompleteDropAsync());
        string copy = Path.Combine(data, "Alpha - Copy.txt");
        Assert.True(File.Exists(copy));
        Assert.True(File.Exists(Path.Combine(data, "Alpha.txt")));
        Assert.Equal(0, store.ActiveTab.Peek());
        Assert.Equal(copy, store.SelectedEntries().Single().Path);
        Assert.Equal(copy, store.PendingTabDropSelection(1));
        await store.SwitchTabAsync(1);
        Assert.Equal(copy, store.SelectedEntries().Single().Path);
        await store.UndoAsync();
        Assert.False(File.Exists(copy));
        Assert.True(File.Exists(Path.Combine(data, "Alpha.txt")));
    }

    [Fact]
    public async Task TabDrop_VirtualTabsHomeRecycleLibrary_AreInvalidWithNotice()
    {
        using var ws = new TempWorkspace("tab-drop-virtual");
        string data = MakeData(ws);
        string docs = ws.Dir("docs");
        ws.Write("docs/readme.md", "doc");
        using var store = NewStore();
        store.SetLibraryEnabled("documents", true);
        ClearSources(store, "documents");
        Assert.True(store.AddLibraryDirectory("documents", docs, out string error), error);
        Assert.True(await store.NavigateAsync(data));
        await store.NewTabAsync(Locations.Home);
        await store.NewTabAsync(Locations.Recycle);
        await store.NewTabAsync(Locations.LibraryLocation("documents"));
        await store.SwitchTabAsync(0);
        Assert.Equal(4, store.Tabs.Count);
        var alpha = Row(store, "Alpha.txt");
        store.SelectPath(alpha.Path);

        for (int tabIndex = 1; tabIndex <= 3; tabIndex++)
        {
            Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
            Assert.False(store.UpdateEntryDragTab(tabIndex));
            Assert.Equal(DragTargetKind.None, store.DragTargetKind);
            Assert.Equal(-1, store.DragTargetTabIndex);
            Assert.Equal(tabIndex, store.DragHoverTabIndex);
            Assert.Equal(EntryDropBlock.ReadOnlyView, store.DragBlock);
            Assert.Null(store.DragTargetPath);
            Assert.Equal(" is-drop-invalid", store.TabDropClass(tabIndex));
            Assert.Contains("虚拟位置", store.DragHint);
            store.DismissNotice();
            Assert.False(await store.CompleteDropAsync());
            Assert.Contains("虚拟位置", store.Notice.Peek()?.Text);
            Assert.False(store.CanUndo);
            Assert.Empty(store.TaskHistory);
        }
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
    }

    [Fact]
    public async Task TabDrop_MissingFolderTabAndOutOfRange_AreRejectedWithoutQueue()
    {
        using var ws = new TempWorkspace("tab-drop-missing");
        string data = MakeData(ws);
        string gone = ws.Dir("gone");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        await store.NewTabAsync(gone);
        await store.SwitchTabAsync(0);
        Directory.Delete(gone);
        var alpha = Row(store, "Alpha.txt");
        store.SelectPath(alpha.Path);
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        Assert.False(store.UpdateEntryDragTab(1));
        Assert.Equal(EntryDropBlock.MissingTarget, store.DragBlock);
        Assert.Null(store.DragTargetPath);
        Assert.Contains("目标文件夹不存在", store.DragHint);
        Assert.False(store.UpdateEntryDragTab(-1));
        Assert.False(store.UpdateEntryDragTab(99));
        Assert.Equal(EntryDropBlock.NoTarget, store.DragBlock);
        store.SelectPath(alpha.Path);
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        Assert.False(store.UpdateEntryDragTab(1));
        Assert.Equal(EntryDropBlock.MissingTarget, store.DragBlock);
        Assert.False(await store.CompleteDropAsync());
        Assert.Contains("目标文件夹不存在", store.Notice.Peek()?.Text);
        Assert.False(await store.DropEntriesOnTabAsync([alpha], 99, copy: false));
        Assert.Contains("标签页不存在", store.Notice.Peek()?.Text);
        Assert.False(await store.DropEntriesOnTabAsync([alpha], 0, copy: false)); // same folder move
        Assert.Contains("无需移动", store.Notice.Peek()?.Text);
        Assert.Empty(store.TaskHistory);
        Assert.False(store.CanUndo);
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
    }

    [Fact]
    public async Task HeadlessTabDrop_HighlightsTabDoesNotSwitchAndSwitchSelectsDroppedItem()
    {
        using var ws = new TempWorkspace("ui-tab-drop");
        string d1 = ws.Dir("one");
        string d2 = ws.Dir("two");
        ws.Write("one/move me.txt", "move");
        ws.Write("one/other.txt", "other");
        string dest = Path.Combine(d2, "move me.txt");
        var (store, app) = await StartTwoTabsAsync(ws, d1, d2);
        using var storeScope = store;
        using var appScope = app;

        app.Click(app.RequireById(RowId(store, "move me.txt")));
        app.Pump(2);
        Assert.Equal("move me.txt", store.SelectedEntries().Single().Name);
        var from = Center(app, RowId(store, "move me.txt"));
        var to = Center(app, "tab-row-1");
        PointerDown(app, from);
        PointerMove(app, P(from.X, from.Y + 10));
        app.Pump(1);
        PointerMove(app, to);
        app.Pump(2);
        Assert.True(store.IsDraggingEntries);
        Assert.Equal(DragTargetKind.SidebarTab, store.DragTargetKind);
        Assert.Equal(1, store.DragTargetTabIndex);
        Assert.Equal(d2, store.DragTargetPath);
        Assert.True(app.RequireById("tab-row-1").HasClass("is-drop-target"));
        Assert.False(app.RequireById("tab-row-0").HasClass("is-drop-target"));
        Assert.False(app.RequireById("tab-row-0").HasClass("is-tab-dragging"));
        Assert.NotNull(app.FindById("drag-ghost"));

        PointerUp(app, to);
        Assert.True(app.WaitUntil(() => File.Exists(dest) && !store.IsDraggingEntries && store.HistoryEntries.Count > 0));
        app.Pump(3);
        // Drop behavior: stays on the source tab; the target tab is refreshed/selected lazily when clicked.
        Assert.Equal(0, store.ActiveTab.Peek());
        Assert.Equal(d1, store.ActiveTabModel.Location);
        Assert.False(app.RequireById("tab-row-1").HasClass("is-drop-target"));
        Assert.DoesNotContain(store.Listing.Peek().Entries, e => e.Name == "move me.txt");
        Assert.Equal(dest, store.PendingTabDropSelection(1));
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);
        Assert.Equal([d1, d2], store.Tabs.Select(t => t.Location).ToArray());

        // A fresh click on the target tab switches and consumes the pending selection (released drag click was swallowed).
        app.Click(app.RequireById("tab-row-1"));
        Assert.True(app.WaitUntil(() => store.ActiveTab.Peek() == 1 && !store.Listing.Peek().Loading && store.Listing.Peek().Path == d2));
        app.Pump(3);
        Assert.Equal(dest, store.SelectedEntries().Single().Path);
        Assert.False(store.HasPendingTabDrop(1));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    // ---- A3: Blank file-area background drop target -----------------------------------------------------

    [Fact]
    public async Task BackgroundDrop_SameFolderMoveNoOp_CopyCreatesDuplicateWithUndoRedo()
    {
        using var ws = new TempWorkspace("bg-drop");
        string data = MakeData(ws);
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var alpha = Row(store, "Alpha.txt");
        store.SelectPath(alpha.Path);
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));

        Assert.False(store.UpdateEntryDragBackground());
        Assert.True(store.DragHoverBackground);
        Assert.Equal(DragTargetKind.None, store.DragTargetKind);
        Assert.Equal(EntryDropBlock.SameFolderNoop, store.DragBlock);
        Assert.Null(store.DragTargetPath);
        Assert.Equal(" is-drop-invalid", store.BackgroundDropClass);
        store.DismissNotice();
        Assert.False(await store.CompleteDropAsync());
        Assert.Contains("无需移动", store.Notice.Peek()?.Text);
        Assert.Empty(store.TaskHistory);

        store.SelectPath(alpha.Path);
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10), KeyModifiers.Control));
        Assert.True(store.UpdateEntryDragBackground(KeyModifiers.Control));
        Assert.Equal(DragTargetKind.Background, store.DragTargetKind);
        Assert.Equal(data, store.DragTargetPath);
        Assert.Equal(" is-drop-target", store.BackgroundDropClass);
        Assert.True(store.DragCopy);
        Assert.Contains("复制 1 项", store.DragHint);
        Assert.True(await store.CompleteDropAsync());
        string copy = Path.Combine(data, "Alpha - Copy.txt");
        Assert.True(File.Exists(copy));
        Assert.True(File.Exists(Path.Combine(data, "Alpha.txt")));
        Assert.Equal("alpha", File.ReadAllText(copy));
        Assert.Equal(copy, store.SelectedEntries().Single().Path);
        Assert.Equal(OperationKind.Copy, store.HistoryEntries[0].Kind);

        await store.UndoAsync();
        Assert.False(File.Exists(copy));
        Assert.True(File.Exists(Path.Combine(data, "Alpha.txt")));
        Assert.True(await store.RedoAsync());
        Assert.True(File.Exists(copy));
    }

    static void SeedRecycleEntry(TempWorkspace ws, string sidRelative, string suffix, string originalPath, string content)
    {
        string sid = ws.Dir(sidRelative);
        string payload = Path.Combine(sid, "$R" + suffix);
        File.WriteAllText(payload, content);
        byte[] pathBytes = Encoding.Unicode.GetBytes(originalPath);
        byte[] info = new byte[28 + pathBytes.Length];
        BinaryPrimitives.WriteInt64LittleEndian(info.AsSpan(0, 8), 2);
        BinaryPrimitives.WriteInt64LittleEndian(info.AsSpan(8, 8), content.Length);
        BinaryPrimitives.WriteInt64LittleEndian(info.AsSpan(16, 8), DateTime.UtcNow.ToFileTimeUtc());
        BinaryPrimitives.WriteInt32LittleEndian(info.AsSpan(24, 4), originalPath.Length);
        pathBytes.CopyTo(info.AsSpan(28));
        File.WriteAllBytes(Path.Combine(sid, "$I" + suffix), info);
    }

    [Fact]
    public async Task BackgroundDrop_RecycleVirtualView_IsRejectedWithNotice()
    {
        using var ws = new TempWorkspace("bg-recycle");
        string root = ws.Dir("profile/recyclebin");
        SeedRecycleEntry(ws, "profile/recyclebin/S-1-5-21", "A", ws.PathOf("work/old.txt"), "old");
        using var store = NewStore(recycleBinRootOverride: root);
        Assert.True(await store.NavigateAsync(Locations.Recycle));
        await TempWorkspace.WaitAsync(() =>
            store.IsRecycleView && !store.Listing.Peek().Loading &&
            store.RecycleListing.Peek() is { Loading: false } &&
            store.Listing.Peek().LoadedAt != DateTime.MinValue);
        Assert.Equal("", store.CurrentFolder);
        var row = store.Listing.Peek().Entries[0];
        store.SelectPath(row.Path);
        Assert.True(store.BeginEntryDrag(row, P(10, 10)));
        Assert.False(store.UpdateEntryDragBackground());
        Assert.True(store.DragHoverBackground);
        Assert.Equal(DragTargetKind.None, store.DragTargetKind);
        Assert.Equal(EntryDropBlock.ReadOnlyView, store.DragBlock);
        Assert.Null(store.DragTargetPath);
        Assert.Contains("回收站是虚拟位置", store.DragHint);
        store.DismissNotice();
        Assert.False(await store.CompleteDropAsync());
        Assert.Contains("回收站是虚拟位置", store.Notice.Peek()?.Text);
        Assert.False(store.CanUndo);
        Assert.Empty(store.TaskHistory);
    }

    [Fact]
    public async Task HeadlessBackgroundDrop_CtrlDragOntoBlankAreaCreatesCopyAndUndoToast()
    {
        using var ws = new TempWorkspace("ui-bg-drop");
        string data = MakeData(ws);
        string copy = Path.Combine(data, "Alpha - Copy.txt");
        using var store = NewStore();
        using var app = await StartAsync(store, data);
        app.Click(app.RequireById(RowId(store, "Alpha.txt")));
        app.Pump(2);
        Assert.Equal("Alpha.txt", store.SelectedEntries().Single().Name);
        var card = app.Descendants().First(e => e.HasClass("file-card"));
        var rect = card.BoundingRect;
        var blank = P(rect.X + rect.Width - 40, rect.Y + rect.Height - 40);
        var from = Center(app, RowId(store, "Alpha.txt"));

        PointerDown(app, from, KeyModifiers.Control);
        PointerMove(app, P(from.X, from.Y + 10), KeyModifiers.Control);
        app.Pump(1);
        PointerMove(app, blank, KeyModifiers.Control);
        app.Pump(2);
        Assert.True(store.IsDraggingEntries);
        Assert.Equal(DragTargetKind.Background, store.DragTargetKind);
        Assert.Equal(data, store.DragTargetPath);
        Assert.True(store.DragCopy);
        Assert.True(card.HasClass("is-drop-target"));
        Assert.True(Exists(app, "is-copy"));
        Assert.Contains("复制 1 项", store.DragHint);

        PointerUp(app, blank, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => File.Exists(copy) && !store.IsDraggingEntries && store.HistoryEntries.Count > 0));
        app.Pump(3);
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.Equal("alpha", File.ReadAllText(copy));
        Assert.Equal(copy, store.SelectedEntries().Single().Path);
        Assert.False(card.HasClass("is-drop-target"));
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);

        app.Click(app.RequireById("toast-action"));
        Assert.True(app.WaitUntil(() => !File.Exists(copy)));
        app.Pump(2);
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    // ---- A4: Virtualized scrolling + auto-scroll --------------------------------------------------------

    [Fact]
    public async Task EntryDrag_ManualScrollClearsStaleRowHover_AndNextTargetRevalidates()
    {
        using var ws = new TempWorkspace("drag-scroll-stale");
        string data = MakeData(ws);
        string projects = ws.PathOf("root/Data/Projects");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var alpha = Row(store, "Alpha.txt");
        store.SelectPath(alpha.Path);
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        Assert.True(store.UpdateEntryDragTarget(projects, true));
        Assert.Equal(projects, store.DragTargetPath);

        // A scroll between pointer moves changes which row sits under the pointer: clear the stale row target.
        store.HandleFileScroll(120);
        Assert.True(store.IsDraggingEntries);
        Assert.Null(store.DragHoverPath);
        Assert.Null(store.DragTargetPath);
        Assert.Equal(DragTargetKind.None, store.DragTargetKind);
        Assert.Equal("", store.RowDragClass(projects));
        // The next explicit target update revalidates normally.
        Assert.True(store.UpdateEntryDragTarget(projects, true));
        Assert.Equal(DragTargetKind.FolderRow, store.DragTargetKind);
        Assert.Equal(projects, store.DragTargetPath);
        Assert.Equal(" is-drop-target", store.RowDragClass(projects));
    }

    [Fact]
    public async Task HeadlessDrag_AutoScrollNearBottom_ScrollsAndTargetsRowAccurately()
    {
        using var ws = new TempWorkspace("ui-drag-autoscroll");
        string big = ws.Dir("big");
        for (int i = 0; i < 140; i++) ws.Write($"big/file-{i:000}.txt", "x" + i);
        string targetFolder = ws.Dir("big/zzz-target");
        ws.Dir("big/zzzz-after");
        using var store = NewStore();
        store.ToggleFoldersFirst(); // folders are no longer pinned first: zzz-target sorts last among names
        using var app = await StartAsync(store, big, height: 860);
        app.Pump(4);
        Assert.True(store.IsFileWindowed);

        string firstId = "row-" + RowIndex(store, "file-000.txt");
        app.Click(app.RequireById(firstId));
        app.Pump(2);
        Assert.Equal("file-000.txt", store.SelectedEntries().Single().Name);
        var from = Center(app, firstId);
        var scrollEl = app.Descendants().First(e => e.HasClass("file-scroll"));
        var scrollRect = scrollEl.BoundingRect;
        var edge = P(scrollRect.X + scrollRect.Width / 2, scrollRect.Y + scrollRect.Height - 5);

        PointerDown(app, from);
        PointerMove(app, P(from.X, from.Y + 10));
        app.Pump(1);
        Assert.True(store.IsDraggingEntries);
        double last = -1;
        int stable = 0;
        for (int i = 0; i < 90; i++)
        {
            PointerMove(app, edge);
            app.Pump(1);
            double now = store.FileScrollOffsetY;
            if (now <= last + 0.1) stable++; else stable = 0;
            last = now;
            if (stable >= 2) break;
        }
        Assert.True(store.DragAutoScrollCount > 0, "auto-scroll never stepped");
        Assert.True(store.FileScrollOffsetY > 500, $"expected scrolled list, offset={store.FileScrollOffsetY}");
        Assert.True(store.IsDraggingEntries);
        app.Pump(2);

        int targetIndex = RowIndex(store, "zzz-target");
        var targetEl = app.RequireById("row-" + targetIndex);
        Assert.True(targetEl.BoundingRect.Height > 0);
        var targetCenter = targetEl.BoundingRect.Center;
        PointerMove(app, targetCenter);
        app.Pump(2);
        Assert.Equal(targetFolder, store.DragTargetPath);
        Assert.Equal(DragTargetKind.FolderRow, store.DragTargetKind);
        Assert.True(targetEl.HasClass("is-drop-target"));

        PointerUp(app, targetCenter);
        Assert.True(app.WaitUntil(() => File.Exists(Path.Combine(targetFolder, "file-000.txt")) && !File.Exists(Path.Combine(big, "file-000.txt")) && !store.IsDraggingEntries && store.HistoryEntries.Count > 0));
        app.Pump(3);
        Assert.False(File.Exists(Path.Combine(big, "file-000.txt")));
        Assert.Null(app.FindById("drag-ghost"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public async Task HeadlessDrag_ArchiveCrumbsAndVirtualBreadcrumbs_HaveNoDropTargets()
    {
        using var ws = new TempWorkspace("ui-crumb-virtual");
        string zip = ws.PathOf("Bundle.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            var folder = archive.CreateEntry("Folder/");
            _ = folder;
            var inner = archive.CreateEntry("Folder/inner.txt");
            using var writer = new StreamWriter(inner.Open());
            writer.Write("x");
        }
        using var store = NewStore();
        Assert.True(await store.OpenArchiveAsync(zip));
        Assert.True(store.IsArchiveView);
        using var app = HeadlessApp.Start(store);
        app.Pump(4);
        // Virtual archive breadcrumb buttons carry no drop attributes, so entry drags cannot target them.
        Assert.DoesNotContain(app.Descendants(), e => e.GetAttribute("data-crumb-index") is not null);
        Assert.Null(app.Descendants().FirstOrDefault(e => e.HasClass("is-drop-target")));
        Assert.Equal(0, app.ErrorCount);
    }

    // ---- B: External Explorer drop-in ------------------------------------------------------------------

    [Fact]
    public void ExternalDropPaths_Normalize_TrimsDedupesRejectsUnsupportedAndCaps()
    {
        using var ws = new TempWorkspace("ext-normalize");
        string dir = ws.Dir("Source Dir");
        string file = ws.PathOf("Source Dir/报告 一.txt");
        ws.Write("Source Dir/报告 一.txt", "x");
        string[] result = ExternalDropPaths.Normalize(
        [
            null,
            "",
            "   ",
            "relative\\a.txt",
            "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
            "  " + file + "  ",
            file,
            dir + "\\",
            dir,
            ws.PathOf("Source Dir/😀 空格.txt"),
        ]);
        Assert.Equal([file, dir, ws.PathOf("Source Dir/😀 空格.txt")], result);
        Assert.Empty(ExternalDropPaths.Normalize(null));
        Assert.Empty(ExternalDropPaths.Normalize([null, "", "relative.txt"], 10));
        Assert.Empty(ExternalDropPaths.Normalize([file], 0));

        string[] many = Enumerable.Range(0, 300).Select(i => Path.Combine(dir, $"f{i:000}.txt")).ToArray();
        Assert.Equal(256, ExternalDropPaths.Normalize(many).Length);
        Assert.Equal(256, ExternalDropPaths.Normalize(many, 9999).Length);
        string[] five = ExternalDropPaths.Normalize(many, 5);
        Assert.Equal(5, five.Length);
        Assert.Equal(many.Take(5), five);
    }

    [Fact]
    public async Task ExternalDrop_CopyFilesToastUndoRedoAndTaskCenter()
    {
        using var ws = new TempWorkspace("ext-files");
        string target = ws.Dir("incoming");
        string srcA = ws.PathOf("outside/报告 一.txt");
        string srcB = ws.PathOf("outside/another file.txt");
        ws.Write("outside/报告 一.txt", "报告内容");
        ws.Write("outside/another file.txt", "second");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(target));

        Assert.True(await store.ImportExternalDropAsync([srcA, srcB], target));
        string destA = Path.Combine(target, "报告 一.txt");
        string destB = Path.Combine(target, "another file.txt");
        Assert.True(File.Exists(destA));
        Assert.True(File.Exists(destB));
        Assert.Equal("报告内容", File.ReadAllText(destA));
        Assert.Equal("second", File.ReadAllText(destB));
        // External sources are never moved or deleted.
        Assert.True(File.Exists(srcA));
        Assert.True(File.Exists(srcB));
        Assert.Equal("已复制 2 项", store.Notice.Peek()?.Text);
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);
        Assert.Equal(OperationKind.Copy, store.HistoryEntries[0].Kind);
        Assert.Contains(store.TaskHistory, t => t.KindLabel == "复制" && t.Status == OperationTaskStatus.Completed);
        Assert.Equal(destA, store.SelectedEntries().Single().Path);

        await store.UndoAsync();
        Assert.False(File.Exists(destA));
        Assert.False(File.Exists(destB));
        Assert.True(File.Exists(srcA));
        Assert.True(store.CanRedo);
        Assert.True(await store.RedoAsync());
        Assert.True(File.Exists(destA));
        Assert.True(File.Exists(destB));
        Assert.Equal("报告内容", File.ReadAllText(destA));
    }

    [Fact]
    public async Task ExternalDrop_CopyFolderRecursive_ConflictRenameFolderAndFile()
    {
        using var ws = new TempWorkspace("ext-folder");
        string target = ws.Dir("target");
        ws.Dir("target/Photos");
        ws.Write("target/Photos/existing.txt", "keep");
        ws.Write("source/Photos/inside.txt", "inside");
        ws.Write("source/Photos/sub/deep.txt", "deep");
        ws.Write("target/alpha.txt", "old");
        ws.Write("source/misc/alpha.txt", "new");
        string photos = ws.PathOf("source/Photos");
        string alpha = ws.PathOf("source/misc/alpha.txt");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(target));

        Assert.True(await store.ImportExternalDropAsync([photos], target));
        string copiedDir = Path.Combine(target, "Photos - Copy");
        Assert.True(Directory.Exists(copiedDir));
        Assert.Equal("inside", File.ReadAllText(Path.Combine(copiedDir, "inside.txt")));
        Assert.Equal("deep", File.ReadAllText(Path.Combine(copiedDir, "sub", "deep.txt")));
        Assert.Equal("keep", File.ReadAllText(ws.PathOf("target/Photos/existing.txt")));
        Assert.True(Directory.Exists(photos));
        Assert.Equal("已复制 1 项", store.Notice.Peek()?.Text);
        await store.UndoAsync();
        Assert.False(Directory.Exists(copiedDir));
        Assert.True(Directory.Exists(ws.PathOf("target/Photos")));
        Assert.True(await store.RedoAsync());
        Assert.Equal("deep", File.ReadAllText(Path.Combine(copiedDir, "sub", "deep.txt")));

        Assert.True(await store.ImportExternalDropAsync([alpha], target));
        Assert.Equal("old", File.ReadAllText(ws.PathOf("target/alpha.txt")));
        Assert.Equal("new", File.ReadAllText(Path.Combine(target, "alpha - Copy.txt")));
        Assert.Equal("new", File.ReadAllText(alpha));
        await store.UndoAsync();
        Assert.False(File.Exists(Path.Combine(target, "alpha - Copy.txt")));
        Assert.Equal("old", File.ReadAllText(ws.PathOf("target/alpha.txt")));
    }

    [Fact]
    public async Task ExternalDrop_HandlePaths_UsesCurrentRealFolderThenFallbackLastRealTab()
    {
        using var ws = new TempWorkspace("ext-handle");
        string realA = ws.Dir("A");
        string realB = ws.Dir("B");
        string src = ws.PathOf("outside/drop me.txt");
        ws.Write("outside/drop me.txt", "payload");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(realA));
        Assert.True(store.TryResolveExternalDropTarget(out string current));
        Assert.Equal(realA, current);

        // Current real folder wins.
        Assert.True(await store.HandleExternalDropPathsAsync([src]));
        string first = Path.Combine(realA, "drop me.txt");
        Assert.True(File.Exists(first));
        Assert.Equal("payload", File.ReadAllText(first));
        Assert.True(File.Exists(src));
        await store.UndoAsync();
        Assert.False(File.Exists(first));

        // Virtual home view falls back to the last real folder (tab 0) and records a pending selection there.
        await store.NewTabAsync(Locations.Home);
        Assert.True(store.IsHome);
        Assert.True(store.TryResolveExternalDropTarget(out string fallback));
        Assert.Equal(realA, fallback);
        Assert.True(await store.HandleExternalDropPathsAsync([src]));
        Assert.True(File.Exists(first));
        Assert.True(store.IsHome); // external drop never navigates away from home
        Assert.True(store.HasPendingTabDrop(0));
        Assert.Equal(first, store.PendingTabDropSelection(0));
        await store.SwitchTabAsync(0);
        Assert.Equal(0, store.ActiveTab.Peek());
        Assert.False(store.HasPendingTabDrop(0));
        Assert.Equal(first, store.SelectedEntries().Single().Path);

        // Navigating to another real folder updates the remembered fallback.
        Assert.True(await store.NavigateAsync(realB));
        Assert.True(store.TryResolveExternalDropTarget(out current));
        Assert.Equal(realB, current);
        await store.NewTabAsync(Locations.Home);
        Assert.True(store.IsHome);
        Assert.True(store.TryResolveExternalDropTarget(out fallback));
        Assert.Equal(realB, fallback);
        Assert.True(await store.HandleExternalDropPathsAsync([src]));
        Assert.True(File.Exists(Path.Combine(realB, "drop me.txt")));
    }

    [Fact]
    public async Task ExternalDrop_NoRealFolderAnywhere_RejectsWithNotice()
    {
        using var ws = new TempWorkspace("ext-no-target");
        string src = ws.PathOf("outside/x.txt");
        ws.Write("outside/x.txt", "x");
        using var store = NewStore();
        Assert.True(store.IsHome);
        Assert.False(store.TryResolveExternalDropTarget(out _, out string error));
        Assert.Contains("真实文件夹", error);
        store.DismissNotice();
        Assert.False(await store.HandleExternalDropPathsAsync([src]));
        Assert.Contains("真实文件夹", store.Notice.Peek()?.Text);
        Assert.True(File.Exists(src));
        Assert.Empty(store.TaskHistory);
        Assert.False(store.CanUndo);
    }

    [Fact]
    public async Task ExternalDrop_RejectsSourceFolderContainingOrEqualToTarget()
    {
        using var ws = new TempWorkspace("ext-ancestor");
        string sourceDir = ws.Dir("parent");
        string target = ws.Dir("parent/child");
        ws.Write("parent/top.txt", "top");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(target));
        store.DismissNotice();
        Assert.False(await store.ImportExternalDropAsync([sourceDir], target));
        Assert.Contains("自身或子文件夹", store.Notice.Peek()?.Text);
        Assert.Empty(Directory.GetFileSystemEntries(target));
        Assert.Empty(store.TaskHistory);
        Assert.False(store.CanUndo);

        // Source == target directory is the same rejection.
        store.DismissNotice();
        Assert.False(await store.ImportExternalDropAsync([target], target));
        Assert.Contains("自身或子文件夹", store.Notice.Peek()?.Text);
        Assert.Empty(Directory.GetFileSystemEntries(target));
        Assert.True(Directory.Exists(ws.PathOf("parent")));
        Assert.True(File.Exists(ws.PathOf("parent/top.txt")));
    }

    [Fact]
    public async Task ExternalDrop_RejectsUnwritableTargetViaProbe()
    {
        using var ws = new TempWorkspace("ext-unwritable");
        string target = ws.Dir("locked");
        string src = ws.PathOf("outside/file.txt");
        ws.Write("outside/file.txt", "x");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(target));
        store.ExternalDropWritableCheck = _ => false;
        store.DismissNotice();
        Assert.False(await store.ImportExternalDropAsync([src], target));
        Assert.Contains("不可写", store.Notice.Peek()?.Text);
        Assert.False(File.Exists(Path.Combine(target, "file.txt")));
        Assert.Empty(store.TaskHistory);
        Assert.False(store.CanUndo);

        store.ExternalDropWritableCheck = _ => true;
        Assert.True(await store.ImportExternalDropAsync([src], target));
        Assert.True(File.Exists(Path.Combine(target, "file.txt")));
    }

    [Fact]
    public async Task ExternalDrop_RejectsVirtualAndMissingTargets()
    {
        using var ws = new TempWorkspace("ext-target-invalid");
        string src = ws.PathOf("outside/file.txt");
        ws.Write("outside/file.txt", "x");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(ws.Dir("real")));
        foreach (string bad in new[] { Locations.Home, Locations.Recycle, Locations.LibraryLocation("documents"), "", ws.PathOf("missing-dir") })
        {
            store.DismissNotice();
            Assert.False(await store.ImportExternalDropAsync([src], bad));
            Assert.NotNull(store.Notice.Peek());
            Assert.False(store.CanUndo);
            Assert.Empty(store.TaskHistory);
        }
        Assert.True(File.Exists(src));
    }

    [Fact]
    public async Task ExternalDrop_SkipsInvalidPaths_EmptySetRejected()
    {
        using var ws = new TempWorkspace("ext-invalid-paths");
        string target = ws.Dir("target");
        string good = ws.PathOf("outside/good.txt");
        ws.Write("outside/good.txt", "ok");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(target));

        store.DismissNotice();
        Assert.False(await store.ImportExternalDropAsync([], target));
        Assert.Contains("没有可复制", store.Notice.Peek()?.Text);
        Assert.False(await store.ImportExternalDropAsync([null, "", "relative\\a.txt", "::{bad}", ws.PathOf("outside/nope.txt")], target));
        Assert.Contains("没有可复制", store.Notice.Peek()?.Text);
        Assert.Empty(store.TaskHistory);
        Assert.False(store.CanUndo);

        // Mix of valid and unsupported paths copies only the valid ones (bounded, unsupported entries skipped).
        Assert.True(await store.ImportExternalDropAsync([null, "relative.txt", ws.PathOf("outside/nope.txt"), good, good], target));
        Assert.True(File.Exists(Path.Combine(target, "good.txt")));
        Assert.Equal("已复制 1 项", store.Notice.Peek()?.Text);
        Assert.Single(store.TaskHistory);
    }

    [Fact]
    public async Task ExternalDrop_SameFolderCopy_CreatesCopySuffixAndUndo()
    {
        using var ws = new TempWorkspace("ext-same-folder");
        string target = ws.Dir("data");
        string src = ws.PathOf("data/same.txt");
        ws.Write("data/same.txt", "same");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(target));
        Assert.True(await store.ImportExternalDropAsync([src], target));
        string copy = Path.Combine(target, "same - Copy.txt");
        Assert.True(File.Exists(copy));
        Assert.Equal("same", File.ReadAllText(copy));
        Assert.Equal("same", File.ReadAllText(src));
        Assert.Equal(copy, store.SelectedEntries().Single().Path);
        await store.UndoAsync();
        Assert.False(File.Exists(copy));
        Assert.True(File.Exists(src));
        Assert.True(await store.RedoAsync());
        Assert.True(File.Exists(copy));
    }

    // ---- B: WM_DROPFILES parser + native window bridge --------------------------------------------------

    [Fact]
    public void WindowDropTarget_ReadDropFiles_ParsesUnicodeSpacesCjkAndCapsLimit()
    {
        if (!OperatingSystem.IsWindows()) return;
        string[] names = [@"C:\测试 目录\文件 一.txt", @"C:\a b\c.txt", @"C:\emoji 😀\x.txt"];
        IntPtr hDrop = WindowDropTarget.CreateDropHandle(names);
        Assert.NotEqual(IntPtr.Zero, hDrop);
        Assert.Equal(names, WindowDropTarget.ReadDropFiles(hDrop));

        Assert.Empty(WindowDropTarget.ReadDropFiles(IntPtr.Zero));
        IntPtr empty = WindowDropTarget.CreateDropHandle([]);
        if (empty != IntPtr.Zero) Assert.Empty(WindowDropTarget.ReadDropFiles(empty));

        string[] many = Enumerable.Range(0, 300).Select(i => $@"C:\bulk\f{i:000}.txt").ToArray();
        string[] read = WindowDropTarget.ReadDropFiles(WindowDropTarget.CreateDropHandle(many));
        Assert.Equal(256, read.Length);
        Assert.Equal(many[0], read[0]);
        Assert.Equal(many[255], read[255]);
        Assert.Equal(10, WindowDropTarget.ReadDropFiles(WindowDropTarget.CreateDropHandle(many), 10).Length);
        Assert.True(WindowDropTarget.IsDropMessage(0x0233));
        Assert.False(WindowDropTarget.IsDropMessage(0x0201));
    }

    [Fact]
    public void WindowDropTarget_Native_AttachDeliversDropAndDetachesSafely()
    {
        if (!OperatingSystem.IsWindows()) return;
        IntPtr hwnd = CreateWindowExW(0, "STATIC", "awaf-drop-test", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Assert.NotEqual(IntPtr.Zero, hwnd);
        try
        {
            string? received = null;
            using (var target = new WindowDropTarget(hwnd, paths => received = paths.Single()))
            {
                Assert.True(target.Attach(), target.AttachError);
                Assert.True(target.IsAttached);
                Assert.True(target.Attach()); // idempotent
                string dropped = @"C:\测试 目录\拖入 文件.txt";
                IntPtr hDrop = WindowDropTarget.CreateDropHandle([dropped]);
                Assert.NotEqual(IntPtr.Zero, hDrop);
                SendMessageW(hwnd, WindowDropTarget.WmDropFiles, hDrop, IntPtr.Zero);
                Assert.Equal(dropped, received);
                target.Dispose();
                Assert.False(target.IsAttached);
                Assert.False(target.Attach());
                target.Dispose(); // idempotent
            }
            // A second bridge on the same live window can attach again and detach cleanly.
            using (var again = new WindowDropTarget(hwnd, _ => { }))
            {
                Assert.True(again.Attach());
                Assert.True(again.IsAttached);
                if (again.UsesComCtlSubclass) Assert.True(again.IsAttached);
            }
        }
        finally
        {
            DestroyWindow(hwnd);
        }

        // Invalid/zero handles fall back silently instead of throwing.
        using var zero = new WindowDropTarget(IntPtr.Zero, _ => { });
        Assert.False(zero.Attach());
        Assert.False(zero.IsAttached);
        zero.Dispose();
        using var invalid = new WindowDropTarget(new IntPtr(0x12345), _ => { });
        Assert.False(invalid.Attach());
    }

    [Fact]
    public void ExternalDropBridge_HeadlessStoreNeverAttaches_AndEnsureDisposeAreSafe()
    {
        using var ws = new TempWorkspace("ext-bridge-headless");
        using var store = NewStore();
        Assert.False(store.IsExternalDropBridgeAttached);
        Assert.Equal(IntPtr.Zero, store.ExternalDropWindowHandle);
        Assert.False(store.EnsureExternalDropBridge());
        Assert.False(store.IsExternalDropBridgeAttached);
        store.DisposeExternalDropBridge();
        store.DisposeExternalDropBridge();
        Assert.False(store.IsExternalDropBridgeAttached);
    }

    // ---- Native test window helpers ---------------------------------------------------------------------

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowExW(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
