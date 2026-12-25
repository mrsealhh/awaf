using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class UiRefinementTests
{
    static AwafStore NewStore(TempWorkspace? ws = null)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false, indexDirectory: ws?.Dir("profile/index"));
    }

    static void ClickSetting(HeadlessApp app, string id)
    {
        var target = app.RequireById(id);
        var scroll = app.Descendants().First(e => e.Classes.Contains("settings-scroll"));
        var controller = scroll.ScrollController ?? scroll.GetScrollContainer();
        if (controller is not null)
        {
            double desired = target.BoundingRect.Y + controller.OffsetY - scroll.BoundingRect.Y - 180;
            desired = Math.Clamp(desired, 0, Math.Max(0, controller.MaxOffset.Y));
            _ = controller.ScrollTo(controller.OffsetX, desired, AwAUI.UI.ScrollAnimation.Instant);
            app.Pump(3);
        }
        app.Click(app.RequireById(id));
        app.Pump(3);
    }

    [Fact]
    public void ThemeRuntime_ToastBackgroundStaysOpaqueAndLayerIsTopmost()
    {
        using var store = NewStore();
        foreach (double opacity in new[] { ThemeRuntime.MinGlassOpacity, ThemeRuntime.DefaultGlassOpacity, ThemeRuntime.MaxGlassOpacity })
        {
            store.SetGlassOpacity(opacity);
            string css = ThemeRuntime.BuildDynamicCss(store);
            Assert.DoesNotContain("--toast-bg: rgba", css);
            Assert.Contains("--toast-bg: #", css);
        }
        Assert.Contains(".toast-layer { z-index: 1000;", AppStyles.Css);
        Assert.Contains("background-color: var(--toast-bg);", AppStyles.Css);
        Assert.Contains("background-image: none; backdrop-filter: none;", AppStyles.Css);
    }

    [Fact]
    public void Headless_Toast_StaysVisibleAndHitTestableAboveSettings()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, 1440, 900);
        store.OpenSettings();
        app.Pump(4);
        store.Notify("置顶且不透明提示", NoticeKind.Warning);
        app.Pump(3);

        var toast = app.RequireById("toast");
        Assert.True(toast.BoundingRect.Width > 40);
        Assert.True(toast.BoundingRect.Height > 20);
        var hit = app.Host.Root.Input?.HitTester?.HitTest(toast.BoundingRect.Center);
        Assert.NotNull(hit);
        bool insideToast = false;
        for (var cur = hit; cur is not null; cur = cur.Parent)
            if (ReferenceEquals(cur, toast)) { insideToast = true; break; }
        Assert.True(insideToast, $"toast should be topmost at its center, hit={hit?.Id}/{hit?.ClassName}");
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_SettingsCategories_NavigateAcrossSectionsAndSearchAllCategories()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, 1440, 900);
        store.OpenSettings();
        app.Pump(4);

        Assert.Equal("appearance", store.SettingsCategory.Peek());
        Assert.NotNull(app.FindById("settings-nav"));
        foreach (string category in AwafStore.SettingsCategoryIds)
        {
            Assert.NotNull(app.FindById("settings-cat-" + category));
            Assert.NotNull(app.FindById("settings-panel-" + category));
        }
        Assert.DoesNotContain("display:none", app.RequireById("settings-panel-appearance").GetAttribute("style") ?? "");
        Assert.Contains("display:none", app.RequireById("settings-panel-ai").GetAttribute("style") ?? "");
        Assert.NotNull(app.FindById("settings-cat-intro-appearance"));

        app.Click(app.RequireById("settings-cat-ai"));
        app.Pump(4);
        Assert.Equal("ai", store.SettingsCategory.Peek());
        Assert.Contains("is-active", app.RequireById("settings-cat-ai").Classes);
        Assert.DoesNotContain("display:none", app.RequireById("settings-panel-ai").GetAttribute("style") ?? "");
        Assert.Contains("display:none", app.RequireById("settings-panel-appearance").GetAttribute("style") ?? "");
        Assert.True(app.RequireById("settings-agent-section").BoundingRect.Width > 100);

        app.Click(app.RequireById("settings-cat-browsing"));
        app.Pump(4);
        Assert.Equal("browsing", store.SettingsCategory.Peek());
        Assert.Equal("true", app.RequireById("settings-cat-browsing").GetAttribute("aria-selected"));
        Assert.True(app.RequireById("set-folder-size").BoundingRect.Width > 0);

        // Search spans all categories and marks the rail as searching.
        store.SetSettingsQuery("索引");
        app.Pump(4);
        Assert.Contains("is-searching", app.RequireById("settings-nav").Classes);
        Assert.NotNull(app.FindById("settings-index-section"));
        Assert.Null(app.FindById("settings-agent-section"));
        Assert.NotNull(app.FindById("settings-search-input"));

        // Clicking a category clears the search and switches directly to that panel.
        app.Click(app.RequireById("settings-cat-shortcuts"));
        app.Pump(4);
        Assert.Equal("", store.SettingsQuery.Peek());
        Assert.Equal("shortcuts", store.SettingsCategory.Peek());
        Assert.NotNull(app.FindById("settings-shortcuts-section"));
        Assert.True(app.RequireById("settings-shortcuts-section").BoundingRect.Width > 100);

        // Programmatic category entry targets the requested panel on reopen.
        store.CloseSettings();
        app.Pump(2);
        store.OpenSettings("index");
        app.Pump(3);
        Assert.Equal("index", store.SettingsCategory.Peek());
        Assert.DoesNotContain("display:none", app.RequireById("settings-panel-index").GetAttribute("style") ?? "");
        Assert.True(app.RequireById("settings-index-section").BoundingRect.Width > 100);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public async Task Headless_Sidebar_ShowsQuickAccessAndRecentHistoryWithCompactLayout()
    {
        using var ws = new TempWorkspace("sidebar-recent-ui");
        string older = ws.Dir("recent-older");
        string newest = ws.Dir("recent-newest");
        string file = ws.Write("files/report.pdf", "pdf");
        using var store = NewStore(ws);
        store.AddRecentLocation(older);
        store.AddRecentLocation(newest);
        store.AddRecentFile(file);
        using var app = HeadlessApp.Start(store, 1440, 900);
        app.Pump(4);

        Assert.NotNull(app.FindById("side-section-favorites"));
        Assert.Contains("快速访问", app.RequireById("side-toggle-favorites").TextContent);
        Assert.Contains("QUICK ACCESS", app.RequireById("side-toggle-favorites").TextContent);
        var places = ShellPlaces.GetQuickPlaces();
        Assert.True(places.Count >= 2);
        Assert.NotNull(app.FindById("fav-" + places[0].Id));
        var favTiles = app.Descendants().Where(e => e.Classes.Contains("fav-tile")).Take(3).ToList();
        Assert.True(favTiles.Count >= 3, "expected at least three quick-access tiles");
        Assert.Equal(favTiles[0].BoundingRect.Y, favTiles[1].BoundingRect.Y, 1);
        Assert.True(favTiles[2].BoundingRect.Y > favTiles[0].BoundingRect.Y + 10, "quick-access grid should wrap after two columns");
        Assert.True(favTiles[0].BoundingRect.Width > 80);

        Assert.NotNull(app.FindById("side-section-recent"));
        Assert.Contains("最近访问", app.RequireById("side-toggle-recent").TextContent);
        Assert.NotNull(app.FindById("side-recent-0"));
        Assert.NotNull(app.FindById("side-recent-1"));
        Assert.NotNull(app.FindById("side-recent-2"));
        // Interleaves newest location, newest file, older location.
        Assert.Contains("recent-newest", app.RequireById("side-recent-0").TextContent);
        Assert.Contains("report.pdf", app.RequireById("side-recent-1").TextContent);
        Assert.Contains("recent-older", app.RequireById("side-recent-2").TextContent);
        Assert.NotNull(app.FindById("side-recent-clear"));

        app.Click(app.RequireById("side-recent-0"));
        Assert.True(app.WaitUntil(() => string.Equals(store.CurrentFolder, newest, StringComparison.OrdinalIgnoreCase), 7000));
        app.Pump(3);
        Assert.Contains("is-active", app.RequireById("side-recent-0").Classes);

        // Clearing recent entries refreshes both sidebar and empty state without collapsing the section.
        app.Click(app.RequireById("side-recent-clear"));
        app.Pump(4);
        Assert.Empty(store.RecentLocations);
        Assert.Empty(store.RecentFiles);
        Assert.NotNull(app.FindById("side-recent-empty"));
        Assert.Null(app.FindById("side-recent-0"));
        Assert.False(store.IsSidebarSectionCollapsed(AwafStore.SidebarRecentSection));
        Assert.Contains("disabled", app.RequireById("side-recent-clear").Classes);

        // The new section participates in collapse/expand persistence.
        app.Click(app.RequireById("side-toggle-recent"));
        app.Pump(3);
        Assert.True(store.IsSidebarSectionCollapsed(AwafStore.SidebarRecentSection));
        Assert.Null(app.FindById("side-recent-empty"));
        Assert.Equal("false", app.RequireById("side-toggle-recent").GetAttribute("aria-expanded"));
        app.Click(app.RequireById("side-toggle-recent"));
        app.Pump(3);
        Assert.False(store.IsSidebarSectionCollapsed(AwafStore.SidebarRecentSection));
        Assert.NotNull(app.FindById("side-recent-empty"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
