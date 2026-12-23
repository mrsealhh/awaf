using System.Diagnostics;
using Awaf.App;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class MemoryFootprintTests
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

    static async Task<bool> WaitUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
            await Task.Delay(5);
        return condition();
    }

    static FileEntry ImageEntry(string path, long? size = null)
    {
        long actual = size ?? TinyPng.Length;
        return new FileEntry(path, Path.GetFileName(path), ".png", false, false, false, false,
            actual, DateTime.Now, DateTime.Now, FileKind.Image);
    }

    static PreviewData PreviewDataFor(int i) => new(
        $@"C:\virtual\memory-preview{i}.png", $"memory-preview{i}.png", PreviewKind.Image, FileKind.Image,
        TinyPng.Length, DateTime.Now, DateTime.Now, ImageBytes: TinyPng, PixelWidth: 8, PixelHeight: 8);

    // ---- Settings / library normalization ---------------------------------------------------------------

    [Fact]
    public void Settings_Normalize_IsIdempotentForLibrariesAndSources()
    {
        var settings = new AwafSettings();
        settings.Normalize();
        int libraries = settings.Libraries.Count;
        int documentsDirs = settings.Libraries.Single(l => l.Id == "documents").Directories.Count;
        settings.Normalize();
        Assert.Equal(libraries, settings.Libraries.Count);
        Assert.Equal(documentsDirs, settings.Libraries.Single(l => l.Id == "documents").Directories.Count);
        Assert.Equal(LibraryCatalog.Ids, settings.Libraries.Select(l => l.Id).ToArray());
    }

    [Fact]
    public void LibraryCatalog_NormalizeDirectories_DedupesCaseInsensitivelyAndCaps()
    {
        using var ws = new TempWorkspace("mem-dirs");
        var input = new List<string?> { ws.Dir("One"), ws.Dir("One") + "\\", ws.Dir("Two") };
        for (int i = 0; i < 20; i++) input.Add(ws.Dir("Extra" + i));
        var normalized = LibraryCatalog.NormalizeDirectories(input);
        Assert.Equal(LibraryCatalog.MaxSourcesPerLibrary, normalized.Count);
        Assert.Equal(normalized.Count, normalized.Select(d => d.ToLowerInvariant()).Distinct().Count());
    }

    // ---- Filename index / service cache -----------------------------------------------------------------

    [Fact]
    public void FilenameIndex_EstimatedMemoryBytes_IncludesEntriesAndNormalizedCache()
    {
        static IndexEntry Entry(int i) => new(
            $"file-{i:D5}.txt", "folder", ".txt", false, false, false, false, false,
            100, DateTime.UtcNow.Ticks, DateTime.UtcNow.Ticks, FileKind.Text);
        var small = FilenameIndex.FromEntries("small", Enumerable.Range(0, 20).Select(Entry).ToArray());
        var large = FilenameIndex.FromEntries("large", Enumerable.Range(0, 2000).Select(Entry).ToArray());
        Assert.True(small.EstimatedMemoryBytes >= small.SearchCacheBytes);
        Assert.True(large.EstimatedMemoryBytes > small.EstimatedMemoryBytes * 50);
        Assert.True(FilenameIndex.FromEntries("empty", []).EstimatedMemoryBytes > 0);
    }

    [Fact]
    public void FileIndexService_Cache_StartsEmpty_TracksEstimatedBytes_AndClears()
    {
        using var ws = new TempWorkspace("mem-index-basic");
        string root = ws.Dir("data");
        ws.Write("data/note.txt", "hello");
        string indexDir = ws.Dir("index");
        try
        {
            FileIndexService.ResetCacheLimitsForTests();
            Assert.Equal(0, FileIndexService.CachedIndexCount);
            Assert.Equal(0, FileIndexService.CachedIndexBytes);

            var outcome = FileIndexService.SearchUsingIndex(root, "note", indexDirectory: indexDir);
            Assert.True(outcome.FromIndex);
            Assert.Single(outcome.Hits);
            Assert.Equal(1, FileIndexService.CachedIndexCount);
            var loaded = FilenameIndex.TryLoad(root, indexDir, out _);
            Assert.NotNull(loaded);
            Assert.Equal(loaded!.EstimatedMemoryBytes, FileIndexService.CachedIndexBytes);

            FileIndexService.ClearIndexCache();
            Assert.Equal(0, FileIndexService.CachedIndexCount);
            Assert.Equal(0, FileIndexService.CachedIndexBytes);
        }
        finally
        {
            FileIndexService.ResetCacheLimitsForTests();
        }
    }

    [Fact]
    public void FileIndexService_Cache_RespectsByteBudgetAndSkipsOversizedIndexes()
    {
        using var ws = new TempWorkspace("mem-index-bytes");
        string a = ws.Dir("a"), b = ws.Dir("b"), c = ws.Dir("c");
        ws.Write("a/note.txt", "a");
        ws.Write("b/note.txt", "b");
        ws.Write("c/note.txt", "c");
        string indexDir = ws.Dir("index");
        try
        {
            FileIndexService.ResetCacheLimitsForTests();
            FileIndexService.SearchUsingIndex(a, "note", indexDirectory: indexDir);
            long one = FileIndexService.CachedIndexBytes;
            Assert.True(one > 0);

            long budget = (long)(one * 1.4);
            FileIndexService.ConfigureCacheLimitsForTests(maxIndexes: 8, maxBytes: budget);
            FileIndexService.ClearIndexCache();
            Assert.True(FileIndexService.SearchUsingIndex(a, "note", indexDirectory: indexDir).FromIndex);
            Assert.True(FileIndexService.SearchUsingIndex(b, "note", indexDirectory: indexDir).FromIndex);
            Assert.Equal(1, FileIndexService.CachedIndexCount);
            Assert.True(FileIndexService.CachedIndexBytes <= budget);

            // An index larger than the whole budget still answers but is never retained.
            FileIndexService.ConfigureCacheLimitsForTests(maxIndexes: 8, maxBytes: 1);
            FileIndexService.ClearIndexCache();
            var oversized = FileIndexService.SearchUsingIndex(c, "note", indexDirectory: indexDir);
            Assert.True(oversized.FromIndex);
            Assert.Single(oversized.Hits);
            Assert.Equal(0, FileIndexService.CachedIndexCount);
            Assert.Equal(0, FileIndexService.CachedIndexBytes);
        }
        finally
        {
            FileIndexService.ResetCacheLimitsForTests();
        }
    }

    [Fact]
    public void FileIndexService_Cache_RespectsEntryLimit()
    {
        using var ws = new TempWorkspace("mem-index-entries");
        string indexDir = ws.Dir("index");
        string[] roots = Enumerable.Range(0, 4).Select(i =>
        {
            string root = ws.Dir("r" + i);
            ws.Write($"r{i}/note.txt", "x");
            return root;
        }).ToArray();
        try
        {
            FileIndexService.ResetCacheLimitsForTests();
            FileIndexService.ConfigureCacheLimitsForTests(maxIndexes: 2, maxBytes: FileIndexService.DefaultMaxCachedIndexBytes);
            FileIndexService.ClearIndexCache();
            foreach (string root in roots)
                Assert.True(FileIndexService.SearchUsingIndex(root, "note", indexDirectory: indexDir).FromIndex);
            Assert.Equal(2, FileIndexService.CachedIndexCount);
            Assert.True(FileIndexService.CachedIndexBytes <= FileIndexService.DefaultMaxCachedIndexBytes);
        }
        finally
        {
            FileIndexService.ResetCacheLimitsForTests();
        }
    }

    [Fact]
    public void FileIndexService_TrimIndexCache_ReleasesSnapshots()
    {
        using var ws = new TempWorkspace("mem-index-trim");
        string a = ws.Dir("a"), b = ws.Dir("b");
        ws.Write("a/note.txt", "a");
        ws.Write("b/note.txt", "b");
        string indexDir = ws.Dir("index");
        try
        {
            FileIndexService.ResetCacheLimitsForTests();
            FileIndexService.SearchUsingIndex(a, "note", indexDirectory: indexDir);
            FileIndexService.SearchUsingIndex(b, "note", indexDirectory: indexDir);
            Assert.Equal(2, FileIndexService.CachedIndexCount);

            FileIndexService.TrimIndexCache(0);
            Assert.Equal(0, FileIndexService.CachedIndexCount);
            Assert.Equal(0, FileIndexService.CachedIndexBytes);

            Assert.True(FileIndexService.SearchUsingIndex(a, "note", indexDirectory: indexDir).FromIndex);
            Assert.Equal(1, FileIndexService.CachedIndexCount);
        }
        finally
        {
            FileIndexService.ResetCacheLimitsForTests();
        }
    }

    [Fact]
    public async Task FileIndexService_ConcurrentSearchesKeepCacheBoundedAndResultsDeterministic()
    {
        using var ws = new TempWorkspace("mem-index-concurrent");
        string indexDir = ws.Dir("index");
        string[] roots = Enumerable.Range(0, 6).Select(i =>
        {
            string root = ws.Dir("r" + i);
            ws.Write($"r{i}/note.txt", "x");
            return root;
        }).ToArray();
        try
        {
            FileIndexService.ResetCacheLimitsForTests();
            FileIndexService.ConfigureCacheLimitsForTests(maxIndexes: 2, maxBytes: FileIndexService.DefaultMaxCachedIndexBytes);
            FileIndexService.ClearIndexCache();
            int failures = 0;
            Parallel.For(0, 24, i =>
            {
                var outcome = FileIndexService.SearchUsingIndex(roots[i % roots.Length], "note", indexDirectory: indexDir);
                if (!outcome.FromIndex || outcome.Hits.Count != 1) Interlocked.Increment(ref failures);
            });
            Assert.Equal(0, failures);
            Assert.InRange(FileIndexService.CachedIndexCount, 1, 2);
            Assert.True(FileIndexService.CachedIndexBytes <= FileIndexService.DefaultMaxCachedIndexBytes);

            var before = FileIndexService.SearchUsingIndex(roots[0], "note", indexDirectory: indexDir);
            var after = FileIndexService.SearchUsingIndex(roots[0], "note", indexDirectory: indexDir);
            Assert.True(before.FromIndex && after.FromIndex);
            Assert.Equal(before.Hits.Select(h => h.Entry.Path), after.Hits.Select(h => h.Entry.Path));
            await Task.CompletedTask;
        }
        finally
        {
            FileIndexService.ResetCacheLimitsForTests();
        }
    }

    // ---- Shell places cache -----------------------------------------------------------------------------

    [Fact]
    public void ShellPlaces_QuickPlacesAndDrivesCache_ReturnSnapshotsAndInvalidate()
    {
        ShellPlaces.InvalidateWindowsQuickAccessCache();
        ShellPlaces.InvalidateDrivesCache();

        var quick1 = ShellPlaces.GetQuickPlaces();
        var quick2 = ShellPlaces.GetQuickPlaces();
        Assert.Same(quick1, quick2);
        Assert.NotEmpty(quick1);
        string[] paths = quick1.Select(p => p.Path).ToArray();
        ShellPlaces.InvalidateQuickPlacesCache();
        var quick3 = ShellPlaces.GetQuickPlaces();
        Assert.NotSame(quick1, quick3);
        Assert.Equal(paths, quick3.Select(p => p.Path).ToArray());

        var drives1 = ShellPlaces.GetDrives();
        var drives2 = ShellPlaces.GetDrives();
        Assert.Same(drives1, drives2);
        string[] roots = drives1.Select(d => d.RootPath).ToArray();
        ShellPlaces.InvalidateDrivesCache();
        var drives3 = ShellPlaces.GetDrives();
        Assert.NotSame(drives1, drives3);
        Assert.Equal(roots, drives3.Select(d => d.RootPath).ToArray());
    }

    [Fact]
    public void ShellPlaces_ConcurrentQuickPlacesAccess_UsesSingleThreadSafeSnapshot()
    {
        ShellPlaces.InvalidateQuickPlacesCache();
        var snapshots = new IReadOnlyList<QuickPlace>[16];
        Parallel.For(0, snapshots.Length, i => snapshots[i] = ShellPlaces.GetQuickPlaces());
        Assert.All(snapshots, s => Assert.Same(snapshots[0], s));
        Assert.All(snapshots[0], p => Assert.True(Path.IsPathFullyQualified(p.Path)));
    }

    // ---- Store thumbnail/preview memory ----------------------------------------------------------------

    [Fact]
    public void Store_HomeStartup_LeavesThumbnailWatcherAndPreviewStateIdle()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: true);
        using var app = HeadlessApp.Start(store);
        app.Pump(3);
        Assert.True(store.IsHome);
        Assert.False(store.HasActiveWatcher);
        Assert.False(store.Watching.Peek());
        Assert.False(store.HasActiveLibraryWatchers);
        Assert.False(store.ThumbnailCancellationAllocated);
        Assert.Equal(0, store.ThumbnailCacheCount);
        Assert.Equal(0, store.PendingThumbnailCount);
        Assert.Equal(0, store.PreviewImageCacheCount);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Store_ThumbnailBudgets_AreIntentionallyLowered()
    {
        Assert.Equal(MemoryBudget.SolidThumbnailCacheMaxBytes, AwafStore.MaxThumbnailCacheBytes);
        Assert.Equal(MemoryBudget.SolidThumbnailCacheMaxEntries, AwafStore.MaxThumbnailCacheEntries);
        Assert.Equal(MemoryBudget.SolidPendingThumbnailMaxBytes, AwafStore.MaxPendingThumbnailBytes);
        Assert.Equal(MemoryBudget.SolidPendingThumbnailMaxEntries, AwafStore.MaxPendingThumbnailEntries);
        Assert.Equal(MemoryBudget.SolidPreviewImageMaxBytes, AwafStore.MaxPreviewImageBytes);
        Assert.Equal(MemoryBudget.SolidPreviewImageMaxEntries, AwafStore.MaxPreviewImageEntries);

        Assert.True(AwafStore.MaxThumbnailCacheBytes < 24L * 1024 * 1024);
        Assert.True(AwafStore.MaxThumbnailCacheEntries < 64);
        Assert.True(AwafStore.MaxPendingThumbnailBytes < 8L * 1024 * 1024);
        Assert.True(AwafStore.MaxPendingThumbnailEntries < 32);
        Assert.True(AwafStore.MaxPreviewImageBytes < 16L * 1024 * 1024);
        Assert.True(AwafStore.MaxPreviewImageEntries < 8);
        Assert.True(MemoryBudget.StyledThumbnailCacheMaxBytes < 24L * 1024 * 1024);
        Assert.True(MemoryBudget.StyledThumbnailCacheMaxEntries < 64);
        Assert.True(MemoryBudget.StyledPendingThumbnailMaxBytes < 8L * 1024 * 1024);
        Assert.True(MemoryBudget.StyledPendingThumbnailMaxEntries < 32);
        Assert.True(MemoryBudget.StyledPreviewImageMaxBytes < 16L * 1024 * 1024);
        Assert.True(MemoryBudget.StyledPreviewImageMaxEntries < 8);
    }

    [Fact]
    public async Task Store_ThumbnailCancellation_IsLazyAndReleasedOnClear()
    {
        using var ws = new TempWorkspace("mem-thumb-lazy");
        using var store = NewStore();
        store.SetViewMode(ViewMode.Icons);
        Assert.False(store.ThumbnailCancellationAllocated);
        store.ClearThumbnails();
        Assert.False(store.ThumbnailCancellationAllocated);

        string path = ws.WriteBytes("lazy.png", TinyPng);
        store.ThumbnailFileReader = _ => TinyPng;
        var entry = ImageEntry(path);
        Assert.Null(store.ThumbnailFor(entry));
        bool loaded = await WaitUntil(() =>
        {
            store.ThumbnailFor(entry);
            return store.ThumbnailCacheCount == 1 && store.ThumbnailLoadsInFlight == 0;
        });
        Assert.True(loaded, $"cache={store.ThumbnailCacheCount} pending={store.PendingThumbnailCount} failed={store.ThumbnailFailureCount} inflight={store.ThumbnailLoadsInFlight}");
        Assert.True(store.ThumbnailCancellationAllocated);

        store.ClearThumbnails();
        Assert.False(store.ThumbnailCancellationAllocated);
        Assert.Equal(0, store.ThumbnailCacheCount);
        Assert.Equal(0, store.PendingThumbnailCount);
    }

    [Fact]
    public async Task Store_TrimMemory_ClearsImageCachesWithoutChangingTransientState()
    {
        using var ws = new TempWorkspace("mem-trim");
        using var store = NewStore();
        store.SetViewMode(ViewMode.Icons);
        store.ThumbnailFileReader = _ => TinyPng;
        var entries = Enumerable.Range(0, 3)
            .Select(i => ImageEntry(ws.PathOf($"t{i}.png"), TinyPng.Length))
            .ToArray();
        foreach (var entry in entries) Assert.Null(store.ThumbnailFor(entry));
        bool loaded = await WaitUntil(() =>
        {
            foreach (var entry in entries) store.ThumbnailFor(entry);
            return store.ThumbnailCacheCount == 3 && store.ThumbnailLoadsInFlight == 0;
        });
        Assert.True(loaded, $"cache={store.ThumbnailCacheCount} pending={store.PendingThumbnailCount} failed={store.ThumbnailFailureCount} inflight={store.ThumbnailLoadsInFlight}");
        Assert.NotNull(store.PreviewImage(PreviewDataFor(0)));
        Assert.NotNull(store.PreviewImage(PreviewDataFor(1)));
        int generation = store.ThumbnailGeneration;

        store.TrimMemory();
        Assert.Equal(0, store.ThumbnailCacheCount);
        Assert.Equal(0, store.ThumbnailCacheBytes);
        Assert.Equal(0, store.PendingThumbnailCount);
        Assert.Equal(0, store.PendingThumbnailBytes);
        Assert.Equal(0, store.PreviewImageCacheCount);
        Assert.Equal(0, store.PreviewImageCacheBytes);
        Assert.Equal(generation, store.ThumbnailGeneration);
        Assert.Equal(ViewMode.Icons, store.ViewMode.Peek());

        store.TrimMemory();
        store.Dispose();
        store.TrimMemory();
        Assert.Equal(0, store.ThumbnailCacheCount);
    }

    [Fact]
    public async Task Store_TrimMemory_DuringInFlightThumbnailLoad_IsSafe()
    {
        using var ws = new TempWorkspace("mem-trim-inflight");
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
        var entry = ImageEntry(ws.PathOf("inflight.png"), TinyPng.Length);
        Assert.Null(store.ThumbnailFor(entry));
        Assert.True(started.Wait(2000));
        Assert.True(await WaitUntil(() => store.ThumbnailLoadsInFlight == 1));

        store.TrimMemory();
        Assert.Equal(0, store.ThumbnailCacheCount);
        Assert.Equal(0, store.PendingThumbnailCount);
        Assert.Equal(1, store.ThumbnailLoadsInFlight);

        release.Set();
        Assert.True(await WaitUntil(() => store.ThumbnailLoadsInFlight == 0 && store.PendingThumbnailCount == 1));
        Assert.True(await WaitUntil(() => store.ThumbnailFor(entry) is not null));
        Assert.Equal(1, store.ThumbnailCacheCount);
    }

    [Fact]
    public void Store_TrimMemory_WithSearchIndex_TrimsProcessIndexCache()
    {
        using var ws = new TempWorkspace("mem-trim-index");
        string root = ws.Dir("data");
        ws.Write("data/note.txt", "x");
        string indexDir = ws.Dir("index");
        using var store = NewStore();
        try
        {
            FileIndexService.ResetCacheLimitsForTests();
            Assert.True(FileIndexService.SearchUsingIndex(root, "note", indexDirectory: indexDir).FromIndex);
            Assert.Equal(1, FileIndexService.CachedIndexCount);
            store.TrimMemory(trimSearchIndex: true);
            Assert.Equal(0, FileIndexService.CachedIndexCount);
        }
        finally
        {
            FileIndexService.ResetCacheLimitsForTests();
        }
    }

    // ---- Release-after-use / tray idle policy ----------------------------------------------------------

    [Fact]
    public void Store_MemoryReleaseAndTrayIdle_AreSafeHeadlessAndTrackDiagnostics()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        RuntimeMemory.DetachHost();
        RuntimeMemory.ResetCoalesceForTests();
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        try
        {
            Assert.False(store.IsTrayIdle);
            var summary = store.ReleaseMemoryNow();
            Assert.True(summary.Trimmed);
            Assert.Equal(1, store.MemoryReleaseCount);
            Assert.Equal(0, store.ThumbnailCacheCount);
            Assert.Equal(0, store.PreviewImageCacheCount);
            Assert.Equal(0, store.ListingCacheCount);
            Assert.Equal(0, store.ArchiveCacheEntryCount);
            Assert.Equal(0, store.FolderSizeCacheCount);
            Assert.Equal(0, store.OperationJournalSnapshotItemCount);

            store.EnterTrayIdle();
            Assert.True(store.IsTrayIdle);
            store.EnterTrayIdle();
            Assert.Equal(1, store.TrayIdleEnterCount);
            store.LeaveTrayIdle();
            Assert.False(store.IsTrayIdle);
            store.LeaveTrayIdle();
            Assert.Equal(1, store.TrayIdleLeaveCount);
            Assert.False(store.HasActiveWatcher);
            Assert.False(store.HasActiveLibraryWatchers);
        }
        finally
        {
            store.Dispose();
            RuntimeMemory.DetachStore(store);
            RuntimeMemory.ResetCoalesceForTests();
        }
    }

    // ---- Watcher / library cleanup ----------------------------------------------------------------------

    [Fact]
    public void Store_FileWatcher_DisposeStopsCallbacksAndDebounce()
    {
        using var ws = new TempWorkspace("mem-watch");
        string data = ws.Dir("data");
        ws.Write("data/note.txt", "x");
        var store = NewStore();
        using var app = HeadlessApp.Start(store);
        try
        {
            Assert.True(app.Navigate(data));
            Assert.True(store.HasActiveWatcher);
            Assert.True(store.Watching.Peek());

            store.Dispose();
            Assert.False(store.HasActiveWatcher);
            Assert.False(store.Watching.Peek());
            int pending = store.WatchPendingVersion;
            ws.Write("data/after-dispose.txt", "y");
            Thread.Sleep(500);
            Assert.Equal(pending, store.WatchPendingVersion);
            Assert.DoesNotContain(store.Listing.Peek().Entries, e => e.Name == "after-dispose.txt");
            Assert.Equal(0, app.ErrorCount);
        }
        finally
        {
            store.Dispose();
        }
    }

    [Fact]
    public async Task Store_LibraryWatchers_StopOnLeavingAndDispose_AndOriginsAreCleared()
    {
        using var ws = new TempWorkspace("mem-lib-watch");
        string source = ws.Dir("source");
        ws.Write("source/one.txt", "1");
        ws.Write("source/two.txt", "2");
        var store = NewStore();
        using var app = HeadlessApp.Start(store);
        try
        {
            while (store.GetLibrary("documents") is { } lib && lib.Directories.Count > 0)
                Assert.True(store.RemoveLibraryDirectoryAt("documents", 0));
            Assert.True(store.AddLibraryDirectory("documents", source, out string error), error);
            _ = store.OpenLibrary("documents");
            Assert.True(app.WaitUntil(() => store.LibraryListing.Peek() is { Loading: false } && store.ActiveLibraryId == "documents"));
            app.Pump(2);
            Assert.True(store.HasActiveLibraryWatchers);
            Assert.Equal(2, store.LibraryOriginEntryCount);
            Assert.NotEmpty(store.LibraryOriginHint(ws.PathOf("source/one.txt")));

            Assert.True(await store.NavigateAsync(Locations.Home));
            Assert.True(store.IsHome);
            Assert.False(store.HasActiveLibraryWatchers);
            Assert.Equal(0, store.LibraryOriginEntryCount);
            Assert.Null(store.LibraryListing.Peek());
            Assert.Equal("", store.LibraryOriginHint(ws.PathOf("source/one.txt")));

            store.Dispose();
            int pending = store.LibraryWatchPendingVersion;
            ws.Write("source/after-dispose.txt", "3");
            await Task.Delay(550);
            Assert.Equal(pending, store.LibraryWatchPendingVersion);
            Assert.Null(store.LibraryListing.Peek());
            Assert.Equal(0, app.ErrorCount);
        }
        finally
        {
            store.Dispose();
        }
    }
}
