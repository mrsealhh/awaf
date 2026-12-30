using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class IndexWorkerTests
{
    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Awaf.Core", "LocalTools.cs"))) return dir.FullName;
        }
        throw new InvalidOperationException("Repository root not found.");
    }

    static string? FindAwafExecutable()
    {
        string root = RepoRoot();
        string config = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)).Parent?.Name ?? "Debug";
        foreach (string candidate in new[] { config, "Debug", "Release" })
        {
            string path = Path.Combine(root, "src", "Awaf.App", "bin", candidate, "net10.0-windows", "Awaf.exe");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    static void MakeTree(TempWorkspace ws, string rootRelative = "data")
    {
        ws.Write(rootRelative + "/keep.txt", "keep");
        ws.Write(rootRelative + "/remove.txt", "remove");
        ws.Write(rootRelative + "/photo.png", "png");
        ws.Write(rootRelative + "/sub/a.txt", "a");
        ws.Write(rootRelative + "/sub/deep/b.txt", "b");
        ws.Write(rootRelative + "/other/c.txt", "c");
    }

    static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 10000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs) await Task.Delay(10);
        Assert.True(condition(), "condition was not met before timeout");
    }

    sealed class RecordingProgress : IProgress<IndexBuildProgress>
    {
        public ConcurrentQueue<IndexBuildProgress> Items { get; } = new();
        public void Report(IndexBuildProgress value) => Items.Enqueue(value);
    }

    // ---- Incremental FilenameIndex ----------------------------------------------------------------

    [Fact]
    public void FilenameIndex_ApplyDelta_AddUpdateRemoveRenameAndCaps()
    {
        static IndexEntry Entry(string name, string folder = "", long size = 1, bool dir = false) => new(
            name, folder, dir ? null : ".txt", dir, false, false, false, false, dir ? 0 : size,
            1000, 2000, dir ? FileKind.Folder : FileKind.Text);
        static IndexEntryKey Key(string name, string folder = "") => new(folder, name);

        var original = FilenameIndex.FromEntries("root", [Entry("a.txt"), Entry("b.txt"), Entry("sub", dir: true), Entry("c.txt", "sub")]);
        var delta = new FilenameIndexDelta();
        delta.AddOrUpdate(Entry("a.txt", size: 99)); // update in place
        delta.Remove("", "b.txt");                    // remove
        delta.Rename(Key("c.txt", "sub"), Entry("renamed.txt", "sub", 42)); // rename
        delta.AddOrUpdate(Entry("new.txt", size: 7)); // add
        var updated = original.ApplyDelta(delta, new DateTime(2030, 1, 2, 3, 4, 5, DateTimeKind.Utc));

        Assert.Equal(4, original.EntryCount); // original snapshot unchanged
        Assert.Equal(4, updated.EntryCount);
        Assert.Equal(99, updated.Entries.Single(e => e.Name == "a.txt").Size);
        Assert.DoesNotContain(updated.Entries, e => e.Name == "b.txt");
        Assert.DoesNotContain(updated.Entries, e => e.Name == "c.txt");
        Assert.Contains(updated.Entries, e => e.Name == "renamed.txt" && e.RelativeFolder == "sub" && e.Size == 42);
        Assert.Contains(updated.Entries, e => e.Name == "new.txt" && e.Size == 7);
        Assert.Equal(new DateTime(2030, 1, 2, 3, 4, 5, DateTimeKind.Utc), updated.BuiltAtUtc);
        Assert.Equal(["a.txt", "sub", "renamed.txt", "new.txt"], updated.Entries.Select(e => e.Name));

        var renamed = original.ApplyRename(Key("c.txt", "sub"), Entry("d.txt", "sub", 3));
        Assert.DoesNotContain(renamed.Entries, e => e.Name == "c.txt");
        Assert.Contains(renamed.Entries, e => e.Name == "d.txt" && e.Size == 3);

        var capped = original.ApplyChanges(addOrUpdate: [Entry("x.txt"), Entry("y.txt")], maxEntries: 5);
        Assert.Equal(5, capped.EntryCount);
        Assert.True(capped.Truncated);

        var removed = original.ApplyChanges(remove: [Key("a.txt"), Key("missing.txt")]);
        Assert.Equal(3, removed.EntryCount);
        Assert.DoesNotContain(removed.Entries, e => e.Name == "a.txt");

        // Case-insensitive key matching mirrors Windows semantics.
        var caseUpdate = original.ApplyChanges(addOrUpdate: [Entry("A.TXT", size: 777)]);
        Assert.Equal(4, caseUpdate.EntryCount);
        Assert.Equal(777, caseUpdate.Entries.Single(e => e.Name.Equals("a.txt", StringComparison.OrdinalIgnoreCase)).Size);
    }

    [Fact]
    public void FilenameIndex_RescanDirectories_PicksUpAddsDeletesRenamesSubtreeAndSaveRoundtrip()
    {
        using var ws = new TempWorkspace("idx-rescan");
        MakeTree(ws);
        string root = ws.Dir("data");
        var original = FilenameIndex.Build(root);

        // Changes as a watcher would report them.
        File.Delete(ws.PathOf("data/keep.txt"));
        ws.Write("data/new.txt", "new");
        File.Move(ws.PathOf("data/sub/a.txt"), ws.PathOf("data/sub/renamed.txt"));
        Directory.Delete(ws.PathOf("data/sub/deep"), recursive: true);
        ws.Write("data/sub/newdir/d.txt", "d");

        string sep = Path.DirectorySeparatorChar.ToString();
        var updated = original.RescanDirectories(["keep.txt", "new.txt", $"sub{sep}a.txt", $"sub{sep}renamed.txt", $"sub{sep}deep", $"sub{sep}newdir"]);

        Assert.Equal(original.EntryCount, original.Entries.Count);
        Assert.Contains(original.Entries, e => e.Name == "keep.txt"); // original snapshot immutable
        Assert.DoesNotContain(updated.Entries, e => e.Name == "keep.txt");
        Assert.DoesNotContain(updated.Entries, e => e.Name == "a.txt");
        Assert.DoesNotContain(updated.Entries, e => e.Name == "b.txt");
        Assert.DoesNotContain(updated.Entries, e => e.Name == "deep");
        Assert.Contains(updated.Entries, e => e.Name == "new.txt" && e.RelativeFolder == "");
        Assert.Contains(updated.Entries, e => e.Name == "renamed.txt" && e.RelativeFolder == "sub");
        Assert.Contains(updated.Entries, e => e.Name == "newdir" && e.RelativeFolder == "sub");
        Assert.Contains(updated.Entries, e => e.Name == "d.txt" && e.RelativeFolder == $"sub{sep}newdir");
        Assert.Contains(updated.Entries, e => e.Name == "c.txt" && e.RelativeFolder == "other");
        Assert.Contains(updated.Entries, e => e.Name == "photo.png");

        var direct = FileSearchService.Search(root, "txt");
        var indexed = FileSearchService.SearchIndex(updated, "txt");
        Assert.Equal(
            direct.Hits.Select(h => (h.Entry.Path, h.RelativeFolder, h.Score)).OrderBy(x => x.Path, StringComparer.Ordinal),
            indexed.Hits.Select(h => (h.Entry.Path, h.RelativeFolder, h.Score)).OrderBy(x => x.Path, StringComparer.Ordinal));

        // Persisting the incrementally updated snapshot round-trips and is queryable.
        string indexDir = ws.Dir("index");
        updated.Save(indexDir);
        var reloaded = FilenameIndex.TryLoad(root, indexDir, out string error);
        Assert.NotNull(reloaded);
        Assert.Equal("", error);
        Assert.Equal(updated.EntryCount, reloaded!.EntryCount);
        Assert.Equal(updated.Entries.ToArray(), reloaded.Entries.ToArray());
        Assert.Empty(Directory.EnumerateFiles(indexDir, "*.tmp"));

        // A root dirty path falls back to a full rebuild and also picks up changes.
        ws.Write("data/later.txt", "later");
        var full = updated.RescanDirectories([""]);
        Assert.Contains(full.Entries, e => e.Name == "later.txt");

        // Caps are respected by incremental rescans too.
        var capped = updated.RescanDirectories(["new.txt"], maxEntries: 2);
        Assert.True(capped.EntryCount <= 2);
        Assert.True(capped.Truncated);

        // Pre-cancelled rescan throws without mutating existing snapshot currency.
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        int beforeCancel = updated.EntryCount;
        Assert.ThrowsAny<OperationCanceledException>(() => updated.RescanDirectories(["new.txt"], ct: cts.Token));
        Assert.Equal(beforeCancel, updated.EntryCount);
    }

    [Fact]
    public async Task FilenameIndex_RescanDirectories_CancellationAndMissingRootAreSafe()
    {
        using var ws = new TempWorkspace("idx-rescan-cancel");
        MakeTree(ws);
        string root = ws.Dir("data");
        var original = FilenameIndex.Build(root);
        ws.Write("data/added.txt", "a");

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(() => original.RescanDirectories(["added.txt"], ct: cts.Token)));

        string indexDir = ws.Dir("index");
        original.Save(indexDir);
        var loaded = FilenameIndex.TryLoad(root, indexDir, out string error);
        Assert.NotNull(loaded);
        Assert.Equal("", error);
        Assert.DoesNotContain(loaded!.Entries, e => e.Name == "added.txt");

        Directory.Delete(root, recursive: true);
        Assert.Throws<DirectoryNotFoundException>(() => original.RescanDirectories(["added.txt"]));
    }

    // ---- Engine stale-while-revalidate / trim ----------------------------------------------------

    [Fact]
    public async Task Engine_StaleSnapshotIsServedImmediately_AndBackgroundRefreshUpdatesIndexAtomically()
    {
        using var ws = new TempWorkspace("idx-swr");
        MakeTree(ws);
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        string indexFile = FilenameIndex.FilePathForRoot(root, indexDir);

        var built = FilenameIndex.Build(root);
        var stale = FilenameIndex.FromEntries(
            root,
            built.Entries.ToArray(),
            builtAtUtc: DateTime.UtcNow.AddHours(-2),
            truncated: built.Truncated,
            directoriesScanned: built.DirectoriesScanned);
        stale.Save(indexDir);
        DateTime oldBuiltAt = stale.BuiltAtUtc;

        // Change the tree after the stale snapshot was persisted.
        File.Delete(ws.PathOf("data/remove.txt"));
        File.Delete(ws.PathOf("data/keep.txt"));
        ws.Write("data/added.txt", "added");

        using var engine = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            Ttl = TimeSpan.FromMinutes(1),
            EnableWatchers = false,
            IdleTrim = TimeSpan.Zero,
        });
        var progress = new RecordingProgress();
        engine.ProgressReported += (r, p) => { if (string.Equals(r, root, StringComparison.OrdinalIgnoreCase)) progress.Report(p); };
        var refreshed = new TaskCompletionSource<IndexRootState>(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.RefreshCompleted += (r, s) =>
        {
            if (string.Equals(r, root, StringComparison.OrdinalIgnoreCase)) refreshed.TrySetResult(s);
        };

        var sw = Stopwatch.StartNew();
        var first = await engine.SearchAsync(root, "type:text");
        sw.Stop();

        // Search must not return the stale snapshot's outdated answers: catch up first, then search.
        Assert.True(first.Outcome.FromIndex);
        Assert.Null(first.Outcome.Error);
        Assert.True(first.Index.Loaded);
        Assert.DoesNotContain(first.Outcome.Hits, h => h.Entry.Name == "remove.txt");
        Assert.DoesNotContain(first.Outcome.Hits, h => h.Entry.Name == "keep.txt");
        Assert.Contains(first.Outcome.Hits, h => h.Entry.Name == "added.txt");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5));

        IndexRootState completed = await refreshed.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.False(completed.Refreshing);
        Assert.True(completed.EntryCount > 0);
        Assert.NotEmpty(progress.Items);
        Assert.True(completed.BuiltAtUtc > oldBuiltAt);

        await WaitUntilAsync(() => !engine.GetState(root).Refreshing);
        var second = await engine.SearchAsync(root, "type:text");
        Assert.Contains(second.Outcome.Hits, h => h.Entry.Name == "added.txt");
        Assert.DoesNotContain(second.Outcome.Hits, h => h.Entry.Name == "remove.txt");
        Assert.DoesNotContain(second.Outcome.Hits, h => h.Entry.Name == "keep.txt");

        // Persisted snapshot is replaced atomically in the background (query path never waits for the ~2 s save).
        await WaitUntilAsync(() =>
        {
            var current = FilenameIndex.TryLoad(root, indexDir, out _);
            return current is not null && current.Entries.Any(e => e.Name == "added.txt");
        }, timeoutMs: 15000);
        var persisted = FilenameIndex.TryLoad(root, indexDir, out string loadError);
        Assert.NotNull(persisted);
        Assert.Equal("", loadError);
        Assert.Contains(persisted!.Entries, e => e.Name == "added.txt");
        Assert.DoesNotContain(persisted.Entries, e => e.Name == "remove.txt");
        Assert.Empty(Directory.EnumerateFiles(indexDir, "*.tmp"));

        // Explicit refresh updates after another change.
        ws.Write("data/explicit.txt", "explicit");
        var refreshResult = await engine.RefreshAsync(root, full: true);
        Assert.False(refreshResult.Cancelled);
        Assert.Equal(root, refreshResult.Index.Root);
        var third = await engine.SearchAsync(root, "explicit");
        Assert.Contains(third.Outcome.Hits, h => h.Entry.Name == "explicit.txt");

        // Trim releases volatile snapshots but leaves the persisted index intact and reloadable.
        var trim = await engine.TrimMemoryAsync();
        Assert.True(trim.ClearedRoots >= 1);
        Assert.Equal(0, engine.GetStatus().CachedRoots);
        Assert.True(File.Exists(indexFile));
        var afterTrim = await engine.SearchAsync(root, "explicit");
        Assert.True(afterTrim.Outcome.FromIndex);
        Assert.Contains(afterTrim.Outcome.Hits, h => h.Entry.Name == "explicit.txt");
    }

    [Fact]
    public async Task Engine_FreshTruncatedSnapshotIsRebuiltBeforeSearch()
    {
        using var ws = new TempWorkspace("idx-truncated");
        ws.Write("data/keep.txt", "keep");
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");

        // A fresh (just-built) snapshot that was cut off while scanning must still trigger a full rebuild;
        // otherwise "no matches" would be returned for files that exist beyond the truncation point.
        var partial = FilenameIndex.FromEntries(
            root,
            [new IndexEntry("keep.txt", "", ".txt", false, false, false, false, false, 4, 0, 0, FileKind.Text)],
            builtAtUtc: DateTime.UtcNow,
            truncated: true,
            directoriesScanned: 1);
        partial.Save(indexDir);
        ws.Write("data/needle.txt", "needle");

        using var engine = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            EnableWatchers = false,
            EnableUsn = false,
            IdleTrim = TimeSpan.Zero,
        });
        var result = await engine.SearchAsync(root, "needle");

        Assert.False(partial.IsFresh(DateTime.UtcNow));
        Assert.True(result.Outcome.FromIndex);
        Assert.Contains(result.Outcome.Hits, h => h.Entry.Name == "needle.txt");
        Assert.False(result.Index.Truncated);
        Assert.False(result.Outcome.Truncated);
    }

    [Fact]
    public async Task Engine_WarmRefreshFalseLoadsPersistedSnapshotWithoutRebuild()
    {
        using var ws = new TempWorkspace("idx-warm");
        MakeTree(ws);
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        var built = FilenameIndex.Build(root);
        built.Save(indexDir);
        DateTime originalBuiltAt = built.BuiltAtUtc;

        using var engine = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            EnableWatchers = false,
            EnableUsn = false,
            IdleTrim = TimeSpan.Zero,
        });
        var warmed = await engine.RefreshAsync(root, full: false);
        Assert.True(warmed.Index.Loaded);
        Assert.False(warmed.Index.Refreshing);
        Assert.Equal(built.EntryCount, warmed.Index.EntryCount);
        Assert.Equal(originalBuiltAt, FilenameIndex.TryLoad(root, indexDir, out _)!.BuiltAtUtc);

        var result = await engine.SearchAsync(root, "photo");
        Assert.True(result.Outcome.FromIndex);
        Assert.Contains(result.Outcome.Hits, h => h.Entry.Name == "photo.png");
    }

    [Fact]
    public async Task Engine_RefreshFailureWithoutRuntimePreservesLastError()
    {
        using var ws = new TempWorkspace("idx-refresh-missing");
        string missing = ws.PathOf("does-not-exist");
        string indexDir = ws.Dir("index");
        using var engine = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            EnableWatchers = false,
            EnableUsn = false,
            IdleTrim = TimeSpan.Zero,
        });

        var refresh = await engine.RefreshAsync(missing, full: true);
        Assert.False(refresh.Cancelled);
        Assert.False(refresh.Index.Loaded);
        Assert.Equal("missing", refresh.Index.State);
        Assert.False(string.IsNullOrWhiteSpace(refresh.Index.LastError));

        var state = engine.GetState(missing);
        Assert.Equal("missing", state.State);
        Assert.False(string.IsNullOrWhiteSpace(state.LastError));
        Assert.Contains(engine.GetStatus().Roots, r => string.Equals(r.Root, missing, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(r.LastError));
    }

    [Fact]
    public async Task Engine_SingleRootExceedingByteBudgetIsRetainedWithWarning()
    {
        using var ws = new TempWorkspace("idx-cache-single");
        MakeTree(ws);
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        using var engine = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            MaxEntries = 300_000,
            MaxCachedBytes = 1,
            EnableWatchers = false,
            EnableUsn = false,
            IdleTrim = TimeSpan.Zero,
        });

        var first = await engine.SearchAsync(root, "type:text");
        Assert.True(first.Outcome.FromIndex);
        Assert.True(first.Index.Loaded);
        Assert.Equal("fresh", first.Index.State);
        Assert.Contains("超过缓存上限", first.Index.LastError ?? "");
        Assert.Contains("--max-cached-bytes", first.Index.LastError ?? "");
        var status = engine.GetStatus();
        Assert.Equal(1, status.CachedRoots);
        Assert.True(status.CachedBytes > 1);

        // A refresh and subsequent searches keep the only root instead of evicting it.
        var refresh = await engine.RefreshAsync(root, full: true);
        Assert.True(refresh.Index.Loaded);
        Assert.Contains("超过缓存上限", refresh.Index.LastError ?? "");
        var second = await engine.SearchAsync(root, "keep");
        Assert.True(second.Outcome.FromIndex);
        Assert.True(second.Index.Loaded);
        Assert.Contains(second.Outcome.Hits, h => h.Entry.Name == "keep.txt");
        Assert.Equal(1, engine.GetStatus().CachedRoots);
    }

    [Fact]
    public async Task Engine_EnforceCacheLimitsEvictsLeastRecentlyUsedRootAndKeepsActiveRoot()
    {
        using var ws = new TempWorkspace("idx-cache-bytes");
        ws.Write("a/one.txt", "1");
        ws.Write("b/two.txt", "2");
        string rootA = ws.Dir("a");
        string rootB = ws.Dir("b");
        string indexDir = ws.Dir("index");
        long estimateA = FilenameIndex.Build(rootA).EstimatedMemoryBytes;
        long estimateB = FilenameIndex.Build(rootB).EstimatedMemoryBytes;
        long budget = estimateA + estimateB - 1; // Fits either root alone, but not both together.

        using var engine = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            MaxCachedBytes = budget,
            EnableWatchers = false,
            EnableUsn = false,
            IdleTrim = TimeSpan.Zero,
        });

        var firstA = await engine.SearchAsync(rootA, "txt");
        Assert.True(firstA.Index.Loaded);
        Assert.Null(firstA.Index.LastError);
        Assert.Equal(1, engine.GetStatus().CachedRoots);

        var firstB = await engine.SearchAsync(rootB, "txt");
        Assert.True(firstB.Index.Loaded);
        Assert.True(firstB.Outcome.FromIndex);
        Assert.Null(firstB.Index.LastError);
        var status = engine.GetStatus();
        Assert.Equal(1, status.CachedRoots);
        Assert.True(status.CachedBytes <= budget);
        Assert.True(engine.GetState(rootB).Loaded);
        Assert.False(engine.GetState(rootA).Loaded);

        // Re-opening A evicts the older B; the active root is never the victim.
        var secondA = await engine.SearchAsync(rootA, "one");
        Assert.True(secondA.Index.Loaded);
        Assert.Contains(secondA.Outcome.Hits, h => h.Entry.Name == "one.txt");
        Assert.True(engine.GetState(rootA).Loaded);
        Assert.False(engine.GetState(rootB).Loaded);
        Assert.Equal(1, engine.GetStatus().CachedRoots);
    }

    [Fact]
    public void IndexWorkerOptions_DefaultsCoverFullDrivesAndAlignCacheBudget()
    {
        var options = new IndexWorkerOptions();
        Assert.Equal(2_500_000, FilenameIndex.DefaultMaxEntries);
        Assert.Equal(500_000, FilenameIndex.DefaultMaxDirectories);
        Assert.Equal(FilenameIndex.DefaultMaxEntries, options.MaxEntries);
        Assert.Equal(FilenameIndex.DefaultMaxDirectories, options.MaxDirectories);
        Assert.Equal(1L * 1024 * 1024 * 1024, IndexWorkerOptions.DefaultMaxCachedBytes);
        Assert.Equal(IndexWorkerOptions.DefaultMaxCachedBytes, options.MaxCachedBytes);
        Assert.True(options.MaxCachedBytes >= 512L * 1024 * 1024);
        Assert.Contains("2500000", IndexWorkerOptions.UsageText);
        Assert.Contains("500000", IndexWorkerOptions.UsageText);
        Assert.Contains("1073741824", IndexWorkerOptions.UsageText);
    }

    [Fact]
    public async Task Engine_BackgroundRefreshCancellationAndMissingRootKeepOldSnapshot()
    {
        using var ws = new TempWorkspace("idx-refresh-failure");
        ws.Write("data/one.txt", "1");
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        using var engine = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            Ttl = TimeSpan.Zero,
            EnableWatchers = false,
            IdleTrim = TimeSpan.Zero,
        });

        var first = await engine.SearchAsync(root, "txt");
        Assert.True(first.Outcome.FromIndex);
        Assert.Contains(first.Outcome.Hits, h => h.Entry.Name == "one.txt");

        Directory.Delete(root, recursive: true);
        var refresh = await engine.RefreshAsync(root, full: true);
        Assert.NotNull(refresh.Index.LastError);
        Assert.True(refresh.Index.Loaded); // old in-memory snapshot kept
        Assert.Equal(1, refresh.Index.EntryCount);
        Directory.CreateDirectory(root);
        var still = await engine.SearchAsync(root, "txt");
        Assert.True(still.Outcome.FromIndex);
        // Ttl is zero, so the next search catches up synchronously against the recreated (empty) root instead
        // of returning the deleted directory's stale snapshot.
        Assert.Empty(still.Outcome.Hits);
    }

    [Fact]
    public async Task Engine_WatcherIncrementalRefreshUpdatesIndexAndPersists()
    {
        using var ws = new TempWorkspace("idx-watch");
        ws.Write("data/one.txt", "1");
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        using var engine = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            Ttl = TimeSpan.FromHours(1),
            EnableWatchers = true,
            WatchDebounceMs = 50,
            IdleTrim = TimeSpan.Zero,
        });
        var first = await engine.SearchAsync(root, "txt");
        Assert.Equal(1, first.Index.EntryCount);
        Assert.True(first.Index.WatcherActive);
        await Task.Delay(100);

        ws.Write("data/two.txt", "2");
        await WaitUntilAsync(() =>
        {
            var state = engine.GetState(root);
            return !state.Refreshing && state.EntryCount == 2 && state.DirtyFolderCount == 0;
        }, timeoutMs: 15000);

        var second = await engine.SearchAsync(root, "two");
        Assert.Contains(second.Outcome.Hits, h => h.Entry.Name == "two.txt");
        // Watcher-driven refreshes persist in the background (debounced), so wait for the snapshot file to catch up.
        await WaitUntilAsync(() =>
        {
            var current = FilenameIndex.TryLoad(root, indexDir, out _);
            return current is not null && current.Entries.Any(e => e.Name == "two.txt");
        }, timeoutMs: 15000);
        var persisted = FilenameIndex.TryLoad(root, indexDir, out string error);
        Assert.NotNull(persisted);
        Assert.Equal("", error);
        Assert.Contains(persisted!.Entries, e => e.Name == "two.txt");
    }

    // ---- Protocol (in-process engine) ------------------------------------------------------------

    [Fact]
    public void IndexWorkerProtocol_Roundtrip_MalformedAndErrorsAndShutdown()
    {
        using var ws = new TempWorkspace("idx-protocol");
        MakeTree(ws);
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        using var engine = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            Ttl = TimeSpan.FromMinutes(10),
            EnableWatchers = false,
            IdleTrim = TimeSpan.Zero,
        });

        var input = new StringBuilder();
        input.Append(IndexWorkerProtocol.SerializePing(1)).Append('\n');
        input.Append("{ this is not json\n");
        input.Append(IndexWorkerProtocol.SerializeStatus(2)).Append('\n');
        input.Append(IndexWorkerProtocol.SerializeSearch(3, root, "type:text", includeHidden: false, maxResults: 10)).Append('\n');
        input.Append("{\"id\":4,\"op\":\"search\",\"query\":\"x\"}\n"); // missing root
        input.Append("{\"id\":5,\"op\":\"frobnicate\"}\n");             // unknown op
        input.Append(IndexWorkerProtocol.SerializeStatus(6)).Append('\n');
        input.Append(IndexWorkerProtocol.SerializeTrim(7)).Append('\n');
        input.Append(IndexWorkerProtocol.SerializeShutdown(8)).Append('\n');
        input.Append(IndexWorkerProtocol.SerializePing(9)).Append('\n'); // after shutdown must be ignored

        var output = new StringWriter();
        var error = new StringWriter();
        int exit = IndexWorkerServer.Run(new StringReader(input.ToString()), output, error, engine, CancellationToken.None);
        Assert.Equal(0, exit);
        Assert.Equal("", error.ToString());

        string[] lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.NotEmpty(lines);
        Assert.DoesNotContain('\uFEFF', output.ToString());
        var messages = new List<IndexWorkerIncoming>();
        foreach (string line in lines)
        {
            Assert.True(IndexWorkerProtocol.TryParseIncoming(line, out IndexWorkerIncoming? incoming, out string parseError), parseError);
            messages.Add(incoming!);
        }
        Assert.Contains(messages, m => m.Kind == "progress");
        IndexWorkerIncoming Response(long id) => messages.Single(m => m.Kind == "response" && m.Id == id);

        var ping = Response(1);
        Assert.True(ping.Ok);
        Assert.Equal("ping", ping.Op);
        Assert.Equal(Environment.ProcessId, ping.Pid);

        var malformed = messages.Single(m => m.Kind == "response" && m.Id is null && !m.Ok);
        Assert.Equal("bad_request", malformed.Code);
        Assert.True(Response(4).Code == "bad_request");
        Assert.True(Response(5).Code == "unknown_op");

        var statusBefore = Response(2).Status!;
        Assert.Equal(indexDir, statusBefore.IndexDirectory);
        Assert.Empty(statusBefore.Roots);
        Assert.Equal(IndexWorkerOptions.ProtocolVersion, 1);

        var search = Response(3).Search!;
        Assert.True(search.Outcome.FromIndex);
        Assert.Null(search.Outcome.Error);
        Assert.True(search.Outcome.Hits.Count > 0);
        Assert.Contains(search.Outcome.Hits, h => h.Entry.Name == "keep.txt");
        Assert.Equal(root, search.Index.Root);
        Assert.True(search.Index.Loaded);
        Assert.True(search.Index.Persisted);
        Assert.True(File.Exists(FilenameIndex.FilePathForRoot(root, indexDir)));

        var statusAfter = Response(6).Status!;
        Assert.Single(statusAfter.Roots);
        Assert.Equal(search.Index.EntryCount, statusAfter.Roots[0].EntryCount);
        Assert.True(statusAfter.CachedRoots >= 1);
        Assert.True(statusAfter.CachedBytes > 0);

        var trim = Response(7).Trim!;
        Assert.True(trim.ClearedRoots >= 1);
        Assert.True(trim.BeforeManagedBytes >= 0);
        Assert.True(trim.AfterManagedBytes >= 0);

        var shutdown = Response(8);
        Assert.True(shutdown.Ok);
        Assert.Equal("shutdown", shutdown.Op);
        Assert.DoesNotContain(messages, m => m.Id == 9);
    }

    [Fact]
    public void IndexWorkerOptions_CommandLineRoundtripAndValidation()
    {
        var options = new IndexWorkerOptions
        {
            IndexDirectory = @"C:\temp\awaf index",
            Ttl = TimeSpan.FromSeconds(42),
            MaxEntries = 1234,
            MaxDirectories = 56,
            MaxDepth = 7,
            MaxCachedRoots = 3,
            MaxCachedBytes = 1024 * 1024,
            IdleTrim = TimeSpan.FromSeconds(9),
            EnableWatchers = false,
            WatchDebounceMs = 75,
        };
        string[] args = options.ToCommandLineArguments();
        Assert.Equal("--index-worker", args[0]);
        Assert.True(IndexWorkerOptions.TryParseCommandLine(args[1..], out IndexWorkerOptions parsed, out bool help, out string error), error);
        Assert.False(help);
        Assert.Equal(options.IndexDirectory, parsed.IndexDirectory);
        Assert.Equal(options.Ttl, parsed.Ttl);
        Assert.Equal(options.MaxEntries, parsed.MaxEntries);
        Assert.Equal(options.MaxDirectories, parsed.MaxDirectories);
        Assert.Equal(options.MaxDepth, parsed.MaxDepth);
        Assert.Equal(options.MaxCachedRoots, parsed.MaxCachedRoots);
        Assert.Equal(options.MaxCachedBytes, parsed.MaxCachedBytes);
        Assert.Equal(options.IdleTrim, parsed.IdleTrim);
        Assert.False(parsed.EnableWatchers);
        Assert.Equal(options.WatchDebounceMs, parsed.WatchDebounceMs);

        Assert.True(IndexWorkerOptions.TryParseCommandLine(["--help"], out _, out bool showedHelp, out _));
        Assert.True(showedHelp);
        Assert.False(IndexWorkerOptions.TryParseCommandLine(["--unknown"], out _, out _, out string unknownError));
        Assert.Contains("未知参数", unknownError);
        Assert.False(IndexWorkerOptions.TryParseCommandLine(["--max-entries", "0"], out _, out _, out _));
        Assert.Contains("--index-worker", IndexWorkerOptions.UsageText);
        Assert.Contains("--index-worker", LocalCli.Usage);
        Assert.True(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Awaf.App", "Program.cs")).Contains("--index-worker", StringComparison.Ordinal));
    }

    // ---- Client (in-process fallback seam, real worker process) ----------------------------------

    [Fact]
    public async Task Client_PreCancelledAndFallbackAndStartInfoSeam()
    {
        using var ws = new TempWorkspace("idx-client-fallback");
        MakeTree(ws);
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");

        await using (var client = new FileIndexWorkerClient(new FileIndexWorkerClientOptions
        {
            Worker = new IndexWorkerOptions { IndexDirectory = indexDir, IdleTrim = TimeSpan.Zero },
            WorkerPath = "Awaf.exe",
            RequestTimeout = TimeSpan.FromSeconds(3),
            SearchTimeout = TimeSpan.FromSeconds(10),
        }))
        {
            ProcessStartInfo info = client.BuildStartInfo();
            Assert.False(info.UseShellExecute);
            Assert.True(info.CreateNoWindow);
            Assert.True(info.RedirectStandardInput && info.RedirectStandardOutput && info.RedirectStandardError);
            Assert.Contains("--index-worker", info.ArgumentList);
            Assert.Contains("--index-dir", info.ArgumentList);
            Assert.Contains(indexDir, info.ArgumentList);

            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SearchAsync(root, "txt", ct: canceled.Token));
            Assert.False(client.IsUsingInProcessFallback);
        }

        // Nonexistent worker path falls back transparently to the in-process engine.
        await using var fallback = new FileIndexWorkerClient(new FileIndexWorkerClientOptions
        {
            Worker = new IndexWorkerOptions { IndexDirectory = indexDir, EnableWatchers = false, IdleTrim = TimeSpan.Zero },
            WorkerPath = ws.PathOf("does-not-exist/Awaf.exe"),
            MaxRestartAttempts = 1,
            RestartDelay = TimeSpan.FromMilliseconds(1),
            RequestTimeout = TimeSpan.FromSeconds(3),
            SearchTimeout = TimeSpan.FromSeconds(10),
        });
        var progress = new RecordingProgress();
        var outcome = await fallback.SearchAsync(root, "type:text", progress: progress);
        Assert.True(fallback.IsUsingInProcessFallback);
        Assert.True(outcome.FromIndex);
        Assert.Contains(outcome.Hits, h => h.Entry.Name == "keep.txt");
        var status = await fallback.StatusAsync();
        Assert.Equal(indexDir, status.IndexDirectory);
        Assert.True(status.CachedRoots >= 1);
        var trim = await fallback.TrimMemoryAsync();
        Assert.True(trim.ClearedRoots >= 1);
        var refreshed = await fallback.RefreshAsync(root, full: true);
        Assert.NotNull(refreshed);
        Assert.True(refreshed!.Loaded);
    }

    [Fact]
    public async Task Client_ExplicitInProcessMode_NeverSpawnsWorkerProcess()
    {
        using var ws = new TempWorkspace("idx-client-inproc");
        MakeTree(ws);
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        await using var client = new FileIndexWorkerClient(new FileIndexWorkerClientOptions
        {
            Worker = new IndexWorkerOptions { IndexDirectory = indexDir, EnableWatchers = false, IdleTrim = TimeSpan.Zero },
            WorkerPath = ws.PathOf("should-not-launch.exe"),
            InProcess = true,
        });
        Assert.True(client.IsUsingInProcessFallback);
        var outcome = await client.SearchAsync(root, "photo");
        Assert.True(outcome.FromIndex);
        Assert.Contains(outcome.Hits, h => h.Entry.Name == "photo.png");
        Assert.Null(client.WorkerProcessId);
        Assert.False(client.IsWorkerProcessRunning);
    }

    [Fact]
    public async Task SpawnedWorkerClient_RoundtripStaleRefreshCrashRestartAndDisposeKillsProcess()
    {
        string? exe = FindAwafExecutable();
        if (exe is null) return;

        using var ws = new TempWorkspace("idx-spawned");
        MakeTree(ws);
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        var workerOptions = new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            Ttl = TimeSpan.FromMilliseconds(150),
            EnableWatchers = false,
            IdleTrim = TimeSpan.Zero,
        };

        var client = new FileIndexWorkerClient(new FileIndexWorkerClientOptions
        {
            Worker = workerOptions,
            WorkerPath = exe,
            RequestTimeout = TimeSpan.FromSeconds(10),
            SearchTimeout = TimeSpan.FromSeconds(30),
            MaxRestartAttempts = 2,
            RestartDelay = TimeSpan.FromMilliseconds(50),
        });
        int? firstPid = null;
        try
        {
            var progress = new RecordingProgress();
            var first = await client.SearchAsync(root, "type:text", progress: progress);
            Assert.False(client.IsUsingInProcessFallback);
            Assert.True(client.IsWorkerProcessRunning);
            firstPid = client.WorkerProcessId;
            Assert.NotNull(firstPid);
            Assert.NotEqual(Environment.ProcessId, firstPid);
            Assert.True(first.FromIndex);
            Assert.Contains(first.Hits, h => h.Entry.Name == "keep.txt");

            var status = await client.StatusAsync();
            Assert.Equal(firstPid, status.Pid);
            Assert.Equal(indexDir, status.IndexDirectory);
            Assert.Single(status.Roots);
            Assert.True(status.CachedBytes > 0);

            // Let the persisted snapshot expire, change the tree, then observe stale-while-revalidate.
            await Task.Delay(220);
            File.Delete(ws.PathOf("data/remove.txt"));
            ws.Write("data/worker-added.txt", "added");
            var refreshCompleted = new TaskCompletionSource<IndexRootState>(TaskCreationOptions.RunContinuationsAsynchronously);
            client.RefreshCompleted += (eventRoot, state) =>
            {
                if (string.Equals(eventRoot, root, StringComparison.OrdinalIgnoreCase)) refreshCompleted.TrySetResult(state);
            };
            var detailed = await client.SearchDetailedAsync(root, "type:text");
            Assert.True(detailed.Outcome.FromIndex);
            Assert.DoesNotContain(detailed.Outcome.Hits, h => h.Entry.Name == "remove.txt");
            Assert.Contains(detailed.Outcome.Hits, h => h.Entry.Name == "worker-added.txt");
            IndexRootState refreshedState = await refreshCompleted.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(refreshedState.Refreshing);
            Assert.True(refreshedState.Loaded);
            var afterRefresh = await client.SearchAsync(root, "worker-added");
            Assert.Contains(afterRefresh.Hits, h => h.Entry.Name == "worker-added.txt");
            Assert.DoesNotContain(afterRefresh.Hits, h => h.Entry.Name == "remove.txt");
            Assert.True(File.Exists(FilenameIndex.FilePathForRoot(root, indexDir)));

            var trim = await client.TrimMemoryAsync();
            Assert.True(trim.ClearedRoots >= 1);
            Assert.True(trim.AfterWorkingSetBytes >= 0);

            // Kill the worker externally; the next request restarts it transparently.
            int killedPid = firstPid!.Value;
            using (var victim = Process.GetProcessById(killedPid))
            {
                victim.Kill(entireProcessTree: true);
                victim.WaitForExit(5000);
            }
            await WaitUntilAsync(() => !client.IsWorkerProcessRunning, timeoutMs: 5000);

            var afterRestart = await client.SearchAsync(root, "keep");
            Assert.False(client.IsUsingInProcessFallback);
            Assert.True(client.IsWorkerProcessRunning);
            int? secondPid = client.WorkerProcessId;
            Assert.NotNull(secondPid);
            Assert.NotEqual(killedPid, secondPid);
            Assert.True(afterRestart.FromIndex);
            Assert.Contains(afterRestart.Hits, h => h.Entry.Name == "keep.txt");
            firstPid = secondPid;
        }
        finally
        {
            await client.DisposeAsync();
        }

        Assert.False(client.IsWorkerProcessRunning);
        Assert.Null(client.WorkerProcessId);
        if (firstPid is int pid)
        {
            await WaitUntilAsync(() =>
            {
                try
                {
                    using var process = Process.GetProcessById(pid);
                    return process.HasExited;
                }
                catch (ArgumentException)
                {
                    return true;
                }
            }, timeoutMs: 5000);
        }
        await Assert.ThrowsAnyAsync<ObjectDisposedException>(() => client.SearchAsync(root, "txt"));
    }

    [Fact]
    public async Task SpawnedWorkerClient_IdleTimeoutShutsDownWorker_AndNextRequestRespawns()
    {
        string? exe = FindAwafExecutable();
        if (exe is null) return;

        using var ws = new TempWorkspace("idx-idle-shutdown");
        MakeTree(ws);
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        await using var client = new FileIndexWorkerClient(new FileIndexWorkerClientOptions
        {
            Worker = new IndexWorkerOptions
            {
                IndexDirectory = indexDir,
                Ttl = TimeSpan.FromMinutes(10),
                EnableWatchers = false,
                IdleTrim = TimeSpan.Zero,
            },
            WorkerPath = exe,
            RequestTimeout = TimeSpan.FromSeconds(10),
            SearchTimeout = TimeSpan.FromSeconds(30),
            WorkerIdleTimeout = TimeSpan.FromMilliseconds(180),
        });

        var first = await client.SearchAsync(root, "type:text");
        Assert.True(first.FromIndex);
        Assert.Contains(first.Hits, h => h.Entry.Name == "keep.txt");
        Assert.True(client.IsWorkerProcessRunning);
        int firstPid = client.WorkerProcessId!.Value;
        int suspendedBefore = client.SuspendedCount;

        // No active request: the lightweight idle timer kills the worker session after the timeout.
        await WaitUntilAsync(() => !client.IsWorkerProcessRunning, 6000);
        Assert.Null(client.WorkerProcessId);
        Assert.True(client.SuspendedCount > suspendedBefore);
        await WaitUntilAsync(() =>
        {
            try { using var process = Process.GetProcessById(firstPid); return process.HasExited; }
            catch (ArgumentException) { return true; }
            catch (InvalidOperationException) { return true; }
        }, 5000);

        // The process is respawned lazily on the next request from the persisted index files.
        var status = await client.StatusAsync();
        Assert.True(client.IsWorkerProcessRunning);
        Assert.NotEqual(firstPid, client.WorkerProcessId);
        Assert.Equal(indexDir, status.IndexDirectory);
        var second = await client.SearchAsync(root, "keep");
        Assert.True(second.FromIndex);
        Assert.Contains(second.Hits, h => h.Entry.Name == "keep.txt");
    }

    [Fact]
    public async Task SpawnedWorkerClient_SuspendForMemoryKillsIdleWorker_AndRespawnsLazily()
    {
        string? exe = FindAwafExecutable();
        if (exe is null) return;

        using var ws = new TempWorkspace("idx-suspend");
        MakeTree(ws);
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");
        await using var client = new FileIndexWorkerClient(new FileIndexWorkerClientOptions
        {
            Worker = new IndexWorkerOptions
            {
                IndexDirectory = indexDir,
                Ttl = TimeSpan.FromMinutes(10),
                EnableWatchers = false,
                IdleTrim = TimeSpan.Zero,
            },
            WorkerPath = exe,
            RequestTimeout = TimeSpan.FromSeconds(10),
            SearchTimeout = TimeSpan.FromSeconds(30),
            WorkerIdleTimeout = TimeSpan.FromSeconds(30),
        });

        _ = await client.StatusAsync();
        Assert.True(client.IsWorkerProcessRunning);
        int firstPid = client.WorkerProcessId!.Value;
        Assert.True(client.SuspendForMemory());
        Assert.False(client.IsWorkerProcessRunning);
        Assert.Null(client.WorkerProcessId);
        Assert.Equal(1, client.SuspendedCount);
        Assert.False(client.SuspendForMemory()); // idempotent when no session exists

        await WaitUntilAsync(() =>
        {
            try { using var process = Process.GetProcessById(firstPid); return process.HasExited; }
            catch (ArgumentException) { return true; }
            catch (InvalidOperationException) { return true; }
        }, 5000);

        _ = await client.StatusAsync();
        Assert.True(client.IsWorkerProcessRunning);
        Assert.NotEqual(firstPid, client.WorkerProcessId);
        var search = await client.SearchAsync(root, "keep");
        Assert.True(search.FromIndex);
        Assert.Contains(search.Hits, h => h.Entry.Name == "keep.txt");
    }

    [Fact]
    public async Task SpawnedWorkerClient_IdleTimeoutZero_KeepsWorkerAlive()
    {
        string? exe = FindAwafExecutable();
        if (exe is null) return;

        using var ws = new TempWorkspace("idx-idle-disabled");
        MakeTree(ws);
        string indexDir = ws.Dir("index");
        await using var client = new FileIndexWorkerClient(new FileIndexWorkerClientOptions
        {
            Worker = new IndexWorkerOptions { IndexDirectory = indexDir, EnableWatchers = false, IdleTrim = TimeSpan.Zero },
            WorkerPath = exe,
            RequestTimeout = TimeSpan.FromSeconds(10),
            SearchTimeout = TimeSpan.FromSeconds(30),
            WorkerIdleTimeout = TimeSpan.Zero,
        });
        _ = await client.StatusAsync();
        Assert.True(client.IsWorkerProcessRunning);
        await Task.Delay(350);
        Assert.True(client.IsWorkerProcessRunning);
        Assert.Equal(0, client.SuspendedCount);
    }
}
