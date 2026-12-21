using System.IO.Compression;
using System.Text;
using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class ArchiveExtractionTests
{
    static readonly DateTimeOffset ZipTimestamp = new(2024, 5, 6, 7, 8, 10, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2024, 5, 6, 7, 8, 10)));

    static string WriteZip(string path, params (string Name, string Content)[] entries)
    {
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            entry.LastWriteTime = ZipTimestamp;
            if (name.EndsWith('/') || name.EndsWith('\\')) continue;
            using var output = entry.Open();
            byte[] bytes = Encoding.UTF8.GetBytes(content);
            output.Write(bytes, 0, bytes.Length);
        }
        return path;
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

    static FileEntry ZipEntry(AwafStore store, string name) =>
        store.Listing.Peek().Entries.Single(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    sealed class InlineProgress(Action<FileOperationProgress> report) : IProgress<FileOperationProgress>
    {
        public void Report(FileOperationProgress value) => report(value);
    }

    [Fact]
    public async Task ExtractZip_ExtractsNestedFilesWithProgressAndTimestamps()
    {
        using var ws = new TempWorkspace("zip-normal");
        string zip = WriteZip(ws.PathOf("input/sample.zip"),
            ("docs/readme.txt", "hello"),
            ("docs/sub/data.txt", "world!"),
            ("empty/", ""));
        string dest = ws.PathOf("output/extracted");
        var progress = new List<FileOperationProgress>();

        var result = await ArchiveService.ExtractZipAsync(zip, dest, progress: new InlineProgress(progress.Add));

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(PathUtil.NormalizeOrThrow(dest), result.DestinationDirectory);
        Assert.Equal(2, result.FilesExtracted);
        Assert.Equal(3, result.DirectoriesCreated);
        Assert.Equal(5 + 6, result.BytesExtracted);
        Assert.Equal(0, result.Skipped);
        Assert.Empty(result.Errors);
        Assert.Equal("hello", File.ReadAllText(Path.Combine(dest, "docs", "readme.txt")));
        Assert.Equal("world!", File.ReadAllText(Path.Combine(dest, "docs", "sub", "data.txt")));
        Assert.True(Directory.Exists(Path.Combine(dest, "empty")));

        string readme = Path.Combine(dest, "docs", "readme.txt");
        double delta = Math.Abs((File.GetLastWriteTime(readme) - ZipTimestamp.DateTime).TotalSeconds);
        Assert.True(delta <= 5, $"timestamp drift too large: {delta}s");

        Assert.NotEmpty(progress);
        Assert.All(progress, p => Assert.Equal("解压", p.Kind));
        Assert.Equal(2, progress[^1].Total);
        Assert.Equal(2, progress[^1].Completed);
        Assert.Equal(11, progress[^1].BytesTotal);
        Assert.Equal(11, progress[^1].BytesDone);
    }

    [Fact]
    public async Task ExtractZip_SkipsZipSlipAndUnsafeEntriesWithoutWritingOutside()
    {
        using var ws = new TempWorkspace("zip-slip");
        string zip = WriteZip(ws.PathOf("data/slip.zip"),
            ("../escape.txt", "bad"),
            ("a/../../escape2.txt", "bad"),
            ("/rooted.txt", "bad"),
            ("C:\\evil.txt", "bad"),
            ("..\\backslash-escape.txt", "bad"),
            ("safe/inside.txt", "ok"),
            ("safe/./nested-ok.txt", "ok2"));
        string dest = ws.PathOf("data/extract");

        var result = await ArchiveService.ExtractZipAsync(zip, dest);

        Assert.False(result.Succeeded);
        Assert.Equal(2, result.FilesExtracted);
        Assert.Equal(5, result.Skipped);
        Assert.Equal(5, result.Errors.Count);
        Assert.Contains(result.Errors, e => e.Contains("escape.txt") && e.Contains("跳过"));
        Assert.Equal("ok", File.ReadAllText(Path.Combine(dest, "safe", "inside.txt")));
        Assert.Equal("ok2", File.ReadAllText(Path.Combine(dest, "safe", "nested-ok.txt")));

        Assert.False(File.Exists(ws.PathOf("escape.txt")));
        Assert.False(File.Exists(ws.PathOf("escape2.txt")));
        Assert.False(File.Exists(ws.PathOf("data/escape.txt")));
        Assert.False(File.Exists(ws.PathOf("data/escape2.txt")));
        Assert.False(File.Exists(ws.PathOf("rooted.txt")));

        string[] files = Directory.EnumerateFiles(ws.Root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(ws.Root, f).Replace('\\', '/'))
            .OrderBy(f => f)
            .ToArray();
        Assert.Equal(["data/extract/safe/inside.txt", "data/extract/safe/nested-ok.txt", "data/slip.zip"], files);
    }

    [Fact]
    public async Task ExtractZip_ConflictPolicies_RenameOverwriteSkip()
    {
        using (var ws = new TempWorkspace("zip-rename"))
        {
            string zip = WriteZip(ws.PathOf("pack.zip"), ("a.txt", "new"), ("nested/b.txt", "newb"));
            string dest = ws.Dir("dest");
            ws.Write("dest/a.txt", "old");
            ws.Write("dest/nested/b.txt", "oldb");

            var result = await ArchiveService.ExtractZipAsync(zip, dest, new ArchiveExtractOptions(ArchiveConflictPolicy.Rename));

            Assert.True(result.Succeeded, string.Join("; ", result.Errors));
            Assert.Equal(2, result.FilesExtracted);
            Assert.Equal(0, result.Skipped);
            Assert.Equal("old", File.ReadAllText(Path.Combine(dest, "a.txt")));
            Assert.Equal("new", File.ReadAllText(Path.Combine(dest, "a (2).txt")));
            Assert.Equal("oldb", File.ReadAllText(Path.Combine(dest, "nested", "b.txt")));
            Assert.Equal("newb", File.ReadAllText(Path.Combine(dest, "nested", "b (2).txt")));
        }

        using (var ws = new TempWorkspace("zip-overwrite"))
        {
            string zip = WriteZip(ws.PathOf("pack.zip"), ("a.txt", "new"), ("nested/b.txt", "newb"));
            string dest = ws.Dir("dest");
            string old = ws.Write("dest/a.txt", "old");
            ws.Write("dest/nested/b.txt", "oldb");
            File.SetAttributes(old, FileAttributes.ReadOnly);

            var result = await ArchiveService.ExtractZipAsync(zip, dest, new ArchiveExtractOptions(ArchiveConflictPolicy.Overwrite));

            Assert.True(result.Succeeded, string.Join("; ", result.Errors));
            Assert.Equal(2, result.FilesExtracted);
            Assert.Equal("new", File.ReadAllText(Path.Combine(dest, "a.txt")));
            Assert.Equal("newb", File.ReadAllText(Path.Combine(dest, "nested", "b.txt")));
            Assert.False(File.Exists(Path.Combine(dest, "a (2).txt")));
            Assert.False(File.Exists(Path.Combine(dest, "nested", "b (2).txt")));
        }

        using (var ws = new TempWorkspace("zip-skip"))
        {
            string zip = WriteZip(ws.PathOf("pack.zip"), ("a.txt", "new"), ("nested/b.txt", "newb"));
            string dest = ws.Dir("dest");
            ws.Write("dest/a.txt", "old");
            ws.Write("dest/nested/b.txt", "oldb");

            var result = await ArchiveService.ExtractZipAsync(zip, dest, new ArchiveExtractOptions(ArchiveConflictPolicy.Skip));

            Assert.True(result.Succeeded, string.Join("; ", result.Errors));
            Assert.Equal(0, result.FilesExtracted);
            Assert.Equal(2, result.Skipped);
            Assert.Contains("跳过 2", result.Message);
            Assert.Equal("old", File.ReadAllText(Path.Combine(dest, "a.txt")));
            Assert.Equal("oldb", File.ReadAllText(Path.Combine(dest, "nested", "b.txt")));
            Assert.False(File.Exists(Path.Combine(dest, "a (2).txt")));
            Assert.False(File.Exists(Path.Combine(dest, "nested", "b (2).txt")));
        }
    }

    [Fact]
    public async Task ExtractZip_CorruptEmptyAndMissingArchivesFailCleanly()
    {
        using var ws = new TempWorkspace("zip-bad");

        string notZip = ws.Write("not-zip.zip", "this is not a zip file");
        string badDest = ws.PathOf("out/not-zip");
        var bad = await ArchiveService.ExtractZipAsync(notZip, badDest);
        Assert.False(bad.Succeeded);
        Assert.Equal(0, bad.FilesExtracted);
        Assert.NotEmpty(bad.Errors);
        Assert.True(bad.Message.Contains("ZIP") || bad.Message.Contains("损坏"), bad.Message);
        Assert.False(Directory.Exists(badDest));

        string emptyZip = ws.PathOf("empty.zip");
        using (var stream = new FileStream(emptyZip, FileMode.Create, FileAccess.Write))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create)) { }
        string emptyDest = ws.PathOf("out/empty");
        var empty = await ArchiveService.ExtractZipAsync(emptyZip, emptyDest);
        Assert.False(empty.Succeeded);
        Assert.Contains("空", empty.Message);
        Assert.False(Directory.Exists(emptyDest));

        string truncated = WriteZip(ws.PathOf("truncated.zip"), ("a.txt", new string('x', 2000)));
        long length = new FileInfo(truncated).Length;
        using (var stream = new FileStream(truncated, FileMode.Open, FileAccess.Write)) stream.SetLength(length / 2);
        string truncatedDest = ws.PathOf("out/truncated");
        var broken = await ArchiveService.ExtractZipAsync(truncated, truncatedDest);
        Assert.False(broken.Succeeded);
        Assert.NotEmpty(broken.Errors);
        Assert.False(Directory.Exists(truncatedDest));

        var missing = await ArchiveService.ExtractZipAsync(ws.PathOf("missing.zip"), ws.PathOf("out/missing"));
        Assert.False(missing.Succeeded);
        Assert.Contains("找不到", missing.Message);

        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ExtractZip_EnforcesEntryAndSizeLimits()
    {
        using var ws = new TempWorkspace("zip-limits");
        string many = WriteZip(ws.PathOf("many.zip"), ("a.txt", "a"), ("b.txt", "b"), ("c.txt", "c"));
        string destMany = ws.PathOf("out/many");

        var tooMany = await ArchiveService.ExtractZipAsync(many, destMany, new ArchiveExtractOptions(MaxEntries: 2));
        Assert.False(tooMany.Succeeded);
        Assert.Contains("超过上限", tooMany.Message);
        Assert.Contains("2", tooMany.Message);
        Assert.False(Directory.Exists(destMany));

        string two = WriteZip(ws.PathOf("two.zip"), ("a.txt", new string('a', 30)), ("b.txt", new string('b', 30)));
        string destTotal = ws.PathOf("out/total");
        var tooLargeTotal = await ArchiveService.ExtractZipAsync(two, destTotal, new ArchiveExtractOptions(MaxTotalBytes: 50));
        Assert.False(tooLargeTotal.Succeeded);
        Assert.Contains("总大小", tooLargeTotal.Message);
        Assert.Contains("超过上限", tooLargeTotal.Message);
        Assert.False(Directory.Exists(destTotal));

        string single = WriteZip(ws.PathOf("single.zip"), ("big.bin", new string('x', 100)));
        string destSingle = ws.PathOf("out/single");
        var tooLargeSingle = await ArchiveService.ExtractZipAsync(single, destSingle, new ArchiveExtractOptions(MaxTotalBytes: 50));
        Assert.False(tooLargeSingle.Succeeded);
        Assert.Contains("big.bin", tooLargeSingle.Message);
        Assert.Contains("超过上限", tooLargeSingle.Message);
        Assert.False(Directory.Exists(destSingle));

        var invalidOptions = await ArchiveService.ExtractZipAsync(single, ws.PathOf("out/invalid"), new ArchiveExtractOptions(MaxEntries: 0));
        Assert.False(invalidOptions.Succeeded);
        Assert.Contains("无效", invalidOptions.Message);
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ExtractZip_CancellationCleansUpAndPreservesCompletedFiles()
    {
        using var ws = new TempWorkspace("zip-cancel");
        string zip = WriteZip(ws.PathOf("pack.zip"), ("first.txt", "one"), ("second.txt", "two"));
        string dest = ws.PathOf("out/cancel");
        using var cts = new CancellationTokenSource();
        var progress = new InlineProgress(p => { if (p.Completed >= 1) cts.Cancel(); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveService.ExtractZipAsync(zip, dest, progress: progress, ct: cts.Token));

        Assert.True(File.Exists(Path.Combine(dest, "first.txt")));
        Assert.Equal("one", File.ReadAllText(Path.Combine(dest, "first.txt")));
        Assert.False(File.Exists(Path.Combine(dest, "second.txt")));
        Assert.Empty(Directory.EnumerateFiles(ws.Root, "*.part", SearchOption.AllDirectories));

        using var precanceled = new CancellationTokenSource();
        precanceled.Cancel();
        string preDest = ws.PathOf("out/pre");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveService.ExtractZipAsync(zip, preDest, ct: precanceled.Token));
        Assert.False(Directory.Exists(preDest));
    }

    [Fact]
    public void SuggestExtractDirectory_ReturnsUniqueNonExistingFolders()
    {
        using var ws = new TempWorkspace("zip-suggest");
        string zip = ws.Write("data/archive.tar.zip", "placeholder");

        string first = ArchiveService.SuggestExtractDirectory(zip);
        Assert.Equal(Path.Combine(ws.Root, "data", "archive.tar"), first);
        Assert.False(Directory.Exists(first));

        Directory.CreateDirectory(first);
        string second = ArchiveService.SuggestExtractDirectory(zip);
        Assert.Equal(Path.Combine(ws.Root, "data", "archive.tar (2)"), second);
        Directory.CreateDirectory(second);
        string third = ArchiveService.SuggestExtractDirectory(zip);
        Assert.Equal(Path.Combine(ws.Root, "data", "archive.tar (3)"), third);
        Assert.False(Directory.Exists(third));

        string output = ws.Dir("output");
        string inParent = ArchiveService.SuggestExtractDirectory(zip, output);
        Assert.Equal(Path.Combine(output, "archive.tar"), inParent);
        Directory.CreateDirectory(inParent);
        Assert.Equal(Path.Combine(output, "archive.tar (2)"), ArchiveService.SuggestExtractDirectory(zip, output));

        string upper = ws.Write("data/PACK.ZIP", "placeholder");
        Assert.Equal(Path.Combine(ws.Root, "data", "PACK"), ArchiveService.SuggestExtractDirectory(upper));
    }

    [Fact]
    public void Store_CanExtractArchive_ValidatesEntry()
    {
        using var ws = new TempWorkspace("store-can-extract");
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        var zip = new FileEntry(ws.PathOf("a.zip"), "a.zip", ".zip", false, false, false, false, 1, DateTime.Now, DateTime.Now, FileKind.Archive);

        Assert.True(store.CanExtractArchive(zip));
        Assert.True(store.CanExtractArchive(zip with { Name = "A.ZIP" }));
        Assert.False(store.CanExtractArchive(zip with { IsDirectory = true }));
        Assert.False(store.CanExtractArchive(zip with { Name = "" }));
        Assert.False(store.CanExtractArchive(zip with { Path = "" }));
        Assert.False(store.CanExtractArchive(zip with { Name = "a.7z" }));
        Assert.False(store.CanExtractArchive(null));
    }

    [Fact]
    public async Task Store_ExtractArchiveToSubfolder_CreatesUniqueFoldersSelectsAndUndoes()
    {
        using var ws = new TempWorkspace("store-subfolder");
        string data = ws.Dir("profile/data");
        WriteZip(ws.PathOf("profile/data/pack.zip"), ("hello.txt", "hi"), ("sub/inner.txt", "inner"));

        using var store = await OpenStoreAsync(ws, data);
        var entry = ZipEntry(store, "pack.zip");
        Assert.True(store.CanExtractArchive(entry));

        var first = await store.ExtractArchiveToSubfolderAsync(entry);
        Assert.True(first.Succeeded, string.Join("; ", first.Errors));
        Assert.Equal(2, first.FilesExtracted);
        string folder1 = ws.PathOf("profile/data/pack");
        Assert.True(Directory.Exists(folder1));
        Assert.Equal("hi", File.ReadAllText(Path.Combine(folder1, "hello.txt")));
        Assert.Equal("inner", File.ReadAllText(Path.Combine(folder1, "sub", "inner.txt")));
        Assert.Equal(data, store.Listing.Peek().Path);
        Assert.Equal("pack", store.SelectedEntries().Single().Name);
        Assert.True(store.CanUndo);
        Assert.Contains("解压", store.UndoLabel);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Equal("撤销", store.Notice.Peek()?.ActionLabel);

        var second = await store.ExtractArchiveToSubfolderAsync(entry);
        Assert.True(second.Succeeded, string.Join("; ", second.Errors));
        string folder2 = ws.PathOf("profile/data/pack (2)");
        Assert.True(Directory.Exists(folder2));
        Assert.Equal("pack (2)", store.SelectedEntries().Single().Name);
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "pack (2)" && e.IsDirectory);

        await store.UndoAsync();
        Assert.False(Directory.Exists(folder2));
        Assert.True(Directory.Exists(folder1));
        Assert.Equal(data, store.Listing.Peek().Path);

        await store.UndoAsync();
        Assert.False(Directory.Exists(folder1));
        Assert.True(File.Exists(ws.PathOf("profile/data/pack.zip")));
        Assert.False(store.CanUndo);
    }

    [Fact]
    public async Task Store_ExtractArchiveHere_RenamesConflictsAndRefreshes()
    {
        using var ws = new TempWorkspace("store-here");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/alpha.txt", "old");
        WriteZip(ws.PathOf("profile/data/pack.zip"), ("alpha.txt", "new"), ("fresh.txt", "fresh"));

        using var store = await OpenStoreAsync(ws, data);
        var entry = ZipEntry(store, "pack.zip");

        var result = await store.ExtractArchiveHereAsync(entry);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(2, result.FilesExtracted);
        Assert.Equal("old", File.ReadAllText(ws.PathOf("profile/data/alpha.txt")));
        Assert.Equal("new", File.ReadAllText(ws.PathOf("profile/data/alpha (2).txt")));
        Assert.Equal("fresh", File.ReadAllText(ws.PathOf("profile/data/fresh.txt")));
        Assert.False(store.CanUndo);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Equal(data, store.Listing.Peek().Path);
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "alpha (2).txt");
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "fresh.txt");
        Assert.Equal("pack.zip", store.SelectedEntries().Single().Name);

        var missing = entry with { Path = ws.PathOf("profile/data/missing.zip"), Name = "missing.zip" };
        var failed = await store.ExtractArchiveHereAsync(missing);
        Assert.False(failed.Succeeded);
        Assert.Equal(NoticeKind.Error, store.Notice.Peek()?.Kind);
        Assert.Contains("找不到", store.Notice.Peek()!.Text);
    }
}
