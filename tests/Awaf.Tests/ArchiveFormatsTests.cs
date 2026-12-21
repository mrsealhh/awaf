using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class ArchiveFormatsTests
{
    static readonly DateTimeOffset TarTimestamp = new(2024, 6, 7, 8, 9, 10, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2024, 6, 7, 8, 9, 10)));

    sealed class InlineProgress(Action<FileOperationProgress> report) : IProgress<FileOperationProgress>
    {
        public void Report(FileOperationProgress value) => report(value);
    }

    static byte[] GzipBytes(byte[] data)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(data, 0, data.Length);
        return output.ToArray();
    }

    static void WriteGz(string path, byte[] data)
    {
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        File.WriteAllBytes(path, GzipBytes(data));
    }

    static void WriteGzText(string path, string content, Encoding? encoding = null)
        => WriteGz(path, (encoding ?? Encoding.UTF8).GetBytes(content));

    static byte[] BuildTar(params (string Name, string Content)[] entries)
    {
        using var output = new MemoryStream();
        using (var writer = new TarWriter(output, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                TarEntry entry;
                if (name.EndsWith('/'))
                {
                    entry = new PaxTarEntry(TarEntryType.Directory, name)
                    {
                        ModificationTime = TarTimestamp,
                    };
                }
                else
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(content);
                    entry = new PaxTarEntry(TarEntryType.RegularFile, name)
                    {
                        DataStream = new MemoryStream(bytes),
                        ModificationTime = TarTimestamp,
                    };
                }
                writer.WriteEntry(entry);
            }
        }
        return output.ToArray();
    }

    static string WriteTar(string path, params (string Name, string Content)[] entries)
    {
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        File.WriteAllBytes(path, BuildTar(entries));
        return path;
    }

    static string WriteTarGz(string path, params (string Name, string Content)[] entries)
    {
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        File.WriteAllBytes(path, GzipBytes(BuildTar(entries)));
        return path;
    }

    static byte[] BuildTarWithSpecialEntries()
    {
        using var output = new MemoryStream();
        using (var writer = new TarWriter(output, TarEntryFormat.Pax, leaveOpen: true))
        {
            void AddText(string name, string content)
            {
                writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name)
                {
                    DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content)),
                    ModificationTime = TarTimestamp,
                });
            }

            AddText("../escape.txt", "bad");
            AddText("a/../../escape2.txt", "bad");
            AddText("/rooted.txt", "bad");
            AddText("C:\\evil.txt", "bad");
            AddText("..\\backslash-escape.txt", "bad");
            AddText("safe/inside.txt", "ok");
            AddText("safe/./nested-ok.txt", "ok2");
            writer.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "safe/link") { LinkName = "../outside.txt" });
            writer.WriteEntry(new PaxTarEntry(TarEntryType.HardLink, "safe/hard") { LinkName = "safe/inside.txt" });
            writer.WriteEntry(new PaxTarEntry(TarEntryType.Fifo, "special/fifo"));
            writer.WriteEntry(new PaxTarEntry(TarEntryType.CharacterDevice, "special/dev")
            {
                DeviceMajor = 1,
                DeviceMinor = 3,
            });
        }
        return output.ToArray();
    }

    static async Task<AwafStore> OpenStoreAsync(TempWorkspace ws, string folder)
    {
        var store = new AwafStore(persist: true, settingsPath: ws.PathOf("profile/settings.json"), restoreSession: false, autoLoad: false);
        await store.NavigateAsync(folder);
        await TempWorkspace.WaitAsync(() =>
            !store.Listing.Peek().Loading &&
            store.Listing.Peek().LoadedAt != DateTime.MinValue &&
            string.Equals(store.Listing.Peek().Path, Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase));
        return store;
    }

    static FileEntry Entry(AwafStore store, string name) =>
        store.Listing.Peek().Entries.Single(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    static string[] ReadZipEntryNames(string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        return archive.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
    }

    [Fact]
    public void DetectFormat_UsesCompoundExtensionsAndContentSniffing()
    {
        Assert.Equal(ArchiveFormat.Zip, ArchiveService.DetectFormat("a.zip"));
        Assert.Equal(ArchiveFormat.Zip, ArchiveService.DetectFormat("A.ZIP"));
        Assert.Equal(ArchiveFormat.Tar, ArchiveService.DetectFormat("a.tar"));
        Assert.Equal(ArchiveFormat.TarGz, ArchiveService.DetectFormat("a.tar.gz"));
        Assert.Equal(ArchiveFormat.TarGz, ArchiveService.DetectFormat("a.TAR.GZ"));
        Assert.Equal(ArchiveFormat.TarGz, ArchiveService.DetectFormat("a.tgz"));
        Assert.Equal(ArchiveFormat.GZip, ArchiveService.DetectFormat("a.gz"));
        Assert.Null(ArchiveService.DetectFormat("a.7z"));
        Assert.Null(ArchiveService.DetectFormat(""));
        Assert.Null(ArchiveService.DetectFormat(null));
        Assert.True(ArchiveService.IsSupportedArchive("backup.tar.gz"));
        Assert.False(ArchiveService.IsSupportedArchive("backup.rar"));

        using var ws = new TempWorkspace("format-sniff");

        string zip = ws.PathOf("data/zip-noext");
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        using (var stream = new FileStream(zip, FileMode.Create, FileAccess.Write))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("hello.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("zip-content");
        }
        Assert.Equal(ArchiveFormat.Zip, ArchiveService.DetectFormat(zip));

        string gz = ws.PathOf("data/payload.bin");
        WriteGzText(gz, "gzip-content");
        Assert.Equal(ArchiveFormat.GZip, ArchiveService.DetectFormat(gz));

        string tgz = ws.PathOf("data/archive.bin");
        WriteTarGz(tgz, ("a.txt", "tar-gz-content"));
        Assert.Equal(ArchiveFormat.TarGz, ArchiveService.DetectFormat(tgz));

        string tar = ws.PathOf("data/plain.bin");
        WriteTar(tar, ("a.txt", "tar-content"));
        Assert.Equal(ArchiveFormat.Tar, ArchiveService.DetectFormat(tar));

        Assert.Null(ArchiveService.DetectFormat(ws.PathOf("missing.unknown")));
    }

    [Fact]
    public async Task ExtractTar_ExtractsNestedFilesDirectoriesTimestampsAndProgress()
    {
        using var ws = new TempWorkspace("tar-normal");
        string tar = WriteTar(ws.PathOf("input/sample.tar"),
            ("docs/readme.txt", "hello"),
            ("docs/sub/data.txt", "world!"),
            ("empty/", ""));
        string dest = ws.PathOf("output/extracted");
        var progress = new List<FileOperationProgress>();

        var result = await ArchiveService.ExtractAsync(tar, dest, progress: new InlineProgress(progress.Add));

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(PathUtil.NormalizeOrThrow(dest), result.DestinationDirectory);
        Assert.Equal(2, result.FilesExtracted);
        Assert.Equal(3, result.DirectoriesCreated);
        Assert.Equal(11, result.BytesExtracted);
        Assert.Equal(0, result.Skipped);
        Assert.Empty(result.Errors);
        Assert.Equal("hello", File.ReadAllText(Path.Combine(dest, "docs", "readme.txt")));
        Assert.Equal("world!", File.ReadAllText(Path.Combine(dest, "docs", "sub", "data.txt")));
        Assert.True(Directory.Exists(Path.Combine(dest, "empty")));

        double delta = Math.Abs((File.GetLastWriteTime(Path.Combine(dest, "docs", "readme.txt")) - TarTimestamp.DateTime).TotalSeconds);
        Assert.True(delta <= 5, $"timestamp drift too large: {delta}s");

        Assert.NotEmpty(progress);
        Assert.All(progress, p => Assert.Equal("解压", p.Kind));
        Assert.Equal(2, progress[^1].Total);
        Assert.Equal(2, progress[^1].Completed);
        Assert.Equal(11, progress[^1].BytesTotal);
        Assert.Equal(11, progress[^1].BytesDone);
    }

    [Fact]
    public async Task ExtractTarGzAndTgz_ExtractAndStoreSuggestsCompoundBaseFolder()
    {
        using var ws = new TempWorkspace("tar-gz");
        string tarGz = WriteTarGz(ws.PathOf("input/backup.tar.gz"),
            ("docs/readme.txt", "hello"),
            ("docs/sub/data.txt", "world!"));
        string tgz = WriteTarGz(ws.PathOf("input/other.tgz"),
            ("nested/only.txt", "tgz"));

        Assert.Equal(ArchiveFormat.TarGz, ArchiveService.DetectFormat(tarGz));
        var tarGzResult = await ArchiveService.ExtractAsync(tarGz, ws.PathOf("out/tar-gz"));
        Assert.True(tarGzResult.Succeeded, string.Join("; ", tarGzResult.Errors));
        Assert.Equal(2, tarGzResult.FilesExtracted);
        Assert.Equal("hello", File.ReadAllText(ws.PathOf("out/tar-gz/docs/readme.txt")));
        Assert.Equal("world!", File.ReadAllText(ws.PathOf("out/tar-gz/docs/sub/data.txt")));

        Assert.Equal(ArchiveFormat.TarGz, ArchiveService.DetectFormat(tgz));
        var tgzResult = await ArchiveService.ExtractAsync(tgz, ws.PathOf("out/tgz"));
        Assert.True(tgzResult.Succeeded, string.Join("; ", tgzResult.Errors));
        Assert.Equal("tgz", File.ReadAllText(ws.PathOf("out/tgz/nested/only.txt")));

        Assert.Equal(Path.Combine(ws.Root, "input", "backup"), ArchiveService.SuggestExtractDirectory(tarGz));
        Assert.Equal(Path.Combine(ws.Root, "input", "other"), ArchiveService.SuggestExtractDirectory(tgz));
        Assert.Equal(Path.Combine(ws.Root, "input", "notes.txt"), ArchiveService.SuggestExtractDirectory(ws.PathOf("input/notes.txt.gz")));

        string data = ws.Dir("profile/data");
        WriteTarGz(ws.PathOf("profile/data/backup.tar.gz"), ("hello.txt", "hi"), ("sub/inner.txt", "inner"));
        using var store = await OpenStoreAsync(ws, data);
        var entry = Entry(store, "backup.tar.gz");
        Assert.True(store.CanExtractArchive(entry));

        var result = await store.ExtractArchiveToSubfolderAsync(entry);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(2, result.FilesExtracted);
        string folder = ws.PathOf("profile/data/backup");
        Assert.True(Directory.Exists(folder));
        Assert.False(Directory.Exists(ws.PathOf("profile/data/backup.tar")));
        Assert.Equal("hi", File.ReadAllText(Path.Combine(folder, "hello.txt")));
        Assert.Equal("inner", File.ReadAllText(Path.Combine(folder, "sub", "inner.txt")));
        Assert.Equal("backup", store.SelectedEntries().Single().Name);
        Assert.True(store.CanUndo);
        Assert.Contains("解压", store.UndoLabel);
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);

        await store.UndoAsync();
        Assert.False(Directory.Exists(folder));
        Assert.True(File.Exists(ws.PathOf("profile/data/backup.tar.gz")));
    }

    [Fact]
    public async Task ExtractTar_RejectsZipSlipAndSkipsSpecialEntriesSafely()
    {
        using var ws = new TempWorkspace("tar-slip");
        string tar = ws.PathOf("data/slip.tar");
        Directory.CreateDirectory(Path.GetDirectoryName(tar)!);
        File.WriteAllBytes(tar, BuildTarWithSpecialEntries());
        string dest = ws.PathOf("data/extract");

        var result = await ArchiveService.ExtractAsync(tar, dest);

        Assert.False(result.Succeeded);
        Assert.Equal(2, result.FilesExtracted);
        Assert.Equal(9, result.Skipped);
        Assert.Equal(9, result.Errors.Count);
        Assert.Contains(result.Errors, e => e.Contains("escape.txt") && e.Contains("跳过"));
        Assert.Contains(result.Errors, e => e.Contains("符号链接") && e.Contains("safe/link"));
        Assert.Equal("ok", File.ReadAllText(Path.Combine(dest, "safe", "inside.txt")));
        Assert.Equal("ok2", File.ReadAllText(Path.Combine(dest, "safe", "nested-ok.txt")));

        Assert.False(File.Exists(dest + "/safe/link"));
        Assert.False(File.Exists(Path.Combine(dest, "safe", "link")));
        Assert.False(File.Exists(Path.Combine(dest, "safe", "hard")));
        Assert.False(Directory.Exists(Path.Combine(dest, "special")));
        Assert.False(File.Exists(ws.PathOf("escape.txt")));
        Assert.False(File.Exists(ws.PathOf("escape2.txt")));
        Assert.False(File.Exists(ws.PathOf("data/escape.txt")));
        Assert.False(File.Exists(ws.PathOf("data/escape2.txt")));
        Assert.False(File.Exists(ws.PathOf("rooted.txt")));

        string[] files = Directory.EnumerateFiles(ws.Root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(ws.Root, f).Replace('\\', '/'))
            .OrderBy(f => f)
            .ToArray();
        Assert.Equal(["data/extract/safe/inside.txt", "data/extract/safe/nested-ok.txt", "data/slip.tar"], files);
    }

    [Fact]
    public async Task ExtractGz_ExtractsSingleFileHandlesConflictsCorruptionAndLimits()
    {
        using (var ws = new TempWorkspace("gz-normal"))
        {
            string gz = ws.PathOf("data/notes.txt.gz");
            WriteGzText(gz, "hello gzip");
            string dest = ws.PathOf("out/extract");
            var progress = new List<FileOperationProgress>();

            var result = await ArchiveService.ExtractAsync(gz, dest, progress: new InlineProgress(progress.Add));

            Assert.True(result.Succeeded, string.Join("; ", result.Errors));
            Assert.Equal(1, result.FilesExtracted);
            Assert.Equal(0, result.DirectoriesCreated);
            Assert.Equal(10, result.BytesExtracted);
            Assert.Equal("hello gzip", File.ReadAllText(Path.Combine(dest, "notes.txt")));
            Assert.NotEmpty(progress);
            Assert.All(progress, p => Assert.Equal("解压", p.Kind));
            Assert.Equal(1, progress[^1].Total);
            Assert.Equal(1, progress[^1].Completed);
            Assert.Equal(10, progress[^1].BytesDone);
            Assert.Equal(10, progress[^1].BytesTotal);

            var renamed = await ArchiveService.ExtractAsync(gz, dest);
            Assert.True(renamed.Succeeded, string.Join("; ", renamed.Errors));
            Assert.Equal("hello gzip", File.ReadAllText(Path.Combine(dest, "notes (2).txt")));
        }

        using (var ws = new TempWorkspace("gz-conflicts"))
        {
            string gz = ws.PathOf("pack/notes.txt.gz");
            WriteGzText(gz, "new");

            string overwriteDest = ws.Dir("out/overwrite");
            ws.Write("out/overwrite/notes.txt", "old");
            var overwritten = await ArchiveService.ExtractAsync(gz, overwriteDest, new ArchiveExtractOptions(ArchiveConflictPolicy.Overwrite));
            Assert.True(overwritten.Succeeded, string.Join("; ", overwritten.Errors));
            Assert.Equal("new", File.ReadAllText(Path.Combine(overwriteDest, "notes.txt")));
            Assert.False(File.Exists(Path.Combine(overwriteDest, "notes (2).txt")));

            string skipDest = ws.Dir("out/skip");
            ws.Write("out/skip/notes.txt", "old");
            var skipped = await ArchiveService.ExtractAsync(gz, skipDest, new ArchiveExtractOptions(ArchiveConflictPolicy.Skip));
            Assert.True(skipped.Succeeded, string.Join("; ", skipped.Errors));
            Assert.Equal(0, skipped.FilesExtracted);
            Assert.Equal(1, skipped.Skipped);
            Assert.Contains("跳过", skipped.Message);
            Assert.Equal("old", File.ReadAllText(Path.Combine(skipDest, "notes.txt")));
        }

        using (var ws = new TempWorkspace("gz-bad"))
        {
            string bad = ws.Write("bad.gz", "this is not gzip");
            string badDest = ws.PathOf("out/bad");
            var failure = await ArchiveService.ExtractAsync(bad, badDest);
            Assert.False(failure.Succeeded);
            Assert.Equal(0, failure.FilesExtracted);
            Assert.NotEmpty(failure.Errors);
            Assert.True(failure.Message.Contains("GZ") || failure.Message.Contains("损坏"), failure.Message);
            Assert.False(Directory.Exists(badDest));

            string valid = ws.PathOf("valid/data.bin.gz");
            WriteGz(valid, Enumerable.Repeat((byte)0x5A, 100).ToArray());
            string limitDest = ws.PathOf("out/limited");
            var limited = await ArchiveService.ExtractAsync(valid, limitDest, new ArchiveExtractOptions(MaxTotalBytes: 50));
            Assert.False(limited.Succeeded);
            Assert.Contains("超过上限", limited.Message);
            Assert.False(Directory.Exists(limitDest));

            string truncated = ws.PathOf("valid/truncated.txt.gz");
            byte[] gzBytes = GzipBytes(Encoding.UTF8.GetBytes(new string('x', 5000)));
            File.WriteAllBytes(truncated, gzBytes[..(gzBytes.Length / 2)]);
            string truncatedDest = ws.PathOf("out/truncated");
            var broken = await ArchiveService.ExtractAsync(truncated, truncatedDest);
            Assert.False(broken.Succeeded);
            Assert.NotEmpty(broken.Errors);
            Assert.False(Directory.Exists(truncatedDest));

            Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));
        }
    }

    [Fact]
    public async Task ExtractGz_CancellationCleansUpTempAndNewDestination()
    {
        using var ws = new TempWorkspace("gz-cancel");
        string gz = ws.PathOf("big.bin.gz");
        WriteGz(gz, Enumerable.Range(0, 400_000).Select(i => (byte)(i % 251)).ToArray());
        string dest = ws.PathOf("out/cancel");
        using var cts = new CancellationTokenSource();
        var progress = new InlineProgress(p => { if (p.BytesDone > 0) cts.Cancel(); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveService.ExtractAsync(gz, dest, progress: progress, ct: cts.Token));

        Assert.False(Directory.Exists(dest));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));

        using var precanceled = new CancellationTokenSource();
        precanceled.Cancel();
        string preDest = ws.PathOf("out/pre");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveService.ExtractAsync(gz, preDest, ct: precanceled.Token));
        Assert.False(Directory.Exists(preDest));
    }

    [Fact]
    public async Task ExtractTar_EnforcesLimitsCorruptionAndCancellation()
    {
        using var ws = new TempWorkspace("tar-limits");
        string many = WriteTar(ws.PathOf("many.tar"), ("a.txt", "a"), ("b.txt", "b"), ("c.txt", "c"));
        string destMany = ws.PathOf("out/many");
        var tooMany = await ArchiveService.ExtractAsync(many, destMany, new ArchiveExtractOptions(MaxEntries: 2));
        Assert.False(tooMany.Succeeded);
        Assert.Contains("超过上限", tooMany.Message);
        Assert.Contains("2", tooMany.Message);
        Assert.False(Directory.Exists(destMany));

        string two = WriteTar(ws.PathOf("two.tar"), ("a.txt", new string('a', 30)), ("b.txt", new string('b', 30)));
        string destTotal = ws.PathOf("out/total");
        var tooLargeTotal = await ArchiveService.ExtractAsync(two, destTotal, new ArchiveExtractOptions(MaxTotalBytes: 50));
        Assert.False(tooLargeTotal.Succeeded);
        Assert.Contains("总大小", tooLargeTotal.Message);
        Assert.Contains("超过上限", tooLargeTotal.Message);
        Assert.False(Directory.Exists(destTotal));

        string single = WriteTar(ws.PathOf("single.tar"), ("big.bin", new string('x', 100)));
        string destSingle = ws.PathOf("out/single");
        var tooLargeSingle = await ArchiveService.ExtractAsync(single, destSingle, new ArchiveExtractOptions(MaxTotalBytes: 50));
        Assert.False(tooLargeSingle.Succeeded);
        Assert.Contains("big.bin", tooLargeSingle.Message);
        Assert.Contains("超过上限", tooLargeSingle.Message);
        Assert.False(Directory.Exists(destSingle));

        var invalidOptions = await ArchiveService.ExtractAsync(single, ws.PathOf("out/invalid"), new ArchiveExtractOptions(MaxEntries: 0));
        Assert.False(invalidOptions.Succeeded);
        Assert.Contains("无效", invalidOptions.Message);

        string corruptTar = ws.Write("bad.tar", "this is not a tar archive");
        string corruptDest = ws.PathOf("out/bad-tar");
        var badTar = await ArchiveService.ExtractAsync(corruptTar, corruptDest);
        Assert.False(badTar.Succeeded);
        Assert.True(badTar.Message.Contains("TAR") || badTar.Message.Contains("损坏"), badTar.Message);
        Assert.False(Directory.Exists(corruptDest));

        string corruptTarGz = ws.Write("bad.tar.gz", "this is not gzip either");
        string corruptGzDest = ws.PathOf("out/bad-targz");
        var badTarGz = await ArchiveService.ExtractAsync(corruptTarGz, corruptGzDest);
        Assert.False(badTarGz.Succeeded);
        Assert.True(badTarGz.Message.Contains("TAR.GZ") || badTarGz.Message.Contains("损坏"), badTarGz.Message);
        Assert.False(Directory.Exists(corruptGzDest));

        string gzipNonTar = ws.PathOf("bad2.tar.gz");
        WriteGzText(gzipNonTar, "gzip wrapped plain text, not tar");
        string nonTarDest = ws.PathOf("out/non-tar");
        var badInner = await ArchiveService.ExtractAsync(gzipNonTar, nonTarDest);
        Assert.False(badInner.Succeeded);
        Assert.True(badInner.Message.Contains("TAR.GZ") || badInner.Message.Contains("损坏"), badInner.Message);
        Assert.False(Directory.Exists(nonTarDest));

        string emptyTar = ws.PathOf("empty.tar");
        using (var stream = new FileStream(emptyTar, FileMode.Create, FileAccess.Write))
        using (var writer = new TarWriter(stream, TarEntryFormat.Pax)) { }
        string emptyDest = ws.PathOf("out/empty");
        var empty = await ArchiveService.ExtractAsync(emptyTar, emptyDest);
        Assert.False(empty.Succeeded);
        Assert.Contains("空", empty.Message);
        Assert.False(Directory.Exists(emptyDest));

        string truncatedTarPath = WriteTar(ws.PathOf("truncated.tar"), ("big.txt", new string('y', 3000)), ("second.txt", "two"));
        byte[] tarBytes = File.ReadAllBytes(truncatedTarPath);
        File.WriteAllBytes(truncatedTarPath, tarBytes[..(tarBytes.Length / 2)]);
        string truncatedTarDest = ws.PathOf("out/truncated-tar");
        var truncatedTar = await ArchiveService.ExtractAsync(truncatedTarPath, truncatedTarDest);
        Assert.False(truncatedTar.Succeeded);
        Assert.NotEmpty(truncatedTar.Errors);
        Assert.False(Directory.Exists(truncatedTarDest));

        string truncatedTarGzPath = WriteTarGz(ws.PathOf("truncated.tar.gz"), ("big.txt", new string('z', 6000)));
        byte[] tgzBytes = File.ReadAllBytes(truncatedTarGzPath);
        File.WriteAllBytes(truncatedTarGzPath, tgzBytes[..(tgzBytes.Length / 2)]);
        string truncatedTarGzDest = ws.PathOf("out/truncated-targz");
        var truncatedTarGz = await ArchiveService.ExtractAsync(truncatedTarGzPath, truncatedTarGzDest);
        Assert.False(truncatedTarGz.Succeeded);
        Assert.NotEmpty(truncatedTarGz.Errors);
        Assert.False(Directory.Exists(truncatedTarGzDest));

        string unsupported = ws.Write("data.7z", "not supported");
        string unsupportedDest = ws.PathOf("out/unsupported");
        var notSupported = await ArchiveService.ExtractAsync(unsupported, unsupportedDest);
        Assert.False(notSupported.Succeeded);
        Assert.Contains("不支持", notSupported.Message);
        Assert.False(Directory.Exists(unsupportedDest));

        var missing = await ArchiveService.ExtractAsync(ws.PathOf("missing.tar"), ws.PathOf("out/missing"));
        Assert.False(missing.Succeeded);
        Assert.Contains("找不到", missing.Message);

        string pack = WriteTarGz(ws.PathOf("pack.tar.gz"), ("first.txt", "one"), ("second.txt", "two"));
        string cancelDest = ws.PathOf("out/cancel");
        using var cts = new CancellationTokenSource();
        var progress = new InlineProgress(p => { if (p.Completed >= 1) cts.Cancel(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveService.ExtractAsync(pack, cancelDest, progress: progress, ct: cts.Token));
        Assert.True(File.Exists(Path.Combine(cancelDest, "first.txt")));
        Assert.Equal("one", File.ReadAllText(Path.Combine(cancelDest, "first.txt")));
        Assert.False(File.Exists(Path.Combine(cancelDest, "second.txt")));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));

        using var precanceled = new CancellationTokenSource();
        precanceled.Cancel();
        string preDest = ws.PathOf("out/pre");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveService.ExtractAsync(pack, preDest, ct: precanceled.Token));
        Assert.False(Directory.Exists(preDest));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task CreateZip_SingleAndMultipleFilesMatchBytesWithSlashSeparators()
    {
        using var ws = new TempWorkspace("zip-create-files");
        string alpha = ws.Write("work/a.txt", "alpha");
        byte[] binary = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        string binaryPath = ws.WriteBytes("work/sub/b.bin", binary);

        string singleZip = ws.PathOf("out/one.zip");
        var progress = new List<FileOperationProgress>();
        var single = await ArchiveService.CreateZipAsync([alpha], singleZip, new InlineProgress(progress.Add));

        Assert.True(single.Succeeded, string.Join("; ", single.Errors));
        Assert.Equal(PathUtil.NormalizeOrThrow(singleZip), single.ZipPath);
        Assert.Equal(1, single.FilesAdded);
        Assert.Equal(0, single.DirectoriesAdded);
        Assert.Equal(5, single.BytesWritten);
        Assert.Equal(0, single.Skipped);
        Assert.True(File.Exists(singleZip));
        Assert.NotEmpty(progress);
        Assert.All(progress, p => Assert.Equal("压缩", p.Kind));
        Assert.Equal(progress[^1].Total, progress[^1].Completed);
        Assert.Equal(5, progress[^1].BytesDone);
        Assert.Equal(5, progress[^1].BytesTotal);

        Assert.Equal(["a.txt"], ReadZipEntryNames(singleZip));
        using (var archive = ZipFile.OpenRead(singleZip))
        {
            var entry = archive.GetEntry("a.txt")!;
            using var reader = new StreamReader(entry.Open());
            Assert.Equal("alpha", reader.ReadToEnd());
            Assert.DoesNotContain('\\', entry.FullName);
            Assert.False(entry.FullName.StartsWith('/'));
        }

        string multiZip = ws.PathOf("out/multi.zip");
        var multi = await ArchiveService.CreateZipAsync([alpha, ws.PathOf("work/sub")], multiZip);
        Assert.True(multi.Succeeded, string.Join("; ", multi.Errors));
        Assert.Equal(2, multi.FilesAdded);
        Assert.Equal(1, multi.DirectoriesAdded);
        Assert.Equal(5 + 256, multi.BytesWritten);
        Assert.Equal(["a.txt", "sub/", "sub/b.bin"], ReadZipEntryNames(multiZip));

        using (var archive = ZipFile.OpenRead(multiZip))
        {
            Assert.All(archive.Entries, e =>
            {
                Assert.DoesNotContain('\\', e.FullName);
                Assert.False(e.FullName.StartsWith('/'));
                Assert.DoesNotContain("..", e.FullName.Split('/'));
            });
            using var stream = archive.GetEntry("sub/b.bin")!.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            Assert.Equal(binary, copy.ToArray());
        }
    }

    [Fact]
    public async Task CreateZip_IncludesNestedEmptyDirectoriesNormalizesDuplicateNamesAndTimestamps()
    {
        using var ws = new TempWorkspace("zip-create-tree");
        string root = ws.Dir("work/project");
        Directory.CreateDirectory(Path.Combine(root, "empty"));
        Directory.CreateDirectory(Path.Combine(root, "nested", "deep"));
        string top = ws.Write("work/project/top.txt", "top");
        string deep = ws.Write("work/project/nested/deep/file.txt", "deep");
        DateTime stamp = new(2024, 4, 5, 6, 7, 8, DateTimeKind.Local);
        File.SetLastWriteTime(top, stamp);
        File.SetLastWriteTime(deep, stamp);

        string zip = ws.PathOf("out/project.zip");
        var result = await ArchiveService.CreateZipAsync([root], zip);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(2, result.FilesAdded);
        Assert.Equal(4, result.DirectoriesAdded);
        Assert.Equal(["project/", "project/empty/", "project/nested/", "project/nested/deep/", "project/nested/deep/file.txt", "project/top.txt"],
            ReadZipEntryNames(zip));

        string extractDest = ws.PathOf("out/extracted");
        var extracted = await ArchiveService.ExtractZipAsync(zip, extractDest);
        Assert.True(extracted.Succeeded, string.Join("; ", extracted.Errors));
        Assert.Equal("top", File.ReadAllText(Path.Combine(extractDest, "project", "top.txt")));
        Assert.Equal("deep", File.ReadAllText(Path.Combine(extractDest, "project", "nested", "deep", "file.txt")));
        Assert.True(Directory.Exists(Path.Combine(extractDest, "project", "empty")));
        Assert.True(Math.Abs((File.GetLastWriteTime(Path.Combine(extractDest, "project", "top.txt")) - stamp).TotalSeconds) <= 5);

        string dirA = ws.Dir("work/a");
        string dirB = ws.Dir("work/b");
        string fileA = ws.Write("work/a/same.txt", "from-a");
        string fileB = ws.Write("work/b/same.txt", "from-b");
        string dupZip = ws.PathOf("out/duplicates.zip");
        var duplicates = await ArchiveService.CreateZipAsync([fileA, fileB], dupZip);
        Assert.True(duplicates.Succeeded, string.Join("; ", duplicates.Errors));
        Assert.Equal(["same (2).txt", "same.txt"], ReadZipEntryNames(dupZip));
        using (var archive = ZipFile.OpenRead(dupZip))
        {
            using var readerA = new StreamReader(archive.GetEntry("same.txt")!.Open());
            using var readerB = new StreamReader(archive.GetEntry("same (2).txt")!.Open());
            Assert.Equal("from-a", readerA.ReadToEnd());
            Assert.Equal("from-b", readerB.ReadToEnd());
        }
    }

    [Fact]
    public void SuggestArchivePath_ReturnsUniqueZipNames()
    {
        using var ws = new TempWorkspace("zip-suggest");
        string outDir = ws.Dir("out");

        Assert.Equal(Path.Combine(outDir, "report.zip"), ArchiveService.SuggestArchivePath(outDir, "report"));
        Assert.Equal(Path.Combine(outDir, "report.zip"), ArchiveService.SuggestArchivePath(outDir, "report.zip"));
        Assert.Equal(Path.Combine(outDir, "Archive.zip"), ArchiveService.SuggestArchivePath(outDir, ""));
        Assert.Equal(Path.Combine(outDir, "Archive.zip"), ArchiveService.SuggestArchivePath(outDir, "   "));

        ws.Write("out/report.zip", "placeholder");
        Assert.Equal(Path.Combine(outDir, "report (2).zip"), ArchiveService.SuggestArchivePath(outDir, "report"));
        ws.Write("out/report (2).zip", "placeholder");
        Assert.Equal(Path.Combine(outDir, "report (3).zip"), ArchiveService.SuggestArchivePath(outDir, "report"));
        ws.Write("out/Archive.zip", "placeholder");
        Assert.Equal(Path.Combine(outDir, "Archive (2).zip"), ArchiveService.SuggestArchivePath(outDir, ""));
    }

    [Fact]
    public async Task CreateZip_SkipsMissingSourcesReportsErrorsAndCleansTemps()
    {
        using var ws = new TempWorkspace("zip-create-errors");
        string existing = ws.Write("work/existing.txt", "ok");
        string zip = ws.PathOf("out/partial.zip");

        var partial = await ArchiveService.CreateZipAsync([existing, ws.PathOf("work/missing.txt")], zip);
        Assert.False(partial.Succeeded);
        Assert.True(File.Exists(zip));
        Assert.Equal(1, partial.FilesAdded);
        Assert.Equal(1, partial.Skipped);
        Assert.Contains(partial.Errors, e => e.Contains("missing.txt") && e.Contains("找不到"));
        Assert.Equal(["existing.txt"], ReadZipEntryNames(zip));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));

        string allMissingZip = ws.PathOf("out/all-missing.zip");
        var allMissing = await ArchiveService.CreateZipAsync([ws.PathOf("work/nope.txt")], allMissingZip);
        Assert.False(allMissing.Succeeded);
        Assert.Equal(0, allMissing.FilesAdded);
        Assert.True(allMissing.Message.Contains("找不到") || allMissing.Errors.Count > 0);
        Assert.False(File.Exists(allMissingZip));

        var noSources = await ArchiveService.CreateZipAsync([], ws.PathOf("out/none.zip"));
        Assert.False(noSources.Succeeded);
        Assert.Contains("未选择", noSources.Message);
        Assert.False(File.Exists(ws.PathOf("out/none.zip")));

        string folderDest = ws.Dir("out/folder-dest");
        var folderTarget = await ArchiveService.CreateZipAsync([existing], folderDest);
        Assert.False(folderTarget.Succeeded);
        Assert.Contains("文件夹", folderTarget.Message);

        var invalidOptions = await ArchiveService.CreateZipAsync([existing], ws.PathOf("out/invalid.zip"), new ArchiveCreateOptions(MaxEntries: 0));
        Assert.False(invalidOptions.Succeeded);
        Assert.Contains("无效", invalidOptions.Message);

        string limitedZip = ws.PathOf("out/limited.zip");
        var limited = await ArchiveService.CreateZipAsync([existing], limitedZip, new ArchiveCreateOptions(MaxEntries: 1));
        Assert.True(limited.Succeeded, string.Join("; ", limited.Errors));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));

        var tooMany = await ArchiveService.CreateZipAsync(
            [ws.Write("work/many/a.txt", "a"), ws.Write("work/many/b.txt", "b")],
            ws.PathOf("out/too-many.zip"),
            new ArchiveCreateOptions(MaxEntries: 1));
        Assert.False(tooMany.Succeeded);
        Assert.Contains("超过上限", tooMany.Message);
        Assert.False(File.Exists(ws.PathOf("out/too-many.zip")));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task CreateZip_CancellationDeletesTempAndPreCanceledTokenCreatesNothing()
    {
        using var ws = new TempWorkspace("zip-create-cancel");
        string first = ws.Write("work/first.txt", new string('a', 64 * 1024));
        string second = ws.Write("work/second.txt", new string('b', 64 * 1024));
        string zip = ws.PathOf("out/cancel.zip");
        using var cts = new CancellationTokenSource();
        var progress = new InlineProgress(p => { if (p.Completed >= 1) cts.Cancel(); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveService.CreateZipAsync([first, second], zip, progress: progress, ct: cts.Token));

        Assert.False(File.Exists(zip));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));

        using var precanceled = new CancellationTokenSource();
        precanceled.Cancel();
        string preZip = ws.PathOf("out/pre.zip");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveService.CreateZipAsync([first], preZip, ct: precanceled.Token));
        Assert.False(File.Exists(preZip));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public void Store_CanExtractArchive_AcceptsTarTgzGzAndRejectsOtherFormats()
    {
        using var ws = new TempWorkspace("store-can-extract-formats");
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        var baseEntry = new FileEntry(ws.PathOf("a.zip"), "a.zip", ".zip", false, false, false, false, 1, DateTime.Now, DateTime.Now, FileKind.Archive);

        Assert.True(store.CanExtractArchive(baseEntry));
        Assert.True(store.CanExtractArchive(baseEntry with { Name = "a.tar", Extension = ".tar" }));
        Assert.True(store.CanExtractArchive(baseEntry with { Name = "a.tar.gz", Extension = ".gz" }));
        Assert.True(store.CanExtractArchive(baseEntry with { Name = "A.TAR.GZ", Extension = ".gz" }));
        Assert.True(store.CanExtractArchive(baseEntry with { Name = "a.tgz", Extension = ".tgz" }));
        Assert.True(store.CanExtractArchive(baseEntry with { Name = "a.gz", Extension = ".gz" }));
        Assert.False(store.CanExtractArchive(baseEntry with { Name = "a.7z", Extension = ".7z" }));
        Assert.False(store.CanExtractArchive(baseEntry with { Name = "a.rar", Extension = ".rar" }));
        Assert.False(store.CanExtractArchive(baseEntry with { Name = "a.bz2", Extension = ".bz2" }));
        Assert.False(store.CanExtractArchive(baseEntry with { Name = "a.zip", Extension = ".zip", IsDirectory = true }));
        Assert.False(store.CanExtractArchive(baseEntry with { Name = "" }));
        Assert.False(store.CanExtractArchive(baseEntry with { Path = "" }));
        Assert.False(store.CanExtractArchive(null));
    }

    [Fact]
    public async Task Store_CompressSelectedAsync_CreatesZipSelectsUndoesAndHandlesMultiSelection()
    {
        using var ws = new TempWorkspace("store-compress");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/alpha.txt", "hello");
        ws.Write("profile/data/folder/beta.txt", "world");

        using var store = await OpenStoreAsync(ws, data);
        store.ClearSelection();
        Assert.False(store.CanCompressSelection());

        var alpha = Entry(store, "alpha.txt");
        var folder = Entry(store, "folder");
        store.SelectSingle(alpha.Path);
        Assert.True(store.CanCompressSelection());
        Assert.True(store.CanCompressSelection([alpha, folder]));

        var single = await store.CompressSelectedAsync();

        Assert.True(single.Succeeded, string.Join("; ", single.Errors));
        Assert.Equal(1, single.FilesAdded);
        string alphaZip = ws.PathOf("profile/data/alpha.zip");
        Assert.True(File.Exists(alphaZip));
        Assert.Equal(alphaZip, single.ZipPath);
        Assert.Equal(PathUtil.NormalizeOrThrow(alphaZip), single.ZipPath);
        Assert.Equal("alpha.zip", store.SelectedEntries().Single().Name);
        Assert.Equal(data, store.Listing.Peek().Path);
        Assert.True(store.CanUndo);
        Assert.Contains("压缩", store.UndoLabel);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);
        Assert.Equal(["alpha.txt"], ReadZipEntryNames(alphaZip));
        using (var archive = ZipFile.OpenRead(alphaZip))
        {
            using var reader = new StreamReader(archive.GetEntry("alpha.txt")!.Open());
            Assert.Equal("hello", reader.ReadToEnd());
        }

        await store.UndoAsync();
        Assert.False(File.Exists(alphaZip));
        Assert.False(store.CanUndo);
        Assert.True(File.Exists(alpha.Path));

        var created = await store.CompressSelectionToZipAsync([alpha, folder]);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors));
        Assert.Equal(2, created.FilesAdded);
        Assert.Equal(1, created.DirectoriesAdded);
        string multiZip = ws.PathOf("profile/data/Archive.zip");
        Assert.True(File.Exists(multiZip));
        Assert.Equal(multiZip, created.ZipPath);
        Assert.Equal(["alpha.txt", "folder/", "folder/beta.txt"], ReadZipEntryNames(multiZip));
        Assert.Equal("Archive.zip", store.SelectedEntries().Single().Name);
        Assert.Contains("压缩", store.UndoLabel);
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);

        await store.UndoAsync();
        Assert.False(File.Exists(multiZip));
        Assert.False(store.CanUndo);

        var firstAgain = await store.CompressSelectionToZipAsync([alpha]);
        Assert.True(firstAgain.Succeeded, string.Join("; ", firstAgain.Errors));
        Assert.Equal(alphaZip, firstAgain.ZipPath);
        var secondAgain = await store.CompressSelectionToZipAsync([alpha]);
        Assert.True(secondAgain.Succeeded, string.Join("; ", secondAgain.Errors));
        string alphaZip2 = ws.PathOf("profile/data/alpha (2).zip");
        Assert.Equal(alphaZip2, secondAgain.ZipPath);
        Assert.True(File.Exists(alphaZip));
        Assert.True(File.Exists(alphaZip2));
        Assert.Equal("alpha (2).zip", store.SelectedEntries().Single().Name);

        await store.UndoAsync();
        Assert.False(File.Exists(alphaZip2));
        Assert.True(File.Exists(alphaZip));
        await store.UndoAsync();
        Assert.False(File.Exists(alphaZip));
        Assert.Equal("hello", File.ReadAllText(alpha.Path));
        Assert.Equal("world", File.ReadAllText(ws.PathOf("profile/data/folder/beta.txt")));
    }

    [Fact]
    public async Task Store_CompressAsync_LowerLevelWritesRequestedPathWithoutUndoAndRejectsInvalidEntries()
    {
        using var ws = new TempWorkspace("store-compress-lower");
        string data = ws.Dir("profile/data");
        string alpha = ws.Write("profile/data/alpha.txt", "hello");
        string beta = ws.Write("profile/data/beta.txt", "beta");

        using var store = await OpenStoreAsync(ws, data);
        var entries = new[] { Entry(store, "alpha.txt"), Entry(store, "beta.txt") };
        string destination = ws.PathOf("profile/data/custom-name.zip");

        var result = await store.CompressAsync(entries, destination);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(2, result.FilesAdded);
        Assert.Equal(destination, result.ZipPath);
        Assert.True(File.Exists(destination));
        Assert.Equal(["alpha.txt", "beta.txt"], ReadZipEntryNames(destination));
        Assert.False(store.CanUndo);
        Assert.Equal(data, store.Listing.Peek().Path);
        Assert.Empty(store.ActiveTasks);

        var empty = await store.CompressAsync([], destination);
        Assert.False(empty.Succeeded);
        Assert.Equal(NoticeKind.Info, store.Notice.Peek()?.Kind);
    }
}
