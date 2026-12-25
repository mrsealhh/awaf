using System.Runtime.InteropServices;
using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class ShellIconTests
{
    static ShellIconPixels MakePixels(int width = 16, int height = 16, long? estimatedBytes = null, byte fill = 0x80)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = fill;
            rgba[i + 1] = (byte)(fill ^ 0x55);
            rgba[i + 2] = (byte)(fill ^ 0xAA);
            rgba[i + 3] = 255;
        }
        return new ShellIconPixels(width, height, rgba, estimatedBytes);
    }

    static void ResetIconService()
    {
        ShellIconService.ResolverOverride = null;
        ShellIconService.ConfigureBudget(ShellIconService.MaxEntries, ShellIconService.MaxEstimatedBytes);
        ShellIconService.ClearCache();
    }

    static AwafStore NewStore()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false);
    }

    static IEnumerable<Element> Subtree(Element root)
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

    static void ScrollTo(HeadlessApp app, string id)
    {
        var target = app.RequireById(id);
        var scroll = app.Descendants().FirstOrDefault(e => e.Classes.Contains("settings-scroll"));
        var controller = scroll?.ScrollController ?? scroll?.GetScrollContainer();
        if (scroll is null || controller is null) return;
        double desired = target.BoundingRect.Y + controller.OffsetY - scroll.BoundingRect.Y - 180;
        desired = Math.Clamp(desired, 0, Math.Max(0, controller.MaxOffset.Y));
        _ = controller.ScrollTo(controller.OffsetX, desired, AwAUI.UI.ScrollAnimation.Instant);
        app.Pump(3);
    }

    [Fact]
    public void Cache_HitsByExtensionAndKind_AndCachesFailures()
    {
        ResetIconService();
        int calls = 0;
        ShellIconService.ResolverOverride = request =>
        {
            calls++;
            if (request.Path.Contains("fail", StringComparison.Ordinal)) return null;
            return MakePixels(16, 16);
        };
        try
        {
            var first = ShellIconService.GetIconForExtension(".txt");
            Assert.NotNull(first);
            var second = ShellIconService.GetIconForExtension("TXT");
            Assert.Same(first, second);
            Assert.Equal(1, calls);

            var large = ShellIconService.GetIconForExtension(".txt", large: true);
            Assert.NotNull(large);
            Assert.NotSame(first, large);
            Assert.Equal(2, calls);

            var folder = ShellIconService.GetIconForExtension(null, isDirectory: true);
            Assert.NotNull(folder);
            var folderAgain = ShellIconService.GetIconForExtension(".ignored", isDirectory: true);
            Assert.Same(folder, folderAgain);
            Assert.Equal(3, calls);

            Assert.Null(ShellIconService.GetIconForExtension(".fail"));
            Assert.Null(ShellIconService.GetIconForExtension(".fail"));
            Assert.Equal(1, calls - 3); // the failed resolution is cached and not retried

            var stats = ShellIconService.Stats;
            Assert.Equal(3, stats.Count);
            Assert.Equal(3, stats.Resolved);
            Assert.Equal(2, stats.Hits);
            Assert.True(stats.Failures >= 1);
            Assert.Equal(0, stats.Evictions);
            Assert.True(stats.EstimatedBytes > 0);
        }
        finally
        {
            ResetIconService();
        }
    }

    [Fact]
    public void Cache_EvictsLeastRecentlyUsedAtEntryLimit()
    {
        ResetIconService();
        int calls = 0;
        ShellIconService.ResolverOverride = request =>
        {
            calls++;
            return MakePixels(16, 16, fill: (byte)(calls & 0xff));
        };
        try
        {
            for (int i = 0; i < ShellIconService.MaxEntries + 60; i++)
                Assert.NotNull(ShellIconService.GetIconForExtension(".evict" + i));

            var stats = ShellIconService.Stats;
            Assert.Equal(ShellIconService.MaxEntries, stats.Count);
            Assert.True(stats.Evictions >= 60, $"evictions={stats.Evictions}");
            Assert.True(stats.EstimatedBytes <= ShellIconService.MaxEstimatedBytes);
            Assert.Equal(ShellIconService.MaxEntries + 60, calls);

            int before = calls;
            Assert.NotNull(ShellIconService.GetIconForExtension(".evict0"));
            Assert.Equal(before + 1, calls);
            Assert.Equal(ShellIconService.MaxEntries, ShellIconService.Stats.Count);
        }
        finally
        {
            ResetIconService();
        }
    }

    [Fact]
    public void Cache_EvictsByEstimatedByteBudgetAndReusesExistingKeys()
    {
        ResetIconService();
        long entryBytes = ShellIconService.MaxEstimatedBytes * 2 / 5; // two fit, the third evicts the oldest.
        ShellIconService.ResolverOverride = request => MakePixels(1, 1, estimatedBytes: entryBytes);
        try
        {
            Assert.NotNull(ShellIconService.GetIconForExtension(".big1"));
            Assert.NotNull(ShellIconService.GetIconForExtension(".big2"));
            Assert.NotNull(ShellIconService.GetIconForExtension(".big3"));
            var stats = ShellIconService.Stats;
            Assert.Equal(2, stats.Count);
            Assert.True(stats.EstimatedBytes <= ShellIconService.MaxEstimatedBytes);
            Assert.True(stats.EstimatedBytes <= entryBytes * 2);
            Assert.Equal(1, stats.Evictions);
        }
        finally
        {
            ResetIconService();
        }
    }

    [Fact]
    public void Windows_RealShellIcons_ResolveAndReleaseHandles()
    {
        if (!OperatingSystem.IsWindows()) return;
        ResetIconService();
        try
        {
            string notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");
            Assert.True(File.Exists(notepad));
            Assert.True(ShellIconService.TryGetIconForPath(notepad, false, out var exeInfo), "notepad.exe icon should resolve");
            Assert.NotNull(exeInfo.Source);
            Assert.InRange(exeInfo.Width, 8, 64);
            Assert.InRange(exeInfo.Height, 8, 64);
            Assert.True(exeInfo.EstimatedBytes > 0);
            Assert.NotNull(exeInfo.Bitmap);
            byte[] rgba = exeInfo.Bitmap!.ToRgbaUnpremultiplied();
            Assert.Contains(rgba.Where((_, i) => i % 4 == 3), a => a > 0);

            Assert.NotNull(ShellIconService.GetIconForExtension(".txt"));
            Assert.NotNull(ShellIconService.GetIconForExtension(".txt", large: true));
            Assert.NotNull(ShellIconService.GetIconForExtension(null, isDirectory: true));
            Assert.Null(ShellIconService.GetIconForPath("awaf://recycle/C%3A%5Ctest.txt"));

            // Warm the Shell's own one-time caches before measuring GDI/USER handle deltas.
            for (int i = 0; i < 4; i++) _ = ShellIconService.GetIconForExtension(".warm" + i);
            ShellIconService.ClearCache();
            uint beforeGdi = GetGuiResources(GetCurrentProcess(), 0);
            uint beforeUser = GetGuiResources(GetCurrentProcess(), 1);
            for (int i = 0; i < 48; i++)
                Assert.NotNull(ShellIconService.GetIconForExtension(".handle" + i, large: i % 2 == 1));
            ShellIconService.ClearCache();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            uint afterGdi = GetGuiResources(GetCurrentProcess(), 0);
            uint afterUser = GetGuiResources(GetCurrentProcess(), 1);
            Assert.True(afterGdi <= beforeGdi + 32, $"GDI handles grew from {beforeGdi} to {afterGdi}");
            Assert.True(afterUser <= beforeUser + 32, $"USER handles grew from {beforeUser} to {afterUser}");
        }
        finally
        {
            ResetIconService();
        }
    }

    [Fact]
    public void ShellIconsSetting_DefaultsTrue_RoundTripsAndNormalizes()
    {
        var defaults = new AwafSettings();
        Assert.True(defaults.UseShellIcons);
        defaults.Normalize();
        Assert.True(defaults.UseShellIcons);

        using var ws = new TempWorkspace("shell-setting");
        string path = ws.PathOf("profile/settings.json");
        var saved = new AwafSettings { UseShellIcons = false };
        Assert.True(SettingsStore.Save(saved, path));
        Assert.False(SettingsStore.Load(path).UseShellIcons);

        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        using (var store = new AwafStore(persist: true, settingsPath: path, restoreSession: false, autoLoad: false))
        {
            Assert.False(store.UseShellIcons.Peek());
            Assert.True(store.ToggleShellIcons());
            Assert.True(store.UseShellIcons.Peek());
        }
        Assert.True(SettingsStore.Load(path).UseShellIcons);
    }

    [Fact]
    public async Task Headless_ShellIconToggle_SwitchesBetweenShellImagesAndGlyphsWithoutDiagnostics()
    {
        using var ws = new TempWorkspace("shell-ui");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/alpha.txt", "alpha");
        ws.Write("profile/data/beta.txt", "beta");
        ResetIconService();
        ShellIconService.ResolverOverride = _ => MakePixels(16, 16);
        try
        {
            using var store = NewStore();
            using var app = HeadlessApp.Start(store);
            Assert.True(app.Navigate(data));
            app.Pump(4);
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
            Assert.True(store.UseShellIcons.Peek());

            // v0.10: Shell icons resolve on a background worker, so the row first renders a glyph and swaps to the
            // cached image after the completion bumps ShellIconVersion. Wait for that reactive update instead of
            // assuming the icon is ready on the very first pump.
            Assert.True(app.WaitUntil(() => app.FindById("row-0") is { } firstRow && Subtree(firstRow).Any(e => e.Classes.Contains("shell-icon"))),
                "shell icon should resolve asynchronously and replace the glyph");
            var row = app.RequireById("row-0");
            Assert.Contains(Subtree(row), e => e.Classes.Contains("shell-icon"));

            store.OpenSettings("browsing");
            app.Pump(3);
            var toggle = app.RequireById("setting-shell-icons");
            Assert.Contains("switch", toggle.Classes);
            ScrollTo(app, "setting-shell-icons");
            app.Click(app.RequireById("setting-shell-icons"));
            app.Pump(4);
            Assert.False(store.UseShellIcons.Peek());
            row = app.RequireById("row-0");
            Assert.DoesNotContain(Subtree(row), e => e.Classes.Contains("shell-icon"));
            Assert.Contains(Subtree(row), e => e.Classes.Contains("icon-glyph"));

            app.Click(app.RequireById("settings-close"));
            app.Pump(2);
            store.SetViewMode(ViewMode.Icons);
            app.Pump(3);
            var card = app.RequireById("icon-0");
            Assert.DoesNotContain(Subtree(card), e => e.Classes.Contains("shell-icon"));
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);

            store.SetShellIcons(true);
            Assert.True(app.WaitUntil(() => app.FindById("icon-0") is { } firstCard && Subtree(firstCard).Any(e => e.Classes.Contains("shell-icon"))));
            app.Pump(4);
            card = app.RequireById("icon-0");
            Assert.Contains(Subtree(card), e => e.Classes.Contains("shell-icon"));
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }
        finally
        {
            ResetIconService();
        }
        await Task.CompletedTask;
    }

    [DllImport("user32.dll")]
    static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);

    static IntPtr GetCurrentProcess() => System.Diagnostics.Process.GetCurrentProcess().Handle;
}
