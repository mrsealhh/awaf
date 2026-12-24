using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class OperationQueueTests
{
    static async Task<AwafStore> OpenStoreAsync(TempWorkspace ws, string folder)
    {
        var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        await store.NavigateAsync(folder);
        await TempWorkspace.WaitAsync(() =>
            !store.Listing.Peek().Loading &&
            store.Listing.Peek().LoadedAt != DateTime.MinValue &&
            string.Equals(store.Listing.Peek().Path, Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase));
        return store;
    }

    static async Task<bool> WaitUntilAsync(Func<bool> condition, int timeoutMs = 7000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
            await Task.Delay(5);
        return condition();
    }

    static void SpinWaitFor(Func<bool> condition, int timeoutMs = 5000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
            Thread.Sleep(1);
        Assert.True(condition(), "condition was not met before timeout");
    }

    static byte[] MakeLargeBytes(int size, int seed)
    {
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        return data;
    }

    sealed class InlineProgress(Action<FileOperationProgress> report) : IProgress<FileOperationProgress>
    {
        public void Report(FileOperationProgress value) => report(value);
    }

    static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    static string Sha256File(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    // ---- Pause gate -------------------------------------------------------------------------------------

    [Fact]
    public async Task PauseGate_BlocksMultipleWaiters_AndResumeReleasesAll()
    {
        var gate = new OperationPauseGate();
        Assert.False(gate.IsPaused);
        Assert.False(gate.Resume());

        Assert.True(gate.Pause());
        Assert.False(gate.Pause()); // idempotent while paused
        Assert.True(gate.IsPaused);

        int released = 0;
        var waiters = Enumerable.Range(0, 3)
            .Select(_ => Task.Run(() =>
            {
                gate.WaitIfPaused();
                Interlocked.Increment(ref released);
            }))
            .ToList();
        var asyncWaiter = Task.Run(async () =>
        {
            await gate.WaitIfPausedAsync();
            Interlocked.Increment(ref released);
        });

        await Task.Delay(90);
        Assert.Equal(0, Volatile.Read(ref released));
        Assert.All(waiters, w => Assert.False(w.IsCompleted));

        Assert.True(gate.Resume());
        Assert.False(gate.IsPaused);
        Assert.False(gate.Resume()); // already resumed
        await Task.WhenAll(waiters.Append(asyncWaiter)).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(4, Volatile.Read(ref released));

        // Pass-through when not paused.
        gate.WaitIfPaused();
        await gate.WaitIfPausedAsync();

        // A second pause cycle blocks again and releases independently.
        Assert.True(gate.Pause());
        var secondReleased = 0;
        var secondWaiter = Task.Run(() =>
        {
            gate.WaitIfPaused();
            Interlocked.Increment(ref secondReleased);
        });
        await Task.Delay(70);
        Assert.Equal(0, Volatile.Read(ref secondReleased));
        Assert.True(gate.Resume());
        await secondWaiter.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, Volatile.Read(ref secondReleased));
    }

    [Fact]
    public async Task PauseGate_Toggle_TracksState_AndCancelWhilePausedThrowsPromptly()
    {
        var gate = new OperationPauseGate();
        Assert.True(gate.Toggle());
        Assert.True(gate.IsPaused);
        Assert.False(gate.Toggle());
        Assert.False(gate.IsPaused);

        Assert.True(gate.Pause());
        using var cts = new CancellationTokenSource();
        var syncWaiter = Task.Run(() =>
        {
            try
            {
                gate.WaitIfPaused(cts.Token);
                return false;
            }
            catch (OperationCanceledException)
            {
                return true;
            }
        });
        var asyncWaiter = Task.Run(async () =>
        {
            try
            {
                await gate.WaitIfPausedAsync(cts.Token);
                return false;
            }
            catch (OperationCanceledException)
            {
                return true;
            }
        });

        await Task.Delay(80);
        Assert.False(syncWaiter.IsCompleted);
        Assert.False(asyncWaiter.IsCompleted);

        var sw = Stopwatch.StartNew();
        cts.Cancel();
        bool[] outcomes = await Task.WhenAll(syncWaiter, asyncWaiter).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(sw.ElapsedMilliseconds < 2000, $"cancellation took {sw.ElapsedMilliseconds}ms");
        Assert.All(outcomes, Assert.True);
        Assert.True(gate.IsPaused); // cancellation does not silently resume the gate

        gate.Resume();
        using var preCanceled = new CancellationTokenSource();
        preCanceled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => gate.WaitIfPaused(preCanceled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await gate.WaitIfPausedAsync(preCanceled.Token));
    }

    // ---- Pausable core operations -----------------------------------------------------------------------

    [Fact]
    public async Task Copy_WithPauseGate_StopsDiskProgress_AndResumesExactContent()
    {
        using var ws = new TempWorkspace("gate-copy");
        byte[] data = MakeLargeBytes(64 * 1024 * 1024, 7);
        string source = ws.WriteBytes("src/big.bin", data);
        string dest = ws.Dir("dest");
        string target = Path.Combine(dest, "big.bin");
        var gate = new OperationPauseGate();
        var progress = new List<FileOperationProgress>();
        var ops = new FileOperationService();

        var copyTask = ops.CopyAsync([source], dest, new InlineProgress(p =>
        {
            lock (progress) progress.Add(p);
        }), CancellationToken.None, gate);

        SpinWaitFor(() => File.Exists(target) && new FileInfo(target).Length > 0 && !copyTask.IsCompleted);
        Assert.True(gate.Pause());
        Assert.True(gate.IsPaused);

        await Task.Delay(140);
        long lengthAtPause = new FileInfo(target).Length;
        int progressAtPause;
        lock (progress) progressAtPause = progress.Count;
        await Task.Delay(240);
        long lengthLater = new FileInfo(target).Length;
        int progressLater;
        lock (progress) progressLater = progress.Count;

        Assert.Equal(lengthAtPause, lengthLater);
        Assert.Equal(progressAtPause, progressLater);
        Assert.True(lengthLater < data.Length, $"copy finished before pausing: {lengthLater}/{data.Length}");
        Assert.False(copyTask.IsCompleted);

        Assert.True(gate.Resume());
        var result = await copyTask.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Single(result.Items);
        Assert.Equal(data.Length, new FileInfo(target).Length);
        Assert.Equal(Sha256(data), Sha256File(target));
        Assert.False(gate.IsPaused);
    }

    [Fact]
    public async Task Copy_CancelWhilePaused_ThrowsPromptly_AndRemovesPartialTarget()
    {
        using var ws = new TempWorkspace("gate-cancel");
        byte[] data = MakeLargeBytes(48 * 1024 * 1024, 11);
        string source = ws.WriteBytes("src/big.bin", data);
        string dest = ws.Dir("dest");
        string target = Path.Combine(dest, "big.bin");
        var gate = new OperationPauseGate();
        using var cts = new CancellationTokenSource();
        var ops = new FileOperationService();

        var copyTask = ops.CopyAsync([source], dest, null, cts.Token, gate);
        SpinWaitFor(() => File.Exists(target) && new FileInfo(target).Length > 0 && !copyTask.IsCompleted);

        Assert.True(gate.Pause());
        await Task.Delay(110);
        long pausedLength = new FileInfo(target).Length;
        Assert.True(pausedLength < data.Length);
        await Task.Delay(120);
        Assert.Equal(pausedLength, new FileInfo(target).Length);

        var sw = Stopwatch.StartNew();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => copyTask.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(sw.ElapsedMilliseconds < 2500, $"cancel took {sw.ElapsedMilliseconds}ms");

        Assert.False(File.Exists(target));
        Assert.Empty(Directory.EnumerateFileSystemEntries(dest));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ExtractZip_WithPausedGate_WaitsWithoutWriting_ThenResumes()
    {
        using var ws = new TempWorkspace("gate-extract");
        string zip = ws.PathOf("pack.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var (name, content) in new[] { ("a.txt", "alpha"), ("sub/b.txt", "beta") })
            {
                var entry = archive.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        }
        string dest = ws.PathOf("out/extracted");
        var gate = new OperationPauseGate();
        Assert.True(gate.Pause());

        var extractTask = ArchiveService.ExtractZipAsync(zip, dest, options: null, progress: null, gate: gate);
        await Task.Delay(160);
        Assert.False(extractTask.IsCompleted);
        Assert.False(Directory.Exists(dest));

        gate.Resume();
        var result = await extractTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(2, result.FilesExtracted);
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(dest, "a.txt")));
        Assert.Equal("beta", File.ReadAllText(Path.Combine(dest, "sub", "b.txt")));
    }

    [Fact]
    public async Task ExtractZip_CancelWhilePaused_ThrowsAndLeavesNoFiles()
    {
        using var ws = new TempWorkspace("gate-extract-cancel");
        string zip = ws.PathOf("pack.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("a.txt");
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write("alpha");
        }
        string dest = ws.PathOf("out/cancelled");
        var gate = new OperationPauseGate();
        gate.Pause();
        using var cts = new CancellationTokenSource();
        var task = ArchiveService.ExtractZipAsync(zip, dest, options: null, progress: null, gate: gate, ct: cts.Token);
        await Task.Delay(80);
        Assert.False(task.IsCompleted);

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.False(Directory.Exists(dest));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task MoveAndDelete_WithPausedGate_WaitBeforeTouchingFiles_ThenComplete()
    {
        using var ws = new TempWorkspace("gate-move-delete");
        string source = ws.Write("src/note.txt", "move me");
        string dest = ws.Dir("dest");
        var ops = new FileOperationService();

        var moveGate = new OperationPauseGate();
        Assert.True(moveGate.Pause());
        var moveTask = ops.MoveAsync([source], dest, progress: null, ct: default, gate: moveGate);
        await Task.Delay(100);
        Assert.False(moveTask.IsCompleted);
        Assert.True(File.Exists(source));
        Assert.False(File.Exists(Path.Combine(dest, "note.txt")));

        moveGate.Resume();
        var moved = await moveTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(moved.Succeeded, string.Join("; ", moved.Errors));
        string target = Path.Combine(dest, "note.txt");
        Assert.False(File.Exists(source));
        Assert.Equal("move me", File.ReadAllText(target));

        var deleteGate = new OperationPauseGate();
        Assert.True(deleteGate.Pause());
        var deleteTask = ops.DeletePermanentAsync([target], progress: null, ct: default, gate: deleteGate);
        await Task.Delay(100);
        Assert.False(deleteTask.IsCompleted);
        Assert.True(File.Exists(target));

        deleteGate.Resume();
        var deleted = await deleteTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(deleted.Succeeded, string.Join("; ", deleted.Errors));
        Assert.False(File.Exists(target));
    }

    // ---- Store queue lifecycle --------------------------------------------------------------------------

    [Fact]
    public async Task Store_SerializesPasteTasks_CancelsQueuedBeforeStart_AndCompletesFirst()
    {
        using var ws = new TempWorkspace("queue-serialize");
        string data = ws.Dir("profile/data");
        string dest = ws.Dir("profile/dest");
        ws.Write("profile/data/a.txt", "alpha");
        ws.Write("profile/data/b.txt", "beta");

        using var store = await OpenStoreAsync(ws, data);
        Assert.Equal(1, store.MaxConcurrentTasks);
        store.SelectAll();
        Assert.Equal(2, store.SelectionCount);
        store.CopySelection(false);
        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && string.Equals(store.Listing.Peek().Path, dest, StringComparison.OrdinalIgnoreCase));

        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.TaskStartObserver = async (task, ct) =>
        {
            if (task.Id == 1) await releaseFirst.Task.WaitAsync(ct);
        };

        Task paste1 = store.PasteAsync();
        Assert.True(await WaitUntilAsync(() => store.ActiveTasks.Count == 1 && store.ActiveTasks[0].Status == OperationTaskStatus.Running));
        Task paste2 = store.PasteAsync();

        var active = store.ActiveTasks;
        Assert.Equal(2, active.Count);
        var first = active.Single(t => t.Id == 1);
        var second = active.Single(t => t.Id == 2);
        Assert.Equal(OperationTaskStatus.Running, first.Status);
        Assert.Equal(OperationTaskStatus.Queued, second.Status);
        Assert.Equal(1, store.RunningTaskCount);
        Assert.Equal(1, store.QueuedTaskCount);
        Assert.False(store.PauseTask(second.Id));
        Assert.False(store.ResumeTask(second.Id));
        Assert.Empty(Directory.EnumerateFileSystemEntries(dest));

        Assert.True(store.CancelTask(second.Id));
        Assert.False(store.CancelTask(second.Id));
        await paste2.WaitAsync(TimeSpan.FromSeconds(2));

        var cancelled = store.TaskHistory.Single(t => t.Id == second.Id);
        Assert.Equal(OperationTaskStatus.Cancelled, cancelled.Status);
        Assert.Contains("排队", cancelled.Summary);
        Assert.NotNull(cancelled.FinishedAt);
        Assert.Single(store.ActiveTasks);
        Assert.Empty(Directory.EnumerateFileSystemEntries(dest));

        releaseFirst.TrySetResult();
        await paste1.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(await WaitUntilAsync(() => store.ActiveTasks.Count == 0 && store.TaskHistory.Any(t => t.Id == 1 && t.Status == OperationTaskStatus.Completed)));
        var completed = store.TaskHistory.Single(t => t.Id == 1);
        Assert.Equal("复制", completed.KindLabel);
        Assert.Equal(2, completed.Completed);
        Assert.Equal(2, completed.Total);
        Assert.Empty(completed.Errors);
        Assert.NotNull(completed.StartedAt);
        Assert.NotNull(completed.FinishedAt);
        Assert.True(completed.Duration >= TimeSpan.Zero);
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(dest, "a.txt")));
        Assert.Equal("beta", File.ReadAllText(Path.Combine(dest, "b.txt")));
    }

    [Fact]
    public async Task Store_PauseResumeActivePaste_StopsDiskIo_AndCompletes()
    {
        using var ws = new TempWorkspace("queue-pause-copy");
        string data = ws.Dir("profile/data");
        string dest = ws.Dir("profile/dest");
        byte[] bytes = MakeLargeBytes(48 * 1024 * 1024, 19);
        string source = ws.WriteBytes("profile/data/big.bin", bytes);
        string target = Path.Combine(dest, "big.bin");

        using var store = await OpenStoreAsync(ws, data);
        Assert.True(store.SelectPath(source));
        store.CopySelection(false);
        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && string.Equals(store.Listing.Peek().Path, dest, StringComparison.OrdinalIgnoreCase));

        Task paste = store.PasteAsync();
        SpinWaitFor(() => File.Exists(target) && new FileInfo(target).Length > 0 && !paste.IsCompleted);
        var task = store.ActiveTasks.Single();
        Assert.Equal(OperationTaskStatus.Running, task.Status);

        Assert.True(store.PauseTask(task.Id));
        Assert.Equal(OperationTaskStatus.Paused, store.ActiveTasks.Single().Status);
        Assert.True(task.Gate.IsPaused);
        Assert.False(store.PauseTask(task.Id));

        await Task.Delay(140);
        long pausedLength = new FileInfo(target).Length;
        await Task.Delay(240);
        Assert.Equal(pausedLength, new FileInfo(target).Length);
        Assert.True(pausedLength < bytes.Length, $"copy finished before pause: {pausedLength}/{bytes.Length}");
        Assert.False(paste.IsCompleted);

        Assert.True(store.ResumeTask(task.Id));
        Assert.Equal(OperationTaskStatus.Running, store.ActiveTasks.Single().Status);
        Assert.False(store.ResumeTask(task.Id));

        await paste.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(await WaitUntilAsync(() => store.ActiveTasks.Count == 0 && store.TaskHistory.Any(t => t.Id == task.Id && t.Status == OperationTaskStatus.Completed)));
        Assert.Equal(bytes.Length, new FileInfo(target).Length);
        Assert.Equal(Sha256(bytes), Sha256File(target));
        var history = store.TaskHistory.Single(t => t.Id == task.Id);
        Assert.Equal(OperationTaskStatus.Completed, history.Status);
        Assert.False(store.PauseTask(task.Id));
        Assert.False(store.ResumeTask(task.Id));
    }

    [Fact]
    public async Task Store_CancelPausedActiveTask_WakesAndAdvancesQueueToNextTask()
    {
        using var ws = new TempWorkspace("queue-cancel-paused");
        string data = ws.Dir("profile/data");
        string dest = ws.Dir("profile/dest");
        ws.Write("profile/data/one.txt", "queued next");

        using var store = await OpenStoreAsync(ws, data);
        Assert.True(store.SelectPath(ws.PathOf("profile/data/one.txt")));
        store.CopySelection(false);
        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && string.Equals(store.Listing.Peek().Path, dest, StringComparison.OrdinalIgnoreCase));

        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.TaskStartObserver = async (task, ct) =>
        {
            if (task.Id == 1) await hold.Task.WaitAsync(ct);
        };

        Task paste1 = store.PasteAsync();
        Assert.True(await WaitUntilAsync(() => store.ActiveTasks.Count == 1 && store.ActiveTasks[0].Status == OperationTaskStatus.Running));
        Assert.True(store.PauseTask(1));
        Assert.Equal(OperationTaskStatus.Paused, store.ActiveTasks.Single(t => t.Id == 1).Status);

        Task paste2 = store.PasteAsync();
        var queued = store.ActiveTasks.Single(t => t.Id == 2);
        Assert.Equal(OperationTaskStatus.Queued, queued.Status);
        Assert.Equal(0, store.RunningTaskCount);
        Assert.Equal(1, store.QueuedTaskCount);
        Assert.Equal(1, store.PausedTaskCount);

        var cancelSw = Stopwatch.StartNew();
        Assert.True(store.CancelTask(1));
        await paste1.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(await WaitUntilAsync(() => store.TaskHistory.Any(t => t.Id == 1 && t.Status == OperationTaskStatus.Cancelled)));
        Assert.True(cancelSw.ElapsedMilliseconds < 3000, $"cancel while paused took {cancelSw.ElapsedMilliseconds}ms");

        var cancelled = store.TaskHistory.Single(t => t.Id == 1);
        Assert.Equal(OperationTaskStatus.Cancelled, cancelled.Status);
        Assert.Empty(cancelled.Errors);

        await paste2.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(await WaitUntilAsync(() => store.ActiveTasks.Count == 0 && store.TaskHistory.Any(t => t.Id == 2 && t.Status == OperationTaskStatus.Completed)));
        Assert.Equal("queued next", File.ReadAllText(Path.Combine(dest, "one.txt")));
        Assert.True(store.TaskHistory.Single(t => t.Id == 2).Duration >= TimeSpan.Zero);
    }

    [Fact]
    public async Task Store_PauseAll_HoldsQueuedTasks_ThenResumeAllReleases()
    {
        using var ws = new TempWorkspace("queue-pause-all");
        string data = ws.Dir("profile/data");
        string dest1 = ws.Dir("profile/dest1");
        string dest2 = ws.Dir("profile/dest2");
        ws.Write("profile/data/one.txt", "shared source");

        using var store = await OpenStoreAsync(ws, data);
        Assert.True(store.SelectPath(ws.PathOf("profile/data/one.txt")));
        store.CopySelection(false);
        store.MaxConcurrentTasks = 3;
        Assert.Equal(3, store.MaxConcurrentTasks);

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.TaskStartObserver = async (task, ct) =>
        {
            if (task.Id is 1 or 2) await release.Task.WaitAsync(ct);
        };

        await store.NavigateAsync(dest1);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && string.Equals(store.Listing.Peek().Path, dest1, StringComparison.OrdinalIgnoreCase));
        Task paste1 = store.PasteAsync();
        Assert.True(await WaitUntilAsync(() => store.ActiveTasks.Any(t => t.Id == 1 && t.Status == OperationTaskStatus.Running)));

        await store.NavigateAsync(dest2);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && string.Equals(store.Listing.Peek().Path, dest2, StringComparison.OrdinalIgnoreCase));
        Task paste2 = store.PasteAsync();
        Assert.True(await WaitUntilAsync(() => store.ActiveTasks.Count(t => t.Status == OperationTaskStatus.Running) == 2));

        Assert.Equal(2, store.PauseAll());
        Assert.True(store.IsQueuePausedAll);
        Assert.Equal(2, store.PausedTaskCount);
        Assert.Equal(0, store.RunningTaskCount);
        Assert.Equal(0, store.PauseAll());

        Task paste3 = store.PasteAsync();
        await Task.Delay(80);
        Assert.Equal(1, store.QueuedTaskCount);
        Assert.Equal(OperationTaskStatus.Queued, store.ActiveTasks.Single(t => t.Id == 3).Status);
        Assert.Empty(Directory.EnumerateFileSystemEntries(dest1));
        Assert.Empty(Directory.EnumerateFileSystemEntries(dest2));

        Assert.True(store.CancelTask(3));
        await paste3.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(await WaitUntilAsync(() => store.TaskHistory.Any(t => t.Id == 3 && t.Status == OperationTaskStatus.Cancelled)));

        Assert.Equal(2, store.ResumeAll());
        Assert.False(store.IsQueuePausedAll);
        Assert.Equal(2, store.RunningTaskCount);
        Assert.Equal(0, store.PausedTaskCount);
        release.TrySetResult();
        await Task.WhenAll(paste1, paste2).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(await WaitUntilAsync(() => store.ActiveTasks.Count == 0 && store.TaskHistory.Count(t => t.Status == OperationTaskStatus.Completed) == 2));
        Assert.Equal("shared source", File.ReadAllText(Path.Combine(dest1, "one.txt")));
        Assert.Equal("shared source", File.ReadAllText(Path.Combine(dest2, "one.txt")));
    }

    [Fact]
    public async Task Store_FailedPaste_RetriesWithSameParameters_ViaRetryFailedAsync_AndClearsFinished()
    {
        using var ws = new TempWorkspace("queue-retry");
        string data = ws.Dir("profile/data");
        string dest = ws.Dir("profile/dest");
        string sourceA = ws.Write("profile/data/a.txt", "alpha");
        string sourceB = ws.Write("profile/data/b.txt", "beta");

        using var store = await OpenStoreAsync(ws, data);
        store.SelectAll();
        Assert.Equal(2, store.SelectionCount);
        store.CopySelection(false);
        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && string.Equals(store.Listing.Peek().Path, dest, StringComparison.OrdinalIgnoreCase));

        File.Delete(sourceA);
        File.Delete(sourceB);
        await store.PasteAsync();
        Assert.True(await WaitUntilAsync(() => store.ActiveTasks.Count == 0 && store.TaskHistory.Count == 1));
        var failed = store.TaskHistory[0];
        Assert.Equal(OperationTaskStatus.Failed, failed.Status);
        Assert.True(failed.CanRetry);
        Assert.NotNull(failed.Body);
        Assert.Equal(1, store.TaskHistoryPayloadCount);
        Assert.Equal(2, failed.Errors.Count);
        Assert.Contains("找不到", failed.Error);
        Assert.NotEmpty(failed.Summary);
        Assert.Empty(Directory.EnumerateFileSystemEntries(dest));

        ws.Write("profile/data/a.txt", "alpha retried");
        ws.Write("profile/data/b.txt", "beta retried");
        Assert.Equal(1, await store.RetryFailedAsync());
        Assert.False(store.RetryTask(failed.Id)); // duplicate retry rejected while queued/running
        Assert.False(store.RetryTask(failed.Id));

        Assert.True(await WaitUntilAsync(() =>
            store.ActiveTasks.Count == 0 &&
            store.TaskHistory.Count == 1 &&
            store.TaskHistory[0].Id == failed.Id &&
            store.TaskHistory[0].Status == OperationTaskStatus.Completed, 10000));
        var completed = store.TaskHistory.Single();
        Assert.Equal(1, completed.RetryCount);
        Assert.Equal(OperationTaskStatus.Completed, completed.Status);
        Assert.Null(completed.Body);
        Assert.Equal(0, store.TaskHistoryPayloadCount);
        Assert.Empty(completed.Errors);
        Assert.Equal(2, completed.Completed);
        Assert.Equal("alpha retried", File.ReadAllText(Path.Combine(dest, "a.txt")));
        Assert.Equal("beta retried", File.ReadAllText(Path.Combine(dest, "b.txt")));
        Assert.Equal(0, await store.RetryFailedAsync());
        Assert.False(store.RetryTask(completed.Id));

        Assert.Equal(1, store.ClearFinishedTasks());
        Assert.Empty(store.TaskHistory);
        Assert.Equal(0, store.ClearFinishedTasks());
        Assert.False(store.RetryTask(completed.Id));
    }

    [Fact]
    public async Task Store_HistoryIsBoundedTo30Entries()
    {
        using var ws = new TempWorkspace("queue-history-bound");
        string data = ws.Dir("profile/data");
        string dest = ws.Dir("profile/dest");
        ws.Write("profile/data/one.txt", "one");

        using var store = await OpenStoreAsync(ws, data);
        Assert.True(store.SelectPath(ws.PathOf("profile/data/one.txt")));
        store.CopySelection(false);
        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && string.Equals(store.Listing.Peek().Path, dest, StringComparison.OrdinalIgnoreCase));

        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.TaskStartObserver = async (task, ct) =>
        {
            if (task.Id == 1) await hold.Task.WaitAsync(ct);
        };

        Task first = store.PasteAsync();
        Assert.True(await WaitUntilAsync(() => store.ActiveTasks.Any(t => t.Id == 1 && t.Status == OperationTaskStatus.Running)));

        var queuedTasks = new List<Task>();
        for (int i = 0; i < 32; i++) queuedTasks.Add(store.PasteAsync());
        Assert.Equal(32, store.QueuedTaskCount);
        foreach (var queued in store.ActiveTasks.Where(t => t.Status == OperationTaskStatus.Queued).ToArray())
            Assert.True(store.CancelTask(queued.Id));
        await Task.WhenAll(queuedTasks).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(AwafStore.TaskHistoryLimit, store.TaskHistory.Count);

        hold.TrySetResult();
        await first.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(await WaitUntilAsync(() => store.ActiveTasks.Count == 0 && store.TaskHistory.Any(t => t.Id == 1)));
        Assert.Equal(AwafStore.TaskHistoryLimit, store.TaskHistory.Count);
        Assert.Equal(30, store.TaskHistory.Count);
        Assert.Equal(1, store.TaskHistory[0].Id);
        Assert.Equal(OperationTaskStatus.Completed, store.TaskHistory[0].Status);
        Assert.DoesNotContain(store.TaskHistory, t => t.Id == 2); // oldest cancelled row evicted
        Assert.All(store.TaskHistory, t => Assert.True(t.IsFinished));
        Assert.Equal("one", File.ReadAllText(Path.Combine(dest, "one.txt")));
    }

    [Fact]
    public async Task Store_Dispose_CancelsRunningPausedAndQueuedTasksCleanly()
    {
        using var ws = new TempWorkspace("queue-dispose");
        string data = ws.Dir("profile/data");
        string dest = ws.Dir("profile/dest");
        ws.Write("profile/data/one.txt", "dispose me");

        var store = await OpenStoreAsync(ws, data);
        Assert.True(store.SelectPath(ws.PathOf("profile/data/one.txt")));
        store.CopySelection(false);
        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && string.Equals(store.Listing.Peek().Path, dest, StringComparison.OrdinalIgnoreCase));

        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.TaskStartObserver = async (task, ct) =>
        {
            if (task.Id == 1) await hold.Task.WaitAsync(ct);
        };

        Task running = store.PasteAsync();
        Assert.True(await WaitUntilAsync(() => store.ActiveTasks.Count == 1 && store.ActiveTasks[0].Status == OperationTaskStatus.Running));
        Task queued = store.PasteAsync();
        Assert.True(await WaitUntilAsync(() => store.ActiveTasks.Count == 2));
        Assert.True(store.PauseTask(1));

        store.Dispose();
        await running.WaitAsync(TimeSpan.FromSeconds(3));
        await queued.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Empty(store.ActiveTasks);
        Assert.Empty(store.TaskHistory);
        Assert.Empty(Directory.EnumerateFileSystemEntries(dest));
        Assert.False(store.CancelTask(1));
        Assert.False(store.PauseTask(1));
        Assert.False(store.RetryTask(1));
        Assert.Equal(0, await store.RetryFailedAsync());
    }

    // ---- Headless Task Center UI ------------------------------------------------------------------------

    static AwafStore NewUiStore()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false);
    }

    [Fact]
    public void HeadlessTaskCenter_StatusBarAndOverlay_PauseResumeCancelRetryClearAndEscape()
    {
        using var ws = new TempWorkspace("ui-task-center");
        string data = ws.Dir("profile/data");
        string dest = ws.Dir("profile/dest");
        ws.Write("profile/data/Alpha.txt", "alpha copy content");

        using var store = NewUiStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        Assert.True(store.SelectPath(ws.PathOf("profile/data/Alpha.txt")));
        app.Pump(2);
        app.PressKey(PhysicalKey.KeyC, KeyModifiers.Control);
        Assert.NotNull(store.Clipboard);
        Assert.True(app.Navigate(dest));
        app.Pump(3);

        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.TaskStartObserver = async (task, ct) =>
        {
            if (task.Id == 1) await hold.Task.WaitAsync(ct);
        };

        // Trigger paste through the real keyboard shortcut.
        app.PressKey(PhysicalKey.KeyV, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => store.ActiveTasks.Any(t => t.Id == 1 && t.Status == OperationTaskStatus.Running)));
        app.Pump(3);
        Assert.NotNull(app.FindById("task-chip-1"));
        Assert.NotNull(app.FindById("task-label-1"));
        Assert.NotNull(app.FindById("task-pause-1"));
        Assert.NotNull(app.FindById("task-cancel-1"));
        Assert.NotNull(app.FindById("task-center-btn"));

        // Second paste queues behind the first (default concurrency 1).
        app.PressKey(PhysicalKey.KeyV, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => store.ActiveTasks.Count == 2 && store.ActiveTasks.Any(t => t.Id == 2 && t.Status == OperationTaskStatus.Queued)));
        app.Pump(3);
        Assert.Equal(1, store.QueuedTaskCount);
        Assert.NotNull(app.FindById("task-more"));

        // Open the Task Center with Ctrl+Shift+J.
        app.PressKey(PhysicalKey.KeyJ, KeyModifiers.Control | KeyModifiers.Shift);
        Assert.True(store.TaskCenterOpen.Peek());
        app.Pump(3);
        Assert.NotNull(app.FindById("task-center-overlay"));
        Assert.NotNull(app.FindById("task-center-panel"));
        Assert.NotNull(app.FindById("task-center-row-1"));
        Assert.NotNull(app.FindById("task-center-row-2"));
        Assert.NotNull(app.FindById("task-center-status-1"));
        Assert.NotNull(app.FindById("task-center-status-2"));
        Assert.NotNull(app.FindById("task-center-pause-1"));
        Assert.NotNull(app.FindById("task-center-cancel-1"));
        Assert.NotNull(app.FindById("task-center-cancel-2"));
        Assert.NotNull(app.FindById("task-center-pause-all"));
        Assert.NotNull(app.FindById("task-center-resume-all"));
        Assert.NotNull(app.FindById("task-center-clear-finished"));

        // Pause via overlay row button, verify paused UI on both overlay and status bar.
        app.Click(app.RequireById("task-center-pause-1"));
        app.Pump(3);
        Assert.Equal(OperationTaskStatus.Paused, store.ActiveTasks.Single(t => t.Id == 1).Status);
        Assert.NotNull(app.FindById("task-center-resume-1"));
        Assert.NotNull(app.FindById("task-resume-1"));
        Assert.Null(app.FindById("task-pause-1"));

        // Resume via the overlay row button (the full-window backdrop intentionally blocks the status bar behind it).
        app.Click(app.RequireById("task-center-resume-1"));
        app.Pump(3);
        Assert.Equal(OperationTaskStatus.Running, store.ActiveTasks.Single(t => t.Id == 1).Status);
        Assert.NotNull(app.FindById("task-center-pause-1"));

        // Cancel the queued task directly from the overlay; it becomes retryable history.
        app.Click(app.RequireById("task-center-cancel-2"));
        Assert.True(app.WaitUntil(() => store.TaskHistory.Any(t => t.Id == 2 && t.Status == OperationTaskStatus.Cancelled)));
        app.Pump(3);
        Assert.Null(app.FindById("task-center-row-2"));
        Assert.NotNull(app.FindById("task-center-history-2"));
        Assert.NotNull(app.FindById("task-center-retry-2"));
        Assert.Single(store.ActiveTasks);
        Assert.Equal(1, store.ActiveTasks[0].Id);

        // Pause the active task, then cancel it while paused via the overlay.
        app.Click(app.RequireById("task-center-pause-1"));
        app.Pump(2);
        Assert.Equal(OperationTaskStatus.Paused, store.ActiveTasks.Single(t => t.Id == 1).Status);
        app.Click(app.RequireById("task-center-cancel-1"));
        Assert.True(app.WaitUntil(() => store.TaskHistory.Any(t => t.Id == 1 && t.Status == OperationTaskStatus.Cancelled)));
        app.Pump(3);
        Assert.Empty(store.ActiveTasks);
        Assert.NotNull(app.FindById("task-center-history-1"));
        Assert.NotNull(app.FindById("task-center-retry-1"));

        // Retry the cancelled copy from history; with the observer cleared it completes normally.
        store.TaskStartObserver = null;
        string copied = Path.Combine(dest, "Alpha.txt");
        app.Click(app.RequireById("task-center-retry-1"));
        Assert.True(app.WaitUntil(() => store.TaskHistory.Any(t => t.Id == 1 && t.Status == OperationTaskStatus.Completed) && File.Exists(copied)));
        app.Pump(3);
        Assert.Equal("alpha copy content", File.ReadAllText(copied));
        Assert.Equal(1, store.TaskHistory.Single(t => t.Id == 1).RetryCount);
        Assert.Null(app.FindById("task-center-retry-1"));
        Assert.NotNull(app.FindById("task-center-history-1"));

        // Retry the cancelled-in-queue paste too: the existing destination now prompts for overwrite/rename.
        app.Click(app.RequireById("task-center-retry-2"));
        Assert.True(app.WaitUntil(() => store.Dialog.Peek()?.Kind == DialogKind.Conflict && app.FindById("conflict-rename") is not null));
        app.Pump(2);
        app.Click(app.RequireById("conflict-rename"));
        string copiedAgain = Path.Combine(dest, "Alpha - Copy.txt");
        Assert.True(app.WaitUntil(() => store.TaskHistory.Any(t => t.Id == 2 && t.Status == OperationTaskStatus.Completed) && File.Exists(copiedAgain)));
        app.Pump(3);
        Assert.Equal("alpha copy content", File.ReadAllText(copiedAgain));

        // Clear finished history from the overlay.
        app.Click(app.RequireById("task-center-clear-finished"));
        Assert.True(app.WaitUntil(() => store.TaskHistory.Count == 0));
        app.Pump(3);
        Assert.Null(app.FindById("task-center-history-1"));
        Assert.Null(app.FindById("task-center-history-2"));

        // Esc closes the overlay and restores the file list.
        app.PressKey(PhysicalKey.Escape);
        Assert.False(store.TaskCenterOpen.Peek());
        app.Pump(3);
        Assert.Null(app.FindById("task-center-overlay"));
        Assert.NotNull(app.FindById("row-1")); // Alpha (2).txt in details view

        // Idle status-bar button reopens, and Ctrl+Shift+J toggles closed again.
        app.Click(app.RequireById("task-center-btn"));
        Assert.True(store.TaskCenterOpen.Peek());
        app.Pump(3);
        Assert.NotNull(app.FindById("task-center-overlay"));
        app.PressKey(PhysicalKey.KeyJ, KeyModifiers.Control | KeyModifiers.Shift);
        Assert.False(store.TaskCenterOpen.Peek());
        app.Pump(3);
        Assert.Null(app.FindById("task-center-overlay"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
