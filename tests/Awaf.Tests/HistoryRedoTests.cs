using System.IO.Compression;
using Awaf.App;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class HistoryRedoTests
{
    static string SettingsPath(TempWorkspace ws) => ws.PathOf("profile/settings.json");

    static async Task<AwafStore> OpenStoreAsync(TempWorkspace ws, string folder)
    {
        var store = new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false, indexDirectory: ws.Dir("profile/index"));
        await store.NavigateAsync(folder);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().LoadedAt != DateTime.MinValue
            && string.Equals(store.Listing.Peek().Path, Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase));
        return store;
    }

    static AwafStore NewUiStore()
    {
        // SingleViewApplicationLifetime leaves the thread-local reactive dispatcher behind; clear it before starting a new host.
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false);
    }

    static UndoEntry Dummy(string label, Action? undo = null, Action? redo = null, OperationKind kind = OperationKind.Other, string detail = "", bool redoable = true)
    {
        return new UndoEntry(label, () =>
        {
            undo?.Invoke();
            return Task.CompletedTask;
        })
        {
            Kind = kind,
            Detail = detail,
            Redo = redoable ? () =>
            {
                redo?.Invoke();
                return Task.CompletedTask;
            } : null,
        };
    }

    static void WriteZip(string path, params (string Name, string Content)[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = zip.CreateEntry(name);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }
    }

    static string[] ZipEntryNames(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        return archive.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
    }

    static async Task WaitListingAsync(AwafStore store) =>
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading);

    static void ClickAt(HeadlessApp app, float x, float y)
    {
        var point = new Point(x, y);
        app.Window.SendPointer(new RawPointerEvent(RawPointerEventType.Move, PointerType.Mouse, 1, point, PointerButtons.None, PointerButtons.None, KeyModifiers.None, TimeSpan.Zero, 0.5f, 0, 0));
        app.Window.SendPointer(new RawPointerEvent(RawPointerEventType.Down, PointerType.Mouse, 1, point, PointerButtons.Left, PointerButtons.Left, KeyModifiers.None, TimeSpan.Zero, 0.5f, 0, 0));
        app.Window.SendPointer(new RawPointerEvent(RawPointerEventType.Up, PointerType.Mouse, 1, point, PointerButtons.Left, PointerButtons.None, KeyModifiers.None, TimeSpan.Zero, 0.5f, 0, 0));
        app.Pump(3);
    }

    static bool HasIdPrefix(HeadlessApp app, string prefix) =>
        app.Descendants().Any(e => e.Id is { } id && id.StartsWith(prefix, StringComparison.Ordinal));

    // ---- New folder / file -----------------------------------------------------------------------------

    [Fact]
    public async Task NewFolder_UndoAndRedo_CycleAndExposeHistoryStates()
    {
        using var ws = new TempWorkspace("hist-new-folder");
        string data = ws.Dir("profile/data");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);

        store.PromptNewFolder();
        await store.SubmitDialogAsync("Notes");
        string created = ws.PathOf("profile/data/Notes");
        Assert.True(Directory.Exists(created));
        Assert.True(store.CanUndo);
        Assert.False(store.CanRedo);
        Assert.Equal("新建文件夹", store.UndoLabel);

        var entry = store.HistoryEntries.Single();
        Assert.Equal("新建文件夹", entry.Label);
        Assert.Equal(OperationKind.NewFolder, entry.Kind);
        Assert.Equal(HistoryEntryState.Undoable, entry.State);
        Assert.True(entry.CanRedo);
        Assert.Contains("Notes", entry.Detail);
        Assert.True(entry.Id > 0);
        Assert.True((DateTime.Now - entry.Timestamp).TotalMinutes < 1);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);

        await store.UndoAsync();
        Assert.False(Directory.Exists(created));
        Assert.False(store.CanUndo);
        Assert.True(store.CanRedo);
        Assert.Equal("新建文件夹", store.RedoLabel);
        var undone = store.HistoryEntries.Single();
        Assert.Equal(entry.Id, undone.Id);
        Assert.Equal(HistoryEntryState.Redoable, undone.State);
        Assert.True(undone.CanRedo);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Equal("重做", store.Notice.Peek()?.ActionLabel);

        Assert.True(await store.RedoAsync());
        Assert.True(Directory.Exists(created));
        Assert.True(store.CanUndo);
        Assert.False(store.CanRedo);
        var redone = store.HistoryEntries.Single();
        Assert.Equal(entry.Id, redone.Id);
        Assert.Equal(HistoryEntryState.Undoable, redone.State);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);

        await store.UndoAsync();
        Assert.False(Directory.Exists(created));
        Assert.True(await store.RedoAsync());
        Assert.True(Directory.Exists(created));
    }

    [Fact]
    public async Task NewFile_UndoAndRedo_RecreatesSamePath()
    {
        using var ws = new TempWorkspace("hist-new-file");
        string data = ws.Dir("profile/data");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);

        store.PromptNewFile();
        await store.SubmitDialogAsync("plan.txt");
        string created = ws.PathOf("profile/data/plan.txt");
        Assert.True(File.Exists(created));
        Assert.Equal("", File.ReadAllText(created));
        var entry = store.HistoryEntries.Single();
        Assert.Equal(OperationKind.NewFile, entry.Kind);
        Assert.Equal("新建文件", entry.Label);
        Assert.Contains("plan.txt", entry.Detail);

        await store.UndoAsync();
        Assert.False(File.Exists(created));
        Assert.True(store.CanRedo);
        Assert.True(await store.RedoAsync());
        Assert.True(File.Exists(created));
        Assert.Equal("", File.ReadAllText(created));
        Assert.False(store.CanRedo);
        Assert.Equal(HistoryEntryState.Undoable, store.HistoryEntries.Single().State);
    }

    [Fact]
    public async Task NewFolder_RedoConflict_FailsWithToastAndStaysRedoable()
    {
        using var ws = new TempWorkspace("hist-new-conflict");
        string data = ws.Dir("profile/data");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);

        store.PromptNewFolder();
        await store.SubmitDialogAsync("Notes");
        string created = ws.PathOf("profile/data/Notes");
        await store.UndoAsync();
        Assert.False(Directory.Exists(created));
        Directory.CreateDirectory(created);

        Assert.False(await store.RedoAsync());
        Assert.Equal(NoticeKind.Error, store.Notice.Peek()?.Kind);
        Assert.Contains("无法重做", store.Notice.Peek()!.Text);
        Assert.Contains("已存在", store.Notice.Peek()!.Text);
        Assert.True(store.CanRedo);
        Assert.False(store.CanUndo);
        Assert.False(store.IsHistoryBusy);
        Assert.True(Directory.Exists(created));
        Assert.Equal(HistoryEntryState.Redoable, store.HistoryEntries.Single().State);
        await WaitListingAsync(store);
    }

    // ---- Rename ------------------------------------------------------------------------------------------

    [Fact]
    public async Task SingleRename_UndoAndRedo_RenamesBackAndForth()
    {
        using var ws = new TempWorkspace("hist-rename");
        string data = ws.Dir("profile/data");
        string alpha = ws.Write("profile/data/alpha.txt", "alpha body");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        Assert.True(store.SelectPath(alpha));

        store.PromptRename();
        await store.SubmitDialogAsync("beta.txt");
        string beta = ws.PathOf("profile/data/beta.txt");
        Assert.True(File.Exists(beta));
        Assert.False(File.Exists(alpha));
        var entry = store.HistoryEntries.Single();
        Assert.Equal(OperationKind.Rename, entry.Kind);
        Assert.Equal("重命名 alpha.txt", entry.Label);
        Assert.Contains("alpha.txt", entry.Detail);
        Assert.Contains("beta.txt", entry.Detail);

        await store.UndoAsync();
        Assert.True(File.Exists(alpha));
        Assert.False(File.Exists(beta));
        Assert.Equal("alpha body", File.ReadAllText(alpha));
        Assert.True(store.CanRedo);
        Assert.Equal("重命名 alpha.txt", store.RedoLabel);

        Assert.True(await store.RedoAsync());
        Assert.False(File.Exists(alpha));
        Assert.True(File.Exists(beta));
        Assert.Equal("alpha body", File.ReadAllText(beta));
        Assert.False(store.CanRedo);
        Assert.Equal(HistoryEntryState.Undoable, store.HistoryEntries.Single().State);
    }

    [Fact]
    public async Task SingleRename_RedoConflict_FailsAndKeepsOriginal()
    {
        using var ws = new TempWorkspace("hist-rename-conflict");
        string data = ws.Dir("profile/data");
        string alpha = ws.Write("profile/data/alpha.txt", "alpha body");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        Assert.True(store.SelectPath(alpha));

        store.PromptRename();
        await store.SubmitDialogAsync("beta.txt");
        string beta = ws.PathOf("profile/data/beta.txt");
        await store.UndoAsync();
        Assert.True(File.Exists(alpha));
        File.WriteAllText(beta, "user file");

        Assert.False(await store.RedoAsync());
        Assert.Equal(NoticeKind.Error, store.Notice.Peek()?.Kind);
        Assert.Contains("无法重做", store.Notice.Peek()!.Text);
        Assert.True(File.Exists(alpha));
        Assert.Equal("alpha body", File.ReadAllText(alpha));
        Assert.Equal("user file", File.ReadAllText(beta));
        Assert.True(store.CanRedo);
        Assert.False(store.CanUndo);
        Assert.Equal(HistoryEntryState.Redoable, store.HistoryEntries.Single().State);
    }

    [Fact]
    public async Task BatchRename_UndoAndRedo_ReappliesEveryMapping()
    {
        using var ws = new TempWorkspace("hist-batch");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/Alpha.txt", "alpha");
        ws.Write("profile/data/Beta.txt", "beta");
        ws.Write("profile/data/Gamma.md", "gamma");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        store.SelectAll();
        store.PromptRename();
        await store.SubmitDialogAsync("{name}_{nn}");
        await TempWorkspace.WaitAsync(() => File.Exists(ws.PathOf("profile/data/Gamma_03.md")));
        Assert.True(File.Exists(ws.PathOf("profile/data/Alpha_01.txt")));
        var entry = store.HistoryEntries.Single();
        Assert.Equal(OperationKind.BatchRename, entry.Kind);
        Assert.Equal("批量重命名 3 项", entry.Label);
        Assert.Contains("Alpha.txt", entry.Detail);

        await store.UndoAsync();
        await TempWorkspace.WaitAsync(() => File.Exists(ws.PathOf("profile/data/Alpha.txt")));
        Assert.True(File.Exists(ws.PathOf("profile/data/Beta.txt")));
        Assert.True(File.Exists(ws.PathOf("profile/data/Gamma.md")));
        Assert.False(File.Exists(ws.PathOf("profile/data/Alpha_01.txt")));
        Assert.True(store.CanRedo);

        Assert.True(await store.RedoAsync());
        await TempWorkspace.WaitAsync(() => File.Exists(ws.PathOf("profile/data/Gamma_03.md")));
        Assert.True(File.Exists(ws.PathOf("profile/data/Alpha_01.txt")));
        Assert.True(File.Exists(ws.PathOf("profile/data/Beta_02.txt")));
        Assert.False(File.Exists(ws.PathOf("profile/data/Alpha.txt")));
        Assert.Equal("alpha", File.ReadAllText(ws.PathOf("profile/data/Alpha_01.txt")));
        Assert.Equal("gamma", File.ReadAllText(ws.PathOf("profile/data/Gamma_03.md")));
        Assert.False(store.CanRedo);
        Assert.Equal(HistoryEntryState.Undoable, store.HistoryEntries.Single().State);
    }

    // ---- Copy / move -------------------------------------------------------------------------------------

    [Fact]
    public async Task CopyPaste_UndoAndRedo_RestoresExactDestinationWithoutCopySuffix()
    {
        using var ws = new TempWorkspace("hist-copy");
        string data = ws.Dir("profile/data");
        string dest = ws.Dir("profile/data/dest");
        string source = ws.Write("profile/data/src.txt", "copy payload");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);

        Assert.True(store.SelectPath(source));
        store.CopySelection(false);
        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == dest);
        await store.PasteAsync();
        await WaitListingAsync(store);
        string copied = Path.Combine(dest, "src.txt");
        Assert.True(File.Exists(copied));
        Assert.Equal("copy payload", File.ReadAllText(copied));
        var entry = store.HistoryEntries.Single();
        Assert.Equal(OperationKind.Copy, entry.Kind);
        Assert.Equal("复制 1 项", entry.Label);
        Assert.Contains("src.txt", entry.Detail);

        await store.UndoAsync();
        await WaitListingAsync(store);
        Assert.False(File.Exists(copied));
        Assert.True(store.CanRedo);
        Assert.Equal("复制 1 项", store.RedoLabel);

        Assert.True(await store.RedoAsync());
        await WaitListingAsync(store);
        Assert.True(File.Exists(copied));
        Assert.Equal("copy payload", File.ReadAllText(copied));
        Assert.Equal([copied], Directory.GetFiles(dest));
        Assert.True(File.Exists(source));
        Assert.False(store.CanRedo);
        Assert.Equal(HistoryEntryState.Undoable, store.HistoryEntries.Single().State);
    }

    [Fact]
    public async Task CopyPaste_RedoConflict_DoesNotOverwriteExistingFile()
    {
        using var ws = new TempWorkspace("hist-copy-conflict");
        string data = ws.Dir("profile/data");
        string dest = ws.Dir("profile/data/dest");
        string source = ws.Write("profile/data/src.txt", "copy payload");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);

        Assert.True(store.SelectPath(source));
        store.CopySelection(false);
        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == dest);
        await store.PasteAsync();
        await WaitListingAsync(store);
        string copied = Path.Combine(dest, "src.txt");
        await store.UndoAsync();
        await WaitListingAsync(store);
        Assert.False(File.Exists(copied));
        File.WriteAllText(copied, "user content");

        Assert.False(await store.RedoAsync());
        Assert.Equal(NoticeKind.Error, store.Notice.Peek()?.Kind);
        Assert.Contains("无法重做", store.Notice.Peek()!.Text);
        Assert.Contains("已存在", store.Notice.Peek()!.Text);
        Assert.Equal("user content", File.ReadAllText(copied));
        Assert.Equal([copied], Directory.GetFiles(dest));
        Assert.True(store.CanRedo);
        Assert.False(store.CanUndo);
        Assert.Equal(HistoryEntryState.Redoable, store.HistoryEntries.Single().State);
        await WaitListingAsync(store);
    }

    [Fact]
    public async Task CopyPaste_RedoWithMissingSource_FailsWithoutCreatingDestination()
    {
        using var ws = new TempWorkspace("hist-copy-missing");
        string data = ws.Dir("profile/data");
        string dest = ws.Dir("profile/data/dest");
        string source = ws.Write("profile/data/src.txt", "copy payload");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);

        Assert.True(store.SelectPath(source));
        store.CopySelection(false);
        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == dest);
        await store.PasteAsync();
        await WaitListingAsync(store);
        string copied = Path.Combine(dest, "src.txt");
        await store.UndoAsync();
        await WaitListingAsync(store);
        File.Delete(source);

        Assert.False(await store.RedoAsync());
        Assert.Equal(NoticeKind.Error, store.Notice.Peek()?.Kind);
        Assert.Contains("找不到原始项目", store.Notice.Peek()!.Text);
        Assert.False(File.Exists(copied));
        Assert.Empty(Directory.GetFiles(dest));
        Assert.True(store.CanRedo);
        Assert.Equal(HistoryEntryState.Redoable, store.HistoryEntries.Single().State);
        await WaitListingAsync(store);
    }

    [Fact]
    public async Task CutPaste_UndoAndRedo_MovesBackAndForth()
    {
        using var ws = new TempWorkspace("hist-move");
        string data = ws.Dir("profile/data");
        string dest = ws.Dir("profile/data/dest");
        string source = ws.Write("profile/data/move.txt", "move payload");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);

        Assert.True(store.SelectPath(source));
        store.CopySelection(true);
        Assert.True(store.Clipboard!.Cut);
        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == dest);
        await store.PasteAsync();
        await WaitListingAsync(store);
        string moved = Path.Combine(dest, "move.txt");
        Assert.True(File.Exists(moved));
        Assert.False(File.Exists(source));
        var entry = store.HistoryEntries.Single();
        Assert.Equal(OperationKind.Move, entry.Kind);
        Assert.Equal("移动 1 项", entry.Label);
        Assert.Contains("move.txt", entry.Detail);

        await store.UndoAsync();
        await WaitListingAsync(store);
        Assert.True(File.Exists(source));
        Assert.False(File.Exists(moved));
        Assert.Equal("move payload", File.ReadAllText(source));
        Assert.True(store.CanRedo);

        Assert.True(await store.RedoAsync());
        await WaitListingAsync(store);
        Assert.False(File.Exists(source));
        Assert.True(File.Exists(moved));
        Assert.Equal("move payload", File.ReadAllText(moved));
        Assert.False(store.CanRedo);
        Assert.Equal(HistoryEntryState.Undoable, store.HistoryEntries.Single().State);
    }

    [Fact]
    public async Task CutPaste_RedoConflict_FailsAndKeepsSourceUntouched()
    {
        using var ws = new TempWorkspace("hist-move-conflict");
        string data = ws.Dir("profile/data");
        string dest = ws.Dir("profile/data/dest");
        string source = ws.Write("profile/data/move.txt", "move payload");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);

        Assert.True(store.SelectPath(source));
        store.CopySelection(true);
        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == dest);
        await store.PasteAsync();
        await WaitListingAsync(store);
        string moved = Path.Combine(dest, "move.txt");
        await store.UndoAsync();
        await WaitListingAsync(store);
        Assert.True(File.Exists(source));
        File.WriteAllText(moved, "conflict");

        Assert.False(await store.RedoAsync());
        Assert.Equal(NoticeKind.Error, store.Notice.Peek()?.Kind);
        Assert.Contains("无法重做", store.Notice.Peek()!.Text);
        Assert.True(File.Exists(source));
        Assert.Equal("move payload", File.ReadAllText(source));
        Assert.Equal("conflict", File.ReadAllText(moved));
        Assert.True(store.CanRedo);
        Assert.False(store.CanUndo);
        Assert.Equal(HistoryEntryState.Redoable, store.HistoryEntries.Single().State);
        await WaitListingAsync(store);
    }

    // ---- Stack semantics ---------------------------------------------------------------------------------

    [Fact]
    public async Task NewOperation_ClearsRedoStack_AndRedoWithoutEntryNotifies()
    {
        using var ws = new TempWorkspace("hist-clear-redo");
        string data = ws.Dir("profile/data");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);

        store.PushUndo(Dummy("旧操作", kind: OperationKind.NewFolder));
        await store.UndoAsync();
        Assert.True(store.CanRedo);
        Assert.Equal("旧操作", store.RedoLabel);

        store.PushUndo(Dummy("新操作", kind: OperationKind.Copy));
        Assert.False(store.CanRedo);
        Assert.Null(store.RedoLabel);
        Assert.True(store.CanUndo);
        Assert.Equal("新操作", store.UndoLabel);
        var only = store.HistoryEntries.Single();
        Assert.Equal("新操作", only.Label);
        Assert.Equal(HistoryEntryState.Undoable, only.State);

        Assert.False(await store.RedoAsync());
        Assert.Equal(NoticeKind.Info, store.Notice.Peek()?.Kind);
        Assert.Contains("没有可重做", store.Notice.Peek()!.Text);
        Assert.Equal("新操作", store.HistoryEntries.Single().Label);
    }

    [Fact]
    public async Task UndoAndRedoStacks_AreBoundedTo24_AndHistorySnapshotIsBounded()
    {
        using var ws = new TempWorkspace("hist-bounds");
        string data = ws.Dir("profile/data");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        Assert.Equal(24, AwafStore.UndoStackLimit);
        Assert.Equal(24, AwafStore.RedoStackLimit);
        Assert.True(AwafStore.HistoryEntryLimit >= AwafStore.UndoStackLimit + AwafStore.RedoStackLimit);

        for (int i = 0; i < 30; i++) store.PushUndo(Dummy("op-" + i, kind: OperationKind.Rename));
        Assert.Equal(24, store.HistoryEntries.Count);
        Assert.Equal("op-29", store.UndoLabel);
        Assert.Equal("op-29", store.HistoryEntries[0].Label);

        for (int i = 0; i < 24; i++) await store.UndoAsync();
        Assert.False(store.CanUndo);
        Assert.True(store.CanRedo);
        Assert.Equal("op-6", store.RedoLabel);
        Assert.Equal(24, store.HistoryEntries.Count);
        Assert.All(store.HistoryEntries, e => Assert.Equal(HistoryEntryState.Redoable, e.State));

        for (int i = 0; i < 24; i++) Assert.True(await store.RedoAsync());
        Assert.False(store.CanRedo);
        Assert.True(store.CanUndo);
        Assert.Equal("op-29", store.UndoLabel);
        Assert.Equal(24, store.HistoryEntries.Count);
        Assert.All(store.HistoryEntries, e => Assert.Equal(HistoryEntryState.Undoable, e.State));
        Assert.False(await store.RedoAsync());
    }

    [Fact]
    public async Task EntryWithoutRedo_IsUndoneOnce_AndNotOfferedOnRedoStack()
    {
        using var ws = new TempWorkspace("hist-no-redo");
        string data = ws.Dir("profile/data");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        int undone = 0;
        store.PushUndo(Dummy("不可重做", () => undone++, redoable: false));

        await store.UndoAsync();
        Assert.Equal(1, undone);
        Assert.False(store.CanUndo);
        Assert.False(store.CanRedo);
        Assert.Null(store.RedoLabel);
        Assert.Empty(store.HistoryEntries);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Equal("已撤销：不可重做", store.Notice.Peek()!.Text);
        Assert.Null(store.Notice.Peek()!.ActionLabel);

        Assert.False(await store.RedoAsync());
        Assert.Equal(NoticeKind.Info, store.Notice.Peek()?.Kind);
        Assert.Equal(1, undone);
    }

    [Fact]
    public async Task UndoReentrancy_IgnoresConcurrentCalls_AndSuppressesNestedPushUndo()
    {
        using var ws = new TempWorkspace("hist-reentrant-undo");
        string data = ws.Dir("profile/data");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int undoCount = 0;
        store.PushUndo(new UndoEntry("阻塞撤销", async () =>
        {
            Interlocked.Increment(ref undoCount);
            store.PushUndo(Dummy("嵌套操作"));
            await gate.Task;
        })
        {
            Redo = () => Task.CompletedTask,
        });
        store.PushUndo(Dummy("上层操作", redoable: false));
        // Undo the top dummy once so the gated entry becomes the top of the stack.
        await store.UndoAsync();
        Assert.Equal("阻塞撤销", store.UndoLabel);

        var first = store.UndoAsync();
        Assert.True(store.IsHistoryBusy);
        Assert.Equal(1, undoCount);
        var second = store.UndoAsync();
        Assert.True(second.IsCompleted);
        var redoDuringUndo = store.RedoAsync();
        Assert.True(redoDuringUndo.IsCompleted);
        Assert.False(await redoDuringUndo);
        gate.SetResult();
        await first;
        await second;

        Assert.Equal(1, undoCount);
        Assert.False(store.IsHistoryBusy);
        Assert.False(store.CanUndo); // nested PushUndo was suppressed
        Assert.True(store.CanRedo);
        var entry = store.HistoryEntries.Single();
        Assert.Equal("阻塞撤销", entry.Label);
        Assert.Equal(HistoryEntryState.Redoable, entry.State);

        Assert.True(await store.RedoAsync());
        Assert.True(store.CanUndo);
        Assert.Equal("阻塞撤销", store.UndoLabel);
        Assert.Single(store.HistoryEntries);
        Assert.Equal("阻塞撤销", store.HistoryEntries[0].Label);
    }

    [Fact]
    public async Task RedoReentrancy_IgnoresConcurrentCallsWhileBusy()
    {
        using var ws = new TempWorkspace("hist-reentrant-redo");
        string data = ws.Dir("profile/data");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int redoCount = 0;
        store.PushUndo(new UndoEntry("阻塞重做", () => Task.CompletedTask)
        {
            Redo = async () =>
            {
                Interlocked.Increment(ref redoCount);
                await gate.Task;
            },
        });
        await store.UndoAsync();
        Assert.True(store.CanRedo);

        var first = store.RedoAsync();
        Assert.True(store.IsHistoryBusy);
        Assert.Equal(1, redoCount);
        var second = store.RedoAsync();
        Assert.True(second.IsCompleted);
        Assert.False(await second);
        var undoDuringRedo = store.UndoAsync();
        Assert.True(undoDuringRedo.IsCompleted);
        gate.SetResult();
        Assert.True(await first);
        await undoDuringRedo;

        Assert.Equal(1, redoCount);
        Assert.False(store.IsHistoryBusy);
        Assert.True(store.CanUndo);
        Assert.False(store.CanRedo);
        Assert.Equal("阻塞重做", store.UndoLabel);
        Assert.Single(store.HistoryEntries);
    }

    [Fact]
    public async Task UndoFailure_RestoresEntryOnUndoStack_AndShowsErrorNotice()
    {
        using var ws = new TempWorkspace("hist-undo-fail");
        string data = ws.Dir("profile/data");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        store.PushUndo(new UndoEntry("失败操作", () => Task.FromException(new InvalidOperationException("磁盘错误")))
        {
            Redo = () => Task.CompletedTask,
        });

        await store.UndoAsync();
        Assert.Equal(NoticeKind.Error, store.Notice.Peek()?.Kind);
        Assert.Contains("无法撤销", store.Notice.Peek()!.Text);
        Assert.Contains("磁盘错误", store.Notice.Peek()!.Text);
        Assert.True(store.CanUndo);
        Assert.False(store.CanRedo);
        Assert.False(store.IsHistoryBusy);
        var entry = store.HistoryEntries.Single();
        Assert.Equal("失败操作", entry.Label);
        Assert.Equal(HistoryEntryState.Undoable, entry.State);
        Assert.Equal("失败操作", store.UndoLabel);
    }

    [Fact]
    public async Task RedoFailure_RestoresEntryOnRedoStack_AndShowsErrorNotice()
    {
        using var ws = new TempWorkspace("hist-redo-fail");
        string data = ws.Dir("profile/data");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        store.PushUndo(new UndoEntry("失败重做", () => Task.CompletedTask)
        {
            Redo = () => Task.FromException(new InvalidOperationException("磁盘已满")),
        });
        await store.UndoAsync();
        Assert.True(store.CanRedo);

        Assert.False(await store.RedoAsync());
        Assert.Equal(NoticeKind.Error, store.Notice.Peek()?.Kind);
        Assert.Contains("无法重做", store.Notice.Peek()!.Text);
        Assert.Contains("磁盘已满", store.Notice.Peek()!.Text);
        Assert.True(store.CanRedo);
        Assert.False(store.CanUndo);
        Assert.False(store.IsHistoryBusy);
        var entry = store.HistoryEntries.Single();
        Assert.Equal("失败重做", entry.Label);
        Assert.Equal(HistoryEntryState.Redoable, entry.State);
        Assert.Equal("失败重做", store.RedoLabel);
    }

    [Fact]
    public async Task HistoryEntries_TrackMixedStackStates_IdsTimestampsAndVersions()
    {
        using var ws = new TempWorkspace("hist-timeline");
        string data = ws.Dir("profile/data");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        int historyVersion = store.HistoryVersion.Peek();
        int undoVersion = store.UndoVersion.Peek();
        int redoVersion = store.RedoVersion.Peek();
        DateTime before = DateTime.Now.AddSeconds(-1);

        store.PushUndo(Dummy("打开 A", kind: OperationKind.NewFolder, detail: "A"));
        store.PushUndo(Dummy("重命名 B", kind: OperationKind.Rename, detail: "B"));
        store.PushUndo(Dummy("复制 C", kind: OperationKind.Copy, detail: "C"));
        Assert.True(store.HistoryVersion.Peek() > historyVersion);
        Assert.True(store.UndoVersion.Peek() > undoVersion);
        Assert.True(store.RedoVersion.Peek() > redoVersion);

        var entries = store.HistoryEntries;
        Assert.Equal(["复制 C", "重命名 B", "打开 A"], entries.Select(e => e.Label));
        Assert.All(entries, e =>
        {
            Assert.True(e.Id > 0);
            Assert.True(e.Timestamp >= before);
            Assert.Equal(HistoryEntryState.Undoable, e.State);
            Assert.True(e.CanRedo);
        });
        Assert.Equal([OperationKind.Copy, OperationKind.Rename, OperationKind.NewFolder], entries.Select(e => e.Kind));
        Assert.Equal("A", entries.Single(e => e.Label == "打开 A").Detail);

        int beforeUndo = store.HistoryVersion.Peek();
        await store.UndoAsync();
        Assert.True(store.HistoryVersion.Peek() > beforeUndo);
        Assert.Equal(HistoryEntryState.Redoable, store.HistoryEntries.Single(e => e.Label == "复制 C").State);
        Assert.Equal(HistoryEntryState.Undoable, store.HistoryEntries.Single(e => e.Label == "重命名 B").State);

        await store.UndoAsync();
        var afterTwoUndos = store.HistoryEntries;
        Assert.Equal(HistoryEntryState.Redoable, afterTwoUndos.Single(e => e.Label == "复制 C").State);
        Assert.Equal(HistoryEntryState.Redoable, afterTwoUndos.Single(e => e.Label == "重命名 B").State);
        Assert.Equal(HistoryEntryState.Undoable, afterTwoUndos.Single(e => e.Label == "打开 A").State);
        Assert.Equal("重命名 B", store.RedoLabel);

        Assert.True(await store.RedoAsync());
        var afterRedo = store.HistoryEntries;
        Assert.Equal(HistoryEntryState.Undoable, afterRedo.Single(e => e.Label == "重命名 B").State);
        Assert.Equal(HistoryEntryState.Redoable, afterRedo.Single(e => e.Label == "复制 C").State);
        Assert.Equal(HistoryEntryState.Undoable, afterRedo.Single(e => e.Label == "打开 A").State);
        Assert.Equal("复制 C", store.RedoLabel);
        Assert.Equal(3, store.HistoryEntries.Count);
    }

    // ---- Archives ----------------------------------------------------------------------------------------

    [Fact]
    public async Task ExtractToSubfolder_UndoAndRedo_RecreatesTheSameFolder()
    {
        using var ws = new TempWorkspace("hist-extract");
        string data = ws.Dir("profile/data");
        WriteZip(ws.PathOf("profile/data/pack.zip"), ("hello.txt", "hi"), ("sub/inner.txt", "inner"));
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        var archive = store.Listing.Peek().Entries.Single(e => e.Name == "pack.zip");
        string folder = ws.PathOf("profile/data/pack");

        var first = await store.ExtractArchiveToSubfolderAsync(archive);
        Assert.True(first.Succeeded, string.Join("; ", first.Errors));
        Assert.True(Directory.Exists(folder));
        var entry = store.HistoryEntries.Single();
        Assert.Equal(OperationKind.Extract, entry.Kind);
        Assert.Equal("解压 pack.zip", entry.Label);
        Assert.Contains("pack", entry.Detail);

        await store.UndoAsync();
        Assert.False(Directory.Exists(folder));
        Assert.True(store.CanRedo);
        Assert.Equal("解压 pack.zip", store.RedoLabel);

        Assert.True(await store.RedoAsync());
        Assert.True(Directory.Exists(folder));
        Assert.Equal("hi", File.ReadAllText(Path.Combine(folder, "hello.txt")));
        Assert.Equal("inner", File.ReadAllText(Path.Combine(folder, "sub", "inner.txt")));
        Assert.Equal("pack", store.SelectedEntries().Single().Name);
        Assert.False(store.CanRedo);
        Assert.Equal(HistoryEntryState.Undoable, store.HistoryEntries.Single().State);

        await store.UndoAsync();
        Assert.False(Directory.Exists(folder));
        Assert.True(await store.RedoAsync());
        Assert.Equal("hi", File.ReadAllText(Path.Combine(folder, "hello.txt")));
    }

    [Fact]
    public async Task ExtractToSubfolder_RedoConflictAndMissingArchive_FailSafely()
    {
        using var ws = new TempWorkspace("hist-extract-fail");
        string data = ws.Dir("profile/data");
        string archivePath = ws.PathOf("profile/data/pack.zip");
        WriteZip(archivePath, ("hello.txt", "hi"));
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        var archive = store.Listing.Peek().Entries.Single(e => e.Name == "pack.zip");
        string folder = ws.PathOf("profile/data/pack");

        Assert.True((await store.ExtractArchiveToSubfolderAsync(archive)).Succeeded);
        await store.UndoAsync();
        Assert.False(Directory.Exists(folder));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "manual.txt"), "manual");

        Assert.False(await store.RedoAsync());
        Assert.Equal(NoticeKind.Error, store.Notice.Peek()?.Kind);
        Assert.Contains("已存在", store.Notice.Peek()!.Text);
        Assert.True(store.CanRedo);
        Assert.Equal("manual", File.ReadAllText(Path.Combine(folder, "manual.txt")));
        Assert.Equal(HistoryEntryState.Redoable, store.HistoryEntries.Single().State);

        Directory.Delete(folder, recursive: true);
        File.Delete(archivePath);
        Assert.False(await store.RedoAsync());
        Assert.Equal(NoticeKind.Error, store.Notice.Peek()?.Kind);
        Assert.Contains("找不到压缩包", store.Notice.Peek()!.Text);
        Assert.False(Directory.Exists(folder));
        Assert.True(store.CanRedo);
        Assert.Equal(HistoryEntryState.Redoable, store.HistoryEntries.Single().State);
    }

    [Fact]
    public async Task CompressSelection_UndoAndRedo_RecreatesTheSameZip()
    {
        using var ws = new TempWorkspace("hist-compress");
        string data = ws.Dir("profile/data");
        string alpha = ws.Write("profile/data/alpha.txt", "hello");
        ws.Write("profile/data/folder/beta.txt", "world");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        Assert.True(store.SelectPath(alpha));

        var created = await store.CompressSelectedAsync();
        Assert.True(created.Succeeded, string.Join("; ", created.Errors));
        string zip = ws.PathOf("profile/data/alpha.zip");
        Assert.True(File.Exists(zip));
        var entry = store.HistoryEntries.Single();
        Assert.Equal(OperationKind.Compress, entry.Kind);
        Assert.Equal("压缩 alpha.zip", entry.Label);
        Assert.Contains("alpha.zip", entry.Detail);

        await store.UndoAsync();
        Assert.False(File.Exists(zip));
        Assert.True(store.CanRedo);
        Assert.Equal("压缩 alpha.zip", store.RedoLabel);

        Assert.True(await store.RedoAsync());
        Assert.True(File.Exists(zip));
        Assert.Equal(["alpha.txt"], ZipEntryNames(zip));
        using (var archive = ZipFile.OpenRead(zip))
        using (var reader = new StreamReader(archive.GetEntry("alpha.txt")!.Open()))
            Assert.Equal("hello", reader.ReadToEnd());
        Assert.True(File.Exists(alpha));
        Assert.False(store.CanRedo);
        Assert.Equal(HistoryEntryState.Undoable, store.HistoryEntries.Single().State);
    }

    [Fact]
    public async Task CompressSelection_RedoConflictAndMissingSource_FailSafely()
    {
        using var ws = new TempWorkspace("hist-compress-fail");
        string data = ws.Dir("profile/data");
        string alpha = ws.Write("profile/data/alpha.txt", "hello");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        Assert.True(store.SelectPath(alpha));
        Assert.True((await store.CompressSelectedAsync()).Succeeded);
        string zip = ws.PathOf("profile/data/alpha.zip");

        await store.UndoAsync();
        Assert.False(File.Exists(zip));
        File.WriteAllText(zip, "user zip");

        Assert.False(await store.RedoAsync());
        Assert.Equal(NoticeKind.Error, store.Notice.Peek()?.Kind);
        Assert.Contains("已存在", store.Notice.Peek()!.Text);
        Assert.Equal("user zip", File.ReadAllText(zip));
        Assert.True(store.CanRedo);
        Assert.Equal(HistoryEntryState.Redoable, store.HistoryEntries.Single().State);

        File.Delete(zip);
        Assert.True(await store.RedoAsync());
        Assert.True(File.Exists(zip));
        await store.UndoAsync();
        Assert.False(File.Exists(zip));
        File.Delete(alpha);

        Assert.False(await store.RedoAsync());
        Assert.Equal(NoticeKind.Error, store.Notice.Peek()?.Kind);
        Assert.Contains("找不到源项目", store.Notice.Peek()!.Text);
        Assert.False(File.Exists(zip));
        Assert.True(store.CanRedo);
        Assert.Equal(HistoryEntryState.Redoable, store.HistoryEntries.Single().State);
    }

    // ---- Recycle Bin -------------------------------------------------------------------------------------

    [Fact]
    public async Task RecycleDelete_UndoRestoresFromRecycleBin_AndRedoDeletesAgain()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ws = new TempWorkspace("hist-recycle");
        string data = ws.Dir("profile/data");
        string note = ws.Write("profile/data/note.txt", "keep note");
        ws.Write("profile/data/sub/inner.txt", "keep inner");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);
        store.SelectAll();
        Assert.Equal(2, store.SelectionCount);

        store.DeleteSelection(permanent: false);
        await TempWorkspace.WaitAsync(() => !File.Exists(note) && !Directory.Exists(ws.PathOf("profile/data/sub")) && store.CanUndo && store.Notice.Peek()?.ActionLabel == "撤销", 10000);
        Assert.False(File.Exists(note));
        Assert.False(Directory.Exists(ws.PathOf("profile/data/sub")));
        Assert.Contains("回收站", store.UndoLabel);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);
        var entry = store.HistoryEntries.Single();
        Assert.Equal(OperationKind.RecycleDelete, entry.Kind);
        Assert.Equal("移到回收站 2 项", entry.Label);
        Assert.Equal(HistoryEntryState.Undoable, entry.State);

        await store.UndoAsync();
        await TempWorkspace.WaitAsync(() => File.Exists(note) && File.Exists(ws.PathOf("profile/data/sub/inner.txt")) && store.CanRedo && store.Notice.Peek()?.ActionLabel == "重做");
        Assert.True(File.Exists(note));
        Assert.Equal("keep note", File.ReadAllText(note));
        Assert.Equal("keep inner", File.ReadAllText(ws.PathOf("profile/data/sub/inner.txt")));
        Assert.True(store.CanRedo);
        Assert.False(store.CanUndo);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Equal("重做", store.Notice.Peek()?.ActionLabel);
        Assert.Equal(HistoryEntryState.Redoable, store.HistoryEntries.Single().State);

        Assert.True(await store.RedoAsync(), store.Notice.Peek()?.Text);
        Assert.False(File.Exists(note));
        Assert.False(Directory.Exists(ws.PathOf("profile/data/sub")));
        Assert.True(store.CanUndo);
        Assert.False(store.CanRedo);
        Assert.Equal(HistoryEntryState.Undoable, store.HistoryEntries.Single().State);
        await WaitListingAsync(store);
    }

    // ---- Shortcuts / palette -----------------------------------------------------------------------------

    [Fact]
    public void ShortcutList_DocumentsUndoRedoAndHistory()
    {
        Assert.Contains(AwafStore.ShortcutList, s => s.Keys.Contains("Ctrl + Z") && s.Description.Contains("撤销"));
        Assert.Contains(AwafStore.ShortcutList, s => s.Keys.Contains("Ctrl + Y") && s.Keys.Contains("Ctrl + Shift + Z") && s.Description.Contains("重做"));
        Assert.Contains(AwafStore.ShortcutList, s => s.Keys.Contains("Ctrl + Shift + O") && s.Description.Contains("操作历史"));
        // The history shortcut must stay distinct from the hidden-files toggle.
        Assert.DoesNotContain(AwafStore.ShortcutList, s => s.Keys == "Ctrl + Shift + H" && s.Description.Contains("历史"));
    }

    [Fact]
    public async Task Palette_ExposesHistoryAndDynamicUndoRedoCommands()
    {
        using var ws = new TempWorkspace("hist-palette");
        string data = ws.Dir("profile/data");
        new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: false, autoLoad: false).Dispose();
        using var store = await OpenStoreAsync(ws, data);

        var initial = store.BuildPaletteItems("");
        var idleUndo = initial.Single(i => i.Id == "cmd-undo");
        var idleRedo = initial.Single(i => i.Id == "cmd-redo");
        Assert.Equal("撤销", idleUndo.Title);
        Assert.Equal("重做", idleRedo.Title);
        Assert.Equal("没有可重做的操作", idleRedo.Subtitle);
        Assert.Equal("Ctrl+Y", idleRedo.Shortcut);
        Assert.Contains(initial, i => i.Id == "cmd-history" && i.Shortcut == "Ctrl+Shift+O");

        store.PushUndo(Dummy("新建文件夹", kind: OperationKind.NewFolder));
        var undoItem = store.BuildPaletteItems("撤销").First(i => i.Id == "cmd-undo");
        Assert.Equal("撤销：新建文件夹", undoItem.Title);

        // The palette is dynamic: an idle redo entry runs as a no-op and stays on the same notice.
        var idleRedoAgain = store.BuildPaletteItems("重做").First(i => i.Id == "cmd-redo");
        store.ExecutePaletteItem(idleRedoAgain);
        Assert.True(store.CanUndo);
        Assert.False(store.CanRedo);

        await store.UndoAsync();
        var redoItem = store.BuildPaletteItems("重做").First(i => i.Id == "cmd-redo");
        Assert.Equal("重做：新建文件夹", redoItem.Title);
        store.ExecutePaletteItem(redoItem);
        await TempWorkspace.WaitAsync(() => store.CanUndo && !store.CanRedo);
        Assert.True(store.CanUndo);
        Assert.False(store.CanRedo);
        Assert.Equal("新建文件夹", store.UndoLabel);

        var historyItem = store.BuildPaletteItems("操作历史").First(i => i.Id == "cmd-history");
        store.ExecutePaletteItem(historyItem);
        Assert.True(store.HistoryOpen.Peek());
        store.CloseHistory();
        Assert.False(store.HistoryOpen.Peek());
    }

    // ---- Headless UI -------------------------------------------------------------------------------------

    [Fact]
    public void Headless_HistoryOverlay_ShortcutRowsKeysButtonsAndEscape()
    {
        using var ws = new TempWorkspace("hist-ui");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/alpha.txt", "alpha");
        using var store = NewUiStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);

        store.PromptNewFolder();
        store.DialogInput.Value = "Notes";
        var submit = store.SubmitDialogAsync("Notes");
        Assert.True(app.WaitUntil(() => submit.IsCompleted && Directory.Exists(ws.PathOf("profile/data/Notes"))));
        Assert.True(app.WaitUntil(() => store.Notice.Peek()?.Kind == NoticeKind.Success && !store.Listing.Peek().Loading
            && store.Listing.Peek().Entries.Any(e => e.Name == "Notes")));
        app.Pump(3);
        string notes = ws.PathOf("profile/data/Notes");
        Assert.NotNull(app.FindById("status-undo"));
        Assert.Null(app.FindById("status-redo"));

        // Ctrl+Shift+O opens the overlay without touching the selection.
        app.PressKey(PhysicalKey.KeyO, KeyModifiers.Control | KeyModifiers.Shift);
        app.Pump(3);
        Assert.True(store.HistoryOpen.Peek());
        Assert.NotNull(app.FindById("history-overlay"));
        Assert.NotNull(app.FindById("history-panel"));
        Assert.NotNull(app.FindById("history-summary"));
        Assert.NotNull(app.FindById("history-undo"));
        Assert.NotNull(app.FindById("history-redo"));
        Assert.NotNull(app.FindById("history-close"));
        Assert.NotNull(app.FindById("history-undo-section"));
        Assert.NotNull(app.FindById("history-redo-section"));
        Assert.True(HasIdPrefix(app, "history-undo-row-"));
        Assert.NotNull(app.FindById("history-redo-empty"));
        Assert.True(app.RequireById("history-redo").IsDisabled);
        Assert.False(app.RequireById("history-undo").IsDisabled);

        // Ctrl+Z while the overlay is focused undoes the operation and turns it into a redo row.
        app.PressKey(PhysicalKey.KeyZ, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => !Directory.Exists(notes) && store.CanRedo && !store.CanUndo));
        app.Pump(3);
        Assert.True(store.HistoryOpen.Peek());
        Assert.NotNull(app.FindById("history-undo-empty"));
        Assert.True(HasIdPrefix(app, "history-redo-row-"));
        Assert.NotNull(app.FindById("status-redo")); // status bar is behind the overlay, still reflecting state
        Assert.Null(app.FindById("status-undo"));

        // Ctrl+Y redoes, Ctrl+Shift+Z also redoes after another undo.
        app.PressKey(PhysicalKey.KeyY, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => Directory.Exists(notes) && store.CanUndo && !store.CanRedo));
        app.Pump(3);
        Assert.True(store.HistoryOpen.Peek());
        Assert.True(HasIdPrefix(app, "history-undo-row-"));
        Assert.NotNull(app.FindById("history-redo-empty"));

        app.PressKey(PhysicalKey.KeyZ, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => !Directory.Exists(notes) && store.CanRedo));
        app.Pump(2);
        app.PressKey(PhysicalKey.KeyZ, KeyModifiers.Control | KeyModifiers.Shift);
        Assert.True(app.WaitUntil(() => Directory.Exists(notes) && store.CanUndo && !store.CanRedo));
        app.Pump(3);
        Assert.True(store.HistoryOpen.Peek());

        // Header buttons: undo then redo inside the overlay.
        app.Click(app.RequireById("history-undo"));
        Assert.True(app.WaitUntil(() => !Directory.Exists(notes) && store.CanRedo && !store.CanUndo));
        app.Pump(3);
        Assert.NotNull(app.FindById("history-redo"));
        app.Click(app.RequireById("history-redo"));
        Assert.True(app.WaitUntil(() => Directory.Exists(notes) && store.CanUndo && !store.CanRedo));
        app.Pump(3);
        Assert.True(store.HistoryOpen.Peek());

        // Esc closes even after a header button was focused, and restores list focus.
        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.False(store.HistoryOpen.Peek());
        Assert.Null(app.FindById("history-overlay"));

        store.SetLight(true);
        app.Pump(3);
        store.OpenHistory();
        app.Pump(3);
        Assert.True(store.HistoryOpen.Peek());
        Assert.NotNull(app.FindById("history-panel"));
        app.Click(app.RequireById("history-close"));
        app.Pump(3);
        Assert.False(store.HistoryOpen.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_HistoryOverlay_PaletteBackdropSelection_StatusBarAndLightTheme()
    {
        using var ws = new TempWorkspace("hist-ui-palette");
        string data = ws.Dir("profile/data");
        string alpha = ws.Write("profile/data/alpha.txt", "alpha");
        using var store = NewUiStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);
        Assert.True(store.SelectPath(alpha));
        app.Pump(3);
        Assert.Equal("alpha.txt", store.SelectedEntries().Single().Name);

        // Open the history overlay from the command palette; selection must remain untouched.
        app.PressKey(PhysicalKey.KeyK, KeyModifiers.Control);
        app.Pump(3);
        Assert.True(store.CommandOpen.Peek());
        store.SetCommandQuery("操作历史");
        app.Pump(2);
        var executed = store.ExecuteSelectedPaletteItem();
        Assert.NotNull(executed);
        Assert.Equal("cmd-history", executed!.Id);
        app.Pump(3);
        Assert.True(store.HistoryOpen.Peek());
        Assert.NotNull(app.FindById("history-overlay"));
        Assert.Equal("alpha.txt", store.SelectedEntries().Single().Name);

        // Clicking the backdrop (outside the centered panel) closes the overlay and preserves selection.
        ClickAt(app, 12, 12);
        Assert.False(store.HistoryOpen.Peek());
        Assert.Null(app.FindById("history-overlay"));
        Assert.Equal("alpha.txt", store.SelectedEntries().Single().Name);

        // Create a folder, then undo/redo through the status bar chips.
        store.PromptNewFolder();
        store.DialogInput.Value = "Notes";
        var submit = store.SubmitDialogAsync("Notes");
        Assert.True(app.WaitUntil(() => submit.IsCompleted && Directory.Exists(ws.PathOf("profile/data/Notes"))));
        Assert.True(app.WaitUntil(() => store.CanUndo && !store.Listing.Peek().Loading));
        app.Pump(3);
        string notes = ws.PathOf("profile/data/Notes");
        Assert.NotNull(app.FindById("status-undo"));
        Assert.Null(app.FindById("status-redo"));

        app.Click(app.RequireById("status-undo"));
        Assert.True(app.WaitUntil(() => !Directory.Exists(notes) && store.CanRedo && !store.CanUndo));
        app.Pump(3);
        Assert.NotNull(app.FindById("status-redo"));
        Assert.Null(app.FindById("status-undo"));
        Assert.Equal("新建文件夹", store.RedoLabel);

        app.Click(app.RequireById("status-redo"));
        Assert.True(app.WaitUntil(() => Directory.Exists(notes) && store.CanUndo && !store.CanRedo));
        app.Pump(3);
        Assert.NotNull(app.FindById("status-undo"));
        Assert.Null(app.FindById("status-redo"));

        // Status-bar history button opens the overlay; Ctrl+Shift+O toggles it closed.
        app.Click(app.RequireById("history-btn"));
        app.Pump(3);
        Assert.True(store.HistoryOpen.Peek());
        Assert.NotNull(app.FindById("history-panel"));
        app.PressKey(PhysicalKey.KeyO, KeyModifiers.Control | KeyModifiers.Shift);
        app.Pump(3);
        Assert.False(store.HistoryOpen.Peek());
        Assert.Null(app.FindById("history-overlay"));

        // Light theme rendering of the overlay stays diagnostic-free.
        store.SetLight(true);
        app.Pump(3);
        store.ToggleHistory();
        app.Pump(3);
        Assert.True(store.HistoryOpen.Peek());
        Assert.NotNull(app.FindById("history-undo-row-" + store.HistoryEntries.Single().Id));
        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.False(store.HistoryOpen.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
