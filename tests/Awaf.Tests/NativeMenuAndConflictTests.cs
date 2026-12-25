using Awaf.App;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class NativeMenuAndConflictTests
{
    static AwafStore NewStore()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false);
    }

    static FileEntry Row(AwafStore store, string name) =>
        store.CurrentRows.First(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    static int RowIndex(AwafStore store, string name) =>
        store.CurrentRows.Select((e, i) => (e, i)).First(x => string.Equals(x.e.Name, name, StringComparison.OrdinalIgnoreCase)).i;

    static string RowId(AwafStore store, string name) => "row-" + RowIndex(store, name);

    static void Send(HeadlessApp app, RawPointerEventType type, Point p, PointerButtons changed, PointerButtons buttons, KeyModifiers mods = KeyModifiers.None)
    {
        app.Window.SendPointer(new RawPointerEvent(type, PointerType.Mouse, 1, p, changed, buttons, mods, TimeSpan.Zero, 0.5f, 0, 0));
    }

    static Point P(double x, double y) => new((float)x, (float)y);

    static void PointerDown(HeadlessApp app, Point p)
    {
        Send(app, RawPointerEventType.Move, p, PointerButtons.None, PointerButtons.None);
        Send(app, RawPointerEventType.Down, p, PointerButtons.Left, PointerButtons.Left);
        app.Pump(1);
    }

    static void PointerMove(HeadlessApp app, Point p)
    {
        Send(app, RawPointerEventType.Move, p, PointerButtons.None, PointerButtons.Left);
        app.Pump(1);
    }

    static void PointerUp(HeadlessApp app, Point p)
    {
        Send(app, RawPointerEventType.Up, p, PointerButtons.Left, PointerButtons.None);
        app.Pump(2);
    }

    static void AwaitUi(HeadlessApp app, Task task, int timeoutMs = 10000)
    {
        app.WaitUntil(() => task.IsCompleted, timeoutMs);
        Assert.True(task.IsCompleted, "UI-thread operation did not complete");
        task.GetAwaiter().GetResult();
    }

    // ---- Core conflict resolution ----------------------------------------------------------------------

    [Fact]
    public async Task Core_CopyConflict_ReplaceSkipRename()
    {
        using var ws = new TempWorkspace("core-conflict-copy");
        ws.Write("src/a.txt", "new");
        string dest = ws.Dir("dest");
        ws.Write("dest/a.txt", "old");
        var ops = new FileOperationService();

        var skipped = await ops.CopyAsync([ws.PathOf("src/a.txt")], dest, conflictResolver: (_, _) => Task.FromResult(FileConflictDecision.Skip));
        Assert.True(skipped.Succeeded);
        Assert.Empty(skipped.Items);
        Assert.Equal(1, skipped.Skipped);
        Assert.Equal("old", File.ReadAllText(Path.Combine(dest, "a.txt")));

        var renamed = await ops.CopyAsync([ws.PathOf("src/a.txt")], dest, conflictResolver: (_, _) => Task.FromResult(FileConflictDecision.Rename));
        Assert.True(renamed.Succeeded);
        Assert.Equal(Path.Combine(dest, "a - Copy.txt"), renamed.Items[0].Destination);
        Assert.False(renamed.Items[0].Overwritten);
        Assert.Equal("old", File.ReadAllText(Path.Combine(dest, "a.txt")));

        var replaced = await ops.CopyAsync([ws.PathOf("src/a.txt")], dest, conflictResolver: (_, _) => Task.FromResult(FileConflictDecision.Replace));
        Assert.True(replaced.Succeeded);
        Assert.True(replaced.Items[0].Overwritten);
        Assert.Equal(Path.Combine(dest, "a.txt"), replaced.Items[0].Destination);
        Assert.Equal("new", File.ReadAllText(Path.Combine(dest, "a.txt")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(dest, ".awaf-copy-*"));
    }

    [Fact]
    public async Task Core_CopyDirectoryReplace_MergesAndOverwritesConflictingFiles()
    {
        using var ws = new TempWorkspace("core-conflict-dir");
        ws.Write("src/Dir/a.txt", "new-a");
        ws.Write("src/Dir/sub/b.txt", "new-b");
        string dest = ws.Dir("dest");
        ws.Write("dest/Dir/a.txt", "old-a");
        ws.Write("dest/Dir/keep.txt", "keep");
        var ops = new FileOperationService();

        var result = await ops.CopyAsync([ws.PathOf("src/Dir")], dest, conflictResolver: (_, _) => Task.FromResult(FileConflictDecision.Replace));
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal("new-a", File.ReadAllText(Path.Combine(dest, "Dir", "a.txt")));
        Assert.Equal("new-b", File.ReadAllText(Path.Combine(dest, "Dir", "sub", "b.txt")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(dest, "Dir", "keep.txt")));
    }

    [Fact]
    public async Task Core_MoveConflict_ReplaceOverwritesFile()
    {
        using var ws = new TempWorkspace("core-conflict-move");
        ws.Write("src/a.txt", "new");
        string dest = ws.Dir("dest");
        ws.Write("dest/a.txt", "old");
        var ops = new FileOperationService();

        var result = await ops.MoveAsync([ws.PathOf("src/a.txt")], dest, conflictResolver: (_, _) => Task.FromResult(FileConflictDecision.Replace));
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.True(result.Items[0].Overwritten);
        Assert.False(File.Exists(ws.PathOf("src/a.txt")));
        Assert.Equal("new", File.ReadAllText(Path.Combine(dest, "a.txt")));
    }

    // ---- Store/UI conflict dialog ----------------------------------------------------------------------

    [Fact]
    public void PasteConflict_PromptsReplaceSkipKeepBoth_AndReplaceOverwrites()
    {
        using var ws = new TempWorkspace("ui-conflict-paste");
        string src = ws.Dir("src");
        string dest = ws.Dir("dest");
        ws.Write("src/a.txt", "new");
        ws.Write("dest/a.txt", "old");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(src));
        app.Pump(3);
        Assert.True(store.SelectPath(ws.PathOf("src/a.txt")));
        app.Pump(2);
        store.CopySelection(false);
        Assert.True(app.Navigate(dest));
        app.Pump(3);

        _ = store.PasteAsync();
        Assert.True(app.WaitUntil(() => store.Dialog.Peek()?.Kind == DialogKind.Conflict && app.FindById("conflict-replace") is not null));
        app.Pump(2);
        Assert.NotNull(app.FindById("conflict-skip"));
        Assert.NotNull(app.FindById("conflict-rename"));
        Assert.NotNull(app.FindById("conflict-apply-all"));
        Assert.Equal("old", File.ReadAllText(Path.Combine(dest, "a.txt")));

        app.Click(app.RequireById("conflict-replace"));
        Assert.True(app.WaitUntil(() => store.TaskHistory.Any(t => t.Status == OperationTaskStatus.Completed)));
        app.Pump(3);
        Assert.Equal("new", File.ReadAllText(Path.Combine(dest, "a.txt")));
        Assert.Null(store.Dialog.Peek());
        Assert.Contains("覆盖", store.Notice.Peek()?.Text ?? "");
        Assert.False(store.CanUndo);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void PasteConflict_ApplyToAll_SkipsEveryConflict()
    {
        using var ws = new TempWorkspace("ui-conflict-all");
        string src = ws.Dir("src");
        string dest = ws.Dir("dest");
        ws.Write("src/a.txt", "new-a");
        ws.Write("src/b.txt", "new-b");
        ws.Write("dest/a.txt", "old-a");
        ws.Write("dest/b.txt", "old-b");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(src));
        app.Pump(3);
        Assert.True(store.SelectPath(ws.PathOf("src/a.txt")));
        store.SelectAll();
        app.Pump(2);
        store.CopySelection(false);
        Assert.True(app.Navigate(dest));
        app.Pump(3);

        _ = store.PasteAsync();
        Assert.True(app.WaitUntil(() => store.Dialog.Peek()?.Kind == DialogKind.Conflict && app.FindById("conflict-apply-all") is not null));
        app.Pump(2);
        app.Click(app.RequireById("conflict-apply-all"));
        app.Pump(2);
        app.Click(app.RequireById("conflict-skip"));
        Assert.True(app.WaitUntil(() => store.TaskHistory.Any(t => t.Status == OperationTaskStatus.Completed)));
        app.Pump(3);
        Assert.Equal("old-a", File.ReadAllText(Path.Combine(dest, "a.txt")));
        Assert.Equal("old-b", File.ReadAllText(Path.Combine(dest, "b.txt")));
        Assert.Contains("跳过 2", store.Notice.Peek()?.Text ?? "");
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void DragDropConflict_PromptsAndKeepsBoth_WhenRenameChosen()
    {
        using var ws = new TempWorkspace("ui-conflict-drop");
        string data = ws.Dir("data");
        string target = ws.Dir("data/Target");
        ws.Write("data/Alpha.txt", "source");
        ws.Write("data/Target/Alpha.txt", "existing");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        var alpha = Row(store, "Alpha.txt");

        _ = store.DropEntriesOnFolderAsync([alpha], target, copy: true);
        Assert.True(app.WaitUntil(() => store.Dialog.Peek()?.Kind == DialogKind.Conflict && app.FindById("conflict-rename") is not null));
        app.Pump(2);
        app.Click(app.RequireById("conflict-rename"));
        Assert.True(app.WaitUntil(() => File.Exists(Path.Combine(target, "Alpha - Copy.txt")) && !store.ActiveTasks.Any()));
        app.Pump(3);
        Assert.Equal("existing", File.ReadAllText(Path.Combine(target, "Alpha.txt")));
        Assert.Equal("source", File.ReadAllText(Path.Combine(target, "Alpha - Copy.txt")));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void PasteConflict_CancelDialog_CancelsOperation()
    {
        using var ws = new TempWorkspace("ui-conflict-cancel");
        string src = ws.Dir("src");
        string dest = ws.Dir("dest");
        ws.Write("src/a.txt", "new");
        ws.Write("dest/a.txt", "old");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(src));
        app.Pump(3);
        Assert.True(store.SelectPath(ws.PathOf("src/a.txt")));
        store.CopySelection(false);
        Assert.True(app.Navigate(dest));
        app.Pump(3);

        _ = store.PasteAsync();
        Assert.True(app.WaitUntil(() => store.Dialog.Peek()?.Kind == DialogKind.Conflict));
        app.Pump(2);
        store.CancelConflictDialog();
        Assert.True(app.WaitUntil(() => store.TaskHistory.Any(t => t.Status == OperationTaskStatus.Cancelled)));
        app.Pump(3);
        Assert.Equal("old", File.ReadAllText(Path.Combine(dest, "a.txt")));
        Assert.Null(store.Dialog.Peek());
        Assert.Equal(0, app.ErrorCount);
    }

    // ---- Cross-partition / multi-view drop & place menus ------------------------------------------------

    [Fact]
    public async Task DropPathTarget_SidebarPinnedFolder_AcceptsDragMoveAndUndo()
    {
        using var ws = new TempWorkspace("drop-path-pinned");
        string data = ws.Dir("data");
        string target = ws.Dir("target");
        ws.Write("data/Alpha.txt", "alpha");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);
        store.PinFavorite(target);
        app.Pump(3);
        var alpha = Row(store, "Alpha.txt");
        store.SelectPath(alpha.Path);
        app.Pump(2);
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        Assert.True(store.UpdateEntryDragPath(target));
        Assert.Equal(DragTargetKind.DropPath, store.DragTargetKind);
        Assert.Equal(target, store.DragTargetPath);
        Assert.Equal(" is-drop-target", store.DropZoneClass(target));
        Assert.Contains("移动 1 项", store.DragHint);

        // The pinned sidebar row carries the generic drop-path attribute and highlight class.
        app.Pump(2);
        var pinned = app.Descendants().First(e => string.Equals(e.GetAttribute("data-drop-path"), target, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("is-drop-target", pinned.ClassName ?? "");

        AwaitUi(app, store.CompleteDropAsync());
        Assert.True(app.WaitUntil(() => store.ActiveTasks.Count == 0 && File.Exists(Path.Combine(target, "Alpha.txt"))));
        app.Pump(3);
        Assert.False(File.Exists(ws.PathOf("data/Alpha.txt")));
        AwaitUi(app, store.UndoAsync());
        app.Pump(2);
        Assert.True(File.Exists(ws.PathOf("data/Alpha.txt")));
        Assert.False(File.Exists(Path.Combine(target, "Alpha.txt")));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void HeadlessDrag_RowToSidebarPinnedFolder_MovesThroughPointerDrop()
    {
        using var ws = new TempWorkspace("ui-drop-pinned");
        string data = ws.Dir("data");
        string target = ws.Dir("target");
        ws.Write("data/Alpha.txt", "alpha");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, height: 1200);
        Assert.True(app.Navigate(data));
        app.Pump(4);
        store.PinFavorite(target);
        app.Pump(3);
        app.Click(app.RequireById(RowId(store, "Alpha.txt")));
        app.Pump(2);
        Assert.Equal("Alpha.txt", store.SelectedEntries().Single().Name);
        var from = app.RequireById(RowId(store, "Alpha.txt")).BoundingRect.Center;
        var pinned = app.Descendants().First(e => string.Equals(e.GetAttribute("data-drop-path"), target, StringComparison.OrdinalIgnoreCase));
        var to = pinned.BoundingRect.Center;
        PointerDown(app, from);
        for (int i = 1; i <= 4; i++)
        {
            double t = i / 4.0;
            PointerMove(app, P(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t));
        }
        app.Pump(2);
        Assert.True(store.IsDraggingEntries);
        Assert.True(store.DragTargetKind == DragTargetKind.DropPath, $"target={store.DragTargetKind} block={store.DragBlock} hint={store.DragHint} from={from} to={to} rect={pinned.BoundingRect} pinnedClass={pinned.ClassName}");
        Assert.Equal(target, store.DragTargetPath);
        PointerUp(app, to);
        Assert.True(app.WaitUntil(() => File.Exists(Path.Combine(target, "Alpha.txt")) && !store.IsDraggingEntries && store.ActiveTasks.Count == 0));
        app.Pump(3);
        Assert.False(File.Exists(ws.PathOf("data/Alpha.txt")));
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(target, "Alpha.txt")));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void SidebarAndHomeDropZones_ExposeDropPathAttributes_AndPlaceContextMenu()
    {
        using var ws = new TempWorkspace("place-menu");
        string data = ws.Dir("data");
        string target = ws.Dir("target");
        ws.Write("data/Alpha.txt", "alpha");
        using var store = NewStore();
        store.PinFavorite(target);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);
        var places = ShellPlaces.GetQuickPlaces();
        Assert.NotEmpty(places);
        Assert.True(app.FindById("fav-" + places[0].Id) is not null);
        Assert.Equal(places[0].Path, app.RequireById("fav-" + places[0].Id).GetAttribute("data-drop-path"));

        // Right-clicking a sidebar place opens the native-style place menu.
        app.RightClick(app.RequireById("fav-" + places[0].Id));
        app.Pump(3);
        Assert.Equal(ContextMenuScope.Place, store.ContextMenu.Peek()?.Scope);
        Assert.NotNull(app.FindById("place-open"));
        Assert.NotNull(app.FindById("place-open-tab"));
        Assert.NotNull(app.FindById("place-paste"));
        Assert.NotNull(app.FindById("place-terminal"));
        Assert.NotNull(app.FindById("place-pin"));
        Assert.NotNull(app.FindById("place-properties"));
        store.CloseContextMenu();
        app.Pump(2);

        // Paste into a folder through the place menu (no navigation required).
        Assert.True(store.SelectPath(ws.PathOf("data/Alpha.txt")));
        app.Pump(2);
        store.CopySelection(false);
        store.OpenPlaceContextMenu(target, 40, 40);
        app.Pump(3);
        Assert.NotNull(app.FindById("place-paste"));
        app.Click(app.RequireById("place-paste"));
        Assert.True(app.WaitUntil(() => File.Exists(Path.Combine(target, "Alpha.txt")) && store.HistoryEntries.Count > 0 && !store.ActiveTasks.Any()));
        app.Pump(3);
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(target, "Alpha.txt")));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public async Task ColumnsView_RowsAndPanes_AreDragSourcesAndDropZones()
    {
        using var ws = new TempWorkspace("columns-drag");
        string data = ws.Dir("data");
        string projects = ws.Dir("data/Projects");
        ws.Write("data/Alpha.txt", "alpha");
        ws.Write("data/Projects/inside.txt", "inside");
        using var store = NewStore();
        store.SetViewMode(ViewMode.Columns);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);
        store.SelectPath(ws.PathOf("data/Projects"));
        app.Pump(3);
        Assert.True(app.WaitUntil(() => store.PendingColumnLoad.IsCompleted && store.Columns.Peek().Panes.Count > 0));
        app.Pump(4);
        Assert.NotNull(app.FindById("column-1"));
        Assert.Equal(projects, app.RequireById("column-1").GetAttribute("data-drop-path"));
        var childRow = app.FindById("column-1-row-0");
        Assert.NotNull(childRow);
        Assert.Equal(Path.Combine(projects, "inside.txt"), childRow!.GetAttribute("data-row-path"));

        // Store-level drag from column-0 file onto the Projects column target.
        var alpha = Row(store, "Alpha.txt");
        store.SelectPath(alpha.Path);
        app.Pump(2);
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        Assert.True(store.UpdateEntryDragPath(projects));
        Assert.Equal(DragTargetKind.DropPath, store.DragTargetKind);
        Assert.Equal(" is-drop-target", store.DropZoneClass(projects));
        AwaitUi(app, store.CompleteDropAsync());
        Assert.True(app.WaitUntil(() => File.Exists(Path.Combine(projects, "Alpha.txt")) && store.ActiveTasks.Count == 0));
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
    }

    // ---- Native-style context menu actions --------------------------------------------------------------

    [Fact]
    public void ContextMenu_EntryAndBackground_ExposeNativeActions()
    {
        using var ws = new TempWorkspace("native-menu");
        string data = ws.Dir("data");
        ws.Dir("data/Folder");
        ws.Write("data/Alpha.txt", "alpha");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);

        // File entry menu: Open with, Send to, quoted copy-as-path, Properties.
        app.RightClick(app.RequireById(RowId(store, "Alpha.txt")));
        app.Pump(3);
        Assert.NotNull(app.FindById("ctx-open-with"));
        Assert.NotNull(app.FindById("ctx-send-desktop"));
        Assert.NotNull(app.FindById("ctx-send-documents"));
        Assert.NotNull(app.FindById("ctx-send-downloads"));
        Assert.NotNull(app.FindById("ctx-copy-path"));
        Assert.NotNull(app.FindById("ctx-copy-path-quoted"));
        Assert.NotNull(app.FindById("ctx-properties"));
        store.CloseContextMenu();
        app.Pump(2);

        // Folder entry menu exposes paste-into and pin.
        app.RightClick(app.RequireById(RowId(store, "Folder")));
        app.Pump(3);
        Assert.NotNull(app.FindById("ctx-paste-into"));
        Assert.NotNull(app.FindById("ctx-pin"));
        store.CloseContextMenu();
        app.Pump(2);

        // Background menu exposes Explorer-style View / Sort / Properties.
        store.OpenBackgroundContextMenu(60, 60);
        app.Pump(3);
        Assert.NotNull(app.FindById("bg-view-details"));
        Assert.NotNull(app.FindById("bg-view-icons"));
        Assert.NotNull(app.FindById("bg-view-list"));
        Assert.NotNull(app.FindById("bg-view-photos"));
        Assert.NotNull(app.FindById("bg-view-columns"));
        Assert.NotNull(app.FindById("bg-sort-name"));
        Assert.NotNull(app.FindById("bg-sort-modified"));
        Assert.NotNull(app.FindById("bg-sort-type"));
        Assert.NotNull(app.FindById("bg-sort-size"));
        Assert.NotNull(app.FindById("bg-sort-toggle"));
        Assert.NotNull(app.FindById("bg-properties"));
        app.Click(app.RequireById("bg-view-icons"));
        app.Pump(3);
        Assert.Equal(ViewMode.Icons, store.ViewMode.Peek());

        store.OpenBackgroundContextMenu(60, 60);
        app.Pump(3);
        app.Click(app.RequireById("bg-sort-size"));
        app.Pump(3);
        Assert.Equal(SortColumn.Size, store.SortColumn.Peek());

        // Copy as path (quoted) puts a quoted path on the clipboard seam via selected entries.
        Assert.True(store.SelectPath(ws.PathOf("data/Alpha.txt")));
        app.Pump(2);
        store.CopyQuotedPathToClipboard(ws.PathOf("data/Alpha.txt"));
        app.Pump(2);
        Assert.Equal(0, app.ErrorCount);
    }
}
