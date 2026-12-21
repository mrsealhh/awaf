using Awaf.Core;

namespace Awaf.Tests;

public sealed class QuickAccessTests
{
    [Fact]
    public void BuildQuickPlaces_PutsWindowsPinsFirst_DedupesAndSkipsInvalidPaths()
    {
        using var ws = new TempWorkspace("quick-access-merge");
        string desktop = ws.Dir("Desktop");
        string project = ws.Dir("Projects/Orbit");
        string image = ws.Write("Pictures/cover.png", "not really an image");
        string code = ws.Write("Projects/Orbit/Program.cs", "class C {}");
        string notes = ws.Write("notes.txt", "hello");
        string defaultsDesktop = ws.Dir("OtherDesktop");
        var defaults = new List<QuickPlace>
        {
            new("desktop", "桌面", desktop, "desktop", "sky"),
            new("desktop-alt", "另一桌面", defaultsDesktop, "desktop", "sky"),
            new("downloads", "下载", ws.Dir("Downloads"), "download", "mint"),
            new("music", "音乐", ws.Dir("Music"), "audio", "rose"),
        };
        var pins = new List<WindowsQuickAccessItem>
        {
            new("项目", project, true),
            new("桌面", desktop, true),          // duplicate of the canonical Desktop slot
            new("cover.png", image, false),      // file pin -> image icon
            new("Program.cs", code, false),      // file pin -> code icon
            new("notes.txt", notes, false),      // file pin -> document icon
            new("项目", project + "\\", true),   // duplicate path with trailing slash
            new("此电脑", "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", true),
            new("", ws.Dir("Unnamed"), true),
            new("relative", "relative\\folder", true),
        };

        var merged = ShellPlaces.BuildQuickPlaces(defaults, pins);
        // 5 unique valid Windows pins (项目, 桌面, cover.png, Program.cs, notes.txt) + 3 defaults not already listed
        // (desktop-alt, downloads, music). The canonical desktop default is replaced by the Explorer pin.
        Assert.Equal(8, merged.Count);

        Assert.Equal("winqa-0", merged[0].Id);
        Assert.Equal("项目", merged[0].Label);
        Assert.Equal(project, merged[0].Path);
        Assert.Equal("folder", merged[0].IconKey);
        Assert.Equal("sky", merged[0].AccentKey);

        Assert.Equal("desktop", merged[1].Id); // canonical Desktop slot keeps its id and icon
        Assert.Equal("桌面", merged[1].Label);
        Assert.Equal("desktop", merged[1].IconKey);

        Assert.Equal("winqa-1", merged[2].Id);
        Assert.Equal("cover.png", merged[2].Label);
        Assert.Equal("image", merged[2].IconKey);
        Assert.Equal("violet", merged[2].AccentKey);

        Assert.Equal("winqa-2", merged[3].Id);
        Assert.Equal("Program.cs", merged[3].Label);
        Assert.Equal("code", merged[3].IconKey);
        Assert.Equal("azure", merged[3].AccentKey);

        Assert.Equal("winqa-3", merged[4].Id);
        Assert.Equal("notes.txt", merged[4].Label);
        Assert.Equal("document", merged[4].IconKey);

        Assert.Equal("desktop-alt", merged[5].Id);
        Assert.Equal("downloads", merged[6].Id);
        Assert.Equal("music", merged[7].Id);
        Assert.Equal(merged.Count, merged.Select(p => p.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void BuildQuickPlaces_WithoutWindowsPins_KeepsDefaultOrder()
    {
        var defaults = new List<QuickPlace>
        {
            new("desktop", "桌面", @"C:\Users\Example\Desktop", "desktop", "sky"),
            new("downloads", "下载", @"C:\Users\Example\Downloads", "download", "mint"),
        };
        var merged = ShellPlaces.BuildQuickPlaces(defaults, []);
        Assert.Equal(["desktop", "downloads"], merged.Select(p => p.Id));
        Assert.Equal(@"C:\Users\Example\Desktop", merged[0].Path);
    }

    [Fact]
    public void SystemQuickAccessReader_IsBestEffortAndReturnsUniqueRootedPaths()
    {
        if (!OperatingSystem.IsWindows()) return;
        var pins = ShellPlaces.GetWindowsQuickAccessPins();
        Assert.NotNull(pins);
        Assert.All(pins, p =>
        {
            Assert.False(string.IsNullOrWhiteSpace(p.Name));
            Assert.True(Path.IsPathFullyQualified(p.Path));
            Assert.DoesNotContain("::", p.Path, StringComparison.Ordinal);
        });
        Assert.Equal(pins.Count, pins.Select(p => p.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        var quick = ShellPlaces.GetQuickPlaces();
        Assert.True(quick.Count >= 4);
        Assert.All(quick, p => Assert.True(Path.IsPathFullyQualified(p.Path)));
        Assert.Contains(quick, p => p.IconKey == "desktop");
        Assert.Contains(quick, p => p.IconKey == "download");
    }
}
