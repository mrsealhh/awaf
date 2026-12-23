using System.Diagnostics;
using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class ListingCacheTests
{
    static DirectoryListing MakeListing(string path, int count = 2, int nameLength = 8)
    {
        var entries = new List<FileEntry>(count);
        for (int i = 0; i < count; i++)
        {
            string name = new string((char)('a' + (i % 26)), nameLength) + i + ".txt";
            string full = Path.Combine(path, name);
            entries.Add(new FileEntry(full, name, ".txt", false, false, false, false, 10 + i,
                new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Local),
                new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Local), FileKind.Text));
        }
        return new DirectoryListing(path, entries, entries, 0, TimeSpan.FromMilliseconds(1), null);
    }

    static string TestDir(string name) => Path.Combine(Path.GetTempPath(), "awaf-listing-cache-unit", name);

    static AwafStore NewStore() => new(persist: false, restoreSession: false, autoLoad: false);

    static async Task<bool> WaitAsync(Func<bool> condition, int timeoutMs = 6000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs) await Task.Delay(15);
        return condition();
    }

    // ---- Cache unit tests -------------------------------------------------------------------------------

    [Fact]
    public void Cache_FreshHit_ReusesListingAndNormalizesKey()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var cache = new ListingCache(clock: () => now);
        string dir = TestDir("Folder");
        DirectoryListing listing = MakeListing(dir);
        cache.Put(dir, listing, showHidden: false, loadedAt: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Local));

        Assert.Equal(1, cache.Count);
        Assert.True(cache.EstimatedBytes > 0);
        Assert.Equal(ListingCache.EstimateBytes(listing), cache.EstimatedBytes);

        var lookup = cache.Lookup(dir.ToUpperInvariant() + Path.DirectorySeparatorChar, showHidden: false);
        Assert.True(lookup.Fresh);
        Assert.Same(listing, lookup.Entry!.Listing);
        Assert.Equal(1, cache.FreshHits);
        Assert.Equal(0, cache.Misses);
        Assert.Equal(0, cache.StaleHits);

        // Hidden-file mode mismatch is not reusable and drops the incompatible entry.
        var mismatch = cache.Lookup(dir, showHidden: true);
        Assert.False(mismatch.Found);
        Assert.Equal(0, cache.Count);
        Assert.Equal(1, cache.Misses);
    }

    [Fact]
    public void Cache_TtlExpiresToStale_ThenMissAfterMaxStaleAge()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var cache = new ListingCache(ttl: TimeSpan.FromSeconds(30), maxStaleAge: TimeSpan.FromMinutes(5), clock: () => now);
        string dir = TestDir("Ttl");
        cache.Put(dir, MakeListing(dir), false, DateTime.Now);

        now = now.AddSeconds(30);
        Assert.True(cache.Lookup(dir, false).Fresh);

        now = now.AddSeconds(1);
        var stale = cache.Lookup(dir, false);
        Assert.True(stale.Stale);
        Assert.NotNull(stale.Entry);
        Assert.Equal(1, cache.StaleHits);
        Assert.Equal(1, cache.Count);

        now = now.AddMinutes(5);
        var expired = cache.Lookup(dir, false);
        Assert.False(expired.Found);
        Assert.Equal(0, cache.Count);
        Assert.True(cache.Misses >= 1);
    }

    [Fact]
    public void Cache_MarkDirty_ReturnsStaleUntilReput()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var cache = new ListingCache(clock: () => now);
        string dir = TestDir("Dirty");
        DirectoryListing listing = MakeListing(dir, 3);
        cache.Put(dir, listing, false, DateTime.Now);

        Assert.True(cache.MarkDirty(dir));
        var lookup = cache.Lookup(dir, false);
        Assert.True(lookup.Stale);
        Assert.True(lookup.Entry!.Dirty);

        DirectoryListing freshListing = MakeListing(dir, 4);
        cache.Put(dir, freshListing, false, DateTime.Now);
        var after = cache.Lookup(dir, false);
        Assert.True(after.Fresh);
        Assert.False(after.Entry!.Dirty);
        Assert.Same(freshListing, after.Entry.Listing);
    }

    [Fact]
    public void Cache_EvictsLeastRecentlyUsed_WhenEntryLimitExceeded()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var cache = new ListingCache(maxEntries: 2, clock: () => now);
        string a = TestDir("A"), b = TestDir("B"), c = TestDir("C");
        cache.Put(a, MakeListing(a), false, DateTime.Now);
        cache.Put(b, MakeListing(b), false, DateTime.Now);
        Assert.True(cache.Lookup(a, false).Fresh); // A becomes most recently used; B is LRU.
        cache.Put(c, MakeListing(c), false, DateTime.Now);

        Assert.Equal(2, cache.Count);
        Assert.False(cache.Lookup(b, false).Found);
        Assert.True(cache.Lookup(a, false).Fresh);
        Assert.True(cache.Lookup(c, false).Fresh);
        Assert.Equal(1, cache.Evictions);
    }

    [Fact]
    public void Cache_RespectsByteCap_AndSkipsOversizedListings()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        string a = TestDir("BytesA"), b = TestDir("BytesB"), c = TestDir("BytesC");
        DirectoryListing la = MakeListing(a, count: 60, nameLength: 48);
        DirectoryListing lb = MakeListing(b, count: 60, nameLength: 48);
        DirectoryListing lc = MakeListing(c, count: 60, nameLength: 48);
        long size = ListingCache.EstimateBytes(la);
        Assert.True(size > 10_000);

        var cache = new ListingCache(maxEntries: 16, maxBytes: size * 2 + 16, clock: () => now);
        cache.Put(a, la, false, DateTime.Now);
        cache.Put(b, lb, false, DateTime.Now);
        Assert.Equal(2, cache.Count);
        cache.Put(c, lc, false, DateTime.Now);
        Assert.True(cache.EstimatedBytes <= cache.MaxBytes);
        Assert.Equal(2, cache.Count);
        Assert.False(cache.Lookup(a, false).Found);
        Assert.True(cache.Lookup(b, false).Fresh);
        Assert.True(cache.Lookup(c, false).Fresh);

        var tiny = new ListingCache(maxEntries: 4, maxBytes: 64, clock: () => now);
        tiny.Put(a, MakeListing(a, 5), false, DateTime.Now);
        Assert.Equal(0, tiny.Count);
        Assert.Equal(0, tiny.EstimatedBytes);
    }

    [Fact]
    public void Cache_InvalidateSubtree_RemovesFolderAndDescendantsOnly()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var cache = new ListingCache(clock: () => now);
        string root = TestDir("Tree");
        string child = Path.Combine(root, "child");
        string grand = Path.Combine(child, "grand");
        string other = TestDir("Other");
        foreach (string dir in new[] { root, child, grand, other })
            cache.Put(dir, MakeListing(dir), false, DateTime.Now);

        int removed = cache.InvalidateSubtree(root);
        Assert.Equal(3, removed);
        Assert.Equal(1, cache.Count);
        Assert.False(cache.Lookup(root, false).Found);
        Assert.False(cache.Lookup(child, false).Found);
        Assert.True(cache.Lookup(other, false).Fresh);

        Assert.True(cache.Invalidate(other));
        Assert.False(cache.Invalidate(other));
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.EstimatedBytes);
    }

    // ---- Store integration tests ------------------------------------------------------------------------

    [Fact]
    public async Task Store_BackForwardAndTabSwitch_ReuseCachedListingWithoutLoadingOrDiskEnumeration()
    {
        using var ws = new TempWorkspace("listing-cache-nav");
        string a = ws.Dir("A");
        string b = ws.Dir("B");
        ws.Write("A/a.txt", "a");
        ws.Write("A/b.txt", "b");
        ws.Write("B/c.txt", "c");
        using var store = NewStore();

        Assert.True(await store.NavigateAsync(a));
        Assert.True(await store.NavigateAsync(b));
        Assert.Equal(2, store.ListingCacheCount);
        store.ListingCache.ResetStatistics();

        // Remove a file behind the store's back (no watcher in a headless store): a fresh cache hit must still
        // show the cached rows instead of enumerating the folder again.
        File.Delete(ws.PathOf("A/a.txt"));
        await store.GoBackAsync();
        Assert.Equal(a, store.Listing.Peek().Path);
        Assert.False(store.Listing.Peek().Loading);
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "a.txt");
        Assert.Equal(1, store.ListingCache.FreshHits);
        Assert.Equal(0, store.ListingCache.Misses);

        await store.GoForwardAsync();
        Assert.Equal(b, store.Listing.Peek().Path);
        Assert.False(store.Listing.Peek().Loading);
        Assert.Equal(2, store.ListingCache.FreshHits);
        Assert.Equal(0, store.ListingCache.Misses);

        // Tab switch to an already visited folder completes synchronously from the cache (no Loading frame).
        Task newTab = store.NewTabAsync(a);
        Assert.True(newTab.IsCompleted);
        Assert.Equal(a, store.Listing.Peek().Path);
        Assert.False(store.Listing.Peek().Loading);
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "a.txt");
        Task switchTab = store.SwitchTabAsync(0);
        Assert.True(switchTab.IsCompleted);
        Assert.Equal(b, store.Listing.Peek().Path);
        Assert.False(store.Listing.Peek().Loading);
        Assert.Equal(4, store.ListingCache.FreshHits);
        Assert.Equal(0, store.ListingCache.Misses);
    }

    [Fact]
    public async Task Store_Refresh_InvalidatesCacheAndReloadsFromDisk()
    {
        using var ws = new TempWorkspace("listing-cache-refresh");
        string a = ws.Dir("A");
        ws.Write("A/old.txt", "old");
        using var store = NewStore();

        Assert.True(await store.NavigateAsync(a));
        Assert.Equal(1, store.ListingCacheCount);
        Assert.DoesNotContain(store.Listing.Peek().Entries, e => e.Name == "new.txt");

        ws.Write("A/new.txt", "new");
        await store.RefreshAsync();
        Assert.True(await WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Entries.Any(e => e.Name == "new.txt")));
        Assert.Equal(a, store.Listing.Peek().Path);

        var lookup = store.ListingCache.Lookup(a, false);
        Assert.True(lookup.Fresh);
        Assert.Contains(lookup.Entry!.Listing.Entries, e => e.Name == "new.txt");
    }

    [Fact]
    public async Task Store_Mutation_InvalidatesAffectedCachedFolder()
    {
        using var ws = new TempWorkspace("listing-cache-mutation");
        string a = ws.Dir("A");
        string b = ws.Dir("B");
        ws.Write("A/src.txt", "payload");
        using var store = NewStore();

        Assert.True(await store.NavigateAsync(a));
        Assert.True(store.SelectPath(ws.PathOf("A/src.txt")));
        store.CopySelection(false);
        await store.NewTabAsync(b);
        Assert.Equal(b, store.Listing.Peek().Path);
        await store.SwitchTabAsync(0);
        Assert.Equal(a, store.Listing.Peek().Path);
        Assert.True(store.ListingCache.Lookup(b, false).Fresh);

        // Paste into the inactive tab's folder: its cached listing must be invalidated.
        await store.PasteIntoFolderAsync(b);
        Assert.True(File.Exists(ws.PathOf("B/src.txt")));
        Assert.False(store.ListingCache.Lookup(b, false).Found);

        await store.SwitchTabAsync(1);
        Assert.True(await WaitAsync(() => !store.Listing.Peek().Loading &&
            string.Equals(store.Listing.Peek().Path, b, StringComparison.OrdinalIgnoreCase) &&
            store.Listing.Peek().Entries.Any(e => e.Name == "src.txt")));
    }

    [Fact]
    public async Task Store_WatcherDirty_ShowsCachedListingThenRevalidatesSilently()
    {
        using var ws = new TempWorkspace("listing-cache-watch-dirty");
        string a = ws.Dir("A");
        string b = ws.Dir("B");
        ws.Write("A/old.txt", "old");
        ws.Write("B/b.txt", "b");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        try
        {
            Assert.True(app.Navigate(a));
            Assert.True(app.Navigate(b));
            Assert.Equal(b, store.Listing.Peek().Path);

            ws.Write("A/new.txt", "new");
            store.MarkListingCacheDirty(a); // simulate a watcher event on the inactive cached folder
            store.ListingCache.ResetStatistics();

            Task nav = store.NavigateAsync(a);
            // Cached rows are applied synchronously with no Loading flicker while the stale entry revalidates.
            Assert.True(nav.IsCompleted);
            Assert.False(store.Listing.Peek().Loading);
            Assert.Equal(a, store.Listing.Peek().Path);
            Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "old.txt");
            Assert.DoesNotContain(store.Listing.Peek().Entries, e => e.Name == "new.txt");
            await nav;
            Assert.Equal(1, store.ListingCache.StaleHits);

            Assert.True(app.WaitUntil(() => store.Listing.Peek().Entries.Any(e => e.Name == "new.txt") && !store.Listing.Peek().Loading));
            Assert.True(store.ListingCache.Lookup(a, false).Fresh);
            Assert.Equal(0, app.ErrorCount);
        }
        finally
        {
            store.Dispose();
        }
    }

    [Fact]
    public async Task Store_FileWatcherEvent_RefreshesAndUpdatesCache()
    {
        using var ws = new TempWorkspace("listing-cache-watch-live");
        string a = ws.Dir("A");
        ws.Write("A/one.txt", "1");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        try
        {
            Assert.True(app.Navigate(a));
            Assert.True(store.HasActiveWatcher);
            ws.Write("A/live.txt", "live");
            Assert.True(app.WaitUntil(() => store.Listing.Peek().Entries.Any(e => e.Name == "live.txt") && !store.Listing.Peek().Loading, 8000));
            var lookup = store.ListingCache.Lookup(a, false);
            Assert.True(lookup.Found);
            Assert.True(lookup.Fresh);
            Assert.Contains(lookup.Entry!.Listing.Entries, e => e.Name == "live.txt");
            Assert.Equal(0, app.ErrorCount);
        }
        finally
        {
            store.Dispose();
        }
    }

    [Fact]
    public async Task Store_VirtualViews_AreNotCached()
    {
        using var ws = new TempWorkspace("listing-cache-virtual");
        string a = ws.Dir("A");
        ws.Write("A/one.txt", "1");
        string archiveSource = ws.Dir("ArchiveSource");
        ws.Write("ArchiveSource/inner.txt", "inner");
        string zip = ws.PathOf("bundle.zip");
        var created = await ArchiveService.CreateArchiveAsync([archiveSource], zip, ArchiveFormat.Zip);
        Assert.True(created.Succeeded);

        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false, recycleBinRootOverride: ws.Dir("recycle"));
        await store.NavigateAsync(Locations.Home);
        Assert.Equal(0, store.ListingCacheCount);

        await store.NavigateAsync(Locations.LibraryLocation("documents"));
        Assert.Equal(0, store.ListingCacheCount);

        await store.NavigateAsync(Locations.Recycle);
        Assert.Equal(0, store.ListingCacheCount);

        await store.NavigateAsync(Locations.ArchiveLocation(zip));
        Assert.Equal(0, store.ListingCacheCount);

        // Real folders still populate the cache; returning to Home never adds a virtual entry.
        Assert.True(await store.NavigateAsync(a));
        Assert.Equal(1, store.ListingCacheCount);
        await store.NavigateAsync(Locations.Home);
        Assert.Equal(1, store.ListingCacheCount);
    }

    [Fact]
    public async Task Store_TrimMemoryAndDispose_ClearListingCache()
    {
        using var ws = new TempWorkspace("listing-cache-trim");
        string a = ws.Dir("A");
        string b = ws.Dir("B");
        ws.Write("A/a.txt", "a");
        ws.Write("B/b.txt", "b");
        var store = NewStore();
        try
        {
            Assert.True(await store.NavigateAsync(a));
            Assert.Equal(1, store.ListingCacheCount);
            Assert.True(store.ListingCacheEstimatedBytes > 0);

            store.TrimMemory();
            Assert.Equal(0, store.ListingCacheCount);
            Assert.Equal(0, store.ListingCacheEstimatedBytes);
            // The visible listing itself is not cleared by trimming cached listings.
            Assert.Equal(a, store.Listing.Peek().Path);
            Assert.Single(store.Listing.Peek().Entries);

            Assert.True(await store.NavigateAsync(b));
            Assert.Equal(1, store.ListingCacheCount);
            store.Dispose();
            Assert.Equal(0, store.ListingCacheCount);
            Assert.Equal(0, store.ListingCacheEstimatedBytes);
        }
        finally
        {
            store.Dispose();
        }
    }

    [Fact]
    public async Task Store_CachedSelectionAndPreview_MatchFolderAndSelectPath()
    {
        using var ws = new TempWorkspace("listing-cache-selection");
        string a = ws.Dir("A");
        string b = ws.Dir("B");
        ws.Write("A/a.txt", "alpha");
        ws.Write("A/b.txt", "beta");
        ws.Write("B/c.txt", "gamma");
        string bFile = ws.PathOf("A/b.txt");
        string aFile = ws.PathOf("A/a.txt");
        using var store = NewStore();

        Assert.True(await store.NavigateAsync(a));
        Assert.True(await store.NavigateAsync(b));
        Assert.True(await store.NavigateAsync(a, selectPath: bFile));
        Assert.Equal(bFile, store.SelectedEntries().Single().Path);
        Assert.True(await WaitAsync(() => !store.Preview.Peek().Loading && store.Preview.Peek().Path == bFile));

        await store.GoBackAsync();
        Assert.Equal(b, store.Listing.Peek().Path);
        await store.GoForwardAsync();
        Assert.Equal(a, store.Listing.Peek().Path);
        Assert.False(store.Listing.Peek().Loading);
        // A fresh cached hit without selectPath selects the first row and refreshes the preview accordingly.
        Assert.Equal(aFile, store.SelectedEntries().Single().Path);
        Assert.True(await WaitAsync(() => !store.Preview.Peek().Loading && store.Preview.Peek().Path == aFile));
    }

    [Fact]
    public async Task Store_ConcurrentNavigations_KeepLatestGeneration()
    {
        using var ws = new TempWorkspace("listing-cache-race");
        string a = ws.Dir("A");
        string b = ws.Dir("B");
        string c = ws.Dir("C");
        ws.Write("A/a.txt", "a");
        ws.Write("B/b.txt", "b");
        ws.Write("C/c.txt", "c");
        using var store = NewStore();

        Assert.True(await store.NavigateAsync(a));
        Assert.True(await store.NavigateAsync(b));

        // Start a slow uncached load, then immediately navigate back to a cached folder; the older generation
        // must not overwrite the newer cached listing.
        Task<bool> slow = store.NavigateAsync(c, addToHistory: false);
        Task<bool> latest = store.NavigateAsync(a, addToHistory: false);
        await Task.WhenAll(slow, latest);
        Assert.Equal(a, store.Listing.Peek().Path);
        Assert.False(store.Listing.Peek().Loading);
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "a.txt");

        // Three synchronous cached navigations settle on the last destination.
        await Task.WhenAll(
            store.NavigateAsync(b, addToHistory: false),
            store.NavigateAsync(c, addToHistory: false),
            store.NavigateAsync(a, addToHistory: false));
        Assert.Equal(a, store.Listing.Peek().Path);
        Assert.False(store.Listing.Peek().Loading);
    }
}
