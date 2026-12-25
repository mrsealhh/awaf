using Awaf.App;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class DragShortcutTests
{
    static AwafStore NewStore()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, autoLoad: false);
    }

    static Point P(double x, double y) => new((float)x, (float)y);

    static FileEntry Entry(string path) =>
        new(path, Path.GetFileName(path), null, false, false, false, false, 0, DateTime.MinValue, DateTime.MinValue, FileKind.Other);

    static int RowIndex(AwafStore store, string name) =>
        store.CurrentRows.Select((e, i) => (e, i)).First(x => string.Equals(x.e.Name, name, StringComparison.OrdinalIgnoreCase)).i;

    static Point Center(HeadlessApp app, string id) => app.RequireById(id).BoundingRect.Center;

    static void Send(HeadlessApp app, RawPointerEventType type, Point p, PointerButtons changed, PointerButtons buttons, KeyModifiers mods = KeyModifiers.None)
    {
        app.Window.SendPointer(new RawPointerEvent(type, PointerType.Mouse, 1, p, changed, buttons, mods, TimeSpan.Zero, 0.5f, 0, 0));
    }

    static void PointerDown(HeadlessApp app, Point p, KeyModifiers mods)
    {
        Send(app, RawPointerEventType.Move, p, PointerButtons.None, PointerButtons.None, mods);
        Send(app, RawPointerEventType.Down, p, PointerButtons.Left, PointerButtons.Left, mods);
        app.Pump(1);
    }

    static void PointerMove(HeadlessApp app, Point p, KeyModifiers mods)
    {
        Send(app, RawPointerEventType.Move, p, PointerButtons.None, PointerButtons.Left, mods);
        app.Pump(1);
    }

    static void PointerUp(HeadlessApp app, Point p, KeyModifiers mods)
    {
        Send(app, RawPointerEventType.Up, p, PointerButtons.Left, PointerButtons.None, mods);
        app.Pump(2);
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
        ws.Write("root/Data/Alpha.txt", "alpha");
        ws.Write("root/Data/Projects/inside.txt", "inside");
        return data;
    }

    // ---- Headless Alt+drag through the real UI views ---------------------------------------------------

    [Theory]
    [InlineData(ViewMode.Details, "row-")]
    [InlineData(ViewMode.List, "list-item-")]
    [InlineData(ViewMode.Icons, "icon-")]
    [InlineData(ViewMode.Photos, "photo-")]
    [InlineData(ViewMode.Columns, "column-0-row-")]
    public async Task AltDragHeadless_FolderRow_CreatesShortcutWithUndoRedo(ViewMode mode, string idPrefix)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ws = new TempWorkspace("alt-drag-" + mode);
        string data = MakeData(ws);
        string source = ws.PathOf("root/Data/Alpha.txt");
        string projects = ws.PathOf("root/Data/Projects");
        string shortcut = Path.Combine(projects, "Alpha.txt - 快捷方式.lnk");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, height: 900);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        store.SetViewMode(mode);
        app.Pump(4);

        string sourceId = idPrefix + RowIndex(store, "Alpha.txt");
        string targetId = idPrefix + RowIndex(store, "Projects");
        app.Click(app.RequireById(sourceId));
        app.Pump(2);
        Assert.Equal("Alpha.txt", store.SelectedEntries().Single().Name);
        var from = Center(app, sourceId);
        var to = Center(app, targetId);

        PointerDown(app, from, KeyModifiers.Alt);
        PointerMove(app, P(from.X, from.Y - 12), KeyModifiers.Alt);
        PointerMove(app, to, KeyModifiers.Alt);
        app.Pump(2);
        Assert.True(store.IsDraggingEntries);
        Assert.True(store.DragShortcut);
        Assert.False(store.DragCopy);
        Assert.Equal(projects, store.DragTargetPath);
        Assert.Contains("创建快捷方式", store.DragHint);

        PointerUp(app, to, KeyModifiers.Alt);
        Assert.True(app.WaitUntil(() => File.Exists(shortcut) && !store.IsDraggingEntries && store.HistoryEntries.Count > 0));
        app.Pump(3);
        Assert.True(new FileInfo(shortcut).Length > 0);
        Assert.Equal(PathUtil.NormalizeOrThrow(source), ShortcutService.TryReadShortcutTarget(shortcut));
        Assert.True(File.Exists(source));
        Assert.Equal("alpha", File.ReadAllText(source));
        Assert.Equal(OperationKind.Shortcut, store.HistoryEntries[0].Kind);
        Assert.Contains("已创建 1 个快捷方式", store.Notice.Peek()?.Text ?? "");
        Assert.Equal(0, app.ErrorCount);

        AwaitUi(app, store.UndoAsync());
        app.Pump(3);
        Assert.False(File.Exists(shortcut));
        Assert.True(File.Exists(source));
        Assert.True(store.CanRedo);

        Task<bool> redo = store.RedoAsync();
        AwaitUi(app, redo);
        Assert.True(await redo);
        app.Pump(3);
        Assert.True(File.Exists(shortcut));
        Assert.Equal(PathUtil.NormalizeOrThrow(source), ShortcutService.TryReadShortcutTarget(shortcut));
        Assert.Equal(0, app.ErrorCount);
    }

    // ---- Dual pane cross-pane Alt+drag -------------------------------------------------------------------

    [Fact]
    public async Task AltDragHeadless_SecondarySourceOntoPrimaryFolder_CreatesShortcut()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ws = new TempWorkspace("alt-drag-dual");
        string left = ws.Dir("left");
        string right = ws.Dir("right");
        string projects = ws.Dir("left/Projects");
        string source = ws.Write("right/Alpha.txt", "alpha");
        string shortcut = Path.Combine(projects, "Alpha.txt - 快捷方式.lnk");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, height: 900);
        Assert.True(app.Navigate(left));
        app.Pump(3);
        store.SetDualPaneEnabled(true);
        Task nav = store.NavigateSecondaryAsync(right);
        AwaitUi(app, nav);
        app.Pump(4);
        Assert.True(store.DualPaneEnabled.Peek());
        Assert.NotNull(app.FindById("dual-pane"));

        int alphaIndex = store.SecondaryRows.Select((e, i) => (e, i)).First(x => x.e.Name == "Alpha.txt").i;
        string secondarySourceId = "secondary-row-" + alphaIndex;
        string primaryTargetId = "row-" + RowIndex(store, "Projects");
        app.Click(app.RequireById(secondarySourceId));
        app.Pump(3);
        Assert.True(store.IsSecondaryActive);
        Assert.Equal("Alpha.txt", store.SecondarySelectedEntries().Single().Name);
        var from = Center(app, secondarySourceId);
        var to = Center(app, primaryTargetId);

        PointerDown(app, from, KeyModifiers.Alt);
        PointerMove(app, P(from.X, from.Y - 12), KeyModifiers.Alt);
        PointerMove(app, to, KeyModifiers.Alt);
        app.Pump(2);
        Assert.True(store.IsDraggingEntries);
        Assert.True(store.DragShortcut);
        Assert.Equal(projects, store.DragTargetPath);
        Assert.Contains("创建快捷方式", store.DragHint);

        PointerUp(app, to, KeyModifiers.Alt);
        Assert.True(app.WaitUntil(() => File.Exists(shortcut) && !store.IsDraggingEntries && store.HistoryEntries.Count > 0));
        app.Pump(3);
        Assert.Equal(PathUtil.NormalizeOrThrow(source), ShortcutService.TryReadShortcutTarget(shortcut));
        Assert.True(File.Exists(source));
        Assert.Equal(OperationKind.Shortcut, store.HistoryEntries[0].Kind);
        Assert.Equal(0, app.ErrorCount);
    }

    // ---- Shortcut target types, same-folder and conflict naming -----------------------------------------

    [Fact]
    public async Task AltDrop_SameFolderAndDirectoryTargets_CreateLnkWithoutChangingSources()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ws = new TempWorkspace("alt-drop-kinds");
        string data = MakeData(ws);
        string dest = ws.Dir("dest");
        string source = ws.PathOf("root/Data/Alpha.txt");
        string folder = ws.PathOf("root/Data/Projects");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        // Same-folder Alt drop is allowed (normally a move within the same folder is a no-op).
        var alpha = store.CurrentRows.First(e => e.Name == "Alpha.txt");
        Task<bool> sameFolder = store.DropEntriesOnFolderAsync([alpha], data, copy: false, shortcut: true);
        AwaitUi(app, sameFolder);
        Assert.True(await sameFolder);
        app.Pump(3);
        string sameLnk = Path.Combine(data, "Alpha.txt - 快捷方式.lnk");
        Assert.True(File.Exists(sameLnk));
        Assert.Equal(PathUtil.NormalizeOrThrow(source), ShortcutService.TryReadShortcutTarget(sameLnk));
        Assert.True(File.Exists(source));
        Assert.Equal(OperationKind.Shortcut, store.HistoryEntries[0].Kind);

        // Directory targets get a shortcut file; the directory itself is untouched.
        var projects = store.CurrentRows.First(e => e.Name == "Projects");
        Task<bool> dirDrop = store.DropEntriesOnFolderAsync([projects], dest, copy: false, shortcut: true);
        AwaitUi(app, dirDrop);
        Assert.True(await dirDrop);
        app.Pump(3);
        string dirLnk = Path.Combine(dest, "Projects - 快捷方式.lnk");
        Assert.True(File.Exists(dirLnk));
        Assert.Equal(PathUtil.NormalizeOrThrow(folder), ShortcutService.TryReadShortcutTarget(dirLnk));
        Assert.True(Directory.Exists(folder));
        Assert.True(File.Exists(Path.Combine(folder, "inside.txt")));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public async Task AltDrop_ConflictNaming_SkipsExistingShortcutFilesAndDirectories()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ws = new TempWorkspace("alt-drop-conflict");
        string data = MakeData(ws);
        string dest = ws.Dir("dest");
        string source = ws.PathOf("root/Data/Alpha.txt");
        string existing = Path.Combine(dest, "Alpha.txt - 快捷方式.lnk");
        string existingDir = Path.Combine(dest, "Alpha.txt - 快捷方式 (2).lnk");
        File.WriteAllText(existing, "keep-existing");
        Directory.CreateDirectory(existingDir);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        var alpha = store.CurrentRows.First(e => e.Name == "Alpha.txt");

        Task<bool> first = store.DropEntriesOnFolderAsync([alpha], dest, copy: false, shortcut: true);
        AwaitUi(app, first);
        Assert.True(await first);
        app.Pump(3);
        string lnk3 = Path.Combine(dest, "Alpha.txt - 快捷方式 (3).lnk");
        Assert.True(File.Exists(lnk3));
        Assert.Equal(PathUtil.NormalizeOrThrow(source), ShortcutService.TryReadShortcutTarget(lnk3));
        Assert.Equal("keep-existing", File.ReadAllText(existing));
        Assert.True(Directory.Exists(existingDir));

        Task<bool> second = store.DropEntriesOnFolderAsync([alpha], dest, copy: false, shortcut: true);
        AwaitUi(app, second);
        Assert.True(await second);
        app.Pump(3);
        string lnk4 = Path.Combine(dest, "Alpha.txt - 快捷方式 (4).lnk");
        Assert.True(File.Exists(lnk4));
        Assert.Equal(PathUtil.NormalizeOrThrow(source), ShortcutService.TryReadShortcutTarget(lnk4));
        Assert.Equal("keep-existing", File.ReadAllText(existing));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public async Task AltDrop_OnSidebarTab_CreatesShortcutInTabFolder()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ws = new TempWorkspace("alt-drop-tab");
        string data = MakeData(ws);
        string dest = ws.Dir("dest");
        string source = ws.PathOf("root/Data/Alpha.txt");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(dest));
        app.Pump(3);
        // Tab 0 points at dest; a new active tab at data keeps source items selected while dropping onto tab 0.
        Task newTab = store.NewTabAsync(data);
        AwaitUi(app, newTab);
        app.Pump(3);
        Assert.Equal(2, store.Tabs.Count);
        Assert.Equal(data, store.CurrentFolder);
        store.SelectPath(source);
        app.Pump(2);
        var alpha = store.SelectedEntries().Single();
        Task<bool> drop = store.DropEntriesOnTabAsync([alpha], 0, copy: false, shortcut: true);
        AwaitUi(app, drop);
        Assert.True(await drop);
        app.Pump(3);
        string lnk = Path.Combine(dest, "Alpha.txt - 快捷方式.lnk");
        Assert.True(File.Exists(lnk));
        Assert.Equal(PathUtil.NormalizeOrThrow(source), ShortcutService.TryReadShortcutTarget(lnk));
        Assert.True(File.Exists(source));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public async Task AltDrop_RejectsVirtualMissingDriveRootSelfAndInvalidTargets()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ws = new TempWorkspace("alt-drop-invalid");
        string data = MakeData(ws);
        string dest = ws.Dir("dest");
        string source = ws.PathOf("root/Data/Alpha.txt");
        string missing = ws.PathOf("root/Data/missing.txt");
        string projects = ws.PathOf("root/Data/Projects");
        string driveRoot = Path.GetPathRoot(source) ?? "";
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        store.DismissNotice();
        Assert.False(await store.DropEntriesOnFolderAsync([Entry(Locations.Home)], dest, copy: false, shortcut: true));
        Assert.Contains("虚拟", store.Notice.Peek()?.Text ?? "");

        store.DismissNotice();
        Assert.False(await store.DropEntriesOnFolderAsync([Entry(Locations.ArchiveLocation(ws.PathOf("bundle.zip")))], dest, copy: false, shortcut: true));
        Assert.Contains("虚拟", store.Notice.Peek()?.Text ?? "");

        store.DismissNotice();
        Assert.False(await store.DropEntriesOnFolderAsync([Entry(missing)], dest, copy: false, shortcut: true));
        Assert.Contains("找不到", store.Notice.Peek()?.Text ?? "");

        store.DismissNotice();
        Assert.False(await store.DropEntriesOnFolderAsync([Entry(driveRoot)], dest, copy: false, shortcut: true));
        Assert.Contains("驱动器", store.Notice.Peek()?.Text ?? "");

        // A folder cannot receive a shortcut to itself or inside itself.
        store.DismissNotice();
        Assert.False(await store.DropEntriesOnFolderAsync([Entry(projects)], projects, copy: false, shortcut: true));
        Assert.Contains("自身或子文件夹", store.Notice.Peek()?.Text ?? "");

        store.DismissNotice();
        Assert.False(await store.DropEntriesOnFolderAsync([Entry(source)], Locations.Home, copy: false, shortcut: true));
        Assert.NotEmpty(store.Notice.Peek()?.Text ?? "");

        store.DismissNotice();
        Assert.False(await store.DropEntriesOnFolderAsync([Entry(source)], ws.PathOf("dest/missing"), copy: false, shortcut: true));
        Assert.Contains("不存在", store.Notice.Peek()?.Text ?? "");

        store.DismissNotice();
        Assert.False(await store.DropEntriesOnFolderAsync([], dest, copy: false, shortcut: true));
        Assert.Contains("没有可拖放", store.Notice.Peek()?.Text ?? "");

        Assert.Empty(Directory.EnumerateFileSystemEntries(dest));
        Assert.True(File.Exists(source));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public async Task AltDrag_Cancel_DoesNotCreateShortcutOrHistory()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ws = new TempWorkspace("alt-drag-cancel");
        string data = MakeData(ws);
        string projects = ws.PathOf("root/Data/Projects");
        string shortcut = Path.Combine(projects, "Alpha.txt - 快捷方式.lnk");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, height: 900);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        var alpha = store.CurrentRows.First(e => e.Name == "Alpha.txt");
        store.SelectPath(alpha.Path);
        app.Pump(2);
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10), KeyModifiers.Alt));
        Assert.True(store.UpdateEntryDragTarget(projects, true, KeyModifiers.Alt));
        Assert.True(store.DragShortcut);
        Assert.True(store.CancelDrag());
        Assert.False(store.IsDraggingEntries);
        Assert.False(await store.CompleteDropAsync());
        app.Pump(2);
        Assert.False(File.Exists(shortcut));
        Assert.False(store.CanUndo);
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.Equal(0, app.ErrorCount);
    }
}
