using System.Diagnostics;
using Awaf.App;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class ThumbnailMemoryTests
{
    const string TinyPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAYAAADED76LAAAAXElEQVR42hXKMQEDQQgAsJPyUpCCFKQgBSk4acOQLe+9+n0ESdEMy3ufQJAUzbDfhRAIkqIZNi6kQJAUzbB5oQSCpGiGrQstECRFM2xfGIEgKZph58IKBEnRDMsf+pGXwU1D2IUAAAAASUVORK5CYII=";
    static readonly byte[] TinyPng = Convert.FromBase64String(TinyPngBase64);

    static AwafStore NewStore()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false);
    }

    static FileEntry ImageEntry(string path, long? size = null)
    {
        long actual = size ?? (File.Exists(path) ? new FileInfo(path).Length : TinyPng.Length);
        return new FileEntry(path, Path.GetFileName(path), ".png", false, false, false, false,
            actual, DateTime.Now, DateTime.Now, FileKind.Image);
    }

    static async Task<bool> WaitUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
            await Task.Delay(3);
        return condition();
    }

    // ---- Cache class unit tests -------------------------------------------------------------------------

    [Fact]
    public void Cache_HitsTouchLru_AndEvictLeastRecentlyUsed()
    {
        var cache = new ThumbnailMemoryCache<string, int>(maxEntries: 2, maxBytes: 1000);
        Assert.True(cache.Add("a", 1, 10));
        Assert.True(cache.Add("b", 2, 10));
        Assert.True(cache.TryGet("a", out int a));
        Assert.Equal(1, a);
        Assert.True(cache.Add("c", 3, 10)); // b is now least-recently used.
        Assert.False(cache.ContainsKey("b"));
        Assert.True(cache.ContainsKey("a"));
        Assert.True(cache.ContainsKey("c"));
        Assert.Equal(2, cache.Count);
        Assert.Equal(20, cache.Bytes);

        Assert.True(cache.TryGet("a", out _)); // touch a
        Assert.True(cache.Add("d", 4, 10)); // c is now least-recently used.
        Assert.False(cache.ContainsKey("c"));
        Assert.True(cache.ContainsKey("a"));
        Assert.True(cache.ContainsKey("d"));
        Assert.Equal(2, cache.Count);
        Assert.Equal(20, cache.Bytes);
        Assert.False(cache.TryGet("c", out _));
    }

    [Fact]
    public void Cache_ByteBudget_EvictsOldestUntilWithinBudget()
    {
        var cache = new ThumbnailMemoryCache<string, int>(maxEntries: 10, maxBytes: 100);
        Assert.True(cache.Add("a", 1, 60));
        Assert.True(cache.Add("b", 2, 30));
        Assert.True(cache.Add("c", 3, 10));
        Assert.Equal(100, cache.Bytes);
        Assert.Equal(3, cache.Count);

        Assert.True(cache.Add("d", 4, 50));
        Assert.False(cache.ContainsKey("a"));
        Assert.True(cache.ContainsKey("b"));
        Assert.True(cache.ContainsKey("c"));
        Assert.True(cache.ContainsKey("d"));
        Assert.Equal(90, cache.Bytes);
        Assert.Equal(3, cache.Count);
        Assert.True(cache.Bytes <= cache.MaxBytes);
    }

    [Fact]
    public void Cache_EntryCap_EvictsLeastRecentlyUsed()
    {
        var cache = new ThumbnailMemoryCache<string, int>(maxEntries: 2, maxBytes: long.MaxValue);
        Assert.True(cache.Add("a", 1, 1));
        Assert.True(cache.Add("b", 2, 1));
        Assert.True(cache.Add("c", 3, 1));
        Assert.False(cache.ContainsKey("a"));
        Assert.True(cache.ContainsKey("b"));
        Assert.True(cache.ContainsKey("c"));
        Assert.Equal(2, cache.Count);
        Assert.Equal(2, cache.Bytes);
    }

    [Fact]
    public void Cache_OversizedItem_IsSkippedWithoutEvictingExistingEntries()
    {
        var empty = new ThumbnailMemoryCache<string, int>(maxEntries: 4, maxBytes: 100);
        Assert.False(empty.Add("huge", 1, 101));
        Assert.Equal(0, empty.Count);
        Assert.Equal(0, empty.Bytes);

        var cache = new ThumbnailMemoryCache<string, int>(maxEntries: 4, maxBytes: 100);
        Assert.True(cache.Add("a", 1, 40));
        Assert.False(cache.Add("huge", 2, 101));
        Assert.True(cache.ContainsKey("a"));
        Assert.False(cache.ContainsKey("huge"));
        Assert.Equal(1, cache.Count);
        Assert.Equal(40, cache.Bytes);

        Assert.True(cache.Add("exact", 3, 100)); // fits alone after evicting a
        Assert.False(cache.ContainsKey("a"));
        Assert.True(cache.ContainsKey("exact"));
        Assert.Equal(100, cache.Bytes);
    }

    [Fact]
    public void Cache_SetBudget_TrimsToNewBounds_AndRaisingKeepsEntries()
    {
        var cache = new ThumbnailMemoryCache<string, int>(maxEntries: 4, maxBytes: 1000);
        Assert.True(cache.Add("a", 1, 10));
        Assert.True(cache.Add("b", 2, 20));
        Assert.True(cache.Add("c", 3, 30));
        Assert.True(cache.Add("d", 4, 40));

        cache.SetBudget(2, 1000);
        Assert.Equal(2, cache.MaxEntries);
        Assert.Equal(2, cache.Count);
        Assert.True(cache.ContainsKey("d"));
        Assert.True(cache.ContainsKey("c"));
        Assert.False(cache.ContainsKey("a"));
        Assert.Equal(70, cache.Bytes);

        cache.SetBudget(10, 50);
        Assert.Equal(10, cache.MaxEntries);
        Assert.Equal(50, cache.MaxBytes);
        Assert.Equal(1, cache.Count);
        Assert.True(cache.ContainsKey("d"));
        Assert.Equal(40, cache.Bytes);

        cache.SetBudget(8, 500);
        Assert.Equal(8, cache.MaxEntries);
        Assert.Equal(500, cache.MaxBytes);
        Assert.Equal(1, cache.Count);
        Assert.Equal(40, cache.Bytes);

        Assert.Throws<ArgumentOutOfRangeException>(() => cache.SetBudget(0, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => cache.SetBudget(2, -1));
    }

    [Fact]
    public void Cache_ReplaceRemoveAndClear_KeepAccountingConsistent()
    {
        var cache = new ThumbnailMemoryCache<string, int>(maxEntries: 4, maxBytes: 1000);
        Assert.True(cache.Add("a", 1, 30));
        Assert.True(cache.Add("a", 2, 70));
        Assert.Equal(1, cache.Count);
        Assert.Equal(70, cache.Bytes);
        Assert.True(cache.TryGet("a", out int value));
        Assert.Equal(2, value);

        Assert.True(cache.TryRemove("a", out int removed));
        Assert.Equal(2, removed);
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.Bytes);
        Assert.False(cache.TryRemove("a", out _));

        cache.Add("b", 3, 10);
        cache.Add("c", 4, 20);
        cache.Remove("b");
        Assert.Equal(1, cache.Count);
        Assert.Equal(20, cache.Bytes);
        cache.Clear();
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.Bytes);
    }

    [Fact]
    public void Estimator_UsesPixelDimensionsWithRawFallback()
    {
        Assert.Equal(256, ThumbnailMemoryEstimator.EstimateDecodedBytes(TinyPng)); // 8x8 * 4 bytes
        byte[] unknown = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        Assert.Equal(40, ThumbnailMemoryEstimator.EstimateDecodedBytes(unknown));
        Assert.Equal(0, ThumbnailMemoryEstimator.EstimateDecodedBytes([]));
    }

    // ---- Store-level tests ------------------------------------------------------------------------------

    [Fact]
    public async Task Store_ThumbnailCache_LoadsOnce_HitsCache_AndClearDropsEverything()
    {
        using var ws = new TempWorkspace("thumb-basic");
        using var store = NewStore();
        store.SetViewMode(ViewMode.Icons);
        int reads = 0;
        store.ThumbnailFileReader = path =>
        {
            Interlocked.Increment(ref reads);
            return File.ReadAllBytes(path);
        };

        var entries = Enumerable.Range(0, 3).Select(i =>
        {
            string path = ws.WriteBytes($"img{i}.png", TinyPng);
            return ImageEntry(path);
        }).ToArray();

        foreach (var entry in entries) Assert.Null(store.ThumbnailFor(entry));
        bool loaded = await WaitUntil(() =>
        {
            foreach (var entry in entries) store.ThumbnailFor(entry);
            return store.ThumbnailCacheCount == entries.Length &&
                   store.PendingThumbnailCount == 0 &&
                   store.ThumbnailLoadsInFlight == 0;
        });
        Assert.True(loaded, $"cache={store.ThumbnailCacheCount} bytes={store.ThumbnailCacheBytes} pending={store.PendingThumbnailCount} failed={store.ThumbnailFailureCount} reads={Volatile.Read(ref reads)} inflight={store.ThumbnailLoadsInFlight} mode={store.ViewMode.Peek()}");
        Assert.Equal(3, Volatile.Read(ref reads));
        Assert.Equal(3 * 256, store.ThumbnailCacheBytes); // three 8x8 decoded images
        Assert.True(store.ThumbnailCacheBytes <= AwafStore.MaxThumbnailCacheBytes);

        var first = store.ThumbnailFor(entries[0]);
        Assert.NotNull(first);
        Assert.Same(first, store.ThumbnailFor(entries[0]));
        Assert.Equal(3, Volatile.Read(ref reads)); // cache hit did not reload

        int generation = store.ThumbnailGeneration;
        store.ClearThumbnails();
        Assert.Equal(generation + 1, store.ThumbnailGeneration);
        Assert.Equal(0, store.ThumbnailCacheCount);
        Assert.Equal(0, store.ThumbnailCacheBytes);
        Assert.Equal(0, store.PendingThumbnailCount);
        Assert.Equal(0, store.PendingThumbnailBytes);
        Assert.Equal(0, store.ThumbnailFailureCount);
    }

    [Fact]
    public async Task Store_ClearThumbnails_DropsLateLoads()
    {
        using var ws = new TempWorkspace("thumb-late");
        using var store = NewStore();
        store.SetViewMode(ViewMode.Icons);
        using var started = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        store.ThumbnailFileReader = _ =>
        {
            started.Set();
            release.Wait(5000);
            return TinyPng;
        };
        var entry = ImageEntry(ws.PathOf("late.png"), TinyPng.Length);
        int generation = store.ThumbnailGeneration;
        Assert.Null(store.ThumbnailFor(entry));
        Assert.True(started.Wait(2000));
        Assert.True(await WaitUntil(() => store.ThumbnailLoadsInFlight == 1));

        store.ClearThumbnails();
        Assert.Equal(generation + 1, store.ThumbnailGeneration);
        release.Set();
        Assert.True(await WaitUntil(() => store.ThumbnailLoadsInFlight == 0));
        await Task.Delay(30);

        Assert.Equal(0, store.ThumbnailCacheCount);
        Assert.Equal(0, store.ThumbnailCacheBytes);
        Assert.Equal(0, store.PendingThumbnailCount);
        Assert.Equal(0, store.ThumbnailFailureCount);
    }

    [Fact]
    public async Task Store_PendingThumbnailCache_IsBoundedByEntries()
    {
        using var ws = new TempWorkspace("thumb-pending");
        using var store = NewStore();
        store.SetViewMode(ViewMode.Icons);
        int reads = 0;
        store.ThumbnailFileReader = _ =>
        {
            Interlocked.Increment(ref reads);
            return TinyPng;
        };
        int total = AwafStore.MaxPendingThumbnailEntries + 16;
        var entries = Enumerable.Range(0, total)
            .Select(i => ImageEntry(ws.PathOf($"pending{i}.png"), TinyPng.Length))
            .ToArray();
        foreach (var entry in entries) Assert.Null(store.ThumbnailFor(entry));

        bool settled = await WaitUntil(() =>
            Volatile.Read(ref reads) == total &&
            store.ThumbnailLoadsInFlight == 0 &&
            store.ThumbnailCacheCount == 0);
        Assert.True(settled);
        Assert.Equal(AwafStore.MaxPendingThumbnailEntries, store.PendingThumbnailCount);
        Assert.True(store.PendingThumbnailBytes <= AwafStore.MaxPendingThumbnailBytes);
        Assert.Equal((long)AwafStore.MaxPendingThumbnailEntries * TinyPng.Length, store.PendingThumbnailBytes);
    }

    [Fact]
    public async Task Store_ThumbnailDecodedCache_IsBounded_AndUsesLruEviction()
    {
        using var ws = new TempWorkspace("thumb-lru");
        using var store = NewStore();
        store.SetViewMode(ViewMode.Icons);
        int reads = 0;
        store.ThumbnailFileReader = path =>
        {
            Interlocked.Increment(ref reads);
            return File.ReadAllBytes(path);
        };
        var entries = new FileEntry[AwafStore.MaxThumbnailCacheEntries];
        for (int i = 0; i < entries.Length; i++)
        {
            string path = ws.WriteBytes($"lru{i}.png", TinyPng);
            entries[i] = ImageEntry(path);
            store.ThumbnailFor(entries[i]);
            Assert.True(await WaitUntil(() => store.ThumbnailFor(entries[i]) is not null, 2000), $"image {i} did not decode");
        }
        // Cache is full with entries 0..119; entry 0 is the least-recently used.
        Assert.Equal(AwafStore.MaxThumbnailCacheEntries, store.ThumbnailCacheCount);
        Assert.True(store.ThumbnailCacheBytes <= AwafStore.MaxThumbnailCacheBytes);
        int readsBeforeTouch = Volatile.Read(ref reads);
        Assert.NotNull(store.ThumbnailFor(entries[0])); // touch entry 0
        Assert.Equal(readsBeforeTouch, Volatile.Read(ref reads));

        // Loading one more image must evict entry 1, not the recently touched entry 0.
        string extraPath = ws.WriteBytes($"lru{entries.Length}.png", TinyPng);
        var extraEntry = ImageEntry(extraPath);
        Assert.Null(store.ThumbnailFor(extraEntry));
        Assert.True(await WaitUntil(() => store.ThumbnailFor(extraEntry) is not null, 2000));
        Assert.Equal(AwafStore.MaxThumbnailCacheEntries, store.ThumbnailCacheCount);
        Assert.True(store.ThumbnailCacheBytes <= AwafStore.MaxThumbnailCacheBytes);
        Assert.NotNull(store.ThumbnailFor(entries[0])); // still cached after eviction
        Assert.Null(store.ThumbnailFor(entries[1])); // evicted least-recently used entry
    }

    [Fact]
    public async Task Store_ThumbnailFailureCache_IsBounded()
    {
        using var ws = new TempWorkspace("thumb-failed");
        using var store = NewStore();
        store.SetViewMode(ViewMode.Icons);
        int calls = 0;
        store.ThumbnailFileReader = _ =>
        {
            Interlocked.Increment(ref calls);
            throw new FileNotFoundException("missing");
        };
        int total = AwafStore.MaxThumbnailFailures + 38;
        var entries = Enumerable.Range(0, total)
            .Select(i => ImageEntry(ws.PathOf($"missing{i}.png"), TinyPng.Length))
            .ToArray();
        foreach (var entry in entries) store.ThumbnailFor(entry);

        bool settled = await WaitUntil(() =>
            Volatile.Read(ref calls) == total &&
            store.ThumbnailLoadsInFlight == 0 &&
            store.ThumbnailFailureCount == AwafStore.MaxThumbnailFailures, 8000);
        Assert.True(settled, $"calls={Volatile.Read(ref calls)}, failures={store.ThumbnailFailureCount}");
        Assert.Equal(AwafStore.MaxThumbnailFailures, store.ThumbnailFailureCount);
        // A failed entry is not retried while remembered.
        int before = Volatile.Read(ref calls);
        Assert.Null(store.ThumbnailFor(entries[total - 1]));
        Assert.Equal(before, Volatile.Read(ref calls));
    }

    [Fact]
    public async Task Store_MissingOrOversizedFile_MarksFailed()
    {
        using var ws = new TempWorkspace("thumb-invalid");
        using var store = NewStore();
        store.SetViewMode(ViewMode.Icons);

        string bigPath = ws.PathOf("big.png");
        using (var fs = File.Create(bigPath)) fs.SetLength(AwafStore.MaxThumbnailFileBytes + 1);
        // Stale metadata says tiny, so ThumbnailFor attempts the load and the loader enforces the real size.
        var bigEntry = ImageEntry(bigPath, size: TinyPng.Length);
        var missingEntry = ImageEntry(ws.PathOf("does-not-exist.png"), size: TinyPng.Length);

        Assert.Null(store.ThumbnailFor(bigEntry));
        Assert.Null(store.ThumbnailFor(missingEntry));
        Assert.True(await WaitUntil(() => store.ThumbnailFailureCount == 2 && store.ThumbnailLoadsInFlight == 0));
        Assert.Equal(2, store.ThumbnailFailureCount);
        Assert.Equal(0, store.PendingThumbnailCount);
        Assert.Equal(0, store.ThumbnailCacheCount);
        Assert.Null(store.ThumbnailFor(bigEntry));
        Assert.Null(store.ThumbnailFor(missingEntry));
    }

    [Fact]
    public async Task Store_PreviewImageCache_IsBoundedAndLru()
    {
        using var store = NewStore();
        static PreviewData Data(int i) => new(
            $@"C:\virtual\preview{i}.png", $"preview{i}.png", PreviewKind.Image, FileKind.Image,
            TinyPng.Length, DateTime.Now, DateTime.Now, ImageBytes: TinyPng, PixelWidth: 8, PixelHeight: 8);

        var sources = new ImageSource?[AwafStore.MaxPreviewImageEntries + 1];
        for (int i = 0; i < AwafStore.MaxPreviewImageEntries; i++)
        {
            sources[i] = store.PreviewImage(Data(i));
            Assert.NotNull(sources[i]);
        }
        Assert.Equal(AwafStore.MaxPreviewImageEntries, store.PreviewImageCacheCount);
        Assert.Equal((long)AwafStore.MaxPreviewImageEntries * 256, store.PreviewImageCacheBytes);
        Assert.True(store.PreviewImageCacheBytes <= AwafStore.MaxPreviewImageBytes);

        // Touch entry 0 so entry 1 becomes least-recently used.
        Assert.Same(sources[0], store.PreviewImage(Data(0)));
        sources[AwafStore.MaxPreviewImageEntries] = store.PreviewImage(Data(AwafStore.MaxPreviewImageEntries));
        Assert.NotNull(sources[^1]);
        Assert.Equal(AwafStore.MaxPreviewImageEntries, store.PreviewImageCacheCount);
        Assert.True(store.PreviewImageCacheBytes <= AwafStore.MaxPreviewImageBytes);

        Assert.Same(sources[0], store.PreviewImage(Data(0))); // kept although oldest inserted
        Assert.NotSame(sources[1], store.PreviewImage(Data(1))); // evicted, decoded again
        Assert.Equal(AwafStore.MaxPreviewImageEntries, store.PreviewImageCacheCount);
        Assert.True(store.PreviewImageCacheBytes <= AwafStore.MaxPreviewImageBytes);
    }

    [Fact]
    public async Task Store_ThumbnailLoads_AreLimitedToFour()
    {
        using var ws = new TempWorkspace("thumb-concurrency");
        using var store = NewStore();
        store.SetViewMode(ViewMode.Icons);
        using var release = new ManualResetEventSlim(false);
        using var fourEntered = new CountdownEvent(AwafStore.MaxConcurrentThumbnailLoads);
        int active = 0, max = 0, calls = 0, enteredCount = 0;
        store.ThumbnailFileReader = _ =>
        {
            Interlocked.Increment(ref calls);
            int now = Interlocked.Increment(ref active);
            int seen;
            while ((seen = Volatile.Read(ref max)) < now &&
                   Interlocked.CompareExchange(ref max, now, seen) != seen) { }
            if (Interlocked.Increment(ref enteredCount) <= AwafStore.MaxConcurrentThumbnailLoads) fourEntered.Signal();
            release.Wait(5000);
            Interlocked.Decrement(ref active);
            return TinyPng;
        };
        var entries = Enumerable.Range(0, 12)
            .Select(i => ImageEntry(ws.PathOf($"c{i}.png"), TinyPng.Length))
            .ToArray();
        foreach (var entry in entries) store.ThumbnailFor(entry);

        Assert.True(fourEntered.Wait(3000), "four reads should start");
        await Task.Delay(80);
        Assert.Equal(AwafStore.MaxConcurrentThumbnailLoads, Volatile.Read(ref calls));
        Assert.True(Volatile.Read(ref max) <= AwafStore.MaxConcurrentThumbnailLoads);
        Assert.InRange(store.ThumbnailLoadsInFlight, 1, AwafStore.MaxConcurrentThumbnailLoads);

        release.Set();
        Assert.True(await WaitUntil(() =>
            Volatile.Read(ref calls) == entries.Length && store.ThumbnailLoadsInFlight == 0, 5000));
        Assert.Equal(AwafStore.MaxConcurrentThumbnailLoads, Volatile.Read(ref max));
        Assert.True(store.PendingThumbnailCount <= AwafStore.MaxPendingThumbnailEntries);
    }

    [Fact]
    public async Task Store_DisposeDuringThumbnailLoads_IsSafe()
    {
        using var ws = new TempWorkspace("thumb-dispose");
        var store = NewStore();
        store.SetViewMode(ViewMode.Icons);
        using var started = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        int startedCount = 0;
        store.ThumbnailFileReader = _ =>
        {
            if (Interlocked.Increment(ref startedCount) == 1) started.Set();
            release.Wait(5000);
            return TinyPng;
        };
        var entries = Enumerable.Range(0, 10)
            .Select(i => ImageEntry(ws.PathOf($"d{i}.png"), TinyPng.Length))
            .ToArray();
        foreach (var entry in entries) store.ThumbnailFor(entry);
        Assert.True(started.Wait(2000));
        Assert.True(await WaitUntil(() => store.ThumbnailLoadsInFlight >= 1));

        store.Dispose();
        release.Set();
        Assert.Null(store.ThumbnailFor(entries[0]));
        Assert.True(await WaitUntil(() => store.ThumbnailLoadsInFlight == 0, 4000));
        await Task.Delay(30);
        Assert.Equal(0, store.ThumbnailCacheCount);
        Assert.Equal(0, store.PendingThumbnailCount);
    }

    [Fact]
    public void IconsAndPhotos_RenderThumbnails_WithoutDiagnostics_AndClearOnLeaving()
    {
        using var ws = new TempWorkspace("thumb-ui");
        string data = ws.Dir("images");
        for (int i = 0; i < 6; i++) ws.WriteBytes($"images/p{i}.png", TinyPng);

        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        store.SetViewMode(ViewMode.Icons);
        app.Pump(3);
        Assert.True(app.WaitUntil(() => store.ThumbnailCacheCount == 6 && store.ThumbnailLoadsInFlight == 0));
        app.Pump(2);
        Assert.NotNull(app.FindById("icon-0"));
        Assert.True(store.ThumbnailCacheBytes > 0);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        store.SetViewMode(ViewMode.Photos);
        app.Pump(4);
        Assert.NotNull(app.FindById("photo-0"));
        Assert.Equal(6, store.ThumbnailCacheCount);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        store.SetViewMode(ViewMode.Details);
        app.Pump(2);
        Assert.Equal(0, store.ThumbnailCacheCount);
        Assert.Equal(0, store.ThumbnailCacheBytes);
        Assert.Equal(0, store.PendingThumbnailCount);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
