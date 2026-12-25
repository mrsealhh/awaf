using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class QuickSearchTests
{
    static AwafStore NewStore(string indexDirectory)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false, indexDirectory: indexDirectory);
    }

    static (TempWorkspace Ws, string IndexDir, string RootA, string RootB, string Background) MakeWorkspace(string label)
    {
        var ws = new TempWorkspace(label);
        string indexDir = ws.Dir("index");
        string rootA = ws.Dir("rootA");
        string rootB = ws.Dir("rootB");
        string background = ws.Dir("background");
        ws.Write("background/keep.txt", "keep");
        ws.Write("background/other.txt", "other");
        ws.Write("rootA/report.txt", "alpha report root A");
        ws.Write("rootA/sub/alpha-report.cs", "class A {}");
        ws.Write("rootA/alpha-only.txt", "hello");
        ws.Write("rootA/Target Folder/inside.txt", "inside");
        ws.Write("rootA/sub/reveal-me.txt", "reveal");
        ws.Write("rootB/report.txt", "report root B");
        ws.Write("rootB/nested/report.md", "# report");
        ws.Write("rootB/beta.txt", "beta");
        return (ws, indexDir, rootA, rootB, background);
    }

    static bool WaitDone(HeadlessApp app, AwafStore store, int minResults = 0, int timeoutMs = 15000) =>
        app.WaitUntil(() => !store.QuickSearchLoading.Peek() &&
                            store.QuickSearchResults.Peek().Count >= minResults &&
                            (minResults > 0 || !store.QuickSearchLoading.Peek()), timeoutMs);

    static bool WaitQueryDone(HeadlessApp app, AwafStore store, string query, int timeoutMs = 15000) =>
        app.WaitUntil(() => string.Equals(store.QuickSearchQuery.Peek(), query, StringComparison.Ordinal) &&
                            !store.QuickSearchLoading.Peek(), timeoutMs);

    static bool WaitContentDone(HeadlessApp app, AwafStore store, string query, int minResults = 0, int timeoutMs = 15000) =>
        app.WaitUntil(() =>
            string.Equals(store.QuickSearchQuery.Peek(), query, StringComparison.Ordinal) &&
            !store.QuickSearchLoading.Peek() &&
            store.QuickSearchContentResults.Peek().Count >= minResults, timeoutMs);

    [Fact]
    public void Shortcut_OpensOverlay_WithRequiredIds_AndEscClosesRestoringFocus()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-shortcut");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.QuickSearchResultLimit = 200;
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);
        string initialSelection = store.SelectedEntries().Single().Name;
        Assert.Equal("keep.txt", initialSelection);

        app.PressKey(PhysicalKey.KeyS, KeyModifiers.Control | KeyModifiers.Shift);
        app.Pump(3);
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.Equal("自定义范围", store.QuickSearchScopeLabel.Peek());
        Assert.Equal(2, store.QuickSearchTotalRoots.Peek());
        Assert.NotNull(app.FindById("quick-search-overlay"));
        Assert.NotNull(app.FindById("quick-search-panel"));
        Assert.NotNull(app.FindById("quick-search-input"));
        Assert.NotNull(app.FindById("quick-search-results"));
        Assert.NotNull(app.FindById("quick-search-status"));
        Assert.NotNull(app.FindById("quick-search-empty"));
        Assert.NotNull(app.FindById("quick-search-close"));
        Assert.Null(app.FindById("quick-search-row-0"));

        app.SendText("report");
        app.Pump(2);
        Assert.Equal("report", store.QuickSearchQuery.Peek());
        Assert.True(WaitDone(app, store, 4));
        app.Pump(3);
        Assert.Equal(4, store.QuickSearchResults.Peek().Count);
        Assert.NotNull(app.FindById("quick-search-row-0"));
        Assert.NotNull(app.FindById("quick-search-row-3"));
        Assert.Null(app.FindById("quick-search-row-4"));

        // Selection moves inside the overlay and never leaks into the background listing.
        app.PressKey(PhysicalKey.ArrowDown);
        Assert.Equal(1, store.QuickSearchSelectedIndex.Peek());
        Assert.Equal(initialSelection, store.SelectedEntries().Single().Name);

        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.Null(app.FindById("quick-search-overlay"));
        // Closing hides the overlay but preserves the query/results/selection for the next open.
        Assert.Equal("report", store.QuickSearchQuery.Peek());
        Assert.Equal(4, store.QuickSearchResults.Peek().Count);
        Assert.Equal(1, store.QuickSearchSelectedIndex.Peek());
        Assert.True(store.QuickSearchHasPreservedState);
        Assert.False(store.QuickSearchLoading.Peek());
        Assert.Equal(initialSelection, store.SelectedEntries().Single().Name);

        // Focus returned to the workspace: ArrowDown now moves the background selection.
        app.PressKey(PhysicalKey.ArrowDown);
        Assert.Equal("other.txt", store.SelectedEntries().Single().Name);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void PaletteCommand_FindsGlobalQuickSearch_AndOpensOverlay()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-palette");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        app.PressKey(PhysicalKey.KeyK, KeyModifiers.Control);
        app.Pump(3);
        Assert.True(store.CommandOpen.Peek());
        app.SendText("全局搜索");
        app.Pump(3);
        var items = store.BuildPaletteItems(store.CommandQuery.Peek());
        Assert.Equal("cmd-quick-search", items[0].Id);
        Assert.Contains(items, i => i.Shortcut == "Ctrl+Shift+S");

        app.PressKey(PhysicalKey.Enter);
        app.Pump(3);
        Assert.False(store.CommandOpen.Peek());
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.NotNull(app.FindById("quick-search-input"));

        app.SendText("beta");
        Assert.True(WaitDone(app, store, 1));
        Assert.Equal("beta.txt", store.QuickSearchResults.Peek().Single().Name);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Shortcut_GlobalShortcutListMentionsQuickSearch_AndTogglesClosed()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-list");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);
        Assert.Contains(AwafStore.ShortcutList, s => s.Keys.Contains("Ctrl + Shift + S", StringComparison.Ordinal) && s.Description.Contains("快速搜索", StringComparison.Ordinal));

        app.PressKey(PhysicalKey.KeyS, KeyModifiers.Control | KeyModifiers.Shift);
        app.Pump(2);
        Assert.True(store.QuickSearchOpen.Peek());
        // Shortcut pressed while the overlay input is focused toggles it closed.
        app.PressKey(PhysicalKey.KeyS, KeyModifiers.Control | KeyModifiers.Shift);
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.Null(app.FindById("quick-search-overlay"));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Query_SearchesAcrossTwoRoots_ShowsRowsStatusAndIndexMetadata_NoDiagnosticsDarkLight()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-two-roots");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);
        string selectedBefore = store.SelectedEntries().Single().Name;
        string listingBefore = store.Listing.Peek().Path;

        store.OpenQuickSearch();
        app.Pump(3);
        store.SetQuickSearchQuery("report");
        Assert.True(store.QuickSearchLoading.Peek());
        Assert.True(WaitDone(app, store, 4));
        app.Pump(3);

        var results = store.QuickSearchResults.Peek();
        Assert.Equal(4, results.Count);
        Assert.Equal(["report.txt", "report.txt", "report.md", "alpha-report.cs"], results.Select(r => r.Name).ToArray());
        Assert.Equal([1, 1, 1, 2], results.Select(r => r.Score).ToArray());
        Assert.All(results, r => Assert.True(r.FromIndex));
        Assert.Equal([PathUtil.NormalizeOrThrow(rootA), PathUtil.NormalizeOrThrow(rootB), PathUtil.NormalizeOrThrow(rootB), PathUtil.NormalizeOrThrow(rootA)],
            results.Select(r => r.Root).ToArray());
        Assert.Equal(["", "", "nested", "sub"], results.Select(r => r.RelativeFolder).ToArray());

        Assert.Equal(2, store.QuickSearchIndexedRoots.Peek());
        Assert.Equal(2, store.QuickSearchSearchedRoots.Peek());
        Assert.Equal(2, store.QuickSearchRootStatuses.Peek().Count);
        Assert.All(store.QuickSearchRootStatuses.Peek(), status =>
        {
            Assert.True(status.Searched);
            Assert.True(status.Indexed);
            Assert.Null(status.Error);
            Assert.False(status.Truncated);
            Assert.True(status.DirectoriesScanned >= 1);
        });
        Assert.True(store.QuickSearchProgressDirectories.Peek() >= 1);
        Assert.True(store.QuickSearchProgressEntries.Peek() >= 1);
        Assert.True(File.Exists(FilenameIndex.FilePathForRoot(rootA, indexDir)));
        Assert.True(File.Exists(FilenameIndex.FilePathForRoot(rootB, indexDir)));

        string status = store.QuickSearchStatusText;
        Assert.Contains("范围：自定义范围（2 个根目录）", status);
        Assert.Contains("找到 4 项", status);
        Assert.Contains("索引命中 4 项", status);
        Assert.Contains("用时 ", status);
        Assert.Contains(" ms", status);
        Assert.Equal(store.QuickSearchStatusText, store.QuickSearchStatusText);
        Assert.NotNull(app.FindById("quick-search-row-0"));
        Assert.NotNull(app.FindById("quick-search-row-3"));
        Assert.Null(app.FindById("quick-search-row-4"));

        // Background listing, selection and transient search state are untouched.
        Assert.Equal(listingBefore, store.Listing.Peek().Path);
        Assert.Equal(selectedBefore, store.SelectedEntries().Single().Name);
        Assert.Equal("", store.Filter.Peek());
        Assert.Null(store.Search.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        store.SetLight(true);
        app.Pump(4);
        Assert.NotNull(app.FindById("quick-search-overlay"));
        Assert.NotNull(app.FindById("quick-search-row-0"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetLight(false);
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void SmartFilters_TypeExtAndFolders_WorkAcrossRoots()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-filters");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);
        store.OpenQuickSearch();
        app.Pump(2);

        store.SetQuickSearchQuery("report ext:cs");
        Assert.True(WaitDone(app, store, 1));
        Assert.Equal("alpha-report.cs", store.QuickSearchResults.Peek().Single().Name);
        Assert.Equal(FileKind.Code, store.QuickSearchResults.Peek().Single().Entry.Kind);

        store.SetQuickSearchQuery("ext:md");
        Assert.True(WaitDone(app, store, 1));
        Assert.Equal("report.md", store.QuickSearchResults.Peek().Single().Name);

        store.SetQuickSearchQuery("type:folder target");
        Assert.True(WaitDone(app, store, 1));
        var folder = store.QuickSearchResults.Peek().Single();
        Assert.True(folder.IsDirectory);
        Assert.Equal("Target Folder", folder.Name);
        Assert.Equal(FileKind.Folder, folder.Entry.Kind);

        store.SetQuickSearchQuery("type:image");
        Assert.True(WaitDone(app, store, 0));
        Assert.Empty(store.QuickSearchResults.Peek());
        Assert.Null(store.QuickSearchError.Peek());
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Debounce_CoalescesRapidQueries_AndIgnoresStaleResults()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-debounce");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);
        store.OpenQuickSearch();
        app.Pump(2);

        // Rapid edits within the debounce window: only the last query may produce results.
        store.SetQuickSearchQuery("report");
        store.SetQuickSearchQuery("alpha");
        store.SetQuickSearchQuery("beta");
        Assert.True(store.QuickSearchLoading.Peek());
        Assert.Equal("beta", store.QuickSearchQuery.Peek());
        Assert.True(WaitDone(app, store, 1));
        Assert.Equal("beta", store.QuickSearchQuery.Peek());
        Assert.Equal("beta.txt", store.QuickSearchResults.Peek().Single().Name);

        // In-flight search superseded by a new query: stale outcome is discarded.
        store.SetQuickSearchQuery("report");
        Task<bool> first = store.RunQuickSearchNowAsync();
        store.SetQuickSearchQuery("beta");
        Assert.True(store.QuickSearchLoading.Peek());
        Assert.Empty(store.QuickSearchResults.Peek());
        Assert.True(WaitDone(app, store, 1));
        app.WaitUntil(() => first.IsCompleted);
        Assert.True(first.IsCompleted);
        Assert.Equal("beta", store.QuickSearchQuery.Peek());
        Assert.Single(store.QuickSearchResults.Peek());
        Assert.Equal("beta.txt", store.QuickSearchResults.Peek()[0].Name);
        Assert.DoesNotContain(store.QuickSearchResults.Peek(), h => h.Name.Contains("report", StringComparison.OrdinalIgnoreCase));

        // Existing results are cleared immediately when the query changes.
        store.SetQuickSearchQuery("report");
        Assert.True(WaitDone(app, store, 4));
        store.SetQuickSearchQuery("alpha");
        Assert.Empty(store.QuickSearchResults.Peek());
        Assert.True(store.QuickSearchLoading.Peek());
        Assert.True(WaitDone(app, store, 2));
        Assert.Equal(["alpha-only.txt", "alpha-report.cs"], store.QuickSearchResults.Peek().Select(h => h.Name).ToArray());
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void KeyboardNavigation_ArrowsWrap_HomeEndPageKeys_AndActiveRowFollows()
    {
        using var ws = new TempWorkspace("qs-keys");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("items");
        for (int i = 0; i < 12; i++) ws.Write($"items/item-{i:00}.txt", "hello");
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(root);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(root));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(3);
        app.SendText("item");
        Assert.True(WaitDone(app, store, 12));
        app.Pump(3);
        Assert.Equal(12, store.QuickSearchResults.Peek().Count);
        Assert.Equal(0, store.QuickSearchSelectedIndex.Peek());

        app.PressKey(PhysicalKey.ArrowDown);
        Assert.Equal(1, store.QuickSearchSelectedIndex.Peek());
        app.Pump(2);
        Assert.Contains("is-active", app.RequireById("quick-search-row-1").Classes);
        Assert.DoesNotContain("is-active", app.RequireById("quick-search-row-0").Classes);
        app.PressKey(PhysicalKey.ArrowDown);
        Assert.Equal(2, store.QuickSearchSelectedIndex.Peek());
        app.PressKey(PhysicalKey.ArrowUp);
        Assert.Equal(1, store.QuickSearchSelectedIndex.Peek());
        app.PressKey(PhysicalKey.ArrowUp);
        Assert.Equal(0, store.QuickSearchSelectedIndex.Peek());
        app.PressKey(PhysicalKey.ArrowUp);
        Assert.Equal(11, store.QuickSearchSelectedIndex.Peek());
        app.PressKey(PhysicalKey.Home);
        Assert.Equal(0, store.QuickSearchSelectedIndex.Peek());
        app.PressKey(PhysicalKey.End);
        Assert.Equal(11, store.QuickSearchSelectedIndex.Peek());
        app.PressKey(PhysicalKey.PageUp);
        Assert.Equal(3, store.QuickSearchSelectedIndex.Peek());
        app.PressKey(PhysicalKey.PageUp);
        Assert.Equal(0, store.QuickSearchSelectedIndex.Peek());
        app.PressKey(PhysicalKey.PageDown);
        Assert.Equal(8, store.QuickSearchSelectedIndex.Peek());
        app.PressKey(PhysicalKey.PageDown);
        Assert.Equal(11, store.QuickSearchSelectedIndex.Peek());
        Assert.Equal("item-11.txt", store.SelectedQuickSearchHit?.Name);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Enter_OpensSelectedFolder_NavigatesAndClosesOverlay()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-enter");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(3);
        app.SendText("target");
        Assert.True(WaitDone(app, store, 1));
        Assert.Equal("Target Folder", store.QuickSearchResults.Peek().Single().Name);

        app.PressKey(PhysicalKey.Enter);
        string target = PathUtil.NormalizeOrThrow(Path.Combine(rootA, "Target Folder"));
        Assert.True(app.WaitUntil(() => !store.Listing.Peek().Loading &&
                                        string.Equals(store.Listing.Peek().Path, target, StringComparison.OrdinalIgnoreCase)));
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.Null(app.FindById("quick-search-overlay"));
        Assert.Equal("target", store.QuickSearchQuery.Peek());
        Assert.Single(store.QuickSearchResults.Peek());
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "inside.txt");
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void CtrlEnter_RevealsFileAndDirectory_SelectingThemInTheirParentFolder()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-reveal");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        // Reveal a file in its containing folder.
        store.OpenQuickSearch();
        app.Pump(3);
        app.SendText("reveal-me");
        Assert.True(WaitDone(app, store, 1));
        app.PressKey(PhysicalKey.Enter, KeyModifiers.Control);
        string sub = PathUtil.NormalizeOrThrow(Path.Combine(rootA, "sub"));
        Assert.True(app.WaitUntil(() => !store.Listing.Peek().Loading &&
                                        string.Equals(store.Listing.Peek().Path, sub, StringComparison.OrdinalIgnoreCase)));
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.Equal("reveal-me.txt", store.SelectedEntries().Single().Name);

        // Reveal a directory: navigate to its parent and select the directory itself.
        store.OpenQuickSearch();
        app.Pump(3);
        Assert.Equal("reveal-me", store.QuickSearchQuery.Peek());
        store.ClearQuickSearchQuery();
        app.Pump(2);
        app.SendText("target");
        Assert.True(WaitDone(app, store, 1));
        app.PressKey(PhysicalKey.Enter, KeyModifiers.Control);
        string parent = PathUtil.NormalizeOrThrow(rootA);
        Assert.True(app.WaitUntil(() => !store.Listing.Peek().Loading &&
                                        string.Equals(store.Listing.Peek().Path, parent, StringComparison.OrdinalIgnoreCase)));
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.Equal("Target Folder", store.SelectedEntries().Single().Name);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void MouseClickRow_OpensResult_AndCloseButtonAndStatusButtonWork()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-mouse");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(3);
        app.SendText("target");
        Assert.True(WaitDone(app, store, 1));
        app.Pump(3);
        app.Click(app.RequireById("quick-search-row-0"));
        string target = PathUtil.NormalizeOrThrow(Path.Combine(rootA, "Target Folder"));
        Assert.True(app.WaitUntil(() => !store.Listing.Peek().Loading &&
                                        string.Equals(store.Listing.Peek().Path, target, StringComparison.OrdinalIgnoreCase)));
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());

        // Status bar quick search button opens the overlay; the close button closes it.
        app.Click(app.RequireById("quick-search-btn"));
        app.Pump(3);
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.NotNull(app.FindById("quick-search-close"));
        app.Click(app.RequireById("quick-search-close"));
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.Null(app.FindById("quick-search-overlay"));
        Assert.Equal(target, store.Listing.Peek().Path);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void EmptyQueryShowsHint_NoMatchShowsEmptyState()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-empty");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(3);
        Assert.NotNull(app.FindById("quick-search-empty"));
        Assert.Empty(store.QuickSearchResults.Peek());
        Assert.False(store.QuickSearchLoading.Peek());
        Assert.Contains("范围：自定义范围（2 个根目录）", store.QuickSearchStatusText);
        Assert.Contains("输入文件名", store.QuickSearchStatusText);

        app.SendText("zzzz-no-such-file");
        Assert.True(WaitDone(app, store, 0));
        app.Pump(3);
        Assert.Empty(store.QuickSearchResults.Peek());
        Assert.Null(store.QuickSearchError.Peek());
        Assert.NotNull(app.FindById("quick-search-empty"));
        Assert.Null(app.FindById("quick-search-loading"));
        Assert.Null(app.FindById("quick-search-row-0"));
        Assert.Contains("没有找到匹配项", store.QuickSearchStatusText);
        Assert.Contains("用时", store.QuickSearchStatusText);

        store.SetQuickSearchQuery("   ");
        app.Pump(3);
        Assert.Empty(store.QuickSearchResults.Peek());
        Assert.False(store.QuickSearchLoading.Peek());
        Assert.NotNull(app.FindById("quick-search-empty"));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void MissingRoots_AreReportedGracefully_PartialAndAllMissingAndEmptyOverride()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-missing");
        using var _ = ws;
        using var store = NewStore(indexDir);
        string missing = ws.PathOf("does-not-exist");
        store.SetQuickSearchRoots(rootA, missing);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(3);
        store.SetQuickSearchQuery("report");
        Assert.True(WaitDone(app, store, 2));
        app.Pump(3);
        Assert.Equal(2, store.QuickSearchResults.Peek().Count);
        Assert.All(store.QuickSearchResults.Peek(), h => Assert.Equal(PathUtil.NormalizeOrThrow(rootA), h.Root));
        Assert.Equal(2, store.QuickSearchRootStatuses.Peek().Count);
        var badStatus = store.QuickSearchRootStatuses.Peek().Single(s => s.Root == PathUtil.NormalizeOrThrow(missing));
        Assert.True(!string.IsNullOrWhiteSpace(badStatus.Error));
        Assert.False(badStatus.Indexed);
        Assert.Null(store.QuickSearchError.Peek());
        Assert.Contains("1 个根目录不可用", store.QuickSearchStatusText);
        Assert.NotNull(app.FindById("quick-search-row-0"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        // All roots missing: disabled empty state with a clear error, no crash.
        store.SetQuickSearchRoots(missing);
        store.SetQuickSearchQuery("report-missing");
        Assert.True(WaitQueryDone(app, store, "report-missing"));
        app.Pump(3);
        Assert.Empty(store.QuickSearchResults.Peek());
        Assert.Equal("所有搜索位置均不可用。", store.QuickSearchError.Peek());
        Assert.Contains("所有搜索位置均不可用。", store.QuickSearchStatusText);
        Assert.NotNull(app.FindById("quick-search-empty"));
        Assert.Single(store.QuickSearchRootStatuses.Peek());
        Assert.False(string.IsNullOrWhiteSpace(store.QuickSearchRootStatuses.Peek()[0].Error));
        Assert.Equal(0, app.ErrorCount);

        // Empty explicit override: no searchable location error.
        store.SetQuickSearchRoots(Array.Empty<string>());
        store.SetQuickSearchQuery("report-empty");
        Assert.True(WaitQueryDone(app, store, "report-empty"));
        Assert.Empty(store.QuickSearchResults.Peek());
        Assert.Equal("没有可搜索的位置。", store.QuickSearchError.Peek());
        Assert.Contains("没有可搜索的位置。", store.QuickSearchStatusText);

        // Resetting the override returns to all ready fixed drives.
        store.SetQuickSearchRoots(null);
        Assert.Equal("固定磁盘", store.QuickSearchScopeLabel.Peek());
        Assert.True(store.QuickSearchTotalRoots.Peek() >= 0);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void IndexProgress_IsReported_AndSecondQueryUsesFreshIndexWithoutRebuild()
    {
        using var ws = new TempWorkspace("qs-progress");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("many");
        ws.Write("many/needle-notes.txt", "needle");
        ws.Write("many/other.txt", "other");
        for (int i = 0; i < 40; i++)
        {
            ws.Dir($"many/dir-{i:00}");
            ws.Write($"many/dir-{i:00}/filler-{i:00}.txt", "filler");
        }
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(root);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(root));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(2);
        store.SetQuickSearchQuery("needle");
        Assert.True(store.QuickSearchLoading.Peek());
        Assert.True(WaitDone(app, store, 1));
        app.Pump(2);
        Assert.Equal("needle-notes.txt", store.QuickSearchResults.Peek().Single().Name);
        Assert.True(store.QuickSearchRootStatuses.Peek().Single().Indexed);
        Assert.True(store.QuickSearchRootStatuses.Peek().Single().DirectoriesScanned >= 41);
        Assert.True(store.QuickSearchProgressDirectories.Peek() >= 41);
        Assert.True(store.QuickSearchProgressEntries.Peek() >= 43);
        string indexFile = FilenameIndex.FilePathForRoot(root, indexDir);
        Assert.True(File.Exists(indexFile));
        var loaded = FilenameIndex.TryLoad(root, indexDir, out string error);
        Assert.NotNull(loaded);
        Assert.Equal("", error);
        DateTime builtAt = loaded!.BuiltAtUtc;

        // Second query reuses the fresh cached index: no rebuild, no progress reset, still reports index hits.
        store.SetQuickSearchQuery("filler-00");
        Assert.True(WaitDone(app, store, 1));
        app.Pump(2);
        Assert.Equal("filler-00.txt", store.QuickSearchResults.Peek()[0].Name);
        Assert.True(store.QuickSearchResults.Peek()[0].FromIndex);
        Assert.True(store.QuickSearchRootStatuses.Peek().Single().Indexed);
        Assert.Equal(builtAt, FilenameIndex.TryLoad(root, indexDir, out _)!.BuiltAtUtc);
        Assert.Contains("索引命中 1 项", store.QuickSearchStatusText);
        Assert.False(store.QuickSearchLoading.Peek());
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void ClosingWhileSearchPending_CancelsAndReopenRefreshesPreservedQuery()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-cancel");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(3);
        app.SendText("report");
        Assert.True(store.QuickSearchLoading.Peek());
        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.False(store.QuickSearchLoading.Peek());
        Assert.False(store.QuickSearchIndexing.Peek());
        Assert.Equal("report", store.QuickSearchQuery.Peek());
        Assert.Equal("report", store.QuickSearchLastQuery.Peek());
        Assert.Empty(store.QuickSearchResults.Peek());
        Assert.Empty(store.QuickSearchRootStatuses.Peek());
        Assert.Equal("", store.QuickSearchActiveRoot.Peek());
        Assert.Null(store.QuickSearchError.Peek());
        Assert.True(store.QuickSearchHasPreservedState);

        // Let the cancelled debounce/search window pass: nothing may repopulate the closed overlay.
        Thread.Sleep(300);
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.False(store.QuickSearchLoading.Peek());
        Assert.Empty(store.QuickSearchResults.Peek());
        Assert.Equal("report", store.QuickSearchQuery.Peek());
        Assert.Null(app.FindById("quick-search-overlay"));

        // Opening again restores the query and silently refreshes it to populate fresh results.
        store.OpenQuickSearch();
        app.Pump(3);
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.Equal("report", store.QuickSearchQuery.Peek());
        Assert.True(store.QuickSearchLoading.Peek());
        Assert.True(WaitDone(app, store, 4));
        app.Pump(2);
        Assert.Equal("report", store.QuickSearchQuery.Peek());
        Assert.Equal(4, store.QuickSearchResults.Peek().Count);
        Assert.NotNull(app.FindById("quick-search-row-0"));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void OverlayModal_SwallowsBackgroundShortcutsAndDoesNotLeakState()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-modal");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);
        int tabsBefore = store.Tabs.Count;
        string selectedBefore = store.SelectedEntries().Single().Name;
        string keepPath = ws.PathOf("background/keep.txt");

        store.OpenQuickSearch();
        app.Pump(3);
        app.SendText("report");
        Assert.True(WaitDone(app, store, 4));
        app.Pump(2);

        // Shortcuts that would rename/tab/delete in the workspace must be swallowed while the overlay is open.
        app.PressKey(PhysicalKey.F2);
        app.PressKey(PhysicalKey.KeyT, KeyModifiers.Control);
        app.PressKey(PhysicalKey.KeyA, KeyModifiers.Control);
        app.PressKey(PhysicalKey.Delete);
        app.Pump(3);
        Assert.Null(store.Dialog.Peek());
        Assert.Equal(tabsBefore, store.Tabs.Count);
        Assert.Equal(selectedBefore, store.SelectedEntries().Single().Name);
        Assert.Single(store.SelectedEntries());
        Assert.True(File.Exists(keepPath));
        Assert.Equal("", store.Filter.Peek());
        Assert.Null(store.Search.Peek());
        Assert.True(store.QuickSearchOpen.Peek());

        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.True(File.Exists(keepPath));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void RootOverride_DeduplicatesCapsAndResetsToFixedDrives()
    {
        using var ws = new TempWorkspace("qs-roots");
        using var store = NewStore(ws.Dir("index"));
        var many = new List<string>();
        for (int i = 0; i < AwafStore.MaxQuickSearchRoots + 4; i++) many.Add(ws.PathOf("root-" + i));
        many.Insert(1, many[0]);
        many.Insert(2, "   ");
        store.SetQuickSearchRoots([.. many]);
        var effective = store.EffectiveQuickSearchRoots(out string label);
        Assert.Equal("自定义范围", label);
        Assert.Equal(AwafStore.MaxQuickSearchRoots, effective.Count);
        Assert.Equal(effective.Count, effective.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.DoesNotContain("", effective);

        store.SetQuickSearchRoots(ws.PathOf("one"), ws.PathOf("ONE"), ws.PathOf("two"));
        effective = store.EffectiveQuickSearchRoots(out label);
        Assert.Equal("自定义范围", label);
        Assert.Equal([PathUtil.NormalizeOrThrow(ws.PathOf("one")), PathUtil.NormalizeOrThrow(ws.PathOf("two"))], effective.ToArray());

        store.SetQuickSearchRoots(Array.Empty<string>());
        Assert.Empty(store.EffectiveQuickSearchRoots(out label));
        Assert.Equal("自定义范围", label);

        store.SetQuickSearchRoots(null);
        effective = store.EffectiveQuickSearchRoots(out label);
        Assert.Equal("固定磁盘", label);
        Assert.Equal(effective.Count, store.QuickSearchTotalRoots.Peek());
    }

    [Fact]
    public void CloseAndReopen_PreservesQueryResultsSelectionAndRefreshesSilently()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-preserve");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(3);
        app.SendText("report");
        Assert.True(WaitDone(app, store, 4));
        app.Pump(3);
        app.PressKey(PhysicalKey.ArrowDown);
        app.PressKey(PhysicalKey.ArrowDown);
        Assert.Equal(2, store.QuickSearchSelectedIndex.Peek());
        var resultsBefore = store.QuickSearchResults.Peek();
        string statusBefore = store.QuickSearchStatusText;
        Assert.Contains("找到 4 项", statusBefore);

        // Esc hides the overlay while preserving query/results/selection/status.
        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.Equal("report", store.QuickSearchQuery.Peek());
        Assert.Equal("report", store.QuickSearchLastQuery.Peek());
        Assert.Equal(QuickSearchMode.FileName, store.QuickSearchMode.Peek());
        Assert.Same(resultsBefore, store.QuickSearchResults.Peek());
        Assert.Equal(2, store.QuickSearchSelectedIndex.Peek());
        Assert.True(store.QuickSearchHasPreservedState);
        Assert.Contains("找到 4 项", store.QuickSearchStatusText);

        // Shortcut reopens and immediately restores rows; a silent refresh runs in the background.
        app.PressKey(PhysicalKey.KeyS, KeyModifiers.Control | KeyModifiers.Shift);
        app.Pump(1);
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.Equal("report", store.QuickSearchQuery.Peek());
        Assert.Equal(4, store.QuickSearchResults.Peek().Count);
        Assert.Equal(2, store.QuickSearchSelectedIndex.Peek());
        Assert.True(store.QuickSearchLoading.Peek());
        Assert.NotNull(app.FindById("quick-search-row-0"));
        Assert.NotNull(app.FindById("quick-search-row-3"));

        // Closing again while the silent refresh is pending cancels it without dropping preserved results.
        app.PressKey(PhysicalKey.Escape);
        app.Pump(2);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.False(store.QuickSearchLoading.Peek());
        Assert.Equal(4, store.QuickSearchResults.Peek().Count);
        Assert.Equal(2, store.QuickSearchSelectedIndex.Peek());

        // Reopen and let the background refresh complete: results are replaced in place.
        store.OpenQuickSearch();
        app.Pump(2);
        Assert.True(WaitDone(app, store, 4));
        app.Pump(2);
        Assert.Equal(4, store.QuickSearchResults.Peek().Count);
        Assert.Equal(2, store.QuickSearchSelectedIndex.Peek());
        Assert.False(store.QuickSearchLoading.Peek());
        Assert.Contains("找到 4 项", store.QuickSearchStatusText);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void CloseAndReopen_PreservesContentModeAndResults_AndSilentlyRefreshesNewMatches()
    {
        using var ws = new TempWorkspace("qs-preserve-content");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        string background = ws.Dir("background");
        ws.Write("background/keep.txt", "keep");
        ws.Write("root/a.txt", "line one\nneedle alpha");
        ws.Write("root/b.txt", "needle beta");
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(root);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(2);
        store.SetQuickSearchMode(QuickSearchMode.Content);
        app.Pump(2);
        store.SetQuickSearchQuery("needle");
        Assert.True(WaitContentDone(app, store, "needle", 2));
        app.Pump(2);
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.Equal(2, store.QuickSearchContentResults.Peek().Count);
        app.PressKey(PhysicalKey.ArrowDown);
        Assert.Equal(1, store.QuickSearchSelectedIndex.Peek());

        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.Equal("needle", store.QuickSearchQuery.Peek());
        Assert.Equal(2, store.QuickSearchContentResults.Peek().Count);
        Assert.Equal(1, store.QuickSearchSelectedIndex.Peek());
        Assert.True(store.QuickSearchHasPreservedState);

        // A new matching file appears while closed; reopen restores old rows then refreshes to include it.
        ws.Write("root/c.txt", "needle gamma");
        store.OpenQuickSearch();
        app.Pump(1);
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.Equal(2, store.QuickSearchContentResults.Peek().Count);
        Assert.True(store.QuickSearchLoading.Peek());
        Assert.True(WaitContentDone(app, store, "needle", 3));
        app.Pump(2);
        Assert.Equal(3, store.QuickSearchContentResults.Peek().Count);
        Assert.Contains(store.QuickSearchContentResults.Peek(), h => h.Name == "c.txt");
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.Equal(1, store.QuickSearchSelectedIndex.Peek());
        Assert.NotNull(app.FindById("quick-search-row-2"));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void ExplicitClear_ClearQueryButtonAndStateApisResetWithoutClosingOverlay()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-clear");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(3);
        app.SendText("report");
        Assert.True(WaitDone(app, store, 4));
        app.Pump(3);
        Assert.NotNull(app.FindById("quick-search-clear"));

        // Clear button clears query/results but keeps the overlay open and current mode.
        app.Click(app.RequireById("quick-search-clear"));
        app.Pump(3);
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.Equal("", store.QuickSearchQuery.Peek());
        Assert.Equal("", store.QuickSearchLastQuery.Peek());
        Assert.Empty(store.QuickSearchResults.Peek());
        Assert.Empty(store.QuickSearchRootStatuses.Peek());
        Assert.False(store.QuickSearchLoading.Peek());
        Assert.False(store.QuickSearchHasPreservedState);
        Assert.NotNull(app.FindById("quick-search-empty"));
        Assert.Null(app.FindById("quick-search-row-0"));
        Assert.Equal(QuickSearchMode.FileName, store.QuickSearchMode.Peek());

        // Explicit query API clears in content mode while preserving content mode.
        store.SetQuickSearchMode(QuickSearchMode.Content);
        app.Pump(2);
        store.SetQuickSearchQuery("needle");
        Assert.True(WaitContentDone(app, store, "needle", 0));
        app.Pump(2);
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        store.ClearQuickSearchQuery();
        app.Pump(3);
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.Equal("", store.QuickSearchQuery.Peek());
        Assert.Empty(store.QuickSearchContentResults.Peek());
        // Only the mode remains preserved; reopening restores content mode with a blank query.
        Assert.True(store.QuickSearchHasPreservedState);

        // Full reset also returns to blank filename mode; closing preserves the reset state.
        store.SetQuickSearchQuery("report");
        Assert.True(WaitContentDone(app, store, "report", 0));
        store.ClearQuickSearchState();
        app.Pump(3);
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.Equal(QuickSearchMode.FileName, store.QuickSearchMode.Peek());
        Assert.Equal("", store.QuickSearchQuery.Peek());
        Assert.Equal("", store.QuickSearchLastQuery.Peek());
        Assert.Empty(store.QuickSearchResults.Peek());
        Assert.Empty(store.QuickSearchContentResults.Peek());
        Assert.False(store.QuickSearchHasPreservedState);
        store.CloseQuickSearch();
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.Equal("", store.QuickSearchQuery.Peek());
        Assert.False(store.QuickSearchHasPreservedState);
        store.OpenQuickSearch();
        app.Pump(3);
        Assert.NotNull(app.FindById("quick-search-empty"));
        Assert.False(store.QuickSearchLoading.Peek());
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void IndexIndicator_ShowsReadyUpdatingDirectScan_AndRendersBadge()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-indicator");
        using var _ = ws;
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(3);
        store.SetQuickSearchQuery("report");
        Assert.True(WaitDone(app, store, 4));
        app.Pump(3);
        Assert.Equal("索引就绪", store.QuickSearchIndexIndicator);
        Assert.Contains("索引根 2/2", store.QuickSearchIndexIndicatorDetail);
        Assert.NotNull(app.FindById("quick-search-index-indicator"));

        // Simulate an active index rebuild/search to verify the updating label.
        store.QuickSearchLoading.Value = true;
        store.QuickSearchIndexing.Value = true;
        Assert.Equal("更新中", store.QuickSearchIndexIndicator);
        store.QuickSearchLoading.Value = false;
        store.QuickSearchIndexing.Value = false;

        // Content mode always scans directly.
        store.SetQuickSearchMode(QuickSearchMode.Content);
        app.Pump(3);
        Assert.Equal("直接扫描", store.QuickSearchIndexIndicator);
        Assert.NotNull(app.FindById("quick-search-index-indicator"));

        store.ClearQuickSearchState();
        app.Pump(3);
        Assert.Equal("索引就绪", store.QuickSearchIndexIndicator);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void DisposeWhileOverlayOpenOrSearching_DoesNotCrash()
    {
        var (ws, indexDir, rootA, rootB, background) = MakeWorkspace("qs-dispose");
        using var _ = ws;
        var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA, rootB);
        var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        store.OpenQuickSearch();
        app.Pump(3);
        store.SetQuickSearchQuery("report");
        Assert.True(store.QuickSearchLoading.Peek());
        app.Dispose();
        store.Dispose();
        Thread.Sleep(300);
        store.Dispose();
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.False(store.QuickSearchLoading.Peek());
        Assert.False(store.QuickSearchIndexing.Peek());
    }

    [Fact]
    public void ContentOptions_DefaultsTogglesContextCycleGlobsParsingAndLimits()
    {
        using var ws = new TempWorkspace("qs-content-options");
        using var store = NewStore(ws.Dir("index"));
        Assert.False(store.QuickSearchContentRegex.Peek());
        Assert.False(store.QuickSearchContentCaseSensitive.Peek());
        Assert.False(store.QuickSearchContentFixed.Peek());
        Assert.Equal(0, store.QuickSearchContentContextLines.Peek());
        Assert.Equal("", store.QuickSearchContentGlobs.Peek());
        Assert.Equal("", store.QuickSearchContentOptionsSummary);
        Assert.True(store.QuickSearchContentRegexEffective == false);

        store.ToggleQuickSearchContentRegex();
        Assert.True(store.QuickSearchContentRegex.Peek());
        Assert.True(store.QuickSearchContentRegexEffective);
        Assert.Contains("正则", store.QuickSearchContentOptionsSummary);

        store.ToggleQuickSearchContentFixed();
        Assert.True(store.QuickSearchContentFixed.Peek());
        Assert.False(store.QuickSearchContentRegexEffective);
        Assert.Contains("固定字符串（优先于正则）", store.QuickSearchContentOptionsSummary);
        store.ToggleQuickSearchContentFixed();
        Assert.False(store.QuickSearchContentFixed.Peek());

        store.ToggleQuickSearchContentCaseSensitive();
        Assert.True(store.QuickSearchContentCaseSensitive.Peek());
        Assert.Contains("区分大小写", store.QuickSearchContentOptionsSummary);

        // Context lines cycle 0 -> 1 -> 2 -> 3 -> 0 and clamp outside bounds.
        Assert.Equal(1, store.CycleQuickSearchContentContextLines());
        Assert.Equal(2, store.CycleQuickSearchContentContextLines());
        Assert.Equal(3, store.CycleQuickSearchContentContextLines());
        Assert.Equal(3, store.QuickSearchContentContextLines.Peek());
        store.SetQuickSearchContentContextLines(99);
        Assert.Equal(AwafStore.MaxQuickSearchContentContextLines, store.QuickSearchContentContextLines.Peek());
        Assert.Equal(0, store.CycleQuickSearchContentContextLines());
        store.SetQuickSearchContentContextLines(-5);
        Assert.Equal(0, store.QuickSearchContentContextLines.Peek());
        store.SetQuickSearchContentContextLines(2);
        Assert.Contains("上下文 2 行", store.QuickSearchContentOptionsSummary);

        // Globs parsing: separators, quotes, "./" and backslash normalization, dedupe, max 32.
        IReadOnlyList<string> parsed = AwafStore.ParseQuickSearchGlobs("  *.cs, !bin/**  ./src/*.ts ; C:\\temp\\*.md \"*.json\" '*.json' *.cs ");
        Assert.Equal(["*.cs", "!bin/**", "src/*.ts", "C:/temp/*.md", "*.json"], parsed.ToArray());
        store.SetQuickSearchContentGlobs("*.cs, !bin/**");
        Assert.Equal(["*.cs", "!bin/**"], store.QuickSearchContentGlobList.ToArray());
        Assert.Contains("Glob 2 条", store.QuickSearchContentOptionsSummary);

        string many = string.Join(" ", Enumerable.Range(0, 40).Select(i => $"*.f{i}"));
        IReadOnlyList<string> limited = AwafStore.ParseQuickSearchGlobs(many);
        Assert.Equal(AwafStore.MaxQuickSearchContentGlobs, limited.Count);
        Assert.Equal("*.f0", limited[0]);
        Assert.Equal("*.f31", limited[31]);

        store.SetQuickSearchContentGlobs(new string('a', 600));
        Assert.Equal(AwafStore.MaxQuickSearchContentGlobsInputLength, store.QuickSearchContentGlobs.Peek().Length);

        store.ResetQuickSearchContentOptions();
        Assert.False(store.QuickSearchContentRegex.Peek());
        Assert.False(store.QuickSearchContentCaseSensitive.Peek());
        Assert.False(store.QuickSearchContentFixed.Peek());
        Assert.Equal(0, store.QuickSearchContentContextLines.Peek());
        Assert.Equal("", store.QuickSearchContentGlobs.Peek());
        Assert.Equal("", store.QuickSearchContentOptionsSummary);
    }

    [Fact]
    public async Task RunQuickSearchNow_ContentHonorsRegexCaseFixedGlobAndContextOptions()
    {
        using var ws = new TempWorkspace("qs-content-options-run");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        ws.Write("root/src/app.cs", "header\nNeedle42\ncontext-before\nneedle target line\ncontext-after\nfooter");
        ws.Write("root/src/notes.txt", "needle lowercase\nNeedleCase\n");
        ws.Write("root/bin/skip.cs", "needle in bin");
        ws.Write("root/docs/readme.md", "Needle42 in docs");

        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(root);
        store.OpenQuickSearch();
        store.SetQuickSearchMode(QuickSearchMode.Content);

        // Regex: literal pattern does not occur, regex matches Needle42 in two files.
        store.SetQuickSearchQuery("Needle\\d+");
        Assert.True(await store.RunQuickSearchNowAsync());
        Assert.Empty(store.QuickSearchContentResults.Peek());
        store.SetQuickSearchContentRegex(true);
        Assert.True(await store.RunQuickSearchNowAsync());
        Assert.Equal(["app.cs", "readme.md"], store.QuickSearchContentResults.Peek().Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Contains("正则", store.QuickSearchStatusText);
        Assert.Contains("引擎", store.QuickSearchStatusText);
        Assert.True(store.QuickSearchContentEngine.Peek() is "rg" or "scan");

        // Case sensitivity.
        store.SetQuickSearchContentRegex(false);
        store.SetQuickSearchQuery("needlecase");
        Assert.True(await store.RunQuickSearchNowAsync());
        Assert.Equal(["notes.txt"], store.QuickSearchContentResults.Peek().Select(h => h.Name).ToArray());
        store.SetQuickSearchContentCaseSensitive(true);
        Assert.True(await store.RunQuickSearchNowAsync());
        Assert.Empty(store.QuickSearchContentResults.Peek());
        store.SetQuickSearchQuery("NeedleCase");
        Assert.True(await store.RunQuickSearchNowAsync());
        Assert.Equal(["notes.txt"], store.QuickSearchContentResults.Peek().Select(h => h.Name).ToArray());
        store.SetQuickSearchContentCaseSensitive(false);

        // Fixed strings takes precedence over regex.
        store.SetQuickSearchContentRegex(true);
        store.SetQuickSearchContentFixed(true);
        store.SetQuickSearchQuery("Needle\\d+");
        Assert.True(await store.RunQuickSearchNowAsync());
        Assert.Empty(store.QuickSearchContentResults.Peek());
        Assert.Contains("固定字符串（优先于正则）", store.QuickSearchContentOptionsSummary);
        store.SetQuickSearchContentRegex(false);
        store.SetQuickSearchContentFixed(false);

        // Include + exclude globs.
        store.SetQuickSearchContentGlobs("*.cs, !bin/**");
        store.SetQuickSearchQuery("needle");
        Assert.True(await store.RunQuickSearchNowAsync());
        Assert.Equal(["app.cs"], store.QuickSearchContentResults.Peek().Select(h => h.Name).ToArray());
        store.SetQuickSearchContentGlobs("*.md");
        Assert.True(await store.RunQuickSearchNowAsync());
        Assert.Equal(["readme.md"], store.QuickSearchContentResults.Peek().Select(h => h.Name).ToArray());
        store.SetQuickSearchContentGlobs("");

        // Context lines before/after.
        store.SetQuickSearchContentContextLines(1);
        store.SetQuickSearchQuery("target line");
        Assert.True(await store.RunQuickSearchNowAsync());
        ContentSearchHit ctxHit = Assert.Single(store.QuickSearchContentResults.Peek());
        Assert.Equal("app.cs", ctxHit.Name);
        Assert.Equal(["context-before"], ctxHit.ContextBefore.ToArray());
        Assert.Equal(["context-after"], ctxHit.ContextAfter.ToArray());
        Assert.Contains("上下文 1 行", store.QuickSearchStatusText);
        store.SetQuickSearchContentContextLines(0);
        Assert.True(await store.RunQuickSearchNowAsync());
        ctxHit = Assert.Single(store.QuickSearchContentResults.Peek());
        Assert.Empty(ctxHit.ContextBefore);
        Assert.Empty(ctxHit.ContextAfter);
    }

    [Fact]
    public void ContentOptions_PersistAcrossCloseReopenAndClearQuery_AndResetMethodClearsThem()
    {
        using var ws = new TempWorkspace("qs-content-options-persist");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        string background = ws.Dir("background");
        ws.Write("background/keep.txt", "keep");
        ws.Write("root/a.cs", "needle in cs");
        ws.Write("root/b.txt", "needle in txt");
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(root);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(2);
        store.SetQuickSearchMode(QuickSearchMode.Content);
        app.Pump(2);
        store.SetQuickSearchContentRegex(true);
        store.SetQuickSearchContentCaseSensitive(true);
        store.SetQuickSearchContentFixed(true);
        store.SetQuickSearchContentContextLines(2);
        store.SetQuickSearchContentGlobs("*.cs, !bin/**");
        store.SetQuickSearchQuery("needle");
        Assert.True(WaitContentDone(app, store, "needle", 1));
        Assert.Equal("a.cs", store.QuickSearchContentResults.Peek().Single().Name);

        store.CloseQuickSearch();
        app.Pump(2);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.True(store.QuickSearchContentRegex.Peek());
        Assert.True(store.QuickSearchContentCaseSensitive.Peek());
        Assert.True(store.QuickSearchContentFixed.Peek());
        Assert.Equal(2, store.QuickSearchContentContextLines.Peek());
        Assert.Equal("*.cs, !bin/**", store.QuickSearchContentGlobs.Peek());

        // Options changed while closed are used by the reopen background refresh.
        store.SetQuickSearchContentGlobs("*.txt");
        store.OpenQuickSearch();
        app.Pump(2);
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.Equal("needle", store.QuickSearchQuery.Peek());
        Assert.Equal("*.txt", store.QuickSearchContentGlobs.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickSearchLoading.Peek() &&
                                        store.QuickSearchContentResults.Peek().Any(h => h.Name == "b.txt")));
        Assert.Equal(["b.txt"], store.QuickSearchContentResults.Peek().Select(h => h.Name).ToArray());
        Assert.Contains("选项：", store.QuickSearchStatusText);

        // Clearing the query keeps the content options.
        store.ClearQuickSearchQuery();
        app.Pump(2);
        Assert.Equal("", store.QuickSearchQuery.Peek());
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.True(store.QuickSearchContentRegex.Peek());
        Assert.True(store.QuickSearchContentCaseSensitive.Peek());
        Assert.True(store.QuickSearchContentFixed.Peek());
        Assert.Equal(2, store.QuickSearchContentContextLines.Peek());
        Assert.Equal("*.txt", store.QuickSearchContentGlobs.Peek());

        // Optional reset method restores all defaults.
        store.ResetQuickSearchContentOptions();
        app.Pump(2);
        Assert.False(store.QuickSearchContentRegex.Peek());
        Assert.False(store.QuickSearchContentCaseSensitive.Peek());
        Assert.False(store.QuickSearchContentFixed.Peek());
        Assert.Equal(0, store.QuickSearchContentContextLines.Peek());
        Assert.Equal("", store.QuickSearchContentGlobs.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void QuickSearchUi_ContentOptions_VisibleTogglesUpdateStoreAriaAndHonorOptions()
    {
        using var ws = new TempWorkspace("qs-content-options-ui");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        string background = ws.Dir("background");
        ws.Write("background/keep.txt", "keep");
        ws.Write("root/app.txt", "before\ntarget needle42\nafter");
        ws.Write("root/notes.md", "NeedleCase");
        ws.Write("root/bin/skip.cs", "needle in bin");
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(root);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);
        string listingBefore = store.Listing.Peek().Path;

        store.OpenQuickSearch();
        app.Pump(3);
        Assert.Null(app.FindById("quick-search-content-options"));
        Assert.Null(app.FindById("quick-search-opt-regex"));
        Assert.Null(app.FindById("quick-search-opt-case"));
        Assert.Null(app.FindById("quick-search-opt-fixed"));
        Assert.Null(app.FindById("quick-search-opt-context"));
        Assert.Null(app.FindById("quick-search-opt-globs"));

        app.Click(app.RequireById("quick-search-mode-btn"));
        app.Pump(2);
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.NotNull(app.FindById("quick-search-content-options"));
        Assert.Equal("false", app.RequireById("quick-search-opt-regex").GetAttribute("aria-pressed"));
        Assert.Equal("false", app.RequireById("quick-search-opt-case").GetAttribute("aria-pressed"));
        Assert.Equal("false", app.RequireById("quick-search-opt-fixed").GetAttribute("aria-pressed"));
        Assert.Equal("false", app.RequireById("quick-search-opt-context").GetAttribute("aria-pressed"));
        Assert.Equal("上下文:关", app.RequireById("quick-search-opt-context").TextContent);
        Assert.NotNull(app.FindById("quick-search-opt-globs"));

        // Regex toggle updates store, aria-pressed, active style and returns focus to query input.
        app.Click(app.RequireById("quick-search-opt-regex"));
        app.Pump(2);
        Assert.True(store.QuickSearchContentRegex.Peek());
        Assert.Equal("true", app.RequireById("quick-search-opt-regex").GetAttribute("aria-pressed"));
        Assert.Contains("is-active", app.RequireById("quick-search-opt-regex").Classes);
        Assert.True(app.WaitUntil(() => app.RequireById("quick-search-input").IsFocused));
        store.SetQuickSearchQuery("needle[0-9]+");
        Assert.True(WaitContentDone(app, store, "needle[0-9]+", 1));
        Assert.Equal(["app.txt"], store.QuickSearchContentResults.Peek().Select(h => h.Name).ToArray());
        Assert.Contains("正则", store.QuickSearchStatusText);
        Assert.Contains("引擎", store.QuickSearchStatusText);

        // Case-sensitive toggle re-runs the non-empty query.
        store.SetQuickSearchQuery("needlecase");
        Assert.True(WaitContentDone(app, store, "needlecase", 1));
        Assert.Equal(["notes.md"], store.QuickSearchContentResults.Peek().Select(h => h.Name).ToArray());
        app.Click(app.RequireById("quick-search-opt-case"));
        app.Pump(2);
        Assert.True(store.QuickSearchContentCaseSensitive.Peek());
        Assert.Equal("true", app.RequireById("quick-search-opt-case").GetAttribute("aria-pressed"));
        Assert.True(WaitContentDone(app, store, "needlecase", 0));
        Assert.Empty(store.QuickSearchContentResults.Peek());
        app.Click(app.RequireById("quick-search-opt-case"));
        app.Pump(2);
        Assert.False(store.QuickSearchContentCaseSensitive.Peek());
        Assert.Equal("false", app.RequireById("quick-search-opt-case").GetAttribute("aria-pressed"));
        Assert.True(WaitContentDone(app, store, "needlecase", 1));

        // Fixed strings wins over regex; both flags stay toggled in UI.
        app.Click(app.RequireById("quick-search-opt-fixed"));
        app.Pump(2);
        Assert.True(store.QuickSearchContentFixed.Peek());
        Assert.True(store.QuickSearchContentRegex.Peek());
        Assert.False(store.QuickSearchContentRegexEffective);
        Assert.Equal("true", app.RequireById("quick-search-opt-fixed").GetAttribute("aria-pressed"));
        Assert.Equal("true", app.RequireById("quick-search-opt-regex").GetAttribute("aria-pressed"));
        Assert.Contains("固定字符串（优先于正则）", store.QuickSearchContentOptionsSummary);
        store.SetQuickSearchQuery("needle[0-9]+");
        Assert.True(WaitContentDone(app, store, "needle[0-9]+", 0));
        Assert.Empty(store.QuickSearchContentResults.Peek());
        app.Click(app.RequireById("quick-search-opt-fixed"));
        app.Pump(2);
        Assert.False(store.QuickSearchContentFixed.Peek());
        Assert.True(WaitContentDone(app, store, "needle[0-9]+", 1));
        Assert.Equal(["app.txt"], store.QuickSearchContentResults.Peek().Select(h => h.Name).ToArray());
        app.Click(app.RequireById("quick-search-opt-regex"));
        app.Pump(2);
        Assert.False(store.QuickSearchContentRegex.Peek());

        // Context cycle updates label and renders context lines around the match.
        app.Click(app.RequireById("quick-search-opt-context"));
        app.Pump(2);
        Assert.Equal(1, store.QuickSearchContentContextLines.Peek());
        Assert.Equal("上下文:1", app.RequireById("quick-search-opt-context").TextContent);
        Assert.Equal("true", app.RequireById("quick-search-opt-context").GetAttribute("aria-pressed"));
        store.SetQuickSearchQuery("needle42");
        Assert.True(WaitContentDone(app, store, "needle42", 1));
        app.Pump(2);
        Assert.Contains("上下文 1 行", store.QuickSearchStatusText);
        Assert.True(app.Descendants().Count(e => e.Classes.Contains("quick-search-context")) >= 2);

        // Globs input keeps focus while typing, filters results, and Enter does not close/submit.
        app.RequireById("quick-search-opt-globs").Focus();
        app.Pump(2);
        Assert.True(app.RequireById("quick-search-opt-globs").IsFocused);
        app.SendText("*.md");
        app.Pump(2);
        Assert.Equal("*.md", store.QuickSearchContentGlobs.Peek());
        Assert.True(WaitContentDone(app, store, "needle42", 0));
        Assert.True(app.WaitUntil(() => app.RequireById("quick-search-opt-globs").IsFocused));
        Assert.Empty(store.QuickSearchContentResults.Peek());
        app.PressKey(PhysicalKey.Enter);
        app.Pump(2);
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.Equal("needle42", store.QuickSearchQuery.Peek());
        Assert.Equal(listingBefore, store.Listing.Peek().Path);
        store.SetQuickSearchQuery("needle");
        Assert.True(WaitContentDone(app, store, "needle", 1));
        Assert.Equal(["notes.md"], store.QuickSearchContentResults.Peek().Select(h => h.Name).ToArray());
        Assert.Contains("Glob 1 条", store.QuickSearchStatusText);

        // Esc closes; reopen preserves content options and results, honoring them on refresh.
        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.Equal("*.md", store.QuickSearchContentGlobs.Peek());
        Assert.Equal(1, store.QuickSearchContentContextLines.Peek());
        app.PressKey(PhysicalKey.KeyS, KeyModifiers.Control | KeyModifiers.Shift);
        app.Pump(3);
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.True(WaitContentDone(app, store, "needle", 1));
        Assert.Equal(["notes.md"], store.QuickSearchContentResults.Peek().Select(h => h.Name).ToArray());
        Assert.NotNull(app.FindById("quick-search-content-options"));
        Assert.Equal("上下文:1", app.RequireById("quick-search-opt-context").TextContent);
        Assert.Equal("*.md", store.QuickSearchContentGlobs.Peek());
        Assert.NotNull(app.FindById("quick-search-opt-globs"));

        // Light/dark render with controls and context rows, zero diagnostics.
        store.SetLight(true);
        app.Pump(4);
        Assert.NotNull(app.FindById("quick-search-content-options"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetLight(false);
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        // Switching back to filename mode hides content options.
        store.SetQuickSearchMode(QuickSearchMode.FileName);
        app.Pump(3);
        Assert.Null(app.FindById("quick-search-content-options"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
