using System.Diagnostics;
using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class DualPaneFlickerTests
{
    static AwafStore NewStore(string? indexDirectory = null)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false, indexDirectory: indexDirectory);
    }

    static ShellIconPixels MakePixels(int size = 16)
    {
        byte[] rgba = new byte[size * size * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = 0x80;
            rgba[i + 1] = 0x40;
            rgba[i + 2] = 0xC0;
            rgba[i + 3] = 255;
        }
        return new ShellIconPixels(size, size, rgba);
    }

    static void ResetIconService()
    {
        ShellIconService.ResolverOverride = null;
        ShellIconService.ConfigureBudget(ShellIconService.MaxEntries, ShellIconService.MaxEstimatedBytes);
        ShellIconService.ClearCache();
    }

    static async Task AwaitUi(HeadlessApp app, Task task, int timeoutMs = 10000)
    {
        app.WaitUntil(() => task.IsCompleted, timeoutMs);
        Assert.True(task.IsCompleted, "UI-thread operation did not complete");
        await task;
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

    static int[] Snapshot(AwafStore store)
    {
        var stats = ShellIconService.Stats;
        return
        [
            store.ShellIconVersion.Peek(),
            store.ThumbnailVersion.Peek(),
            store.FolderSizeVersion.Peek(),
            store.SplitVersion.Peek(),
            store.SelectionVersion.Peek(),
            store.SecondarySelectionVersion.Peek(),
            store.TabsVersion.Peek(),
            stats.Resolved,
            stats.Evictions,
            stats.Count,
        ];
    }

    static bool WaitStable(HeadlessApp app, AwafStore store, int stableFrames = 8, int timeoutMs = 12000)
    {
        var watch = Stopwatch.StartNew();
        int[] last = Snapshot(store);
        int stable = 0;
        while (watch.ElapsedMilliseconds < timeoutMs)
        {
            app.Pump(1);
            Thread.Sleep(20);
            bool loaderIdle = store.ShellIconLoaderForTests?.PendingCount is null or 0;
            int[] current = Snapshot(store);
            if (loaderIdle && current.AsSpan().SequenceEqual(last))
            {
                if (++stable >= stableFrames) return true;
            }
            else
            {
                last = current;
                stable = 0;
            }
        }
        return false;
    }

    static async Task EnableDualPaneAsync(HeadlessApp app, AwafStore store, string left, string right)
    {
        Assert.True(app.Navigate(left));
        app.Pump(3);
        store.SetDualPaneEnabled(true);
        Assert.True(app.WaitUntil(() =>
        {
            var listing = store.SecondaryListing.Peek();
            return !listing.Loading && listing.LoadedAt != DateTime.MinValue;
        }), "secondary pane should load its initial folder");
        await AwaitUi(app, store.NavigateSecondaryAsync(right));
        app.Pump(3);
    }

    static void AssertUsesShellIcons(HeadlessApp app, string paneId)
    {
        var pane = app.RequireById(paneId);
        Assert.Contains(Subtree(pane), element => element.Classes.Contains("shell-icon"));
    }

    static void AssertNoDiagnostics(HeadlessApp app)
    {
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void ShellIconLookup_EvictedUnderPressure_IsSuppressedUntilReset()
    {
        ResetIconService();
        ShellIconService.ResolverOverride = _ => MakePixels();
        try
        {
            ShellIconService.ConfigureBudget(maxEntries: 4, maxBytes: long.MaxValue);
            var requests = Enumerable.Range(0, 6)
                .Select(i => new ShellIconRequest($"ext:.suppress{i}@16", "file.suppress" + i, 0x80, true, 16))
                .ToArray();
            foreach (var request in requests)
                Assert.True(ShellIconService.ResolveRequest(request, out _));
            // The first two keys were evicted by the newer inserts and must stay quiet instead of re-queueing.
            Assert.Equal(ShellIconLookup.Suppressed, ShellIconService.Lookup(requests[0], out _));
            Assert.Equal(ShellIconLookup.Suppressed, ShellIconService.Lookup(requests[1], out _));
            Assert.True(ShellIconService.SuppressedCount >= 2);

            ShellIconService.ResetEvictionSuppression();
            Assert.Equal(ShellIconLookup.Missing, ShellIconService.Lookup(requests[0], out _));
            Assert.True(ShellIconService.ResolveRequest(requests[0], out _));
            Assert.Equal(ShellIconLookup.Cached, ShellIconService.Lookup(requests[0], out _));
        }
        finally
        {
            ResetIconService();
        }
    }

    [Fact]
    public async Task HeadlessDualPane_OverBudgetIconsAndPreviews_SettleWithoutChurnOrPaneReset()
    {
        ResetIconService();
        ShellIconService.ResolverOverride = _ => MakePixels();
        try
        {
            using var ws = new TempWorkspace("dual-flicker-settle");
            string left = ws.Dir("root/left");
            string right = ws.Dir("root/right");
            // 72 distinct extension icons across both panes exceed the 48-entry solid-mode Shell icon budget.
            ws.Write("root/left/alpha.txt", "alpha body");
            ws.Dir("root/left/LeftFolder");
            ws.Write("root/left/LeftFolder/inner.txt", "inner");
            for (int i = 0; i < 34; i++) ws.Write($"root/left/left{i:00}.lext{i:00}", "left " + i);
            ws.Write("root/right/beta.txt", "beta body");
            ws.Dir("root/right/RightFolder");
            ws.Write("root/right/RightFolder/inner.txt", "inner");
            for (int i = 0; i < 34; i++) ws.Write($"root/right/right{i:00}.rext{i:00}", "right " + i);

            using var store = NewStore(ws.Dir("profile/index"));
            using var app = HeadlessApp.Start(store);
            await EnableDualPaneAsync(app, store, left, right);
            Assert.True(WaitStable(app, store), "dual-pane state versions should settle after icons/previews resolve");

            // Both panes keep real Shell icons (the overflow entries fall back to glyphs without request churn).
            AssertUsesShellIcons(app, "pane-left");
            AssertUsesShellIcons(app, "pane-right");
            Assert.True(ShellIconService.SuppressedCount > 0, "overflow icons should be suppressed rather than repeatedly evicted");

            // Select the secondary text file while the secondary pane owns the shared preview area.
            store.ActivatePane(PaneSide.Secondary);
            string beta = ws.PathOf("root/right/beta.txt");
            Assert.True(store.SelectSecondaryPath(beta));
            app.Pump(3);
            Assert.True(app.WaitUntil(() =>
            {
                var target = store.SecondaryPreview.Peek();
                return !target.Loading && target.Data?.Name == "beta.txt";
            }), "secondary preview should resolve asynchronously");
            app.Pump(2);
            var secondaryPreview = app.RequireById("secondary-preview-pane");
            Assert.Contains(Subtree(secondaryPreview), e => e.Classes.Contains("preview-data"));
            Assert.True(store.IsSecondaryActive);

            // Selecting in the primary pane must not clear the secondary selection or its preview data.
            store.ActivatePane(PaneSide.Primary);
            string alpha = ws.PathOf("root/left/alpha.txt");
            Assert.True(store.SelectPath(alpha));
            app.Pump(3);
            Assert.True(app.WaitUntil(() =>
            {
                var target = store.Preview.Peek();
                return !target.Loading && target.Data?.Name == "alpha.txt";
            }), "primary preview should resolve asynchronously");
            app.Pump(2);
            Assert.Equal("beta.txt", store.SecondarySelectedEntries().Single().Name);
            Assert.Equal("beta.txt", store.SecondaryPreview.Peek().Data?.Name);
            Assert.Equal("alpha.txt", store.SelectedEntries().Single().Name);
            Assert.NotNull(app.FindById("preview-pane"));
            Assert.Contains(Subtree(app.RequireById("preview-pane")), e => e.Classes.Contains("preview-data"));
            Assert.Null(app.FindById("secondary-preview-pane"));

            // Switching back to the secondary pane shows its preserved preview immediately.
            store.ActivatePane(PaneSide.Secondary);
            app.Pump(3);
            Assert.NotNull(app.FindById("secondary-preview-pane"));
            Assert.Contains(Subtree(app.RequireById("secondary-preview-pane")), e => e.Classes.Contains("preview-data"));
            Assert.Equal("beta.txt", store.SecondarySelectedEntries().Single().Name);
            Assert.Equal(left, store.Listing.Peek().Path);
            Assert.Equal(right, store.SecondaryListing.Peek().Path);

            Assert.True(WaitStable(app, store), "selection/preview changes should settle without icon churn");
            int[] settled = Snapshot(store);
            var leftRow = app.RequireById("row-0");
            var rightRow = app.RequireById("secondary-row-0");
            var leftPane = app.RequireById("pane-left");
            var rightPane = app.RequireById("pane-right");
            var previewData = store.SecondaryPreview.Peek();
            int pending = store.ShellIconLoaderForTests?.PendingCount ?? 0;
            Assert.Equal(0, pending);

            // Pump several idle frames: no state version, icon resolution, eviction, preview or element may churn.
            for (int i = 0; i < 12; i++)
            {
                app.Pump(1);
                Thread.Sleep(20);
            }
            Assert.Equal(settled, Snapshot(store));
            Assert.Same(leftRow, app.RequireById("row-0"));
            Assert.Same(rightRow, app.RequireById("secondary-row-0"));
            Assert.Same(leftPane, app.RequireById("pane-left"));
            Assert.Same(rightPane, app.RequireById("pane-right"));
            Assert.Same(previewData, store.SecondaryPreview.Peek());
            Assert.Equal("beta.txt", store.SecondarySelectedEntries().Single().Name);
            Assert.Equal("alpha.txt", store.SelectedEntries().Single().Name);
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }
        finally
        {
            ResetIconService();
        }
        await Task.CompletedTask;
    }

    [Fact]
    public async Task HeadlessDualPane_WatcherRefresh_SettlesWithoutLoop()
    {
        ResetIconService();
        ShellIconService.ResolverOverride = _ => MakePixels();
        try
        {
            using var ws = new TempWorkspace("dual-flicker-watch");
            string left = ws.Dir("root/left");
            string right = ws.Dir("root/right");
            ws.Write("root/left/alpha.txt", "alpha body");
            ws.Write("root/right/beta.txt", "beta body");
            using var store = NewStore(ws.Dir("profile/index"));
            using var app = HeadlessApp.Start(store);
            await EnableDualPaneAsync(app, store, left, right);
            Assert.True(WaitStable(app, store), "initial dual-pane state should settle");
            Assert.True(store.HasActiveWatcher);

            ws.Write("root/left/omega.txt", "omega body");
            Assert.True(app.WaitUntil(() =>
            {
                var listing = store.Listing.Peek();
                return !listing.Loading && listing.Entries.Any(e => e.Name == "omega.txt");
            }, 8000), "watcher refresh should pick up the external file once");
            Assert.True(WaitStable(app, store), "watcher refresh should settle without looping");

            int[] settled = Snapshot(store);
            var listing = store.Listing.Peek();
            var rightListing = store.SecondaryListing.Peek();
            // Wait past another debounce window while pumping; a refreshing loop would keep bumping TabsVersion/Listing.
            for (int i = 0; i < 30; i++)
            {
                app.Pump(1);
                Thread.Sleep(20);
            }
            Assert.Equal(settled, Snapshot(store));
            Assert.Same(listing, store.Listing.Peek());
            Assert.Same(rightListing, store.SecondaryListing.Peek());
            Assert.NotNull(app.FindById("row-0"));
            Assert.NotNull(app.FindById("secondary-row-0"));
            AssertNoDiagnostics(app);
        }
        finally
        {
            ResetIconService();
        }
        await Task.CompletedTask;
    }

    [Fact]
    public async Task HeadlessDualPane_ThemeAndSolidModes_StayStableWithNoDiagnostics()
    {
        ResetIconService();
        ShellIconService.ResolverOverride = _ => MakePixels();
        try
        {
            using var ws = new TempWorkspace("dual-flicker-theme");
            string left = ws.Dir("root/left");
            string right = ws.Dir("root/right");
            ws.Write("root/left/alpha.txt", "alpha body");
            ws.Write("root/right/beta.txt", "beta body");
            for (int i = 0; i < 28; i++)
            {
                ws.Write($"root/left/l{i:00}.lx{i:00}", "l");
                ws.Write($"root/right/r{i:00}.rx{i:00}", "r");
            }
            using var store = NewStore(ws.Dir("profile/index"));
            using var app = HeadlessApp.Start(store);
            await EnableDualPaneAsync(app, store, left, right);

            foreach (bool light in new[] { true, false })
            {
                foreach (bool solid in new[] { false, true })
                {
                    store.SetLight(light);
                    store.SetSolidMode(solid);
                    app.Pump(3);
                    Assert.True(WaitStable(app, store), $"dual-pane should settle in light={light}, solid={solid}");
                    AssertUsesShellIcons(app, "pane-left");
                    AssertUsesShellIcons(app, "pane-right");
                    int[] settled = Snapshot(store);
                    for (int i = 0; i < 6; i++)
                    {
                        app.Pump(1);
                        Thread.Sleep(20);
                    }
                    Assert.Equal(settled, Snapshot(store));
                    AssertNoDiagnostics(app);
                }
            }
        }
        finally
        {
            ResetIconService();
        }
        await Task.CompletedTask;
    }
}
