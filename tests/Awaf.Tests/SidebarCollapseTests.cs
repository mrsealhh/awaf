using Awaf.App;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class SidebarCollapseTests
{
    static AwafStore NewStore(bool persist = false, string? settingsPath = null, string? initialLocation = null)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: persist, settingsPath: settingsPath, restoreSession: false, autoLoad: false, initialLocation: initialLocation);
    }

    static IEnumerable<Element> Descendants(Element root)
    {
        var stack = new Stack<Element>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            yield return element;
            foreach (var child in element.Children) stack.Push(child);
        }
    }

    [Fact]
    public void Settings_NormalizeAndClone_CollapsedSidebarSections()
    {
        var settings = new AwafSettings
        {
            CollapsedSidebarSections = ["drives", "bogus", "FAVORITES", "drives", " tabs "],
        };
        settings.Normalize();
        Assert.Equal(["favorites", "drives", "tabs"], settings.CollapsedSidebarSections);

        var clone = settings.Clone();
        clone.CollapsedSidebarSections.Add("pinned");
        Assert.Equal(3, settings.CollapsedSidebarSections.Count);
        Assert.Equal(4, clone.CollapsedSidebarSections.Count);
    }

    [Fact]
    public void Store_ToggleAndPersist_CollapsedSectionsAcrossReload()
    {
        using var ws = new TempWorkspace("sidebar-collapse-persist");
        string path = ws.PathOf("profile/settings.json");
        ws.Dir("profile");
        using (var store = NewStore(persist: true, settingsPath: path))
        {
            Assert.False(store.IsSidebarSectionCollapsed(AwafStore.SidebarFavoritesSection));
            int version = store.SidebarVersion.Peek();
            Assert.True(store.ToggleSidebarSection(AwafStore.SidebarFavoritesSection));
            Assert.True(store.IsSidebarSectionCollapsed(AwafStore.SidebarFavoritesSection));
            Assert.True(store.SidebarVersion.Peek() > version);
            Assert.True(store.SetSidebarSectionCollapsed(AwafStore.SidebarDrivesSection, true));
            Assert.False(store.SetSidebarSectionCollapsed("unknown", true));
            Assert.False(store.IsSidebarSectionCollapsed("unknown"));
        }

        using (var restored = NewStore(persist: true, settingsPath: path))
        {
            Assert.True(restored.IsSidebarSectionCollapsed(AwafStore.SidebarFavoritesSection));
            Assert.True(restored.IsSidebarSectionCollapsed(AwafStore.SidebarDrivesSection));
            Assert.False(restored.IsSidebarSectionCollapsed(AwafStore.SidebarPinnedSection));
            Assert.False(restored.ToggleSidebarSection(AwafStore.SidebarFavoritesSection));
            Assert.False(restored.IsSidebarSectionCollapsed(AwafStore.SidebarFavoritesSection));
            restored.ExpandAllSidebarSections();
            Assert.False(restored.IsSidebarSectionCollapsed(AwafStore.SidebarDrivesSection));
        }
    }

    [Fact]
    public void Headless_SidebarHeadings_ToggleSectionsAndKeepCountsVisible()
    {
        using var ws = new TempWorkspace("sidebar-collapse-ui");
        string pinnedFolder = ws.Dir("pinned-folder");
        using var store = NewStore(initialLocation: pinnedFolder);
        store.PinFavorite(pinnedFolder);
        using var app = HeadlessApp.Start(store, 1440, 1600);
        app.Pump(3);

        foreach (string section in AwafSettings.SidebarSectionIds)
            Assert.NotNull(app.FindById("side-toggle-" + section));
        Assert.Contains(app.Descendants(), e => e.Classes.Contains("fav-grid"));
        Assert.Contains(app.Descendants(), e => e.Classes.Contains("library-nav-list"));
        Assert.Contains(app.Descendants(), e => e.Classes.Contains("pinned-row"));
        Assert.Contains(app.Descendants(), e => e.Classes.Contains("tabs-list"));
        Assert.NotNull(app.FindById("tab-row-0"));
        Assert.NotNull(app.FindById("tab-add"));

        // Collapse favorites: huge Quick Access grid disappears while heading/tag/chevron remain.
        app.Click(app.RequireById("side-toggle-favorites"));
        app.Pump(2);
        Assert.True(store.IsSidebarSectionCollapsed("favorites"));
        Assert.DoesNotContain(app.Descendants(), e => e.Classes.Contains("fav-grid"));
        Assert.NotNull(app.FindById("side-section-favorites"));
        Assert.Contains("is-collapsed", app.RequireById("side-section-favorites").ClassName);
        Assert.Equal("false", app.RequireById("side-toggle-favorites").GetAttribute("aria-expanded"));
        Assert.Contains(Descendants(app.RequireById("side-toggle-favorites")), e => e.Classes.Contains("side-heading-chevron"));

        // Expand favorites again.
        app.Click(app.RequireById("side-toggle-favorites"));
        app.Pump(2);
        Assert.False(store.IsSidebarSectionCollapsed("favorites"));
        Assert.Contains(app.Descendants(), e => e.Classes.Contains("fav-grid"));

        // Libraries, pinned, drives and tabs all collapse and expand from their headings.
        foreach (string section in new[] { "libraries", "pinned", "drives", "tabs" })
        {
            string toggleId = "side-toggle-" + section;
            app.Click(app.RequireById(toggleId));
            app.Pump(2);
            Assert.True(store.IsSidebarSectionCollapsed(section), section);
            Assert.Contains("is-collapsed", app.RequireById("side-section-" + section).ClassName);
            Assert.Equal("false", app.RequireById(toggleId).GetAttribute("aria-expanded"));
            if (section == "libraries") Assert.DoesNotContain(app.Descendants(), e => e.Classes.Contains("library-nav-list"));
            if (section == "pinned") Assert.DoesNotContain(app.Descendants(), e => e.Classes.Contains("pinned-row"));
            if (section == "drives") Assert.DoesNotContain(app.Descendants(), e => e.Classes.Contains("drive-row"));
            if (section == "tabs")
            {
                Assert.DoesNotContain(app.Descendants(), e => e.Classes.Contains("tabs-list"));
                Assert.Null(app.FindById("tab-row-0"));
                Assert.NotNull(app.FindById("tab-add"));
            }

            app.Click(app.RequireById(toggleId));
            app.Pump(2);
            Assert.False(store.IsSidebarSectionCollapsed(section), section);
            Assert.Equal("true", app.RequireById(toggleId).GetAttribute("aria-expanded"));
            if (section == "libraries") Assert.Contains(app.Descendants(), e => e.Classes.Contains("library-nav-list"));
            if (section == "pinned") Assert.Contains(app.Descendants(), e => e.Classes.Contains("pinned-row"));
            if (section == "tabs") Assert.Contains(app.Descendants(), e => e.Classes.Contains("tabs-list"));
        }
        Assert.Equal(0, app.ErrorCount);
    }
}
