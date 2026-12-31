using System.Diagnostics;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class IndexWorkerSnapshotLifetimeTests
{
    static IndexEntry Entry(string name, string folder = "", long size = 1) => new(
        name, folder, Path.GetExtension(name).ToLowerInvariant(), false,
        false, false, false, false, size, 0, 0, FileKind.Text);

    static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs) await Task.Delay(10);
        Assert.True(condition(), "condition was not met before timeout");
    }

    [Fact]
    public void FilenameIndex_AcquireLeaseKeepsImageAliveUntilLastRelease()
    {
        var owner = FilenameIndex.FromEntries(@"C:\lease", [Entry("a.txt")]);
        var lease = owner.Acquire();
        Assert.Equal("a.txt", lease.Entries[0].Name);
        Assert.True(owner.SharesImageWith(lease));

        owner.Dispose();
        Assert.False(lease.ImageReleasedForTests);
        Assert.Equal("a.txt", lease.Entries[0].Name);

        lease.Dispose();
        Assert.True(lease.ImageReleasedForTests);
        Assert.Throws<ObjectDisposedException>(() => lease.Acquire());
        Assert.Throws<ObjectDisposedException>(() => lease.Touch(DateTime.UtcNow));
    }

    [Fact]
    public async Task Engine_RefreshReleasesReplacedMappedSnapshotDeterministically()
    {
        using var ws = new TempWorkspace("lifetime-refresh");
        ws.Write("data/keep.txt", "keep");
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        using (var persisted = FilenameIndex.Build(root))
            persisted.Save(indexDir);

        using var engine = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            EnableWatchers = false,
            EnableUsn = false,
            IdleTrim = TimeSpan.Zero,
        });

        var warm = await engine.RefreshAsync(root, full: false);
        Assert.True(warm.Index.Loaded);
        FilenameIndex? old = engine.GetRootSnapshotForTests(root);
        Assert.NotNull(old);
        Assert.False(old!.ImageReleasedForTests);

        ws.Write("data/after.txt", "after");
        var refreshed = await engine.RefreshAsync(root, full: true);
        Assert.False(refreshed.Cancelled);
        await WaitUntilAsync(() => old.ImageReleasedForTests);
        Assert.True(old.ImageReleasedForTests);

        var after = await engine.SearchAsync(root, "after");
        Assert.True(after.Outcome.FromIndex);
        Assert.Contains(after.Outcome.Hits, h => h.Entry.Name == "after.txt");
    }

    [Fact]
    public async Task Engine_TrimReleasesRootSnapshotAndAllowsIndexDirectoryDeletion()
    {
        using var ws = new TempWorkspace("lifetime-trim");
        ws.Write("data/note.txt", "note");
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        using (var persisted = FilenameIndex.Build(root))
            persisted.Save(indexDir);

        using var engine = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            EnableWatchers = false,
            EnableUsn = false,
            IdleTrim = TimeSpan.Zero,
        });
        var warm = await engine.RefreshAsync(root, full: false);
        Assert.True(warm.Index.Loaded);
        FilenameIndex? cached = engine.GetRootSnapshotForTests(root);
        Assert.NotNull(cached);
        Assert.False(cached!.ImageReleasedForTests);

        var trim = await engine.TrimMemoryAsync();
        Assert.True(trim.ClearedRoots >= 1);
        Assert.Equal(0, engine.GetStatus().CachedRoots);
        Assert.True(cached.ImageReleasedForTests);
        Assert.Null(engine.GetRootSnapshotForTests(root));

        Directory.Delete(indexDir, recursive: true);
        Assert.False(Directory.Exists(indexDir));
    }

    [Fact]
    public async Task Engine_EvictionDisposesEvictedSnapshot()
    {
        using var ws = new TempWorkspace("lifetime-evict");
        ws.Write("a/one.txt", "1");
        ws.Write("b/two.txt", "2");
        string rootA = ws.Dir("a");
        string rootB = ws.Dir("b");
        string indexDir = ws.Dir("index");
        using var engine = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            MaxCachedRoots = 1,
            EnableWatchers = false,
            EnableUsn = false,
            IdleTrim = TimeSpan.Zero,
        });

        var first = await engine.SearchAsync(rootA, "one");
        Assert.True(first.Outcome.FromIndex);
        FilenameIndex? oldA = engine.GetRootSnapshotForTests(rootA);
        Assert.NotNull(oldA);
        Assert.False(oldA!.ImageReleasedForTests);

        var second = await engine.SearchAsync(rootB, "two");
        Assert.True(second.Outcome.FromIndex);
        Assert.True(oldA.ImageReleasedForTests);
        Assert.Null(engine.GetRootSnapshotForTests(rootA));
        Assert.Equal(1, engine.GetStatus().CachedRoots);

        FilenameIndex? snapshotB = engine.GetRootSnapshotForTests(rootB);
        Assert.NotNull(snapshotB);
        Assert.False(snapshotB!.ImageReleasedForTests);
        engine.Dispose();
        Assert.True(snapshotB.ImageReleasedForTests);
    }

    [Fact]
    public async Task Engine_ConcurrentSearchesDuringRefreshStayValid()
    {
        using var ws = new TempWorkspace("lifetime-concurrent-refresh");
        string root = ws.Dir("data");
        Directory.CreateDirectory(root);
        for (int i = 0; i < 120; i++)
            File.WriteAllText(Path.Combine(root, $"seed-{i:D3}.txt"), "seed");
        string indexDir = ws.Dir("index");
        using var engine = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            EnableWatchers = false,
            EnableUsn = false,
            IdleTrim = TimeSpan.Zero,
        });

        for (int round = 0; round < 8; round++)
        {
            File.WriteAllText(Path.Combine(root, $"round-{round}.txt"), "round");
            Task<IndexWorkerRefreshResult> refresh = engine.RefreshAsync(root, full: true);
            Task<IndexWorkerSearchResult>[] searches = Enumerable.Range(0, 8)
                .Select(_ => engine.SearchAsync(root, "type:text"))
                .ToArray();
            IndexWorkerSearchResult[] results = await Task.WhenAll(searches);
            IndexWorkerRefreshResult refreshResult = await refresh;
            Assert.False(refreshResult.Cancelled);
            foreach (IndexWorkerSearchResult result in results)
            {
                Assert.True(result.Outcome.FromIndex);
                Assert.Null(result.Outcome.Error);
                Assert.NotEmpty(result.Outcome.Hits);
            }
        }

        var final = await engine.SearchAsync(root, "round-7");
        Assert.Contains(final.Outcome.Hits, h => h.Entry.Name == "round-7.txt");
    }

    [Fact]
    public async Task FileIndexService_ClearAndTrimDisposeCachedMappedSnapshots()
    {
        using var ws = new TempWorkspace("lifetime-cache-dispose");
        ws.Write("data/note.txt", "note");
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        using (var persisted = FilenameIndex.Build(root))
            persisted.Save(indexDir);
        try
        {
            FileIndexService.ResetCacheLimitsForTests();
            Assert.True(FileIndexService.SearchUsingIndex(root, "note", indexDirectory: indexDir).FromIndex);
            FilenameIndex? cached = FileIndexService.GetCachedIndexForTests(root, indexDir);
            Assert.NotNull(cached);
            Assert.False(cached!.ImageReleasedForTests);

            FileIndexService.ClearIndexCache();
            Assert.True(cached.ImageReleasedForTests);
            Directory.Delete(indexDir, recursive: true);
            Assert.False(Directory.Exists(indexDir));

            Directory.CreateDirectory(indexDir);
            using (var persisted2 = FilenameIndex.Build(root))
                persisted2.Save(indexDir);
            Assert.True(FileIndexService.SearchUsingIndex(root, "note", indexDirectory: indexDir).FromIndex);
            FilenameIndex? cached2 = FileIndexService.GetCachedIndexForTests(root, indexDir);
            Assert.NotNull(cached2);
            FileIndexService.TrimIndexCache(0);
            Assert.True(cached2!.ImageReleasedForTests);
            Directory.Delete(indexDir, recursive: true);
            Assert.False(Directory.Exists(indexDir));
        }
        finally
        {
            FileIndexService.ResetCacheLimitsForTests();
        }
    }

    [Fact]
    public async Task FileIndexService_InvalidatedCacheEntryDisposesOldSnapshot()
    {
        using var ws = new TempWorkspace("lifetime-cache-replace");
        ws.Write("data/note.txt", "note");
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        using (var persisted = FilenameIndex.Build(root))
            persisted.Save(indexDir);
        try
        {
            FileIndexService.ResetCacheLimitsForTests();
            Assert.True(FileIndexService.SearchUsingIndex(root, "note", indexDirectory: indexDir).FromIndex);
            FilenameIndex? old = FileIndexService.GetCachedIndexForTests(root, indexDir);
            Assert.NotNull(old);
            Assert.False(old!.ImageReleasedForTests);

            using (var replacement = FilenameIndex.FromEntries(root, [Entry("note.txt"), Entry("added.txt")]))
                replacement.Save(indexDir);

            var outcome = FileIndexService.SearchUsingIndex(root, "note", indexDirectory: indexDir);
            Assert.True(outcome.FromIndex);
            Assert.Single(outcome.Hits);
            Assert.True(old.ImageReleasedForTests);
            FilenameIndex? newer = FileIndexService.GetCachedIndexForTests(root, indexDir);
            Assert.NotNull(newer);
            Assert.NotSame(old, newer);
            Assert.Equal(2, newer!.EntryCount);
        }
        finally
        {
            FileIndexService.ResetCacheLimitsForTests();
        }
    }

    [Fact]
    public async Task FileIndexService_ConcurrentTrimDoesNotBreakInFlightSearches()
    {
        using var ws = new TempWorkspace("lifetime-cache-concurrent");
        ws.Write("data/note.txt", "note");
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        using (var persisted = FilenameIndex.Build(root))
            persisted.Save(indexDir);
        try
        {
            FileIndexService.ResetCacheLimitsForTests();
            int failures = 0;
            Task[] tasks = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
            {
                for (int i = 0; i < 25; i++)
                {
                    var outcome = FileIndexService.SearchUsingIndex(root, "note", indexDirectory: indexDir);
                    if (!outcome.FromIndex || outcome.Error is not null || outcome.Hits.Count == 0)
                        Interlocked.Increment(ref failures);
                    if ((i & 3) == 0) FileIndexService.TrimIndexCache(0);
                }
            })).ToArray();
            await Task.WhenAll(tasks);
            Assert.Equal(0, failures);
        }
        finally
        {
            FileIndexService.ResetCacheLimitsForTests();
        }
    }
}
