using System.IO.Compression;
using Awaf.App;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class DragDropTests
{
    static AwafStore NewStore(string? settingsPath = null, bool persist = false, bool restoreSession = false, string? indexDirectory = null)
    {
        // Clear xUnit/thread-local dispatchers so stale headless hosts never capture state writes.
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: persist, settingsPath: settingsPath, restoreSession: restoreSession, autoLoad: false, indexDirectory: indexDirectory);
    }

    static string SettingsPath(TempWorkspace ws)
    {
        ws.Dir("profile");
        return ws.PathOf("profile/settings.json");
    }

    static void ClearSources(AwafStore store, string id)
    {
        while (store.GetLibrary(id) is { } lib && lib.Directories.Count > 0)
            Assert.True(store.RemoveLibraryDirectoryAt(id, 0));
    }

    static FileEntry Row(AwafStore store, string name) =>
        store.CurrentRows.First(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    static int RowIndex(AwafStore store, string name) =>
        store.CurrentRows.Select((e, i) => (e, i)).First(x => string.Equals(x.e.Name, name, StringComparison.OrdinalIgnoreCase)).i;

    static string RowId(AwafStore store, string name) => "row-" + RowIndex(store, name);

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
        app.Pump(1);
    }

    static void PointerUp(HeadlessApp app, Point p, KeyModifiers mods = KeyModifiers.None)
    {
        Send(app, RawPointerEventType.Up, p, PointerButtons.Left, PointerButtons.None, mods);
        app.Pump(2);
    }

    static void DragBetween(HeadlessApp app, Point from, Point to, KeyModifiers mods = KeyModifiers.None)
    {
        PointerDown(app, from, mods);
        for (int i = 1; i <= 4; i++)
        {
            double t = i / 4.0;
            PointerMove(app, P(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t), mods);
        }
        PointerUp(app, to, mods);
    }

    static bool Exists(HeadlessApp app, string className) => app.Descendants().Any(e => e.Classes.Contains(className));

    static async Task<HeadlessApp> StartAsync(AwafStore store, string data, int height = 900)
    {
        var app = HeadlessApp.Start(store, height: height);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        return app;
    }

    /// <summary>Pumps headless frames until a store UI-thread operation completes, then unwraps it.</summary>
    static void AwaitUi(HeadlessApp app, Task task, int timeoutMs = 10000)
    {
        app.WaitUntil(() => task.IsCompleted, timeoutMs);
        Assert.True(task.IsCompleted, "UI-thread operation did not complete");
        task.GetAwaiter().GetResult();
    }

    /// <summary>Archive, Projects folders sort first; files Alpha.txt, Beta.txt follow.</summary>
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

    // ---- Store / queue / undo semantics -----------------------------------------------------------------

    [Fact]
    public async Task DropMove_OnFolderRow_QueuesTaskPushesUndoAndUndoRedoRestores()
    {
        using var ws = new TempWorkspace("drop-move");
        string data = MakeData(ws);
        string target = ws.PathOf("root/Data/Projects");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));

        var entry = Row(store, "Alpha.txt");
        Assert.True(await store.DropEntriesOnFolderAsync([entry], target, copy: false));

        Assert.False(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.True(File.Exists(Path.Combine(target, "Alpha.txt")));
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(target, "Alpha.txt")));
        Assert.True(store.CanUndo);
        Assert.Equal(OperationKind.Move, store.HistoryEntries[0].Kind);
        Assert.Equal("已移动 1 项", store.Notice.Peek()?.Text);
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);
        Assert.Contains(store.TaskHistory, t => t.KindLabel == "移动" && t.Status == OperationTaskStatus.Completed);
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "Projects");

        await store.UndoAsync();
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.False(File.Exists(Path.Combine(target, "Alpha.txt")));
        Assert.True(store.CanRedo);

        Assert.True(await store.RedoAsync());
        Assert.False(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.True(File.Exists(Path.Combine(target, "Alpha.txt")));
    }

    [Fact]
    public async Task DropCopy_CreatesDuplicate_UndoRemovesCopy_RedoRecreates()
    {
        using var ws = new TempWorkspace("drop-copy");
        string data = MakeData(ws);
        string target = ws.PathOf("root/Data/Archive");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));

        var entry = Row(store, "Beta.txt");
        Assert.True(await store.DropEntriesOnFolderAsync([entry], target, copy: true));

        Assert.True(File.Exists(ws.PathOf("root/Data/Beta.txt")));
        Assert.True(File.Exists(Path.Combine(target, "Beta.txt")));
        Assert.Equal("beta", File.ReadAllText(Path.Combine(target, "Beta.txt")));
        Assert.Null(store.Clipboard);
        Assert.Equal(OperationKind.Copy, store.HistoryEntries[0].Kind);
        Assert.Contains(store.TaskHistory, t => t.KindLabel == "复制" && t.Status == OperationTaskStatus.Completed);
        Assert.Equal("已复制 1 项", store.Notice.Peek()?.Text);

        await store.UndoAsync();
        Assert.True(File.Exists(ws.PathOf("root/Data/Beta.txt")));
        Assert.False(File.Exists(Path.Combine(target, "Beta.txt")));

        Assert.True(await store.RedoAsync());
        Assert.True(File.Exists(ws.PathOf("root/Data/Beta.txt")));
        Assert.True(File.Exists(Path.Combine(target, "Beta.txt")));
    }

    [Fact]
    public async Task DropMove_SameParentFolder_IsNoOpWithNoticeAndNoQueue()
    {
        using var ws = new TempWorkspace("drop-same");
        string data = MakeData(ws);
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        store.DismissNotice();

        var entry = Row(store, "Alpha.txt");
        Assert.False(await store.DropEntriesOnFolderAsync([entry], data, copy: false));

        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.False(store.CanUndo);
        Assert.Empty(store.TaskHistory);
        Assert.Contains("无需移动", store.Notice.Peek()?.Text);
    }

    [Fact]
    public async Task DropCopy_SameParentFolder_CreatesCopySuffixAndUndo()
    {
        using var ws = new TempWorkspace("drop-same-copy");
        string data = MakeData(ws);
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));

        var entry = Row(store, "Alpha.txt");
        Assert.True(await store.DropEntriesOnFolderAsync([entry], data, copy: true));

        string copy = Path.Combine(data, "Alpha - Copy.txt");
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.True(File.Exists(copy));
        Assert.Equal("alpha", File.ReadAllText(copy));

        // A second copy uses the next copy-style suffix instead of overwriting.
        Assert.True(await store.DropEntriesOnFolderAsync([entry], data, copy: true));
        Assert.True(File.Exists(Path.Combine(data, "Alpha - Copy (2).txt")));

        await store.UndoAsync();
        Assert.False(File.Exists(Path.Combine(data, "Alpha - Copy (2).txt")));
        Assert.True(File.Exists(copy));
        await store.UndoAsync();
        Assert.False(File.Exists(copy));
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
    }

    [Fact]
    public async Task DropOntoSelfOrDescendant_IsRejectedWithNoticeAndNoQueue()
    {
        using var ws = new TempWorkspace("drop-self");
        string data = MakeData(ws);
        string projects = ws.PathOf("root/Data/Projects");
        string nested = ws.Dir("root/Data/Projects/Nested");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));

        var folder = Row(store, "Projects");
        store.DismissNotice();
        Assert.False(await store.DropEntriesOnFolderAsync([folder], projects, copy: false));
        Assert.Contains("自身或子文件夹", store.Notice.Peek()?.Text);
        Assert.True(Directory.Exists(nested));

        Assert.False(await store.DropEntriesOnFolderAsync([folder], nested, copy: true));
        Assert.Contains("复制到它自身或子文件夹", store.Notice.Peek()?.Text);
        Assert.True(Directory.Exists(projects));
        Assert.False(store.CanUndo);
        Assert.Empty(store.TaskHistory);
    }

    [Fact]
    public async Task DropMultipleSelection_MoveThenCopy_WithUndo()
    {
        using var ws = new TempWorkspace("drop-multi");
        string data = MakeData(ws);
        string archive = ws.PathOf("root/Data/Archive");
        string projects = ws.PathOf("root/Data/Projects");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));

        var entries = new[] { Row(store, "Alpha.txt"), Row(store, "Beta.txt") };
        Assert.True(await store.DropEntriesOnFolderAsync(entries, archive, copy: true));
        Assert.True(File.Exists(Path.Combine(archive, "Alpha.txt")));
        Assert.True(File.Exists(Path.Combine(archive, "Beta.txt")));
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        await store.UndoAsync();
        Assert.False(File.Exists(Path.Combine(archive, "Alpha.txt")));
        Assert.False(File.Exists(Path.Combine(archive, "Beta.txt")));

        Assert.True(await store.DropEntriesOnFolderAsync(entries, projects, copy: false));
        Assert.False(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.False(File.Exists(ws.PathOf("root/Data/Beta.txt")));
        Assert.True(File.Exists(Path.Combine(projects, "Alpha.txt")));
        Assert.True(File.Exists(Path.Combine(projects, "Beta.txt")));
        Assert.Contains("2 项", store.HistoryEntries[0].Detail);

        await store.UndoAsync();
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.True(File.Exists(ws.PathOf("root/Data/Beta.txt")));
        Assert.False(File.Exists(Path.Combine(projects, "Alpha.txt")));
    }

    [Fact]
    public async Task DropConflict_CopyUsesCopySuffix_MoveUsesNumberSuffix()
    {
        using var ws = new TempWorkspace("drop-conflict");
        string data = ws.Dir("root/Data");
        string target = ws.Dir("root/Data/Target");
        ws.Write("root/Data/Alpha.txt", "source");
        ws.Write("root/Data/Target/Alpha.txt", "existing-copy");
        ws.Write("root/Data/Beta.txt", "source-b");
        ws.Write("root/Data/Target/Beta.txt", "existing-b");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));

        var alpha = Row(store, "Alpha.txt");
        Assert.True(await store.DropEntriesOnFolderAsync([alpha], target, copy: true));
        Assert.Equal("existing-copy", File.ReadAllText(Path.Combine(target, "Alpha.txt")));
        Assert.Equal("source", File.ReadAllText(Path.Combine(target, "Alpha - Copy.txt")));

        var beta = Row(store, "Beta.txt");
        Assert.True(await store.DropEntriesOnFolderAsync([beta], target, copy: false));
        Assert.Equal("existing-b", File.ReadAllText(Path.Combine(target, "Beta.txt")));
        Assert.Equal("source-b", File.ReadAllText(Path.Combine(target, "Beta (2).txt")));
        Assert.False(File.Exists(Path.Combine(data, "Beta.txt")));
    }

    [Fact]
    public async Task DropMixedSameParent_MoveSkipsAlreadyThereItems_AndMissingPathsAreRejected()
    {
        using var ws = new TempWorkspace("drop-mixed");
        string data = ws.Dir("root/Data");
        string target = ws.Dir("root/Data/Target");
        ws.Write("root/Data/Alpha.txt", "a");
        ws.Write("root/Data/Target/Beta.txt", "b");
        using var store = NewStore();

        Assert.True(await store.NavigateAsync(target));
        var betaInTarget = Row(store, "Beta.txt");
        Assert.True(await store.NavigateAsync(data));
        var alpha = Row(store, "Alpha.txt");

        Assert.True(await store.DropEntriesOnFolderAsync([alpha, betaInTarget], target, copy: false));
        Assert.False(File.Exists(Path.Combine(data, "Alpha.txt")));
        Assert.True(File.Exists(Path.Combine(target, "Alpha.txt")));
        Assert.True(File.Exists(Path.Combine(target, "Beta.txt")));

        await store.UndoAsync();
        Assert.True(File.Exists(Path.Combine(data, "Alpha.txt")));
        Assert.True(File.Exists(Path.Combine(target, "Beta.txt")));

        store.DismissNotice();
        Assert.False(await store.DropEntriesOnFolderAsync([alpha], ws.PathOf("root/Data/NoSuchFolder"), copy: false));
        Assert.Contains("目标文件夹不存在", store.Notice.Peek()?.Text);
        File.Delete(ws.PathOf("root/Data/Alpha.txt"));
        int history = store.TaskHistory.Count;
        Assert.False(await store.DropEntriesOnFolderAsync([alpha], target, copy: false));
        Assert.Contains("找不到", store.Notice.Peek()?.Text);
        Assert.Equal(history, store.TaskHistory.Count);
    }

    [Fact]
    public async Task DropInArchiveView_IsBlockedWithNotice_AndRowsNeverArmDrag()
    {
        using var ws = new TempWorkspace("drop-archive");
        string zip = ws.PathOf("Bundle.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("inner.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("archive content");
        }
        using var store = NewStore();
        Assert.True(await store.OpenArchiveAsync(zip));
        Assert.True(store.IsArchiveView);
        string target = ws.Dir("out");
        store.DismissNotice();

        var entries = store.CurrentRows.ToArray();
        Assert.NotEmpty(entries);
        Assert.False(await store.DropEntriesOnFolderAsync(entries, target, copy: false));
        Assert.Contains("只读", store.Notice.Peek()?.Text);
        Assert.Empty(Directory.GetFileSystemEntries(target));
        Assert.Empty(store.TaskHistory);
        Assert.Empty(store.HistoryEntries);

        store.SelectPath(entries[0].Path);
        store.ArmEntryDrag(entries[0], P(10, 10), 1);
        store.HandlePointerMove(P(40, 40), PointerButtons.Left);
        Assert.False(store.IsDraggingEntries);
        Assert.False(store.BeginEntryDrag(entries[0], P(10, 10)));
    }

    [Fact]
    public async Task DropFromLibraryViewSource_RealPathsCanBeCopiedToRealFolder()
    {
        using var ws = new TempWorkspace("drop-library");
        string docs = ws.Dir("DocsA");
        ws.Write("DocsA/alpha.md", "alpha doc");
        string target = ws.Dir("out");
        using var store = NewStore();
        store.SetLibraryEnabled("documents", true);
        ClearSources(store, "documents");
        Assert.True(store.AddLibraryDirectory("documents", docs, out string error), error);
        Assert.True(await store.OpenLibrary("documents"));
        await TempWorkspace.WaitAsync(() =>
        {
            var listing = store.LibraryListing.Peek();
            return store.ActiveLibraryId == "documents" && listing is { Loading: false } &&
                   listing.LoadedAt != DateTime.MinValue && store.Listing.Peek() is { Loading: false, Success: true } &&
                   store.Listing.Peek().Entries.Count > 0;
        });
        Assert.True(store.IsLibraryView);
        var entry = Row(store, "alpha.md");
        Assert.True(Path.IsPathFullyQualified(entry.Path));

        Assert.True(await store.DropEntriesOnFolderAsync([entry], target, copy: true));
        Assert.True(File.Exists(ws.PathOf("DocsA/alpha.md")));
        Assert.True(File.Exists(Path.Combine(target, "alpha.md")));
        Assert.Contains(store.TaskHistory, t => t.KindLabel == "复制" && t.Status == OperationTaskStatus.Completed);
    }

    // ---- Store drag state API --------------------------------------------------------------------------

    [Fact]
    public async Task EntryDrag_UpdatesTargetCopyModifierHintsAndRowClasses()
    {
        using var ws = new TempWorkspace("drag-state");
        string data = MakeData(ws);
        string projects = ws.PathOf("root/Data/Projects");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var file = Row(store, "Alpha.txt");
        store.SelectPath(file.Path);
        int version = store.DragVersion.Peek();

        Assert.True(store.BeginEntryDrag(file, P(10, 10)));
        Assert.True(store.IsDraggingEntries);
        Assert.False(store.IsDraggingTabs);
        Assert.True(store.DragVersion.Peek() > version);
        Assert.Single(store.DragEntries);
        Assert.False(store.DragCopy);
        Assert.Contains("is-drag-source", store.RowDragClass(file.Path));
        Assert.Equal("", store.RowDragClass(projects));

        Assert.True(store.UpdateEntryDragTarget(projects, true, KeyModifiers.None));
        Assert.Equal(projects, store.DragTargetPath);
        Assert.Equal(projects, store.DragHoverPath);
        Assert.True(store.DragTargetValid);
        Assert.Equal(EntryDropBlock.None, store.DragBlock);
        Assert.Contains("移动 1 项", store.DragHint);
        Assert.Contains("is-drop-target", store.RowDragClass(projects));

        int stable = store.DragVersion.Peek();
        Assert.True(store.UpdateEntryDragTarget(projects, true, KeyModifiers.None));
        Assert.Equal(stable, store.DragVersion.Peek());

        Assert.True(store.UpdateEntryDragTarget(projects, true, KeyModifiers.Control));
        Assert.True(store.DragCopy);
        Assert.Contains("复制 1 项", store.DragHint);
        Assert.True(store.DragVersion.Peek() > stable);

        Assert.False(store.UpdateEntryDragTarget(null, false, KeyModifiers.Control));
        Assert.Null(store.DragTargetPath);
        Assert.Null(store.DragHoverPath);
        Assert.Equal(EntryDropBlock.NoTarget, store.DragBlock);
        Assert.Contains("复制", store.DragHint);
        Assert.Equal("", store.RowDragClass(projects));
    }

    [Fact]
    public async Task EntryDrag_HoveringFileRowOrSelfFolder_IsInvalidAndExplainedOnRelease()
    {
        using var ws = new TempWorkspace("drag-invalid");
        string data = MakeData(ws);
        string projects = ws.PathOf("root/Data/Projects");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));

        var alpha = Row(store, "Alpha.txt");
        var beta = Row(store, "Beta.txt");
        store.SelectPath(alpha.Path);
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        Assert.False(store.UpdateEntryDragTarget(beta.Path, hoverIsFolder: false));
        Assert.Null(store.DragTargetPath);
        Assert.Equal(beta.Path, store.DragHoverPath);
        Assert.Equal(EntryDropBlock.NotFolder, store.DragBlock);
        Assert.Contains("is-drop-invalid", store.RowDragClass(beta.Path));
        Assert.Contains("文件夹", store.DragHint);
        store.DismissNotice();
        Assert.False(await store.CompleteDropAsync());
        Assert.False(store.IsDraggingEntries);
        Assert.Contains("只能拖放到文件夹", store.Notice.Peek()?.Text);
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.False(store.CanUndo);

        store.SelectPath(projects);
        Assert.True(store.BeginEntryDrag(Row(store, "Projects"), P(10, 10)));
        Assert.False(store.UpdateEntryDragTarget(projects, hoverIsFolder: true));
        Assert.Equal(EntryDropBlock.SelfOrDescendant, store.DragBlock);
        Assert.Null(store.DragTargetPath);
        Assert.Contains("自身或子文件夹", store.DragHint);
        Assert.Contains("is-drag-source", store.RowDragClass(projects));
        Assert.Contains("is-drop-invalid", store.RowDragClass(projects));
        store.DismissNotice();
        Assert.False(await store.CompleteDropAsync());
        Assert.False(store.IsDraggingEntries);
        Assert.Contains("自身或子文件夹", store.Notice.Peek()?.Text);
        Assert.True(Directory.Exists(projects));
        Assert.False(store.CanUndo);
    }

    [Fact]
    public async Task EntryDrag_ReleaseOnBackground_CancelsSilently_AndCompleteDropWorksForValidTarget()
    {
        using var ws = new TempWorkspace("drag-release");
        string data = MakeData(ws);
        string projects = ws.PathOf("root/Data/Projects");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));

        var alpha = Row(store, "Alpha.txt");
        store.SelectPath(alpha.Path);
        store.DismissNotice();
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        Assert.False(store.UpdateEntryDragTarget(null, false));
        Assert.False(await store.CompleteDropAsync());
        Assert.False(store.IsDraggingEntries);
        Assert.Null(store.Notice.Peek());
        Assert.Equal(default, store.DragPointer.Peek());
        Assert.Equal("", store.DragHint);
        Assert.Empty(store.TaskHistory);
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));

        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        Assert.True(store.UpdateEntryDragTarget(projects, true));
        Assert.True(await store.CompleteDropAsync());
        Assert.False(store.IsDraggingEntries);
        Assert.True(File.Exists(Path.Combine(projects, "Alpha.txt")));
        Assert.False(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
    }

    [Fact]
    public async Task EntryDrag_CancelAndThreshold_ClearsStateSuppressesOneClickAndArmsOnlySelected()
    {
        using var ws = new TempWorkspace("drag-cancel");
        string data = MakeData(ws);
        string projects = ws.PathOf("root/Data/Projects");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var alpha = Row(store, "Alpha.txt");
        var beta = Row(store, "Beta.txt");
        store.SelectPath(alpha.Path);

        // Movement below 6 px keeps the press as a plain click candidate.
        var start = P(100, 100);
        store.ArmEntryDrag(alpha, start, pointerId: 0);
        store.HandlePointerMove(P(start.X + 5, start.Y), PointerButtons.Left);
        Assert.False(store.IsDraggingEntries);
        Assert.True(store.HasPendingDrag);
        store.HandlePointerMove(P(start.X + 6, start.Y), PointerButtons.Left);
        Assert.True(store.IsDraggingEntries);
        Assert.False(store.HasPendingDrag);
        Assert.Single(store.DragEntries);

        // An unselected row never arms a drag.
        store.CancelDrag();
        Assert.False(store.IsDraggingEntries);
        store.ArmEntryDrag(beta, start, pointerId: 0);
        store.HandlePointerMove(P(start.X + 40, start.Y), PointerButtons.Left);
        Assert.False(store.IsDraggingEntries);
        Assert.False(store.HasPendingDrag);

        Assert.True(store.BeginEntryDrag(alpha, start));
        Assert.True(store.UpdateEntryDragTarget(projects, true));
        Assert.True(store.CancelDrag());
        Assert.False(store.IsDraggingEntries);
        Assert.False(store.IsDragging);
        Assert.Null(store.DragTargetPath);
        Assert.Empty(store.DragEntries);
        Assert.Equal(default, store.DragPointer.Peek());
        Assert.False(store.DragTargetValid);
        // The release click after cancel is swallowed exactly once.
        Assert.True(store.ConsumeDragClickSuppression());
        Assert.False(store.ConsumeDragClickSuppression());
        Assert.False(store.CancelDrag());
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.False(store.CanUndo);
    }

    [Fact]
    public async Task EntryDrag_IsClearedByViewChangeNavigationAndDispose()
    {
        using var ws = new TempWorkspace("drag-clear");
        string data = MakeData(ws);
        string projects = ws.PathOf("root/Data/Projects");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var alpha = Row(store, "Alpha.txt");
        store.SelectPath(alpha.Path);

        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        Assert.True(store.UpdateEntryDragTarget(projects, true));
        store.SetViewMode(ViewMode.List);
        Assert.False(store.IsDraggingEntries);
        Assert.Null(store.DragTargetPath);
        Assert.Equal("", store.RowDragClass(alpha.Path));

        store.SetViewMode(ViewMode.Details);
        Assert.True(await store.NavigateAsync(projects));
        var inner = Row(store, "inside.txt");
        store.SelectPath(inner.Path);
        Assert.True(store.BeginEntryDrag(inner, P(10, 10)));
        Assert.True(await store.NavigateAsync(data));
        Assert.False(store.IsDraggingEntries);
        Assert.Null(store.DragTargetPath);
        Assert.Equal("", store.RowDragClass(inner.Path));

        var alphaRow = Row(store, "Alpha.txt");
        store.SelectPath(alphaRow.Path);
        Assert.True(store.BeginEntryDrag(alphaRow, P(10, 10)));
        store.Dispose();
        Assert.False(store.IsDraggingEntries);
        Assert.False(store.IsDraggingTabs);
        Assert.Empty(store.DragEntries);
        Assert.Null(store.DragTargetPath);
        Assert.Equal(default, store.DragPointer.Peek());
    }

    // ---- Tab reorder API -------------------------------------------------------------------------------

    [Fact]
    public async Task MoveTab_ReordersTabsRemapsActiveIndexPersistsAndRestoresSession()
    {
        using var ws = new TempWorkspace("tab-move");
        string d1 = ws.Dir("one");
        string d2 = ws.Dir("two");
        string d3 = ws.Dir("three");
        string settings = SettingsPath(ws);
        using (var store = NewStore(settingsPath: settings, persist: true))
        {
            Assert.True(await store.NavigateAsync(d1));
            await store.NewTabAsync(d2);
            await store.NewTabAsync(d3);
            Assert.Equal(3, store.Tabs.Count);
            Assert.Equal(2, store.ActiveTab.Peek());
            int version = store.TabsVersion.Peek();

            Assert.True(store.MoveTab(0, 2));
            Assert.True(store.TabsVersion.Peek() > version);
            Assert.Equal([d2, d3, d1], store.Tabs.Select(t => t.Location));
            // The active tab (d3) stays active at its remapped index.
            Assert.Equal(1, store.ActiveTab.Peek());
            Assert.Equal(d3, store.ActiveTabModel.Location);

            var saved = SettingsStore.Load(settings);
            Assert.Equal([d2, d3, d1], saved.Tabs.Select(t => t.Path));
            Assert.Equal(1, saved.ActiveTab);
        }

        using var restored = NewStore(settingsPath: settings, persist: true, restoreSession: true);
        Assert.Equal([d2, d3, d1], restored.Tabs.Select(t => t.Location));
        Assert.Equal(1, restored.ActiveTab.Peek());
        Assert.Equal(d3, restored.ActiveTabModel.Location);
    }

    [Fact]
    public async Task MoveTab_InvalidOrSameIndices_AndSingleTab_AreNoOps()
    {
        using var ws = new TempWorkspace("tab-invalid");
        string d1 = ws.Dir("one");
        string d2 = ws.Dir("two");
        string settings = SettingsPath(ws);
        using var store = NewStore(settingsPath: settings, persist: true);
        Assert.True(await store.NavigateAsync(d1));
        await store.NewTabAsync(d2);
        int version = store.TabsVersion.Peek();
        store.Persist();
        string before = File.ReadAllText(settings);

        Assert.False(store.MoveTab(-1, 0));
        Assert.False(store.MoveTab(0, 2));
        Assert.False(store.MoveTab(2, 0));
        Assert.False(store.MoveTab(1, 1));
        Assert.Equal(version, store.TabsVersion.Peek());
        Assert.Equal([d1, d2], store.Tabs.Select(t => t.Location));
        Assert.Equal(1, store.ActiveTab.Peek());
        Assert.Equal(before, File.ReadAllText(settings));

        Assert.True(store.MoveTab(1, 0));
        Assert.Equal([d2, d1], store.Tabs.Select(t => t.Location));
        // Active tab d2 moved from 1 to 0.
        Assert.Equal(0, store.ActiveTab.Peek());
        Assert.Equal(d2, store.ActiveTabModel.Location);
    }

    [Fact]
    public async Task TabDrag_LiveReorderActiveTabFollows_CompletePersistsAndRestores()
    {
        using var ws = new TempWorkspace("tab-drag");
        string d1 = ws.Dir("one");
        string d2 = ws.Dir("two");
        string d3 = ws.Dir("three");
        string settings = SettingsPath(ws);
        using (var store = NewStore(settingsPath: settings, persist: true))
        {
            Assert.True(await store.NavigateAsync(d1));
            await store.NewTabAsync(d2);
            await store.NewTabAsync(d3);
            await store.SwitchTabAsync(0);
            Assert.Equal(0, store.ActiveTab.Peek());
            Assert.Equal(d1, store.ActiveTabModel.Location);

            int version = store.DragVersion.Peek();
            Assert.True(store.BeginTabDrag(0, P(20, 30)));
            Assert.True(store.IsDraggingTabs);
            Assert.False(store.IsDraggingEntries);
            Assert.Equal(0, store.TabDragIndex);
            Assert.Equal(store.Tabs[0].Title, store.TabDragTitle);
            Assert.True(store.DragVersion.Peek() > version);
            Assert.True(store.UpdateTabDrag(2));
            Assert.False(store.UpdateTabDrag(2));

            // Live order changed; the dragged active tab followed from index 0 to index 2.
            Assert.Equal([d2, d3, d1], store.Tabs.Select(t => t.Location));
            Assert.Equal(2, store.TabDragIndex);
            Assert.Equal(2, store.ActiveTab.Peek());
            Assert.Equal(d1, store.ActiveTabModel.Location);
            // Persistence waits for drop: the file on disk is still the pre-drag order.
            Assert.Equal([d1, d2, d3], SettingsStore.Load(settings).Tabs.Select(t => t.Path));

            Assert.True(store.CompleteTabDrag());
            Assert.False(store.IsDraggingTabs);
            Assert.Equal(-1, store.TabDragIndex);
            Assert.Equal(default, store.DragPointer.Peek());
            Assert.True(store.ConsumeDragClickSuppression());
            var saved = SettingsStore.Load(settings);
            Assert.Equal([d2, d3, d1], saved.Tabs.Select(t => t.Path));
            Assert.Equal(2, saved.ActiveTab);
        }

        using var restored = NewStore(settingsPath: settings, persist: true, restoreSession: true);
        Assert.Equal([d2, d3, d1], restored.Tabs.Select(t => t.Location));
        Assert.Equal(2, restored.ActiveTab.Peek());
        Assert.Equal(d1, restored.ActiveTabModel.Location);
    }

    [Fact]
    public async Task TabDrag_MovingNonDraggedTabs_KeepsActiveTabAndRemapsIndex()
    {
        using var ws = new TempWorkspace("tab-drag-active");
        string d1 = ws.Dir("one");
        string d2 = ws.Dir("two");
        string d3 = ws.Dir("three");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(d1));
        await store.NewTabAsync(d2);
        await store.NewTabAsync(d3);
        Assert.Equal(2, store.ActiveTab.Peek());
        var activeTab = store.ActiveTabModel;

        Assert.True(store.BeginTabDrag(0, P(20, 30)));
        Assert.True(store.UpdateTabDrag(2));
        Assert.Equal([d2, d3, d1], store.Tabs.Select(t => t.Location));
        Assert.Same(activeTab, store.ActiveTabModel);
        Assert.Equal(1, store.ActiveTab.Peek());
        Assert.Equal(2, store.TabDragIndex);

        // Reordering the dragged tab again remaps the same active tab to its new index.
        Assert.True(store.UpdateTabDrag(0));
        Assert.Equal([d1, d2, d3], store.Tabs.Select(t => t.Location));
        Assert.Equal(2, store.ActiveTab.Peek());
        Assert.Same(activeTab, store.ActiveTabModel);
        Assert.Equal(0, store.TabDragIndex);
        // The final order equals the original order, so committing reports no change but still ends the drag.
        Assert.False(store.CompleteTabDrag());
        Assert.False(store.IsDraggingTabs);
        Assert.Equal(2, store.ActiveTab.Peek());
    }

    [Fact]
    public async Task TabDrag_CancelRestoresOriginalOrderActiveAndLeavesPersistenceUntouched()
    {
        using var ws = new TempWorkspace("tab-cancel");
        string d1 = ws.Dir("one");
        string d2 = ws.Dir("two");
        string d3 = ws.Dir("three");
        string settings = SettingsPath(ws);
        using var store = NewStore(settingsPath: settings, persist: true);
        Assert.True(await store.NavigateAsync(d1));
        await store.NewTabAsync(d2);
        await store.NewTabAsync(d3);
        await store.SwitchTabAsync(0);
        Assert.Equal(0, store.ActiveTab.Peek());

        Assert.True(store.BeginTabDrag(0, P(20, 30)));
        Assert.True(store.UpdateTabDrag(2));
        Assert.Equal([d2, d3, d1], store.Tabs.Select(t => t.Location));
        Assert.Equal(2, store.ActiveTab.Peek());
        int version = store.TabsVersion.Peek();

        Assert.True(store.CancelTabDrag());
        Assert.False(store.IsDraggingTabs);
        Assert.True(store.TabsVersion.Peek() > version);
        Assert.Equal([d1, d2, d3], store.Tabs.Select(t => t.Location));
        Assert.Equal(0, store.ActiveTab.Peek());
        Assert.Equal(d1, store.ActiveTabModel.Location);
        Assert.True(store.ConsumeDragClickSuppression());
        Assert.False(store.CancelTabDrag());
        var saved = SettingsStore.Load(settings);
        Assert.Equal([d1, d2, d3], saved.Tabs.Select(t => t.Path));
        Assert.Equal(0, saved.ActiveTab);
    }

    [Fact]
    public async Task TabDrag_PreservesPinnedAndCustomTitle_AndMenuAndCloseStillWork()
    {
        using var ws = new TempWorkspace("tab-pinned");
        string d1 = ws.Dir("one");
        string d2 = ws.Dir("two");
        string d3 = ws.Dir("three");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(d1));
        await store.NewTabAsync(d2);
        await store.NewTabAsync(d3);
        store.TogglePinTab(0);
        store.PromptRenameTab(0);
        await store.SubmitDialogAsync("置顶项目");
        Assert.True(store.Tabs[0].Pinned);
        Assert.Equal("置顶项目", store.Tabs[0].Title);

        // Pinned tabs take part in the same reorder as unpinned tabs.
        Assert.True(store.BeginTabDrag(0, P(20, 30)));
        Assert.True(store.UpdateTabDrag(2));
        Assert.True(store.CompleteTabDrag());
        Assert.Equal([d2, d3, d1], store.Tabs.Select(t => t.Location));
        Assert.True(store.Tabs[2].Pinned);
        Assert.Equal("置顶项目", store.Tabs[2].Title);
        Assert.False(store.Tabs[0].Pinned);
        // Active tab d3 shifted from index 2 to index 1 while the pinned dragged tab moved to slot 2.
        Assert.Equal(1, store.ActiveTab.Peek());
        Assert.Equal(d3, store.ActiveTabModel.Location);

        store.OpenTabMenu(2, 40, 50);
        Assert.Equal(2, store.TabMenu.Peek()?.TabIndex);
        store.CloseTabMenu();
        Assert.Null(store.TabMenu.Peek());

        // Closing another tab remaps the active index while keeping the reordered pinned tab intact.
        await store.CloseTabAsync(0);
        Assert.Equal([d3, d1], store.Tabs.Select(t => t.Location));
        Assert.Equal(0, store.ActiveTab.Peek());
        Assert.Equal(d3, store.ActiveTabModel.Location);
        Assert.True(store.Tabs[1].Pinned);
        Assert.Equal("置顶项目", store.Tabs[1].Title);
        Assert.StartsWith("固定", store.TogglePinTabLabel(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TabDrag_ThresholdAndArming_StartsAtFivePixels_AndMutatorsCancelActiveDrag()
    {
        using var ws = new TempWorkspace("tab-threshold");
        string d1 = ws.Dir("one");
        string d2 = ws.Dir("two");
        string d3 = ws.Dir("three");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(d1));
        await store.NewTabAsync(d2);
        await store.NewTabAsync(d3);

        var start = P(50, 100);
        store.ArmTabDrag(1, start, pointerId: 0);
        store.HandlePointerMove(P(start.X + 4, start.Y), PointerButtons.Left);
        Assert.False(store.IsDraggingTabs);
        Assert.True(store.HasPendingDrag);
        store.HandlePointerMove(P(start.X + 5, start.Y), PointerButtons.Left);
        Assert.True(store.IsDraggingTabs);
        Assert.Equal(1, store.TabDragIndex);
        Assert.False(store.HasPendingDrag);
        // No DOM slot centers without a UI host: geometry updates are safe no-ops.
        Assert.False(store.UpdateTabDrag(P(50, 400)));
        Assert.True(store.CancelDrag());
        Assert.False(store.IsDraggingTabs);

        store.ArmTabDrag(-1, start);
        store.ArmTabDrag(9, start);
        store.HandlePointerMove(P(start.X + 30, start.Y), PointerButtons.Left);
        Assert.False(store.IsDraggingTabs);

        // Closing a tab restores the pre-drag order before mutating the list.
        Assert.True(store.BeginTabDrag(0, start));
        Assert.True(store.UpdateTabDrag(2));
        Assert.Equal([d2, d3, d1], store.Tabs.Select(t => t.Location));
        await store.CloseTabAsync(1);
        Assert.False(store.IsDraggingTabs);
        Assert.Equal([d1, d3], store.Tabs.Select(t => t.Location));

        Assert.True(store.BeginTabDrag(0, start));
        Assert.True(store.UpdateTabDrag(1));
        await store.NewTabAsync(ws.Dir("four"));
        Assert.False(store.IsDraggingTabs);
        Assert.Equal(d1, store.Tabs[0].Location);
        Assert.Equal(d3, store.Tabs[1].Location);
        Assert.Equal(3, store.Tabs.Count);
    }

    // ---- Headless pointer drag & drop flows -------------------------------------------------------------

    [Fact]
    public async Task HeadlessDrag_DetailsFileRowOntoFolderRow_MovesWithGhostTargetClassAndToastUndo()
    {
        using var ws = new TempWorkspace("ui-drag-details");
        string data = MakeData(ws);
        string projects = ws.PathOf("root/Data/Projects");
        using var store = NewStore();
        using var app = await StartAsync(store, data);

        // Select Alpha.txt with a real click first (only selected rows arm a drag).
        app.Click(app.RequireById(RowId(store, "Alpha.txt")));
        app.Pump(2);
        Assert.Equal("Alpha.txt", store.SelectedEntries().Single().Name);
        string sourceId = RowId(store, "Alpha.txt");
        string targetId = RowId(store, "Projects");
        var from = Center(app, sourceId);
        var to = Center(app, targetId);
        PointerDown(app, from);
        PointerMove(app, P(from.X, from.Y + 10));
        PointerMove(app, to);
        app.Pump(2);

        Assert.True(store.IsDraggingEntries);
        Assert.Equal(projects, store.DragTargetPath);
        Assert.NotNull(app.FindById("drag-ghost"));
        Assert.NotNull(app.FindById("drag-layer"));
        Assert.True(Exists(app, "drag-ghost"));
        Assert.True(Exists(app, "drop-indicator"));
        Assert.True(app.RequireById(targetId).HasClass("is-drop-target"));
        Assert.True(app.RequireById(sourceId).HasClass("is-drag-source"));
        Assert.False(store.IsDraggingTabs);

        PointerUp(app, to);
        Assert.True(app.WaitUntil(() => File.Exists(Path.Combine(projects, "Alpha.txt")) && !File.Exists(ws.PathOf("root/Data/Alpha.txt")) && !store.IsDraggingEntries && store.HistoryEntries.Count > 0));
        app.Pump(3);
        Assert.False(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(projects, "Alpha.txt")));
        Assert.Null(app.FindById("drag-ghost"));
        Assert.False(app.RequireById(RowId(store, "Projects")).HasClass("is-drop-target"));
        Assert.True(store.CanUndo);
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);

        // The toast Undo action restores the moved file.
        app.Click(app.RequireById("toast-action"));
        Assert.True(app.WaitUntil(() => File.Exists(ws.PathOf("root/Data/Alpha.txt")) && !File.Exists(Path.Combine(projects, "Alpha.txt"))));
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public async Task HeadlessDrag_CtrlPointerCopy_LeavesSourceAndCreatesCopy()
    {
        using var ws = new TempWorkspace("ui-drag-copy");
        string data = MakeData(ws);
        string archive = ws.PathOf("root/Data/Archive");
        using var store = NewStore();
        using var app = await StartAsync(store, data);

        app.Click(app.RequireById(RowId(store, "Beta.txt")));
        app.Pump(2);
        string sourceId = RowId(store, "Beta.txt");
        string targetId = RowId(store, "Archive");
        var from = Center(app, sourceId);
        var to = Center(app, targetId);
        PointerDown(app, from, KeyModifiers.Control);
        PointerMove(app, P(from.X, from.Y - 10), KeyModifiers.Control);
        PointerMove(app, to, KeyModifiers.Control);
        app.Pump(2);
        Assert.True(store.IsDraggingEntries);
        Assert.True(store.DragCopy);
        Assert.Equal(archive, store.DragTargetPath);
        Assert.True(Exists(app, "is-copy"));
        Assert.Contains("复制", store.DragHint);

        PointerUp(app, to, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => File.Exists(Path.Combine(archive, "Beta.txt")) && !store.IsDraggingEntries && store.HistoryEntries.Count > 0));
        app.Pump(3);
        Assert.True(File.Exists(ws.PathOf("root/Data/Beta.txt")));
        Assert.Equal("beta", File.ReadAllText(Path.Combine(archive, "Beta.txt")));
        Assert.Equal(OperationKind.Copy, store.HistoryEntries[0].Kind);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public async Task HeadlessDrag_SmallMoveRelease_SelectsRowWithoutStartingDrag()
    {
        using var ws = new TempWorkspace("ui-drag-click");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = await StartAsync(store, data);
        Assert.Equal("Archive", store.SelectedEntries().Single().Name);
        var from = Center(app, RowId(store, "Beta.txt"));

        PointerDown(app, from);
        PointerMove(app, P(from.X + 2, from.Y + 2));
        Assert.False(store.IsDraggingEntries);
        Assert.False(store.HasPendingDrag);
        PointerUp(app, P(from.X + 2, from.Y + 2));
        app.Pump(2);
        Assert.False(store.IsDraggingEntries);
        Assert.Equal("Beta.txt", store.SelectedEntries().Single().Name);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public async Task HeadlessDrag_InvalidTargets_ShowInvalidClassAndNoticeOnRelease()
    {
        using var ws = new TempWorkspace("ui-drag-invalid");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = await StartAsync(store, data);

        // Select Projects then drag it onto itself: invalid and explained.
        string projectsId = RowId(store, "Projects");
        app.Click(app.RequireById(projectsId));
        app.Pump(2);
        Assert.Equal("Projects", store.SelectedEntries().Single().Name);
        var folder = Center(app, projectsId);
        store.DismissNotice();
        PointerDown(app, folder);
        PointerMove(app, P(folder.X + 12, folder.Y + 4));
        app.Pump(2);
        Assert.True(store.IsDraggingEntries);
        Assert.DoesNotContain("is-drop-target", app.RequireById(projectsId).ClassName ?? "");
        Assert.Contains("is-drop-invalid", app.RequireById(projectsId).ClassName ?? "");
        Assert.Contains("is-drag-source", app.RequireById(projectsId).ClassName ?? "");
        PointerUp(app, P(folder.X + 12, folder.Y + 4));
        app.Pump(3);
        Assert.False(store.IsDraggingEntries);
        Assert.Contains("自身或子文件夹", store.Notice.Peek()?.Text);
        Assert.True(Directory.Exists(ws.PathOf("root/Data/Projects")));
        Assert.False(store.CanUndo);

        // Drag a file onto another file row: only folders accept drops.
        app.Click(app.RequireById(RowId(store, "Alpha.txt")));
        app.Pump(2);
        string alphaId = RowId(store, "Alpha.txt");
        string betaId = RowId(store, "Beta.txt");
        var alpha = Center(app, alphaId);
        var beta = Center(app, betaId);
        store.DismissNotice();
        PointerDown(app, alpha);
        PointerMove(app, P(alpha.X, alpha.Y + 10));
        PointerMove(app, beta);
        app.Pump(2);
        Assert.True(store.IsDraggingEntries);
        Assert.Null(store.DragTargetPath);
        Assert.Equal(EntryDropBlock.NotFolder, store.DragBlock);
        Assert.True(Exists(app, "is-drop-invalid"));
        Assert.True(app.RequireById(betaId).HasClass("is-drop-invalid"));
        Assert.NotNull(app.FindById("drag-ghost"));
        Assert.True(Exists(app, "is-invalid"));
        PointerUp(app, beta);
        app.Pump(2);
        Assert.False(store.IsDraggingEntries);
        Assert.Contains("只能拖放到文件夹", store.Notice.Peek()?.Text);
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.False(store.CanUndo);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public async Task HeadlessDrag_OutsideRelease_AndUnselectedRow_DoNotDrop()
    {
        using var ws = new TempWorkspace("ui-drag-outside");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = await StartAsync(store, data);

        // Start from Alpha (selected), drag over the title bar (no row), release outside any target.
        app.Click(app.RequireById(RowId(store, "Alpha.txt")));
        app.Pump(2);
        var from = Center(app, RowId(store, "Alpha.txt"));
        var blank = P(700, 24);
        store.DismissNotice();
        PointerDown(app, from);
        PointerMove(app, P(from.X + 10, from.Y));
        PointerMove(app, blank);
        app.Pump(2);
        Assert.True(store.IsDraggingEntries);
        Assert.Null(store.DragTargetPath);
        Assert.Null(store.DragHoverPath);
        Assert.NotNull(app.FindById("drag-ghost"));
        PointerUp(app, blank);
        app.Pump(3);
        Assert.False(store.IsDraggingEntries);
        Assert.Null(store.Notice.Peek());
        Assert.Null(app.FindById("drag-ghost"));
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.False(store.CanUndo);

        // Pressing an unselected row and moving over a folder row must not start a drag or move anything.
        PointerDown(app, Center(app, RowId(store, "Beta.txt")));
        PointerMove(app, Center(app, RowId(store, "Projects")));
        app.Pump(2);
        Assert.False(store.IsDraggingEntries);
        Assert.False(store.HasPendingDrag);
        PointerUp(app, Center(app, RowId(store, "Projects")));
        app.Pump(3);
        Assert.True(File.Exists(ws.PathOf("root/Data/Beta.txt")));
        Assert.False(store.CanUndo);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public async Task HeadlessDrag_ListAndIconsAndVirtualizedDetails_MoveFilesIntoFolder()
    {
        using var ws = new TempWorkspace("ui-drag-views");
        string data = MakeData(ws);
        string projects = ws.PathOf("root/Data/Projects");
        using var store = NewStore();
        using var app = await StartAsync(store, data);

        // List view: list-item-<index> mirrors the full row order.
        store.SetViewMode(ViewMode.List);
        app.Pump(4);
        string listAlpha = "list-item-" + RowIndex(store, "Alpha.txt");
        string listProjects = "list-item-" + RowIndex(store, "Projects");
        Assert.NotNull(app.FindById(listProjects));
        app.Click(app.RequireById(listAlpha));
        app.Pump(2);
        Assert.Equal("Alpha.txt", store.SelectedEntries().Single().Name);
        DragBetween(app, Center(app, listAlpha), Center(app, listProjects));
        Assert.True(app.WaitUntil(() => File.Exists(Path.Combine(projects, "Alpha.txt")) && !File.Exists(ws.PathOf("root/Data/Alpha.txt")) && !store.IsDraggingEntries && store.HistoryEntries.Count > 0));
        app.Pump(3);
        Assert.False(File.Exists(ws.PathOf("root/Data/Alpha.txt")));

        // Icons view: icon-<index> cards use the same drag handlers.
        store.SetViewMode(ViewMode.Icons);
        app.Pump(4);
        string iconBeta = "icon-" + RowIndex(store, "Beta.txt");
        string iconProjects = "icon-" + RowIndex(store, "Projects");
        Assert.NotNull(app.FindById(iconBeta));
        app.Click(app.RequireById(iconBeta));
        app.Pump(2);
        Assert.Equal("Beta.txt", store.SelectedEntries().Single().Name);
        DragBetween(app, Center(app, iconBeta), Center(app, iconProjects));
        Assert.True(app.WaitUntil(() => File.Exists(Path.Combine(projects, "Beta.txt")) && !File.Exists(ws.PathOf("root/Data/Beta.txt")) && !store.IsDraggingEntries && store.HistoryEntries.Count > 0));
        app.Pump(3);
        Assert.False(File.Exists(ws.PathOf("root/Data/Beta.txt")));

        // Virtualized Details: 140 files plus a folder sorted last; drag a windowed file row onto the folder row.
        string big = ws.Dir("big");
        for (int i = 0; i < 140; i++) ws.Write($"big/file-{i:000}.txt", "x" + i);
        ws.Dir("big/zzz-target");
        ws.Dir("big/zzzz-after"); // keeps the target row fully inside the viewport at maximum scroll
        store.SetViewMode(ViewMode.Details);
        store.ToggleFoldersFirst(); // folders are no longer pinned first: zzz-target sorts last among names
        Assert.True(app.Navigate(big));
        app.Pump(4);
        store.ScrollFileTo(double.MaxValue);
        app.Pump(4);
        Assert.True(store.IsFileWindowed);
        var window = store.FileWindow.Peek();
        Assert.True(window.Start > 0);
        int targetIndex = RowIndex(store, "zzz-target");
        var targetEl = app.FindById("row-" + targetIndex);
        Assert.NotNull(targetEl);
        var visibleFiles = store.CurrentRows.Select((e, i) => (e, i))
            .Where(x => !x.e.IsDirectory && x.i >= store.WindowStart && x.i < store.WindowEnd)
            .Select(x => (x.e, x.i, id: "row-" + x.i))
            .Where(x => app.FindById(x.id) is not null)
            .ToArray();
        Assert.NotEmpty(visibleFiles);
        string? chosenId = null;
        FileEntry? chosenEntry = null;
        foreach (var candidate in visibleFiles)
        {
            var el = app.FindById(candidate.id)!;
            var center = el.BoundingRect.Center;
            if (center.Y < 180 || center.Y > 830) continue;
            app.Click(el);
            app.Pump(2);
            if (store.SelectedEntries().SingleOrDefault()?.Path == candidate.e.Path)
            {
                chosenId = candidate.id;
                chosenEntry = candidate.e;
                break;
            }
        }
        Assert.NotNull(chosenId);
        Assert.NotNull(chosenEntry);
        var fromVirtual = Center(app, chosenId!);
        var toVirtual = app.RequireById("row-" + targetIndex).BoundingRect.Center;
        PointerDown(app, fromVirtual);
        for (int step = 1; step <= 4; step++)
        {
            double t = step / 4.0;
            PointerMove(app, P(fromVirtual.X + (toVirtual.X - fromVirtual.X) * t, fromVirtual.Y + (toVirtual.Y - fromVirtual.Y) * t));
        }
        Assert.True(store.IsDraggingEntries);
        Assert.True(store.DragTargetPath == Path.Combine(big, "zzz-target"),
            $"window start={store.WindowStart} count={store.WindowCount} end={store.WindowEnd} offset={store.FileScrollOffsetY:0.#} targetIndex={targetIndex} targetRect={targetEl!.BoundingRect} from={fromVirtual.X:0.#},{fromVirtual.Y:0.#} to={toVirtual.X:0.#},{toVirtual.Y:0.#} hover={store.DragHoverPath ?? "<null>"} block={store.DragBlock} hint={store.DragHint}");
        PointerUp(app, toVirtual);
        string targetFolder = Path.Combine(big, "zzz-target");
        Assert.True(app.WaitUntil(() => File.Exists(Path.Combine(targetFolder, chosenEntry!.Name)) && !File.Exists(Path.Combine(big, chosenEntry!.Name)) && !store.IsDraggingEntries && store.HistoryEntries.Count > 0));
        app.Pump(3);
        Assert.False(File.Exists(Path.Combine(big, chosenEntry!.Name)));
        Assert.Null(app.FindById("drag-ghost"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public async Task HeadlessDrag_ArchiveViewRows_DoNotArmDrag()
    {
        using var ws = new TempWorkspace("ui-drag-archive");
        string zip = ws.PathOf("Bundle.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            var folder = archive.CreateEntry("Folder/");
            _ = folder;
            var inner = archive.CreateEntry("Folder/inner.txt");
            using (var writer = new StreamWriter(inner.Open())) writer.Write("x");
            var other = archive.CreateEntry("other.txt");
            using (var writer = new StreamWriter(other.Open())) writer.Write("y");
        }
        using var store = NewStore();
        Assert.True(await store.OpenArchiveAsync(zip));
        Assert.True(store.IsArchiveView);
        using var app = HeadlessApp.Start(store);
        app.Pump(4);
        var row0 = app.RequireById("row-0");
        var row1 = app.RequireById("row-1");
        DragBetween(app, row0.BoundingRect.Center, row1.BoundingRect.Center);
        app.Pump(2);
        Assert.False(store.IsDraggingEntries);
        Assert.Null(app.FindById("drag-ghost"));
        Assert.False(store.BeginEntryDrag(store.CurrentRows[0], P(10, 10)));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public async Task HeadlessDrag_ViewChangeWhileDragging_ClearsGhostAndState()
    {
        using var ws = new TempWorkspace("ui-drag-viewchange");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = await StartAsync(store, data);
        app.Click(app.RequireById(RowId(store, "Alpha.txt")));
        app.Pump(2);
        var from = Center(app, RowId(store, "Alpha.txt"));
        PointerDown(app, from);
        PointerMove(app, P(from.X, from.Y - 10));
        PointerMove(app, Center(app, RowId(store, "Projects")));
        app.Pump(2);
        Assert.True(store.IsDraggingEntries);
        Assert.NotNull(app.FindById("drag-ghost"));

        store.SetViewMode(ViewMode.List);
        app.Pump(4);
        Assert.False(store.IsDraggingEntries);
        Assert.Null(store.DragTargetPath);
        Assert.Null(app.FindById("drag-ghost"));
        Assert.False(Exists(app, "is-drop-target"));
        // Releasing afterwards is harmless and does not move anything.
        PointerUp(app, Center(app, "list-item-0"));
        app.Pump(2);
        Assert.True(File.Exists(ws.PathOf("root/Data/Alpha.txt")));
        Assert.False(store.CanUndo);
        Assert.Equal(0, app.ErrorCount);
    }

    // ---- Headless tab drag reorder -----------------------------------------------------------------------

    static async Task<HeadlessApp> StartTabsAsync(AwafStore store, params string[] dirs)
    {
        var app = HeadlessApp.Start(store, height: 1500);
        Assert.True(app.Navigate(dirs[0]));
        for (int i = 1; i < dirs.Length; i++) AwaitUi(app, store.NewTabAsync(dirs[i]));
        app.Pump(5);
        return app;
    }

    [Fact]
    public async Task HeadlessTabDrag_PointerReorder_ShowsGhostAndDragClass_UpdatesOrderPersists()
    {
        using var ws = new TempWorkspace("ui-tab-drag");
        string d1 = ws.Dir("one");
        string d2 = ws.Dir("two");
        string d3 = ws.Dir("three");
        string settings = SettingsPath(ws);
        using var store = NewStore(settingsPath: settings, persist: true);
        using var app = await StartTabsAsync(store, d1, d2, d3);
        Assert.Equal([d1, d2, d3], store.Tabs.Select(t => t.Location));
        Assert.Equal(2, store.ActiveTab.Peek());

        var row0 = app.RequireById("tab-row-0");
        var row2 = app.RequireById("tab-row-2");
        var from = row0.BoundingRect.Center;
        var to = row2.BoundingRect.Center;
        PointerDown(app, from);
        PointerMove(app, P(from.X, from.Y + 8));
        app.Pump(2);
        Assert.True(store.IsDraggingTabs);
        Assert.False(store.IsDraggingEntries);
        Assert.NotNull(app.FindById("drag-ghost"));
        Assert.True(Exists(app, "tab-drag-ghost"));
        Assert.True(app.RequireById("tab-row-0").HasClass("is-tab-dragging"));
        Assert.False(app.RequireById("tab-row-0").HasClass("is-active"));

        // Drag past the center of the last tab: live reorder moves tab 0 to index 2; active tab (three) stays active at index 1.
        PointerMove(app, P(to.X, to.Y + 2));
        app.Pump(3);
        Assert.Equal([d2, d3, d1], store.Tabs.Select(t => t.Location));
        Assert.Equal(2, store.TabDragIndex);
        Assert.Equal(1, store.ActiveTab.Peek());
        Assert.Equal(d3, store.ActiveTabModel.Location);
        Assert.True(app.RequireById("tab-row-2").HasClass("is-tab-dragging"));

        PointerUp(app, P(to.X, to.Y + 2));
        app.Pump(3);
        Assert.False(store.IsDraggingTabs);
        Assert.Null(app.FindById("drag-ghost"));
        Assert.False(app.RequireById("tab-row-2").HasClass("is-tab-dragging"));
        Assert.Equal([d2, d3, d1], store.Tabs.Select(t => t.Location));
        var saved = SettingsStore.Load(settings);
        Assert.Equal([d2, d3, d1], saved.Tabs.Select(t => t.Path));
        Assert.Equal(1, saved.ActiveTab);

        // A normal click on another tab still switches after the drag release.
        app.Click(app.RequireById("tab-row-0"));
        Assert.True(app.WaitUntil(() => store.ActiveTab.Peek() == 0 && store.ActiveTabModel.Location == d2));
        app.Pump(2);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public async Task HeadlessTabDrag_EscapeCancelsRestoresOrder_AndClickStillWorks()
    {
        using var ws = new TempWorkspace("ui-tab-esc");
        string d1 = ws.Dir("one");
        string d2 = ws.Dir("two");
        string d3 = ws.Dir("three");
        string settings = SettingsPath(ws);
        using var store = NewStore(settingsPath: settings, persist: true);
        using var app = await StartTabsAsync(store, d1, d2, d3);
        AwaitUi(app, store.SwitchTabAsync(0));
        Assert.Equal(0, store.ActiveTab.Peek());
        app.Pump(3);

        var from = Center(app, "tab-row-0");
        var to = Center(app, "tab-row-2");
        PointerDown(app, from);
        PointerMove(app, P(from.X, from.Y + 8));
        PointerMove(app, P(to.X, to.Y + 2));
        app.Pump(3);
        Assert.True(store.IsDraggingTabs);
        Assert.Equal([d2, d3, d1], store.Tabs.Select(t => t.Location));

        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.False(store.IsDraggingTabs);
        Assert.Null(app.FindById("drag-ghost"));
        Assert.Equal([d1, d2, d3], store.Tabs.Select(t => t.Location));
        Assert.Equal(0, store.ActiveTab.Peek());
        Assert.False(app.RequireById("tab-row-0").HasClass("is-tab-dragging"));
        Assert.Equal([d1, d2, d3], SettingsStore.Load(settings).Tabs.Select(t => t.Path));

        // Releasing the pointer after Esc must not switch tabs or start a drop.
        PointerUp(app, P(to.X, to.Y + 2));
        app.Pump(3);
        Assert.Equal([d1, d2, d3], store.Tabs.Select(t => t.Location));
        Assert.Equal(0, store.ActiveTab.Peek());

        // A fresh click on tab 1 switches normally.
        app.Click(app.RequireById("tab-row-1"));
        Assert.True(app.WaitUntil(() => store.ActiveTab.Peek() == 1 && store.ActiveTabModel.Location == d2));
        app.Pump(2);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public async Task HeadlessTabDrag_ReleaseOutsideSidebar_CancelsAndRestoresOrder()
    {
        using var ws = new TempWorkspace("ui-tab-outside");
        string d1 = ws.Dir("one");
        string d2 = ws.Dir("two");
        string d3 = ws.Dir("three");
        string settings = SettingsPath(ws);
        using var store = NewStore(settingsPath: settings, persist: true);
        using var app = await StartTabsAsync(store, d1, d2, d3);
        AwaitUi(app, store.SwitchTabAsync(0));
        app.Pump(3);
        Assert.Equal([d1, d2, d3], store.Tabs.Select(t => t.Location));

        var from = Center(app, "tab-row-0");
        var to = Center(app, "tab-row-2");
        PointerDown(app, from);
        PointerMove(app, new Point(from.X, from.Y + 8));
        PointerMove(app, new Point(to.X, to.Y + 2));
        app.Pump(2);
        Assert.True(store.IsDraggingTabs);
        Assert.Equal([d2, d3, d1], store.Tabs.Select(t => t.Location));

        // Moving over the file area (outside the sidebar) falls the tab back to its original order.
        var outside = new Point(700, to.Y);
        PointerMove(app, outside);
        app.Pump(2);
        Assert.True(store.IsDraggingTabs);
        Assert.Equal([d1, d2, d3], store.Tabs.Select(t => t.Location));
        Assert.Equal(0, store.ActiveTab.Peek());
        Assert.Equal(d1, store.ActiveTabModel.Location);
        PointerUp(app, outside);
        app.Pump(3);
        Assert.False(store.IsDraggingTabs);
        Assert.Null(app.FindById("drag-ghost"));
        Assert.Equal([d1, d2, d3], store.Tabs.Select(t => t.Location));
        Assert.Equal([d1, d2, d3], SettingsStore.Load(settings).Tabs.Select(t => t.Path));
        // The release click is swallowed once; a fresh click switches tabs normally.
        app.Click(app.RequireById("tab-row-1"));
        Assert.True(app.WaitUntil(() => store.ActiveTab.Peek() == 1 && store.ActiveTabModel.Location == d2));
        app.Pump(2);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public async Task HeadlessTabDrag_SmallMoveClicksTab_AndCloseButtonDoesNotStartDrag()
    {
        using var ws = new TempWorkspace("ui-tab-click");
        string d1 = ws.Dir("one");
        string d2 = ws.Dir("two");
        using var store = NewStore();
        using var app = await StartTabsAsync(store, d1, d2);
        Assert.Equal(1, store.ActiveTab.Peek());
        var from = Center(app, "tab-row-0");
        PointerDown(app, from);
        PointerMove(app, P(from.X + 2, from.Y + 2));
        Assert.False(store.IsDraggingTabs);
        Assert.True(store.HasPendingDrag);
        PointerUp(app, P(from.X + 2, from.Y + 2));
        Assert.True(app.WaitUntil(() => store.ActiveTab.Peek() == 0 && store.ActiveTabModel.Location == d1));
        app.Pump(2);
        Assert.False(store.IsDraggingTabs);

        // Pressing the close button inside tab-row-1 must not arm a tab drag; the click closes the tab.
        var close = app.RequireById("tab-close-1");
        app.Click(close);
        Assert.True(app.WaitUntil(() => store.Tabs.Count == 1));
        app.Pump(3);
        Assert.False(store.IsDraggingTabs);
        Assert.Equal(d1, store.Tabs[0].Location);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public async Task HeadlessTabDrag_PinnedTabReorder_ContextMenuAndEscapeWork()
    {
        using var ws = new TempWorkspace("ui-tab-pinned");
        string d1 = ws.Dir("one");
        string d2 = ws.Dir("two");
        using var store = NewStore();
        using var app = await StartTabsAsync(store, d1, d2);
        store.TogglePinTab(0);
        app.Pump(3);
        Assert.True(store.Tabs[0].Pinned);

        var from = Center(app, "tab-row-0");
        var to = Center(app, "tab-row-1");
        PointerDown(app, from);
        PointerMove(app, P(from.X, from.Y + 8));
        PointerMove(app, P(to.X, to.Y + 2));
        app.Pump(3);
        Assert.True(store.IsDraggingTabs);
        Assert.Equal([d2, d1], store.Tabs.Select(t => t.Location));
        Assert.Equal(1, store.TabDragIndex);
        PointerUp(app, P(to.X, to.Y + 2));
        app.Pump(3);
        Assert.False(store.IsDraggingTabs);
        Assert.Equal([d2, d1], store.Tabs.Select(t => t.Location));
        Assert.True(store.Tabs[1].Pinned);
        Assert.False(store.Tabs[0].Pinned);
        Assert.Equal(0, store.ActiveTab.Peek());

        // Right-click context menu still targets the reordered pinned tab.
        app.RightClick(app.RequireById("tab-row-1"));
        app.Pump(2);
        Assert.Equal(1, store.TabMenu.Peek()?.TabIndex);
        Assert.NotNull(app.FindById("tab-menu-pin"));
        Assert.NotNull(app.FindById("tab-menu-rename"));
        app.PressKey(PhysicalKey.Escape);
        app.Pump(2);
        Assert.Null(store.TabMenu.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
