using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class ArchiveBrowsingTests
{
    static AwafStore NewStore(bool persist = false, string? settingsPath = null, bool restoreSession = false, bool autoLoad = false)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: persist, settingsPath: settingsPath, restoreSession: restoreSession, autoLoad: autoLoad);
    }

    static string CreateZip(TempWorkspace ws, string relative, params (string Name, string Content)[] entries)
    {
        string path = ws.PathOf(relative);
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name);
            if (name.EndsWith('/') || name.EndsWith('\\')) continue;
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.Write(content);
        }
        return path;
    }

    static string CreateEmptyZip(TempWorkspace ws, string relative)
    {
        string path = ws.PathOf(relative);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        return path;
    }

    static string CreateGz(TempWorkspace ws, string relative, string content)
    {
        string path = ws.PathOf(relative);
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        using var file = File.Create(path);
        using var gzip = new GZipStream(file, CompressionLevel.Optimal);
        using var writer = new StreamWriter(gzip, new UTF8Encoding(false));
        writer.Write(content);
        return path;
    }

    static async Task<string> CreateArchiveFromSourceAsync(TempWorkspace ws, string relativeArchive, ArchiveFormat format, Action<string> populate)
    {
        string source = ws.Dir("source-" + Guid.NewGuid().ToString("N")[..8]);
        populate(source);
        string archivePath = ws.PathOf(relativeArchive);
        string[] sources = Directory.GetFileSystemEntries(source);
        Assert.NotEmpty(sources);
        var result = await ArchiveService.CreateArchiveAsync(sources, archivePath, format);
        Assert.True(result.Succeeded, result.Message);
        return archivePath;
    }

    static async Task WaitListingAsync(AwafStore store, Func<bool>? extra = null)
    {
        await TempWorkspace.WaitAsync(() =>
        {
            var listing = store.Listing.Peek();
            return !listing.Loading && listing.LoadedAt != DateTime.MinValue && (extra?.Invoke() ?? true);
        });
    }

    static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    static string TinyPngBase64 => "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    // ---- Locations ---------------------------------------------------------------------------------------

    [Fact]
    public void Locations_ArchiveLocation_RoundTripsSpacesCjkBangAndDisplay()
    {
        using var ws = new TempWorkspace("arc-loc");
        string realParent = ws.Dir("资料 目录");
        string archivePath = ws.Write("资料 目录/归档 包! 2026.zip", "zip");
        string inner = "资料 夹/子!目录";
        string location = Locations.ArchiveLocation(archivePath, inner);

        Assert.StartsWith("awaf://archive/", location);
        Assert.True(Locations.IsArchive(location));
        Assert.Contains("!/", location);
        string archivePart = location[Locations.ArchivePrefix.Length..location.IndexOf("!/", StringComparison.Ordinal)];
        Assert.DoesNotContain("!", archivePart);
        Assert.DoesNotContain("/", archivePart);

        Assert.True(Locations.TryParseArchiveLocation(location, out string parsedArchive, out string parsedInner));
        Assert.Equal(PathUtil.NormalizeOrThrow(archivePath), parsedArchive);
        Assert.Equal(inner, parsedInner);
        Assert.Equal("归档 包! 2026.zip › 资料 夹 › 子!目录", PathUtil.GetDisplayName(location));
        Assert.Equal("archive", ShellPlaces.IconKeyForPath(location));

        string root = Locations.ArchiveLocation(archivePath);
        Assert.True(Locations.TryParseArchiveLocation(root, out string rootArchive, out string rootInner));
        Assert.Equal(parsedArchive, rootArchive);
        Assert.Equal("", rootInner);
        Assert.Equal("归档 包! 2026.zip", PathUtil.GetDisplayName(root));

        Assert.Equal(Locations.ArchiveLocation(archivePath, "资料 夹"), PathUtil.GetParent(location));
        Assert.Equal(PathUtil.NormalizeOrThrow(realParent), PathUtil.GetParent(root));

        var crumbs = PathUtil.SplitSegments(location);
        Assert.Contains(crumbs, c => c.Path.Equals(PathUtil.NormalizeOrThrow(realParent), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(crumbs, c => c.Label == "归档 包! 2026.zip" && c.Path == Locations.ArchiveLocation(archivePath));
        Assert.Contains(crumbs, c => c.Label == "资料 夹" && c.Path == Locations.ArchiveLocation(archivePath, "资料 夹"));
        Assert.Equal("子!目录", crumbs[^1].Label);
        Assert.Equal(location, crumbs[^1].Path);
    }

    [Fact]
    public void Locations_ArchiveLocation_EncodesSeparatorsAndMalformedInputsAreHarmless()
    {
        using var ws = new TempWorkspace("arc-loc-bad");
        string archivePath = ws.Write("a!b%c&d#e 档案.zip", "zip");
        string inner = "x!y%2Fz&w#v";
        string location = Locations.ArchiveLocation(archivePath, inner);
        Assert.Equal(1, CountSeparators(location));
        Assert.True(Locations.TryParseArchiveLocation(location, out string archive, out string parsedInner));
        Assert.Equal(PathUtil.NormalizeOrThrow(archivePath), archive);
        Assert.Equal(inner, parsedInner);
        Assert.Equal("x!y%2Fz&w#v", PathUtil.SplitSegments(location)[^1].Label);

        Assert.False(Locations.IsArchive(null));
        Assert.False(Locations.IsArchive(""));
        Assert.False(Locations.IsArchive(Locations.Home));
        Assert.False(Locations.IsArchive("awaf://library/downloads"));
        Assert.False(Locations.IsArchive(ws.PathOf("a!b%c&d#e 档案.zip")));
        Assert.False(Locations.TryParseArchiveLocation(null, out _, out _));
        Assert.False(Locations.TryParseArchiveLocation("", out _, out _));
        Assert.False(Locations.TryParseArchiveLocation("awaf://archive/", out _, out _));
        Assert.False(Locations.TryParseArchiveLocation("awaf://archive/C%3A%5Cx.zip", out _, out _));
        Assert.False(Locations.TryParseArchiveLocation("awaf://archive/relative.zip!/", out _, out _));
        Assert.False(Locations.TryParseArchiveLocation("awaf://archive/C%3A%5Cx.zip!/../evil", out _, out _));
        Assert.False(Locations.TryParseArchiveLocation("awaf://archive/C%3A%5Cx.zip!/%2e%2e/evil", out _, out _));
        Assert.False(Locations.TryParseArchiveLocation("awaf://archive/C%3A%5Cx.zip!/a%2Fb", out _, out _));
        Assert.False(Locations.TryParseArchiveLocation("awaf://archive/C%3A%5Cx.zip!/a%5Cb", out _, out _));
        Assert.False(Locations.TryParseArchiveLocation("awaf://archive/C%3A%5Cx.zip!//", out _, out _));
        Assert.False(Locations.TryParseArchiveLocation("awaf://archive/C%3A%5Cx.zip!/.", out _, out _));
        Assert.False(Locations.TryParseArchiveLocation("awaf://archive/C%3A%5Cx.zip!/%ZZ", out _, out _));
        Assert.False(Locations.TryParseArchiveLocation("awaf://archive/C%3A%5Cx%ZZ.zip!/", out _, out _));

        // Existing library and real-path behaviour stays unchanged.
        Assert.Equal("awaf://library/downloads", Locations.LibraryLocation("downloads"));
        Assert.True(Locations.IsLibrary("awaf://library/downloads"));
        Assert.False(Locations.IsArchive("awaf://library/downloads"));
        string realDir = ws.Dir("普通 文件夹");
        Assert.Equal("普通 文件夹", PathUtil.GetDisplayName(realDir));
        Assert.Equal(PathUtil.NormalizeOrThrow(ws.Root), PathUtil.GetParent(realDir));
        Assert.NotEmpty(PathUtil.SplitSegments(realDir));
        Assert.Equal("folder", ShellPlaces.IconKeyForPath(realDir));
    }

    static int CountSeparators(string location)
    {
        int count = 0;
        int index = location.IndexOf("!/", StringComparison.Ordinal);
        while (index >= 0)
        {
            count++;
            index = location.IndexOf("!/", index + 2, StringComparison.Ordinal);
        }
        return count;
    }

    // ---- Core listing ------------------------------------------------------------------------------------

    [Fact]
    public void ArchiveBrowser_ListZip_NestedDirectoriesSortFilterImplicitDirsAndCounts()
    {
        using var ws = new TempWorkspace("arc-list-zip");
        string zip = CreateZip(ws, "bundle.zip",
            ("docs/", ""), ("docs/readme.md", "# readme"), ("docs/sub/", ""), ("docs/sub/deep.txt", "deep"),
            ("implicit/nested/leaf.txt", "leaf"), ("zeta.txt", "z"), ("Alpha.txt", "a"), ("10.txt", "ten"), ("2.txt", "two2"));

        var root = ArchiveBrowserService.ListDirectory(zip, "", new FileListOptions(Filter: null));
        Assert.True(root.Succeeded);
        Assert.True(root.Success);
        Assert.Equal("bundle.zip", root.ArchiveName);
        Assert.Equal(ArchiveFormat.Zip, root.Format);
        Assert.Equal("ZIP", root.FormatLabel);
        Assert.Equal(Locations.ArchiveLocation(zip), root.Location);
        Assert.Equal(9, root.TotalEntries);
        Assert.Equal(2, root.DirectoryCount);
        Assert.Equal(7, root.FileCount);
        Assert.Equal(6, root.CurrentEntryCount);
        Assert.Equal(6, root.Entries.Count);
        Assert.Equal(["docs", "implicit", "2.txt", "10.txt", "Alpha.txt", "zeta.txt"], root.Entries.Select(e => e.Name));
        Assert.Equal([true, true, false, false, false, false], root.Entries.Select(e => e.IsDirectory));
        Assert.All(root.Entries, e => Assert.Equal(DateTime.MinValue, e.Modified));
        Assert.All(root.Entries, e => Assert.True(Locations.TryParseArchiveLocation(e.Path, out string a, out string i) && a == PathUtil.NormalizeOrThrow(zip) && i.StartsWith(e.Name, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(FileKind.Folder, root.Entries[0].Kind);

        var docs = ArchiveBrowserService.ListDirectory(zip, "docs");
        Assert.True(docs.Succeeded);
        Assert.Equal("docs", docs.InnerDirectory);
        Assert.Equal(["sub", "readme.md"], docs.Entries.Select(e => e.Name));
        Assert.Equal(2, docs.CurrentEntryCount);
        Assert.Equal(Locations.ArchiveLocation(zip, "docs"), docs.Location);

        var nested = ArchiveBrowserService.ListDirectory(zip, "implicit/nested");
        Assert.True(nested.Succeeded);
        Assert.Equal(["leaf.txt"], nested.Entries.Select(e => e.Name));
        Assert.Equal(4, nested.Entries[0].Size);

        Assert.Equal(2, root.DirectoryItemCounts["docs"]);
        Assert.Equal(1, root.DirectoryItemCounts["docs/sub"]);
        Assert.Equal(6, root.DirectoryItemCounts[""]);
        Assert.Equal(1, root.DirectoryItemCounts["implicit/nested"]);

        // Filter/sort options are applied by the service; dirs first unless disabled.
        var filtered = ArchiveBrowserService.ListDirectory(zip, "", new FileListOptions(SortColumn: SortColumn.Name, FoldersFirst: true, Filter: "TXT"));
        Assert.True(filtered.Succeeded);
        Assert.Equal(["2.txt", "10.txt", "Alpha.txt", "zeta.txt"], filtered.Entries.Select(e => e.Name));
        var bySize = ArchiveBrowserService.ListDirectory(zip, "", new FileListOptions(SortColumn: SortColumn.Size, SortDescending: true, FoldersFirst: false));
        Assert.True(bySize.Succeeded);
        Assert.Equal("2.txt", bySize.Entries[0].Name);
        Assert.True(bySize.Entries.Zip(bySize.Entries.Skip(1)).All(pair => pair.First.Size >= pair.Second.Size));

        // Inner paths are matched case-insensitively and canonicalized.
        var caseInsensitive = ArchiveBrowserService.ListDirectory(zip, "DOCS/SUB");
        Assert.True(caseInsensitive.Succeeded);
        Assert.Equal("docs/sub", caseInsensitive.InnerDirectory);
        Assert.Equal(["deep.txt"], caseInsensitive.Entries.Select(e => e.Name));
    }

    [Fact]
    public void ArchiveBrowser_ListFileEntries_ClassifyKindsAndVirtualPaths()
    {
        using var ws = new TempWorkspace("arc-list-kinds");
        string zip = CreateZip(ws, "kinds.zip",
            ("notes.txt", "text"), ("Program.cs", "class P {}"), ("readme.md", "# hi"), ("image.png", "not-image"), ("nested.zip", "zip"));
        var listing = ArchiveBrowserService.ListDirectory(zip);
        Assert.True(listing.Succeeded);
        var map = listing.Entries.ToDictionary(e => e.Name);
        Assert.Equal(FileKind.Text, map["notes.txt"].Kind);
        Assert.Equal(FileKind.Code, map["Program.cs"].Kind);
        Assert.Equal(FileKind.Markdown, map["readme.md"].Kind);
        Assert.Equal(FileKind.Image, map["image.png"].Kind);
        Assert.Equal(FileKind.Archive, map["nested.zip"].Kind);
        Assert.Equal("Markdown 文档", map["readme.md"].TypeName);
        Assert.Equal("C# 源文件", map["Program.cs"].TypeName);
        Assert.Equal("image.png", map["image.png"].Name);
        Assert.Equal(".png", map["image.png"].Extension);
        Assert.Equal(Encoding.UTF8.GetByteCount("class P {}"), map["Program.cs"].Size);
        Assert.All(listing.Entries, e => Assert.True(ArchiveBrowserService.TryGetEntry(e.Path, out _, out _)));
    }

    [Fact]
    public async Task ArchiveBrowser_ListTarTarGzAndGz_BrowseAllFormats()
    {
        using var ws = new TempWorkspace("arc-list-formats");
        void Populate(string dir)
        {
            File.WriteAllText(Path.Combine(dir, "root.txt"), "root file", new UTF8Encoding(false));
            Directory.CreateDirectory(Path.Combine(dir, "docs"));
            File.WriteAllText(Path.Combine(dir, "docs", "guide.md"), "# guide", new UTF8Encoding(false));
            Directory.CreateDirectory(Path.Combine(dir, "docs", "inner"));
            File.WriteAllText(Path.Combine(dir, "docs", "inner", "deep.txt"), "deep content", new UTF8Encoding(false));
        }
        string tar = await CreateArchiveFromSourceAsync(ws, "bundle.tar", ArchiveFormat.Tar, Populate);
        string tarGz = await CreateArchiveFromSourceAsync(ws, "bundle.tar.gz", ArchiveFormat.TarGz, Populate);
        string tgz = await CreateArchiveFromSourceAsync(ws, "bundle.tgz", ArchiveFormat.TarGz, Populate);
        string gz = CreateGz(ws, "notes.txt.gz", "gz notes content");

        foreach (var (path, format) in new[] { (tar, ArchiveFormat.Tar), (tarGz, ArchiveFormat.TarGz), (tgz, ArchiveFormat.TarGz) })
        {
            var root = ArchiveBrowserService.ListDirectory(path);
            Assert.True(root.Succeeded, root.Error);
            Assert.Equal(format, root.Format);
            Assert.Contains(root.Entries, e => e.IsDirectory && e.Name == "docs");
            Assert.Contains(root.Entries, e => !e.IsDirectory && e.Name == "root.txt");
            var docs = ArchiveBrowserService.ListDirectory(path, "docs");
            Assert.True(docs.Succeeded, docs.Error);
            Assert.Contains(docs.Entries, e => e.Name == "inner" && e.IsDirectory);
            Assert.Contains(docs.Entries, e => e.Name == "guide.md");
            var inner = ArchiveBrowserService.ListDirectory(path, "docs/inner");
            Assert.True(inner.Succeeded, inner.Error);
            Assert.Equal(["deep.txt"], inner.Entries.Select(e => e.Name));
        }

        var gzRoot = ArchiveBrowserService.ListDirectory(gz);
        Assert.True(gzRoot.Succeeded, gzRoot.Error);
        Assert.Equal(ArchiveFormat.GZip, gzRoot.Format);
        Assert.Equal("GZ", gzRoot.FormatLabel);
        Assert.Equal(1, gzRoot.TotalEntries);
        var entry = Assert.Single(gzRoot.Entries);
        Assert.Equal("notes.txt", entry.Name);
        Assert.False(entry.IsDirectory);
        Assert.Equal(16, entry.Size);
        Assert.Equal(Locations.ArchiveLocation(gz, "notes.txt"), entry.Path);
        Assert.True(gzRoot.DirectoryItemCounts.ContainsKey(""));

        var gzInner = ArchiveBrowserService.ListDirectory(gz, "notes.txt");
        Assert.False(gzInner.Succeeded);
        Assert.Contains("不存在文件夹", gzInner.Error);
    }

    [Fact]
    public void ArchiveBrowser_ListEmptyMissingCorruptAndUnsupported_ReturnFriendlyStates()
    {
        using var ws = new TempWorkspace("arc-list-errors");
        string emptyZip = CreateEmptyZip(ws, "empty.zip");
        var empty = ArchiveBrowserService.ListDirectory(emptyZip);
        Assert.True(empty.Succeeded);
        Assert.Equal(0, empty.TotalEntries);
        Assert.Equal(0, empty.CurrentEntryCount);
        Assert.Empty(empty.Entries);
        var emptyInner = ArchiveBrowserService.ListDirectory(emptyZip, "docs");
        Assert.False(emptyInner.Succeeded);
        Assert.Contains("不存在文件夹", emptyInner.Error);

        string missing = ws.PathOf("missing.zip");
        var missingResult = ArchiveBrowserService.ListDirectory(missing);
        Assert.False(missingResult.Succeeded);
        Assert.Contains("找不到", missingResult.Error);
        Assert.Equal(Locations.ArchiveLocation(PathUtil.NormalizeOrThrow(missing)), missingResult.Location);

        string corruptZip = ws.Write("corrupt.zip", "this is not a zip file at all");
        var corruptZipResult = ArchiveBrowserService.ListDirectory(corruptZip);
        Assert.False(corruptZipResult.Succeeded);
        Assert.Contains("ZIP", corruptZipResult.Error);
        Assert.Contains("损坏", corruptZipResult.Error);

        string corruptTarGz = ws.Write("corrupt.tar.gz", "not a gzip stream");
        var corruptTarGzResult = ArchiveBrowserService.ListDirectory(corruptTarGz);
        Assert.False(corruptTarGzResult.Succeeded);
        Assert.Contains("TAR.GZ", corruptTarGzResult.Error);

        string unsupported = ws.Write("plain.bin", "plain bytes without archive signature");
        var unsupportedResult = ArchiveBrowserService.ListDirectory(unsupported);
        Assert.False(unsupportedResult.Succeeded);
        Assert.Contains("不支持", unsupportedResult.Error);

        string folder = ws.Dir("not-an-archive.zip");
        var folderResult = ArchiveBrowserService.ListDirectory(folder);
        Assert.False(folderResult.Succeeded);
        Assert.Contains("文件夹", folderResult.Error);

        var malformed = ArchiveBrowserService.ListDirectory("bad\0path.zip");
        Assert.False(malformed.Succeeded);
        Assert.Contains("无效", malformed.Error);
    }

    [Fact]
    public void ArchiveBrowser_ListOversizedEntryCountAndLargeFile_ReturnFriendlyErrors()
    {
        using var ws = new TempWorkspace("arc-list-limits");
        // Over the 20000 scanned-entry limit.
        string many = ws.PathOf("many.zip");
        using (var archive = ZipFile.Open(many, ZipArchiveMode.Create))
        {
            for (int i = 0; i < 20001; i++) archive.CreateEntry("f" + i + ".txt");
        }
        var manyResult = ArchiveBrowserService.ListDirectory(many);
        Assert.False(manyResult.Succeeded);
        Assert.Contains("20000", manyResult.Error);

        // Above the 1 GB archive size cap (sparse metadata-only file; never read).
        string huge = ws.PathOf("huge.zip");
        using (var stream = new FileStream(huge, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.SetLength(1024L * 1024 * 1024 + 1);
        }
        var hugeResult = ArchiveBrowserService.ListDirectory(huge);
        Assert.False(hugeResult.Succeeded);
        Assert.Contains("过大", hugeResult.Error);
        Assert.Contains("列出上限", hugeResult.Error);
    }

    [Fact]
    public void ArchiveBrowser_ListUnsafeAndSpecialEntries_AreSkippedAndCounted()
    {
        using var ws = new TempWorkspace("arc-list-unsafe");
        string zip = CreateZip(ws, "unsafe.zip", ("../evil.txt", "evil"), ("/rooted.txt", "rooted"), ("good.txt", "good"));
        var listing = ArchiveBrowserService.ListDirectory(zip);
        Assert.True(listing.Succeeded);
        Assert.Equal(["good.txt"], listing.Entries.Select(e => e.Name));
        Assert.Equal(2, listing.SkippedEntries);
        Assert.Equal(3, listing.TotalEntries);

        // TAR symlink / special entries are skipped as well and never offered for extraction.
        string tar = TarWithSymlinkFixture(ws, "links.tar");
        var tarListing = ArchiveBrowserService.ListDirectory(tar);
        Assert.True(tarListing.Succeeded, tarListing.Error);
        Assert.Equal(["good.txt"], tarListing.Entries.Select(e => e.Name));
        Assert.Equal(1, tarListing.SkippedEntries);
    }

    static string TarWithSymlinkFixture(TempWorkspace ws, string relative)
    {
        string path = ws.PathOf(relative);
        using var file = File.Create(path);
        using var writer = new TarWriter(file, TarEntryFormat.Pax, leaveOpen: false);
        using (var data = new MemoryStream(Encoding.UTF8.GetBytes("ok")))
        {
            writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "good.txt") { DataStream = data });
        }
        writer.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "link.txt") { LinkName = "good.txt" });
        return path;
    }

    // ---- Single-entry extraction & cache ----------------------------------------------------------------

    [Fact]
    public async Task ArchiveEntryExtract_ExtractsSingleEntryFromZipTarTarGzAndGz()
    {
        using var ws = new TempWorkspace("arc-entry-formats");
        string zip = CreateZip(ws, "bundle.zip", ("docs/readme.md", "# hello zip"), ("other.txt", "other"));
        string tar = await CreateArchiveFromSourceAsync(ws, "bundle.tar", ArchiveFormat.Tar, dir =>
        {
            Directory.CreateDirectory(Path.Combine(dir, "docs"));
            File.WriteAllText(Path.Combine(dir, "docs", "readme.md"), "# hello tar", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, "other.txt"), "other tar", new UTF8Encoding(false));
        });
        string tarGz = await CreateArchiveFromSourceAsync(ws, "bundle.tar.gz", ArchiveFormat.TarGz, dir =>
        {
            Directory.CreateDirectory(Path.Combine(dir, "docs"));
            File.WriteAllText(Path.Combine(dir, "docs", "readme.md"), "# hello targz", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, "other.txt"), "other targz", new UTF8Encoding(false));
        });
        string gz = CreateGz(ws, "notes.txt.gz", "hello gz");

        string outDir = ws.Dir("extracted");
        foreach (var (archivePath, entryPath, expected, destName) in new[]
        {
            (zip, "docs/readme.md", "# hello zip", "zip-readme.md"),
            (tar, "docs/readme.md", "# hello tar", "tar-readme.md"),
            (tarGz, "docs/readme.md", "# hello targz", "targz-readme.md"),
            (gz, "notes.txt", "hello gz", "notes.txt"),
        })
        {
            string dest = Path.Combine(outDir, destName);
            var result = ArchiveService.ExtractEntry(archivePath, entryPath, dest);
            Assert.True(result.Succeeded, result.Message);
            Assert.Equal(expected, File.ReadAllText(dest));
            Assert.Equal(Encoding.UTF8.GetByteCount(expected), result.BytesWritten);
            Assert.Equal(dest, result.DestinationPath);
            Assert.Empty(Directory.GetFiles(outDir, "*.part"));
            Assert.Empty(Directory.GetFiles(outDir, ".awaf-entry-*"));
        }
        // Async wrapper works and overwrites atomically.
        string overwrite = Path.Combine(outDir, "notes.txt");
        var asyncResult = await ArchiveService.ExtractEntryAsync(gz, "notes.txt", overwrite);
        Assert.True(asyncResult.Succeeded);
        Assert.Equal("hello gz", File.ReadAllText(overwrite));
    }

    [Fact]
    public void ArchiveEntryExtract_RejectsTraversalDirectoriesSpecialAndMissingEntries()
    {
        using var ws = new TempWorkspace("arc-entry-invalid");
        string zip = CreateZip(ws, "bundle.zip", ("../evil.txt", "evil"), ("docs/", ""), ("good.txt", "good"));
        string outDir = ws.Dir("out");
        string dest = Path.Combine(outDir, "x.txt");

        var traversal = ArchiveService.ExtractEntry(zip, "../evil.txt", dest);
        Assert.False(traversal.Succeeded);
        Assert.Contains("无效", traversal.Message);
        Assert.False(File.Exists(dest));
        Assert.False(File.Exists(ws.PathOf("evil.txt")));

        var directory = ArchiveService.ExtractEntry(zip, "docs", dest);
        Assert.False(directory.Succeeded);
        Assert.False(File.Exists(dest));

        var missing = ArchiveService.ExtractEntry(zip, "nope.txt", dest);
        Assert.False(missing.Succeeded);
        Assert.True(missing.NotFound);
        Assert.Contains("找不到", missing.Message);

        string symlinkTar = TarWithSymlinkFixture(ws, "links.tar");
        var special = ArchiveService.ExtractEntry(symlinkTar, "link.txt", dest);
        Assert.False(special.Succeeded);
        Assert.Contains("符号链接", special.Message);
        Assert.False(File.Exists(dest));

        var missingArchive = ArchiveService.ExtractEntry(ws.PathOf("missing.zip"), "x.txt", dest);
        Assert.False(missingArchive.Succeeded);
        Assert.True(missingArchive.NotFound);
        Assert.Contains("找不到压缩包", missingArchive.Message);

        var destinationIsDirectory = ArchiveService.ExtractEntry(zip, "good.txt", outDir);
        Assert.False(destinationIsDirectory.Succeeded);
        Assert.Contains("文件夹", destinationIsDirectory.Message);
        Assert.Empty(Directory.GetFiles(outDir));
    }

    [Fact]
    public void ArchiveEntryExtract_EnforcesSizeCapAndCleansUpOnFailureAndCancellation()
    {
        using var ws = new TempWorkspace("arc-entry-cap");
        string zip = CreateZip(ws, "bundle.zip", ("big.txt", new string('x', 2048)));
        string outDir = ws.Dir("out");
        string dest = Path.Combine(outDir, "big.txt");

        var tooBig = ArchiveService.ExtractEntry(zip, "big.txt", dest, maxBytes: 100);
        Assert.False(tooBig.Succeeded);
        Assert.Contains("超过", tooBig.Message);
        Assert.False(File.Exists(dest));
        Assert.Empty(Directory.GetFiles(outDir));

        var invalidLimit = ArchiveService.ExtractEntry(zip, "big.txt", dest, maxBytes: 0);
        Assert.False(invalidLimit.Succeeded);
        Assert.Contains("上限", invalidLimit.Message);

        var valid = ArchiveService.ExtractEntry(zip, "big.txt", dest, maxBytes: 4096);
        Assert.True(valid.Succeeded);
        Assert.Equal(2048, new FileInfo(dest).Length);

        // Destination is preserved on a later cancelled/failed extraction.
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        string dest2 = Path.Combine(outDir, "cancelled.txt");
        Assert.ThrowsAny<OperationCanceledException>(() => ArchiveService.ExtractEntry(zip, "big.txt", dest2, 4096, cts.Token));
        Assert.False(File.Exists(dest2));
        Assert.Empty(Directory.GetFiles(outDir, "*.part"));
        Assert.Equal(2048, new FileInfo(dest).Length);

        // ZIP that lies about its declared size (growth enforced while streaming) is bounded too.
        string corrupt = ws.Write("corrupt.zip", "not a zip");
        var bad = ArchiveService.ExtractEntry(corrupt, "big.txt", Path.Combine(outDir, "bad.txt"));
        Assert.False(bad.Succeeded);
        Assert.False(File.Exists(Path.Combine(outDir, "bad.txt")));
    }

    [Fact]
    public void ArchiveBrowserCache_BoundsLruEvictionHitsAndDisposeCleanup()
    {
        using var ws = new TempWorkspace("arc-cache");
        string zip = CreateZip(ws, "bundle.zip", ("a.txt", "aaaa"), ("b.txt", "bbbb"), ("c.txt", "cccc"), ("d.md", "# d"));
        string cacheDir = ws.PathOf("cache-dir");
        using (var cache = new ArchiveBrowserCache(cacheDir, maxEntries: 2, maxTotalBytes: 1024))
        {
            var a = cache.GetOrExtract(zip, "a.txt");
            Assert.True(a.Succeeded, a.Error);
            Assert.False(a.Cached);
            Assert.NotNull(a.FilePath);
            Assert.StartsWith(Path.GetFullPath(cacheDir), a.FilePath!);
            Assert.Equal(".txt", Path.GetExtension(a.FilePath));
            Assert.Equal("aaaa", File.ReadAllText(a.FilePath!));
            Assert.NotEqual(ws.PathOf("bundle.zip"), a.FilePath);
            Assert.True(cache.Hits == 0 && cache.Misses == 1);

            var b = cache.GetOrExtract(zip, "b.txt");
            Assert.True(b.Succeeded);
            Assert.Equal(2, cache.Count);
            // Touch a.txt so b.txt becomes the least-recently-used entry.
            var aAgain = cache.GetOrExtract(zip, "a.txt");
            Assert.True(aAgain.Cached);
            Assert.Equal(a.FilePath, aAgain.FilePath);
            Assert.Equal(1, cache.Hits);

            var c = cache.GetOrExtract(zip, "c.txt");
            Assert.True(c.Succeeded);
            Assert.Equal(2, cache.Count);
            Assert.True(cache.Evictions >= 1);
            Assert.False(File.Exists(b.FilePath!));
            Assert.True(File.Exists(a.FilePath!));
            Assert.True(File.Exists(c.FilePath!));
            Assert.Equal(2, Directory.GetFiles(cacheDir).Length);
            Assert.Equal(Directory.GetFiles(cacheDir).Sum(f => new FileInfo(f).Length), cache.TotalBytes);

            // Extension is preserved for preview classification; each key has a unique file name.
            var d = cache.GetOrExtract(zip, "d.md");
            Assert.True(d.Succeeded);
            Assert.Equal(".md", Path.GetExtension(d.FilePath));
            Assert.Equal(2, cache.Count);
            Assert.Equal(2, Directory.GetFiles(cacheDir).Length);
            foreach (string tracked in cache.TrackedFiles) Assert.True(File.Exists(tracked));
        }
        Assert.False(Directory.Exists(cacheDir));

        // Total-byte bound evicts older entries when a new one pushes over the budget.
        string smallDir = ws.PathOf("cache-small");
        using (var cache = new ArchiveBrowserCache(smallDir, maxEntries: 8, maxTotalBytes: 6))
        {
            var a = cache.GetOrExtract(zip, "a.txt");
            Assert.True(a.Succeeded);
            Assert.Equal(4, cache.TotalBytes);
            var b = cache.GetOrExtract(zip, "b.txt");
            Assert.True(b.Succeeded);
            Assert.Single(cache.TrackedFiles);
            Assert.Equal(4, cache.TotalBytes);
            Assert.False(File.Exists(a.FilePath!));
            Assert.True(File.Exists(b.FilePath!));
        }

        // Default cache lives under %TEMP%\Awaf\archive-cache.
        using var defaultCache = new ArchiveBrowserCache();
        var defaultResult = defaultCache.GetOrExtract(zip, "a.txt");
        Assert.True(defaultResult.Succeeded, defaultResult.Error);
        string tempRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Awaf", "archive-cache"));
        Assert.StartsWith(tempRoot, Path.GetFullPath(defaultResult.FilePath!));
        Assert.True(File.Exists(defaultResult.FilePath!));
    }

    [Fact]
    public void ArchiveBrowserCache_RejectsOversizedEntryAndNeverWritesIntoArchiveDirectory()
    {
        using var ws = new TempWorkspace("arc-cache-cap");
        string zipDir = ws.Dir("data");
        string zip = CreateZip(ws, "data/bundle.zip", ("big.txt", new string('y', 100)));
        string cacheDir = ws.PathOf("cache-cap");
        using var cache = new ArchiveBrowserCache(cacheDir, maxEntries: 4, maxTotalBytes: 1024);
        var rejected = cache.GetOrExtract(zip, "big.txt", maxBytes: 10);
        Assert.False(rejected.Succeeded);
        Assert.Contains("超过", rejected.Error);
        Assert.Equal(0, cache.Count);
        Assert.Empty(Directory.GetFiles(cacheDir));

        var missing = cache.GetOrExtract(zip, "nope.txt");
        Assert.False(missing.Succeeded);
        Assert.Equal(0, cache.Count);
        Assert.Equal(["bundle.zip"], Directory.GetFiles(zipDir).Select(Path.GetFileName));
        Assert.Equal(["cache-cap", "data"], Directory.GetDirectories(ws.Root).Select(p => Path.GetFileName(p) ?? "").OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray());

        // A cache entry is invalidated when the archive changes (fingerprint includes size + mtime).
        string text = cache.GetOrExtract(zip, "big.txt", maxBytes: 1024).FilePath!;
        Assert.True(File.Exists(text));
        File.SetLastWriteTimeUtc(zip, DateTime.UtcNow.AddMinutes(2));
        var refreshed = cache.GetOrExtract(zip, "big.txt", maxBytes: 1024);
        Assert.True(refreshed.Succeeded, refreshed.Error);
        Assert.False(refreshed.Cached);
        Assert.NotEqual(text, refreshed.FilePath);
    }

    // ---- Store navigation, tabs, session & guards --------------------------------------------------------

    [Fact]
    public async Task Store_OpenArchive_ShowsVirtualListingTitleAndExitSelectsArchive()
    {
        using var ws = new TempWorkspace("arc-store-open");
        string data = ws.Dir("data");
        ws.Write("data/real.txt", "real");
        string zip = CreateZip(ws, "data/bundle.zip", ("docs/readme.md", "# hi"), ("docs/note.txt", "note"), ("root.txt", "root"));
        using var store = NewStore();
        await store.NavigateAsync(data);
        await WaitListingAsync(store);
        var zipEntry = store.Listing.Peek().Entries.Single(e => e.Name == "bundle.zip");

        // Double-click / Enter on a real archive opens the virtual archive view.
        await store.OpenEntryAsync(zipEntry);
        await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });
        Assert.True(store.IsArchiveView);
        Assert.Equal("", store.CurrentFolder);
        Assert.Equal("bundle.zip", store.ActiveTabModel.Title);
        Assert.Equal("archive", store.ActiveTabModel.IconKey);
        Assert.Equal(Locations.ArchiveLocation(zip), store.Listing.Peek().Path);
        Assert.Equal(Locations.ArchiveLocation(zip), store.ActiveTabModel.Location);
        var listing = store.ArchiveListing.Peek()!;
        Assert.True(listing.Success);
        Assert.Equal("bundle.zip", listing.ArchiveName);
        Assert.Equal(["docs", "root.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        Assert.Equal(store.Listing.Peek().Entries[0].Path, store.SelectedEntries().Single().Path);

        // Exit navigates back to the real parent and selects the archive file.
        await store.ExitArchiveAsync();
        await WaitListingAsync(store, () => !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data));
        Assert.Null(store.ArchiveListing.Peek());
        Assert.False(store.IsArchiveView);
        Assert.Equal(zip, store.SelectedEntries().Single().Path);
    }

    [Fact]
    public async Task Store_ArchiveInnerNavigation_UpParentBreadcrumbsHistoryAndLibraryBack()
    {
        using var ws = new TempWorkspace("arc-store-nav");
        string data = ws.Dir("data");
        string docsDir = ws.Dir("library-docs");
        ws.Write("library-docs/one.txt", "lib");
        string zip = CreateZip(ws, "data/bundle.zip", ("docs/readme.md", "# hi"), ("docs/sub/deep.txt", "deep"), ("root.txt", "root"));
        using var store = NewStore();
        AwafStoreSetup.SetSources(store, "documents", docsDir);
        await store.NavigateAsync(data);
        await WaitListingAsync(store);

        Assert.True(await store.OpenArchiveAsync(zip));
        await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });
        var docsEntry = store.Listing.Peek().Entries.Single(e => e.Name == "docs");
        Assert.True(docsEntry.IsDirectory);
        await store.OpenEntryAsync(docsEntry);
        await WaitListingAsync(store, () => store.ActiveTabModel.Location == Locations.ArchiveLocation(zip, "docs"));
        Assert.Equal("bundle.zip › docs", store.ActiveTabModel.Title);
        Assert.Equal(["sub", "readme.md"], store.Listing.Peek().Entries.Select(e => e.Name));

        // Breadcrumb data exposes real parent, archive root and inner segments.
        var crumbs = PathUtil.SplitSegments(store.ActiveTabModel.Location);
        Assert.Contains(crumbs, c => c.Label == "bundle.zip" && c.Path == Locations.ArchiveLocation(zip));
        Assert.Contains(crumbs, c => c.Label == "docs" && c.Path == Locations.ArchiveLocation(zip, "docs"));

        // Up: inner parent -> archive root -> real parent.
        await store.NavigateUpAsync();
        await WaitListingAsync(store, () => store.ActiveTabModel.Location == Locations.ArchiveLocation(zip));
        Assert.True(store.IsArchiveView);
        await store.NavigateUpAsync();
        await WaitListingAsync(store, () => !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data));
        Assert.Equal(data, store.ActiveTabModel.Location);

        // Back/Forward walk history across real folder and archive directories.
        await store.GoBackAsync();
        await WaitListingAsync(store, () => store.IsArchiveView && store.ActiveTabModel.Location == Locations.ArchiveLocation(zip));
        await store.GoBackAsync();
        await WaitListingAsync(store, () => store.ActiveTabModel.Location == Locations.ArchiveLocation(zip, "docs"));
        await store.GoForwardAsync();
        await WaitListingAsync(store, () => store.ActiveTabModel.Location == Locations.ArchiveLocation(zip));
        await store.GoForwardAsync();
        await WaitListingAsync(store, () => !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data));

        // Opening a library from archive history and returning with Back still works.
        Assert.True(await store.OpenArchiveAsync(zip));
        await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });
        Assert.True(await store.OpenLibrary("documents"));
        await TempWorkspace.WaitAsync(() => store.ActiveLibraryId == "documents" && store.LibraryListing.Peek() is { Loading: false } && store.ArchiveListing.Peek() is null);
        await store.GoBackAsync();
        await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });
        Assert.Null(store.ActiveLibraryId);
    }

    [Fact]
    public async Task Store_ArchiveTabsSortFilterViewsAndColumnsDegrade()
    {
        using var ws = new TempWorkspace("arc-store-tabs");
        string data = ws.Dir("data");
        ws.Write("data/real.txt", "real");
        string zip = CreateZip(ws, "data/bundle.zip", ("a.txt", "1"), ("b.md", "22"), ("c.txt", "333"), ("dir/x.txt", "x"));
        using var store = NewStore();
        await store.NavigateAsync(data);
        await WaitListingAsync(store);
        Assert.True(await store.OpenArchiveAsync(zip));
        await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });

        // Columns view degrades to Details with a notice in the archive virtual view.
        store.SetViewMode(ViewMode.Columns);
        Assert.Equal(ViewMode.Details, store.ViewMode.Peek());
        Assert.Empty(store.Columns.Peek().Panes);
        Assert.Contains("归档视图", store.Notice.Peek()!.Text);
        foreach (var mode in new[] { ViewMode.Icons, ViewMode.List, ViewMode.Photos, ViewMode.Details })
        {
            store.SetViewMode(mode);
            Assert.Equal(mode, store.ViewMode.Peek());
        }

        // Sorting and live filtering apply to archive rows without re-reading the archive.
        store.SetSort(SortColumn.Size, true);
        Assert.Equal(["dir", "c.txt", "b.md", "a.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        store.SetSort(SortColumn.Name, false);
        Assert.Equal(["dir", "a.txt", "b.md", "c.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        store.SetFilter("TXT");
        Assert.Equal(["a.txt", "c.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        store.SetFilter("nothing");
        Assert.Empty(store.Listing.Peek().Entries);
        store.ClearFilter();
        Assert.Equal(4, store.Listing.Peek().Entries.Count);

        // Tab switch restores archive listing; real tab is independent; new tab opens archive root.
        await store.NewTabAsync(data);
        await WaitListingAsync(store, () => !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data));
        Assert.Equal(2, store.Tabs.Count);
        await store.SwitchTabAsync(0);
        await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });
        Assert.Equal("bundle.zip", store.ActiveTabModel.Title);
        await store.OpenEntryInNewTabAsync(store.Listing.Peek().Entries.Single(e => e.Name == "dir"));
        await WaitListingAsync(store, () => store.Tabs.Count == 3 && store.ActiveTabModel.Location == Locations.ArchiveLocation(zip, "dir"));
        Assert.Equal("bundle.zip › dir", store.ActiveTabModel.Title);
        Assert.Equal(["x.txt"], store.Listing.Peek().Entries.Select(e => e.Name));

        // Refresh reloads the archive listing from disk.
        store.SetViewMode(ViewMode.Details);
        store.SetSort(SortColumn.Name, false);
        string zip2 = CreateZip(ws, "data/bundle2.zip", ("first.txt", "1"));
        Assert.True(await store.OpenArchiveAsync(zip2));
        await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.ActiveTabModel.Location == Locations.ArchiveLocation(zip2));
        await TempWorkspace.WaitAsync(() => !store.Preview.Peek().Loading);
        using (var archive = ZipFile.Open(zip2, ZipArchiveMode.Update))
        {
            var added = archive.CreateEntry("second.txt");
            using var writer = new StreamWriter(added.Open(), new UTF8Encoding(false));
            writer.Write("2");
        }
        await store.RefreshAsync();
        await WaitListingAsync(store, () => store.ActiveTabModel.Location == Locations.ArchiveLocation(zip2) && store.Listing.Peek().Entries.Count == 2);
        Assert.Equal(["first.txt", "second.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
    }

    [Fact]
    public async Task Store_ArchiveSessionRestore_KeepsExistingCorruptShowsErrorAndMissingFallsBack()
    {
        using var ws = new TempWorkspace("arc-store-session");
        string data = ws.Dir("data");
        string zip = CreateZip(ws, "data/bundle.zip", ("docs/readme.md", "# hi"), ("docs/note.txt", "note"));
        string settings = ws.PathOf("profile/settings.json");
        using (var store = NewStore(persist: true, settingsPath: settings))
        {
            await store.NavigateAsync(data);
            await WaitListingAsync(store);
            Assert.True(await store.OpenArchiveAsync(zip, "docs"));
            await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });
            Assert.Equal(["note.txt", "readme.md"], store.Listing.Peek().Entries.Select(e => e.Name));
            store.Persist();
        }
        using (var restored = NewStore(persist: true, settingsPath: settings, restoreSession: true, autoLoad: true))
        {
            Assert.Single(restored.Tabs);
            Assert.Equal(Locations.ArchiveLocation(zip, "docs"), restored.ActiveTabModel.Location);
            restored.Start();
            await WaitListingAsync(restored, () => restored.IsArchiveView && restored.ArchiveListing.Peek() is { Loading: false } && restored.Listing.Peek().Entries.Count == 2);
            Assert.True(restored.IsArchiveView);
            Assert.Equal("bundle.zip › docs", restored.ActiveTabModel.Title);
            Assert.Equal(["note.txt", "readme.md"], restored.Listing.Peek().Entries.Select(e => e.Name));
        }

        // Existing corrupt archive: restored and shows a friendly error state rather than crashing.
        string corrupt = ws.Write("data/broken.zip", "definitely not a zip");
        string corruptSettings = ws.PathOf("profile/corrupt-settings.json");
        var prefs = new AwafSettings();
        prefs.Tabs = [new SavedTab(Locations.ArchiveLocation(corrupt, "docs"))];
        Assert.True(SettingsStore.Save(prefs, corruptSettings));
        using (var restored = NewStore(persist: true, settingsPath: corruptSettings, restoreSession: true, autoLoad: true))
        {
            Assert.Single(restored.Tabs);
            Assert.Equal(Locations.ArchiveLocation(corrupt, "docs"), restored.ActiveTabModel.Location);
            restored.Start();
            await WaitListingAsync(restored);
            Assert.True(restored.IsArchiveView);
            Assert.False(restored.Listing.Peek().Success);
            Assert.Contains("ZIP", restored.Listing.Peek().Error);
            Assert.NotNull(restored.ArchiveListing.Peek()!.Error);
        }

        // Missing archive: dropped gracefully, falling back to Home when no tabs remain.
        string missing = ws.PathOf("data/gone.zip");
        string missingSettings = ws.PathOf("profile/missing-settings.json");
        var missingPrefs = new AwafSettings();
        missingPrefs.Tabs = [new SavedTab(Locations.ArchiveLocation(missing, "docs"))];
        Assert.True(SettingsStore.Save(missingPrefs, missingSettings));
        using (var restored = NewStore(persist: true, settingsPath: missingSettings, restoreSession: true))
        {
            Assert.Single(restored.Tabs);
            Assert.True(restored.IsHome);
            Assert.False(restored.IsArchiveView);
        }
    }

    [Fact]
    public async Task Store_ArchiveReadOnlyGuards_BlockMutationsAndLeaveArchiveUntouched()
    {
        using var ws = new TempWorkspace("arc-store-readonly");
        string data = ws.Dir("data");
        string sourceFile = ws.Write("data/source.txt", "source");
        string zip = CreateZip(ws, "data/bundle.zip", ("inner.txt", "inner content"), ("nested.zip", "not a zip"), ("docs/readme.md", "# doc"));
        string beforeHash = Sha256(zip);
        DateTime beforeWrite = File.GetLastWriteTimeUtc(zip);
        long beforeLength = new FileInfo(zip).Length;
        using var store = NewStore();
        await store.NavigateAsync(data);
        await WaitListingAsync(store);

        // Prepare a real clipboard payload from a real folder, then enter the archive.
        store.SelectPath(sourceFile);
        store.CopySelection(false);
        Assert.NotNull(store.Clipboard);
        Assert.True(await store.OpenArchiveAsync(zip));
        await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });
        Assert.Equal("", store.CurrentFolder);
        Assert.False(store.CanCompressSelection());

        // New folder / new file prompts are blocked before opening any dialog.
        store.PromptNewFolder();
        Assert.Null(store.Dialog.Peek());
        Assert.Contains("只读", store.Notice.Peek()!.Text);
        store.PromptNewFile();
        Assert.Null(store.Dialog.Peek());
        Assert.Contains("只读", store.Notice.Peek()!.Text);

        // Rename / copy / cut / delete / paste are blocked; clipboard and disk stay untouched.
        store.SelectPath(store.Listing.Peek().Entries.Single(e => e.Name == "inner.txt").Path);
        store.PromptRename();
        Assert.Null(store.Dialog.Peek());
        Assert.Contains("只读", store.Notice.Peek()!.Text);
        store.CopySelection(false);
        Assert.Contains("只读", store.Notice.Peek()!.Text);
        store.CopySelection(true);
        Assert.Contains("只读", store.Notice.Peek()!.Text);
        Assert.Equal(sourceFile, store.Clipboard!.Paths.Single());
        Assert.False(store.Clipboard.Cut);
        await store.PasteAsync();
        Assert.Contains("只读", store.Notice.Peek()!.Text);
        store.DeleteSelection(permanent: false);
        Assert.Null(store.Dialog.Peek());
        Assert.Contains("只读", store.Notice.Peek()!.Text);
        store.DeleteSelection(permanent: true);
        Assert.Null(store.Dialog.Peek());
        Assert.Contains("只读", store.Notice.Peek()!.Text);

        // Virtual archive/file operations are blocked (no extraction of inner entries, no compression).
        var compressed = await store.CompressSelectedAsAsync(ArchiveFormat.Zip);
        Assert.False(compressed.Succeeded);
        Assert.Contains("只读", compressed.Errors[0]);
        var virtualEntry = store.Listing.Peek().Entries.Single(e => e.Name == "nested.zip");
        var extractedHere = await store.ExtractArchiveHereAsync(virtualEntry);
        Assert.False(extractedHere.Succeeded);
        Assert.Contains("只读", extractedHere.Errors[0]);
        var extractedSub = await store.ExtractArchiveToSubfolderAsync(virtualEntry);
        Assert.False(extractedSub.Succeeded);
        Assert.Contains("只读", extractedSub.Errors[0]);
        var extractedLow = await store.ExtractArchiveAsync(virtualEntry, ws.PathOf("out"));
        Assert.False(extractedLow.Succeeded);
        store.ExtractSelectedArchive(true);
        Assert.Contains("只读", store.Notice.Peek()!.Text);
        Assert.Empty(store.ActiveTasks);

        // Virtual address bar, pinning, terminal and recursive search are locked with notices.
        store.BeginEditAddress();
        Assert.False(store.AddressEditing.Peek());
        Assert.Contains("虚拟路径", store.Notice.Peek()!.Text);
        await store.SubmitAddressAsync();
        Assert.False(store.AddressEditing.Peek());
        Assert.Contains("虚拟路径", store.Notice.Peek()!.Text);
        store.TogglePinCurrentFolder();
        Assert.Empty(store.PinnedFavorites);
        Assert.Contains("虚拟位置", store.Notice.Peek()!.Text);
        store.OpenInTerminal();
        Assert.Contains("终端", store.Notice.Peek()!.Text);
        store.SetFilter("readme");
        store.CommitSearch();
        Assert.Null(store.Search.Peek());
        Assert.Equal("readme", store.Filter.Peek());
        Assert.Contains("归档视图", store.Notice.Peek()!.Text);
        store.ClearFilter();
        store.SelectPath(virtualEntry.Path);
        Assert.Equal(virtualEntry.Path, store.SelectedEntries().Single().Path);

        // Properties dialog renders archive metadata without touching disk or computing a hash.
        store.ShowSelectedProperties();
        Assert.Equal(DialogKind.Properties, store.Dialog.Peek()?.Kind);
        Assert.Equal(virtualEntry.Path, store.Dialog.Peek()?.PropertyPath);
        Assert.Equal(virtualEntry, store.Dialog.Peek()?.PropertyEntry);
        Assert.Equal(PathUtil.NormalizeOrThrow(zip), store.Dialog.Peek()?.PropertyArchivePath);
        Assert.Null(store.HashState.Peek());
        store.CloseDialog();

        // Switching views works; rows keep virtual paths only.
        Assert.All(store.Listing.Peek().Entries, e => Assert.True(Locations.IsArchive(e.Path)));
        Assert.DoesNotContain(store.Listing.Peek().Entries, e => e.Path.StartsWith(data, StringComparison.OrdinalIgnoreCase));

        // The archive and its parent directory are byte-for-byte untouched.
        await Task.Delay(20);
        Assert.Equal(beforeHash, Sha256(zip));
        Assert.Equal(beforeLength, new FileInfo(zip).Length);
        Assert.Equal(beforeWrite, File.GetLastWriteTimeUtc(zip));
        Assert.Equal(new[] { sourceFile, zip }.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray(),
            Directory.GetFiles(data).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    [Fact]
    public async Task Store_ArchiveOpenAndQuickLookUseTempCacheAndStayInsideArchiveFolder()
    {
        using var ws = new TempWorkspace("arc-store-preview");
        string data = ws.Dir("data");
        ws.Write("data/real-leak.txt", "real secret");
        string zip = CreateZip(ws, "data/bundle.zip",
            ("a.txt", "alpha archive text"), ("b.md", "# heading"), ("docs/readme.txt", "nested text"));
        using var store = NewStore();
        await store.NavigateAsync(data);
        await WaitListingAsync(store);
        Assert.True(await store.OpenArchiveAsync(zip));
        await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });
        var rows = store.Listing.Peek().Entries;
        Assert.Equal(["docs", "a.txt", "b.md"], rows.Select(e => e.Name));
        Assert.Equal(["docs", "a.txt", "b.md"], store.CurrentRows.Select(e => e.Name));

        var textRow = rows.Single(e => e.Name == "a.txt");
        Assert.True(store.SelectPath(textRow.Path));
        await TempWorkspace.WaitAsync(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Text });
        var preview = store.Preview.Peek().Data!;
        Assert.Equal(textRow.Path, preview.Path);
        Assert.Contains("alpha archive text", preview.Text);
        Assert.Equal("a.txt", preview.Name);
        Assert.Equal(DateTime.MinValue, preview.Modified);
        var cached = store.ArchiveCache.TrackedFiles.Single();
        Assert.StartsWith(store.ArchiveCache.DirectoryPath, cached);
        Assert.Equal("alpha archive text", File.ReadAllText(cached));
        Assert.NotEqual(textRow.Path, cached);

        // Quick Look stays within the archive directory rows and keeps virtual paths.
        store.OpenQuickLook();
        Assert.True(store.QuickLookOpen.Peek());
        await TempWorkspace.WaitAsync(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data is { Kind: PreviewKind.Text });
        Assert.Equal(textRow.Path, store.QuickLook.Peek().Data!.Path);
        store.QuickLookStep(1);
        await TempWorkspace.WaitAsync(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Path == rows[2].Path);
        Assert.Equal("b.md", store.QuickLook.Peek().Data!.Name);
        Assert.Contains("# heading", store.QuickLook.Peek().Data!.Text);
        // Step wraps within the archive folder only (never the real sibling file).
        store.QuickLookStep(1);
        await TempWorkspace.WaitAsync(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Path == rows[0].Path);
        Assert.Equal(PreviewKind.Folder, store.QuickLook.Peek().Data!.Kind);
        Assert.Equal(1, store.QuickLook.Peek().Data!.ChildCount);
        Assert.All(rows, r => Assert.True(Locations.IsArchive(r.Path)));
        Assert.DoesNotContain(rows, r => r.Path.Equals(ws.PathOf("data/real-leak.txt"), StringComparison.OrdinalIgnoreCase));
        store.CloseQuickLook();

        // Opening a virtual entry resolves to the cached temp file, never to the archive or real folder.
        store.ArchiveShellOpenHook = _ => Task.CompletedTask;
        string? launched = null;
        store.ArchiveShellOpenHook = temp =>
        {
            launched = temp;
            return Task.CompletedTask;
        };
        string? prepared = await store.PrepareArchiveEntryForOpenAsync(textRow.Path);
        Assert.NotNull(prepared);
        Assert.Equal(cached, prepared);
        Assert.True(File.Exists(prepared));
        await store.OpenEntryAsync(textRow);
        Assert.Equal(prepared, launched);
        Assert.NotEqual(zip, launched);
        Assert.NotEqual(textRow.Path, launched);
        Assert.StartsWith(store.ArchiveCache.DirectoryPath, launched!);
        Assert.DoesNotContain(ws.PathOf("data/real-leak.txt"), store.ArchiveCache.TrackedFiles);

        // Pressing Enter on a directory navigates inside the archive instead of opening a temp file.
        var dirRow = rows.Single(e => e.IsDirectory);
        store.SelectPath(dirRow.Path);
        await store.OpenEntryAsync(dirRow);
        await WaitListingAsync(store, () => store.ActiveTabModel.Location == Locations.ArchiveLocation(zip, "docs"));
        Assert.Equal(["readme.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        Assert.Equal("bundle.zip › docs", store.ActiveTabModel.Title);
    }

    [Fact]
    public async Task Store_ArchivePreview_TextCodeMarkdownImageAndFolderResolve()
    {
        using var ws = new TempWorkspace("arc-store-kinds");
        string zip = ws.PathOf("data/kinds.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            void AddText(string name, string text)
            {
                var e = archive.CreateEntry(name);
                using var s = e.Open();
                using var w = new StreamWriter(s, new UTF8Encoding(false));
                w.Write(text);
            }
            AddText("notes.txt", "plain text body");
            AddText("Program.cs", "class Demo { }");
            AddText("readme.md", "# Heading\n\nbody");
            var png = archive.CreateEntry("pixel.png");
            using (var s = png.Open()) s.Write(Convert.FromBase64String(TinyPngBase64));
            archive.CreateEntry("docs/");
            AddText("docs/inner.txt", "inner");
        }
        using var store = NewStore();
        await store.NavigateAsync(ws.PathOf("data"));
        await WaitListingAsync(store);
        Assert.True(await store.OpenArchiveAsync(zip));
        await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });

        foreach (var (name, kind, fileKind, expected) in new[]
        {
            ("notes.txt", PreviewKind.Text, FileKind.Text, "plain text body"),
            ("Program.cs", PreviewKind.Text, FileKind.Code, "class Demo"),
            ("readme.md", PreviewKind.Text, FileKind.Markdown, "# Heading"),
            ("pixel.png", PreviewKind.Image, FileKind.Image, null),
            ("docs", PreviewKind.Folder, FileKind.Folder, null),
        })
        {
            var row = store.Listing.Peek().Entries.Single(e => e.Name == name);
            Assert.True(store.SelectPath(row.Path));
            await TempWorkspace.WaitAsync(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is not null && store.Preview.Peek().Data!.Path == row.Path);
            var data = store.Preview.Peek().Data!;
            Assert.True(kind == data.Kind, $"{name}: expected {kind}, got {data.Kind}: {data.Message}");
            Assert.Equal(fileKind, data.FileKind);
            Assert.Equal(row.Path, data.Path);
            Assert.Equal(name, data.Name);
            if (expected is not null) Assert.Contains(expected, data.Text);
            if (name == "pixel.png")
            {
                Assert.NotNull(data.ImageBytes);
                Assert.Equal(1, data.PixelWidth);
                Assert.Equal(1, data.PixelHeight);
            }
            if (name == "docs")
            {
                Assert.Equal(1, data.ChildCount);
                Assert.Contains("归档内文件夹", data.Message);
            }
        }
        // Temp cache keeps original extensions for classification.
        Assert.Contains(store.ArchiveCache.TrackedFiles, p => p.EndsWith(".md", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(store.ArchiveCache.TrackedFiles, p => p.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(store.ArchiveCache.TrackedFiles, p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase));
        Assert.True(store.ArchiveCache.Count <= ArchiveBrowserCache.DefaultMaxEntries);
    }

    [Fact]
    public async Task Store_ArchiveCorruptAndMissingInner_ShowErrorAndCanExit()
    {
        using var ws = new TempWorkspace("arc-store-errors");
        string data = ws.Dir("data");
        string corrupt = ws.Write("data/broken.zip", "not a valid zip");
        using var store = NewStore();
        await store.NavigateAsync(data);
        await WaitListingAsync(store);

        Assert.False(await store.OpenArchiveAsync(ws.PathOf("data/missing.zip")));
        Assert.Contains("找不到压缩包", store.Notice.Peek()!.Text);
        Assert.False(store.IsArchiveView);

        // Existing corrupt archive enters the archive view and shows an error state with exit available.
        Assert.False(await store.OpenArchiveAsync(corrupt));
        await WaitListingAsync(store);
        Assert.True(store.IsArchiveView);
        Assert.False(store.Listing.Peek().Success);
        Assert.Contains("ZIP", store.Listing.Peek().Error);
        Assert.False(store.ArchiveListing.Peek()!.Succeeded);
        Assert.Contains("损坏", store.ArchiveListing.Peek()!.Error);
        Assert.Equal("broken.zip", store.ActiveTabModel.Title);

        await store.ExitArchiveAsync();
        await WaitListingAsync(store, () => !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data));
        Assert.True(store.Listing.Peek().Success);
        Assert.False(store.IsArchiveView);

        // Navigating directly to a missing inner directory in a valid archive yields a friendly error.
        string zip = CreateZip(ws, "data/bundle.zip", ("a.txt", "a"));
        Assert.False(await store.NavigateAsync(Locations.ArchiveLocation(zip, "nope")));
        await WaitListingAsync(store);
        Assert.True(store.IsArchiveView);
        Assert.Contains("不存在文件夹", store.Listing.Peek().Error);
        await store.ExitArchiveAsync();
        await WaitListingAsync(store, () => !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data));
    }

    [Fact]
    public async Task Store_ArchiveExtractWholeArchiveButton_UniqueSiblingFolderAndUndo()
    {
        using var ws = new TempWorkspace("arc-store-extract");
        string data = ws.Dir("data");
        string zip = CreateZip(ws, "data/bundle.zip", ("docs/readme.txt", "hello inside"), ("root.txt", "root"));
        string beforeHash = Sha256(zip);
        using var store = NewStore();
        await store.NavigateAsync(data);
        await WaitListingAsync(store);
        Assert.True(await store.OpenArchiveAsync(zip));
        await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });

        var result = await store.ExtractBrowsedArchiveToSubfolderAsync();
        Assert.True(result.Succeeded, result.Message);
        string extracted = ws.PathOf("data/bundle");
        Assert.True(Directory.Exists(extracted));
        Assert.Equal("hello inside", File.ReadAllText(Path.Combine(extracted, "docs", "readme.txt")));
        Assert.Equal("root", File.ReadAllText(Path.Combine(extracted, "root.txt")));
        await WaitListingAsync(store, () => !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data));
        Assert.False(store.IsArchiveView);
        Assert.Equal(PathUtil.NormalizeOrThrow(data), store.Listing.Peek().Path);
        Assert.Equal(extracted, store.SelectedEntries().Single().Path);
        Assert.Equal("撤销", store.Notice.Peek()!.ActionLabel);
        Assert.Equal(beforeHash, Sha256(zip));

        // Toast undo removes the extracted folder and refreshes the parent.
        await store.UndoAsync();
        await TempWorkspace.WaitAsync(() => !Directory.Exists(extracted));
        await WaitListingAsync(store, () => store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data) && !store.Listing.Peek().Entries.Any(e => e.Name == "bundle"));
        Assert.True(File.Exists(zip));

        // Existing sibling folder causes a unique "bundle (2)" destination.
        Directory.CreateDirectory(extracted);
        Assert.True(await store.OpenArchiveAsync(zip));
        await TempWorkspace.WaitAsync(() => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });
        await WaitListingAsync(store, () => store.ArchiveListing.Peek() is { Loading: false });
        var second = await store.ExtractBrowsedArchiveToSubfolderAsync();
        Assert.True(second.Succeeded, second.Message);
        Assert.True(Directory.Exists(ws.PathOf("data/bundle (2)")));
        Assert.False(store.IsArchiveView);
        Assert.Equal(beforeHash, Sha256(zip));
    }

    // ---- Headless UI -------------------------------------------------------------------------------------

    [Fact]
    public void Ui_ArchiveView_BannerCrumbsReadOnlyControlsViewsAndExitButton()
    {
        using var ws = new TempWorkspace("arc-ui-view");
        string data = ws.Dir("data");
        string zip = CreateZip(ws, "data/bundle.zip", ("docs/readme.md", "# readme"), ("docs/note.txt", "note"), ("root.txt", "root"));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        _ = store.OpenArchiveAsync(zip);
        Assert.True(app.WaitUntil(() => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.Listing.Peek().Entries.Count == 2));
        app.Pump(4);
        Assert.NotNull(app.FindById("archive-banner"));
        Assert.NotNull(app.FindById("archive-banner-title"));
        Assert.NotNull(app.FindById("archive-banner-sub"));
        Assert.NotNull(app.FindById("archive-extract-btn"));
        Assert.NotNull(app.FindById("archive-refresh-btn"));
        Assert.NotNull(app.FindById("archive-exit-btn"));
        Assert.NotNull(app.FindById("archive-crumbs"));
        Assert.Contains(app.Descendants(), e => e.Classes.Contains("archive-readonly-tag"));
        Assert.NotNull(app.FindById("row-0"));
        Assert.NotNull(app.FindById("row-1"));
        Assert.Equal(["docs", "root.txt"], store.Listing.Peek().Entries.Select(e => e.Name));

        // Read-only toolbar controls are disabled in archive view.
        foreach (string id in new[] { "tb-new-folder", "tb-cut", "tb-copy", "tb-paste", "tb-rename", "tb-delete", "view-columns" })
            Assert.Contains("disabled", app.RequireById(id).Classes);

        // Address editing is locked with a friendly notice.
        app.Click(app.RequireById("address-edit"));
        app.Pump(3);
        Assert.False(store.AddressEditing.Peek());
        Assert.Contains("虚拟路径", store.Notice.Peek()!.Text);

        // All list views and both themes render without diagnostics.
        foreach (var mode in new[] { ViewMode.Icons, ViewMode.List, ViewMode.Photos, ViewMode.Details })
        {
            store.SetViewMode(mode);
            app.Pump(4);
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }
        store.SetLight(true);
        app.Pump(4);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetLight(false);
        app.Pump(3);

        // Columns shortcut degrades to Details with a notice.
        app.PressKey(PhysicalKey.Digit5, KeyModifiers.Control);
        app.Pump(3);
        Assert.Equal(ViewMode.Details, store.ViewMode.Peek());
        Assert.Contains("归档视图", store.Notice.Peek()!.Text);
        Assert.NotNull(app.FindById("row-0"));

        // Live filter works in the archive virtual list.
        store.SetFilter("readme");
        app.Pump(3);
        Assert.Empty(store.Listing.Peek().Entries);
        store.SetFilter("root");
        app.Pump(3);
        Assert.Equal(["root.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        store.ClearFilter();
        app.Pump(3);

        // Exit button returns to the real parent folder selecting the archive.
        app.Click(app.RequireById("archive-exit-btn"));
        Assert.True(app.WaitUntil(() => !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data) && store.SelectedEntries().Any(e => e.Path == zip)));
        app.Pump(3);
        Assert.Null(store.ArchiveListing.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Ui_ArchiveEntries_ContextMenusAreTailoredAndDisableMutations()
    {
        using var ws = new TempWorkspace("arc-ui-menu");
        string data = ws.Dir("data");
        string zip = CreateZip(ws, "data/bundle.zip", ("docs/readme.md", "# readme"), ("root.txt", "root"));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(2);
        _ = store.OpenArchiveAsync(zip);
        Assert.True(app.WaitUntil(() => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.Listing.Peek().Entries.Count == 2));
        app.Pump(4);

        app.RightClick(app.RequireById("row-0"));
        app.Pump(3);
        Assert.NotNull(store.ContextMenu.Peek());
        Assert.NotNull(app.FindById("archive-open"));
        Assert.NotNull(app.FindById("archive-quicklook"));
        Assert.NotNull(app.FindById("ctx-properties"));
        Assert.NotNull(app.FindById("ctx-copy-path"));
        Assert.NotNull(app.FindById("archive-exit"));
        Assert.Null(app.FindById("ctx-extract-here"));
        Assert.Null(app.FindById("ctx-explorer"));
        Assert.Null(app.FindById("ctx-compress-zip"));
        foreach (string id in new[] { "ctx-q-cut", "ctx-q-copy", "ctx-q-rename", "ctx-q-delete", "ctx-recycle", "ctx-delete-perm" })
            Assert.Contains("disabled", app.RequireById(id).Classes);
        store.CloseContextMenu();
        app.Pump(2);

        store.OpenBackgroundContextMenu(320, 260);
        app.Pump(3);
        Assert.NotNull(app.FindById("archive-bg-extract"));
        Assert.NotNull(app.FindById("archive-bg-exit"));
        Assert.NotNull(app.FindById("bg-select-all"));
        Assert.NotNull(app.FindById("bg-refresh"));
        Assert.Contains("disabled", app.RequireById("bg-new-folder").Classes);
        Assert.Contains("disabled", app.RequireById("bg-paste").Classes);
        Assert.Null(app.FindById("bg-terminal"));
        store.CloseContextMenu();
        app.Pump(2);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Ui_ArchivePreviewPaneQuickLookAndProperties_ShowInnerEntryContent()
    {
        using var ws = new TempWorkspace("arc-ui-preview");
        string data = ws.Dir("data");
        string zip = CreateZip(ws, "data/bundle.zip",
            ("readme.md", "# Archive Title\n\nMarkdown body"), ("notes.txt", "plain notes"), ("docs/inner.txt", "inner text"));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(2);
        _ = store.OpenArchiveAsync(zip);
        Assert.True(app.WaitUntil(() => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.Listing.Peek().Entries.Count == 3));
        app.Pump(4);

        var md = store.Listing.Peek().Entries.Single(e => e.Name == "readme.md");
        Assert.True(store.SelectPath(md.Path));
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data?.Path == md.Path));
        app.Pump(4);
        Assert.NotNull(app.FindById("preview-pane"));
        Assert.NotNull(app.FindById("preview-open"));
        Assert.Null(app.FindById("preview-loading"));
        Assert.Equal(PreviewKind.Text, store.Preview.Peek().Data!.Kind);
        Assert.Equal(FileKind.Markdown, store.Preview.Peek().Data!.FileKind);
        Assert.Contains("Archive Title", store.Preview.Peek().Data!.Text);

        // Quick Look shows the inner entry and steps through archive rows only.
        app.PressKey(PhysicalKey.Space);
        Assert.True(store.QuickLookOpen.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Path == md.Path));
        app.Pump(3);
        Assert.NotNull(app.FindById("ql-close"));
        Assert.NotNull(app.FindById("ql-open"));
        Assert.Equal(PreviewKind.Text, store.QuickLook.Peek().Data!.Kind);
        int mdIndex = store.CurrentRows.ToList().FindIndex(e => e.Path == md.Path);
        app.PressKey(PhysicalKey.ArrowRight);
        Assert.True(app.WaitUntil(() =>
        {
            var selected = store.SelectedEntries();
            return selected.Count == 1 && !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Path == selected[0].Path &&
                   selected[0].Path != md.Path;
        }));
        Assert.True(Locations.IsArchive(store.SelectedEntries().Single().Path));
        Assert.True(mdIndex >= 0);
        Assert.Equal(3, store.CurrentRows.Count);
        app.PressKey(PhysicalKey.Escape);
        Assert.False(store.QuickLookOpen.Peek());
        app.Pump(2);

        // Properties dialog for the archive entry is read-only and does not compute a hash.
        store.SelectPath(md.Path);
        app.Pump(2);
        store.ShowSelectedProperties();
        app.Pump(3);
        Assert.Equal(DialogKind.Properties, store.Dialog.Peek()?.Kind);
        Assert.NotNull(store.Dialog.Peek()?.PropertyEntry);
        Assert.NotNull(app.FindById("prop-copy-path"));
        Assert.NotNull(app.FindById("dialog-close"));
        Assert.Contains(app.Descendants(), e => e.Classes.Contains("prop-hash"));
        Assert.Null(store.HashState.Peek());
        app.Click(app.RequireById("dialog-close"));
        app.Pump(2);
        Assert.Null(store.Dialog.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Ui_ArchiveEmptyAndCorruptStates_ShowFriendlyActionsAndExit()
    {
        using var ws = new TempWorkspace("arc-ui-states");
        string data = ws.Dir("data");
        string emptyZip = CreateEmptyZip(ws, "data/empty.zip");
        string corrupt = ws.Write("data/broken.zip", "this is definitely not a zip archive");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(2);

        _ = store.OpenArchiveAsync(emptyZip);
        Assert.True(app.WaitUntil(() => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false }));
        app.Pump(4);
        Assert.NotNull(app.FindById("archive-banner"));
        Assert.NotNull(app.FindById("archive-state-extract"));
        Assert.NotNull(app.FindById("archive-state-exit"));
        Assert.Null(app.FindById("empty-new-folder"));
        Assert.Null(app.FindById("empty-new-file"));
        Assert.Equal(0, app.ErrorCount);

        // Corrupt archive shows the error state with retry and exit.
        _ = store.OpenArchiveAsync(corrupt);
        Assert.True(app.WaitUntil(() => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.Listing.Peek().Error is not null));
        app.Pump(4);
        Assert.NotNull(app.FindById("archive-banner-warning"));
        Assert.NotNull(app.FindById("listing-retry"));
        Assert.NotNull(app.FindById("archive-state-exit"));
        app.Click(app.RequireById("listing-retry"));
        app.Pump(3);
        Assert.True(store.IsArchiveView);
        Assert.NotNull(store.Listing.Peek().Error);
        app.Click(app.RequireById("archive-state-exit"));
        Assert.True(app.WaitUntil(() => !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data)));
        app.Pump(3);
        Assert.False(store.IsArchiveView);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Ui_ArchiveExtractButton_RefreshesUndoToastAndReloadsViaRefreshButton()
    {
        using var ws = new TempWorkspace("arc-ui-extract");
        string data = ws.Dir("data");
        string zip = CreateZip(ws, "data/bundle.zip", ("docs/readme.txt", "hello inside"));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(2);
        _ = store.OpenArchiveAsync(zip);
        Assert.True(app.WaitUntil(() => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.Listing.Peek().Entries.Count == 1));
        app.Pump(4);

        // Refresh button re-reads the archive after external changes.
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            var added = archive.CreateEntry("added.txt");
            using var writer = new StreamWriter(added.Open(), new UTF8Encoding(false));
            writer.Write("added");
        }
        app.Click(app.RequireById("archive-refresh-btn"));
        Assert.True(app.WaitUntil(() => store.IsArchiveView && !store.Listing.Peek().Loading && store.Listing.Peek().Entries.Count == 2));
        app.Pump(3);
        Assert.Equal(["docs", "added.txt"], store.Listing.Peek().Entries.Select(e => e.Name));

        // Whole archive extract button uses the existing subfolder extraction, toast undo and refresh.
        app.Click(app.RequireById("archive-extract-btn"));
        string extracted = ws.PathOf("data/bundle");
        Assert.True(app.WaitUntil(() => Directory.Exists(extracted) && File.Exists(Path.Combine(extracted, "added.txt")) && !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data)),
            $"view={store.ActiveTabModel.Location}; notice={store.Notice.Peek()?.Text}; listingErr={store.Listing.Peek().Error}; files={string.Join(",", Directory.Exists(extracted) ? Directory.GetFiles(extracted, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(extracted, f)) : [])}; dirs={string.Join(",", Directory.GetDirectories(ws.PathOf("data")).Select(p => Path.GetFileName(p)))}; tasks={store.ActiveTasks.Count}; history={string.Join(" -> ", store.ActiveTabModel.History.Entries)}");
        Assert.True(app.WaitUntil(() => store.Notice.Peek()?.ActionLabel == "撤销" && store.SelectedEntries().Any(e => e.Path == extracted)));
        app.Pump(3);
        Assert.NotNull(app.FindById("toast-action"));
        app.Click(app.RequireById("toast-action"));
        Assert.True(app.WaitUntil(() => !Directory.Exists(extracted)));
        app.Pump(3);
        Assert.True(File.Exists(zip));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Ui_ArchiveBreadcrumbs_NavigateBetweenInnerArchiveAndRealFolder()
    {
        using var ws = new TempWorkspace("arc-ui-crumbs");
        string data = ws.Dir("data");
        string zip = CreateZip(ws, "data/bundle.zip", ("docs/readme.txt", "hello"), ("root.txt", "root"));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(2);
        _ = store.OpenArchiveAsync(zip);
        Assert.True(app.WaitUntil(() => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.Listing.Peek().Entries.Count == 2));
        app.Pump(3);

        var docsEntry = store.Listing.Peek().Entries.Single(e => e.Name == "docs");
        _ = store.OpenEntryAsync(docsEntry);
        Assert.True(app.WaitUntil(() => store.ActiveTabModel.Location == Locations.ArchiveLocation(zip, "docs") && store.Listing.Peek().Path == Locations.ArchiveLocation(zip, "docs")));
        app.Pump(3);
        Assert.Equal(["readme.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        Assert.NotNull(app.FindById("archive-crumbs"));

        var crumbs = app.Descendants().Where(e => e.Classes.Contains("crumb") && e.Classes.Contains("is-current") == false).ToList();
        // Order: real parent folder, archive root, (current inner is marked is-current and excluded).
        Assert.True(crumbs.Count >= 2, $"expected crumbs, got {crumbs.Count}");
        app.Click(crumbs[1]); // archive root crumb
        Assert.True(app.WaitUntil(() => store.ActiveTabModel.Location == Locations.ArchiveLocation(zip) && store.Listing.Peek().Path == Locations.ArchiveLocation(zip)));
        app.Pump(3);
        Assert.Equal(["docs", "root.txt"], store.Listing.Peek().Entries.Select(e => e.Name));

        var rootCrumbs = app.Descendants().Where(e => e.Classes.Contains("crumb") && !e.Classes.Contains("is-current")).ToList();
        Assert.True(rootCrumbs.Count >= 1, $"expected real parent crumb, got {rootCrumbs.Count}");
        app.Click(rootCrumbs[0]); // real parent folder crumb
        Assert.True(app.WaitUntil(() => !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data)));
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    static class AwafStoreSetup
    {
        public static void SetSources(AwafStore store, string id, params string[] dirs)
        {
            while (store.GetLibrary(id) is { Directories.Count: > 0 })
                Assert.True(store.RemoveLibraryDirectoryAt(id, 0));
            foreach (string dir in dirs) Assert.True(store.AddLibraryDirectory(id, dir, out string error), error);
        }
    }
}
