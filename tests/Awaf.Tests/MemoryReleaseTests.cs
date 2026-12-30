using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Awaf.App;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class MemoryReleaseTests
{
    const string TinyPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAYAAADED76LAAAAXElEQVR42hXKMQEDQQgAsJPyUpCCFKQgBSk4acOQLe+9+n0ESdEMy3ufQJAUzbDfhRAIkqIZNi6kQJAUzbB5oQSCpGiGrQstECRFM2xfGIEgKZph58IKBEnRDMsf+pGXwU1D2IUAAAAASUVORK5CYII=";
    static readonly byte[] TinyPng = Convert.FromBase64String(TinyPngBase64);

    static AwafStore NewStore(string? settingsPath = null, string? indexDirectory = null, string? operationsDirectory = null)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, settingsPath: settingsPath, restoreSession: false, autoLoad: false,
            indexDirectory: indexDirectory, operationsDirectory: operationsDirectory);
    }

    static async Task<bool> WaitUntilAsync(Func<bool> condition, int timeoutMs = 6000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
            await Task.Delay(5);
        return condition();
    }

    static bool WaitUntil(Func<bool> condition, int timeoutMs = 6000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
            Thread.Sleep(4);
        return condition();
    }

    static string WriteZip(TempWorkspace ws, string relative, string entryName, string content)
    {
        string zip = ws.PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        var entry = archive.CreateEntry(entryName);
        using var stream = entry.Open();
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
        return zip;
    }

    static PreviewData PreviewFor(string path) => new(
        path, Path.GetFileName(path), PreviewKind.Image, FileKind.Image,
        TinyPng.Length, DateTime.Now, DateTime.Now, ImageBytes: TinyPng, PixelWidth: 8, PixelHeight: 8);

    static FileEntry ImageEntry(string path) => new(
        path, Path.GetFileName(path), ".png", false, false, false, false,
        TinyPng.Length, DateTime.Now, DateTime.Now, FileKind.Image);

    static string? FindAwafExecutable()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
        {
            if (!File.Exists(Path.Combine(dir.FullName, "src", "Awaf.Core", "LocalTools.cs"))) continue;
            string config = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)).Parent?.Name ?? "Debug";
            foreach (string candidate in new[] { config, "Debug", "Release" })
            {
                string path = Path.Combine(dir.FullName, "src", "Awaf.App", "bin", candidate, "net10.0-windows", "Awaf.exe");
                if (File.Exists(path)) return path;
            }
            return null;
        }
        return null;
    }

    static void ResetRuntime()
    {
        RuntimeMemory.DetachHost();
        RuntimeMemory.ResetCoalesceForTests();
    }

    // ---- Explicit release ------------------------------------------------------------------------------

    [Fact]
    public void ReleaseMemoryNow_ClearsAllCachesHeadless_AndIsSafeRepeatedly()
    {
        using var ws = new TempWorkspace("mem-release-now");
        ResetRuntime();
        string opsDir = ws.Dir("ops");
        string dest = ws.Dir("dest");
        string src = ws.Write("src/a.txt", "alpha");
        var service = new OperationJournalService(opsDir);
        var journal = service.Begin(OperationJournalKind.Copy, dest,
            [new OperationJournalItem { Source = src, Destination = Path.Combine(dest, "a.txt"), Size = 5 }], 5);
        string data = ws.Dir("data");
        ws.Write("data/Folder/a.txt", new string('x', 1024));
        string zip = WriteZip(ws, "data/bundle.zip", "a.txt", "alpha archive");
        string image = ws.WriteBytes("data/pic.png", TinyPng);

        using var store = NewStore(operationsDirectory: opsDir);
        store.SetViewMode(ViewMode.Icons);
        store.ThumbnailFileReader = _ => TinyPng;
        using var app = HeadlessApp.Start(store);
        try
        {
            Assert.True(app.Navigate(data));
            Assert.True(store.ListingCacheCount >= 1);
            Assert.NotNull(store.PreviewImage(PreviewFor(ws.PathOf("virtual.png"))));
            Assert.Equal(1, store.PreviewImageCacheCount);

            var cached = store.ArchiveCache.GetOrExtract(zip, "a.txt", 1024 * 1024);
            Assert.True(cached.Succeeded, cached.Error);
            Assert.Equal(1, store.ArchiveCacheEntryCount);
            Assert.True(File.Exists(cached.FilePath!));

            Assert.Single(store.OperationJournalSnapshots);
            Assert.Equal(1, store.OperationJournalSnapshotItemCount);

            var folder = store.CurrentRows.First(e => e.IsDirectory && e.Name == "Folder");
            Assert.True(app.WaitUntil(() => { _ = store.SizeDisplay(folder); return store.FolderSizeCacheCount == 1; }));

            var entry = ImageEntry(image);
            Assert.True(app.WaitUntil(() =>
            {
                _ = store.ThumbnailFor(entry);
                return store.ThumbnailCacheCount >= 1 && store.ThumbnailLoadsInFlight == 0;
            }), $"cache={store.ThumbnailCacheCount} inflight={store.ThumbnailLoadsInFlight}");
            Assert.True(store.ThumbnailCancellationAllocated);

            var summary = store.ReleaseMemoryNow();
            Assert.True(summary.Trimmed);
            Assert.True(summary.ThumbnailEntriesReleased >= 1);
            Assert.True(summary.PreviewEntriesReleased >= 1);
            Assert.True(summary.ListingEntriesReleased >= 1);
            Assert.True(summary.ArchiveEntriesReleased >= 1);
            Assert.True(summary.FolderSizeEntriesReleased >= 1);
            Assert.True(summary.JournalItemsReleased >= 1);
            Assert.True(summary.ManagedHeapBytesBefore >= 0);
            Assert.True(summary.ManagedHeapBytesAfter >= 0);

            Assert.Equal(0, store.ThumbnailCacheCount);
            Assert.Equal(0, store.PendingThumbnailCount);
            Assert.False(store.ThumbnailCancellationAllocated);
            Assert.Equal(0, store.PreviewImageCacheCount);
            Assert.Equal(0, store.ListingCacheCount);
            Assert.Equal(0, store.ArchiveCacheEntryCount);
            Assert.Equal(0, store.NestedArchiveCacheEntryCount);
            Assert.False(File.Exists(cached.FilePath!));
            Assert.Equal(0, store.FolderSizeCacheCount);
            Assert.Equal(0, store.FolderSizeInFlightCount);
            Assert.Empty(store.OperationJournalSnapshots);
            Assert.Equal(0, store.OperationJournalSnapshotItemCount);
            Assert.True(File.Exists(service.JournalPath(journal.Id)));

            Assert.Equal(1, store.MemoryReleaseCount);
            Assert.Equal(summary, store.LastMemoryRelease);
            Assert.True(store.LastMemoryReleaseTick > 0);

            var second = store.ReleaseMemoryNow();
            Assert.True(second.Trimmed);
            Assert.Equal(0, second.ThumbnailEntriesReleased);
            Assert.Equal(0, second.PreviewEntriesReleased);
            Assert.Equal(0, second.ListingEntriesReleased);
            Assert.Equal(0, second.ArchiveEntriesReleased);
            Assert.Equal(0, second.FolderSizeEntriesReleased);
            Assert.Equal(0, second.JournalItemsReleased);
            Assert.Equal(2, store.MemoryReleaseCount);

            store.Dispose();
            var afterDispose = store.ReleaseMemoryNow();
            Assert.False(afterDispose.Trimmed);
            Assert.Equal(2, store.MemoryReleaseCount);
            Assert.Equal(0, app.ErrorCount);
        }
        finally
        {
            RuntimeMemory.DetachStore(store);
            RuntimeMemory.ResetCoalesceForTests();
        }
    }

    [Fact]
    public async Task ReleaseMemoryNow_ClearsTransientPreviewPayloads_AndNavigationRequestsPostUseTrim()
    {
        using var ws = new TempWorkspace("mem-release-preview");
        ResetRuntime();
        string data = ws.Dir("data");
        ws.Write("data/note.txt", "hello");
        using var store = NewStore();
        try
        {
            int before = store.PostUseTrimRequestCount;
            Assert.True(await store.NavigateAsync(data));
            Assert.True(store.PostUseTrimRequestCount > before);

            string previewPath = ws.PathOf("virtual.png");
            store.Preview.Value = new PreviewTargetState(PreviewFor(previewPath), false, previewPath);
            store.QuickLook.Value = new PreviewTargetState(PreviewFor(previewPath), false, previewPath);
            Assert.NotNull(store.Preview.Value.Data);
            Assert.NotNull(store.QuickLook.Value.Data);

            store.ReleaseMemoryNow();
            Assert.Null(store.Preview.Value.Data);
            Assert.Null(store.QuickLook.Value.Data);
        }
        finally
        {
            RuntimeMemory.DetachStore(store);
            RuntimeMemory.ResetCoalesceForTests();
        }
    }

    [Fact]
    public async Task ReleaseMemoryNow_AndTrayIdle_SuspendIndexWorker_AndNextRequestRespawns()
    {
        string? exe = FindAwafExecutable();
        if (exe is null) return;

        using var ws = new TempWorkspace("mem-release-worker");
        ResetRuntime();
        string indexDir = ws.Dir("index");
        var options = new FileIndexWorkerClientOptions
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
        };
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false,
            indexDirectory: indexDir, indexWorkerOptions: options);
        // Exercise the legacy low-memory mode explicitly (resident fast-search is the default).
        store.ToggleKeepIndexResident();
        Assert.False(store.KeepIndexResident.Peek());
        try
        {
            var client = store.GetIndexWorkerClient();
            Assert.NotNull(client);
            await client!.StatusAsync();
            Assert.True(store.IsIndexWorkerProcessActive);
            int firstPid = store.IndexWorkerProcessId!.Value;
            int suspended = client.SuspendedCount;

            store.ReleaseMemoryNow();
            Assert.False(store.IsIndexWorkerProcessActive);
            Assert.Equal(suspended + 1, client.SuspendedCount);

            await client.StatusAsync();
            Assert.True(store.IsIndexWorkerProcessActive);
            int secondPid = store.IndexWorkerProcessId!.Value;
            Assert.NotEqual(firstPid, secondPid);

            store.EnterTrayIdle();
            Assert.True(store.IsTrayIdle);
            Assert.False(store.IsIndexWorkerProcessActive);
            Assert.Equal(suspended + 2, client.SuspendedCount);

            // Leaving tray idle keeps the worker lazy: no process is spawned until the next request/search.
            store.LeaveTrayIdle();
            Assert.False(store.IsTrayIdle);
            Assert.False(store.IsIndexWorkerProcessActive);

            await client.StatusAsync();
            Assert.True(store.IsIndexWorkerProcessActive);
            Assert.NotEqual(secondPid, store.IndexWorkerProcessId);

            // Any coalesced post-use trim (window deactivation, overlay close, pull-to-idle) also releases the worker.
            int pidBeforeTrim = store.IndexWorkerProcessId!.Value;
            int suspendedBeforeTrim = client.SuspendedCount;
            store.TrimMemory(trimSearchIndex: false);
            Assert.False(store.IsIndexWorkerProcessActive);
            Assert.Equal(suspendedBeforeTrim + 1, client.SuspendedCount);
            await client.StatusAsync();
            Assert.True(store.IsIndexWorkerProcessActive);
            Assert.NotEqual(pidBeforeTrim, store.IndexWorkerProcessId);
        }
        finally
        {
            RuntimeMemory.DetachStore(store);
            RuntimeMemory.ResetCoalesceForTests();
        }
    }

    [Fact]
    public async Task ResidentIndexMode_DefaultKeepsWorkerAcrossRoutineTrim_AndDisablingReleasesIt()
    {
        string? exe = FindAwafExecutable();
        if (exe is null) return;

        using var ws = new TempWorkspace("mem-resident-worker");
        ResetRuntime();
        string indexDir = ws.Dir("index");
        var options = new FileIndexWorkerClientOptions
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
        };
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false,
            indexDirectory: indexDir, indexWorkerOptions: options);
        try
        {
            Assert.True(store.KeepIndexResident.Peek());
            Assert.Equal(TimeSpan.Zero, options.WorkerIdleTimeout);
            var client = store.GetIndexWorkerClient();
            Assert.NotNull(client);
            await client!.StatusAsync();
            Assert.True(store.IsIndexWorkerProcessActive);
            int pid = store.IndexWorkerProcessId!.Value;

            // Routine trims keep the resident worker (and its in-memory index) alive.
            store.TrimMemory(trimSearchIndex: false);
            Assert.True(store.IsIndexWorkerProcessActive);
            Assert.Equal(pid, store.IndexWorkerProcessId);

            // Explicit memory release still stops it.
            store.ReleaseMemoryNow();
            Assert.False(store.IsIndexWorkerProcessActive);

            await client.StatusAsync();
            Assert.True(store.IsIndexWorkerProcessActive);
            // Disabling the setting releases the worker immediately and restores idle discard.
            int pid2 = store.IndexWorkerProcessId!.Value;
            store.ToggleKeepIndexResident();
            Assert.False(store.KeepIndexResident.Peek());
            Assert.False(store.IsIndexWorkerProcessActive);
            Assert.Equal(TimeSpan.FromSeconds(10), options.WorkerIdleTimeout);
            Assert.NotEqual(pid2, pid);
        }
        finally
        {
            RuntimeMemory.DetachStore(store);
            RuntimeMemory.ResetCoalesceForTests();
        }
    }

    [Fact]
    public void FileIndexWorkerClientOptions_DefaultIdleTimeout_IsAggressive()
    {
        var options = new FileIndexWorkerClientOptions();
        Assert.True(options.WorkerIdleTimeout > TimeSpan.Zero);
        Assert.True(options.WorkerIdleTimeout <= TimeSpan.FromSeconds(10));
    }

    // ---- Tray idle -------------------------------------------------------------------------------------

    [Fact]
    public void EnterTrayIdle_StopsWatchers_ReleasesBackdropAndCaches_AndLeaveRestoresIdempotently()
    {
        using var ws = new TempWorkspace("mem-tray-idle");
        ResetRuntime();
        string data = ws.Dir("data");
        ws.Write("data/note.txt", "hello");
        string image = ws.WriteBytes("backdrop.png", TinyPng);
        using var store = NewStore();
        store.SetSolidMode(false);
        Assert.True(store.SetBackdropImage(image));
        using var app = HeadlessApp.Start(store);
        try
        {
            Assert.True(app.Navigate(data));
            Assert.True(store.HasActiveWatcher);
            Assert.True(store.Watching.Peek());
            Assert.NotNull(store.BackdropSource);
            Assert.True(store.HasBackdrop);
            Assert.True(store.ListingCacheCount >= 1);
            Assert.NotNull(store.PreviewImage(PreviewFor(ws.PathOf("virtual.png"))));
            Assert.Equal(1, store.PreviewImageCacheCount);

            store.SetViewMode(ViewMode.Icons);
            store.ThumbnailFileReader = _ => TinyPng;
            var entry = ImageEntry(ws.PathOf("data/pic.png"));
            Assert.Null(store.ThumbnailFor(entry));
            Assert.True(app.WaitUntil(() =>
            {
                _ = store.ThumbnailFor(entry);
                return store.ThumbnailCacheCount == 1 && store.ThumbnailLoadsInFlight == 0;
            }));

            store.EnterTrayIdle();
            Assert.True(store.IsTrayIdle);
            Assert.Equal(1, store.TrayIdleEnterCount);
            Assert.False(store.HasActiveWatcher);
            Assert.False(store.Watching.Peek());
            Assert.False(store.HasActiveLibraryWatchers);
            Assert.Null(store.BackdropSource);
            Assert.False(store.HasBackdrop);
            Assert.Equal(image, store.BackdropImagePath.Peek());
            Assert.Equal(0, store.ListingCacheCount);
            Assert.Equal(0, store.ThumbnailCacheCount);
            Assert.Equal(0, store.PendingThumbnailCount);
            Assert.False(store.ThumbnailCancellationAllocated);
            Assert.Equal(0, store.PreviewImageCacheCount);
            Assert.Equal(0, store.FolderSizeCacheCount);
            Assert.Equal(0, store.ArchiveCacheEntryCount);

            // Idempotent while already idle.
            store.EnterTrayIdle();
            Assert.Equal(1, store.TrayIdleEnterCount);
            Assert.True(store.IsTrayIdle);

            store.LeaveTrayIdle();
            Assert.False(store.IsTrayIdle);
            Assert.Equal(1, store.TrayIdleLeaveCount);
            Assert.True(store.HasActiveWatcher);
            Assert.True(store.Watching.Peek());
            Assert.NotNull(store.BackdropSource);
            Assert.True(store.HasBackdrop);
            Assert.Equal(image, store.BackdropImagePath.Peek());

            // Idempotent while already restored.
            store.LeaveTrayIdle();
            Assert.Equal(1, store.TrayIdleLeaveCount);
            Assert.True(store.HasActiveWatcher);
            Assert.Equal(0, app.ErrorCount);
        }
        finally
        {
            RuntimeMemory.DetachStore(store);
            RuntimeMemory.ResetCoalesceForTests();
        }
    }

    [Fact]
    public void TrayIdle_StopsAndRestartsLibraryWatchers()
    {
        using var ws = new TempWorkspace("mem-tray-idle-lib");
        ResetRuntime();
        string source = ws.Dir("source");
        ws.Write("source/one.txt", "1");
        using var store = NewStore(indexDirectory: ws.Dir("index"));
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

            store.EnterTrayIdle();
            Assert.True(store.IsTrayIdle);
            Assert.False(store.HasActiveLibraryWatchers);
            Assert.Equal(0, store.LibraryOriginEntryCount);

            store.LeaveTrayIdle();
            Assert.False(store.IsTrayIdle);
            Assert.True(store.HasActiveLibraryWatchers);

            store.EnterTrayIdle();
            store.LeaveTrayIdle();
            Assert.True(store.HasActiveLibraryWatchers);
            Assert.Equal(0, app.ErrorCount);
        }
        finally
        {
            RuntimeMemory.DetachStore(store);
            RuntimeMemory.ResetCoalesceForTests();
        }
    }

    // ---- Release-after-use coalescing ------------------------------------------------------------------

    [Fact]
    public void PostUseTrim_DefersWhileHeavyOverlayActive_AndRequestsAfterClosing()
    {
        ResetRuntime();
        using var store = NewStore();
        try
        {
            Assert.False(store.ShouldDeferBackgroundMemoryTrim);
            store.OpenTaskCenter();
            Assert.True(store.ShouldDeferBackgroundMemoryTrim);
            int requests = store.PostUseTrimRequestCount;
            int deferred = store.PostUseTrimDeferredCount;

            // Closing an unrelated context menu while Task Center is still open must not request a trim.
            store.OpenBackgroundContextMenu(0, 0);
            store.CloseContextMenu();
            Assert.Equal(requests, store.PostUseTrimRequestCount);
            Assert.Equal(deferred + 1, store.PostUseTrimDeferredCount);

            store.CloseTaskCenter();
            Assert.False(store.ShouldDeferBackgroundMemoryTrim);
            Assert.Equal(requests + 1, store.PostUseTrimRequestCount);

            store.OpenSettings();
            store.CloseSettings();
            Assert.Equal(requests + 2, store.PostUseTrimRequestCount);

            store.OpenCommandPalette();
            store.CloseCommandPalette();
            Assert.Equal(requests + 3, store.PostUseTrimRequestCount);

            store.OpenHistory();
            store.CloseHistory();
            Assert.Equal(requests + 4, store.PostUseTrimRequestCount);

            store.OpenQuickSearch();
            store.CloseQuickSearch();
            Assert.Equal(requests + 5, store.PostUseTrimRequestCount);

            store.QuickLookOpen.Value = true;
            store.QuickLook.Value = new PreviewTargetState(null, false);
            store.CloseQuickLook();
            Assert.Equal(requests + 6, store.PostUseTrimRequestCount);

            // Headless/no-host: scheduling must never leave an orphan timer behind.
            Thread.Sleep(60);
            Assert.False(RuntimeMemory.HasActiveHost);
            Assert.Equal(0, RuntimeMemory.TrimCount);
            Assert.Equal(0, RuntimeMemory.DeferredTrimCount);
        }
        finally
        {
            RuntimeMemory.DetachStore(store);
            RuntimeMemory.ResetCoalesceForTests();
        }
    }

    [Fact]
    public async Task PostUseTrim_DefersWhileTaskRuns_AndRequestsAfterQueueDrains()
    {
        using var ws = new TempWorkspace("mem-postuse-task");
        ResetRuntime();
        string data = ws.Dir("data");
        string dest = ws.Dir("dest");
        ws.Write("data/one.txt", "payload");
        using var store = NewStore();
        try
        {
            await store.NavigateAsync(data);
            Assert.True(store.SelectPath(ws.PathOf("data/one.txt")));
            store.CopySelection(false);
            await store.NavigateAsync(dest);

            var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            store.TaskStartObserver = async (task, ct) =>
            {
                if (task.Id == 1) await hold.Task.WaitAsync(ct);
            };

            // Let async preview/folder-size post-load trims settle before snapshotting the counters.
            Assert.True(await WaitUntilAsync(() => !store.Listing.Peek().Loading && !store.Preview.Peek().Loading && store.FolderSizeInFlightCount == 0));
            int requests = store.PostUseTrimRequestCount;
            int deferred = store.PostUseTrimDeferredCount;
            Task paste = store.PasteAsync();
            Assert.True(await WaitUntilAsync(() => store.RunningTaskCount == 1 && store.ActiveTasks.Any(t => t.Id == 1 && t.Status == OperationTaskStatus.Running)));
            Assert.True(store.ShouldDeferBackgroundMemoryTrim);

            store.OpenBackgroundContextMenu(0, 0);
            store.CloseContextMenu();
            Assert.Equal(requests, store.PostUseTrimRequestCount);
            Assert.Equal(deferred + 1, store.PostUseTrimDeferredCount);

            hold.SetResult();
            await paste.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(await WaitUntilAsync(() => store.PostUseTrimRequestCount == requests + 1));
            Assert.False(store.ShouldDeferBackgroundMemoryTrim);
            Assert.True(File.Exists(ws.PathOf("dest/one.txt")));
            Assert.Equal(0, RuntimeMemory.TrimCount);
        }
        finally
        {
            store.TaskStartObserver = null;
            RuntimeMemory.DetachStore(store);
            RuntimeMemory.ResetCoalesceForTests();
        }
    }

    [Fact]
    public void PostUseTrim_SkipsSchedulingWhileTrayIdle()
    {
        ResetRuntime();
        using var store = NewStore();
        try
        {
            store.EnterTrayIdle();
            int requests = store.PostUseTrimRequestCount;
            store.OpenSettings();
            store.CloseSettings();
            Assert.Equal(requests, store.PostUseTrimRequestCount);
            Assert.Equal(0, store.PostUseTrimDeferredCount);
            store.LeaveTrayIdle();
        }
        finally
        {
            RuntimeMemory.DetachStore(store);
            RuntimeMemory.ResetCoalesceForTests();
        }
    }
}
