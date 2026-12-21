using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class FolderViewMemoryTests
{
    [Fact]
    public async Task Store_RemembersViewAndSortPerFolder_WithNearestAncestorInheritance()
    {
        using var ws = new TempWorkspace("folder-view-memory");
        string a = ws.Dir("A");
        string child = ws.Dir("A/child");
        string deep = ws.Dir("A/child/deep");
        string b = ws.Dir("B");
        ws.Write("A/one.txt", "1");
        ws.Write("A/two.txt", "22");
        string settingsPath = ws.PathOf("settings.json");

        using (var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false))
        {
            Assert.True(await store.NavigateAsync(a));
            store.SetViewMode(Awaf.App.ViewMode.Icons);
            store.SetSort(SortColumn.Size, true);
            Assert.Equal(Awaf.App.ViewMode.Icons, store.ViewMode.Peek());
            Assert.Equal(SortColumn.Size, store.SortColumn.Peek());
            Assert.True(store.SortDescending.Peek());
            Assert.Equal(1, store.FolderViewCount);

            Assert.True(await store.NavigateAsync(b));
            store.SetViewMode(Awaf.App.ViewMode.Details);
            store.SetSort(SortColumn.Modified, false);
            Assert.Equal(2, store.FolderViewCount);
            store.Persist();

            // Back to A restores its own remembered combination.
            Assert.True(await store.NavigateAsync(a));
            Assert.Equal(Awaf.App.ViewMode.Icons, store.ViewMode.Peek());
            Assert.Equal(SortColumn.Size, store.SortColumn.Peek());
            Assert.True(store.SortDescending.Peek());

            // An unconfigured descendant inherits from the nearest saved ancestor.
            Assert.True(await store.NavigateAsync(child));
            Assert.Equal(Awaf.App.ViewMode.Icons, store.ViewMode.Peek());
            Assert.Equal(SortColumn.Size, store.SortColumn.Peek());
            Assert.True(store.SortDescending.Peek());

            Assert.True(await store.NavigateAsync(deep));
            Assert.Equal(Awaf.App.ViewMode.Icons, store.ViewMode.Peek());
            Assert.Equal(SortColumn.Size, store.SortColumn.Peek());

            // Overriding inside a child saves an exact entry that deeper descendants inherit instead.
            Assert.True(await store.NavigateAsync(child));
            store.SetSort(SortColumn.Name, false);
            Assert.Equal(3, store.FolderViewCount);
            Assert.True(await store.NavigateAsync(deep));
            Assert.Equal(Awaf.App.ViewMode.Icons, store.ViewMode.Peek());
            Assert.Equal(SortColumn.Name, store.SortColumn.Peek());
            Assert.False(store.SortDescending.Peek());

            store.Persist();
        }

        using (var reloaded = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false))
        {
            Assert.Equal(3, reloaded.FolderViewCount);
            Assert.True(await reloaded.NavigateAsync(a));
            Assert.Equal(Awaf.App.ViewMode.Icons, reloaded.ViewMode.Peek());
            Assert.Equal(SortColumn.Size, reloaded.SortColumn.Peek());
            Assert.True(reloaded.SortDescending.Peek());

            Assert.True(await reloaded.NavigateAsync(b));
            Assert.Equal(Awaf.App.ViewMode.Details, reloaded.ViewMode.Peek());
            Assert.Equal(SortColumn.Modified, reloaded.SortColumn.Peek());
            Assert.False(reloaded.SortDescending.Peek());

            Assert.True(await reloaded.NavigateAsync(deep));
            Assert.Equal(Awaf.App.ViewMode.Icons, reloaded.ViewMode.Peek());
            Assert.Equal(SortColumn.Name, reloaded.SortColumn.Peek());
            Assert.False(reloaded.SortDescending.Peek());
        }
    }

    [Fact]
    public async Task Store_ClearFolderViews_RemovesAllMemoryWithoutChangingCurrentView()
    {
        using var ws = new TempWorkspace("folder-view-clear");
        string a = ws.Dir("A");
        string b = ws.Dir("B");
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        Assert.True(await store.NavigateAsync(a));
        store.SetViewMode(Awaf.App.ViewMode.Icons);
        store.SetSort(SortColumn.Type, true);
        Assert.Equal(1, store.FolderViewCount);

        int versionBefore = store.FolderViewsVersion.Peek();
        store.ClearFolderViews();
        Assert.Equal(0, store.FolderViewCount);
        Assert.Equal(versionBefore + 1, store.FolderViewsVersion.Peek());
        Assert.Equal(Awaf.App.ViewMode.Icons, store.ViewMode.Peek());
        Assert.Equal(SortColumn.Type, store.SortColumn.Peek());
        Assert.True(store.SortDescending.Peek());
        Assert.NotNull(store.Notice.Peek());

        // Once cleared, a different folder no longer inherits the old preference.
        store.SetViewMode(Awaf.App.ViewMode.Details);
        store.SetSort(SortColumn.Name, false);
        store.ClearFolderViews();
        Assert.True(await store.NavigateAsync(b));
        Assert.Equal(Awaf.App.ViewMode.Details, store.ViewMode.Peek());
        Assert.Equal(SortColumn.Name, store.SortColumn.Peek());
        Assert.False(store.SortDescending.Peek());
    }

    [Fact]
    public async Task Store_ColumnsView_PersistsRestoresInheritsAndNormalizes()
    {
        using var ws = new TempWorkspace("folder-view-columns");
        string a = ws.Dir("A");
        string child = ws.Dir("A/child");
        string b = ws.Dir("B");
        ws.Write("A/one.txt", "1");
        string settingsPath = ws.PathOf("settings.json");
        using (var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false))
        {
            Assert.True(await store.NavigateAsync(a));
            store.SetViewMode(Awaf.App.ViewMode.Columns);
            Assert.Equal(Awaf.App.ViewMode.Columns, store.ViewMode.Peek());
            var saved = SettingsStore.Load(settingsPath);
            Assert.Equal("columns", saved.DefaultView);
            Assert.Equal("columns", saved.FolderViews[AwafSettings.NormalizeFolderKey(a)].View);

            // An unconfigured descendant inherits columns from the nearest saved ancestor.
            Assert.True(await store.NavigateAsync(child));
            Assert.Equal(Awaf.App.ViewMode.Columns, store.ViewMode.Peek());

            Assert.True(await store.NavigateAsync(b));
            store.SetViewMode(Awaf.App.ViewMode.Photos);
            Assert.Equal("photos", SettingsStore.Load(settingsPath).FolderViews[AwafSettings.NormalizeFolderKey(b)].View);

            // Returning to A restores columns and persists it as the last chosen default view.
            Assert.True(await store.NavigateAsync(a));
            Assert.Equal(Awaf.App.ViewMode.Columns, store.ViewMode.Peek());
            store.Persist();
            Assert.Equal("columns", SettingsStore.Load(settingsPath).DefaultView);
        }
        using (var reloaded = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false))
        {
            Assert.Equal(Awaf.App.ViewMode.Columns, reloaded.ViewMode.Peek());
            Assert.True(await reloaded.NavigateAsync(b));
            Assert.Equal(Awaf.App.ViewMode.Photos, reloaded.ViewMode.Peek());
            Assert.True(await reloaded.NavigateAsync(a));
            Assert.Equal(Awaf.App.ViewMode.Columns, reloaded.ViewMode.Peek());
            Assert.True(await reloaded.NavigateAsync(child));
            Assert.Equal(Awaf.App.ViewMode.Columns, reloaded.ViewMode.Peek());
        }

        var settings = new AwafSettings { DefaultView = "columns" };
        settings.FolderViews[a] = new FolderViewPreference { View = "columns", SortColumn = "Size" };
        settings.FolderViews[b] = new FolderViewPreference { View = "mosaic" };
        settings.Normalize();
        Assert.Equal("columns", settings.DefaultView);
        Assert.Equal("columns", settings.FolderViews[AwafSettings.NormalizeFolderKey(a)].View);
        Assert.Equal("details", settings.FolderViews[AwafSettings.NormalizeFolderKey(b)].View);
        settings.DefaultView = "split";
        settings.Normalize();
        Assert.Equal("details", settings.DefaultView);
    }

    [Fact]
    public async Task Store_ListAndPhotosViews_PersistAndRestorePerFolder()
    {
        using var ws = new TempWorkspace("folder-view-modes");
        string a = ws.Dir("GalleryA");
        string b = ws.Dir("GalleryB");
        string settingsPath = ws.PathOf("settings.json");
        using (var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false))
        {
            Assert.True(await store.NavigateAsync(a));
            store.SetViewMode(Awaf.App.ViewMode.List);
            Assert.Equal(Awaf.App.ViewMode.List, store.ViewMode.Peek());
            var saved = SettingsStore.Load(settingsPath);
            Assert.Equal("list", saved.DefaultView);
            Assert.Equal("list", saved.FolderViews[AwafSettings.NormalizeFolderKey(a)].View);

            Assert.True(await store.NavigateAsync(b));
            store.SetViewMode(Awaf.App.ViewMode.Photos);
            Assert.Equal("photos", SettingsStore.Load(settingsPath).FolderViews[AwafSettings.NormalizeFolderKey(b)].View);
            store.Persist();
        }
        using (var reloaded = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false))
        {
            Assert.True(await reloaded.NavigateAsync(a));
            Assert.Equal(Awaf.App.ViewMode.List, reloaded.ViewMode.Peek());
            Assert.True(await reloaded.NavigateAsync(b));
            Assert.Equal(Awaf.App.ViewMode.Photos, reloaded.ViewMode.Peek());
        }
    }

    [Fact]
    public void Settings_NormalizeFolderViews_CleansInvalidKeysAndBoundsCount()
    {
        using var ws = new TempWorkspace("folder-view-normalize");
        string a = ws.Dir("A");
        var settings = new AwafSettings();
        settings.DefaultView = "photos";
        settings.FolderViews[a + "\\"] = new FolderViewPreference { View = "weird", SortColumn = "Bogus", SortDescending = true };
        settings.FolderViews[""] = new FolderViewPreference();
        settings.Normalize();
        Assert.Equal("photos", settings.DefaultView);
        Assert.Single(settings.FolderViews);
        string key = Assert.Single(settings.FolderViews.Keys);
        Assert.Equal(a, key);
        var pref = settings.FolderViews[key];
        Assert.Equal("details", pref.View);
        Assert.Equal("Name", pref.SortColumn);
        Assert.True(pref.SortDescending);
        settings.DefaultView = "list";
        settings.Normalize();
        Assert.Equal("list", settings.DefaultView);

        for (int i = 0; i < 160; i++)
            settings.FolderViews[ws.Dir("bulk/f" + i)] = new FolderViewPreference { View = "icons", SortColumn = "Size" };
        settings.Normalize();
        Assert.Equal(AwafSettings.MaxFolderViews, settings.FolderViews.Count);
        Assert.All(settings.FolderViews.Values, p =>
        {
            Assert.Equal("icons", p.View);
            Assert.Equal("Size", p.SortColumn);
        });

        var clone = settings.Clone();
        string probeKey = settings.FolderViews.Keys.ElementAt(5);
        bool before = settings.FolderViews[probeKey].SortDescending;
        clone.FolderViews[probeKey].SortDescending = !before;
        Assert.Equal(before, settings.FolderViews[probeKey].SortDescending);
    }
}
