using System.IO.Compression;
using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class UiTests
{
    static AwafStore NewStore(string? indexDirectory = null)
    {
        // SingleViewApplicationLifetime does not clear the thread-local reactive dispatcher on dispose;
        // clear it so this store's State fields bind to the upcoming headless host instead of a previous session.
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false, indexDirectory: indexDirectory);
    }

    static string MakeData(TempWorkspace ws)
    {
        string data = ws.Dir("profile/data");
        ws.Dir("profile/data/Projects");
        ws.Write("profile/data/Projects/inside.txt", "inside the project");
        ws.Write("profile/data/Alpha.txt", "alpha body");
        ws.Write("profile/data/note.txt", "hello note body");
        return data;
    }

    [Fact]
    public void Views_RenderWithoutDiagnostics_DarkLightAndIcons()
    {
        using var ws = new TempWorkspace("ui-views");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);

        Assert.True(app.Navigate(data), "navigation did not settle");
        app.Pump(4);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        Assert.NotNull(app.FindById("tb-new-folder"));
        Assert.NotNull(app.FindById("row-0"));
        Assert.NotNull(app.FindById("preview-pane"));

        store.SetLight(true);
        app.Pump(4);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        store.SetViewMode(ViewMode.Icons);
        app.Pump(4);
        Assert.NotNull(app.FindById("icon-0"));
        Assert.Equal(0, app.ErrorCount);

        store.SetLight(false);
        store.SetAccent("azure");
        app.Pump(4);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal("azure", store.Accent.Peek());
    }

    [Fact]
    public void RowClick_SelectsAndPreviews_DoubleClickOpensFolder_BackReturns()
    {
        using var ws = new TempWorkspace("ui-double");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        app.Click(app.RequireById("row-2"));
        app.Pump(2);
        Assert.Equal("note.txt", store.SelectedEntries().Single().Name);
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data?.Name == "note.txt"));
        Assert.Contains("hello note body", store.Preview.Peek().Data!.Text);

        // Two clicks inside the double-click threshold open the folder in place.
        app.Click(app.RequireById("row-0"));
        app.Click(app.RequireById("row-0"));
        Assert.True(app.WaitUntil(() => string.Equals(store.Listing.Peek().Path, Path.Combine(data, "Projects"), StringComparison.OrdinalIgnoreCase) && !store.Listing.Peek().Loading));
        app.Pump(3);
        Assert.True(store.CanGoBack);
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "inside.txt");

        app.Click(app.RequireById("nav-back"));
        Assert.True(app.WaitUntil(() => string.Equals(store.Listing.Peek().Path, data, StringComparison.OrdinalIgnoreCase) && !store.Listing.Peek().Loading));
        app.Pump(2);
        Assert.Equal(data, store.Listing.Peek().Path);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Keyboard_ArrowsCopySearchAndQuickLook_WorkEndToEnd()
    {
        using var ws = new TempWorkspace("ui-keys");
        string data = MakeData(ws);
        using var store = NewStore(ws.Dir("profile/index"));
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        Assert.Equal("Projects", store.SelectedEntries().Single().Name);

        app.PressKey(PhysicalKey.ArrowDown);
        Assert.Equal("Alpha.txt", store.SelectedEntries().Single().Name);
        app.PressKey(PhysicalKey.ArrowDown);
        Assert.Equal("note.txt", store.SelectedEntries().Single().Name);

        app.PressKey(PhysicalKey.Space);
        Assert.True(store.QuickLookOpen.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Name == "note.txt"));
        app.Pump(2);
        Assert.NotNull(app.FindById("ql-close"));

        app.PressKey(PhysicalKey.ArrowLeft);
        Assert.True(app.WaitUntil(() => store.QuickLook.Peek().Data?.Name == "Alpha.txt" && store.SelectedEntries().Single().Name == "Alpha.txt" && !store.QuickLook.Peek().Loading));
        app.PressKey(PhysicalKey.Escape);
        Assert.False(store.QuickLookOpen.Peek());
        app.Pump(2);

        app.PressKey(PhysicalKey.KeyC, KeyModifiers.Control);
        Assert.NotNull(store.Clipboard);
        Assert.Contains(ws.PathOf("profile/data/Alpha.txt"), store.Clipboard!.Paths);

        // Ctrl+F focuses the real search field, typing filters immediately, Enter commits recursive search.
        app.PressKey(PhysicalKey.KeyF, KeyModifiers.Control);
        app.SendText("note");
        Assert.Equal("note", store.Filter.Peek());
        app.Pump(2);
        Assert.Single(store.Listing.Peek().Entries);
        Assert.Equal("note.txt", store.Listing.Peek().Entries[0].Name);
        app.PressKey(PhysicalKey.Enter);
        Assert.True(app.WaitUntil(() => store.Search.Peek() is { Running: false, Outcome: not null }));
        Assert.Single(store.Search.Peek()!.Outcome!.Hits);

        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.Null(store.Search.Peek());
        Assert.Equal("", store.Filter.Peek());
        Assert.Equal(3, store.Listing.Peek().Entries.Count);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void CommandPalette_CtrlK_TypeQuery_EnterExecutes()
    {
        using var ws = new TempWorkspace("ui-palette");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        app.PressKey(PhysicalKey.KeyK, KeyModifiers.Control);
        Assert.True(store.CommandOpen.Peek());
        app.Pump(3);
        Assert.NotNull(app.FindById("cmdk-input"));
        Assert.NotNull(app.FindById("cmdk-item-0"));

        app.SendText("浅色");
        app.Pump(3);
        Assert.Contains("浅色", store.CommandQuery.Peek());
        app.PressKey(PhysicalKey.Enter);
        app.Pump(3);

        Assert.False(store.CommandOpen.Peek());
        Assert.True(store.IsLight.Peek());
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void ContextMenu_RightClick_PropertiesDialogShowsHash_AndCloses()
    {
        using var ws = new TempWorkspace("ui-menu");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        app.RightClick(app.RequireById("row-2"));
        app.Pump(2);
        Assert.NotNull(store.ContextMenu.Peek());
        var props = app.RequireById("ctx-properties");
        app.Click(props);
        app.Pump(2);
        Assert.Equal(DialogKind.Properties, store.Dialog.Peek()?.Kind);
        Assert.True(app.WaitUntil(() => store.HashState.Peek() is { Computing: false, Value: not null }));

        string expected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(ws.PathOf("profile/data/note.txt"))));
        Assert.Equal(expected, store.HashState.Peek()!.Value);
        Assert.Equal(64, store.HashState.Peek()!.Value!.Length);

        app.Click(app.RequireById("dialog-close"));
        app.Pump(3);
        Assert.Null(store.Dialog.Peek());
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void NewFolder_TypeConfirm_CreatesFolder_AndToastUndoRemovesIt()
    {
        using var ws = new TempWorkspace("ui-newfolder");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        app.Click(app.RequireById("tb-new-folder"));
        app.Pump(3);
        Assert.Equal(DialogKind.Prompt, store.Dialog.Peek()?.Kind);
        var input = app.RequireById("dialog-input");
        Assert.NotNull(input);
        app.Click(input);
        app.PressKey(PhysicalKey.KeyA, KeyModifiers.Control);
        app.SendText("Created");
        app.Pump(3);
        Assert.Equal("Created", store.DialogInput.Peek());

        app.Click(app.RequireById("dialog-confirm"));
        string created = Path.Combine(data, "Created");
        Assert.True(app.WaitUntil(() => Directory.Exists(created) && store.Dialog.Peek() is null));
        Assert.True(app.WaitUntil(() => !store.Listing.Peek().Loading && store.Listing.Peek().Entries.Any(e => e.Name == "Created")));
        app.Pump(3);

        app.Click(app.RequireById("toast-action"));
        Assert.True(app.WaitUntil(() => !Directory.Exists(created)));
        app.Pump(3);
        Assert.DoesNotContain(store.Listing.Peek().Entries, e => e.Name == "Created");
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void SettingsDrawer_AccentThemeToggle_AndEscapeClose()
    {
        using var ws = new TempWorkspace("ui-settings");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        app.Click(app.RequireById("title-settings"));
        app.Pump(3);
        Assert.True(store.SettingsOpen.Peek());

        app.Click(app.RequireById("accent-azure"));
        app.Pump(2);
        Assert.Equal("azure", store.Accent.Peek());

        app.Click(app.RequireById("set-theme-light"));
        app.Pump(3);
        Assert.True(store.IsLight.Peek());

        // Category rail switches from Appearance to Browsing and reveals its controls.
        app.Click(app.RequireById("settings-cat-browsing"));
        app.Pump(3);
        Assert.Equal("browsing", store.SettingsCategory.Peek());
        Assert.Contains("is-active", app.RequireById("settings-cat-browsing").Classes);
        Assert.DoesNotContain("display:none", app.RequireById("settings-panel-browsing").GetAttribute("style") ?? "");

        app.Click(app.RequireById("set-hidden"));
        app.Pump(3);
        Assert.True(store.ShowHidden.Peek());

        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.False(store.SettingsOpen.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void SearchField_FiltersThenCommitsRecursiveSearch_AndClearRestores()
    {
        using var ws = new TempWorkspace("ui-search");
        string data = MakeData(ws);
        ws.Write("profile/data/Projects/note-deep.md", "# deep note");
        using var store = NewStore(ws.Dir("profile/index"));
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        app.Click(app.RequireById("search-input"));
        app.SendText("note");
        app.Pump(3);
        Assert.Equal("note", store.Filter.Peek());
        Assert.Single(store.Listing.Peek().Entries); // only top-level note.txt matches before Enter

        app.PressKey(PhysicalKey.Enter);
        app.Pump(2);
        Assert.True(app.WaitUntil(() => store.Search.Peek() is { Running: false, Outcome: not null }));
        var outcome = store.Search.Peek()!.Outcome!;
        Assert.Equal(2, outcome.Hits.Count);
        Assert.Contains(outcome.Hits, h => h.RelativeFolder == "Projects" && h.Entry.Name == "note-deep.md");
        app.Pump(3);
        Assert.NotNull(app.FindById("search-clear-btn"));

        app.Click(app.RequireById("search-clear-btn"));
        app.Pump(3);
        Assert.Null(store.Search.Peek());
        Assert.Equal("", store.Filter.Peek());
        Assert.Equal(3, store.Listing.Peek().Entries.Count);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void FileWatcher_ExternalAddAndDelete_RefreshesQuietly_AndPreservesFilter()
    {
        using var ws = new TempWorkspace("ui-watch");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);
        Assert.True(store.Watching.Peek());
        Assert.NotNull(app.FindById("watch-chip"));

        store.SetFilter("note");
        app.Pump(2);
        Assert.Single(store.Listing.Peek().Entries);

        string external = ws.Write("profile/data/note-external.txt", "from outside");
        Assert.True(app.WaitUntil(() => store.Listing.Peek().Entries.Any(e => e.Name == "note-external.txt"), 7000), "watcher did not add external file");
        app.Pump(2);
        Assert.Equal("note", store.Filter.Peek());
        Assert.Equal(2, store.Listing.Peek().Entries.Count);

        File.Delete(external);
        Assert.True(app.WaitUntil(() => store.Listing.Peek().Entries.Count == 1, 7000), "watcher did not remove deleted file");
        app.Pump(2);
        Assert.Equal("note", store.Filter.Peek());
        Assert.Equal("note.txt", store.Listing.Peek().Entries[0].Name);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void BatchRename_SelectAllF2_TemplateConfirm_AndToastUndo()
    {
        using var ws = new TempWorkspace("ui-batch");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);

        app.PressKey(PhysicalKey.KeyA, KeyModifiers.Control);
        Assert.Equal(3, store.SelectionCount);
        app.PressKey(PhysicalKey.F2);
        app.Pump(3);
        Assert.Equal(DialogKind.Prompt, store.Dialog.Peek()?.Kind);
        Assert.Equal("批量重命名", store.Dialog.Peek()!.Title);

        var input = app.RequireById("dialog-input");
        app.Click(input);
        app.PressKey(PhysicalKey.KeyA, KeyModifiers.Control);
        app.SendText("Item_{nn}");
        app.Pump(3);
        Assert.Equal("Item_{nn}", store.DialogInput.Peek());
        app.Click(app.RequireById("dialog-confirm"));

        string renamedDir = Path.Combine(data, "Item_01");
        string renamedFile = Path.Combine(data, "Item_02.txt");
        string renamedLast = Path.Combine(data, "Item_03.txt");
        Assert.True(app.WaitUntil(() => Directory.Exists(renamedDir) && File.Exists(renamedFile) && File.Exists(renamedLast) && store.Dialog.Peek() is null));
        app.Pump(3);
        Assert.False(File.Exists(ws.PathOf("profile/data/Alpha.txt")));
        Assert.True(File.Exists(Path.Combine(data, "Item_01", "inside.txt")));

        app.Click(app.RequireById("toast-action"));
        Assert.True(app.WaitUntil(() =>
            File.Exists(ws.PathOf("profile/data/Alpha.txt")) &&
            File.Exists(ws.PathOf("profile/data/note.txt")) &&
            Directory.Exists(ws.PathOf("profile/data/Projects")) &&
            !Directory.Exists(renamedDir) &&
            !File.Exists(renamedFile) &&
            !File.Exists(renamedLast)));
        app.Pump(3);
        Assert.False(Directory.Exists(renamedDir));
        Assert.True(File.Exists(ws.PathOf("profile/data/note.txt")));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void InitialFirstFolderPreview_ResolvesWithoutStuckLoadingState()
    {
        using var ws = new TempWorkspace("ui-folder-preview");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(2);

        // Regression: the first auto-selected entry is "Projects/". Production has no SynchronizationContext;
        // without dispatching continuations back to the UI thread, the selection update was read against the
        // old empty listing and the preview stayed on "正在准备预览…" forever.
        Assert.Equal("Projects", store.SelectedEntries().Single().Name);
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Folder }), "folder preview never resolved");
        app.Pump(3);

        var preview = store.Preview.Peek().Data!;
        Assert.Equal(Path.Combine(data, "Projects"), preview.Path, ignoreCase: true);
        Assert.Equal(1, preview.ChildCount);
        Assert.Equal(FileKind.Folder, preview.FileKind);
        Assert.Null(app.FindById("preview-loading"));
        Assert.NotNull(app.FindById("preview-open"));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void ZipArchive_ShowsEntrySummaryInPreviewPane_AndQuickLook()
    {
        using var ws = new TempWorkspace("ui-zip-preview");
        string data = MakeData(ws);
        string zipPath = Path.Combine(data, "bundle.zip");
        using (var archive = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
        {
            archive.CreateEntry("docs/");
            var readme = archive.CreateEntry("docs/readme.md");
            using (var writer = new StreamWriter(readme.Open())) writer.Write("# Zip readme");
            var dataEntry = archive.CreateEntry("data.txt");
            using (var stream = dataEntry.Open()) stream.Write(new byte[512]);
        }
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(2);

        Assert.True(store.SelectPath(zipPath));
        app.Pump(2);
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Archive }), "zip preview never resolved");
        app.Pump(3);
        var preview = store.Preview.Peek().Data!;
        Assert.Equal(3, preview.ArchiveEntryCount);
        Assert.Equal(512 + System.Text.Encoding.UTF8.GetByteCount("# Zip readme"), preview.ArchiveTotalBytes);
        Assert.Contains(preview.ArchiveEntries!, e => e.Name == "docs/" && e.IsDirectory);
        Assert.Null(app.FindById("preview-loading"));
        Assert.NotNull(app.FindById("preview-open"));

        app.PressKey(PhysicalKey.Space);
        Assert.True(store.QuickLookOpen.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data is { Kind: PreviewKind.Archive }));
        app.Pump(3);
        Assert.Equal(3, store.QuickLook.Peek().Data!.ArchiveEntryCount);
        app.PressKey(PhysicalKey.Escape);
        Assert.False(store.QuickLookOpen.Peek());
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void UpdateDialog_ChecksAndDownloadsWithFakeGitHub_AndExposesGuidanceLinks()
    {
        using var ws = new TempWorkspace("ui-update");
        string data = MakeData(ws);
        byte[] payload = new byte[96_000];
        new Random(9).NextBytes(payload);
        string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));
        string assetUrl = "https://github.com/mrsealhh/awaf/releases/download/v9.9.9/Awaf.exe";
        string json = "{\"tag_name\":\"v9.9.9\",\"name\":\"Awaf v9.9.9 test\",\"body\":\"## Notes\\n- fake update payload\",\"html_url\":\"https://github.com/mrsealhh/awaf/releases/tag/v9.9.9\",\"published_at\":\"2026-12-21T08:00:00Z\",\"draft\":false,\"prerelease\":false,\"assets\":[{\"name\":\"Awaf.exe\",\"size\":" + payload.Length + ",\"browser_download_url\":\"" + assetUrl + "\",\"digest\":\"sha256:" + sha + "\"}]}";
        var handler = new FakeHttpHandler(new()
        {
            ["https://api.github.com/repos/mrsealhh/awaf/releases/latest"] = () => FakeHttpHandler.Text(json),
            [assetUrl] = () => FakeHttpHandler.Bytes(payload),
        });
        using var http = new HttpClient(handler);
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false, updateHttp: http, updateDirectory: ws.PathOf("updates"));
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(2);

        store.OpenUpdateDialog();
        app.Pump(2);
        Assert.True(app.WaitUntil(() => store.Update.Peek().Phase == UpdatePhase.Available && store.Dialog.Peek()?.Kind == DialogKind.Update));
        app.Pump(3);
        Assert.NotNull(app.FindById("update-download"));
        Assert.NotNull(app.FindById("update-open-release"));
        Assert.NotNull(app.FindById("update-open-pages"));

        app.Click(app.RequireById("update-download"));
        Assert.True(app.WaitUntil(() => store.Update.Peek().Phase == UpdatePhase.Ready));
        app.Pump(3);
        Assert.NotNull(app.FindById("update-install"));
        Assert.Equal(sha, store.Update.Peek().ExpectedSha256);
        Assert.True(File.Exists(store.Update.Peek().DownloadPath));

        app.Click(app.RequireById("dialog-x"));
        app.Pump(2);
        Assert.Null(store.Dialog.Peek());
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void ListAndPhotosViews_RenderWithPointerSelection_AndToolbarSwitches()
    {
        using var ws = new TempWorkspace("ui-new-views");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        // Start on details table: four view buttons exist in the toolbar.
        app.Pump(3);
        Assert.NotNull(app.FindById("view-details"));
        Assert.NotNull(app.FindById("view-icons"));
        Assert.NotNull(app.FindById("view-list"));
        Assert.NotNull(app.FindById("view-photos"));
        Assert.NotNull(app.FindById("row-0"));

        app.Click(app.RequireById("view-list"));
        app.Pump(4);
        Assert.Equal(Awaf.App.ViewMode.List, store.ViewMode.Peek());
        Assert.Null(app.FindById("row-0"));
        Assert.NotNull(app.FindById("list-item-0"));
        Assert.NotNull(app.FindById("list-item-2"));

        app.Click(app.RequireById("list-item-1"));
        app.Pump(2);
        var listRows = store.CurrentRows;
        Assert.True(store.IsSelected(listRows[1].Path));
        Assert.True(app.WaitUntil(() => store.Preview.Peek().Data?.Path == listRows[1].Path));

        app.Click(app.RequireById("view-photos"));
        app.Pump(4);
        Assert.Equal(Awaf.App.ViewMode.Photos, store.ViewMode.Peek());
        Assert.Null(app.FindById("list-item-0"));
        Assert.NotNull(app.FindById("photo-0"));
        Assert.NotNull(app.FindById("photo-2"));
        app.Click(app.RequireById("photo-0"));
        app.Pump(2);
        Assert.True(store.IsSelected(listRows[0].Path));
        Assert.True(app.WaitUntil(() => store.Preview.Peek().Data?.Path == listRows[0].Path));

        // Ctrl+1 returns to details; Ctrl+4 jumps straight back to photos.
        app.PressKey(PhysicalKey.Digit1, KeyModifiers.Control);
        app.Pump(3);
        Assert.Equal(Awaf.App.ViewMode.Details, store.ViewMode.Peek());
        Assert.NotNull(app.FindById("row-0"));
        app.PressKey(PhysicalKey.Digit4, KeyModifiers.Control);
        app.Pump(3);
        Assert.Equal(Awaf.App.ViewMode.Photos, store.ViewMode.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void ZipContextMenu_ExtractToSubfolder_ShowsToastUndo_AndRemovesFolder()
    {
        using var ws = new TempWorkspace("ui-zip-extract");
        string data = MakeData(ws);
        string zipPath = Path.Combine(data, "Bundle.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("docs/readme.txt");
            using var writer = new StreamWriter(entry.Open(), System.Text.Encoding.UTF8);
            writer.Write("hello from archive");
        }
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        int index = store.CurrentRows.Select((e, i) => (e, i)).First(x => x.e.Name == "Bundle.zip").i;
        app.RightClick(app.RequireById("row-" + index));
        app.Pump(2);
        Assert.NotNull(store.ContextMenu.Peek());
        Assert.NotNull(app.FindById("ctx-extract-subfolder"));
        Assert.NotNull(app.FindById("ctx-extract-here"));

        app.Click(app.RequireById("ctx-extract-subfolder"));
        string extracted = Path.Combine(data, "Bundle");
        Assert.True(app.WaitUntil(() => Directory.Exists(extracted) && File.Exists(Path.Combine(extracted, "docs", "readme.txt")) && store.Dialog.Peek() is null));
        Assert.True(app.WaitUntil(() => store.Notice.Peek()?.ActionLabel == "撤销" && store.IsSelected(extracted)));
        app.Pump(3);
        Assert.NotNull(store.Notice.Peek());

        app.Click(app.RequireById("toast-action"));
        Assert.True(app.WaitUntil(() => !Directory.Exists(extracted)));
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void TabContextMenu_RenameDuplicatePinAndClose_WorkThroughHeadlessUI()
    {
        using var ws = new TempWorkspace("ui-tab-menu");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, height: 1400);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        app.RightClick(app.RequireById("tab-row-0"));
        app.Pump(2);
        Assert.NotNull(store.TabMenu.Peek());
        Assert.NotNull(app.FindById("tab-menu-rename"));
        Assert.NotNull(app.FindById("tab-menu-duplicate"));
        Assert.NotNull(app.FindById("tab-menu-pin"));
        Assert.NotNull(app.FindById("tab-menu-close-others"));
        Assert.NotNull(app.FindById("tab-menu-close"));

        app.Click(app.RequireById("tab-menu-rename"));
        app.Pump(3);
        Assert.Null(store.TabMenu.Peek());
        Assert.Equal(DialogKind.Prompt, store.Dialog.Peek()?.Kind);
        var input = app.RequireById("dialog-input");
        app.Click(input);
        app.PressKey(PhysicalKey.KeyA, KeyModifiers.Control);
        app.SendText("项目工作台");
        app.Pump(2);
        app.Click(app.RequireById("dialog-confirm"));
        Assert.True(app.WaitUntil(() => store.Dialog.Peek() is null && store.ActiveTabModel.Title == "项目工作台"));
        app.Pump(3);

        app.RightClick(app.RequireById("tab-row-0"));
        app.Pump(2);
        app.Click(app.RequireById("tab-menu-duplicate"));
        Assert.True(app.WaitUntil(() => store.Tabs.Count == 2 && store.ActiveTab.Peek() == 1 && store.Listing.Peek().LoadedAt != DateTime.MinValue));
        app.Pump(3);
        Assert.Equal("项目工作台", store.ActiveTabModel.Title);
        Assert.NotNull(app.FindById("tab-row-1"));

        app.RightClick(app.RequireById("tab-row-1"));
        app.Pump(2);
        app.Click(app.RequireById("tab-menu-pin"));
        Assert.True(app.WaitUntil(() => store.Tabs[1].Pinned));
        app.Pump(3);

        app.RightClick(app.RequireById("tab-row-1"));
        app.Pump(2);
        app.Click(app.RequireById("tab-menu-close"));
        Assert.True(app.WaitUntil(() => store.Tabs.Count == 1 && store.ActiveTab.Peek() == 0));
        app.Pump(3);

        app.RightClick(app.RequireById("tab-row-0"));
        app.Pump(2);
        Assert.NotNull(store.TabMenu.Peek());
        app.PressKey(PhysicalKey.Escape);
        Assert.Null(store.TabMenu.Peek());
        app.Pump(2);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void ColumnsView_ToolbarShortcutSettings_LoadsChildPaneAndNavigates()
    {
        using var ws = new TempWorkspace("ui-columns");
        string data = MakeData(ws);
        ws.Dir("profile/data/Projects/Deep");
        ws.Write("profile/data/Projects/Deep/leaf.txt", "leaf");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        var columnsButton = app.RequireById("view-columns");
        Assert.NotNull(columnsButton);
        Assert.NotNull(app.FindById("view-details"));
        Assert.NotNull(app.FindById("view-icons"));
        Assert.NotNull(app.FindById("view-list"));
        Assert.NotNull(app.FindById("view-photos"));

        // Enabling Columns while the selected entry is a folder loads its child column.
        app.Click(columnsButton);
        Assert.Equal(Awaf.App.ViewMode.Columns, store.ViewMode.Peek());
        string projects = Path.Combine(data, "Projects");
        Assert.True(app.WaitUntil(() =>
        {
            var state = store.Columns.Peek();
            return state.Panes.Count == 1 && !state.Panes[0].Loading && state.Panes[0].Path == projects;
        }));
        app.Pump(3);
        Assert.NotNull(app.FindById("column-0"));
        Assert.NotNull(app.FindById("column-1"));
        Assert.NotNull(app.FindById("column-1-row-0"));
        Assert.Null(app.FindById("row-0"));

        // Selecting a file in column 0 closes child columns and previews the file.
        app.Click(app.RequireById("column-0-row-2"));
        app.Pump(3);
        Assert.Equal("note.txt", store.SelectedEntries().Single().Name);
        Assert.Empty(store.Columns.Peek().Panes);
        Assert.Null(app.FindById("column-1"));
        Assert.True(app.WaitUntil(() => store.Preview.Peek().Data?.Name == "note.txt"));

        // Selecting a folder row in column 0 loads its entries into column 1.
        app.Click(app.RequireById("column-0-row-0"));
        Assert.True(app.WaitUntil(() =>
        {
            var state = store.Columns.Peek();
            return state.Panes.Count == 1 && !state.Panes[0].Loading && state.Panes[0].Path == projects;
        }));
        app.Pump(3);
        Assert.NotNull(app.FindById("column-1-row-0"));

        // Selecting a file inside column 1 updates the shared selection and keeps the column.
        app.Click(app.RequireById("column-1-row-1"));
        app.Pump(3);
        Assert.Equal("inside.txt", store.SelectedEntries().Single().Name);
        Assert.True(app.WaitUntil(() => store.Preview.Peek().Data?.Name == "inside.txt"));
        Assert.Single(store.Columns.Peek().Panes);

        // Selecting a subdirectory in column 1 opens column 2.
        app.Click(app.RequireById("column-1-row-0"));
        string deep = Path.Combine(projects, "Deep");
        Assert.True(app.WaitUntil(() =>
        {
            var state = store.Columns.Peek();
            return state.Panes.Count == 2 && !state.Panes[1].Loading && state.Panes[1].Path == deep;
        }));
        app.Pump(3);
        Assert.NotNull(app.FindById("column-2"));
        Assert.NotNull(app.FindById("column-2-row-0"));

        // Double-clicking a folder navigates the tab and resets columns to the new current folder.
        Thread.Sleep(480);
        app.Click(app.RequireById("column-1-row-0"));
        app.Click(app.RequireById("column-1-row-0"));
        Assert.True(app.WaitUntil(() =>
        {
            var listing = store.Listing.Peek();
            return string.Equals(listing.Path, deep, StringComparison.OrdinalIgnoreCase) && !listing.Loading;
        }));
        app.Pump(3);
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "leaf.txt");
        Assert.Empty(store.Columns.Peek().Panes);
        Assert.NotNull(app.FindById("column-0"));
        Assert.Null(app.FindById("column-1"));

        // Ctrl+1 returns to details, Ctrl+5 jumps straight back to columns.
        app.PressKey(PhysicalKey.Digit1, KeyModifiers.Control);
        app.Pump(3);
        Assert.Equal(Awaf.App.ViewMode.Details, store.ViewMode.Peek());
        Assert.NotNull(app.FindById("row-0"));
        Assert.Null(app.FindById("column-0"));

        app.PressKey(PhysicalKey.Digit5, KeyModifiers.Control);
        app.Pump(3);
        Assert.Equal(Awaf.App.ViewMode.Columns, store.ViewMode.Peek());
        Assert.NotNull(app.FindById("column-0"));

        // Settings exposes all five default views, including the wrapped columns segment.
        store.SetViewMode(Awaf.App.ViewMode.Details);
        app.Pump(2);
        store.OpenSettings("browsing");
        app.Pump(3);
        Assert.NotNull(app.FindById("set-view-details"));
        Assert.NotNull(app.FindById("set-view-icons"));
        Assert.NotNull(app.FindById("set-view-list"));
        Assert.NotNull(app.FindById("set-view-photos"));
        Assert.NotNull(app.FindById("set-view-columns"));
        var columnsSetting = app.RequireById("set-view-columns");
        var settingsScroll = app.Descendants().FirstOrDefault(e => e.Classes.Contains("settings-scroll"));
        var scrollController = settingsScroll?.ScrollController ?? settingsScroll?.GetScrollContainer();
        if (settingsScroll is not null && scrollController is not null)
        {
            double desired = columnsSetting.BoundingRect.Y + scrollController.OffsetY - settingsScroll.BoundingRect.Y - 180;
            desired = Math.Clamp(desired, 0, Math.Max(0, scrollController.MaxOffset.Y));
            _ = scrollController.ScrollTo(scrollController.OffsetX, desired, AwAUI.UI.ScrollAnimation.Instant);
            app.Pump(3);
        }
        app.Click(app.RequireById("set-view-columns"));
        app.Pump(3);
        Assert.Equal(Awaf.App.ViewMode.Columns, store.ViewMode.Peek());
        app.Click(app.RequireById("settings-close"));
        app.Pump(3);
        Assert.False(store.SettingsOpen.Peek());

        // Command palette exposes cmd-view-columns.
        Assert.Contains(store.BuildPaletteItems("分栏"), item => item.Id == "cmd-view-columns");
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
