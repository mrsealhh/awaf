using System.Buffers.Binary;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class MoreFormatsTests
{
    sealed class InlineProgress(Action<FileOperationProgress> report) : IProgress<FileOperationProgress>
    {
        public void Report(FileOperationProgress value) => report(value);
    }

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

    static FileEntry Entry(AwafStore store, string name) =>
        store.Listing.Peek().Entries.Single(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    static async Task<bool> WaitUntilAsync(Func<bool> condition, int timeoutMs = 7000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
            await Task.Delay(10);
        return condition();
    }

    static string[] ReadTarEntryNames(byte[] tarBytes)
    {
        using var stream = new MemoryStream(tarBytes, writable: false);
        using var reader = new TarReader(stream, leaveOpen: false);
        var names = new List<string>();
        TarEntry? entry;
        while ((entry = reader.GetNextEntry(copyData: true)) is not null)
        {
            if (entry.EntryType is TarEntryType.GlobalExtendedAttributes or TarEntryType.ExtendedAttributes) continue;
            names.Add(entry.Name);
        }
        return names.ToArray();
    }

    static string[] ReadTarEntryNames(string path) => ReadTarEntryNames(File.ReadAllBytes(path));

    static byte[] DecompressGzip(string path)
    {
        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var memory = new MemoryStream();
        gzip.CopyTo(memory);
        return memory.ToArray();
    }

    static string[] ReadTarGzEntryNames(string path) => ReadTarEntryNames(DecompressGzip(path));

    static string[] ReadArchiveEntryNames(string path) =>
        path.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
            ? ReadTarGzEntryNames(path)
            : ReadTarEntryNames(path);

    // ---- TAR / TAR.GZ creation -------------------------------------------------------------------

    [Fact]
    public async Task CreateTar_RoundTripsNestedRootsEmptyDirectoriesUnicodeAndTimestamps()
    {
        using var ws = new TempWorkspace("tar-create-tree");
        string root = ws.Dir("work/project");
        Directory.CreateDirectory(Path.Combine(root, "empty"));
        Directory.CreateDirectory(Path.Combine(root, "nested", "deep"));
        string top = ws.Write("work/project/top.txt", "top");
        string deep = ws.Write("work/project/nested/deep/file.txt", "deep");
        string unicode = ws.Write("work/project/中文 文件.txt", "你好");
        DateTime stamp = new(2024, 4, 5, 6, 7, 8, DateTimeKind.Local);
        File.SetLastWriteTime(top, stamp);
        File.SetLastWriteTime(deep, stamp);
        File.SetLastWriteTime(unicode, stamp);

        string tar = ws.PathOf("out/project.tar");
        var progress = new List<FileOperationProgress>();
        var result = await ArchiveService.CreateTarAsync([root], tar, progress: new InlineProgress(progress.Add));

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(ArchiveFormat.Tar, result.Format);
        Assert.Equal(PathUtil.NormalizeOrThrow(tar), result.ZipPath);
        Assert.Equal(3, result.FilesAdded);
        Assert.Equal(4, result.DirectoriesAdded);
        Assert.Equal(13, result.BytesWritten);
        Assert.Equal(0, result.Skipped);
        Assert.Empty(result.Errors);
        Assert.True(File.Exists(tar));
        Assert.NotEmpty(progress);
        Assert.All(progress, p => Assert.Equal("压缩", p.Kind));

        byte[] bytes = File.ReadAllBytes(tar);
        Assert.True(bytes.Length >= 1024);
        Assert.Equal((byte)'u', bytes[257]);
        Assert.Equal((byte)'s', bytes[258]);
        Assert.Equal((byte)'t', bytes[259]);
        Assert.Equal((byte)'a', bytes[260]);
        Assert.Equal((byte)'r', bytes[261]);
        Assert.Equal(0, bytes[262]);
        Assert.Equal((byte)'0', bytes[263]);
        Assert.Equal((byte)'0', bytes[264]);

        Assert.Equal(
            ["project/", "project/empty/", "project/nested/", "project/nested/deep/", "project/nested/deep/file.txt", "project/top.txt", "project/中文 文件.txt"],
            ReadTarEntryNames(tar));
        Assert.Equal(ArchiveFormat.Tar, ArchiveService.DetectFormat(tar));

        string dest = ws.PathOf("out/extracted");
        var extracted = await ArchiveService.ExtractAsync(tar, dest);
        Assert.True(extracted.Succeeded, string.Join("; ", extracted.Errors));
        Assert.Equal(3, extracted.FilesExtracted);
        Assert.Equal("top", File.ReadAllText(Path.Combine(dest, "project", "top.txt")));
        Assert.Equal("deep", File.ReadAllText(Path.Combine(dest, "project", "nested", "deep", "file.txt")));
        Assert.Equal("你好", File.ReadAllText(Path.Combine(dest, "project", "中文 文件.txt")));
        Assert.True(Directory.Exists(Path.Combine(dest, "project", "empty")));
        Assert.True(Math.Abs((File.GetLastWriteTime(Path.Combine(dest, "project", "top.txt")) - stamp).TotalSeconds) <= 5);
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task CreateTarGz_RoundTripsAndWritesValidGzipStream()
    {
        using var ws = new TempWorkspace("targz-create");
        string alpha = ws.Write("work/alpha.txt", "alpha");
        string binary = ws.WriteBytes("work/sub/b.bin", Enumerable.Range(0, 256).Select(i => (byte)i).ToArray());
        string tarGz = ws.PathOf("out/bundle.tar.gz");
        var progress = new List<FileOperationProgress>();

        var result = await ArchiveService.CreateTarGzAsync([alpha, ws.PathOf("work/sub")], tarGz, progress: new InlineProgress(progress.Add));
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(ArchiveFormat.TarGz, result.Format);
        Assert.Equal(2, result.FilesAdded);
        Assert.Equal(1, result.DirectoriesAdded);
        Assert.Equal(5 + 256, result.BytesWritten);
        Assert.NotEmpty(progress);
        Assert.All(progress, p => Assert.Equal("压缩", p.Kind));

        byte[] compressed = File.ReadAllBytes(tarGz);
        Assert.True(compressed.Length > 18);
        Assert.Equal(0x1F, compressed[0]);
        Assert.Equal(0x8B, compressed[1]);
        byte[] tarBytes = DecompressGzip(tarGz);
        Assert.True(tarBytes.Length >= 1024);
        Assert.Equal(["alpha.txt", "sub/", "sub/b.bin"], ReadTarEntryNames(tarBytes));
        Assert.Equal(ArchiveFormat.TarGz, ArchiveService.DetectFormat(tarGz));

        string dest = ws.PathOf("out/extracted");
        var extracted = await ArchiveService.ExtractAsync(tarGz, dest);
        Assert.True(extracted.Succeeded, string.Join("; ", extracted.Errors));
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(dest, "alpha.txt")));
        Assert.Equal(File.ReadAllBytes(binary), File.ReadAllBytes(Path.Combine(dest, "sub", "b.bin")));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task CreateTar_LongPathsUsePaxHeadersAndStillExtract()
    {
        using var ws = new TempWorkspace("tar-pax");
        string tree = ws.Dir("work/tree");
        string nestedRelative = new string('a', 35) + "/" + new string('b', 35) + "/" + new string('c', 35) + "/file.txt";
        string longComponent = new string('L', 120) + ".txt";
        string nested = ws.Write("work/tree/" + nestedRelative, "long nested");
        string component = ws.Write("work/" + longComponent, "long component");
        string unicode = ws.Write("work/" + new string('文', 40) + ".txt", "unicode long");
        string tar = ws.PathOf("out/long.tar");

        var result = await ArchiveService.CreateTarAsync([tree, component, unicode], tar);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(3, result.FilesAdded);

        byte[] bytes = File.ReadAllBytes(tar);
        string latin = Encoding.Latin1.GetString(bytes);
        Assert.Contains(" path=", latin);
        string[] names = ReadTarEntryNames(tar);
        Assert.Contains("tree/" + nestedRelative, names);
        Assert.Contains(longComponent, names);
        Assert.Contains(new string('文', 40) + ".txt", names);

        string dest = ws.PathOf("out/extracted");
        var extracted = await ArchiveService.ExtractAsync(tar, dest);
        Assert.True(extracted.Succeeded, string.Join("; ", extracted.Errors));
        Assert.Equal("long nested", File.ReadAllText(Path.Combine(dest, "tree", new string('a', 35), new string('b', 35), new string('c', 35), "file.txt")));
        Assert.Equal("long component", File.ReadAllText(Path.Combine(dest, longComponent)));
        Assert.Equal("unicode long", File.ReadAllText(Path.Combine(dest, new string('文', 40) + ".txt")));
    }

    [Fact]
    public async Task CreateTar_IsDeterministicSortedAndDisambiguatesDuplicateRootNames()
    {
        using var ws = new TempWorkspace("tar-deterministic");
        string dir = ws.Dir("work/tree");
        ws.Write("work/tree/b.txt", "bee");
        ws.Write("work/tree/a.txt", "aye");
        ws.Write("work/tree/sub/c.txt", "see");
        string fileA = ws.Write("work/a/same.txt", "from-a");
        string fileB = ws.Write("work/b/same.txt", "from-b");

        string tar1 = ws.PathOf("out/one.tar");
        string tar2 = ws.PathOf("out/two.tar");
        var result1 = await ArchiveService.CreateTarAsync([dir], tar1);
        var result2 = await ArchiveService.CreateTarAsync([dir], tar2);
        Assert.True(result1.Succeeded, string.Join("; ", result1.Errors));
        Assert.True(result2.Succeeded, string.Join("; ", result2.Errors));
        Assert.Equal(["tree/", "tree/a.txt", "tree/b.txt", "tree/sub/", "tree/sub/c.txt"], ReadTarEntryNames(tar1));
        Assert.Equal(File.ReadAllBytes(tar1), File.ReadAllBytes(tar2));

        string dup = ws.PathOf("out/dups.tar");
        var duplicates = await ArchiveService.CreateTarAsync([fileA, fileB], dup);
        Assert.True(duplicates.Succeeded, string.Join("; ", duplicates.Errors));
        Assert.Equal(["same.txt", "same (2).txt"], ReadTarEntryNames(dup));
        string dest = ws.PathOf("out/dups-out");
        var extracted = await ArchiveService.ExtractAsync(dup, dest);
        Assert.True(extracted.Succeeded, string.Join("; ", extracted.Errors));
        Assert.Equal("from-a", File.ReadAllText(Path.Combine(dest, "same.txt")));
        Assert.Equal("from-b", File.ReadAllText(Path.Combine(dest, "same (2).txt")));
    }

    [Fact]
    public async Task CreateTar_SkipsMissingSourcesReportsErrorsAndCleansTemps()
    {
        using var ws = new TempWorkspace("tar-create-errors");
        string existing = ws.Write("work/existing.txt", "ok");
        string tar = ws.PathOf("out/partial.tar");

        var partial = await ArchiveService.CreateTarAsync([existing, ws.PathOf("work/missing.txt")], tar);
        Assert.False(partial.Succeeded);
        Assert.Equal(ArchiveFormat.Tar, partial.Format);
        Assert.True(File.Exists(tar));
        Assert.Equal(1, partial.FilesAdded);
        Assert.Equal(1, partial.Skipped);
        Assert.Contains(partial.Errors, e => e.Contains("missing.txt") && e.Contains("找不到"));
        Assert.Equal(["existing.txt"], ReadTarEntryNames(tar));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));

        string allMissing = ws.PathOf("out/all-missing.tar");
        var missingOnly = await ArchiveService.CreateTarAsync([ws.PathOf("work/nope.txt")], allMissing);
        Assert.False(missingOnly.Succeeded);
        Assert.Equal(0, missingOnly.FilesAdded);
        Assert.False(File.Exists(allMissing));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));

        var noSources = await ArchiveService.CreateTarGzAsync([], ws.PathOf("out/none.tar.gz"));
        Assert.False(noSources.Succeeded);
        Assert.Contains("未选择", noSources.Message);
        Assert.Equal(ArchiveFormat.TarGz, noSources.Format);
        Assert.False(File.Exists(ws.PathOf("out/none.tar.gz")));
    }

    [Fact]
    public async Task CreateTar_RejectsInvalidOptionsFolderTargetsAndEntryLimits()
    {
        using var ws = new TempWorkspace("tar-create-limits");
        string existing = ws.Write("work/existing.txt", "ok");
        string second = ws.Write("work/second.txt", "two");

        string folderDest = ws.Dir("out/folder-dest");
        var folderTarget = await ArchiveService.CreateTarAsync([existing], folderDest);
        Assert.False(folderTarget.Succeeded);
        Assert.Contains("文件夹", folderTarget.Message);

        var invalidOptions = await ArchiveService.CreateTarAsync([existing], ws.PathOf("out/invalid.tar"), new ArchiveCreateOptions(MaxEntries: 0));
        Assert.False(invalidOptions.Succeeded);
        Assert.Contains("无效", invalidOptions.Message);

        var tooMany = await ArchiveService.CreateTarGzAsync([existing, second], ws.PathOf("out/too-many.tar.gz"), new ArchiveCreateOptions(MaxEntries: 1));
        Assert.False(tooMany.Succeeded);
        Assert.Contains("超过上限", tooMany.Message);
        Assert.False(File.Exists(ws.PathOf("out/too-many.tar.gz")));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));

        var unsupported = await ArchiveService.CreateArchiveAsync([existing], ws.PathOf("out/nope.gz"), ArchiveFormat.GZip);
        Assert.False(unsupported.Succeeded);
        Assert.Contains("不支持", unsupported.Message);
        Assert.False(File.Exists(ws.PathOf("out/nope.gz")));

        string existingArchive = ws.Write("out/overwrite.tar", "old");
        var overwritten = await ArchiveService.CreateTarAsync([existing], existingArchive);
        Assert.True(overwritten.Succeeded, string.Join("; ", overwritten.Errors));
        Assert.Equal(["existing.txt"], ReadTarEntryNames(existingArchive));
    }

    [Fact]
    public async Task CreateTar_CancellationDeletesTempAndPreCanceledTokenCreatesNothing()
    {
        using var ws = new TempWorkspace("tar-create-cancel");
        string first = ws.Write("work/first.txt", new string('a', 64 * 1024));
        string second = ws.Write("work/second.txt", new string('b', 64 * 1024));
        string tar = ws.PathOf("out/cancel.tar.gz");
        using var cts = new CancellationTokenSource();
        var progress = new InlineProgress(p => { if (p.Completed >= 1) cts.Cancel(); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveService.CreateTarGzAsync([first, second], tar, progress: progress, ct: cts.Token));

        Assert.False(File.Exists(tar));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));

        using var precanceled = new CancellationTokenSource();
        precanceled.Cancel();
        string preTar = ws.PathOf("out/pre.tar");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveService.CreateTarAsync([first], preTar, ct: precanceled.Token));
        Assert.False(File.Exists(preTar));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task CreateTar_HonorsPauseGateAndResumesToCompleteArchive()
    {
        using var ws = new TempWorkspace("tar-create-gate");
        byte[] payload = Enumerable.Range(0, 256 * 1024).Select(i => (byte)(i * 31)).ToArray();
        string source = ws.WriteBytes("work/data.bin", payload);
        string tar = ws.PathOf("out/gated.tar");
        var gate = new OperationPauseGate();
        Assert.True(gate.Pause());

        Task<ArchiveCreateResult> task = ArchiveService.CreateTarAsync([source], tar, gate: gate);
        await Task.Delay(120);
        Assert.False(task.IsCompleted);
        Assert.False(File.Exists(tar));
        Assert.True(gate.Resume());
        var result = await task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        string dest = ws.PathOf("out/gated-out");
        var extracted = await ArchiveService.ExtractAsync(tar, dest);
        Assert.True(extracted.Succeeded, string.Join("; ", extracted.Errors));
        Assert.Equal(payload, File.ReadAllBytes(Path.Combine(dest, "data.bin")));
    }

    [Fact]
    public void SuggestArchivePath_SupportsFormatsAndDisambiguates()
    {
        using var ws = new TempWorkspace("suggest-formats");
        string outDir = ws.Dir("out");

        Assert.Equal(Path.Combine(outDir, "report.zip"), ArchiveService.SuggestArchivePath(outDir, "report"));
        Assert.Equal(Path.Combine(outDir, "report.zip"), ArchiveService.SuggestArchivePath(outDir, "report.zip", ArchiveFormat.Zip));
        Assert.Equal(Path.Combine(outDir, "report.tar"), ArchiveService.SuggestArchivePath(outDir, "report", ArchiveFormat.Tar));
        Assert.Equal(Path.Combine(outDir, "report.tar"), ArchiveService.SuggestArchivePath(outDir, "report.tar", ArchiveFormat.Tar));
        Assert.Equal(Path.Combine(outDir, "report.tar.gz"), ArchiveService.SuggestArchivePath(outDir, "report", ArchiveFormat.TarGz));
        Assert.Equal(Path.Combine(outDir, "report.tar.gz"), ArchiveService.SuggestArchivePath(outDir, "report.tar.gz", ArchiveFormat.TarGz));
        Assert.Equal(Path.Combine(outDir, "report.tar.gz"), ArchiveService.SuggestArchivePath(outDir, "report.tgz", ArchiveFormat.TarGz));
        Assert.Equal(Path.Combine(outDir, "Archive.tar"), ArchiveService.SuggestArchivePath(outDir, "   ", ArchiveFormat.Tar));
        Assert.Equal(Path.Combine(outDir, "Archive.tar.gz"), ArchiveService.SuggestArchivePath(outDir, "", ArchiveFormat.TarGz));

        ws.Write("out/report.tar", "placeholder");
        Assert.Equal(Path.Combine(outDir, "report (2).tar"), ArchiveService.SuggestArchivePath(outDir, "report", ArchiveFormat.Tar));
        ws.Write("out/report (2).tar", "placeholder");
        Assert.Equal(Path.Combine(outDir, "report (3).tar"), ArchiveService.SuggestArchivePath(outDir, "report", ArchiveFormat.Tar));
        ws.Write("out/report.tar.gz", "placeholder");
        Assert.Equal(Path.Combine(outDir, "report (2).tar.gz"), ArchiveService.SuggestArchivePath(outDir, "report", ArchiveFormat.TarGz));
        Assert.Equal(Path.Combine(outDir, "report.zip"), ArchiveService.SuggestArchivePath(outDir, "report", ArchiveFormat.Zip));
    }

    // ---- Store + UI compression integration ------------------------------------------------------

    [Fact]
    public async Task Store_CompressSelectedAsAsync_TarCreatesSelectsToastsUndoesAndPaletteListsCommands()
    {
        using var ws = new TempWorkspace("store-compress-tar");
        string data = ws.Dir("profile/data");
        string alpha = ws.Write("profile/data/alpha.txt", "hello");
        ws.Write("profile/data/folder/beta.txt", "world");
        using var store = await OpenStoreAsync(ws, data);

        var palette = store.BuildPaletteItems("");
        Assert.Contains(palette, p => p.Id == "cmd-compress-tar" && p.Title == "压缩为 TAR");
        Assert.Contains(palette, p => p.Id == "cmd-compress-tar-gz" && p.Title == "压缩为 TAR.GZ");
        Assert.Contains(palette, p => p.Id == "cmd-compress-zip" && p.Title == "压缩为 ZIP");

        store.SelectSingle(alpha);
        Assert.True(store.CanCompressSelection());
        var single = await store.CompressSelectedAsAsync(ArchiveFormat.Tar);

        Assert.True(single.Succeeded, string.Join("; ", single.Errors));
        Assert.Equal(ArchiveFormat.Tar, single.Format);
        Assert.Equal(1, single.FilesAdded);
        string alphaTar = ws.PathOf("profile/data/alpha.tar");
        Assert.True(File.Exists(alphaTar));
        Assert.Equal(alphaTar, single.ZipPath);
        Assert.Equal("alpha.tar", store.SelectedEntries().Single().Name);
        Assert.Contains("压缩", store.UndoLabel);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);
        Assert.Equal(["alpha.txt"], ReadTarEntryNames(alphaTar));
        Assert.Contains(store.TaskHistory, t => t.Status == OperationTaskStatus.Completed && t.KindLabel == "压缩为 TAR");
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));

        await store.UndoAsync();
        Assert.False(File.Exists(alphaTar));
        Assert.Equal("hello", File.ReadAllText(alpha));
        Assert.False(store.CanUndo);

        string folder = ws.PathOf("profile/data/folder");
        var created = await store.CompressSelectionToAsync([Entry(store, "alpha.txt"), Entry(store, "folder")], ArchiveFormat.TarGz);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors));
        Assert.Equal(ArchiveFormat.TarGz, created.Format);
        Assert.Equal(2, created.FilesAdded);
        Assert.Equal(1, created.DirectoriesAdded);
        string multi = ws.PathOf("profile/data/Archive.tar.gz");
        Assert.True(File.Exists(multi));
        Assert.Equal(multi, created.ZipPath);
        Assert.Equal(["alpha.txt", "folder/", "folder/beta.txt"], ReadTarGzEntryNames(multi));
        Assert.Equal("Archive.tar.gz", store.SelectedEntries().Single().Name);
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);
        Assert.Contains(store.TaskHistory, t => t.Status == OperationTaskStatus.Completed && t.KindLabel == "压缩为 TAR.GZ");
        Assert.True(Directory.Exists(folder));

        await store.UndoAsync();
        Assert.False(File.Exists(multi));
        Assert.Equal("hello", File.ReadAllText(alpha));

        string custom = ws.PathOf("profile/data/custom-name.tar.gz");
        var lower = await store.CompressAsync([Entry(store, "alpha.txt")], custom, ArchiveFormat.TarGz);
        Assert.True(lower.Succeeded, string.Join("; ", lower.Errors));
        Assert.Equal(custom, lower.ZipPath);
        Assert.Equal(ArchiveFormat.TarGz, lower.Format);
        Assert.False(store.CanUndo);
        Assert.Equal(["alpha.txt"], ReadTarGzEntryNames(custom));

        var badFormat = await store.CompressAsync([Entry(store, "alpha.txt")], ws.PathOf("profile/data/bad.gz"), ArchiveFormat.GZip);
        Assert.False(badFormat.Succeeded);
        Assert.Contains("不支持", badFormat.Message);
    }

    [Fact]
    public async Task Store_CompressTarGz_QueueReportsFormatPauseCancelCleansTemps()
    {
        using var ws = new TempWorkspace("store-compress-queue");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/alpha.txt", "hello");
        using var store = await OpenStoreAsync(ws, data);

        var actualStarted = new TaskCompletionSource<TaskState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.TaskStartObserver = async (task, ct) =>
        {
            actualStarted.TrySetResult(task);
            await hold.Task.WaitAsync(ct);
        };

        Task<ArchiveCreateResult> compress = store.CompressSelectionToAsync([Entry(store, "alpha.txt")], ArchiveFormat.TarGz);
        TaskState active = await actualStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("压缩为 TAR.GZ", active.KindLabel);
        Assert.Equal("正在压缩为 TAR.GZ", active.Label);
        Assert.Equal(OperationTaskStatus.Running, active.Status);
        Assert.Single(store.ActiveTasks);

        Assert.True(store.PauseTask(active.Id));
        Assert.Equal(OperationTaskStatus.Paused, store.ActiveTasks.Single(t => t.Id == active.Id).Status);
        Assert.True(store.CancelTask(active.Id));

        var result = await compress.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(result.Succeeded);
        Assert.Equal(ArchiveFormat.TarGz, result.Format);
        Assert.False(File.Exists(ws.PathOf("profile/data/alpha.tar.gz")));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));
        Assert.True(await WaitUntilAsync(() => store.ActiveTasks.Count == 0 && store.TaskHistory.Any(t => t.Id == active.Id && t.Status == OperationTaskStatus.Cancelled)));
        Assert.Equal("压缩为 TAR.GZ", store.TaskHistory.Single(t => t.Id == active.Id).KindLabel);
        hold.TrySetResult();
        store.TaskStartObserver = null;
    }

    [Fact]
    public async Task Ui_ContextMenuCompressTarGz_CreatesArchiveToastUndoAndZeroDiagnostics()
    {
        using var ws = new TempWorkspace("ui-compress-targz");
        string data = ws.Dir("profile/data");
        string alpha = ws.Write("profile/data/alpha.txt", "hello");
        ws.Write("profile/data/folder/beta.txt", "world");
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        int index = store.CurrentRows.Select((e, i) => (e, i)).First(x => x.e.Name == "alpha.txt").i;
        app.RightClick(app.RequireById("row-" + index));
        app.Pump(2);
        Assert.NotNull(store.ContextMenu.Peek());
        Assert.NotNull(app.FindById("ctx-compress-zip"));
        Assert.NotNull(app.FindById("ctx-compress-tar"));
        Assert.NotNull(app.FindById("ctx-compress-tar-gz"));

        app.Click(app.RequireById("ctx-compress-tar-gz"));
        string archive = ws.PathOf("profile/data/alpha.tar.gz");
        Assert.True(app.WaitUntil(() => File.Exists(archive) && store.IsSelected(archive) && store.Notice.Peek()?.ActionLabel == "撤销"));
        app.Pump(3);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Contains("压缩", store.UndoLabel);
        Assert.Equal(["alpha.txt"], ReadTarGzEntryNames(archive));
        Assert.Single(store.SelectedEntries());
        Assert.Equal("alpha.tar.gz", store.SelectedEntries()[0].Name);

        app.Click(app.RequireById("toast-action"));
        Assert.True(app.WaitUntil(() => !File.Exists(archive)));
        app.Pump(3);
        Assert.True(File.Exists(alpha));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));
    }

    // ---- Ogg / Opus --------------------------------------------------------------------------------

    static void WriteU32LE(List<byte> list, uint value)
    {
        list.Add((byte)(value & 0xFF));
        list.Add((byte)((value >> 8) & 0xFF));
        list.Add((byte)((value >> 16) & 0xFF));
        list.Add((byte)((value >> 24) & 0xFF));
    }

    static void WriteAscii(List<byte> list, string text) => list.AddRange(Encoding.ASCII.GetBytes(text));

    static byte[] BuildVorbisCommentBlock(params (string Key, string Value)[] tags)
    {
        var data = new List<byte>();
        WriteU32LE(data, 4);
        WriteAscii(data, "awaf");
        WriteU32LE(data, (uint)tags.Length);
        foreach (var (key, value) in tags)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(key + "=" + value);
            WriteU32LE(data, (uint)bytes.Length);
            data.AddRange(bytes);
        }
        return data.ToArray();
    }

    static byte[] BuildOggPage(byte[] packet, byte headerType, long granule, uint serial, uint sequence)
    {
        int full = packet.Length / 255;
        int rem = packet.Length % 255;
        var lacing = new List<byte>();
        for (int i = 0; i < full; i++) lacing.Add(255);
        lacing.Add((byte)rem);
        var page = new List<byte>();
        WriteAscii(page, "OggS");
        page.Add(0);
        page.Add(headerType);
        Span<byte> buffer = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(buffer, granule);
        page.AddRange(buffer.ToArray());
        WriteU32LE(page, serial);
        WriteU32LE(page, sequence);
        WriteU32LE(page, 0); // checksum is not validated by the bounded metadata parser
        page.Add((byte)lacing.Count);
        page.AddRange(lacing);
        page.AddRange(packet);
        return page.ToArray();
    }

    static byte[] BuildOggVorbis(int sampleRate = 44100, int channels = 2, double seconds = 3.0)
    {
        const uint serial = 1001u;
        var id = new List<byte> { 1 };
        WriteAscii(id, "vorbis");
        WriteU32LE(id, 0);
        id.Add((byte)channels);
        WriteU32LE(id, (uint)sampleRate);
        WriteU32LE(id, 0);
        WriteU32LE(id, 128000);
        WriteU32LE(id, 0);
        id.Add(0xB8);
        id.Add(1);

        var comment = new List<byte> { 3 };
        WriteAscii(comment, "vorbis");
        comment.AddRange(BuildVorbisCommentBlock(
            ("TITLE", "Ogg Song"),
            ("ARTIST", "Ogg Artist"),
            ("ALBUM", "Ogg Album"),
            ("DATE", "2021-05-06")));

        byte[] audio = [0xFF, 0xF8, 0x00, 0x01, 0x02, 0x03, 0x04, 0x05];
        return Concat(
            BuildOggPage(id.ToArray(), 0x02, 0, serial, 0),
            BuildOggPage(comment.ToArray(), 0x00, 0, serial, 1),
            BuildOggPage(audio, 0x04, (long)Math.Round(sampleRate * seconds), serial, 2));
    }

    static byte[] BuildOggOpus(int channels = 2, int preSkip = 312, double seconds = 2.0)
    {
        const uint serial = 2002u;
        var head = new List<byte>();
        WriteAscii(head, "OpusHead");
        head.Add(1);
        head.Add((byte)channels);
        head.Add((byte)(preSkip & 0xFF));
        head.Add((byte)((preSkip >> 8) & 0xFF));
        WriteU32LE(head, 48000);
        head.Add(0);
        head.Add(0);
        head.Add(0);

        var tags = new List<byte>();
        WriteAscii(tags, "OpusTags");
        tags.AddRange(BuildVorbisCommentBlock(
            ("TITLE", "Opus Track"),
            ("ARTIST", "Opus Artist"),
            ("ALBUM", "Opus Album"),
            ("DATE", "2024-01-02")));

        byte[] audio = [0xF8, 0xFF, 0xFE, 0x00, 0x11, 0x22];
        long granule = preSkip + (long)Math.Round(48000 * seconds);
        return Concat(
            BuildOggPage(head.ToArray(), 0x02, 48000, serial, 0),
            BuildOggPage(tags.ToArray(), 0x00, 0, serial, 1),
            BuildOggPage(audio, 0x04, granule, serial, 2));
    }

    [Fact]
    public void OggVorbis_ParsesIdentificationCommentsAndGranuleDuration()
    {
        var meta = MediaMetadata.TryRead(BuildOggVorbis());

        Assert.NotNull(meta);
        Assert.Equal("OGG", meta!.Container);
        Assert.Equal("Vorbis", meta.AudioCodec);
        Assert.Equal("", meta.VideoCodec);
        Assert.Equal(44100, meta.SampleRate);
        Assert.Equal(2, meta.Channels);
        Assert.Equal(TimeSpan.FromSeconds(3), meta.Duration);
        Assert.True(meta.BitrateKbps > 0);
        Assert.Equal("Ogg Song", meta.Title);
        Assert.Equal("Ogg Artist", meta.Artist);
        Assert.Equal("Ogg Album", meta.Album);
        Assert.Equal(2021, meta.Year);
        Assert.True(meta.HasAudio);
        Assert.False(meta.HasVideo);
        Assert.Equal("0:03", meta.DurationText);
        Assert.Equal("44.1 kHz", meta.SampleRateText);
    }

    [Fact]
    public void OggOpus_ParsesHeaderPreSkipFixedSampleRateAndOpusTags()
    {
        var meta = MediaMetadata.TryRead(BuildOggOpus(preSkip: 312, seconds: 2.0));

        Assert.NotNull(meta);
        Assert.Equal("OGG", meta!.Container);
        Assert.Equal("Opus", meta.AudioCodec);
        Assert.Equal(48000, meta.SampleRate);
        Assert.Equal(2, meta.Channels);
        Assert.NotNull(meta.Duration);
        Assert.InRange(meta.Duration!.Value.TotalSeconds, 1.99, 2.01);
        Assert.Equal("Opus Track", meta.Title);
        Assert.Equal("Opus Artist", meta.Artist);
        Assert.Equal("Opus Album", meta.Album);
        Assert.Equal(2024, meta.Year);
        Assert.True(meta.BitrateKbps > 0);
    }

    [Fact]
    public void Ogg_CorruptTruncatedOrUnsupported_ReturnsNullSafely()
    {
        Assert.Null(MediaMetadata.TryRead(Encoding.ASCII.GetBytes("OggS not a page")));
        Assert.Null(MediaMetadata.TryRead(new byte[] { (byte)'O', (byte)'g', (byte)'g', (byte)'S', 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }));
        byte[] vorbis = BuildOggVorbis();
        Assert.Null(MediaMetadata.TryRead(vorbis.AsSpan(0, 20)));
        Assert.Null(MediaMetadata.TryRead(vorbis.AsSpan(0, 6)));
        byte[] opus = BuildOggOpus();
        Assert.Null(MediaMetadata.TryRead(opus.AsSpan(0, 10)));
        byte[] badVersion = vorbis.ToArray();
        badVersion[4] = 1;
        Assert.Null(MediaMetadata.TryRead(badVersion));
        Assert.Null(MediaMetadata.TryRead(Encoding.ASCII.GetBytes("not ogg audio")));
    }

    // ---- Matroska / WebM ---------------------------------------------------------------------------

    static byte[] Concat(params byte[][] parts)
    {
        byte[] result = new byte[parts.Sum(p => p.Length)];
        int pos = 0;
        foreach (byte[] part in parts)
        {
            part.CopyTo(result, pos);
            pos += part.Length;
        }
        return result;
    }

    static byte[] EbmlId(uint id)
    {
        if (id <= 0xFF) return [(byte)id];
        if (id <= 0xFFFF) return [(byte)(id >> 8), (byte)id];
        if (id <= 0xFFFFFF) return [(byte)(id >> 16), (byte)(id >> 8), (byte)id];
        return [(byte)(id >> 24), (byte)(id >> 16), (byte)(id >> 8), (byte)id];
    }

    static byte[] EbmlSize(int size)
    {
        for (int length = 1; length <= 8; length++)
        {
            int bits = 7 * length;
            ulong max = (1UL << bits) - 1;
            if ((ulong)size >= max) continue;
            ulong value = (ulong)(uint)size | (1UL << bits);
            byte[] bytes = new byte[length];
            for (int i = length - 1; i >= 0; i--)
            {
                bytes[i] = (byte)value;
                value >>= 8;
            }
            return bytes;
        }
        throw new ArgumentOutOfRangeException(nameof(size));
    }

    static byte[] EbmlElement(uint id, byte[] payload) => Concat(EbmlId(id), EbmlSize(payload.Length), payload);

    static byte[] EbmlUInt(uint id, ulong value)
    {
        var bytes = new List<byte>();
        if (value == 0) bytes.Add(0);
        while (value > 0)
        {
            bytes.Insert(0, (byte)value);
            value >>= 8;
        }
        return EbmlElement(id, bytes.ToArray());
    }

    static byte[] EbmlString(uint id, string value) => EbmlElement(id, Encoding.UTF8.GetBytes(value));

    static byte[] EbmlFloat(uint id, double value, bool asDouble = true)
    {
        byte[] bytes = new byte[asDouble ? 8 : 4];
        if (asDouble) BinaryPrimitives.WriteDoubleBigEndian(bytes, value);
        else BinaryPrimitives.WriteSingleBigEndian(bytes, (float)value);
        return EbmlElement(id, bytes);
    }

    static byte[] BuildMatroska(string docType, string videoCodec, string audioCodec,
        bool includeVideo = true, bool includeAudio = true, double durationSeconds = 12.5)
    {
        byte[] ebmlHeader = EbmlElement(0x1A45DFA3, Concat(
            EbmlUInt(0x4286, 1),
            EbmlUInt(0x4287, 4),
            EbmlString(0x4282, docType)));

        double durationUnits = durationSeconds * 1000d;
        byte[] info = EbmlElement(0x1549A966, Concat(
            EbmlUInt(0x2AD7B1, 1_000_000),
            EbmlFloat(0x4489, durationUnits, asDouble: true),
            EbmlString(0x7BA9, "WebM Demo")));

        var trackEntries = new List<byte>();
        if (includeVideo)
        {
            trackEntries.AddRange(EbmlElement(0xAE, Concat(
                EbmlUInt(0xD7, 1),
                EbmlUInt(0x83, 1),
                EbmlString(0x86, videoCodec),
                EbmlElement(0xE0, Concat(
                    EbmlUInt(0xB0, 1920),
                    EbmlUInt(0xBA, 1080))))));
        }
        if (includeAudio)
        {
            trackEntries.AddRange(EbmlElement(0xAE, Concat(
                EbmlUInt(0xD7, 2),
                EbmlUInt(0x83, 2),
                EbmlString(0x86, audioCodec),
                EbmlElement(0xE1, Concat(
                    EbmlFloat(0xB5, 48000, asDouble: false),
                    EbmlUInt(0x9F, 2))))));
        }
        byte[] tracks = EbmlElement(0x1654AE6B, Concat(trackEntries.ToArray()));

        byte[] SimpleTag(string name, string value) => EbmlElement(0x67C8, Concat(
            EbmlString(0x45A3, name),
            EbmlString(0x4487, value)));
        byte[] tags = EbmlElement(0x1254C367, EbmlElement(0x7373, Concat(
            SimpleTag("ARTIST", "Awaf Studio"),
            SimpleTag("ALBUM", "Matroska Album"),
            SimpleTag("DATE", "2024-02-03"))));

        byte[] segmentPayload = Concat(info, tracks, tags, EbmlElement(0x1F43B675, new byte[128 * 1024]));
        return Concat(ebmlHeader, EbmlElement(0x18538067, segmentPayload));
    }

    [Fact]
    public void Matroska_ParsesInfoTracksDimensionsCodecsAndTags()
    {
        var meta = MediaMetadata.TryRead(BuildMatroska("matroska", "V_VP9", "A_OPUS"));

        Assert.NotNull(meta);
        Assert.Equal("MKV", meta!.Container);
        Assert.Equal(TimeSpan.FromSeconds(12.5), meta.Duration);
        Assert.Equal(1920, meta.Width);
        Assert.Equal(1080, meta.Height);
        Assert.Equal("VP9", meta.VideoCodec);
        Assert.Equal("Opus", meta.AudioCodec);
        Assert.Equal(48000, meta.SampleRate);
        Assert.Equal(2, meta.Channels);
        Assert.Equal("WebM Demo", meta.Title);
        Assert.Equal("Awaf Studio", meta.Artist);
        Assert.Equal("Matroska Album", meta.Album);
        Assert.Equal(2024, meta.Year);
        Assert.True(meta.BitrateKbps > 0);
        Assert.True(meta.HasVideo);
        Assert.True(meta.HasAudio);
        Assert.Equal("1920 × 1080", meta.ResolutionText);
        Assert.Equal("48 kHz", meta.SampleRateText);
    }

    [Theory]
    [InlineData("webm", "V_VP8", "A_VORBIS", "WebM", "VP8", "Vorbis")]
    [InlineData("webm", "V_AV1", "A_AAC", "WebM", "AV1", "AAC")]
    [InlineData("matroska", "V_MPEG4/ISO/AVC", "A_MPEG/L3", "MKV", "H.264", "MP3")]
    public void Matroska_MapsDocTypeAndCommonCodecIds(string docType, string videoCodecId, string audioCodecId,
        string expectedContainer, string expectedVideo, string expectedAudio)
    {
        var meta = MediaMetadata.TryRead(BuildMatroska(docType, videoCodecId, audioCodecId));

        Assert.NotNull(meta);
        Assert.Equal(expectedContainer, meta!.Container);
        Assert.Equal(expectedVideo, meta.VideoCodec);
        Assert.Equal(expectedAudio, meta.AudioCodec);
    }

    [Fact]
    public void Matroska_SupportsAudioOnlyAndVideoOnlyTracks()
    {
        var audioOnly = MediaMetadata.TryRead(BuildMatroska("webm", "V_VP9", "A_OPUS", includeVideo: false, includeAudio: true));
        Assert.NotNull(audioOnly);
        Assert.Equal("WebM", audioOnly!.Container);
        Assert.False(audioOnly.HasVideo);
        Assert.True(audioOnly.HasAudio);
        Assert.Equal("Opus", audioOnly.AudioCodec);
        Assert.Equal(0, audioOnly.Width);
        Assert.Equal(0, audioOnly.Height);

        var videoOnly = MediaMetadata.TryRead(BuildMatroska("matroska", "V_AV1", "A_OPUS", includeVideo: true, includeAudio: false));
        Assert.NotNull(videoOnly);
        Assert.Equal("MKV", videoOnly!.Container);
        Assert.True(videoOnly.HasVideo);
        Assert.False(videoOnly.HasAudio);
        Assert.Equal("AV1", videoOnly.VideoCodec);
        Assert.Equal("", videoOnly.AudioCodec);
        Assert.Equal(1920, videoOnly.Width);
        Assert.Equal(1080, videoOnly.Height);
    }

    [Fact]
    public void Matroska_CorruptTruncatedOrUnsupported_ReturnsNullSafely()
    {
        byte[] valid = BuildMatroska("matroska", "V_VP9", "A_OPUS");
        Assert.Null(MediaMetadata.TryRead(valid.AsSpan(0, 12)));
        Assert.Null(MediaMetadata.TryRead(valid.AsSpan(0, 40)));
        Assert.Null(MediaMetadata.TryRead(BuildMatroska("foobar", "V_VP9", "A_OPUS")));
        Assert.Null(MediaMetadata.TryRead(EbmlElement(0x1A45DFA3, EbmlString(0x4282, "matroska"))));
        Assert.Null(MediaMetadata.TryRead(Encoding.ASCII.GetBytes("not ebml at all")));
        Assert.Null(MediaMetadata.TryRead(new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0x80, 0x00, 0x00, 0x00, 0x00 }));
        byte[] corruptTrack = EbmlElement(0x1A45DFA3, EbmlString(0x4282, "matroska"));
        Assert.Null(MediaMetadata.TryRead(Concat(corruptTrack, EbmlElement(0x18538067, EbmlElement(0x1654AE6B, new byte[] { 0xAE, 0x80 })))));
    }

    // ---- Preview routing and UI cards -------------------------------------------------------------

    [Fact]
    public async Task PreviewService_ListsTarAndTarGzEntriesAndReportsCorruptArchives()
    {
        using var ws = new TempWorkspace("preview-tar");
        string alpha = ws.Write("profile/data/alpha.txt", "hello");
        string folder = ws.Dir("profile/data/folder");
        ws.Write("profile/data/folder/beta.txt", "world");
        string tar = ws.PathOf("out/bundle.tar");
        string tarGz = ws.PathOf("out/bundle.tar.gz");
        Assert.True((await ArchiveService.CreateTarAsync([alpha, folder], tar)).Succeeded);
        Assert.True((await ArchiveService.CreateTarGzAsync([alpha, folder], tarGz)).Succeeded);

        var tarPreview = PreviewService.Load(tar);
        Assert.Equal(PreviewKind.Archive, tarPreview.Kind);
        Assert.Equal(FileKind.Archive, tarPreview.FileKind);
        Assert.Equal(3, tarPreview.ArchiveEntryCount);
        Assert.Equal(10, tarPreview.ArchiveTotalBytes);
        Assert.False(tarPreview.ArchiveTruncated);
        Assert.Equal(["alpha.txt", "folder/", "folder/beta.txt"], tarPreview.ArchiveEntries!.Select(e => e.Name).ToArray());
        Assert.True(tarPreview.ArchiveEntries![0].IsDirectory == false);
        Assert.True(tarPreview.ArchiveEntries![1].IsDirectory);
        Assert.Contains("3 个条目", tarPreview.Message);

        var gzPreview = PreviewService.Load(tarGz);
        Assert.Equal(PreviewKind.Archive, gzPreview.Kind);
        Assert.Equal(3, gzPreview.ArchiveEntryCount);
        Assert.Equal(10, gzPreview.ArchiveTotalBytes);
        Assert.Equal(["alpha.txt", "folder/", "folder/beta.txt"], gzPreview.ArchiveEntries!.Select(e => e.Name).ToArray());
        Assert.True(gzPreview.ArchiveCompressedBytes > 0);

        string tgz = ws.PathOf("out/bundle.tgz");
        File.Copy(tarGz, tgz);
        var tgzPreview = PreviewService.Load(tgz);
        Assert.Equal(PreviewKind.Archive, tgzPreview.Kind);
        Assert.Equal(3, tgzPreview.ArchiveEntryCount);

        string badTar = ws.Write("out/bad.tar", "this is not a tar archive");
        var badTarPreview = PreviewService.Load(badTar);
        Assert.Equal(PreviewKind.Error, badTarPreview.Kind);
        Assert.Contains("TAR", badTarPreview.Message);
        string badTarGz = ws.Write("out/bad.tar.gz", "this is not gzip");
        var badTarGzPreview = PreviewService.Load(badTarGz);
        Assert.Equal(PreviewKind.Error, badTarGzPreview.Kind);
        Assert.Contains("TAR", badTarGzPreview.Message);
    }

    [Fact]
    public void PreviewService_RoutesOggOpusWebmMkvToMediaAndCorruptFilesToUnsupported()
    {
        using var ws = new TempWorkspace("media-routes-new-formats");
        string ogg = ws.WriteBytes("media/song.ogg", BuildOggVorbis());
        string oga = ws.WriteBytes("media/voice.oga", BuildOggOpus());
        string opus = ws.WriteBytes("media/note.opus", BuildOggOpus());
        string webm = ws.WriteBytes("media/clip.webm", BuildMatroska("webm", "V_VP9", "A_OPUS"));
        string mkv = ws.WriteBytes("media/movie.mkv", BuildMatroska("matroska", "V_MPEG4/ISO/AVC", "A_MPEG/L3"));

        var oggPreview = PreviewService.Load(ogg);
        Assert.Equal(PreviewKind.Media, oggPreview.Kind);
        Assert.Equal(FileKind.Audio, oggPreview.FileKind);
        Assert.Equal("OGG", oggPreview.Media!.Container);
        Assert.Equal("Vorbis", oggPreview.Media.AudioCodec);
        Assert.Equal("Ogg Song", oggPreview.Media.Title);

        var ogaPreview = PreviewService.Load(oga);
        Assert.Equal(PreviewKind.Media, ogaPreview.Kind);
        Assert.Equal(FileKind.Audio, ogaPreview.FileKind);
        Assert.Equal("Opus", ogaPreview.Media!.AudioCodec);

        var opusPreview = PreviewService.Load(opus);
        Assert.Equal(PreviewKind.Media, opusPreview.Kind);
        Assert.Equal(FileKind.Audio, opusPreview.FileKind);
        Assert.Equal("Opus Track", opusPreview.Media!.Title);

        var webmPreview = PreviewService.Load(webm);
        Assert.Equal(PreviewKind.Media, webmPreview.Kind);
        Assert.Equal(FileKind.Video, webmPreview.FileKind);
        Assert.Equal("WebM", webmPreview.Media!.Container);
        Assert.Equal("VP9", webmPreview.Media.VideoCodec);
        Assert.Equal("Opus", webmPreview.Media.AudioCodec);
        Assert.Equal(1920, webmPreview.Media.Width);

        var mkvPreview = PreviewService.Load(mkv);
        Assert.Equal(PreviewKind.Media, mkvPreview.Kind);
        Assert.Equal(FileKind.Video, mkvPreview.FileKind);
        Assert.Equal("MKV", mkvPreview.Media!.Container);
        Assert.Equal("H.264", mkvPreview.Media.VideoCodec);
        Assert.Equal("MP3", mkvPreview.Media.AudioCodec);

        Assert.Equal(FileKind.Audio, FileClassifier.Classify("song.ogg", false));
        Assert.Equal(FileKind.Audio, FileClassifier.Classify("voice.oga", false));
        Assert.Equal(FileKind.Audio, FileClassifier.Classify("note.opus", false));
        Assert.Equal(FileKind.Video, FileClassifier.Classify("clip.webm", false));
        Assert.Equal(FileKind.Video, FileClassifier.Classify("movie.mkv", false));
        Assert.Equal(FileKind.Archive, FileClassifier.Classify("bundle.tar.gz", false));

        string badOgg = ws.Write("media/broken.ogg", "OggS still not valid");
        string badOga = ws.Write("media/broken.oga", "not ogg at all");
        string badWebm = ws.Write("media/broken.webm", "not webm at all");
        string badMkv = ws.WriteBytes("media/broken.mkv", [0x1A, 0x45, 0xDF, 0xA3, 0x80]);
        foreach (string bad in new[] { badOgg, badOga, badWebm, badMkv })
        {
            var preview = PreviewService.Load(bad);
            Assert.Equal(PreviewKind.Unsupported, preview.Kind);
            Assert.Null(preview.Media);
            Assert.False(string.IsNullOrWhiteSpace(preview.Message));
        }
    }

    [Fact]
    public void MediaPreview_WebMAndOgg_RenderCardsInPaneWithZeroDiagnostics()
    {
        using var ws = new TempWorkspace("ui-media-new-formats");
        string data = ws.Dir("media");
        ws.WriteBytes("media/clip.webm", BuildMatroska("webm", "V_VP9", "A_OPUS"));
        ws.WriteBytes("media/song.ogg", BuildOggVorbis());

        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        Assert.True(store.SelectPath(ws.PathOf("media/clip.webm")));
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Media, Name: "clip.webm" }),
            "webm preview never resolved");
        app.Pump(3);
        var webmPreview = store.Preview.Peek().Data!;
        Assert.Equal(FileKind.Video, webmPreview.FileKind);
        var webmCard = app.Descendants().FirstOrDefault(e => e.HasClass("preview-media-card"));
        Assert.NotNull(webmCard);
        Assert.Contains("WebM", webmCard!.TextContent);
        Assert.Contains("1920 × 1080", webmCard.TextContent);
        Assert.Contains("VP9", webmCard.TextContent);
        Assert.Contains("Opus", webmCard.TextContent);
        Assert.Contains("0:12", webmCard.TextContent);
        Assert.Contains("WebM Demo", webmCard.TextContent);

        Assert.True(store.SelectPath(ws.PathOf("media/song.ogg")));
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Media, Name: "song.ogg" }),
            "ogg preview never resolved");
        app.Pump(3);
        var oggCard = app.Descendants().FirstOrDefault(e => e.HasClass("preview-media-card"));
        Assert.NotNull(oggCard);
        Assert.Contains("OGG", oggCard!.TextContent);
        Assert.Contains("Vorbis", oggCard.TextContent);
        Assert.Contains("44.1 kHz", oggCard.TextContent);
        Assert.Contains("Ogg Song", oggCard.TextContent);
        Assert.Contains("Ogg Artist", oggCard.TextContent);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
