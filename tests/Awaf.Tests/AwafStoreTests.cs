using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class AwafStoreTests
{
    static string SettingsPath(TempWorkspace ws) => ws.PathOf("profile/settings.json");

    static async Task<AwafStore> OpenAsync(TempWorkspace ws, string folder, bool restore = false)
    {
        var store = new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: restore, autoLoad: false, indexDirectory: ws.Dir("profile/index"));
        await store.NavigateAsync(folder);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().LoadedAt != DateTime.MinValue && string.Equals(store.Listing.Peek().Path, Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase));
        return store;
    }

    static async Task WaitPreviewAsync(AwafStore store)
    {
        await Task.Delay(30);
        await TempWorkspace.WaitAsync(() => !store.Preview.Peek().Loading);
    }

    [Fact]
    public async Task Navigate_LoadsSortsSelectsFirst_AndTracksHistory()
    {
        using var ws = new TempWorkspace("nav");
        string data = ws.Dir("profile/data");
        ws.Dir("profile/data/Projects");
        ws.Write("profile/data/alpha.txt", "a");
        ws.Write("profile/data/zeta.txt", "z");
        ws.Write("profile/data/Projects/inner.txt", "inner");

        using var store = await OpenAsync(ws, data);
        var listing = store.Listing.Peek();
        Assert.True(listing.Success);
        Assert.Equal(["Projects", "alpha.txt", "zeta.txt"], listing.Entries.Select(e => e.Name));
        Assert.Equal("Projects", store.SelectedEntries().Single().Name);
        Assert.True(store.CanGoBack); // the initial tab started at Home before navigating into the folder
        Assert.True(store.CanGoUp);

        await store.NavigateAsync(ws.PathOf("profile/data/Projects"));
        await TempWorkspace.WaitAsync(() => store.Listing.Peek().Path.EndsWith("Projects", StringComparison.OrdinalIgnoreCase));
        Assert.True(store.CanGoBack);

        await store.GoBackAsync();
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == data);
        Assert.Equal(data, store.Listing.Peek().Path);
        Assert.True(store.CanGoForward);

        await store.GoForwardAsync();
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path.EndsWith("Projects", StringComparison.OrdinalIgnoreCase));
        Assert.EndsWith("Projects", store.Listing.Peek().Path, StringComparison.OrdinalIgnoreCase);

        await store.NavigateUpAsync();
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == data);
        Assert.Equal(data, store.Listing.Peek().Path);
    }

    [Fact]
    public async Task FilterAndSort_UpdateEntriesWithoutReloading()
    {
        using var ws = new TempWorkspace("filter");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/a.txt", new string('a', 10));
        ws.Write("profile/data/b.txt", new string('b', 30));
        ws.Write("profile/data/c.md", new string('c', 20));

        using var store = await OpenAsync(ws, data);
        store.SetFilter("txt");
        Assert.Equal(["a.txt", "b.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        store.SelectAll();
        Assert.Equal(2, store.SelectionCount);

        store.ClearFilter();
        Assert.Equal(3, store.Listing.Peek().Entries.Count);
        // Selections that still exist remain selected when the filter is cleared.
        Assert.Equal(2, store.SelectionCount);
        store.ClearSelection();

        store.SetSort(SortColumn.Size, false);
        Assert.Equal(["a.txt", "c.md", "b.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        store.SetSort(SortColumn.Size);
        Assert.True(store.SortDescending.Peek());
        Assert.Equal(["b.txt", "c.md", "a.txt"], store.Listing.Peek().Entries.Select(e => e.Name));

        store.SetSort(SortColumn.Name, false);
        Assert.Equal(["a.txt", "b.txt", "c.md"], store.Listing.Peek().Entries.Select(e => e.Name));
    }

    [Fact]
    public async Task Search_IsRecursive_AndClearRestoresListing()
    {
        using var ws = new TempWorkspace("search");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/notes.txt", "top");
        ws.Write("profile/data/sub/deep-notes.md", "deep");
        ws.Write("profile/data/sub/other.txt", "other");

        using var store = await OpenAsync(ws, data);
        store.SetFilter("notes");
        store.CommitSearch();
        await TempWorkspace.WaitAsync(() => store.Search.Peek() is { Running: false, Outcome: not null });

        var state = store.Search.Peek();
        Assert.NotNull(state);
        Assert.NotNull(state!.Outcome);
        Assert.Equal(2, state.Outcome!.Hits.Count);
        Assert.Contains(state.Outcome.Hits, h => h.Entry.Name == "deep-notes.md" && h.RelativeFolder == "sub");
        Assert.Equal(2, store.CurrentRows.Count);

        store.SelectAll();
        Assert.Equal(2, store.SelectionCount);
        store.ClearSearch();
        Assert.Null(store.Search.Peek());
        Assert.Equal("", store.Filter.Peek());
        Assert.Equal(2, store.Listing.Peek().Entries.Count); // top-level: notes.txt + sub folder
        // The selected top-level "notes.txt" survives clearing the search; the nested hit is dropped.
        Assert.Equal(1, store.SelectionCount);
        Assert.Equal("notes.txt", store.SelectedEntries().Single().Name);
    }

    [Fact]
    public async Task Tabs_NewPinSwitchClose()
    {
        using var ws = new TempWorkspace("tabs");
        string one = ws.Dir("profile/one");
        string two = ws.Dir("profile/two");
        ws.Write("profile/one/a.txt");

        using var store = await OpenAsync(ws, one);
        // Constructor starts with Home; navigating the initial tab turns it into "one".
        Assert.Single(store.Tabs);
        Assert.Equal(one, store.ActiveTabModel.Location);

        await store.NewTabAsync(two);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == two);
        Assert.Equal(2, store.Tabs.Count);
        Assert.Equal(1, store.ActiveTab.Peek());

        store.TogglePinTab(1);
        Assert.True(store.Tabs[1].Pinned);

        await store.NewTabAsync(Locations.Home);
        Assert.Equal(3, store.Tabs.Count);
        Assert.True(store.IsHome);

        await store.SwitchTabAsync(1);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == two);
        Assert.Equal(two, store.Listing.Peek().Path);

        await store.CloseTabAsync(1);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading);
        Assert.Equal(2, store.Tabs.Count);
        Assert.Equal(Locations.Home, store.ActiveTabModel.Location);

        await store.CloseTabAsync(1);
        await TempWorkspace.WaitAsync(() => store.Tabs.Count == 1);
        Assert.Single(store.Tabs);
        Assert.Equal(one, store.ActiveTabModel.Location);

        // Closing the last remaining tab resets it to Home instead of leaving zero tabs.
        await store.CloseTabAsync(0);
        await TempWorkspace.WaitAsync(() => store.IsHome);
        Assert.Single(store.Tabs);
        Assert.True(store.IsHome);
    }

    [Fact]
    public async Task CopyPaste_AndUndo_RestoreDestination()
    {
        using var ws = new TempWorkspace("paste");
        string data = ws.Dir("profile/data");
        string dest = ws.Dir("profile/data/dest");
        ws.Write("profile/data/src.txt", "hello copy");

        using var store = await OpenAsync(ws, data);
        Assert.True(store.SelectPath(ws.PathOf("profile/data/src.txt")));
        store.CopySelection(false);
        Assert.NotNull(store.Clipboard);
        Assert.False(store.Clipboard!.Cut);

        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == dest);
        await store.PasteAsync();
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading);

        string copied = Path.Combine(dest, "src.txt");
        Assert.True(File.Exists(copied));
        Assert.Equal("hello copy", File.ReadAllText(copied));
        Assert.True(store.CanUndo);

        await store.UndoAsync();
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading);
        Assert.False(File.Exists(copied));
        Assert.False(store.CanUndo);
    }

    [Fact]
    public async Task CutPaste_AndUndo_MoveBackToOriginalFolder()
    {
        using var ws = new TempWorkspace("cut");
        string data = ws.Dir("profile/data");
        string dest = ws.Dir("profile/data/dest");
        ws.Write("profile/data/move.txt", "move me");

        using var store = await OpenAsync(ws, data);
        Assert.True(store.SelectPath(ws.PathOf("profile/data/move.txt")));
        store.CopySelection(true);
        Assert.True(store.Clipboard!.Cut);

        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == dest);
        await store.PasteAsync();
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading);

        string moved = Path.Combine(dest, "move.txt");
        Assert.True(File.Exists(moved));
        Assert.False(File.Exists(ws.PathOf("profile/data/move.txt")));
        Assert.Null(store.Clipboard);

        await store.UndoAsync();
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading);
        Assert.True(File.Exists(ws.PathOf("profile/data/move.txt")));
        Assert.False(File.Exists(moved));
    }

    [Fact]
    public async Task NewFolderAndRename_ThroughDialogs_SupportUndo()
    {
        using var ws = new TempWorkspace("prompt");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/alpha.txt", "a");

        using var store = await OpenAsync(ws, data);

        store.PromptNewFolder();
        Assert.Equal(DialogKind.Prompt, store.Dialog.Peek()?.Kind);
        store.DialogInput.Value = "Ideas";
        await store.SubmitDialogAsync("Ideas");
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && Directory.Exists(ws.PathOf("profile/data/Ideas")));
        Assert.Null(store.Dialog.Peek());
        Assert.True(Directory.Exists(ws.PathOf("profile/data/Ideas")));

        await store.UndoAsync();
        await TempWorkspace.WaitAsync(() => !Directory.Exists(ws.PathOf("profile/data/Ideas")));
        Assert.False(Directory.Exists(ws.PathOf("profile/data/Ideas")));

        store.PromptNewFile();
        Assert.Equal(DialogKind.Prompt, store.Dialog.Peek()?.Kind);
        await store.SubmitDialogAsync("plan.txt");
        await TempWorkspace.WaitAsync(() => File.Exists(ws.PathOf("profile/data/plan.txt")));
        Assert.True(File.Exists(ws.PathOf("profile/data/plan.txt")));

        await store.UndoAsync();
        await TempWorkspace.WaitAsync(() => !File.Exists(ws.PathOf("profile/data/plan.txt")));
        Assert.False(File.Exists(ws.PathOf("profile/data/plan.txt")));

        Assert.True(store.SelectPath(ws.PathOf("profile/data/alpha.txt")));
        store.PromptRename();
        Assert.Equal("alpha.txt", store.DialogInput.Peek());
        await store.SubmitDialogAsync("renamed.txt");
        await TempWorkspace.WaitAsync(() => File.Exists(ws.PathOf("profile/data/renamed.txt")));
        Assert.True(File.Exists(ws.PathOf("profile/data/renamed.txt")));
        Assert.False(File.Exists(ws.PathOf("profile/data/alpha.txt")));

        await store.UndoAsync();
        await TempWorkspace.WaitAsync(() => File.Exists(ws.PathOf("profile/data/alpha.txt")));
        Assert.True(File.Exists(ws.PathOf("profile/data/alpha.txt")));
        Assert.False(File.Exists(ws.PathOf("profile/data/renamed.txt")));
    }

    [Fact]
    public async Task PromptValidation_KeepsDialogOpen_AndNotifies()
    {
        using var ws = new TempWorkspace("invalid");
        string data = ws.Dir("profile/data");
        using var store = await OpenAsync(ws, data);
        store.PromptNewFolder();
        await store.SubmitDialogAsync("bad/name");
        Assert.NotNull(store.Dialog.Peek());
        Assert.Equal(NoticeKind.Error, store.Notice.Peek()?.Kind);
        store.CloseDialog();
        Assert.Null(store.Dialog.Peek());
    }

    [Fact]
    public async Task PermanentDelete_RequiresConfirmation()
    {
        using var ws = new TempWorkspace("delete");
        string data = ws.Dir("profile/data");
        string file = ws.Write("profile/data/bye.txt", "bye");
        using var store = await OpenAsync(ws, data);
        Assert.True(store.SelectPath(file));

        store.DeleteSelection(permanent: true);
        Assert.Equal(DialogKind.Confirm, store.Dialog.Peek()?.Kind);
        Assert.True(store.Dialog.Peek()!.Danger);
        Assert.True(File.Exists(file));

        await store.SubmitDialogAsync("");
        await TempWorkspace.WaitAsync(() => !File.Exists(file));
        Assert.False(File.Exists(file));
        Assert.Null(store.Dialog.Peek());
    }

    [Fact]
    public async Task PreferencesAndSession_PersistAcrossStores()
    {
        using var ws = new TempWorkspace("persist");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/a.txt", "a");

        using (var store = await OpenAsync(ws, data))
        {
            store.SetLight(true);
            store.SetAccent("violet");
            store.SetViewMode(ViewMode.Icons);
            store.SetSort(SortColumn.Size, true);
            store.PinFavorite(data);
            store.Persist();
        }

        var restored = new AwafStore(persist: true, settingsPath: SettingsPath(ws), restoreSession: true, autoLoad: false);
        try
        {
            Assert.True(restored.IsLight.Peek());
            Assert.Equal("violet", restored.Accent.Peek());
            Assert.Equal(ViewMode.Icons, restored.ViewMode.Peek());
            Assert.Equal(SortColumn.Size, restored.SortColumn.Peek());
            Assert.True(restored.SortDescending.Peek());
            Assert.Contains(data, restored.PinnedFavorites);
            Assert.Single(restored.Tabs);
            Assert.Equal(data, restored.ActiveTabModel.Location);
            var saved = SettingsStore.Load(SettingsPath(ws));
            Assert.Equal("violet", saved.Accent);
            Assert.True(saved.IsLight);
        }
        finally
        {
            restored.Dispose();
        }
    }

    [Fact]
    public async Task CommandPalette_FiltersCommandsAndExecutesSelection()
    {
        using var ws = new TempWorkspace("palette");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/a.txt", "a");
        using var store = await OpenAsync(ws, data);

        store.OpenCommandPalette();
        Assert.True(store.CommandOpen.Peek());
        store.SetCommandQuery("浅色");
        var items = store.BuildPaletteItems(store.CommandQuery.Peek());
        Assert.Contains(items, i => i.Id == "cmd-theme");
        Assert.All(items.Take(1), i => Assert.Equal("cmd-theme", i.Id));
        var executed = store.ExecuteSelectedPaletteItem();
        Assert.NotNull(executed);
        Assert.False(store.CommandOpen.Peek());
        Assert.True(store.IsLight.Peek());

        var placeItems = store.BuildPaletteItems("下载");
        Assert.Contains(placeItems, i => i.Id == "place:downloads");
    }

    [Fact]
    public async Task QuickLook_NavigatesAndCloses()
    {
        using var ws = new TempWorkspace("quicklook");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/a.txt", "alpha body");
        ws.Write("profile/data/b.md", "# Beta");
        using var store = await OpenAsync(ws, data);
        await WaitPreviewAsync(store);

        Assert.True(store.SelectPath(ws.PathOf("profile/data/a.txt")));
        store.OpenQuickLook();
        Assert.True(store.QuickLookOpen.Peek());
        await TempWorkspace.WaitAsync(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data is not null);
        Assert.Equal("a.txt", store.QuickLook.Peek().Data!.Name);
        Assert.Contains("alpha body", store.QuickLook.Peek().Data!.Text);

        store.QuickLookStep(1);
        await TempWorkspace.WaitAsync(() => store.QuickLook.Peek().Data?.Name == "b.md" && !store.QuickLook.Peek().Loading);
        Assert.Equal("b.md", store.QuickLook.Peek().Data!.Name);
        Assert.Equal("b.md", store.SelectedEntries().Single().Name);

        store.CloseQuickLook();
        Assert.False(store.QuickLookOpen.Peek());
        Assert.Null(store.QuickLook.Peek().Data);
    }

    [Fact]
    public async Task BatchRename_ThroughPrompt_AndUndo_RestoresEveryName()
    {
        using var ws = new TempWorkspace("batch-store");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/Alpha.txt", "alpha");
        ws.Write("profile/data/Beta.txt", "beta");
        ws.Write("profile/data/Gamma.md", "gamma");
        using var store = await OpenAsync(ws, data);

        Assert.True(store.SelectPath(ws.PathOf("profile/data/Alpha.txt")));
        store.SelectAll();
        Assert.Equal(3, store.SelectionCount);
        store.PromptRename();
        Assert.Equal(DialogKind.Prompt, store.Dialog.Peek()?.Kind);
        Assert.Equal("批量重命名", store.Dialog.Peek()!.Title);
        Assert.Equal("{name}_{n}", store.DialogInput.Peek());

        await store.SubmitDialogAsync("{name}_{nn}");
        await TempWorkspace.WaitAsync(() => File.Exists(ws.PathOf("profile/data/Gamma_03.md")));
        Assert.True(File.Exists(ws.PathOf("profile/data/Alpha_01.txt")));
        Assert.True(File.Exists(ws.PathOf("profile/data/Beta_02.txt")));
        Assert.True(File.Exists(ws.PathOf("profile/data/Gamma_03.md")));
        Assert.False(File.Exists(ws.PathOf("profile/data/Alpha.txt")));
        Assert.Null(store.Dialog.Peek());
        Assert.True(store.CanUndo);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);

        await store.UndoAsync();
        await TempWorkspace.WaitAsync(() => File.Exists(ws.PathOf("profile/data/Alpha.txt")));
        Assert.True(File.Exists(ws.PathOf("profile/data/Alpha.txt")));
        Assert.True(File.Exists(ws.PathOf("profile/data/Beta.txt")));
        Assert.True(File.Exists(ws.PathOf("profile/data/Gamma.md")));
        Assert.False(File.Exists(ws.PathOf("profile/data/Alpha_01.txt")));
        Assert.Equal("alpha", File.ReadAllText(ws.PathOf("profile/data/Alpha.txt")));
    }

    [Fact]
    public async Task BatchRename_InvalidTemplate_KeepsDialogAndDoesNotTouchFiles()
    {
        using var ws = new TempWorkspace("batch-invalid");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/Alpha.txt", "alpha");
        ws.Write("profile/data/Beta.txt", "beta");
        using var store = await OpenAsync(ws, data);
        store.SelectAll();
        store.PromptRename();
        await store.SubmitDialogAsync("static");
        Assert.NotNull(store.Dialog.Peek());
        Assert.Equal(NoticeKind.Error, store.Notice.Peek()?.Kind);
        Assert.True(File.Exists(ws.PathOf("profile/data/Alpha.txt")));
        Assert.True(File.Exists(ws.PathOf("profile/data/Beta.txt")));
        store.CloseDialog();
    }

}
