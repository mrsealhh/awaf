using Awaf.Core;

namespace Awaf.Tests;

public sealed class SettingsStoreTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsEveryPreference()
    {
        using var ws = new TempWorkspace("settings");
        string path = ws.PathOf("profile/settings.json");
        var settings = new AwafSettings
        {
            IsLight = true,
            Accent = "azure",
            ShowHidden = true,
            ShowExtensions = false,
            FoldersFirst = false,
            ShowPreview = false,
            ReduceMotion = true,
            SingleClickOpen = true,
            ComputeFolderSizes = false,
            DefaultView = "icons",
            SortColumn = "Size",
            SortDescending = true,
            PinnedFavorites = [ws.Root],
            RecentLocations = [ws.Root],
            RecentFiles = [ws.Write("recent.txt")],
            Tabs = [new SavedTab(ws.Root, Pinned: true, Title: "Work"), new SavedTab(Locations.Home)],
            ActiveTab = 1,
            LastFolder = ws.Root,
        };

        Assert.True(SettingsStore.Save(settings, path));
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));

        var loaded = SettingsStore.Load(path);
        Assert.True(loaded.IsLight);
        Assert.Equal("azure", loaded.Accent);
        Assert.True(loaded.ShowHidden);
        Assert.False(loaded.ShowExtensions);
        Assert.False(loaded.FoldersFirst);
        Assert.False(loaded.ShowPreview);
        Assert.True(loaded.ReduceMotion);
        Assert.True(loaded.SingleClickOpen);
        Assert.False(loaded.ComputeFolderSizes);
        Assert.Equal("icons", loaded.DefaultView);
        Assert.Equal("Size", loaded.SortColumn);
        Assert.True(loaded.SortDescending);
        Assert.Equal([ws.Root], loaded.PinnedFavorites);
        Assert.Equal([ws.Root], loaded.RecentLocations);
        Assert.Single(loaded.RecentFiles);
        Assert.Equal(2, loaded.Tabs.Count);
        Assert.True(loaded.Tabs[0].Pinned);
        Assert.Equal("Work", loaded.Tabs[0].Title);
        Assert.Equal(Locations.Home, loaded.Tabs[1].Path);
        Assert.Equal(1, loaded.ActiveTab);
        Assert.Equal(ws.Root, loaded.LastFolder);
    }

    [Fact]
    public void Load_CorruptFile_ReturnsDefaults()
    {
        using var ws = new TempWorkspace("settings-bad");
        string path = ws.Write("settings.json", "{ this is not json");
        var loaded = SettingsStore.Load(path);
        Assert.False(loaded.IsLight);
        Assert.Equal("aurora", loaded.Accent);
        Assert.Equal("details", loaded.DefaultView);
        Assert.Empty(loaded.Tabs);
    }

    [Fact]
    public void Normalize_RepairsInvalidValuesAndLimitsLists()
    {
        var settings = new AwafSettings
        {
            Accent = "",
            DefaultView = "tiles",
            SortColumn = "Bogus",
            RecentLocations = Enumerable.Range(0, 30).Select(i => "loc" + i).ToList(),
            RecentFiles = Enumerable.Range(0, 30).Select(i => "file" + i).ToList(),
            Tabs = Enumerable.Range(0, 40).Select(i => new SavedTab("tab" + i)).ToList(),
        };
        settings.Normalize();
        Assert.Equal("aurora", settings.Accent);
        Assert.Equal("details", settings.DefaultView);
        Assert.Equal("Name", settings.SortColumn);
        Assert.Equal(16, settings.RecentLocations.Count);
        Assert.Equal(12, settings.RecentFiles.Count);
        Assert.Equal(24, settings.Tabs.Count);
    }

    [Fact]
    public void Clone_IsDeepForMutableLists()
    {
        var settings = new AwafSettings { PinnedFavorites = ["a"], RecentLocations = ["b"], RecentFiles = ["c"], Tabs = [new SavedTab("d")] };
        var clone = settings.Clone();
        clone.PinnedFavorites.Add("x");
        clone.RecentLocations.Clear();
        clone.RecentFiles.Clear();
        clone.Tabs.Clear();
        Assert.Single(settings.PinnedFavorites);
        Assert.Single(settings.RecentLocations);
        Assert.Single(settings.RecentFiles);
        Assert.Single(settings.Tabs);
    }
}
