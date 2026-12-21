using Awaf.Core;

namespace Awaf.Tests;

public sealed class ClassifierAndFormattingTests
{
    [Theory]
    [InlineData("photo.png", false, FileKind.Image)]
    [InlineData("notes.md", false, FileKind.Markdown)]
    [InlineData("Program.cs", false, FileKind.Code)]
    [InlineData("settings.json", false, FileKind.Config)]
    [InlineData("archive.ZIP", false, FileKind.Archive)]
    [InlineData("run.exe", false, FileKind.Executable)]
    [InlineData("unknown.xyz", false, FileKind.Other)]
    [InlineData("Anything", true, FileKind.Folder)]
    public void Classify_UsesDirectoryAndExtension(string name, bool isDir, FileKind expected) =>
        Assert.Equal(expected, FileClassifier.Classify(name, isDir));

    [Fact]
    public void TypeName_IsFriendly()
    {
        Assert.Equal("文件夹", FileClassifier.TypeName(FileKind.Folder, null, true));
        Assert.Equal("Markdown 文档", FileClassifier.TypeName(FileKind.Markdown, ".md", false));
        Assert.Equal("PNG 图像", FileClassifier.TypeName(FileKind.Image, ".png", false));
        Assert.Equal("ZIP 压缩文件", FileClassifier.TypeName(FileKind.Archive, ".zip", false));
        Assert.Equal("C# 源文件", FileClassifier.TypeName(FileKind.Code, ".cs", false));
    }

    [Fact]
    public void DisplayName_HidesExtensions_ExceptFoldersAndShortcuts()
    {
        Assert.Equal("report", FileClassifier.DisplayName("report.pdf", ".pdf", false, showExtensions: false));
        Assert.Equal("report.pdf", FileClassifier.DisplayName("report.pdf", ".pdf", false, showExtensions: true));
        Assert.Equal("app.lnk", FileClassifier.DisplayName("app.lnk", ".lnk", false, showExtensions: false));
        Assert.Equal("Folder.v2", FileClassifier.DisplayName("Folder.v2", null, true, showExtensions: false));
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(10240, "10 KB")]
    [InlineData(1048576, "1 MB")]
    [InlineData(5L * 1048576, "5 MB")]
    [InlineData(-1, "—")]
    public void Size_FormatsHumanReadable(long bytes, string expected) => Assert.Equal(expected, Formatting.Size(bytes));

    [Fact]
    public void RelativeDate_HandlesTodayYesterdayAndOlder()
    {
        var now = new DateTime(2026, 12, 21, 15, 0, 0);
        Assert.Equal("今天 09:30", Formatting.RelativeDate(new DateTime(2026, 12, 21, 9, 30, 0), now));
        Assert.Equal("昨天 22:05", Formatting.RelativeDate(new DateTime(2026, 12, 20, 22, 5, 0), now));
        Assert.Equal("3 天前 08:00", Formatting.RelativeDate(new DateTime(2026, 12, 18, 8, 0, 0), now));
        Assert.Equal("12月10日 08:00", Formatting.RelativeDate(new DateTime(2026, 12, 10, 8, 0, 0), now));
        Assert.Equal("2025年3月1日", Formatting.RelativeDate(new DateTime(2025, 3, 1, 8, 0, 0), now));
    }
}

public sealed class PathAndSortingTests
{
    [Fact]
    public void NaturalComparer_OrdersNumbersByValue()
    {
        var comparer = NaturalStringComparer.Instance;
        Assert.True(comparer.Compare("file2", "file10") < 0);
        Assert.True(comparer.Compare("File2", "file10") < 0);
        Assert.True(comparer.Compare("img001", "img2") < 0);
        Assert.Equal(0, comparer.Compare("Report", "report"));
        Assert.True(comparer.Compare("a", "a1") < 0);
    }

    [Fact]
    public void NavigationHistory_TruncatesForwardEntries()
    {
        var history = new NavigationHistory(Locations.Home);
        Assert.False(history.GoBack(out _));
        history.Navigate(@"C:\A");
        history.Navigate(@"C:\B");
        history.Navigate(@"C:\C");
        Assert.True(history.GoBack(out string back));
        Assert.Equal(@"C:\B", back);
        Assert.True(history.CanGoForward);
        history.Navigate(@"C:\D");
        Assert.False(history.CanGoForward);
        Assert.Equal(@"C:\D", history.Current);
        Assert.Equal(4, history.Entries.Count);
        Assert.False(history.CanGoForward);
    }

    [Fact]
    public void PathUtil_NormalizesQuotesEnvironmentAndRelativePaths()
    {
        using var ws = new TempWorkspace("normalize");
        string sub = ws.Dir("Sub");
        Assert.True(PathUtil.TryNormalize("\"" + sub + "\"", null, out string normalized, out _));
        Assert.Equal(sub, normalized);
        Assert.True(PathUtil.TryNormalize("child", ws.Root, out string relative, out _));
        Assert.Equal(Path.Combine(ws.Root, "child"), relative);
        Assert.True(PathUtil.TryNormalize(@"~", null, out string home, out _));
        Assert.Equal(Path.TrimEndingDirectorySeparator(PathUtil.HomeDirectory), home);
        Assert.False(PathUtil.TryNormalize("", null, out _, out string error));
        Assert.NotEmpty(error);
    }

    [Fact]
    public void PathUtil_SplitsDriveBreadcrumbs()
    {
        var crumbs = PathUtil.SplitSegments(@"C:\Users\Demo\Docs");
        Assert.Equal(4, crumbs.Count);
        Assert.Equal("C:", crumbs[0].Label);
        Assert.True(crumbs[0].IsRoot);
        Assert.Equal("Users", crumbs[1].Label);
        Assert.Equal("Docs", crumbs[3].Label);
        Assert.Equal(@"C:\Users\Demo\Docs", crumbs[3].Path);
    }

    [Fact]
    public void PathUtil_DetectsSelfAndDescendants()
    {
        Assert.True(PathUtil.IsSameOrDescendant(@"C:\Data\Sub\File.txt", @"C:\Data"));
        Assert.True(PathUtil.IsSameOrDescendant(@"C:\Data", @"C:\Data"));
        Assert.False(PathUtil.IsSameOrDescendant(@"C:\Database\File.txt", @"C:\Data"));
        Assert.False(PathUtil.IsSameOrDescendant(@"D:\Data\File.txt", @"C:\Data"));
    }

    [Fact]
    public void UniqueDestination_UsesCopyAndNumberedPatterns()
    {
        using var ws = new TempWorkspace("unique");
        ws.Write("report.pdf");
        Assert.Equal(Path.Combine(ws.Root, "report - Copy.pdf"), PathUtil.GetUniqueDestination(ws.Root, "report.pdf", false, copyStyle: true));
        ws.Write("report - Copy.pdf");
        Assert.Equal(Path.Combine(ws.Root, "report - Copy (2).pdf"), PathUtil.GetUniqueDestination(ws.Root, "report.pdf", false, copyStyle: true));
        Assert.Equal(Path.Combine(ws.Root, "report (2).pdf"), PathUtil.GetUniqueDestination(ws.Root, "report.pdf", false, copyStyle: false));
    }

    [Fact]
    public void FileSorter_FoldersFirstFilterAndDirection()
    {
        var folderB = Entry("Folder B", true, 0, 2);
        var folderA = Entry("folder a", true, 0, 1);
        var file2 = Entry("file2.txt", false, 20, 3);
        var file10 = Entry("file10.txt", false, 100, 4);
        var entries = new[] { file10, folderB, file2, folderA };

        var natural = FileSorter.Apply(entries, new FileListOptions());
        Assert.Equal(["folder a", "Folder B", "file2.txt", "file10.txt"], natural.Select(e => e.Name));

        var desc = FileSorter.Apply(entries, new FileListOptions(SortColumn: SortColumn.Name, SortDescending: true));
        Assert.Equal(["Folder B", "folder a", "file10.txt", "file2.txt"], desc.Select(e => e.Name));

        var mixed = FileSorter.Apply(entries, new FileListOptions(SortColumn: SortColumn.Name, FoldersFirst: false));
        Assert.Equal("file2.txt", mixed[0].Name);

        var size = FileSorter.Apply(entries, new FileListOptions(SortColumn: SortColumn.Size, SortDescending: true, FoldersFirst: false));
        Assert.Equal("file10.txt", size[0].Name);
        Assert.Equal("file2.txt", size[1].Name);

        var filtered = FileSorter.Apply(entries, new FileListOptions(Filter: "FILE sort"));
        Assert.Empty(filtered);
        var filtered2 = FileSorter.Apply(entries, new FileListOptions(Filter: "file 1"));
        Assert.Single(filtered2);
        Assert.Equal("file10.txt", filtered2[0].Name);
    }

    [Fact]
    public void FileSorter_GroupsFoldersFirst_EvenWhenDescending()
    {
        var a = Entry("a.txt", false, 10, 1);
        var z = Entry("z-folder", true, 0, 1);
        var sorted = FileSorter.Apply([a, z], new FileListOptions(SortDescending: true));
        Assert.True(sorted[0].IsDirectory);
        Assert.False(sorted[1].IsDirectory);
    }

    internal static FileEntry Entry(string name, bool dir, long size, int day) => new(
        @"C:\Demo\" + name, name, dir ? null : Path.GetExtension(name), dir, false, false, false, size,
        new DateTime(2026, 12, day, 10, 0, 0), new DateTime(2026, 12, 1, 10, 0, 0),
        FileClassifier.Classify(name, dir));
}

public sealed class DirectoryAndPreviewTests
{
    [Fact]
    public void DirectoryLister_SortsFoldersFirst_AndFiltersHidden()
    {
        using var ws = new TempWorkspace("lister");
        ws.Write("zeta.txt", "z");
        ws.Write("alpha.txt", "a");
        ws.Dir("Folder");
        string hidden = ws.Write("secret.txt", "hidden");
        File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden);

        var listing = DirectoryLister.List(ws.Root, new FileListOptions(ShowHidden: false));
        Assert.True(listing.Success);
        Assert.Equal(3, listing.Entries.Count);
        Assert.Equal(1, listing.HiddenCount);
        Assert.Equal("Folder", listing.Entries[0].Name);
        Assert.DoesNotContain(listing.Entries, e => e.Name == "secret.txt");

        var withHidden = DirectoryLister.List(ws.Root, new FileListOptions(ShowHidden: true));
        Assert.Equal(4, withHidden.Entries.Count);
        Assert.Contains(withHidden.Entries, e => e.Name == "secret.txt");
        File.SetAttributes(hidden, FileAttributes.Normal);
    }

    [Fact]
    public void DirectoryLister_ReturnsFriendlyError_ForMissingFolder()
    {
        using var ws = new TempWorkspace("missing");
        var listing = DirectoryLister.List(Path.Combine(ws.Root, "nope"), new FileListOptions());
        Assert.False(listing.Success);
        Assert.Empty(listing.Entries);
        Assert.NotNull(listing.Error);
        Assert.True(listing.Elapsed >= TimeSpan.Zero);
    }

    [Fact]
    public void Preview_TextMarkdownAndBinary()
    {
        using var ws = new TempWorkspace("preview");
        string txt = ws.Write("note.txt", "line1\nline2\nline3");
        string md = ws.Write("README.md", "# Heading\n\nBody");
        string bin = ws.WriteBytes("blob.bin", [0x00, 0x01, 0x02, 0x03, 0x00, 0xFF]);

        var text = PreviewService.Load(txt);
        Assert.Equal(PreviewKind.Text, text.Kind);
        Assert.Equal(FileKind.Text, text.FileKind);
        Assert.Contains("line2", text.Text);
        Assert.Equal(3, text.LineCount);
        Assert.False(text.Truncated);

        var markdown = PreviewService.Load(md);
        Assert.Equal(PreviewKind.Text, markdown.Kind);
        Assert.Equal(FileKind.Markdown, markdown.FileKind);

        var binary = PreviewService.Load(bin);
        Assert.Equal(PreviewKind.Unsupported, binary.Kind);
        Assert.NotEmpty(binary.Message);
    }

    [Fact]
    public void Preview_TruncatesLargeText()
    {
        using var ws = new TempWorkspace("truncate");
        string big = ws.Write("big.txt", new string('x', PreviewService.MaxTextBytes + 512));
        var preview = PreviewService.Load(big);
        Assert.True(preview.Truncated);
        Assert.Equal(PreviewService.MaxTextBytes, preview.Text!.Length);
    }

    [Fact]
    public void Preview_ReadsInlineImageDimensions()
    {
        using var ws = new TempWorkspace("image");
        byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        string pngPath = ws.WriteBytes("pixel.png", png);
        var preview = PreviewService.Load(pngPath);
        Assert.Equal(PreviewKind.Image, preview.Kind);
        Assert.Equal(1, preview.PixelWidth);
        Assert.Equal(1, preview.PixelHeight);
        Assert.NotNull(preview.ImageBytes);

        // Synthetic PNG header: 1280 × 760
        byte[] header = new byte[32];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(header, 0);
        header[18] = 1280 >> 8; header[19] = 1280 & 0xFF;
        header[22] = 760 >> 8; header[23] = 760 & 0xFF;
        Assert.True(ImageDimensions.TryRead(header, out int w, out int h));
        Assert.Equal(1280, w);
        Assert.Equal(760, h);
    }

    [Fact]
    public void Preview_FolderReportsChildCount()
    {
        using var ws = new TempWorkspace("folder-preview");
        ws.Dir("Project");
        ws.Write("Project/a.txt");
        ws.Write("Project/b.txt");
        var preview = PreviewService.Load(ws.PathOf("Project"));
        Assert.Equal(PreviewKind.Folder, preview.Kind);
        Assert.Equal(2, preview.ChildCount);
        Assert.Equal(FileKind.Folder, preview.FileKind);
    }

    [Fact]
    public void Preview_UnsupportedMediaIsFriendly()
    {
        using var ws = new TempWorkspace("media");
        string mp4 = ws.Write("clip.mp4", "not really a movie");
        var preview = PreviewService.Load(mp4);
        Assert.Equal(PreviewKind.Unsupported, preview.Kind);
        Assert.NotEmpty(preview.Message);
    }

    [Fact]
    public void Preview_ZipListsEntriesAndCompressionTotals()
    {
        using var ws = new TempWorkspace("zip-preview");
        string zip = ws.PathOf("bundle.zip");
        using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        {
            AddEntry(archive, "docs/", null);
            AddEntry(archive, "docs/readme.md", "# Readme\nHello zip preview");
            var entry = archive.CreateEntry("photos/cover.txt");
            using var stream = entry.Open();
            stream.Write(new byte[2000]);
        }
        const string readmeText = "# Readme\nHello zip preview";
        long readmeBytes = System.Text.Encoding.UTF8.GetByteCount(readmeText);
        long expectedTotal = readmeBytes + 2000L;

        var preview = PreviewService.Load(zip);
        Assert.Equal(PreviewKind.Archive, preview.Kind);
        Assert.Equal(FileKind.Archive, preview.FileKind);
        Assert.Equal(3, preview.ArchiveEntryCount);
        Assert.Equal(expectedTotal, preview.ArchiveTotalBytes);
        Assert.True(preview.ArchiveCompressedBytes > 0);
        Assert.NotNull(preview.ArchiveEntries);
        Assert.Equal(3, preview.ArchiveEntries!.Count);
        Assert.Contains(preview.ArchiveEntries, e => e.Name == "docs/" && e.IsDirectory);
        Assert.Contains(preview.ArchiveEntries, e => e.Name == "docs/readme.md" && !e.IsDirectory && e.UncompressedSize == readmeBytes);
        Assert.Contains("3 个条目", preview.Message);
        Assert.False(preview.ArchiveTruncated);
    }

    [Fact]
    public void Preview_CorruptZipIsError_AndOtherArchivesAreUnsupported()
    {
        using var ws = new TempWorkspace("zip-bad");
        string broken = ws.Write("broken.zip", "this is not a zip archive");
        var error = PreviewService.Load(broken);
        Assert.Equal(PreviewKind.Error, error.Kind);
        Assert.Contains("ZIP", error.Message);

        string rar = ws.Write("package.rar", "rar placeholder");
        var unsupported = PreviewService.Load(rar);
        Assert.Equal(PreviewKind.Unsupported, unsupported.Kind);
        Assert.Contains("ZIP", unsupported.Message);
    }

    [Fact]
    public void Preview_ZipEntryListIsBoundedForLargeArchives()
    {
        using var ws = new TempWorkspace("zip-many");
        string zip = ws.PathOf("many.zip");
        using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        {
            for (int i = 0; i < 40; i++) AddEntry(archive, $"file-{i:00}.txt", "entry " + i);
        }
        var preview = PreviewService.Load(zip);
        Assert.Equal(PreviewKind.Archive, preview.Kind);
        Assert.Equal(40, preview.ArchiveEntryCount);
        Assert.Equal(24, preview.ArchiveEntries!.Count);
        Assert.True(preview.ArchiveTruncated);
        Assert.Contains("40", preview.Message);
    }

    static void AddEntry(System.IO.Compression.ZipArchive archive, string name, string? content)
    {
        var entry = archive.CreateEntry(name);
        if (content is null) return;
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream);
        writer.Write(content);
    }
}
