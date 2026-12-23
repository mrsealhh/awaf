using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class OperationJournalTests
{
    static string OpsDir(TempWorkspace ws) => ws.Dir("ops");

    static OperationJournalItem Item(string source, string destination, bool isDir = false, bool overwrite = false, long size = 0, OperationJournalItemStatus status = OperationJournalItemStatus.Pending) => new()
    {
        Source = source,
        Destination = destination,
        IsDirectory = isDir,
        Overwrite = overwrite,
        Size = size,
        Status = status,
    };

    static OperationJournal BeginCopy(OperationJournalService service, TempWorkspace ws, params string[] names)
    {
        string dest = ws.Dir("dest");
        var items = names.Select(n =>
        {
            string src = ws.Write("src/" + n, "content-" + n);
            return Item(src, Path.Combine(dest, n), size: new FileInfo(src).Length);
        }).ToArray();
        return service.Begin(OperationJournalKind.Copy, dest, items, items.Sum(i => i.Size));
    }

    [Fact]
    public void Journal_BeginSaveLoad_RoundTripsMetadata_AndWritesAtomically()
    {
        using var ws = new TempWorkspace("journal-roundtrip");
        string opsDir = OpsDir(ws);
        var service = new OperationJournalService(opsDir);
        string dest = ws.Dir("dest");
        var items = new List<OperationJournalItem>
        {
            Item(ws.PathOf("src/a.txt"), Path.Combine(dest, "a.txt"), size: 11),
            Item(ws.PathOf("src/b.txt"), Path.Combine(dest, "b.txt"), status: OperationJournalItemStatus.Skipped, size: 7),
        };

        var journal = service.Begin(OperationJournalKind.Copy, dest, items, totalBytes: 18);

        Assert.True(OperationJournalService.IsValidId(journal.Id));
        string path = service.JournalPath(journal.Id);
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
        Assert.Equal(OperationJournalKind.Copy, journal.Kind);
        Assert.Equal(OperationJournalStatus.InProgress, journal.Status);
        Assert.Equal(dest, journal.DestinationDirectory);
        Assert.Equal(18, journal.TotalBytes);
        Assert.Equal(1, journal.PendingCount);
        Assert.Equal(1, journal.Skipped);
        Assert.NotEqual(default, journal.CreatedAtUtc);
        Assert.NotEqual(default, journal.UpdatedAtUtc);

        var loaded = service.Load(journal.Id);
        Assert.NotNull(loaded);
        Assert.Equal(journal.Id, loaded!.Id);
        Assert.Equal(OperationJournalKind.Copy, loaded.Kind);
        Assert.Equal(dest, loaded.DestinationDirectory);
        Assert.Equal(18, loaded.TotalBytes);
        Assert.Equal(2, loaded.Items.Count);
        Assert.Equal(OperationJournalItemStatus.Pending, loaded.Items[0].Status);
        Assert.Equal(OperationJournalItemStatus.Skipped, loaded.Items[1].Status);
        Assert.Equal(1, loaded.Skipped);

        string json = File.ReadAllText(path);
        Assert.Contains("a.txt", json);
        Assert.Single(service.LoadAll());
        Assert.Single(service.LoadIncomplete());
        Assert.Equal(Path.Combine(opsDir, journal.Id + ".json"), path);
        Assert.Contains("ops", service.DirectoryPath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Journal_DefaultDirectory_IsUnderLocalAppData_AndConfigurableDirectoryWins()
    {
        string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Awaf", "ops");
        Assert.Equal(Path.TrimEndingDirectorySeparator(expected), Path.TrimEndingDirectorySeparator(OperationJournalService.DefaultDirectory));
        Assert.Equal(Path.TrimEndingDirectorySeparator(expected), Path.TrimEndingDirectorySeparator(new OperationJournalService().DirectoryPath));

        using var ws = new TempWorkspace("journal-dir");
        string custom = ws.PathOf("custom/ops");
        var service = new OperationJournalService(custom);
        Assert.Equal(Path.GetFullPath(custom), service.DirectoryPath);
    }

    [Fact]
    public void Journal_CorruptUnsupportedAndOversizedFiles_AreIgnoredSafely()
    {
        using var ws = new TempWorkspace("journal-corrupt");
        string opsDir = OpsDir(ws);
        var service = new OperationJournalService(opsDir);
        var valid = BeginCopy(service, ws, "keep.txt");

        File.WriteAllText(Path.Combine(opsDir, "corrupt.json"), "{ not valid json");
        File.WriteAllText(Path.Combine(opsDir, "schema.json"), "{\"SchemaVersion\":99,\"Id\":\"schema\",\"Items\":[]}");
        File.WriteAllText(Path.Combine(opsDir, "empty.json"), "{\"SchemaVersion\":1,\"Id\":\"empty\",\"Items\":[]}");
        File.WriteAllText(Path.Combine(opsDir, "oversized.json"), "{\"SchemaVersion\":1,\"Id\":\"oversized\",\"Padding\":\"" + new string('x', OperationJournalService.MaxJournalBytes + 64) + "\"}");
        File.WriteAllText(Path.Combine(opsDir, "bad..id.json"), "{}");
        File.WriteAllText(service.JournalPath(valid.Id) + ".tmp", "stale temp");

        Assert.Null(service.Load("corrupt"));
        Assert.Null(service.Load("schema"));
        Assert.Null(service.Load("empty"));
        Assert.Null(service.Load("oversized"));
        Assert.Null(service.Load("bad..id"));
        Assert.Null(service.Load("missing"));
        Assert.Null(service.Load("../escape"));

        var all = service.LoadAll();
        Assert.Single(all);
        Assert.Equal(valid.Id, all[0].Id);
        Assert.False(File.Exists(service.JournalPath(valid.Id) + ".tmp"));
        Assert.Single(service.LoadIncomplete());
    }

    [Fact]
    public async Task Copy_WithJournal_RecordsCompletionAndCleansUpJournalOnSuccess()
    {
        using var ws = new TempWorkspace("journal-copy-success");
        string opsDir = OpsDir(ws);
        var service = new OperationJournalService(opsDir);
        string a = ws.Write("src/a.txt", "alpha");
        string b = ws.Write("src/b.txt", "beta");
        string dest = ws.Dir("dest");
        var ops = new FileOperationService(service);

        var result = await ops.CopyAsync([a, b], dest);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(dest, "a.txt")));
        Assert.Equal("beta", File.ReadAllText(Path.Combine(dest, "b.txt")));
        Assert.Empty(service.LoadIncomplete());
        Assert.Empty(service.LoadAll());
        Assert.False(Directory.Exists(opsDir) && Directory.EnumerateFiles(opsDir, "*.json").Any());
        Assert.Empty(Directory.EnumerateFiles(dest, ".awaf-copy-*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Copy_Cancellation_LeavesCancelledJournal_AndResumeCopiesOnlyRemaining()
    {
        using var ws = new TempWorkspace("journal-copy-cancel");
        string opsDir = OpsDir(ws);
        var service = new OperationJournalService(opsDir);
        // 25 files: the progress tracker always reports at completed == 24 (multiple of 24), making cancellation deterministic.
        string[] sources = Enumerable.Range(0, 25)
            .Select(i => ws.Write($"src/f{i:00}.txt", "content-" + i))
            .ToArray();
        string dest = ws.Dir("dest");
        var ops = new FileOperationService(service);
        using var cts = new CancellationTokenSource();
        var progress = new InlineProgress(p =>
        {
            if (p.Completed >= 24) cts.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ops.CopyAsync(sources, dest, progress, cts.Token));

        var journals = service.LoadIncomplete();
        var journal = Assert.Single(journals);
        Assert.Equal(OperationJournalStatus.Cancelled, journal.Status);
        Assert.Equal(OperationJournalKind.Copy, journal.Kind);
        Assert.Equal(25, journal.Items.Count);
        Assert.Equal(24, journal.CompletedCount);
        Assert.Equal(1, journal.PendingCount);
        Assert.Equal(OperationJournalItemStatus.Completed, journal.Items[0].Status);
        Assert.Equal(OperationJournalItemStatus.Pending, journal.Items[24].Status);
        Assert.True(File.Exists(Path.Combine(dest, "f00.txt")));
        Assert.False(File.Exists(Path.Combine(dest, "f24.txt")));
        Assert.True(journal.TotalBytes > 0);

        // Prove completed destinations are skipped on resume rather than overwritten.
        File.WriteAllText(Path.Combine(dest, "f00.txt"), "MARKER");

        var resumed = await service.ResumeAsync(journal);
        Assert.NotNull(resumed);
        Assert.True(resumed!.Succeeded, string.Join("; ", resumed.Errors));
        Assert.Equal("MARKER", File.ReadAllText(Path.Combine(dest, "f00.txt")));
        for (int i = 1; i < 25; i++)
            Assert.Equal("content-" + i, File.ReadAllText(Path.Combine(dest, $"f{i:00}.txt")));
        Assert.Empty(service.LoadIncomplete());
        Assert.False(File.Exists(service.JournalPath(journal.Id)));
    }

    [Fact]
    public async Task Copy_FailureAfterFirstItem_LeavesFailedJournal_AndResumeSkipsAlreadyMaterialisedDestination()
    {
        using var ws = new TempWorkspace("journal-copy-fail");
        string opsDir = OpsDir(ws);
        var service = new OperationJournalService(opsDir);
        string[] sources = Enumerable.Range(0, 25)
            .Select(i => ws.Write($"src/f{i:00}.txt", "content-" + i))
            .ToArray();
        string dest = ws.Dir("dest");
        var ops = new FileOperationService(service);
        var progress = new InlineProgress(p =>
        {
            if (p.Completed >= 24) throw new InvalidOperationException("simulated failure");
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => ops.CopyAsync(sources, dest, progress));

        var journal = Assert.Single(service.LoadIncomplete());
        Assert.Equal(OperationJournalStatus.Failed, journal.Status);
        Assert.NotNull(journal.Error);
        Assert.Contains("simulated failure", journal.Error);
        Assert.Equal(23, journal.CompletedCount);
        Assert.Equal(2, journal.PendingCount);
        Assert.Equal(OperationJournalItemStatus.Pending, journal.Items[23].Status);
        Assert.Equal(OperationJournalItemStatus.Pending, journal.Items[24].Status);
        string dest23 = Path.Combine(dest, "f23.txt");
        Assert.True(File.Exists(dest23));

        // Destination f23.txt has identical length/time, so resume treats it as completed and preserves its content.
        string marker = new string('X', (int)new FileInfo(sources[23]).Length);
        File.WriteAllText(dest23, marker);
        File.SetLastWriteTimeUtc(dest23, File.GetLastWriteTimeUtc(sources[23]));
        var resumed = await service.ResumeAsync(journal);
        Assert.NotNull(resumed);
        Assert.True(resumed!.Succeeded, string.Join("; ", resumed.Errors));
        Assert.Equal(marker, File.ReadAllText(dest23));
        Assert.Equal("content-24", File.ReadAllText(Path.Combine(dest, "f24.txt")));
        Assert.Empty(service.LoadIncomplete());
    }

    [Fact]
    public async Task Resume_SimulatedCrashAfterNItems_CopiesOnlyRemaining_AndCleansPartLeftovers()
    {
        using var ws = new TempWorkspace("journal-resume-crash");
        string opsDir = OpsDir(ws);
        var service = new OperationJournalService(opsDir);
        string dest = ws.Dir("dest");
        string src1 = ws.Write("src/one.txt", "one");
        string src2 = ws.Write("src/two.txt", "two");
        string src3 = ws.Write("src/three.txt", "three");
        string dst1 = Path.Combine(dest, "one.txt");
        string dst2 = Path.Combine(dest, "two.txt");
        string dst3 = Path.Combine(dest, "three.txt");
        File.Copy(src1, dst1);
        File.SetLastWriteTime(dst1, File.GetLastWriteTime(src1));
        File.Copy(src2, dst2);
        File.SetLastWriteTime(dst2, File.GetLastWriteTime(src2));
        File.WriteAllText(dst1, "DONE");
        string trackedPart = Path.Combine(dest, ".awaf-copy-tracked.part");
        string stalePart = Path.Combine(dest, "nested", ".awaf-copy-stale.part");
        Directory.CreateDirectory(Path.GetDirectoryName(stalePart)!);
        File.WriteAllText(trackedPart, "partial");
        File.WriteAllText(stalePart, "partial");

        var journal = service.Begin(OperationJournalKind.Copy, dest,
        [
            Item(src1, dst1, size: new FileInfo(src1).Length, status: OperationJournalItemStatus.Completed),
            Item(src2, dst2, size: new FileInfo(src2).Length, status: OperationJournalItemStatus.Completed),
            Item(src3, dst3, size: new FileInfo(src3).Length),
        ], totalBytes: 3 + 3 + 5);
        service.RecordTempFile(journal, trackedPart);

        var loaded = Assert.Single(service.LoadIncomplete());
        Assert.Equal(1, loaded.PendingCount);
        var resumed = await service.ResumeAsync(loaded);

        Assert.NotNull(resumed);
        Assert.True(resumed!.Succeeded, string.Join("; ", resumed.Errors));
        Assert.Equal("DONE", File.ReadAllText(dst1)); // completed destination untouched
        Assert.Equal("two", File.ReadAllText(dst2));
        Assert.Equal("three", File.ReadAllText(dst3));
        Assert.False(File.Exists(trackedPart));
        Assert.False(File.Exists(stalePart));
        Assert.Empty(service.LoadIncomplete());
        Assert.False(File.Exists(service.JournalPath(journal.Id)));
    }

    [Fact]
    public async Task Resume_PendingDestinationAlreadyMatchesSource_IsMarkedCompletedWithoutOverwrite()
    {
        using var ws = new TempWorkspace("journal-resume-materialised");
        var service = new OperationJournalService(OpsDir(ws));
        string dest = ws.Dir("dest");
        string src = ws.Write("src/a.txt", "source-content");
        string dst = Path.Combine(dest, "a.txt");
        File.WriteAllText(dst, "DEST-CONTENT!!");
        File.SetLastWriteTimeUtc(dst, File.GetLastWriteTimeUtc(src));

        var journal = service.Begin(OperationJournalKind.Copy, dest,
        [
            Item(src, dst, size: new FileInfo(src).Length),
        ], new FileInfo(src).Length);

        var resumed = await service.ResumeAsync(journal);

        Assert.NotNull(resumed);
        Assert.True(resumed!.Succeeded, string.Join("; ", resumed.Errors));
        Assert.Equal("DEST-CONTENT!!", File.ReadAllText(dst));
        Assert.Empty(service.LoadIncomplete());
        Assert.False(File.Exists(service.JournalPath(journal.Id)));
    }

    [Fact]
    public async Task Resume_Conflict_RespectsSkipReplaceAndRenameDecisions()
    {
        using var ws = new TempWorkspace("journal-resume-conflict");
        var service = new OperationJournalService(OpsDir(ws));
        string dest = ws.Dir("dest");

        // Skip
        string srcSkip = ws.Write("src/a.txt", "new-a");
        string dstSkip = ws.Write("dest/a.txt", "old-a");
        File.SetLastWriteTimeUtc(dstSkip, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var skipJournal = service.Begin(OperationJournalKind.Copy, dest, [Item(srcSkip, dstSkip)]);
        var skipResult = await service.ResumeAsync(skipJournal, conflictResolver: (_, _) => Task.FromResult(FileConflictDecision.Skip));
        Assert.NotNull(skipResult);
        Assert.True(skipResult!.Succeeded);
        Assert.Equal(1, skipResult.Skipped);
        Assert.Equal("old-a", File.ReadAllText(dstSkip));
        Assert.False(File.Exists(service.JournalPath(skipJournal.Id)));

        // Replace
        string srcReplace = ws.Write("src/b.txt", "new-b");
        string dstReplace = ws.Write("dest/b.txt", "old-b");
        File.SetLastWriteTimeUtc(dstReplace, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var replaceJournal = service.Begin(OperationJournalKind.Copy, dest, [Item(srcReplace, dstReplace)]);
        var replaceResult = await service.ResumeAsync(replaceJournal, conflictResolver: (_, _) => Task.FromResult(FileConflictDecision.Replace));
        Assert.NotNull(replaceResult);
        Assert.True(replaceResult!.Succeeded, string.Join("; ", replaceResult.Errors));
        Assert.Equal("new-b", File.ReadAllText(dstReplace));
        Assert.False(File.Exists(service.JournalPath(replaceJournal.Id)));

        // Rename
        string srcRename = ws.Write("src/c.txt", "new-c");
        string dstRename = ws.Write("dest/c.txt", "old-c");
        File.SetLastWriteTimeUtc(dstRename, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var renameJournal = service.Begin(OperationJournalKind.Copy, dest, [Item(srcRename, dstRename)]);
        var renameResult = await service.ResumeAsync(renameJournal, conflictResolver: (_, _) => Task.FromResult(FileConflictDecision.Rename));
        Assert.NotNull(renameResult);
        Assert.True(renameResult!.Succeeded, string.Join("; ", renameResult.Errors));
        Assert.Equal("old-c", File.ReadAllText(dstRename));
        Assert.Equal("new-c", File.ReadAllText(Path.Combine(dest, "c - Copy.txt")));
        Assert.False(File.Exists(service.JournalPath(renameJournal.Id)));
    }

    [Fact]
    public void Discard_RemovesJournalAndCleansTrackedAndScannedPartFiles()
    {
        using var ws = new TempWorkspace("journal-discard");
        var service = new OperationJournalService(OpsDir(ws));
        var journal = BeginCopy(service, ws, "a.txt", "b.txt");
        string dest = journal.DestinationDirectory;
        string tracked = Path.Combine(dest, ".awaf-copy-tracked.part");
        string stale = Path.Combine(dest, "sub", ".awaf-copy-stale.part");
        Directory.CreateDirectory(Path.GetDirectoryName(stale)!);
        File.WriteAllText(tracked, "x");
        File.WriteAllText(stale, "y");
        service.RecordTempFile(journal, tracked);
        Assert.True(File.Exists(service.JournalPath(journal.Id)));

        var result = service.Discard(journal.Id);

        Assert.True(result.JournalDeleted);
        Assert.Equal(2, result.TempFilesRemoved);
        Assert.Empty(result.Errors);
        Assert.False(File.Exists(service.JournalPath(journal.Id)));
        Assert.False(File.Exists(tracked));
        Assert.False(File.Exists(stale));
        Assert.Empty(service.LoadIncomplete());

        var missing = service.Discard("missing");
        Assert.False(missing.JournalDeleted);
        Assert.Equal(0, missing.TempFilesRemoved);
        Assert.False(service.Discard("../bad").JournalDeleted);
    }

    [Fact]
    public async Task Move_CancellationLeavesResumableJournal_AndResumeMovesRemaining()
    {
        using var ws = new TempWorkspace("journal-move-cancel");
        var service = new OperationJournalService(OpsDir(ws));
        string a = ws.Write("src/a.txt", "alpha");
        string b = ws.Write("src/b.txt", "beta");
        string dest = ws.Dir("dest");
        var ops = new FileOperationService(service);
        using var cts = new CancellationTokenSource();
        var progress = new InlineProgress(p =>
        {
            if (p.Completed >= 1) cts.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ops.MoveAsync([a, b], dest, progress, cts.Token));

        var journal = Assert.Single(service.LoadIncomplete());
        Assert.Equal(OperationJournalKind.Move, journal.Kind);
        Assert.Equal(OperationJournalStatus.Cancelled, journal.Status);
        Assert.Equal(OperationJournalItemStatus.Completed, journal.Items[0].Status);
        Assert.Equal(OperationJournalItemStatus.Pending, journal.Items[1].Status);
        Assert.False(File.Exists(a));
        Assert.True(File.Exists(Path.Combine(dest, "a.txt")));
        Assert.True(File.Exists(b));
        Assert.False(File.Exists(Path.Combine(dest, "b.txt")));

        var resumed = await service.ResumeAsync(journal);
        Assert.NotNull(resumed);
        Assert.True(resumed!.Succeeded, string.Join("; ", resumed.Errors));
        Assert.False(File.Exists(b));
        Assert.Equal("beta", File.ReadAllText(Path.Combine(dest, "b.txt")));
        Assert.Empty(service.LoadIncomplete());
    }

    [Fact]
    public async Task Move_WithJournal_CleansUpJournalOnCompletion()
    {
        using var ws = new TempWorkspace("journal-move-success");
        var service = new OperationJournalService(OpsDir(ws));
        string a = ws.Write("src/a.txt", "alpha");
        string dest = ws.Dir("dest");
        var ops = new FileOperationService(service);

        var result = await ops.MoveAsync([a], dest);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.True(File.Exists(Path.Combine(dest, "a.txt")));
        Assert.Empty(service.LoadAll());
    }

    [Fact]
    public async Task Store_LoadsIncompleteJournals_ResumesDiscards_AndAnnouncesNotice()
    {
        using var ws = new TempWorkspace("journal-store");
        string opsDir = ws.Dir("profile/ops");
        string settingsPath = ws.PathOf("profile/settings.json");
        var service = new OperationJournalService(opsDir);
        string src = ws.Write("src/a.txt", "alpha");
        string dest = ws.Dir("dest");
        string dst = Path.Combine(dest, "a.txt");
        var journal = service.Begin(OperationJournalKind.Copy, dest, [Item(src, dst, size: 5)], 5);

        using var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false,
            indexDirectory: ws.Dir("profile/index"), operationsDirectory: opsDir);
        var loaded = Assert.Single(store.OperationJournalSnapshots);
        Assert.Equal(journal.Id, loaded.Id);
        Assert.True(store.HasPendingOperationJournals);
        Assert.Equal(opsDir, store.OperationJournalDirectory);

        var resumed = await store.ResumeOperationJournalAsync(journal.Id);
        Assert.NotNull(resumed);
        Assert.True(resumed!.Succeeded, string.Join("; ", resumed.Errors));
        Assert.Equal("alpha", File.ReadAllText(dst));
        Assert.Empty(store.OperationJournalSnapshots);
        Assert.False(store.HasPendingOperationJournals);
        Assert.Empty(service.LoadIncomplete());

        // Prepare another incomplete journal with a leftover .part file and verify startup notice + discard.
        string src2 = ws.Write("src/b.txt", "beta");
        string dst2 = Path.Combine(dest, "b.txt");
        var second = service.Begin(OperationJournalKind.Copy, dest, [Item(src2, dst2, size: 4)], 4);
        string part = Path.Combine(dest, ".awaf-copy-leftover.part");
        File.WriteAllText(part, "partial");
        service.RecordTempFile(second, part);

        using var next = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false,
            indexDirectory: ws.Dir("profile/index2"), operationsDirectory: opsDir);
        Assert.Single(next.OperationJournalSnapshots);
        next.Start();
        var notice = next.Notice.Peek();
        Assert.NotNull(notice);
        Assert.Equal(NoticeKind.Warning, notice!.Kind);
        Assert.Contains("未完成的操作", notice.Text);
        Assert.Equal("恢复", notice.ActionLabel);

        Assert.True(next.DiscardOperationJournal(second.Id));
        Assert.Empty(next.OperationJournalSnapshots);
        Assert.False(File.Exists(service.JournalPath(second.Id)));
        Assert.False(File.Exists(part));
    }

    [Fact]
    public void Store_DefaultOperationsDirectory_DerivesFromSettingsProfile_AndDisablesWithoutPersist()
    {
        using var ws = new TempWorkspace("journal-store-dir");
        string settingsPath = ws.PathOf("profile/settings.json");
        using var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false,
            indexDirectory: ws.Dir("profile/index"));
        Assert.Equal(Path.GetFullPath(ws.PathOf("profile/ops")), store.OperationJournalDirectory);

        using var disabled = new AwafStore(persist: false, settingsPath: settingsPath, restoreSession: false, autoLoad: false,
            indexDirectory: ws.Dir("profile/index2"));
        Assert.Null(disabled.OperationJournalDirectory);
        Assert.Null(disabled.OperationJournalsForTests);

        string explicitDir = ws.PathOf("explicit-ops");
        using var enabled = new AwafStore(persist: false, settingsPath: settingsPath, restoreSession: false, autoLoad: false,
            indexDirectory: ws.Dir("profile/index3"), operationsDirectory: explicitDir);
        Assert.Equal(Path.GetFullPath(explicitDir), enabled.OperationJournalDirectory);
    }

    sealed class InlineProgress(Action<FileOperationProgress> report) : IProgress<FileOperationProgress>
    {
        public void Report(FileOperationProgress value) => report(value);
    }
}
