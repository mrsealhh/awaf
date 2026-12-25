using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class QuickSearchMultiHitPresetTests
{
    static AwafStore NewStore(string indexDirectory)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false, indexDirectory: indexDirectory);
    }

    static bool WaitContentDone(HeadlessApp app, AwafStore store, string query, int minResults = 0, int timeoutMs = 15000) =>
        app.WaitUntil(() =>
            string.Equals(store.QuickSearchQuery.Peek(), query, StringComparison.Ordinal) &&
            !store.QuickSearchLoading.Peek() &&
            store.QuickSearchContentResults.Peek().Count >= minResults, timeoutMs);

    [Fact]
    public void ContentMaxHits_StateDefaultsCycleClampSummaryAndReset()
    {
        using var ws = new TempWorkspace("qs-multihit-state");
        using var store = NewStore(ws.Dir("index"));

        Assert.Equal(1, store.QuickSearchContentMaxHitsPerFile.Peek());
        Assert.Equal(1, store.QuickSearchContentMaxHitsEffective);
        Assert.Equal(1, store.QuickSearchContentMaxHitsPerFileEffective);
        Assert.Equal("", store.QuickSearchContentOptionsSummary);
        Assert.DoesNotContain("每文件", store.QuickSearchStatusText);

        // Cycle order is 1 -> 2 -> 3 -> 5 -> 1.
        Assert.Equal(2, store.CycleQuickSearchContentMaxHitsPerFile());
        Assert.Equal("每文件 2 条", store.QuickSearchContentOptionsSummary);
        Assert.Equal(3, store.CycleQuickSearchContentMaxHitsPerFile());
        Assert.Contains("每文件 3 条", store.QuickSearchContentOptionsSummary);
        Assert.Equal(5, store.CycleQuickSearchContentMaxHitsPerFile());
        Assert.Equal(5, store.QuickSearchContentMaxHitsEffective);
        Assert.Equal(1, store.CycleQuickSearchContentMaxHitsPerFile());
        Assert.Equal("", store.QuickSearchContentOptionsSummary);

        // Setter clamps to 1..20; values between cycle steps advance to the next step.
        store.SetQuickSearchContentMaxHitsPerFile(99);
        Assert.Equal(AwafStore.MaxQuickSearchContentMaxHitsPerFile, store.QuickSearchContentMaxHitsPerFile.Peek());
        Assert.Equal(1, store.CycleQuickSearchContentMaxHitsPerFile());
        store.SetQuickSearchContentMaxHitsPerFile(-7);
        Assert.Equal(1, store.QuickSearchContentMaxHitsPerFile.Peek());
        store.SetQuickSearchContentMaxHitsPerFile(4);
        Assert.Equal(5, store.CycleQuickSearchContentMaxHitsPerFile());
        store.SetQuickSearchContentMaxHitsPerFile(3);
        Assert.Equal(3, store.QuickSearchContentMaxHitsEffective);
        Assert.Contains("每文件 3 条", store.QuickSearchContentOptionsSummary);

        // Other options are included alongside the per-file cap, and reset restores every default.
        store.SetQuickSearchContentRegex(true);
        store.SetQuickSearchContentContextLines(2);
        store.SetQuickSearchContentGlobs("*.cs");
        Assert.Contains("正则", store.QuickSearchContentOptionsSummary);
        Assert.Contains("上下文 2 行", store.QuickSearchContentOptionsSummary);
        Assert.Contains("Glob 1 条", store.QuickSearchContentOptionsSummary);
        Assert.Contains("每文件 3 条", store.QuickSearchContentOptionsSummary);
        store.ResetQuickSearchContentOptions();
        Assert.Equal(1, store.QuickSearchContentMaxHitsPerFile.Peek());
        Assert.False(store.QuickSearchContentRegex.Peek());
        Assert.Equal(0, store.QuickSearchContentContextLines.Peek());
        Assert.Equal("", store.QuickSearchContentGlobs.Peek());
        Assert.Equal("", store.QuickSearchContentOptionsSummary);
    }

    [Fact]
    public async Task ContentSearch_WithMaxHitsPerFile_ReturnsMultipleHitsPerFile_AndDefaultKeepsSingle()
    {
        using var ws = new TempWorkspace("qs-multihit-store");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        ws.Write("root/a.txt", "needle one\nplain\nneedle two needle three\n");
        ws.Write("root/b.cs", "class B { /* needle */ }");

        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(root);
        store.OpenQuickSearch();
        store.SetQuickSearchMode(QuickSearchMode.Content);
        store.SetQuickSearchContentMaxHitsPerFile(3);
        store.SetQuickSearchQuery("needle");

        Assert.True(await store.RunQuickSearchNowAsync());
        var hits = store.QuickSearchContentResults.Peek();
        Assert.Equal(4, hits.Count);
        var aHits = hits.Where(h => h.Name == "a.txt").ToArray();
        Assert.Equal(3, aHits.Length);
        Assert.Equal([1, 3, 3], aHits.Select(h => h.LineNumber).ToArray());
        Assert.Equal([1, 1, 12], aHits.Select(h => h.Column).ToArray());
        Assert.Single(hits, h => h.Name == "b.cs");
        Assert.Contains("每文件 3 条", store.QuickSearchStatusText);
        Assert.Contains("找到 4 项内容匹配", store.QuickSearchStatusText);

        // Default (1) still yields at most one hit per file.
        store.SetQuickSearchContentMaxHitsPerFile(1);
        Assert.True(await store.RunQuickSearchNowAsync());
        var single = store.QuickSearchContentResults.Peek();
        Assert.Equal(2, single.Count);
        Assert.Single(single, h => h.Name == "a.txt");
        Assert.DoesNotContain("每文件", store.QuickSearchStatusText);

        // Clamped high value (20) keeps every occurrence in the bounded sample.
        store.SetQuickSearchContentContextLines(1);
        store.SetQuickSearchContentMaxHitsPerFile(99);
        Assert.Equal(20, store.QuickSearchContentMaxHitsPerFile.Peek());
        Assert.True(await store.RunQuickSearchNowAsync());
        Assert.Equal(4, store.QuickSearchContentResults.Peek().Count);
        Assert.Contains("上下文 1 行", store.QuickSearchContentOptionsSummary);
        Assert.Contains("每文件 20 条", store.QuickSearchContentOptionsSummary);
    }

    [Fact]
    public void SavedSearch_NormalizeClampsContentOptionsLegacyDefaultsAndCopyIsDeep()
    {
        var raw = new List<SavedSearch?>
        {
            new SavedSearch("legacy", "Legacy", "needle", "content"),
            new SavedSearch("id1", "  Advanced  ", "needle ext:cs", "content")
            {
                ContentRegex = true,
                ContentCaseSensitive = true,
                ContentFixed = false,
                ContentContextLines = 99,
                ContentGlobs = "  *.cs, !bin/**  ./src/*.ts ; \"*.json\" '*.json' *.cs ",
                ContentMaxHitsPerFile = 99,
            },
            new SavedSearch("id2", "NamePreset", "file", "name")
            {
                ContentRegex = true,
                ContentContextLines = 2,
                ContentGlobs = "*.cs",
                ContentMaxHitsPerFile = 5,
            },
            new SavedSearch("dup", "Duplicate query wins/loses", "NEEDLE EXT:CS", "content") { ContentMaxHitsPerFile = 2 },
            new SavedSearch("zero", "Zero bounds", "needle zero", "content") { ContentMaxHitsPerFile = 0, ContentContextLines = -3 },
        };

        List<SavedSearch> normalized = AwafSettings.NormalizeSavedSearches(raw);
        Assert.Equal(4, normalized.Count);
        Assert.Equal(["legacy", "id1", "id2", "zero"], normalized.Select(s => s.Id).ToArray());

        SavedSearch legacy = normalized[0];
        Assert.False(legacy.ContentRegex);
        Assert.False(legacy.ContentCaseSensitive);
        Assert.False(legacy.ContentFixed);
        Assert.Equal(0, legacy.ContentContextLines);
        Assert.Equal("", legacy.ContentGlobs);
        Assert.Equal(1, legacy.ContentMaxHitsPerFile);
        Assert.False(legacy.HasContentAdvancedOptions);
        Assert.Equal("", legacy.ContentOptionsSummary);

        SavedSearch advanced = normalized[1];
        Assert.Equal("Advanced", advanced.Name);
        Assert.True(advanced.ContentRegex);
        Assert.True(advanced.ContentCaseSensitive);
        Assert.False(advanced.ContentFixed);
        Assert.Equal(3, advanced.ContentContextLines);
        Assert.Equal("*.cs, !bin/**, src/*.ts, *.json", advanced.ContentGlobs);
        Assert.Equal(20, advanced.ContentMaxHitsPerFile);
        Assert.True(advanced.HasContentAdvancedOptions);
        Assert.Contains("正则", advanced.ContentOptionsSummary);
        Assert.Contains("区分大小写", advanced.ContentOptionsSummary);
        Assert.Contains("上下文 3 行", advanced.ContentOptionsSummary);
        Assert.Contains("Glob 4 条", advanced.ContentOptionsSummary);
        Assert.Contains("每文件 20 条", advanced.ContentOptionsSummary);

        // Duplicate (mode, query) is dropped regardless of its differing options (first wins).
        Assert.DoesNotContain(normalized, s => s.Id == "dup");

        // Name-mode presets drop content-only options back to defaults.
        SavedSearch name = normalized[2];
        Assert.False(name.ContentRegex);
        Assert.False(name.ContentCaseSensitive);
        Assert.False(name.ContentFixed);
        Assert.Equal(0, name.ContentContextLines);
        Assert.Equal("", name.ContentGlobs);
        Assert.Equal(1, name.ContentMaxHitsPerFile);
        Assert.Equal("", name.ContentOptionsSummary);

        SavedSearch zero = normalized[3];
        Assert.Equal(0, zero.ContentContextLines);
        Assert.Equal(1, zero.ContentMaxHitsPerFile);
        Assert.False(zero.HasContentAdvancedOptions);

        // Copy is deep and preserves all advanced options.
        SavedSearch copy = advanced.Copy();
        Assert.NotSame(advanced, copy);
        Assert.Equal(advanced.ContentRegex, copy.ContentRegex);
        Assert.Equal(advanced.ContentCaseSensitive, copy.ContentCaseSensitive);
        Assert.Equal(advanced.ContentFixed, copy.ContentFixed);
        Assert.Equal(advanced.ContentContextLines, copy.ContentContextLines);
        Assert.Equal(advanced.ContentGlobs, copy.ContentGlobs);
        Assert.Equal(advanced.ContentMaxHitsPerFile, copy.ContentMaxHitsPerFile);
        copy.ContentGlobs = "*.txt";
        copy.ContentMaxHitsPerFile = 1;
        Assert.Equal("*.cs, !bin/**, src/*.ts, *.json", advanced.ContentGlobs);
        Assert.Equal(20, advanced.ContentMaxHitsPerFile);

        // Globs exceed 512 chars/32 patterns: bounded on input and pattern count.
        string manyPatterns = string.Join(" ", Enumerable.Range(0, 60).Select(i => $"*.f{i}"));
        string longGlobs = ContentGlobRules.Normalize(new string('a', 600) + " *.cs," + manyPatterns);
        Assert.True(longGlobs.Length <= ContentGlobRules.MaxGlobInputLength);
        Assert.True(ContentGlobRules.Parse(longGlobs).Count <= ContentGlobRules.MaxGlobPatterns);
    }

    [Fact]
    public void SavedSearch_LegacyJsonWithoutOptions_LoadsWithClassicDefaults_AndRoundTrips()
    {
        using var ws = new TempWorkspace("qs-preset-json");
        string legacyPath = ws.PathOf("legacy.json");
        File.WriteAllText(legacyPath,
            "{\"SavedSearches\":[{\"Id\":\"x\",\"Name\":\"Old\",\"Query\":\"needle\",\"Mode\":\"content\"}]}");
        AwafSettings legacy = SettingsStore.Load(legacyPath);
        SavedSearch old = Assert.Single(legacy.SavedSearches);
        Assert.Equal("x", old.Id);
        Assert.Equal("Old", old.Name);
        Assert.Equal("needle", old.Query);
        Assert.Equal("content", old.Mode);
        Assert.False(old.ContentRegex);
        Assert.False(old.ContentCaseSensitive);
        Assert.False(old.ContentFixed);
        Assert.Equal(0, old.ContentContextLines);
        Assert.Equal("", old.ContentGlobs);
        Assert.Equal(1, old.ContentMaxHitsPerFile);
        Assert.False(old.HasContentAdvancedOptions);
        Assert.Equal("", old.ContentOptionsSummary);

        var advanced = new SavedSearch("id1", "Advanced", "needle\\d+", "content")
        {
            ContentRegex = true,
            ContentCaseSensitive = true,
            ContentFixed = false,
            ContentContextLines = 2,
            ContentGlobs = "*.cs, !bin/**",
            ContentMaxHitsPerFile = 3,
        };
        var settings = new AwafSettings { SavedSearches = [advanced] };
        AwafSettings clone = settings.Clone();
        Assert.NotSame(advanced, clone.SavedSearches[0]);
        Assert.Equal(3, clone.SavedSearches[0].ContentMaxHitsPerFile);
        string path = ws.PathOf("advanced.json");
        Assert.True(SettingsStore.Save(settings, path));
        AwafSettings loaded = SettingsStore.Load(path);
        SavedSearch round = Assert.Single(loaded.SavedSearches);
        Assert.True(round.ContentRegex);
        Assert.True(round.ContentCaseSensitive);
        Assert.False(round.ContentFixed);
        Assert.Equal(2, round.ContentContextLines);
        Assert.Equal("*.cs, !bin/**", round.ContentGlobs);
        Assert.Equal(3, round.ContentMaxHitsPerFile);
    }

    [Fact]
    public async Task Store_SaveContentPreset_CapturesAndUpdatesOptions_PersistsAndApplyRestoresThem()
    {
        using var ws = new TempWorkspace("qs-preset-store");
        string settingsPath = ws.PathOf("settings.json");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        ws.Write("root/a.txt", "needle one\nplain\nneedle two\n");
        ws.Write("root/b.md", "needle md\n");
        ws.Write("root/c.cs", "needle code\n");

        string savedId;
        using (var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false, indexDirectory: indexDir))
        {
            store.SetQuickSearchRoots(root);
            store.SetQuickSearchMode(QuickSearchMode.Content);
            store.SetQuickSearchContentRegex(true);
            store.SetQuickSearchContentCaseSensitive(true);
            store.SetQuickSearchContentFixed(true);
            store.SetQuickSearchContentContextLines(2);
            store.SetQuickSearchContentGlobs("*.txt, *.md");
            store.SetQuickSearchContentMaxHitsPerFile(2);
            store.SetQuickSearchQuery("needle");

            SavedSearch saved = store.SaveQuickSearchPreset("多命中预设") ?? throw new InvalidOperationException("preset not saved");
            savedId = saved.Id;
            Assert.True(saved.ContentRegex);
            Assert.True(saved.ContentCaseSensitive);
            Assert.True(saved.ContentFixed);
            Assert.Equal(2, saved.ContentContextLines);
            Assert.Equal("*.txt, *.md", saved.ContentGlobs);
            Assert.Equal(2, saved.ContentMaxHitsPerFile);
            Assert.Equal(2, saved.ContentMaxHitsPerFile);
            Assert.Single(store.SavedSearches.Peek());

            // Saving the same mode+query again updates the existing preset's name and captured options.
            store.SetQuickSearchContentRegex(false);
            store.SetQuickSearchContentGlobs("*.txt");
            store.SetQuickSearchContentMaxHitsPerFile(3);
            SavedSearch updated = store.SaveQuickSearchPreset("更新后的预设") ?? throw new InvalidOperationException("preset not updated");
            Assert.Equal(savedId, updated.Id);
            Assert.Equal("更新后的预设", updated.Name);
            Assert.False(updated.ContentRegex);
            Assert.True(updated.ContentFixed);
            Assert.True(updated.ContentCaseSensitive);
            Assert.Equal(2, updated.ContentContextLines);
            Assert.Equal("*.txt", updated.ContentGlobs);
            Assert.Equal(3, updated.ContentMaxHitsPerFile);
            Assert.Single(store.SavedSearches.Peek());

            AwafSettings onDisk = SettingsStore.Load(settingsPath);
            SavedSearch disk = Assert.Single(onDisk.SavedSearches);
            Assert.Equal(savedId, disk.Id);
            Assert.False(disk.ContentRegex);
            Assert.True(disk.ContentFixed);
            Assert.True(disk.ContentCaseSensitive);
            Assert.Equal(2, disk.ContentContextLines);
            Assert.Equal("*.txt", disk.ContentGlobs);
            Assert.Equal(3, disk.ContentMaxHitsPerFile);

            // Name-mode presets do not capture or keep content advanced options.
            store.SetQuickSearchMode(QuickSearchMode.FileName);
            store.SetQuickSearchQuery("a.txt");
            SavedSearch namePreset = store.SaveQuickSearchPreset("文件名预设") ?? throw new InvalidOperationException("name preset not saved");
            Assert.False(namePreset.HasContentAdvancedOptions);
            Assert.Equal(1, namePreset.ContentMaxHitsPerFile);
            Assert.Equal("", namePreset.ContentGlobs);
        }

        using (var store2 = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false, indexDirectory: indexDir))
        {
            Assert.Equal(2, store2.SavedSearches.Peek().Count);
            store2.SetQuickSearchRoots(root);
            // Non-default state before applying must be replaced by the preset's captured options.
            store2.SetQuickSearchContentRegex(true);
            store2.SetQuickSearchContentFixed(false);
            store2.SetQuickSearchContentContextLines(3);
            store2.SetQuickSearchContentGlobs("*.cs");
            store2.SetQuickSearchContentMaxHitsPerFile(5);
            store2.OpenQuickSearch();
            Assert.True(store2.ApplySavedSearch(savedId));
            Assert.True(store2.QuickSearchOpen.Peek());
            Assert.Equal(QuickSearchMode.Content, store2.QuickSearchMode.Peek());
            Assert.Equal("needle", store2.QuickSearchQuery.Peek());
            Assert.False(store2.QuickSearchContentRegex.Peek());
            Assert.True(store2.QuickSearchContentFixed.Peek());
            Assert.True(store2.QuickSearchContentCaseSensitive.Peek());
            Assert.Equal(2, store2.QuickSearchContentContextLines.Peek());
            Assert.Equal("*.txt", store2.QuickSearchContentGlobs.Peek());
            Assert.Equal(3, store2.QuickSearchContentMaxHitsPerFile.Peek());

            Assert.True(await store2.RunQuickSearchNowAsync());
            var hits = store2.QuickSearchContentResults.Peek();
            Assert.Equal(2, hits.Count);
            Assert.All(hits, h => Assert.Equal("a.txt", h.Name));
            Assert.Equal([1, 3], hits.Select(h => h.LineNumber).ToArray());
            Assert.Contains("每文件 3 条", store2.QuickSearchStatusText);
            Assert.Contains("固定字符串", store2.QuickSearchStatusText);
            Assert.Contains("上下文 2 行", store2.QuickSearchStatusText);
            Assert.Contains("Glob 1 条", store2.QuickSearchStatusText);
        }
    }

    [Fact]
    public async Task ApplySavedSearch_LegacyContentPreset_RestoresClassicSingleHitDefaults()
    {
        using var ws = new TempWorkspace("qs-preset-legacy-apply");
        string settingsPath = ws.PathOf("settings.json");
        File.WriteAllText(settingsPath,
            "{\"SavedSearches\":[{\"Id\":\"old\",\"Name\":\"Old\",\"Query\":\"needle\",\"Mode\":\"content\"}]}");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        ws.Write("root/a.txt", "needle one\nneedle two\nneedle three\n");

        using var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false, indexDirectory: indexDir);
        SavedSearch legacy = Assert.Single(store.SavedSearches.Peek());
        Assert.Equal(1, legacy.ContentMaxHitsPerFile);
        Assert.Equal("", legacy.ContentGlobs);
        store.SetQuickSearchRoots(root);
        store.SetQuickSearchContentRegex(true);
        store.SetQuickSearchContentFixed(true);
        store.SetQuickSearchContentCaseSensitive(true);
        store.SetQuickSearchContentContextLines(3);
        store.SetQuickSearchContentGlobs("*.cs");
        store.SetQuickSearchContentMaxHitsPerFile(5);
        store.OpenQuickSearch();
        Assert.True(store.ApplySavedSearch("old"));
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.Equal("needle", store.QuickSearchQuery.Peek());
        Assert.False(store.QuickSearchContentRegex.Peek());
        Assert.False(store.QuickSearchContentFixed.Peek());
        Assert.False(store.QuickSearchContentCaseSensitive.Peek());
        Assert.Equal(0, store.QuickSearchContentContextLines.Peek());
        Assert.Equal("", store.QuickSearchContentGlobs.Peek());
        Assert.Equal(1, store.QuickSearchContentMaxHitsPerFile.Peek());
        Assert.Equal("", store.QuickSearchContentOptionsSummary);

        Assert.True(await store.RunQuickSearchNowAsync());
        ContentSearchHit hit = Assert.Single(store.QuickSearchContentResults.Peek());
        Assert.Equal("a.txt", hit.Name);
        Assert.Equal(1, hit.LineNumber);
    }

    [Fact]
    public async Task QuickSearchUi_MultiHitButtonGroupsHitsSelectsRevealsSavesAndApplies()
    {
        using var ws = new TempWorkspace("qs-multihit-ui");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        string background = ws.Dir("background");
        ws.Write("background/keep.txt", "keep");
        ws.Write("root/a.txt", "needle alpha\nplain\nneedle beta\n");
        ws.Write("root/b.txt", "before\nneedle gamma\nafter\n");
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(root);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(3);
        // Filename mode hides the content advanced controls completely.
        Assert.Null(app.FindById("quick-search-content-options"));
        Assert.Null(app.FindById("quick-search-opt-multihit"));

        app.Click(app.RequireById("quick-search-mode-btn"));
        app.Pump(2);
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        var multiBtn = app.RequireById("quick-search-opt-multihit");
        Assert.Equal("每文件:1", multiBtn.TextContent);
        Assert.Equal("false", multiBtn.GetAttribute("aria-pressed"));
        Assert.Contains("1/2/3/5", multiBtn.GetAttribute("aria-label") ?? "");
        Assert.Contains("每文件", multiBtn.GetAttribute("aria-label") ?? "");
        Assert.DoesNotContain("is-active", multiBtn.Classes);
        Assert.NotNull(app.FindById("quick-search-opt-globs"));

        // Default 1 keeps the classic single-hit row layout (no group cards).
        store.SetQuickSearchQuery("needle");
        Assert.True(WaitContentDone(app, store, "needle", 2));
        app.Pump(2);
        Assert.Equal(2, store.QuickSearchContentResults.Peek().Count);
        Assert.NotNull(app.FindById("quick-search-row-0"));
        Assert.NotNull(app.FindById("quick-search-row-1"));
        Assert.Null(app.FindById("quick-search-row-2"));
        Assert.Null(app.FindById("quick-search-content-group-0"));
        Assert.DoesNotContain("quick-search-content-hit", app.RequireById("quick-search-row-0").Classes);
        Assert.Contains("quick-search-content-row", app.RequireById("quick-search-row-0").Classes);

        // Clicking the button cycles to 2, re-runs the open content query and keeps input focus.
        app.Click(app.RequireById("quick-search-opt-multihit"));
        app.Pump(2);
        Assert.Equal(2, store.QuickSearchContentMaxHitsPerFile.Peek());
        Assert.Equal("每文件:2", app.RequireById("quick-search-opt-multihit").TextContent);
        Assert.Equal("true", app.RequireById("quick-search-opt-multihit").GetAttribute("aria-pressed"));
        Assert.Contains("is-active", app.RequireById("quick-search-opt-multihit").Classes);
        Assert.True(app.WaitUntil(() => app.RequireById("quick-search-input").IsFocused));
        Assert.True(WaitContentDone(app, store, "needle", 3));
        app.Pump(3);
        Assert.Equal(3, store.QuickSearchContentResults.Peek().Count);

        // Consecutive hits of a file are grouped under one file header/card; each hit keeps row-N semantics.
        Assert.NotNull(app.FindById("quick-search-content-group-0"));
        Assert.NotNull(app.FindById("quick-search-content-group-1"));
        Assert.Null(app.FindById("quick-search-content-group-2"));
        Assert.NotNull(app.FindById("quick-search-content-group-head-0"));
        Assert.NotNull(app.FindById("quick-search-content-group-head-1"));
        Assert.Null(app.FindById("quick-search-content-group-head-2"));
        var group0 = app.RequireById("quick-search-content-group-0");
        var head0 = app.RequireById("quick-search-content-group-head-0");
        Assert.Contains("a.txt", head0.TextContent);
        Assert.Contains("2 处", head0.TextContent);
        Assert.Contains("内容", head0.TextContent);
        var group1 = app.RequireById("quick-search-content-group-1");
        Assert.Contains("b.txt", app.RequireById("quick-search-content-group-head-1").TextContent);
        Assert.Contains("1 处", app.RequireById("quick-search-content-group-head-1").TextContent);
        Assert.NotNull(app.FindById("quick-search-row-0"));
        Assert.NotNull(app.FindById("quick-search-row-1"));
        Assert.NotNull(app.FindById("quick-search-row-2"));
        Assert.Null(app.FindById("quick-search-row-3"));
        Assert.Equal(3, group0.Children.Count);
        Assert.Equal(2, group1.Children.Count);
        Assert.Equal(3, app.Descendants().Count(e => e.Classes.Contains("quick-search-content-hit")));
        Assert.Contains("quick-search-content-hit", app.RequireById("quick-search-row-0").Classes);
        Assert.Contains("quick-search-content-row", app.RequireById("quick-search-row-1").Classes);
        var locations = app.Descendants().Where(e => e.Classes.Contains("quick-search-hit-location")).Select(e => e.TextContent).ToArray();
        Assert.Equal(["行 1 · 列 1", "行 3 · 列 1", "行 2 · 列 1"], locations);
        Assert.NotNull(app.FindById("quick-search-snippet"));
        Assert.NotNull(app.FindById("quick-search-snippet-1"));
        Assert.NotNull(app.FindById("quick-search-snippet-2"));
        Assert.Contains("每文件 2 条", store.QuickSearchStatusText);
        Assert.Contains("找到 3 项内容匹配", store.QuickSearchStatusText);

        // Keyboard selection walks every hit inside the groups.
        Assert.Equal(0, store.QuickSearchSelectedIndex.Peek());
        Assert.Contains("is-active", app.RequireById("quick-search-row-0").Classes);
        app.PressKey(PhysicalKey.ArrowDown);
        Assert.Equal(1, store.QuickSearchSelectedIndex.Peek());
        app.Pump(2);
        Assert.Contains("is-active", app.RequireById("quick-search-row-1").Classes);
        Assert.DoesNotContain("is-active", app.RequireById("quick-search-row-0").Classes);
        Assert.Equal("a.txt", store.SelectedQuickSearchHit?.Name);
        app.PressKey(PhysicalKey.ArrowDown);
        Assert.Equal(2, store.QuickSearchSelectedIndex.Peek());
        app.PressKey(PhysicalKey.End);
        Assert.Equal(2, store.QuickSearchSelectedIndex.Peek());
        app.PressKey(PhysicalKey.Home);
        Assert.Equal(0, store.QuickSearchSelectedIndex.Peek());

        // Second hit of a.txt can be selected and revealed (Ctrl+Enter) to its file in the listing.
        store.SetQuickSearchSelectedIndex(1);
        app.Pump(2);
        Assert.Contains("is-active", app.RequireById("quick-search-row-1").Classes);
        app.PressKey(PhysicalKey.Enter, KeyModifiers.Control);
        string rootNormalized = PathUtil.NormalizeOrThrow(root);
        Assert.True(app.WaitUntil(() => !store.Listing.Peek().Loading &&
                                        string.Equals(store.Listing.Peek().Path, rootNormalized, StringComparison.OrdinalIgnoreCase)));
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.Equal("a.txt", store.SelectedEntries().Single().Name);

        // Reopen preserves content mode/query/options and re-runs grouped multi-hit refresh.
        store.OpenQuickSearch();
        app.Pump(3);
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.Equal("needle", store.QuickSearchQuery.Peek());
        Assert.Equal(2, store.QuickSearchContentMaxHitsPerFile.Peek());
        Assert.True(WaitContentDone(app, store, "needle", 3));
        app.Pump(3);
        Assert.NotNull(app.FindById("quick-search-content-group-0"));
        Assert.NotNull(app.FindById("quick-search-opt-multihit"));
        Assert.Equal("每文件:2", app.RequireById("quick-search-opt-multihit").TextContent);

        // Save preset from UI captures the advanced options and max hits.
        app.Click(app.RequireById("quick-search-save"));
        app.Pump(3);
        Assert.True(store.QuickSearchSaveBarOpen.Peek());
        store.SetQuickSearchSaveName("多命中 UI 预设");
        app.Pump(2);
        app.Click(app.RequireById("quick-search-save-confirm"));
        app.Pump(3);
        SavedSearch saved = Assert.Single(store.SavedSearches.Peek());
        Assert.Equal("多命中 UI 预设", saved.Name);
        Assert.Equal(2, saved.ContentMaxHitsPerFile);
        Assert.Equal("content", saved.Mode);
        var savedApply = app.RequireById("quick-search-saved-" + saved.Id);
        Assert.Contains("每文件 2 条", savedApply.GetAttribute("aria-label") ?? "");
        Assert.Contains("每文件 2 条", savedApply.GetAttribute("data-options") ?? "");

        // Change options back to default, then apply the chip: state and grouped results are restored.
        store.SetQuickSearchContentMaxHitsPerFile(1);
        store.SetQuickSearchContentContextLines(2);
        app.Pump(3);
        Assert.True(WaitContentDone(app, store, "needle", 2));
        app.Pump(2);
        Assert.Null(app.FindById("quick-search-content-group-0"));
        app.Click(app.RequireById("quick-search-saved-" + saved.Id));
        app.Pump(3);
        Assert.True(WaitContentDone(app, store, "needle", 3));
        app.Pump(3);
        Assert.Equal(2, store.QuickSearchContentMaxHitsPerFile.Peek());
        Assert.Equal(0, store.QuickSearchContentContextLines.Peek());
        Assert.Equal("每文件:2", app.RequireById("quick-search-opt-multihit").TextContent);
        Assert.NotNull(app.FindById("quick-search-content-group-0"));

        // Dark/light/solid render grouped cards and controls with zero diagnostics.
        store.SetLight(true);
        app.Pump(4);
        Assert.NotNull(app.FindById("quick-search-content-group-0"));
        Assert.NotNull(app.FindById("quick-search-opt-multihit"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetLight(false);
        app.Pump(4);
        store.SetSolidMode(true);
        app.Pump(4);
        Assert.NotNull(app.FindById("quick-search-content-group-0"));
        Assert.NotNull(app.FindById("quick-search-opt-multihit"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetSolidMode(false);
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        // Filename mode hides multihit/content controls again.
        store.SetQuickSearchMode(QuickSearchMode.FileName);
        app.Pump(3);
        Assert.Null(app.FindById("quick-search-opt-multihit"));
        Assert.Null(app.FindById("quick-search-content-options"));
        Assert.Null(app.FindById("quick-search-content-group-0"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
