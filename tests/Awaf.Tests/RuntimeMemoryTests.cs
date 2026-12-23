using System.Diagnostics;
using Awaf.App;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class RuntimeMemoryTests
{
    const string TinyPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAYAAADED76LAAAAXElEQVR42hXKMQEDQQgAsJPyUpCCFKQgBSk4acOQLe+9+n0ESdEMy3ufQJAUzbDfhRAIkqIZNi6kQJAUzbB5oQSCpGiGrQstECRFM2xfGIEgKZph58IKBEnRDMsf+pGXwU1D2IUAAAAASUVORK5CYII=";
    static readonly byte[] TinyPng = Convert.FromBase64String(TinyPngBase64);

    static ShellIconPixels Pixels(int size = 16, long? estimated = null, byte fill = 0x80)
    {
        byte[] rgba = new byte[size * size * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = fill; rgba[i + 1] = (byte)(fill ^ 0x55); rgba[i + 2] = (byte)(fill ^ 0xAA); rgba[i + 3] = 255;
        }
        return new ShellIconPixels(size, size, rgba, estimated);
    }

    static void ResetIcons()
    {
        ShellIconService.ResolverOverride = null;
        ShellIconService.ClearCache();
    }

    static bool WaitUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs) Thread.Sleep(4);
        return condition();
    }

    // ---- Budget constants ------------------------------------------------------------------------------

    [Fact]
    public void MemoryBudget_CacheAndTrimConstants_AreIntentionallyBounded()
    {
        Assert.InRange(MemoryBudget.ShellIconMaxEntries, 1, 256);
        Assert.InRange(MemoryBudget.ShellIconMaxBytes, 1L, 4L * 1024 * 1024);
        Assert.InRange(MemoryBudget.RenderImageCacheBytes, 1L, 16L * 1024 * 1024);
        Assert.InRange(MemoryBudget.RenderGlyphCacheBytes, 1L, 8L * 1024 * 1024);
        Assert.InRange(MemoryBudget.RetainedImageBytes, 1L, 32L * 1024 * 1024);
        Assert.InRange(MemoryBudget.StartupTrimDelayMs, 200, 5000);
        Assert.InRange(MemoryBudget.TrimCoalesceMs, 500, 30000);
    }

    [Fact]
    public void ShellIconService_Defaults_UseMemoryBudget()
    {
        Assert.Equal(MemoryBudget.ShellIconMaxEntries, ShellIconService.MaxEntries);
        Assert.Equal(MemoryBudget.ShellIconMaxBytes, ShellIconService.MaxEstimatedBytes);
        Assert.True(ShellIconService.MaxEntries <= 256);
        Assert.True(ShellIconService.MaxEstimatedBytes <= 4L * 1024 * 1024);
    }

    [Fact]
    public void FileIndexService_DefaultCacheBudget_IsReduced()
    {
        Assert.InRange(FileIndexService.DefaultMaxCachedIndexes, 1, 4);
        Assert.InRange(FileIndexService.DefaultMaxCachedIndexBytes, 1L, 32L * 1024 * 1024);
    }

    [Fact]
    public void AppIcon_WindowBitmap_IsSmallRetainedBitmap()
    {
        var bitmap = AppIcon.WindowBitmap;
        Assert.NotNull(bitmap);
        Assert.False(bitmap.IsDisposed);
        Assert.Equal(AppIcon.WindowIconSize, bitmap.Width);
        Assert.Equal(AppIcon.WindowIconSize, bitmap.Height);
        Assert.True(bitmap.Width * bitmap.Height * 4 <= 64 * 1024);
        Assert.NotEmpty(AppIcon.PngBytes);
        Assert.NotNull(AppIcon.Source);
        Assert.True(AppIcon.SourceIconSize <= 320);
    }

    // ---- Shell icon trim / cache bounds ----------------------------------------------------------------

    [Fact]
    public void ShellIconService_TrimCache_EvictsLruToRequestedBounds()
    {
        ResetIcons();
        ShellIconService.ResolverOverride = request => Pixels(16, estimated: 1024, fill: (byte)(request.Key.Length & 0xff));
        try
        {
            for (int i = 0; i < 20; i++) Assert.NotNull(ShellIconService.GetIconForExtension(".trim" + i));
            Assert.Equal(20, ShellIconService.Stats.Count);
            int evictionsBefore = ShellIconService.Stats.Evictions;

            ShellIconService.TrimCache(maxEntries: 5, maxBytes: long.MaxValue);
            var stats = ShellIconService.Stats;
            Assert.Equal(5, stats.Count);
            Assert.True(stats.Evictions >= evictionsBefore + 15);
            Assert.True(ShellIconService.GetIconForExtension(".trim0") is not null);
        }
        finally { ResetIcons(); }
    }

    [Fact]
    public void ShellIconService_TrimCache_EvictsByByteBudget()
    {
        ResetIcons();
        ShellIconService.ResolverOverride = _ => Pixels(16, estimated: 4096);
        try
        {
            for (int i = 0; i < 10; i++) Assert.NotNull(ShellIconService.GetIconForExtension(".btrim" + i));
            ShellIconService.TrimCache(maxEntries: 100, maxBytes: 8192);
            var stats = ShellIconService.Stats;
            Assert.True(stats.Count <= 2, $"count={stats.Count}");
            Assert.True(stats.EstimatedBytes <= 8192, $"bytes={stats.EstimatedBytes}");
        }
        finally { ResetIcons(); }
    }

    [Fact]
    public void ShellIconService_TrimCache_DoesNotInvalidateCallerHeldBitmap()
    {
        ResetIcons();
        ShellIconService.ResolverOverride = _ => Pixels(16, estimated: 512);
        using var ws = new TempWorkspace("runtime-icon-held");
        try
        {
            string iconFile = ws.Write("held.ico", "not-a-real-icon");
            Assert.True(ShellIconService.TryGetIconForPath(iconFile, false, out var info));
            Assert.NotNull(info.Bitmap);
            ShellIconService.TrimCache(maxEntries: 0, maxBytes: 0);
            Assert.Equal(0, ShellIconService.Stats.Count);
            // Visible nodes keep their ImageSource/Bitmap; trim only detaches the cache entry instead of disposing it.
            Assert.NotNull(info.Source);
            Assert.False(info.Bitmap!.IsDisposed);
        }
        finally { ResetIcons(); }
    }

    [Fact]
    public void ShellIconService_TrimCache_ResetsFailureCache()
    {
        ResetIcons();
        int calls = 0;
        ShellIconService.ResolverOverride = _ =>
        {
            calls++;
            return calls == 1 ? null : Pixels(16, estimated: 256);
        };
        try
        {
            Assert.Null(ShellIconService.GetIconForExtension(".retryme"));
            Assert.Null(ShellIconService.GetIconForExtension(".retryme"));
            Assert.Equal(1, calls);
            ShellIconService.TrimCache();
            var icon = ShellIconService.GetIconForExtension(".retryme");
            Assert.NotNull(icon);
            Assert.Equal(2, calls);
        }
        finally { ResetIcons(); }
    }

    // ---- RuntimeMemory trim orchestration --------------------------------------------------------------

    [Fact]
    public void RuntimeMemory_Capture_ReturnsProcessAndCacheMetrics()
    {
        ResetIcons();
        RuntimeMemory.ResetCoalesceForTests();
        try
        {
            var snapshot = RuntimeMemory.Capture();
            Assert.True(snapshot.WorkingSetBytes > 0);
            Assert.True(snapshot.PrivateBytes > 0);
            Assert.True(snapshot.PeakWorkingSetBytes >= snapshot.WorkingSetBytes);
            Assert.True(snapshot.ManagedHeapBytes > 0);
            Assert.True(snapshot.HandleCount > 0);
            Assert.True(snapshot.ThreadCount > 0);
            Assert.Equal(ShellIconService.Stats.Count, snapshot.ShellIconCount);
            Assert.Equal(0, snapshot.UiImageCount);

            string line = RuntimeMemory.FormatSnapshot("test", snapshot);
            Assert.Contains("label=test", line);
            Assert.Contains("ws=", line);
            Assert.Contains("private=", line);
            Assert.Contains("heap=", line);
        }
        finally { RuntimeMemory.ResetCoalesceForTests(); }
    }

    [Fact]
    public void RuntimeMemory_TrimNow_WorksHeadless_AndTracksCounters()
    {
        RuntimeMemory.DetachHost();
        RuntimeMemory.ResetCoalesceForTests();
        try
        {
            Assert.True(RuntimeMemory.TrimNow(aggressive: true, trimSearchIndex: false, coalesce: false));
            Assert.Equal(1, RuntimeMemory.TrimCount);
            Assert.True(RuntimeMemory.LastTrimDurationMs >= 0);
            Assert.True(RuntimeMemory.LastTrimManagedBefore > 0);
            Assert.True(RuntimeMemory.LastTrimManagedAfter > 0);

            Assert.True(RuntimeMemory.TrimNow(aggressive: false, trimSearchIndex: false, coalesce: false));
            Assert.Equal(2, RuntimeMemory.TrimCount);
        }
        finally { RuntimeMemory.ResetCoalesceForTests(); }
    }

    [Fact]
    public void RuntimeMemory_TrimNow_CoalescesRapidRequests()
    {
        RuntimeMemory.DetachHost();
        RuntimeMemory.ResetCoalesceForTests();
        try
        {
            Assert.True(RuntimeMemory.TrimNow(aggressive: false, coalesce: true));
            Assert.False(RuntimeMemory.TrimNow(aggressive: false, coalesce: true));
            Assert.Equal(1, RuntimeMemory.TrimCount);
            Assert.Equal(1, RuntimeMemory.SkippedTrimCount);

            RuntimeMemory.ResetCoalesceForTests();
            Assert.True(RuntimeMemory.TrimNow(aggressive: false, coalesce: true));
            Assert.Equal(1, RuntimeMemory.TrimCount);
        }
        finally { RuntimeMemory.ResetCoalesceForTests(); }
    }

    [Fact]
    public void RuntimeMemory_RequestTrim_HeadlessWithoutHost_DoesNotScheduleCLRThreadPoolTimer()
    {
        RuntimeMemory.DetachHost();
        RuntimeMemory.ResetCoalesceForTests();
        try
        {
            Assert.False(RuntimeMemory.RequestTrim(trimSearchIndex: false, delayMs: 25, coalesce: true));
            Assert.False(RuntimeMemory.HasActiveHost);
            Assert.False(RuntimeMemory.StartupTrimScheduled);
        }
        finally { RuntimeMemory.ResetCoalesceForTests(); }
    }

    [Fact]
    public void RuntimeMemory_AttachStore_TrimNow_ClearsStoreThumbnailCaches()
    {
        using var ws = new TempWorkspace("runtime-mem-trim");
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        RuntimeMemory.DetachHost();
        RuntimeMemory.ResetCoalesceForTests();
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        store.SetViewMode(ViewMode.Icons);
        store.ThumbnailFileReader = _ => TinyPng;
        RuntimeMemory.AttachStore(store);
        try
        {
            var entry = new FileEntry(ws.PathOf("t.png"), "t.png", ".png", false, false, false, false,
                TinyPng.Length, DateTime.Now, DateTime.Now, FileKind.Image);
            Assert.Null(store.ThumbnailFor(entry));
            Assert.True(WaitUntil(() =>
            {
                store.ThumbnailFor(entry);
                return store.ThumbnailCacheCount == 1 && store.ThumbnailLoadsInFlight == 0;
            }), $"cache={store.ThumbnailCacheCount} inflight={store.ThumbnailLoadsInFlight} pending={store.PendingThumbnailCount}");
            Assert.True(RuntimeMemory.TrimNow(aggressive: false, coalesce: false));
            Assert.Equal(0, store.ThumbnailCacheCount);
            Assert.Equal(0, store.ThumbnailCacheBytes);
        }
        finally
        {
            RuntimeMemory.DetachStore(store);
            RuntimeMemory.ResetCoalesceForTests();
        }
    }

    [Fact]
    public void RuntimeMemory_DetachStore_IsSafeRepeatedly_AndForUnknownStore()
    {
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        RuntimeMemory.DetachStore(store);
        RuntimeMemory.DetachStore(store);
        RuntimeMemory.DetachHost();
        RuntimeMemory.DetachHost();
        Assert.False(RuntimeMemory.HasActiveHost);
    }

    [Fact]
    public void RuntimeMemory_TryApplyHostCacheBudgets_ClampsAwAuiImageRetention()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        using var app = HeadlessApp.Start(store);
        var images = app.Host.Root.Images;
        images.MaxRetainedDecodedBytes = 128L * 1024 * 1024;
        images.MaxEncodedBytes = 128L * 1024 * 1024;

        RuntimeMemory.TryApplyHostCacheBudgets(app.Host.Root);
        Assert.True(images.MaxRetainedDecodedBytes <= MemoryBudget.RetainedImageBytes);
        Assert.True(images.MaxEncodedBytes <= MemoryBudget.RetainedEncodedBytes);

        // Never raises an even smaller budget configured by the host.
        images.MaxRetainedDecodedBytes = 1024;
        RuntimeMemory.TryApplyHostCacheBudgets(app.Host.Root);
        Assert.Equal(1024, images.MaxRetainedDecodedBytes);

        RuntimeMemory.TryApplyHostCacheBudgets(null);
    }

    [Fact]
    public void RuntimeMemory_HostCacheBudgets_SwitchBetweenSolidAndStyledProfiles()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        using var app = HeadlessApp.Start(store);
        var images = app.Host.Root.Images;
        try
        {
            RuntimeMemory.TryApplyHostCacheBudgets(app.Host.Root, MemoryBudget.Solid);
            Assert.Equal(MemoryBudget.Solid.RetainedImageBytes, images.MaxRetainedDecodedBytes);
            Assert.Equal(MemoryBudget.Solid.RetainedEncodedBytes, images.MaxEncodedBytes);

            RuntimeMemory.TryApplyHostCacheBudgets(app.Host.Root, MemoryBudget.Styled);
            Assert.Equal(MemoryBudget.Styled.RetainedImageBytes, images.MaxRetainedDecodedBytes);
            Assert.Equal(MemoryBudget.Styled.RetainedEncodedBytes, images.MaxEncodedBytes);

            RuntimeMemory.TryApplyHostCacheBudgets(app.Host.Root, MemoryBudget.Solid);
            Assert.Equal(MemoryBudget.Solid.RetainedImageBytes, images.MaxRetainedDecodedBytes);
            Assert.Equal(MemoryBudget.Solid.RetainedEncodedBytes, images.MaxEncodedBytes);

            // A smaller host-configured budget is never raised by a mode switch.
            images.MaxRetainedDecodedBytes = 1024;
            images.MaxEncodedBytes = 2048;
            RuntimeMemory.TryApplyHostCacheBudgets(app.Host.Root, MemoryBudget.Styled);
            Assert.Equal(1024, images.MaxRetainedDecodedBytes);
            Assert.Equal(2048, images.MaxEncodedBytes);
        }
        finally
        {
            RuntimeMemory.TryApplyHostCacheBudgets(app.Host.Root, MemoryBudget.Solid);
        }
    }

    [Fact]
    public void ShellIconService_ConfigureBudget_ShrinksToProfileAndRefillsLazily()
    {
        ResetIcons();
        ShellIconService.ResolverOverride = _ => Pixels(16, estimated: 1024);
        try
        {
            ShellIconService.ConfigureBudget(MemoryBudget.StyledShellIconMaxEntries, MemoryBudget.StyledShellIconMaxBytes);
            Assert.Equal(MemoryBudget.StyledShellIconMaxEntries, ShellIconService.CurrentMaxEntries);
            Assert.Equal(MemoryBudget.StyledShellIconMaxBytes, ShellIconService.CurrentMaxBytes);
            for (int i = 0; i < MemoryBudget.StyledShellIconMaxEntries + 12; i++)
                Assert.NotNull(ShellIconService.GetIconForExtension(".profile" + i));
            Assert.Equal(MemoryBudget.StyledShellIconMaxEntries, ShellIconService.Stats.Count);

            ShellIconService.ConfigureBudget(MemoryBudget.ShellIconMaxEntries, MemoryBudget.ShellIconMaxBytes);
            Assert.Equal(MemoryBudget.ShellIconMaxEntries, ShellIconService.CurrentMaxEntries);
            Assert.Equal(MemoryBudget.ShellIconMaxBytes, ShellIconService.CurrentMaxBytes);
            Assert.Equal(MemoryBudget.ShellIconMaxEntries, ShellIconService.Stats.Count);

            ShellIconService.ConfigureBudget(MemoryBudget.StyledShellIconMaxEntries, MemoryBudget.StyledShellIconMaxBytes);
            int before = ShellIconService.Stats.Count;
            Assert.NotNull(ShellIconService.GetIconForExtension(".profile-refill"));
            Assert.Equal(before + 1, ShellIconService.Stats.Count);
        }
        finally
        {
            ResetIcons();
            ShellIconService.ConfigureBudget(MemoryBudget.ShellIconMaxEntries, MemoryBudget.ShellIconMaxBytes);
        }
    }

    [Fact]
    public void RuntimeMemory_TrimWorkingSet_IsSafeToCallRepeatedly()
    {
        _ = RuntimeMemory.TrimWorkingSet();
        _ = RuntimeMemory.TrimWorkingSet();
        Assert.True(RuntimeMemory.TryReadProcessMemory(out long ws, out long priv));
        Assert.True(ws >= 0);
        Assert.True(priv > 0);
    }

    [Fact]
    public void RuntimeMemory_FormatSnapshot_IncludesTrimAndBudgetFields()
    {
        RuntimeMemory.ResetCoalesceForTests();
        _ = RuntimeMemory.TrimNow(aggressive: false, coalesce: false);
        var snapshot = RuntimeMemory.Capture();
        string line = RuntimeMemory.FormatSnapshot("after-trim", snapshot);
        Assert.Contains("trimCount=", line);
        Assert.Contains("shellIcons=", line);
        Assert.Contains("uiImages=", line);
        Assert.Contains("rasterCache=", line);
        Assert.Contains("glyphCache=", line);
        Assert.True(snapshot.TrimCount >= 1);
        RuntimeMemory.ResetCoalesceForTests();
    }
}
