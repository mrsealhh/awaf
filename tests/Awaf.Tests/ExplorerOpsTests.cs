using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class ExplorerOpsTests
{
    static AwafStore NewStore()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false);
    }

    static async Task AwaitUi(HeadlessApp app, Task task, int timeoutMs = 10000)
    {
        app.WaitUntil(() => task.IsCompleted, timeoutMs);
        Assert.True(task.IsCompleted, "UI-thread operation did not complete");
        await task;
    }

    static async Task<AwafStore> OpenAsync(TempWorkspace ws, string folder)
    {
        var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        await store.NavigateAsync(folder);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && string.Equals(store.Listing.Peek().Path, Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase));
        return store;
    }

    static int RowIndex(AwafStore store, string name) =>
        store.CurrentRows.Select((e, i) => (e, i)).First(x => string.Equals(x.e.Name, name, StringComparison.OrdinalIgnoreCase)).i;

    static string RowId(AwafStore store, string name) => "row-" + RowIndex(store, name);

    // ---- Invert selection / select none -----------------------------------------------------------------

    [Fact]
    public async Task InvertSelection_And_SelectNone_ToggleCurrentRowsAndAnchor()
    {
        using var ws = new TempWorkspace("invert-basic");
        string data = ws.Dir("data");
        ws.Write("data/a.txt", "a");
        ws.Write("data/b.txt", "b");
        ws.Write("data/c.txt", "c");
        using var store = await OpenAsync(ws, data);

        string a = ws.PathOf("data/a.txt");
        string b = ws.PathOf("data/b.txt");
        string c = ws.PathOf("data/c.txt");
        Assert.True(store.SelectPath(b));
        int version = store.SelectionVersion.Value;

        store.InvertSelection();
        Assert.True(store.SelectionVersion.Value > version);
        Assert.Equal(2, store.SelectionCount);
        Assert.True(store.IsSelected(a));
        Assert.False(store.IsSelected(b));
        Assert.True(store.IsSelected(c));
        Assert.Equal(a, store.SelectedEntries()[0].Path);

        // Inverting again flips back to the single remaining row.
        store.InvertSelection();
        Assert.Equal(1, store.SelectionCount);
        Assert.Equal(b, store.SelectedEntries().Single().Path);

        // Selecting all then inverting clears the selection and resets the anchor.
        store.SelectAll();
        Assert.Equal(3, store.SelectionCount);
        store.InvertSelection();
        Assert.Equal(0, store.SelectionCount);
        Assert.False(store.CanSelectNone);
        version = store.SelectionVersion.Value;

        // Select none on an empty selection is a no-op; with a selection it clears and bumps the version.
        store.SelectNone();
        Assert.Equal(0, store.SelectionCount);
        Assert.True(store.SelectPath(a));
        Assert.True(store.CanSelectNone);
        version = store.SelectionVersion.Value;
        store.SelectNone();
        Assert.Equal(0, store.SelectionCount);
        Assert.True(store.SelectionVersion.Value > version);
        Assert.False(store.CanSelectNone);
    }

    [Fact]
    public async Task InvertSelection_OperatesOnSearchResults_AndSecondaryPane()
    {
        using var ws = new TempWorkspace("invert-search-split");
        string data = ws.Dir("data");
        ws.Write("data/notes.txt", "top");
        ws.Write("data/sub/deep-notes.md", "deep");
        ws.Write("data/sub/other.txt", "other");
        string right = ws.Dir("right");
        ws.Write("right/r1.txt", "r1");
        ws.Write("right/r2.txt", "r2");
        ws.Write("right/r3.txt", "r3");
        using var store = await OpenAsync(ws, data);

        // Recursive search lists two hits; invert selects the one not selected.
        store.SetFilter("notes");
        store.CommitSearch();
        await TempWorkspace.WaitAsync(() => store.Search.Peek() is { Running: false, Outcome: not null });
        Assert.Equal(2, store.CurrentRows.Count);
        store.SelectPath(store.CurrentRows[0].Path);
        store.InvertSelection();
        Assert.Equal(1, store.SelectionCount);
        Assert.Equal(store.CurrentRows[1].Path, store.SelectedEntries().Single().Path);
        store.SelectNone();
        Assert.Equal(0, store.SelectionCount);
        store.ClearSearch();
        Assert.True(store.SelectPath(store.CurrentRows[0].Path));

        // Secondary pane invert only touches the active secondary selection.
        store.ToggleDualPane();
        await store.NavigateSecondaryAsync(right);
        store.ActivatePane(PaneSide.Secondary);
        string r1 = ws.PathOf("right/r1.txt");
        string r2 = ws.PathOf("right/r2.txt");
        string r3 = ws.PathOf("right/r3.txt");
        store.SelectSecondarySingle(r2, 1);
        store.InvertSelection();
        Assert.Equal(2, store.SecondarySelectionCount);
        Assert.True(store.IsSecondarySelected(r1));
        Assert.False(store.IsSecondarySelected(r2));
        Assert.True(store.IsSecondarySelected(r3));
        Assert.Equal(1, store.SelectionCount); // primary untouched
        store.SelectNone();
        Assert.Equal(0, store.SecondarySelectionCount);
        Assert.Equal(1, store.SelectionCount);
    }

    // ---- Native .lnk shortcut creation ------------------------------------------------------------------

    [Fact]
    public async Task PasteShortcut_CreatesRealLnk_UniqueNames_AndKeepsClipboard()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ws = new TempWorkspace("paste-shortcut");
        string data = ws.Dir("data");
        string dest = ws.Dir("dest");
        string folder = ws.Dir("data/TargetFolder");
        string alpha = ws.Write("data/Alpha.txt", "alpha");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        Assert.True(store.SelectPath(alpha));
        app.Pump(2);
        store.CopySelection(false);
        Assert.NotNull(store.Clipboard);

        Assert.True(app.Navigate(dest));
        app.Pump(3);
        var firstPaste = store.PasteShortcutsIntoFolderAsync(dest);
        await AwaitUi(app, firstPaste);
        Assert.True(await firstPaste);
        app.Pump(3);
        string lnk1 = Path.Combine(dest, "Alpha.txt - 快捷方式.lnk");
        Assert.True(File.Exists(lnk1));
        Assert.True(new FileInfo(lnk1).Length > 0);
        Assert.Equal(alpha, ShortcutService.TryReadShortcutTarget(lnk1));
        Assert.NotNull(store.Clipboard); // copying a shortcut does not consume the clipboard
        Assert.Contains("已创建 1 个快捷方式", store.Notice.Peek()?.Text ?? "");
        Assert.Contains(store.CurrentRows, e => string.Equals(e.Name, Path.GetFileName(lnk1), StringComparison.OrdinalIgnoreCase));

        // A second paste reserves a unique name instead of overwriting the first shortcut.
        var secondPaste = store.PasteShortcutsIntoFolderAsync(dest);
        await AwaitUi(app, secondPaste);
        Assert.True(await secondPaste);
        app.Pump(3);
        string lnk2 = Path.Combine(dest, "Alpha.txt - 快捷方式 (2).lnk");
        Assert.True(File.Exists(lnk2));
        Assert.Equal(alpha, ShortcutService.TryReadShortcutTarget(lnk2));
        Assert.True(new FileInfo(lnk1).Length > 0);

        // Directory targets get a shortcut too (cut clipboard stays intact and does not move the target).
        Assert.True(app.Navigate(data, folder));
        app.Pump(3);
        Assert.True(store.SelectPath(folder));
        app.Pump(2);
        store.CopySelection(true);
        Assert.True(store.Clipboard!.Cut);
        Assert.True(app.Navigate(dest));
        app.Pump(3);
        var dirPaste = store.PasteShortcutsIntoFolderAsync(dest);
        await AwaitUi(app, dirPaste);
        Assert.True(await dirPaste);
        app.Pump(3);
        string dirLnk = Path.Combine(dest, "TargetFolder - 快捷方式.lnk");
        Assert.True(File.Exists(dirLnk));
        Assert.Equal(folder, ShortcutService.TryReadShortcutTarget(dirLnk));
        Assert.True(Directory.Exists(folder));
        Assert.True(store.Clipboard!.Cut);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public async Task PasteShortcut_SkipsMissingTargets_AndRejectsInvalidDestinations()
    {
        using var ws = new TempWorkspace("paste-shortcut-skip");
        string data = ws.Dir("data");
        string dest = ws.Dir("dest");
        string doomed = ws.Write("data/Doomed.txt", "bye");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        Assert.True(store.SelectPath(doomed));
        app.Pump(2);
        store.CopySelection(false);
        File.Delete(doomed);

        var missingPaste = store.PasteShortcutsIntoFolderAsync(dest);
        await AwaitUi(app, missingPaste);
        Assert.False(await missingPaste);
        app.Pump(2);
        Assert.Empty(Directory.EnumerateFileSystemEntries(dest));
        Assert.Contains("没有可", store.Notice.Peek()?.Text ?? "");
        Assert.NotNull(store.Clipboard);

        // Empty clipboard and virtual/missing destinations fail gracefully with notices.
        store.ClearClipboard();
        var emptyPaste = store.PasteShortcutsIntoFolderAsync(dest);
        await AwaitUi(app, emptyPaste);
        Assert.False(await emptyPaste);
        Assert.Contains("剪贴板为空", store.Notice.Peek()?.Text ?? "");
        var missingDest = store.PasteShortcutsIntoFolderAsync(ws.PathOf("dest/missing"));
        await AwaitUi(app, missingDest);
        Assert.False(await missingDest);
        var homePaste = store.PasteShortcutsIntoFolderAsync(Locations.Home);
        await AwaitUi(app, homePaste);
        Assert.False(await homePaste);
        Assert.Equal(0, app.ErrorCount);
    }

    // ---- Menus, palette and shortcut wiring -------------------------------------------------------------

    [Fact]
    public async Task ContextMenus_ExposeInvertSelectNoneAndPasteShortcut_WithDisabledStates()
    {
        using var ws = new TempWorkspace("explorer-ops-menu");
        string data = ws.Dir("data");
        ws.Write("data/Alpha.txt", "alpha");
        ws.Write("data/Beta.txt", "beta");
        string folder = ws.Dir("data/Folder");
        string target = ws.Dir("target");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);

        // Background menu: new section, paste shortcut disabled without a clipboard, invert/select none states.
        store.SelectNone();
        app.Pump(2);
        store.OpenBackgroundContextMenu(60, 60);
        app.Pump(3);
        Assert.NotNull(app.FindById("bg-new-folder"));
        Assert.NotNull(app.FindById("bg-new-file"));
        Assert.NotNull(app.FindById("bg-paste"));
        var bgShortcut = app.RequireById("bg-paste-shortcut");
        Assert.Contains("disabled", bgShortcut.Classes);
        Assert.NotNull(app.FindById("bg-invert-selection"));
        Assert.NotNull(app.FindById("bg-select-none"));
        Assert.Contains("disabled", app.RequireById("bg-select-none").Classes);
        Assert.DoesNotContain("disabled", app.RequireById("bg-invert-selection").Classes);
        Assert.Contains(app.Descendants(), e => string.Equals(e.TextContent, "新建", StringComparison.Ordinal));
        store.CloseContextMenu();
        app.Pump(2);

        // Folder entry menu exposes paste-shortcut disabled without clipboard, enabled after copying.
        app.RightClick(app.RequireById(RowId(store, "Folder")));
        app.Pump(3);
        Assert.NotNull(app.FindById("ctx-paste-into"));
        Assert.NotNull(app.FindById("ctx-paste-shortcut"));
        Assert.Contains("disabled", app.RequireById("ctx-paste-shortcut").Classes);
        store.CloseContextMenu();
        app.Pump(2);

        // Select Beta, copy, then click invert in the background menu -> Alpha becomes selected.
        Assert.True(store.SelectPath(ws.PathOf("data/Beta.txt")));
        app.Pump(2);
        store.CopySelection(false);
        store.OpenBackgroundContextMenu(60, 60);
        app.Pump(3);
        Assert.DoesNotContain("disabled", app.RequireById("bg-paste-shortcut").Classes);
        Assert.DoesNotContain("disabled", app.RequireById("bg-select-none").Classes);
        app.Click(app.RequireById("bg-invert-selection"));
        app.Pump(3);
        Assert.Equal(2, store.SelectionCount);
        Assert.True(store.IsSelected(ws.PathOf("data/Alpha.txt")));
        Assert.True(store.IsSelected(folder));
        Assert.False(store.IsSelected(ws.PathOf("data/Beta.txt")));

        // Cancel selection from the background menu clears the selection.
        store.OpenBackgroundContextMenu(60, 60);
        app.Pump(3);
        app.Click(app.RequireById("bg-select-none"));
        app.Pump(3);
        Assert.Equal(0, store.SelectionCount);

        // Folder entry menu paste-shortcut creates the .lnk in the folder.
        app.RightClick(app.RequireById(RowId(store, "Folder")));
        app.Pump(3);
        Assert.DoesNotContain("disabled", app.RequireById("ctx-paste-shortcut").Classes);
        app.Click(app.RequireById("ctx-paste-shortcut"));
        Assert.True(app.WaitUntil(() => File.Exists(Path.Combine(folder, "Beta.txt - 快捷方式.lnk"))));
        app.Pump(3);

        // Place/sidebar menu exposes the paste-shortcut variant.
        store.OpenPlaceContextMenu(target, 40, 40);
        app.Pump(3);
        Assert.NotNull(app.FindById("place-paste"));
        Assert.NotNull(app.FindById("place-paste-shortcut"));
        app.Click(app.RequireById("place-paste-shortcut"));
        Assert.True(app.WaitUntil(() => File.Exists(Path.Combine(target, "Beta.txt - 快捷方式.lnk"))));
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void PaletteAndKeymap_ExposeExplorerSelectionAndShortcutCommands()
    {
        using var store = NewStore();
        Assert.Equal("Ctrl+Shift+I", ShortcutCatalog.Find("invert-selection")?.DefaultGesture);
        Assert.NotNull(ShortcutCatalog.Find("invert-selection"));
        var all = store.BuildPaletteItems("");
        Assert.Contains(all, i => i.Id == "cmd-paste-shortcut");
        Assert.Contains(all, i => i.Id == "cmd-invert-selection");
        Assert.Contains(all, i => i.Id == "cmd-select-none");
        Assert.Contains(store.BuildPaletteItems("反向选择"), i => i.Id == "cmd-invert-selection");
        Assert.Contains(store.BuildPaletteItems("粘贴快捷方式"), i => i.Id == "cmd-paste-shortcut");
    }

    [Fact]
    public void CtrlShiftI_InvokesInvertSelection()
    {
        using var ws = new TempWorkspace("invert-key");
        string data = ws.Dir("data");
        ws.Write("data/a.txt", "a");
        ws.Write("data/b.txt", "b");
        ws.Write("data/c.txt", "c");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        Assert.True(store.SelectPath(ws.PathOf("data/b.txt")));
        app.Pump(2);
        app.PressKey(PhysicalKey.KeyI, KeyModifiers.Control | KeyModifiers.Shift);
        app.Pump(3);
        Assert.Equal(2, store.SelectionCount);
        Assert.True(store.IsSelected(ws.PathOf("data/a.txt")));
        Assert.True(store.IsSelected(ws.PathOf("data/c.txt")));
        Assert.Equal(0, app.ErrorCount);
    }
}
