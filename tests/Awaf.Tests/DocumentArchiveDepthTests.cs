using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class DocumentArchiveDepthTests
{
    static AwafStore NewStore(bool persist = false, string? settingsPath = null, bool restoreSession = false, bool autoLoad = false)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: persist, settingsPath: settingsPath, restoreSession: restoreSession, autoLoad: autoLoad);
    }

    static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    static byte[] BuildZipBytes(params (string Name, byte[] Data)[] entries)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data) in entries)
            {
                var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                using var stream = entry.Open();
                stream.Write(data, 0, data.Length);
            }
        }
        return memory.ToArray();
    }

    static string WriteZip(TempWorkspace ws, string relative, params (string Name, byte[] Data)[] entries)
    {
        string path = ws.PathOf(relative);
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        File.WriteAllBytes(path, BuildZipBytes(entries));
        return path;
    }

    static byte[] BuildTarBytes(bool gzip, Action<TarWriter> populate)
    {
        using var tarMemory = new MemoryStream();
        using (var writer = new TarWriter(tarMemory, TarEntryFormat.Pax, leaveOpen: true)) populate(writer);
        byte[] tar = tarMemory.ToArray();
        if (!gzip) return tar;
        using var gzMemory = new MemoryStream();
        using (var gz = new GZipStream(gzMemory, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(tar, 0, tar.Length);
        return gzMemory.ToArray();
    }

    static PaxTarEntry TarFile(string name, string content)
    {
        var entry = new PaxTarEntry(TarEntryType.RegularFile, name)
        {
            DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content)),
        };
        return entry;
    }

    static string PdfLiteral(string text) => "(" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal) + ")";

    static byte[] BuildPdf(int pages, string? infoDictBody, bool encrypted = false, string version = "1.7", bool eof = true, bool includeCatalog = true)
    {
        var sb = new StringBuilder();
        sb.Append("%PDF-").Append(version).Append('\n');
        if (infoDictBody is not null)
            sb.Append("1 0 obj\n<< ").Append(infoDictBody).Append(" >>\nendobj\n");
        if (includeCatalog)
        {
            sb.Append("2 0 obj\n<< /Type /Pages /Count ").Append(pages).Append(" /Kids [");
            for (int i = 1; i <= pages; i++) sb.Append(i == 1 ? "" : " ").Append(2 + i).Append(" 0 R");
            sb.Append("] >>\nendobj\n");
        }
        for (int i = 1; i <= pages; i++)
        {
            sb.Append(2 + i).Append(" 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>\nendobj\n");
        }
        if (encrypted) sb.Append("9 0 obj\n<< /Filter /Standard /V 1 /R 2 >>\nendobj\n");
        sb.Append("trailer\n<< /Size 99 /Root 2 0 R");
        if (infoDictBody is not null) sb.Append(" /Info 1 0 R");
        if (encrypted) sb.Append(" /Encrypt 9 0 R");
        sb.Append(" >>\n");
        if (eof) sb.Append("%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    static string BuildCoreXml(string title, string creator, string subject, string keywords, string created, string modified) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
        "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">" +
        $"<dc:title>{title}</dc:title><dc:creator>{creator}</dc:creator><dc:subject>{subject}</dc:subject><cp:keywords>{keywords}</cp:keywords>" +
        $"<dcterms:created xsi:type=\"dcterms:W3CDTF\">{created}</dcterms:created><dcterms:modified xsi:type=\"dcterms:W3CDTF\">{modified}</dcterms:modified>" +
        "</cp:coreProperties>";

    static string BuildAppXml(string application, int pages, int words) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
        "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\">" +
        $"<Application>{application}</Application><Pages>{pages}</Pages><Words>{words}</Words></Properties>";

    static string BuildDocxXml(IEnumerable<string> paragraphs)
    {
        var body = new StringBuilder();
        foreach (string text in paragraphs)
        {
            string escaped = System.Security.SecurityElement.Escape(text) ?? "";
            body.Append("<w:p><w:r><w:t xml:space=\"preserve\">").Append(escaped).Append("</w:t></w:r></w:p>");
        }
        return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
               "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" + body + "</w:body></w:document>";
    }

    static byte[] BuildDocx(params (string Name, byte[] Data)[] extra)
    {
        var entries = new List<(string, byte[])>
        {
            ("docProps/core.xml", Bytes(BuildCoreXml("Quarterly Report", "Alice", "Finance", "q1, budget", "2025-01-02T03:04:05Z", "2025-02-03T04:05:06Z"))),
            ("docProps/app.xml", Bytes(BuildAppXml("Microsoft Office Word", 4, 321))),
            ("word/document.xml", Bytes(BuildDocxXml(["First paragraph.", "Second paragraph with 中文.", "Third paragraph."]))),
        };
        entries.AddRange(extra);
        return BuildZipBytes(entries.ToArray());
    }

    static byte[] BuildXlsx(int sheets = 2, int rows = 2, int columns = 3)
    {
        var workbook = new StringBuilder();
        workbook.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");
        for (int i = 0; i < sheets; i++)
        {
            string name = i == 0 ? "Summary" : $"Sheet{i + 1}";
            workbook.Append($"<sheet name=\"{name}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
        }
        workbook.Append("</sheets></workbook>");
        var rels = new StringBuilder();
        rels.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        for (int i = 0; i < sheets; i++)
            rels.Append($"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
        rels.Append("</Relationships>");
        string shared = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><si><t>姓名</t></si><si><t>数量</t></si><si><t>Alice</t></si><si><t>Bob</t></si></sst>";
        var sheet = new StringBuilder();
        sheet.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
        for (int r = 0; r < rows; r++)
        {
            sheet.Append($"<row r=\"{r + 1}\">");
            for (int c = 0; c < columns; c++)
            {
                string cellRef = $"{(char)('A' + (c % 26))}{r + 1}";
                if (r == 0 && c == 0) sheet.Append($"<c r=\"{cellRef}\" t=\"s\"><v>0</v></c>");
                else if (r == 0 && c == 1) sheet.Append($"<c r=\"{cellRef}\" t=\"inlineStr\"><is><t>Count</t></is></c>");
                else if (r == 0 && c == 2) sheet.Append($"<c r=\"{cellRef}\" t=\"s\"><v>1</v></c>");
                else if (r == 1 && c == 0) sheet.Append($"<c r=\"{cellRef}\" t=\"s\"><v>2</v></c>");
                else if (r == 1 && c == 1) sheet.Append($"<c r=\"{cellRef}\"><v>42</v></c>");
                else if (r == 1 && c == 2) sheet.Append($"<c r=\"{cellRef}\" t=\"b\"><v>1</v></c>");
                else sheet.Append($"<c r=\"{cellRef}\"><v>{r * 10 + c}</v></c>");
            }
            sheet.Append("</row>");
        }
        sheet.Append("</sheetData></worksheet>");
        return BuildZipBytes(
            ("docProps/core.xml", Bytes(BuildCoreXml("Budget", "Bob", "Numbers", "xlsx", "2025-03-04T05:06:07Z", "2025-03-05T06:07:08Z"))),
            ("docProps/app.xml", Bytes(BuildAppXml("Microsoft Excel", 1, 0))),
            ("xl/workbook.xml", Bytes(workbook.ToString())),
            ("xl/_rels/workbook.xml.rels", Bytes(rels.ToString())),
            ("xl/sharedStrings.xml", Bytes(shared)),
            ("xl/worksheets/sheet1.xml", Bytes(sheet.ToString())));
    }

    static string SlideXml(string? title, string body)
    {
        string titleShape = title is null ? "" :
            $"<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Title\"/><p:cNvSpPr/><p:nvPr><p:ph type=\"title\"/></p:nvPr></p:nvSpPr><p:txBody><a:p><a:r><a:t>{System.Security.SecurityElement.Escape(title)}</a:t></a:r></a:p></p:txBody></p:sp>";
        string bodyShape = $"<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"Body\"/><p:cNvSpPr/><p:nvPr><p:ph type=\"body\"/></p:nvPr></p:nvSpPr><p:txBody><a:p><a:r><a:t>{System.Security.SecurityElement.Escape(body)}</a:t></a:r></a:p></p:txBody></p:sp>";
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?><p:sld xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\"><p:cSld><p:spTree>" + titleShape + bodyShape + "</p:spTree></p:cSld></p:sld>";
    }

    static byte[] BuildPptx(int slides, bool includePresentation = true)
    {
        var entries = new List<(string, byte[])>
        {
            ("docProps/core.xml", Bytes(BuildCoreXml("Deck", "Carol", "Pitch", "pptx", "2025-04-05T06:07:08Z", "2025-04-06T07:08:09Z"))),
            ("docProps/app.xml", Bytes(BuildAppXml("Microsoft PowerPoint", 0, 0))),
        };
        if (includePresentation)
        {
            var presentation = new StringBuilder();
            presentation.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?><p:presentation xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><p:sldIdLst>");
            for (int i = 1; i <= slides; i++) presentation.Append($"<p:sldId id=\"{255 + i}\" r:id=\"rId{i}\"/>");
            presentation.Append("</p:sldIdLst></p:presentation>");
            entries.Add(("ppt/presentation.xml", Bytes(presentation.ToString())));
            var rels = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
            for (int i = 1; i <= slides; i++)
                rels.Append($"<Relationship Id=\"rId{i}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide\" Target=\"slides/slide{i}.xml\"/>");
            rels.Append("</Relationships>");
            entries.Add(("ppt/_rels/presentation.xml.rels", Bytes(rels.ToString())));
            for (int i = 1; i <= slides; i++)
            {
                string? title = i == 2 ? null : $"Slide {i} Title";
                entries.Add(($"ppt/slides/slide{i}.xml", Bytes(SlideXml(title, $"Body {i}"))));
            }
        }
        return BuildZipBytes(entries.ToArray());
    }

    static bool SystemTarAvailable => OperatingSystem.IsWindows() && File.Exists(Path.Combine(Environment.SystemDirectory, "tar.exe"));

    static string? TryCreate7z(TempWorkspace ws, string relativeArchive, string sourceDir)
    {
        if (!SystemTarAvailable) return null;
        string tarPath = Path.Combine(Environment.SystemDirectory, "tar.exe");
        string archivePath = ws.PathOf(relativeArchive);
        string? parent = Path.GetDirectoryName(archivePath);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        var psi = new ProcessStartInfo
        {
            FileName = tarPath,
            WorkingDirectory = sourceDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("-cf");
        psi.ArgumentList.Add(archivePath);
        psi.ArgumentList.Add("--format=7zip");
        foreach (string item in Directory.GetFileSystemEntries(sourceDir).Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n)).Select(n => n!))
            psi.ArgumentList.Add(item);
        try
        {
            using var process = Process.Start(psi);
            if (process is null) return null;
            if (!process.WaitForExit(15000)) { try { process.Kill(entireProcessTree: true); } catch { } return null; }
            if (process.ExitCode != 0 || !File.Exists(archivePath) || new FileInfo(archivePath).Length == 0) return null;
            return archivePath;
        }
        catch
        {
            return null;
        }
    }

    // ---- A. Archive location chains / breadcrumbs ------------------------------------------------------

    [Fact]
    public void Locations_ArchiveChain_RoundTripsDepthFourAndEscapesSeparators()
    {
        using var ws = new TempWorkspace("nested-loc");
        string outer = ws.Write("资料 夹/outer! 100%.zip", "outer");
        string[] nested = ["inner!1.zip", "目录/inner 2.tar.gz", "third%zip.7z", "final!.rar"];
        string inner = "docs/子 文件夹/a!b";
        var chain = Locations.CreateArchiveChain(outer, nested, inner);
        string location = Locations.ArchiveLocation(chain);

        Assert.StartsWith("awaf://archive/", location);
        Assert.True(Locations.IsArchive(location));
        Assert.Equal(5, CountSeparators(location));
        Assert.DoesNotContain("!", location[Locations.ArchivePrefix.Length..].Split("!/", StringSplitOptions.None)[0]);

        Assert.True(Locations.TryParseArchiveChain(location, out ArchiveLocationChain parsed));
        Assert.Equal(PathUtil.NormalizeOrThrow(outer), parsed.OuterArchivePath);
        Assert.Equal(nested, parsed.NestedArchivePaths);
        Assert.Equal(inner, parsed.InnerDirectory);
        Assert.Equal(4, parsed.NestedDepth);
        Assert.True(parsed.IsNested);

        // Legacy single-level API keeps its exact shape and output.
        string legacy = Locations.ArchiveLocation(outer, "docs");
        Assert.True(Locations.TryParseArchiveLocation(legacy, out string oldArchive, out string oldInner));
        Assert.Equal(PathUtil.NormalizeOrThrow(outer), oldArchive);
        Assert.Equal("docs", oldInner);
        Assert.Equal(legacy, Locations.ArchiveLocation(new ArchiveLocationChain(PathUtil.NormalizeOrThrow(outer), [], "docs")));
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

    [Fact]
    public void Locations_ArchiveChain_RejectsMalformedDepthAndTraversal()
    {
        using var ws = new TempWorkspace("nested-loc-bad");
        string outer = PathUtil.NormalizeOrThrow(ws.Write("a.zip", "zip"));
        string encOuter = Uri.EscapeDataString(outer).Replace("!", "%21", StringComparison.Ordinal);
        string prefix = "awaf://archive/" + encOuter + "!/";

        Assert.False(Locations.TryParseArchiveChain("awaf://archive/" + encOuter, out _));
        Assert.False(Locations.TryParseArchiveChain(prefix + "!/", out _));
        Assert.False(Locations.TryParseArchiveChain(prefix + "%2e%2e/inner.zip!/", out _));
        Assert.False(Locations.TryParseArchiveChain(prefix + "../inner.zip!/", out _));
        Assert.False(Locations.TryParseArchiveChain(prefix + "a%5Cb.zip!/", out _));
        Assert.False(Locations.TryParseArchiveChain(prefix + "C%3A%5Cinner.zip!/", out _));
        Assert.False(Locations.TryParseArchiveChain(prefix + "inner.zip!/%2e%2e", out _));
        Assert.False(Locations.TryParseArchiveChain(prefix + "inner.zip!/a%2Fb", out _));
        Assert.False(Locations.TryParseArchiveChain(prefix + "inner.zip!/%ZZ", out _));

        // Too many chain links beyond the parser's hard cap.
        var links = Enumerable.Repeat("inner.zip", Locations.MaxArchiveChainLinks + 1).ToArray();
        string tooDeep = Locations.ArchiveLocation(Locations.CreateArchiveChain(outer, links, ""));
        Assert.False(Locations.TryParseArchiveChain(tooDeep, out _));

        // Missing outer archive path / relative path stays rejected.
        Assert.False(Locations.TryParseArchiveChain("awaf://archive/relative.zip!/inner.zip!/", out _));
        Assert.False(Locations.TryParseArchiveChain("awaf://archive/C%3A%5Cx.zip!/inner.zip!/../evil", out _));
    }

    [Fact]
    public void PathUtil_NestedChain_DisplayCrumbsAndParentWalkBackToRealFolder()
    {
        using var ws = new TempWorkspace("nested-path");
        string data = ws.Dir("data");
        string outer = ws.Write("data/outer.zip", "outer");
        var chain = Locations.CreateArchiveChain(outer, ["pack/inner.zip"], "docs/sub");
        string location = Locations.ArchiveLocation(chain);

        Assert.Equal("outer.zip › pack › inner.zip › docs › sub", PathUtil.GetDisplayName(location));
        Assert.True(Locations.TryParseArchiveChain(PathUtil.GetParent(location), out ArchiveLocationChain parent1));
        Assert.Equal(["pack/inner.zip"], parent1.NestedArchivePaths);
        Assert.Equal("docs", parent1.InnerDirectory);
        Assert.True(Locations.TryParseArchiveChain(PathUtil.GetParent(PathUtil.GetParent(location)), out ArchiveLocationChain parent2));
        Assert.Equal("", parent2.InnerDirectory);
        Assert.Equal(Locations.ArchiveLocation(chain with { InnerDirectory = "" }), PathUtil.GetParent(PathUtil.GetParent(location)));

        // Up from the nested archive root returns to the containing folder inside the outer archive.
        string nestedRoot = Locations.ArchiveLocation(chain with { InnerDirectory = "" });
        string outerFolder = PathUtil.GetParent(nestedRoot);
        Assert.True(Locations.TryParseArchiveChain(outerFolder, out ArchiveLocationChain parent3));
        Assert.Empty(parent3.NestedArchivePaths);
        Assert.Equal("pack", parent3.InnerDirectory);
        Assert.Equal(PathUtil.NormalizeOrThrow(data), PathUtil.GetParent(PathUtil.GetParent(outerFolder)));

        var crumbs = PathUtil.SplitSegments(location);
        Assert.Contains(crumbs, c => c.Label == "outer.zip" && c.Path == Locations.ArchiveLocation(outer));
        Assert.Contains(crumbs, c => c.Label == "pack" && c.Path == Locations.ArchiveLocation(outer, "pack"));
        Assert.Contains(crumbs, c => c.Label == "inner.zip" && c.Path == nestedRoot);
        Assert.Contains(crumbs, c => c.Label == "docs");
        Assert.Contains(crumbs, c => c.Label == "sub" && c.Path == location);
        Assert.DoesNotContain(crumbs, c => c.Path.Contains("awaf://archive/awaf:", StringComparison.OrdinalIgnoreCase));
    }

    // ---- A. Nested cache & nested browsing -------------------------------------------------------------

    static string BuildDeepNestedZip(TempWorkspace ws, string relative, int nestedLevels)
    {
        byte[] current = BuildZipBytes(("deep.txt", Bytes("deep payload")), ("docs/leaf.md", Bytes("# leaf")));
        for (int i = nestedLevels; i >= 1; i--)
            current = BuildZipBytes(($"level{i}.zip", current));
        string path = ws.PathOf(relative);
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        File.WriteAllBytes(path, current);
        return path;
    }

    [Fact]
    public void ArchiveNestedCache_ResolvesAndCachesNestedArchiveThenEvictsAndDisposes()
    {
        using var ws = new TempWorkspace("nested-cache");
        byte[] inner1 = BuildZipBytes(("note.txt", Bytes("inner one")));
        byte[] inner2 = BuildZipBytes(("other.txt", Bytes("inner two")));
        string outer1 = WriteZip(ws, "data/one.zip", ("docs/inner.zip", inner1));
        string outer2 = WriteZip(ws, "data/two.zip", ("inner.zip", inner2));
        string cacheDir = ws.PathOf("cache");
        using (var cache = new ArchiveNestedCache(cacheDir, maxEntries: 1, maxTotalBytes: 1024 * 1024))
        {
            var first = cache.Resolve(outer1, ["docs/inner.zip"]);
            Assert.True(first.Succeeded, first.Error);
            Assert.True(File.Exists(first.ArchivePath));
            Assert.StartsWith(Path.GetFullPath(cacheDir), Path.GetFullPath(first.ArchivePath));
            Assert.Equal(".zip", Path.GetExtension(first.ArchivePath));
            Assert.NotEqual(outer1, first.ArchivePath);
            Assert.Equal("inner one", ReadZipEntryText(first.ArchivePath));

            var hit = cache.Resolve(outer1, ["docs/inner.zip"]);
            Assert.True(hit.Succeeded);
            Assert.True(hit.Cached);
            Assert.Equal(first.ArchivePath, hit.ArchivePath);
            Assert.Equal(1, cache.Hits);

            var second = cache.Resolve(outer2, ["inner.zip"]);
            Assert.True(second.Succeeded, second.Error);
            Assert.NotEqual(first.ArchivePath, second.ArchivePath);
            Assert.Equal(1, cache.Count);
            Assert.True(cache.Evictions >= 1);
            Assert.False(File.Exists(first.ArchivePath));
            Assert.True(File.Exists(second.ArchivePath));
            Assert.Empty(Directory.GetFiles(cacheDir, "*.part"));
            Assert.Empty(Directory.GetFiles(cacheDir, ".awaf-*"));

            // Outer archive change invalidates the cached nested copy.
            File.SetLastWriteTimeUtc(outer2, DateTime.UtcNow.AddMinutes(3));
            var refreshed = cache.Resolve(outer2, ["inner.zip"]);
            Assert.True(refreshed.Succeeded, refreshed.Error);
            Assert.False(refreshed.Cached);
            Assert.NotEqual(second.ArchivePath, refreshed.ArchivePath);
        }
        Assert.False(Directory.Exists(cacheDir));
    }

    static string ReadZipEntryText(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        using var stream = archive.Entries.Single().Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    [Fact]
    public void ArchiveNestedCache_RejectsTooDeepMissingCorruptAndUnsafeBeforeExtraction()
    {
        using var ws = new TempWorkspace("nested-cache-errors");
        string outer = WriteZip(ws, "outer.zip", ("inner.zip", BuildZipBytes(("a.txt", Bytes("a")))));
        string cacheDir = ws.PathOf("cache-errors");
        using var cache = new ArchiveNestedCache(cacheDir, maxEntries: 4, maxTotalBytes: 1024 * 1024);

        var tooDeep = cache.Resolve(outer, Enumerable.Repeat("inner.zip", ArchiveNestedCache.MaxArchiveDepth + 1).ToArray());
        Assert.False(tooDeep.Succeeded);
        Assert.Contains("层级过深", tooDeep.Error);

        var missing = cache.Resolve(outer, ["nope.zip"]);
        Assert.False(missing.Succeeded);
        Assert.Contains("嵌套归档", missing.Error);
        Assert.Contains("找不到", missing.Error);

        var unsafeLink = cache.Resolve(outer, ["../evil.zip"]);
        Assert.False(unsafeLink.Succeeded);
        Assert.Contains("无效", unsafeLink.Error);

        var notArchive = cache.Resolve(outer, ["a.txt"]);
        Assert.False(notArchive.Succeeded);
        Assert.Contains("不是支持的归档格式", notArchive.Error);

        var missingOuter = cache.Resolve(ws.PathOf("missing.zip"), ["inner.zip"]);
        Assert.False(missingOuter.Succeeded);
        Assert.Contains("找不到", missingOuter.Error);

        // Single-level (no nested paths) resolves straight to the real outer archive without extracting.
        var single = cache.Resolve(outer, []);
        Assert.True(single.Succeeded);
        Assert.Equal(PathUtil.NormalizeOrThrow(outer), single.ArchivePath);
        Assert.Equal(0, cache.Count);

        // Corrupt inner archive can be extracted but listing reports a friendly corrupt error.
        string corruptOuter = WriteZip(ws, "corrupt-outer.zip", ("inner.zip", Bytes("not a zip at all")));
        var listed = ArchiveBrowserService.ListDirectoryWithCache(
            Locations.CreateArchiveChain(corruptOuter, ["inner.zip"], ""),
            null,
            cache);
        Assert.False(listed.Succeeded);
        Assert.Contains("ZIP", listed.Error);
        Assert.Contains("损坏", listed.Error);
        Assert.Single(listed.NestedArchivePaths);
        Assert.Empty(Directory.GetFiles(cacheDir, "*.part"));

        // Hostile path is rejected by the public list API without creating cache entries.
        var invalidChain = new ArchiveLocationChain(PathUtil.NormalizeOrThrow(outer), ["../inner.zip"], "");
        var invalid = ArchiveBrowserService.ListDirectoryWithCache(invalidChain, null, cache);
        Assert.False(invalid.Succeeded);
        Assert.Contains("无效", invalid.Error);
    }

    [Fact]
    public void ArchiveBrowser_NestedZip_TarAndDepthFour_ListDirectoriesAndVirtualEntryPaths()
    {
        using var ws = new TempWorkspace("nested-list");
        byte[] innerZip = BuildZipBytes(
            ("docs/", []),
            ("docs/readme.md", Bytes("# nested readme")),
            ("docs/sub/deep.txt", Bytes("deep text")),
            ("root.txt", Bytes("root text")));
        byte[] tarball = BuildTarBytes(false, writer =>
        {
            writer.WriteEntry(TarFile("tar-doc.txt", "tar in zip"));
            writer.WriteEntry(TarFile("nested/inside.txt", "nested tar dir"));
        });
        byte[] targz = BuildTarBytes(true, writer => writer.WriteEntry(TarFile("gz-doc.txt", "tar.gz in zip")));
        string outer = WriteZip(ws, "data/outer.zip",
            ("inner.zip", innerZip),
            ("pack/archive.tar", tarball),
            ("pack/archive.tar.gz", targz),
            ("readme.txt", Bytes("outer readme")));
        string cacheDir = ws.PathOf("cache-nested");
        using var cache = new ArchiveNestedCache(cacheDir, maxEntries: 8, maxTotalBytes: 8 * 1024 * 1024);

        var root = ArchiveBrowserService.ListDirectoryWithCache(Locations.CreateArchiveChain(outer, null, ""), null, cache);
        Assert.True(root.Succeeded, root.Error);
        Assert.Equal(["pack", "inner.zip", "readme.txt"], root.Entries.Select(e => e.Name));
        var innerRow = root.Entries.Single(e => e.Name == "inner.zip");
        Assert.Equal(Locations.ArchiveLocation(outer, "inner.zip"), innerRow.Path);
        Assert.Equal(FileKind.Archive, innerRow.Kind);

        // Nested zip root and directory.
        var nestedRootChain = Locations.CreateArchiveChain(outer, ["inner.zip"], "");
        var nestedRoot = ArchiveBrowserService.ListDirectoryWithCache(nestedRootChain, null, cache);
        Assert.True(nestedRoot.Succeeded, nestedRoot.Error);
        Assert.True(nestedRoot.IsNested);
        Assert.Equal("ZIP", nestedRoot.FormatLabel);
        Assert.Equal("outer.zip › inner.zip", nestedRoot.ArchiveChainLabel);
        Assert.Equal(["docs", "root.txt"], nestedRoot.Entries.Select(e => e.Name));
        Assert.Equal(Locations.ArchiveLocation(nestedRootChain), nestedRoot.Location);
        Assert.NotEqual(PathUtil.NormalizeOrThrow(outer), nestedRoot.ResolvedArchivePath);
        Assert.True(File.Exists(nestedRoot.ResolvedArchivePath));

        var nestedDocs = ArchiveBrowserService.ListDirectoryWithCache(Locations.CreateArchiveChain(outer, ["inner.zip"], "docs"), null, cache);
        Assert.True(nestedDocs.Succeeded, nestedDocs.Error);
        Assert.Equal(["sub", "readme.md"], nestedDocs.Entries.Select(e => e.Name));
        var readme = nestedDocs.Entries.Single(e => e.Name == "readme.md");
        Assert.True(Locations.TryParseArchiveChain(readme.Path, out ArchiveLocationChain entryChain));
        Assert.Equal(["inner.zip"], entryChain.NestedArchivePaths);
        Assert.Equal("docs/readme.md", entryChain.InnerDirectory);
        Assert.True(ArchiveBrowserService.TryGetEntry(readme.Path, out string outerPath, out string entryPath));
        Assert.Equal(PathUtil.NormalizeOrThrow(outer), outerPath);
        Assert.Equal("docs/readme.md", entryPath);

        // Tar and tar.gz archives inside a zip are browsable via the same chain.
        var tarListing = ArchiveBrowserService.ListDirectoryWithCache(Locations.CreateArchiveChain(outer, ["pack/archive.tar"], ""), null, cache);
        Assert.True(tarListing.Succeeded, tarListing.Error);
        Assert.Equal("TAR", tarListing.FormatLabel);
        Assert.Contains(tarListing.Entries, e => e.Name == "tar-doc.txt" && e.Size == Encoding.UTF8.GetByteCount("tar in zip"));
        var tarDir = ArchiveBrowserService.ListDirectoryWithCache(Locations.CreateArchiveChain(outer, ["pack/archive.tar"], "nested"), null, cache);
        Assert.True(tarDir.Succeeded, tarDir.Error);
        Assert.Equal(["inside.txt"], tarDir.Entries.Select(e => e.Name));

        var tarGzListing = ArchiveBrowserService.ListDirectoryWithCache(Locations.CreateArchiveChain(outer, ["pack/archive.tar.gz"], ""), null, cache);
        Assert.True(tarGzListing.Succeeded, tarGzListing.Error);
        Assert.Equal("TAR.GZ", tarGzListing.FormatLabel);
        Assert.Equal(["gz-doc.txt"], tarGzListing.Entries.Select(e => e.Name));

        // Depth four nested archive chain lists and navigates its inner directory.
        string deep = BuildDeepNestedZip(ws, "data/deep.zip", 4);
        string[] deepLinks = ["level1.zip", "level2.zip", "level3.zip", "level4.zip"];
        var deepRoot = ArchiveBrowserService.ListDirectoryWithCache(Locations.CreateArchiveChain(deep, deepLinks, ""), null, cache);
        Assert.True(deepRoot.Succeeded, deepRoot.Error);
        Assert.Equal(4, deepRoot.NestedArchivePaths.Count);
        Assert.Equal(["docs", "deep.txt"], deepRoot.Entries.Select(e => e.Name));
        Assert.Equal("deep.zip › level1.zip › level2.zip › level3.zip › level4.zip", deepRoot.ArchiveChainLabel);
        var deepDocs = ArchiveBrowserService.ListDirectoryWithCache(Locations.CreateArchiveChain(deep, deepLinks, "docs"), null, cache);
        Assert.True(deepDocs.Succeeded, deepDocs.Error);
        Assert.Equal(["leaf.md"], deepDocs.Entries.Select(e => e.Name));
    }

    [Fact]
    public void ArchiveBrowser_NestedDepthNineFailsFriendlyAndUnsafeEntriesAreSkipped()
    {
        using var ws = new TempWorkspace("nested-depth");
        string deep = BuildDeepNestedZip(ws, "nine.zip", 9);
        string[] links = Enumerable.Range(1, 9).Select(i => $"level{i}.zip").ToArray();
        using var cache = new ArchiveNestedCache(Path.Combine(ws.Root, "cache-limit"), maxEntries: 4, maxTotalBytes: 16 * 1024 * 1024);
        var tooDeep = ArchiveBrowserService.ListDirectoryWithCache(Locations.CreateArchiveChain(deep, links, ""), null, cache);
        Assert.False(tooDeep.Succeeded);
        Assert.Contains("层级过深", tooDeep.Error);

        // Unsafe and special entries in a nested archive are skipped, never exposed as rows.
        byte[] hostileTar = BuildTarBytes(false, writer =>
        {
            writer.WriteEntry(TarFile("../evil.txt", "evil"));
            writer.WriteEntry(TarFile("/rooted.txt", "rooted"));
            writer.WriteEntry(TarFile("good.txt", "good"));
            writer.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "link.txt") { LinkName = "good.txt" });
        });
        string outer = WriteZip(ws, "hostile.zip", ("inner.tar", hostileTar));
        var listing = ArchiveBrowserService.ListDirectoryWithCache(Locations.CreateArchiveChain(outer, ["inner.tar"], ""), null, cache);
        Assert.True(listing.Succeeded, listing.Error);
        Assert.Equal(["good.txt"], listing.Entries.Select(e => e.Name));
        Assert.Equal(3, listing.SkippedEntries);
    }

    [Fact]
    public async Task Store_NestedArchive_NavigationUpBackForwardBreadcrumbsExitAndTabs()
    {
        using var ws = new TempWorkspace("nested-store-nav");
        string data = ws.Dir("data");
        ws.Write("data/real.txt", "real");
        byte[] inner = BuildZipBytes(
            ("docs/readme.md", Bytes("# nested")),
            ("docs/sub/deep.txt", Bytes("deep")),
            ("root.txt", Bytes("root")));
        string outer = WriteZip(ws, "data/outer.zip", ("inner.zip", inner), ("edge.txt", Bytes("edge")));
        string outerHash = Sha256(outer);
        using var store = NewStore();
        await store.NavigateAsync(data);
        await WaitListingAsync(store);

        Assert.True(await store.OpenArchiveAsync(outer));
        await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });
        var innerRow = store.Listing.Peek().Entries.Single(e => e.Name == "inner.zip");
        Assert.True(store.CanBrowseArchive(innerRow));

        await store.OpenEntryAsync(innerRow);
        await WaitListingAsync(store, () => store.IsNestedArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.ActiveArchiveChain?.NestedDepth == 1);
        Assert.Equal("outer.zip › inner.zip", store.ActiveTabModel.Title);
        Assert.Equal("archive", store.ActiveTabModel.IconKey);
        Assert.Empty(store.CurrentFolder);
        Assert.Equal(["docs", "root.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        Assert.NotNull(store.ActiveArchiveChain);
        Assert.Equal(["inner.zip"], store.ActiveArchiveChain!.NestedArchivePaths);
        Assert.Equal("", store.ActiveArchiveChain.InnerDirectory);

        var docs = store.Listing.Peek().Entries.Single(e => e.Name == "docs");
        await store.OpenEntryAsync(docs);
        await WaitListingAsync(store, () => store.ActiveArchiveChain?.InnerDirectory == "docs" && store.ArchiveListing.Peek() is { Loading: false });
        Assert.Equal("outer.zip › inner.zip › docs", store.ActiveTabModel.Title);
        Assert.Equal(["sub", "readme.md"], store.Listing.Peek().Entries.Select(e => e.Name));

        var crumbs = PathUtil.SplitSegments(store.ActiveTabModel.Location);
        Assert.Contains(crumbs, c => c.Label == "outer.zip" && c.Path == Locations.ArchiveLocation(outer));
        Assert.Contains(crumbs, c => c.Label == "inner.zip" && c.Path == Locations.ArchiveLocation(Locations.CreateArchiveChain(outer, ["inner.zip"], "")));
        Assert.Contains(crumbs, c => c.Label == "docs" && c.Path == Locations.ArchiveLocation(Locations.CreateArchiveChain(outer, ["inner.zip"], "docs")));

        await store.NavigateUpAsync();
        await WaitListingAsync(store, () => store.IsNestedArchiveView && store.ActiveArchiveChain is { InnerDirectory: "" });
        await store.NavigateUpAsync();
        await WaitListingAsync(store, () => store.IsArchiveView && !store.IsNestedArchiveView && store.ArchiveListing.Peek() is { Loading: false });
        Assert.Equal(Locations.ArchiveLocation(outer), store.ActiveTabModel.Location);
        await store.NavigateUpAsync();
        await WaitListingAsync(store, () => !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data));

        // Back/Forward walks nested archive directories and real folders.
        await store.GoBackAsync();
        await WaitListingAsync(store, () => store.IsArchiveView && !store.IsNestedArchiveView);
        await store.GoBackAsync();
        await WaitListingAsync(store, () => store.IsNestedArchiveView && store.ActiveArchiveChain is { InnerDirectory: "" });
        await store.GoBackAsync();
        await WaitListingAsync(store, () => store.ActiveArchiveChain is { InnerDirectory: "docs" });
        await store.GoForwardAsync();
        await WaitListingAsync(store, () => store.ActiveArchiveChain is { InnerDirectory: "" });

        // New tab opens the same nested location; ExitArchive returns to the real parent selecting outer.zip.
        Assert.True(await store.OpenArchiveChainAsync(Locations.CreateArchiveChain(outer, ["inner.zip"], "")));
        await WaitListingAsync(store, () => store.IsNestedArchiveView && store.ArchiveListing.Peek() is { Loading: false });
        await store.NewTabAsync(Locations.ArchiveLocation(Locations.CreateArchiveChain(outer, ["inner.zip"], "")));
        await TempWorkspace.WaitAsync(() => store.Tabs.Count == 2);
        await store.SwitchTabAsync(0);
        await WaitListingAsync(store, () => store.IsNestedArchiveView && store.ActiveArchiveChain?.NestedDepth == 1);
        await store.ExitArchiveAsync();
        await WaitListingAsync(store, () => !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data));
        Assert.Contains(store.SelectedEntries(), e => e.Path.Equals(outer, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(outerHash, Sha256(outer));
    }

    [Fact]
    public async Task Store_NestedArchive_PreviewQuickLookAndOpenUseBoundedTempCaches()
    {
        using var ws = new TempWorkspace("nested-store-preview");
        string data = ws.Dir("data");
        byte[] inner = BuildZipBytes(
            ("notes.txt", Bytes("nested alpha text")),
            ("docs/readme.md", Bytes("# Nested Heading\n\nbody")));
        string outer = WriteZip(ws, "data/outer.zip", ("docs/inner.zip", inner), ("top.txt", Bytes("top")));
        string outerHash = Sha256(outer);
        using var store = NewStore();
        await store.NavigateAsync(data);
        await WaitListingAsync(store);
        Assert.True(await store.OpenArchiveChainAsync(Locations.CreateArchiveChain(outer, ["docs/inner.zip"], "docs")));
        await WaitListingAsync(store, () => store.IsNestedArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.Listing.Peek().Entries.Count == 1);
        Assert.Equal(["readme.md"], store.Listing.Peek().Entries.Select(e => e.Name));

        var readme = store.Listing.Peek().Entries.Single();
        Assert.True(store.SelectPath(readme.Path));
        await TempWorkspace.WaitAsync(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Text });
        var preview = store.Preview.Peek().Data!;
        Assert.Equal(readme.Path, preview.Path);
        Assert.Equal("readme.md", preview.Name);
        Assert.Contains("Nested Heading", preview.Text);

        var cachedEntry = store.ArchiveCache.TrackedFiles.Single(p => p.EndsWith(".md", StringComparison.OrdinalIgnoreCase));
        Assert.StartsWith(store.ArchiveCache.DirectoryPath, cachedEntry);
        Assert.Contains("Nested Heading", File.ReadAllText(cachedEntry));
        Assert.Contains(store.ArchiveListing.Peek()!.ResolvedArchivePath, store.NestedArchiveCache.TrackedFiles);
        Assert.NotEqual(outer, cachedEntry);

        store.OpenQuickLook();
        await TempWorkspace.WaitAsync(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data is { Kind: PreviewKind.Text });
        Assert.Equal(readme.Path, store.QuickLook.Peek().Data!.Path);
        store.CloseQuickLook();

        string? prepared = await store.PrepareArchiveEntryForOpenAsync(readme.Path);
        Assert.NotNull(prepared);
        Assert.StartsWith(store.ArchiveCache.DirectoryPath, prepared);
        string? nestedNote = await store.PrepareArchiveEntryForOpenAsync(Locations.ArchiveLocation(Locations.CreateArchiveChain(outer, ["docs/inner.zip"], "notes.txt")));
        Assert.NotNull(nestedNote);
        Assert.Equal("nested alpha text", File.ReadAllText(nestedNote));

        string? launched = null;
        store.ArchiveShellOpenHook = temp => { launched = temp; return Task.CompletedTask; };
        await store.OpenEntryAsync(store.Listing.Peek().Entries.Single(e => e.Name == "readme.md"));
        Assert.NotNull(launched);
        Assert.StartsWith(store.ArchiveCache.DirectoryPath, launched!);
        Assert.DoesNotContain(launched!, outer);
        Assert.Equal(outerHash, Sha256(outer));
    }

    [Fact]
    public async Task Store_NestedArchive_SessionRestoreMissingAndCorruptNestedAreFriendly()
    {
        using var ws = new TempWorkspace("nested-store-session");
        string data = ws.Dir("data");
        byte[] inner = BuildZipBytes(("docs/readme.md", Bytes("# hi")), ("docs/note.txt", Bytes("note")));
        string outer = WriteZip(ws, "data/outer.zip", ("inner.zip", inner));
        string settings = ws.PathOf("profile/settings.json");
        using (var store = NewStore(persist: true, settingsPath: settings))
        {
            await store.NavigateAsync(data);
            await WaitListingAsync(store);
            Assert.True(await store.OpenArchiveChainAsync(Locations.CreateArchiveChain(outer, ["inner.zip"], "docs")));
            await WaitListingAsync(store, () => store.ArchiveListing.Peek() is { Loading: false, Succeeded: true });
            store.Persist();
        }
        using (var restored = NewStore(persist: true, settingsPath: settings, restoreSession: true, autoLoad: true))
        {
            Assert.Single(restored.Tabs);
            Assert.True(Locations.TryParseArchiveChain(restored.ActiveTabModel.Location, out ArchiveLocationChain chain));
            Assert.Equal(["inner.zip"], chain.NestedArchivePaths);
            Assert.Equal("docs", chain.InnerDirectory);
            restored.Start();
            await WaitListingAsync(restored, () => restored.IsArchiveView && restored.ArchiveListing.Peek() is { Loading: false } && restored.Listing.Peek().Entries.Count == 2);
            Assert.Equal("outer.zip › inner.zip › docs", restored.ActiveTabModel.Title);
            Assert.Equal(["note.txt", "readme.md"], restored.Listing.Peek().Entries.Select(e => e.Name));
        }

        // Missing nested entry: restored tab stays in archive view and shows the outer chain friendly error.
        string missingSettings = ws.PathOf("profile/missing-nested.json");
        var prefs = new AwafSettings { Tabs = [new SavedTab(Locations.ArchiveLocation(Locations.CreateArchiveChain(outer, ["gone.zip"], "docs")))] };
        Assert.True(SettingsStore.Save(prefs, missingSettings));
        using (var restored = NewStore(persist: true, settingsPath: missingSettings, restoreSession: true, autoLoad: true))
        {
            Assert.Single(restored.Tabs);
            restored.Start();
            await WaitListingAsync(restored);
            Assert.True(restored.IsNestedArchiveView);
            Assert.False(restored.Listing.Peek().Success);
            Assert.Contains("嵌套归档", restored.ArchiveListing.Peek()!.Error);
            Assert.Contains("找不到", restored.ArchiveListing.Peek()!.Error);
        }

        // Corrupt nested archive bytes: listed error mentions ZIP corruption and keeps exit possible.
        string corrupt = WriteZip(ws, "data/corrupt-inner.zip", ("inner.zip", Bytes("this is not a zip stream")));
        string corruptSettings = ws.PathOf("profile/corrupt-nested.json");
        var corruptPrefs = new AwafSettings { Tabs = [new SavedTab(Locations.ArchiveLocation(Locations.CreateArchiveChain(corrupt, ["inner.zip"], "")))] };
        Assert.True(SettingsStore.Save(corruptPrefs, corruptSettings));
        using (var restored = NewStore(persist: true, settingsPath: corruptSettings, restoreSession: true, autoLoad: true))
        {
            restored.Start();
            await WaitListingAsync(restored);
            Assert.False(restored.Listing.Peek().Success);
            Assert.Contains("ZIP", restored.ArchiveListing.Peek()!.Error);
            await restored.ExitArchiveAsync();
            await WaitListingAsync(restored, () => !restored.IsArchiveView && restored.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data));
        }

        // Missing outer archive still drops the tab gracefully back to Home.
        string missingOuterSettings = ws.PathOf("profile/missing-outer.json");
        var missingOuterPrefs = new AwafSettings { Tabs = [new SavedTab(Locations.ArchiveLocation(Locations.CreateArchiveChain(ws.PathOf("data/no.zip"), ["inner.zip"], "")))] };
        Assert.True(SettingsStore.Save(missingOuterPrefs, missingOuterSettings));
        using (var restored = NewStore(persist: true, settingsPath: missingOuterSettings, restoreSession: true))
        {
            Assert.Single(restored.Tabs);
            Assert.True(restored.IsHome);
            Assert.False(restored.IsArchiveView);
        }
    }

    [Fact]
    public async Task Store_NestedArchive_WholeExtractGuardReadOnlyGuardsAndDisposalCleanup()
    {
        using var ws = new TempWorkspace("nested-store-guards");
        string data = ws.Dir("data");
        string source = ws.Write("data/source.txt", "source");
        byte[] inner = BuildZipBytes(("inner.txt", Bytes("inner content")), ("nested2.zip", Bytes("not zip")));
        string outer = WriteZip(ws, "data/outer.zip", ("inner.zip", inner), ("docs/readme.md", Bytes("# doc")));
        string beforeHash = Sha256(outer);
        DateTime beforeWrite = File.GetLastWriteTimeUtc(outer);
        string nestedDir;
        using (var store = NewStore())
        {
            await store.NavigateAsync(data);
            await WaitListingAsync(store);
            store.SelectPath(source);
            store.CopySelection(false);
            Assert.True(await store.OpenArchiveChainAsync(Locations.CreateArchiveChain(outer, ["inner.zip"], "")));
            await WaitListingAsync(store, () => store.IsNestedArchiveView && store.ArchiveListing.Peek() is { Loading: false });
            nestedDir = store.NestedArchiveCache.DirectoryPath;
            Assert.True(Directory.Exists(nestedDir));
            Assert.NotEmpty(store.NestedArchiveCache.TrackedFiles);

            // Nested whole-archive extraction is blocked with a friendly limitation and writes nothing.
            var extract = await store.ExtractBrowsedArchiveToSubfolderAsync();
            Assert.False(extract.Succeeded);
            Assert.Contains("嵌套归档不支持整包解压", extract.Message);
            Assert.Contains("嵌套归档不支持整包解压", store.Notice.Peek()!.Text);
            Assert.False(Directory.Exists(ws.PathOf("data/outer")));
            Assert.False(Directory.Exists(ws.PathOf("data/outer (2)")));

            // Read-only guards stay active in nested views.
            store.PromptNewFolder();
            Assert.Null(store.Dialog.Peek());
            Assert.Contains("只读", store.Notice.Peek()!.Text);
            store.PromptNewFile();
            Assert.Null(store.Dialog.Peek());
            store.SelectPath(store.Listing.Peek().Entries.Single(e => e.Name == "inner.txt").Path);
            store.PromptRename();
            Assert.Null(store.Dialog.Peek());
            store.CopySelection(false);
            Assert.Contains("只读", store.Notice.Peek()!.Text);
            store.DeleteSelection(false);
            Assert.Null(store.Dialog.Peek());
            var virtualEntry = store.Listing.Peek().Entries.Single(e => e.Name == "nested2.zip");
            Assert.False((await store.ExtractArchiveHereAsync(virtualEntry)).Succeeded);
            Assert.False((await store.ExtractArchiveToSubfolderAsync(virtualEntry)).Succeeded);
            Assert.True(Locations.IsArchive(store.Listing.Peek().Path));
            Assert.All(store.Listing.Peek().Entries, e => Assert.True(Locations.IsArchive(e.Path)));
            Assert.Equal(beforeHash, Sha256(outer));
            Assert.Equal(beforeWrite, File.GetLastWriteTimeUtc(outer));

            // Opening a nested archive again resolves through the bounded nested cache.
            Assert.True(await store.OpenArchiveChainAsync(Locations.CreateArchiveChain(outer, ["inner.zip"], "")));
            await WaitListingAsync(store, () => store.ActiveArchiveChain is { InnerDirectory: "" } && store.ArchiveListing.Peek() is { Loading: false });
            store.CloseContextMenu();
        }
        Assert.False(Directory.Exists(nestedDir));
        Assert.Equal(beforeHash, Sha256(outer));
    }

    [Fact]
    public async Task Store_NestedArchive_OpenNestedEntryInNewTabAndPreviewArchiveSummary()
    {
        using var ws = new TempWorkspace("nested-store-open");
        byte[] deepZip = BuildZipBytes(("deep.txt", Bytes("deep")));
        byte[] inner = BuildZipBytes(("sub/deeper.zip", deepZip), ("inner.txt", Bytes("inner")));
        string outer = WriteZip(ws, "data/outer.zip", ("inner.zip", inner));
        using var store = NewStore();
        await store.NavigateAsync(ws.Dir("data"));
        await WaitListingAsync(store);
        Assert.True(await store.OpenArchiveAsync(outer));
        await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });

        var innerRow = store.Listing.Peek().Entries.Single(e => e.Name == "inner.zip");
        store.SelectPath(innerRow.Path);
        await TempWorkspace.WaitAsync(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Archive });
        Assert.Equal(innerRow.Path, store.Preview.Peek().Data!.Path);
        Assert.True(store.Preview.Peek().Data!.ArchiveEntryCount >= 2);

        await store.OpenEntryInNewTabAsync(innerRow);
        await TempWorkspace.WaitAsync(() => store.Tabs.Count == 2);
        await WaitListingAsync(store, () => store.IsNestedArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.Listing.Peek().Entries.Any(e => e.Name == "sub"));

        var sub = store.Listing.Peek().Entries.Single(e => e.Name == "sub");
        await store.OpenEntryAsync(sub);
        await WaitListingAsync(store, () => store.ActiveArchiveChain is { NestedDepth: 1, InnerDirectory: "sub" });
        var deeper = store.Listing.Peek().Entries.Single(e => e.Name == "deeper.zip");
        await store.OpenEntryAsync(deeper);
        await WaitListingAsync(store, () => store.ActiveArchiveChain is { NestedDepth: 2, InnerDirectory: "" } && store.ArchiveListing.Peek() is { Loading: false });
        Assert.Equal(["deep.txt"], store.Listing.Peek().Entries.Select(e => e.Name));

        string select = store.Listing.Peek().Entries[0].Path;
        store.SelectPath(select);
        await TempWorkspace.WaitAsync(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Text });
        Assert.Contains("deep", store.Preview.Peek().Data!.Text);
    }

    static async Task WaitListingAsync(AwafStore store, Func<bool>? extra = null)
    {
        await TempWorkspace.WaitAsync(() =>
        {
            var listing = store.Listing.Peek();
            return !listing.Loading && listing.LoadedAt != DateTime.MinValue && (extra?.Invoke() ?? true);
        });
    }

    // ---- B. 7z / RAR via system bsdtar -----------------------------------------------------------------

    [Fact]
    public void ArchiveSystemTool_DetectsExtensionAndReturnsFriendlyErrorsForCorrupt7zAndRar()
    {
        Assert.True(ArchiveService.IsSystemArchiveName("a.7z"));
        Assert.True(ArchiveService.IsSystemArchiveName("A.RAR"));
        Assert.False(ArchiveService.IsSystemArchiveName("a.zip"));
        Assert.True(ArchiveBrowserService.IsArchiveFileName("bundle.7z"));
        Assert.True(ArchiveBrowserService.IsArchiveFileName("bundle.rar"));
        Assert.Equal(ArchiveFormat.SevenZip, ArchiveBrowserService.DetectBrowseFormat("x.7z"));
        Assert.Equal(ArchiveFormat.Rar, ArchiveBrowserService.DetectBrowseFormat("x.rar"));
        // Existing ArchiveService format detection stays unchanged for v0.8 compatibility tests.
        Assert.Null(ArchiveService.DetectFormat("a.7z"));

        using var ws = new TempWorkspace("system-corrupt");
        string bad7z = ws.Write("bad.7z", "this is not a 7z archive");
        string badRar = ws.Write("bad.rar", "this is not a rar archive");
        foreach (string path in new[] { bad7z, badRar })
        {
            var listing = ArchiveBrowserService.ListDirectory(path);
            Assert.False(listing.Succeeded);
            Assert.Contains("系统不支持读取 7z/RAR", listing.Error);
            Assert.True(listing.Format is ArchiveFormat.SevenZip or ArchiveFormat.Rar);

            string output = ws.PathOf("out-" + Guid.NewGuid().ToString("N")[..6] + ".txt");
            var extracted = ArchiveService.ExtractEntry(path, "missing.txt", output);
            Assert.False(extracted.Succeeded);
            Assert.Contains("系统不支持读取 7z/RAR", extracted.Message);
            Assert.False(File.Exists(output));
            Assert.Empty(Directory.GetFiles(ws.Root, "*.part"));
        }

        var missing = ArchiveBrowserService.ListDirectory(ws.PathOf("gone.7z"));
        Assert.False(missing.Succeeded);
        Assert.Contains("找不到", missing.Error);
        string folder = ws.Dir("folder.rar");
        var folderResult = ArchiveBrowserService.ListDirectory(folder);
        Assert.False(folderResult.Succeeded);
        Assert.Contains("文件夹", folderResult.Error);
    }

    [Fact]
    public async Task ArchiveSystemTool_List7zExtractPreviewAndNestedInsideZip()
    {
        using var ws = new TempWorkspace("system-7z");
        string source = ws.Dir("source");
        File.WriteAllText(Path.Combine(source, "hello.txt"), "hello from 7z", new UTF8Encoding(false));
        Directory.CreateDirectory(Path.Combine(source, "docs"));
        File.WriteAllText(Path.Combine(source, "docs", "guide.md"), "# 7z guide", new UTF8Encoding(false));
        string? archive = TryCreate7z(ws, "data/bundle.7z", source);
        if (archive is null)
        {
            // bsdtar missing or unable to write 7zip on this machine: assert the friendly fallback path.
            string corrupt = ws.Write("data/fallback.7z", "not 7z");
            var fallback = ArchiveBrowserService.ListDirectory(corrupt);
            Assert.False(fallback.Succeeded);
            Assert.Contains("系统不支持读取 7z/RAR", fallback.Error);
            return;
        }

        var root = ArchiveBrowserService.ListDirectory(archive);
        Assert.True(root.Succeeded, root.Error);
        Assert.Equal(ArchiveFormat.SevenZip, root.Format);
        Assert.Equal("7Z", root.FormatLabel);
        Assert.Contains(root.Entries, e => e.IsDirectory && e.Name == "docs");
        var hello = root.Entries.Single(e => e.Name == "hello.txt");
        Assert.Equal(Encoding.UTF8.GetByteCount("hello from 7z"), hello.Size);

        var docs = ArchiveBrowserService.ListDirectory(archive, "docs");
        Assert.True(docs.Succeeded, docs.Error);
        Assert.Equal(["guide.md"], docs.Entries.Select(e => e.Name));

        // Single-entry extraction goes through system bsdtar with bounded stdout and a .part file.
        string outDir = ws.Dir("out");
        string extracted = Path.Combine(outDir, "hello.txt");
        var entryResult = ArchiveService.ExtractEntry(archive, "hello.txt", extracted, maxBytes: 1024);
        Assert.True(entryResult.Succeeded, entryResult.Message);
        Assert.Equal("hello from 7z", File.ReadAllText(extracted));
        Assert.Empty(Directory.GetFiles(outDir, "*.part"));
        var capped = ArchiveService.ExtractEntry(archive, "hello.txt", Path.Combine(outDir, "capped.txt"), maxBytes: 3);
        Assert.False(capped.Succeeded);
        Assert.Contains("超过", capped.Message);
        Assert.False(File.Exists(Path.Combine(outDir, "capped.txt")));
        var missing = ArchiveService.ExtractEntry(archive, "nope.txt", Path.Combine(outDir, "nope.txt"));
        Assert.False(missing.Succeeded);
        Assert.True(missing.NotFound);
        Assert.Contains("找不到", missing.Message);

        // Store integration: browse, preview, Quick Look and guarded whole-archive extraction.
        using (var store = NewStore())
        {
            await store.NavigateAsync(ws.Dir("data"));
            await WaitListingAsync(store);
            Assert.True(await store.OpenArchiveAsync(archive));
            await WaitListingAsync(store, () => store.IsArchiveView && store.ArchiveListing.Peek() is { Loading: false });
            Assert.Equal("7Z", store.ArchiveListing.Peek()!.FormatLabel);
            store.SelectPath(store.Listing.Peek().Entries.Single(e => e.Name == "hello.txt").Path);
            await TempWorkspace.WaitAsync(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Text });
            Assert.Contains("hello from 7z", store.Preview.Peek().Data!.Text);
            var whole = await store.ExtractBrowsedArchiveToSubfolderAsync();
            Assert.False(whole.Succeeded);
            Assert.Contains("7Z/RAR", whole.Message);
            Assert.False(Directory.Exists(ws.PathOf("data/bundle")));
        }

        // Nested 7z inside a zip: chain resolution extracts the 7z to a temp file, then bsdtar lists it.
        string outerZip = WriteZip(ws, "data/container.zip", ("bundle.7z", File.ReadAllBytes(archive)));
        using var nestedCache = new ArchiveNestedCache(ws.PathOf("cache-7z"), maxEntries: 4, maxTotalBytes: 8 * 1024 * 1024);
        var nestedRoot = ArchiveBrowserService.ListDirectoryWithCache(Locations.CreateArchiveChain(outerZip, ["bundle.7z"], ""), null, nestedCache);
        Assert.True(nestedRoot.Succeeded, nestedRoot.Error);
        Assert.Equal(ArchiveFormat.SevenZip, nestedRoot.Format);
        Assert.Contains(nestedRoot.Entries, e => e.Name == "hello.txt");
        string nestedOut = ws.PathOf("out/nested-hello.txt");
        var fromNested = ArchiveService.ExtractEntry(nestedRoot.ResolvedArchivePath, "hello.txt", nestedOut);
        Assert.True(fromNested.Succeeded, fromNested.Message);
        Assert.Equal("hello from 7z", File.ReadAllText(nestedOut));

        // Also exercise the archive browsing cache for 7z entries (preview / shell open path).
        using var entryCache = new ArchiveBrowserCache(ws.PathOf("cache-7z-entry"), maxEntries: 4, maxTotalBytes: 1024 * 1024);
        var cached = entryCache.GetOrExtract(nestedRoot.ResolvedArchivePath, "docs/guide.md", 1024 * 1024);
        Assert.True(cached.Succeeded, cached.Error);
        Assert.Equal("# 7z guide", File.ReadAllText(cached.FilePath!));
    }

    [Fact]
    public void ArchiveNestedCache_7zNestedInside7zAndRarFriendlyFallback()
    {
        using var ws = new TempWorkspace("system-7z-nested");
        string source = ws.Dir("src-inner");
        File.WriteAllText(Path.Combine(source, "leaf.txt"), "leaf", new UTF8Encoding(false));
        string? inner7z = TryCreate7z(ws, "src-inner.7z", source);
        if (inner7z is not null)
        {
            string outerSource = ws.Dir("src-outer");
            File.Copy(inner7z, Path.Combine(outerSource, "inner.7z"));
            string? outer7z = TryCreate7z(ws, "outer.7z", outerSource);
            if (outer7z is not null)
            {
                using var cache = new ArchiveNestedCache(ws.PathOf("cache-77"), maxEntries: 4, maxTotalBytes: 8 * 1024 * 1024);
                var listed = ArchiveBrowserService.ListDirectoryWithCache(Locations.CreateArchiveChain(outer7z, ["inner.7z"], ""), null, cache);
                Assert.True(listed.Succeeded, listed.Error);
                Assert.Equal(["leaf.txt"], listed.Entries.Select(e => e.Name));
                Assert.Equal(ArchiveFormat.SevenZip, listed.Format);
            }
        }

        // RAR without a valid fixture still fails fast and friendly (no crash, no hang, no writes).
        string fakeRar = ws.Write("bad.rar", "Rar! not really a rar archive");
        var rar = ArchiveBrowserService.ListDirectory(fakeRar);
        Assert.False(rar.Succeeded);
        Assert.Contains("系统不支持读取 7z/RAR", rar.Error);
        Assert.Equal(ArchiveFormat.Rar, rar.Format);
        var extract = ArchiveService.ExtractEntry(fakeRar, "x.txt", ws.PathOf("out/x.txt"));
        Assert.False(extract.Succeeded);
        Assert.Empty(Directory.GetFiles(ws.PathOf("out"), "*", SearchOption.AllDirectories));
    }

    // ---- C. Document metadata (PDF / OOXML) and previews -----------------------------------------------

    [Fact]
    public void DocumentMetadata_Pdf_ParsesVersionPagesInfoStringsDatesAndEncryption()
    {
        string utf16Title = "FEFF" + string.Concat("2026 报告".Select(c => ((int)c).ToString("X4")));
        string info = $"/Title {PdfLiteral("Report (Final) \\ 2026")} /Author <{utf16Title}> /Subject (Finance) /Keywords (alpha, beta) /Creator (Awaf Writer) /Producer (Awaf PDF Engine) /CreationDate (D:20250131143000Z) /ModDate (D:20250201090000+08'00')";
        byte[] pdf = BuildPdf(3, info, version: "1.7");
        using var ws = new TempWorkspace("pdf-meta");
        string path = ws.WriteBytes("report.pdf", pdf);
        var summary = DocumentMetadata.TryRead(path);
        Assert.NotNull(summary);
        Assert.True(summary!.Succeeded, summary.Message);
        Assert.Equal(DocumentFormat.Pdf, summary.Format);
        Assert.Equal("1.7", summary.PdfVersion);
        Assert.Equal(3, summary.PageCount);
        Assert.False(summary.Encrypted);
        Assert.Equal("Report (Final) \\ 2026", summary.Title);
        Assert.Equal("2026 报告", summary.Author);
        Assert.Equal("Finance", summary.Subject);
        Assert.Equal("alpha, beta", summary.Keywords);
        Assert.Equal("Awaf Writer", summary.Creator);
        Assert.Equal("Awaf PDF Engine", summary.Producer);
        Assert.Equal("2025-01-31 14:30:00", summary.Created);
        Assert.Equal("2025-02-01 09:00:00", summary.Modified);

        byte[] encryptedPdf = BuildPdf(1, "/Title (Secret)", encrypted: true);
        string encryptedPath = ws.WriteBytes("encrypted.pdf", encryptedPdf);
        var encrypted = DocumentMetadata.TryRead(encryptedPath)!;
        Assert.True(encrypted.Succeeded);
        Assert.True(encrypted.Encrypted);
        Assert.Equal(1, encrypted.PageCount);
        Assert.Contains("加密", encrypted.Message);
        Assert.Equal("Secret", encrypted.Title);

        // Hex strings with escaped octal/line continuations also decode.
        byte[] escaped = BuildPdf(1, "/Title (Line\\nTwo \\(x\\) \\101) /Author <48656C6C6F>");
        var escapedSummary = DocumentMetadata.TryRead(ws.WriteBytes("escaped.pdf", escaped))!;
        Assert.Equal("Line Two (x) A", escapedSummary.Title);
        Assert.Equal("Hello", escapedSummary.Author);
    }

    [Fact]
    public void DocumentMetadata_Pdf_TruncatedCorruptOversizedAndPlaceholderAreFriendly()
    {
        using var ws = new TempWorkspace("pdf-bad");
        // Truncated but recognizable header returns partial metadata and a note.
        var truncated = DocumentMetadata.TryRead(ws.WriteBytes("truncated.pdf", BuildPdf(2, null, eof: false)))!;
        Assert.True(truncated.Succeeded);
        Assert.Equal("1.7", truncated.PdfVersion);
        Assert.Equal(2, truncated.PageCount);
        Assert.Contains("结束标记", truncated.Message);

        // Demo-style placeholder: valid header and EOF but no pages or Info.
        string placeholder = "%PDF-1.4\n% Awaf demo placeholder document\n%%EOF\n";
        var demo = DocumentMetadata.TryRead(ws.Write("placeholder.pdf", placeholder))!;
        Assert.True(demo.Succeeded);
        Assert.Equal("1.4", demo.PdfVersion);
        Assert.Equal(0, demo.PageCount);
        Assert.False(demo.Encrypted);
        Assert.Contains("未找到", demo.Message);

        var corrupt = DocumentMetadata.TryRead(ws.Write("corrupt.pdf", "this is not a pdf at all"))!;
        Assert.False(corrupt.Succeeded);
        Assert.Equal(DocumentFormat.Pdf, corrupt.Format);
        Assert.Contains("损坏", corrupt.Message);

        var empty = DocumentMetadata.TryRead(ws.Write("empty.pdf", ""))!;
        Assert.False(empty.Succeeded);
        Assert.Contains("为空", empty.Message);

        string huge = ws.PathOf("huge.pdf");
        using (var stream = new FileStream(huge, FileMode.Create, FileAccess.Write, FileShare.None))
            stream.SetLength(DocumentMetadata.MaxDocumentFileBytes + 1);
        var oversized = DocumentMetadata.TryRead(huge)!;
        Assert.False(oversized.Succeeded);
        Assert.Contains("过大", oversized.Message);

        // PreviewService routes .pdf to Document kind and keeps malformed files friendly.
        var preview = PreviewService.Load(ws.PathOf("placeholder.pdf"));
        Assert.Equal(PreviewKind.Document, preview.Kind);
        Assert.Equal(FileKind.Pdf, preview.FileKind);
        Assert.NotNull(preview.Document);
        Assert.True(preview.Document!.Succeeded);
        var badPreview = PreviewService.Load(ws.PathOf("corrupt.pdf"));
        Assert.Equal(PreviewKind.Document, badPreview.Kind);
        Assert.False(badPreview.Document!.Succeeded);
        Assert.Contains("损坏", badPreview.Document.Message);
    }

    [Fact]
    public void DocumentMetadata_Docx_ParsesPropertiesParagraphsAndTruncatesBounds()
    {
        using var ws = new TempWorkspace("docx-meta");
        string docx = ws.WriteBytes("report.docx", BuildDocx());
        var summary = DocumentMetadata.TryRead(docx)!;
        Assert.True(summary.Succeeded, summary.Message);
        Assert.Equal(DocumentFormat.Docx, summary.Format);
        Assert.Equal("Word", summary.FormatLabel);
        Assert.Equal("Quarterly Report", summary.Title);
        Assert.Equal("Alice", summary.Author);
        Assert.Equal("Finance", summary.Subject);
        Assert.Equal("q1, budget", summary.Keywords);
        Assert.Equal("Microsoft Office Word", summary.Application);
        Assert.Equal(4, summary.PageCount);
        Assert.Equal(321, summary.WordCount);
        Assert.Equal("2025-01-02 03:04:05", summary.Created);
        Assert.Equal("2025-02-03 04:05:06", summary.Modified);
        Assert.Equal(3, summary.Paragraphs.Count);
        Assert.Equal("First paragraph.", summary.Paragraphs[0]);
        Assert.Equal("Second paragraph with 中文.", summary.Paragraphs[1]);
        Assert.Contains("Third paragraph.", summary.Text);
        Assert.False(summary.Truncated);

        var paragraphs = Enumerable.Range(1, 120).Select(i => $"Paragraph {i} " + new string('x', 140)).ToArray();
        byte[] largeDocx = BuildZipBytes(
            ("docProps/core.xml", Bytes(BuildCoreXml("Large", "Dev", "", "", "2025-01-01T00:00:00Z", "2025-01-01T00:00:00Z"))),
            ("word/document.xml", Bytes(BuildDocxXml(paragraphs))));
        string largePath = ws.WriteBytes("large.docx", largeDocx);
        var large = DocumentMetadata.TryRead(largePath)!;
        Assert.True(large.Succeeded, large.Message);
        Assert.True(large.Truncated);
        Assert.True(large.Paragraphs.Count <= DocumentMetadata.MaxParagraphs);
        Assert.True(large.Text.Length <= DocumentMetadata.MaxParagraphChars);
        Assert.Contains("仅显示", large.Message);

        var preview = PreviewService.Load(docx);
        Assert.Equal(PreviewKind.Document, preview.Kind);
        Assert.Equal(FileKind.Document, preview.FileKind);
        Assert.Equal("Quarterly Report", preview.Document!.Title);
        Assert.Contains("First paragraph.", preview.Text);
    }

    [Fact]
    public void DocumentMetadata_Xlsx_ParsesSheetsSharedStringsAndBoundsRowsColumns()
    {
        using var ws = new TempWorkspace("xlsx-meta");
        string xlsx = ws.WriteBytes("budget.xlsx", BuildXlsx());
        var summary = DocumentMetadata.TryRead(xlsx)!;
        Assert.True(summary.Succeeded, summary.Message);
        Assert.Equal(DocumentFormat.Xlsx, summary.Format);
        Assert.Equal("Excel", summary.FormatLabel);
        Assert.Equal("Budget", summary.Title);
        Assert.Equal("Bob", summary.Author);
        Assert.Equal("Microsoft Excel", summary.Application);
        Assert.Equal(["Summary", "Sheet2"], summary.SheetNames);
        var sheet = Assert.Single(summary.Sheets);
        Assert.Equal("Summary", sheet.Name);
        Assert.Equal(["姓名", "Count", "数量"], sheet.Rows[0]);
        Assert.Equal(["Alice", "42", "TRUE"], sheet.Rows[1]);
        Assert.Contains("Alice", summary.Text);
        Assert.False(summary.Truncated);

        string boundedPath = ws.WriteBytes("wide.xlsx", BuildXlsx(sheets: 2, rows: 14, columns: 11));
        var bounded = DocumentMetadata.TryRead(boundedPath)!;
        Assert.True(bounded.Succeeded, bounded.Message);
        Assert.True(bounded.Truncated);
        Assert.Equal(DocumentMetadata.MaxSheetRows, bounded.Sheets[0].Rows.Count);
        Assert.All(bounded.Sheets[0].Rows, row => Assert.True(row.Count <= DocumentMetadata.MaxSheetColumns));
        Assert.Contains("仅预览", bounded.Message);

        var preview = PreviewService.Load(xlsx);
        Assert.Equal(PreviewKind.Document, preview.Kind);
        Assert.Equal(FileKind.Spreadsheet, preview.FileKind);
        Assert.Equal(2, preview.Document!.SheetNames.Count);
    }

    [Fact]
    public void DocumentMetadata_Pptx_ParsesSlideCountTitlesAndFallback()
    {
        using var ws = new TempWorkspace("pptx-meta");
        string pptx = ws.WriteBytes("deck.pptx", BuildPptx(3));
        var summary = DocumentMetadata.TryRead(pptx)!;
        Assert.True(summary.Succeeded, summary.Message);
        Assert.Equal(DocumentFormat.Pptx, summary.Format);
        Assert.Equal("PowerPoint", summary.FormatLabel);
        Assert.Equal("Deck", summary.Title);
        Assert.Equal("Carol", summary.Author);
        Assert.Equal(3, summary.SlideCount);
        Assert.Equal(["Slide 1 Title", "Body 2", "Slide 3 Title"], summary.SlideTitles);
        Assert.Contains("Slide 3 Title", summary.Text);
        Assert.False(summary.Truncated);

        string many = ws.WriteBytes("many.pptx", BuildPptx(15));
        var manySummary = DocumentMetadata.TryRead(many)!;
        Assert.True(manySummary.Succeeded, manySummary.Message);
        Assert.Equal(15, manySummary.SlideCount);
        Assert.Equal(DocumentMetadata.MaxSlideTitles, manySummary.SlideTitles.Count);
        Assert.True(manySummary.Truncated);
        Assert.Contains("仅显示", manySummary.Message);

        string missing = ws.WriteBytes("missing.pptx", BuildPptx(0, includePresentation: false));
        var missingSummary = DocumentMetadata.TryRead(missing)!;
        Assert.False(missingSummary.Succeeded);
        Assert.Contains("无法读取", missingSummary.Message);

        var preview = PreviewService.Load(pptx);
        Assert.Equal(PreviewKind.Document, preview.Kind);
        Assert.Equal(FileKind.Presentation, preview.FileKind);
        Assert.Equal(3, preview.Document!.SlideCount);
    }

    [Fact]
    public void DocumentMetadata_Ooxml_RejectsCorruptEncryptedZipBombEntryCountTotalAndDtd()
    {
        using var ws = new TempWorkspace("ooxml-bad");
        // Corrupt / encrypted (non-zip) containers are friendly.
        var corruptDocx = DocumentMetadata.TryRead(ws.Write("corrupt.docx", "plain text pretending to be docx"))!;
        Assert.False(corruptDocx.Succeeded);
        Assert.Contains("无法读取 Word 文档", corruptDocx.Message);
        var corruptXlsx = DocumentMetadata.TryRead(ws.Write("corrupt.xlsx", "not a zip"))!;
        Assert.False(corruptXlsx.Succeeded);
        Assert.Contains("无法读取 Excel 文档", corruptXlsx.Message);

        // Valid zip but not an OOXML document.
        string emptyZip = ws.PathOf("empty.docx");
        using (var archive = ZipFile.Open(emptyZip, ZipArchiveMode.Create)) archive.CreateEntry("readme.txt");
        var notOffice = DocumentMetadata.TryRead(emptyZip)!;
        Assert.False(notOffice.Succeeded);
        Assert.Contains("缺少正文", notOffice.Message);

        // Over 2000 zip entries.
        string manyEntries = ws.PathOf("many.xlsx");
        using (var archive = ZipFile.Open(manyEntries, ZipArchiveMode.Create))
        {
            for (int i = 0; i < DocumentMetadata.MaxOoxmlEntries + 1; i++) archive.CreateEntry($"f{i}.txt");
        }
        var tooMany = DocumentMetadata.TryRead(manyEntries)!;
        Assert.False(tooMany.Succeeded);
        Assert.Contains(DocumentMetadata.MaxOoxmlEntries.ToString(), tooMany.Message);

        // Single entry larger than the 8 MB uncompressed cap (declared size checked before decompression).
        byte[] nineMb = new byte[9 * 1024 * 1024];
        string bigEntry = ws.WriteBytes("big.docx", BuildZipBytes(("word/document.xml", nineMb)));
        var oversizedEntry = DocumentMetadata.TryRead(bigEntry)!;
        Assert.False(oversizedEntry.Succeeded);
        Assert.Contains("上限", oversizedEntry.Message);

        // Total uncompressed read across entries over 16 MB.
        byte[] sixMb = new byte[6 * 1024 * 1024];
        string totalBomb = ws.WriteBytes("total.docx", BuildZipBytes(
            ("docProps/core.xml", sixMb),
            ("docProps/app.xml", sixMb),
            ("word/document.xml", sixMb)));
        var totalResult = DocumentMetadata.TryRead(totalBomb)!;
        Assert.False(totalResult.Succeeded);
        Assert.Contains("上限", totalResult.Message);

        // DTD / external entity declarations are rejected by the XML reader.
        string dtdDocx = ws.WriteBytes("dtd.docx", BuildZipBytes(
            ("word/document.xml", Bytes("<?xml version=\"1.0\"?><!DOCTYPE foo [<!ENTITY xxe \"boom\">]><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>&xxe;</w:t></w:r></w:p></w:body></w:document>"))));
        var dtd = DocumentMetadata.TryRead(dtdDocx)!;
        Assert.False(dtd.Succeeded);
        Assert.Contains("损坏", dtd.Message);

        // PreviewService drops even malformed docs into the friendly Document card path.
        foreach (string path in new[] { ws.PathOf("corrupt.docx"), ws.PathOf("corrupt.xlsx") })
        {
            var preview = PreviewService.Load(path);
            Assert.Equal(PreviewKind.Document, preview.Kind);
            Assert.False(preview.Document!.Succeeded);
            Assert.NotEmpty(preview.Document.Message);
        }
    }

    [Fact]
    public void PreviewService_ReservedPdfAndOoxmlExtensionsClassifyWithoutLoadingBinaryAsText()
    {
        using var ws = new TempWorkspace("doc-routing");
        string pdf = ws.WriteBytes("a.pdf", BuildPdf(1, "/Title (T)"));
        string docx = ws.WriteBytes("a.docx", BuildDocx());
        string xlsx = ws.WriteBytes("a.xlsx", BuildXlsx());
        string pptx = ws.WriteBytes("a.pptx", BuildPptx(1));
        foreach (var (path, kind, fileKind, format) in new[]
        {
            (pdf, PreviewKind.Document, FileKind.Pdf, DocumentFormat.Pdf),
            (docx, PreviewKind.Document, FileKind.Document, DocumentFormat.Docx),
            (xlsx, PreviewKind.Document, FileKind.Spreadsheet, DocumentFormat.Xlsx),
            (pptx, PreviewKind.Document, FileKind.Presentation, DocumentFormat.Pptx),
        })
        {
            var preview = PreviewService.Load(path);
            Assert.Equal(kind, preview.Kind);
            Assert.Equal(fileKind, preview.FileKind);
            Assert.NotNull(preview.Document);
            Assert.Equal(format, preview.Document!.Format);
            Assert.True(preview.Document.Succeeded, preview.Document.Message);
            Assert.DoesNotContain("PK\u0003\u0004", preview.Text ?? "", StringComparison.Ordinal);
        }
    }

    // ---- Headless UI: nested archive + document previews (dark & light, zero diagnostics) --------------

    [Fact]
    public void Ui_NestedArchiveView_BannerDisabledExtractBreadcrumbsExitAndZeroDiagnostics()
    {
        using var ws = new TempWorkspace("nested-ui");
        string data = ws.Dir("data");
        byte[] inner = BuildZipBytes(("docs/readme.md", Bytes("# nested ui")), ("root.txt", Bytes("root")));
        string outer = WriteZip(ws, "data/outer.zip", ("inner.zip", inner));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(2);
        _ = store.OpenArchiveChainAsync(Locations.CreateArchiveChain(outer, ["inner.zip"], ""));
        Assert.True(app.WaitUntil(() => store.IsNestedArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.Listing.Peek().Entries.Count == 2));
        app.Pump(4);

        Assert.NotNull(app.FindById("archive-banner"));
        Assert.NotNull(app.FindById("archive-crumbs"));
        Assert.Contains(app.Descendants(), e => e.Classes.Contains("archive-readonly-tag"));
        var extractButton = app.RequireById("archive-extract-btn");
        Assert.Contains("disabled", extractButton.Classes);
        Assert.NotNull(app.FindById("archive-exit-btn"));
        Assert.NotNull(app.FindById("archive-refresh-btn"));
        Assert.NotNull(app.FindById("row-0"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        // Context menu remains tailored and read-only in nested views.
        app.RightClick(app.RequireById("row-0"));
        app.Pump(3);
        Assert.NotNull(app.FindById("archive-open"));
        Assert.Null(app.FindById("ctx-extract-here"));
        Assert.Contains("disabled", app.RequireById("ctx-recycle").Classes);
        store.CloseContextMenu();
        app.Pump(2);

        foreach (var mode in new[] { ViewMode.Icons, ViewMode.List, ViewMode.Photos, ViewMode.Details })
        {
            store.SetViewMode(mode);
            app.Pump(3);
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }
        store.SetLight(true);
        app.Pump(4);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetLight(false);
        app.Pump(3);

        // Exit returns to the real archive parent selecting outer.zip.
        app.Click(app.RequireById("archive-exit-btn"));
        Assert.True(app.WaitUntil(() => !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data)));
        app.Pump(3);
        Assert.Contains(store.SelectedEntries(), e => e.Path.Equals(outer, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Ui_NestedArchiveMissingChain_ShowsFriendlyErrorStateAndExit()
    {
        using var ws = new TempWorkspace("nested-ui-error");
        string data = ws.Dir("data");
        string outer = WriteZip(ws, "data/outer.zip", ("inner.zip", BuildZipBytes(("a.txt", Bytes("a")))));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(2);
        string missingLocation = Locations.ArchiveLocation(Locations.CreateArchiveChain(outer, ["gone.zip"], ""));
        _ = store.NavigateAsync(missingLocation);
        Assert.True(app.WaitUntil(() => store.IsNestedArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.Listing.Peek().Error is not null));
        app.Pump(4);
        Assert.NotNull(app.FindById("archive-banner-warning"));
        Assert.NotNull(app.FindById("listing-retry"));
        Assert.NotNull(app.FindById("archive-state-exit"));
        app.Click(app.RequireById("archive-state-exit"));
        Assert.True(app.WaitUntil(() => !store.IsArchiveView && store.Listing.Peek().Path == PathUtil.NormalizeOrThrow(data)));
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Ui_DocumentPreviews_ShowStructuredCardsInPaneAndQuickLookDarkAndLightZeroDiagnostics()
    {
        using var ws = new TempWorkspace("doc-ui");
        ws.WriteBytes("report.pdf", BuildPdf(2, "/Title (UI PDF) /Author (Tester) /Producer (Awaf) /CreationDate (D:20250101120000Z)"));
        ws.WriteBytes("report.docx", BuildDocx());
        ws.WriteBytes("budget.xlsx", BuildXlsx());
        ws.WriteBytes("deck.pptx", BuildPptx(2));
        ws.Write("corrupt.pdf", "this is definitely not a pdf");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(ws.Root));
        app.Pump(3);

        foreach (string name in new[] { "report.pdf", "report.docx", "budget.xlsx", "deck.pptx" })
        {
            var row = store.Listing.Peek().Entries.Single(e => e.Name == name);
            Assert.True(store.SelectPath(row.Path));
            Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Document } && store.Preview.Peek().Data!.Path == row.Path));
            app.Pump(3);
            Assert.NotNull(app.FindById("preview-pane"));
            Assert.NotNull(app.FindById("preview-document-card"));
            Assert.NotNull(app.FindById("preview-document-head"));
            Assert.NotNull(app.FindById("preview-document-meta"));
            Assert.NotNull(app.FindById("preview-open"));
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }

        // Quick Look shows the same structured document card.
        var docxRow = store.Listing.Peek().Entries.Single(e => e.Name == "report.docx");
        store.SelectPath(docxRow.Path);
        app.Pump(2);
        app.PressKey(PhysicalKey.Space);
        Assert.True(store.QuickLookOpen.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data is { Kind: PreviewKind.Document }));
        app.Pump(3);
        Assert.NotNull(app.FindById("ql-close"));
        Assert.NotNull(app.FindById("preview-document-card"));
        Assert.NotNull(app.FindById("preview-document-lines"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        app.PressKey(PhysicalKey.Escape);
        app.Pump(2);

        // Malformed PDF gets the friendly document failure card, not a crash or raw binary.
        var corruptRow = store.Listing.Peek().Entries.Single(e => e.Name == "corrupt.pdf");
        Assert.True(store.SelectPath(corruptRow.Path));
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Document } && store.Preview.Peek().Data!.Path == corruptRow.Path));
        app.Pump(3);
        Assert.NotNull(app.FindById("preview-document-card"));
        Assert.NotNull(app.FindById("preview-document-message"));
        Assert.False(store.Preview.Peek().Data!.Document!.Succeeded);

        // Both themes render the cards without diagnostics.
        store.SetLight(true);
        app.Pump(4);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetLight(false);
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    // ---- Additional depth / edge coverage --------------------------------------------------------------

    static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Awaf.slnx"))) return directory.FullName;
            directory = directory.Parent;
        }
        return "";
    }

    [Fact]
    public void ArchiveNestedCache_TotalByteBudgetEvictsOldestAndClearOrDisposeRemovesFiles()
    {
        using var ws = new TempWorkspace("nested-cache-bytes");
        string outer1 = WriteZip(ws, "one.zip", ("inner.zip", BuildZipBytes(("note.txt", Bytes("aaaa")))));
        string outer2 = WriteZip(ws, "two.zip", ("inner.zip", BuildZipBytes(("note.txt", Bytes("bbbb")))));
        string cacheDir = ws.PathOf("cache-bytes");
        using (var cache = new ArchiveNestedCache(cacheDir, maxEntries: 8, maxTotalBytes: 64))
        {
            var first = cache.Resolve(outer1, ["inner.zip"]);
            Assert.True(first.Succeeded, first.Error);
            Assert.True(cache.TotalBytes > 64);
            var second = cache.Resolve(outer2, ["inner.zip"]);
            Assert.True(second.Succeeded, second.Error);
            Assert.True(cache.Evictions >= 1);
            Assert.False(File.Exists(first.ArchivePath));
            Assert.True(File.Exists(second.ArchivePath));
            Assert.Single(cache.TrackedFiles);
            Assert.Equal(new FileInfo(second.ArchivePath).Length, cache.TotalBytes);

            cache.Clear();
            Assert.Equal(0, cache.Count);
            Assert.Equal(0, cache.TotalBytes);
            Assert.False(File.Exists(second.ArchivePath));
            Assert.Empty(Directory.GetFiles(cacheDir));
        }

        // Default cache directory lives under %TEMP%\Awaf\nested-archive-cache and is cleaned on Dispose.
        using var defaultCache = new ArchiveNestedCache();
        Assert.StartsWith(Path.GetFullPath(ArchiveNestedCache.DefaultBaseDirectory), Path.GetFullPath(defaultCache.DirectoryPath));
        var resolved = defaultCache.Resolve(outer1, ["inner.zip"]);
        Assert.True(resolved.Succeeded, resolved.Error);
        string directory = defaultCache.DirectoryPath;
        Assert.StartsWith(Path.GetFullPath(ArchiveNestedCache.DefaultBaseDirectory), Path.GetFullPath(resolved.ArchivePath));
        defaultCache.Dispose();
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public async Task Store_NestedArchive_RefreshReloadsUpdatedOuterAndNestedArchive()
    {
        using var ws = new TempWorkspace("nested-store-refresh");
        string data = ws.Dir("data");
        string outer = WriteZip(ws, "data/outer.zip", ("inner.zip", BuildZipBytes(("a.txt", Bytes("a")))));
        using var store = NewStore();
        await store.NavigateAsync(data);
        await WaitListingAsync(store);
        Assert.True(await store.OpenArchiveChainAsync(Locations.CreateArchiveChain(outer, ["inner.zip"], "")));
        await WaitListingAsync(store, () => store.IsNestedArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.Listing.Peek().Entries.Count == 1);
        Assert.Equal(["a.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        string oldTemp = store.ArchiveListing.Peek()!.ResolvedArchivePath;

        // Replace outer.zip with a new inner.zip containing two files and bump mtime to invalidate cache.
        WriteZip(ws, "data/outer.zip", ("inner.zip", BuildZipBytes(("a.txt", Bytes("a2")), ("b.txt", Bytes("b2")))));
        File.SetLastWriteTimeUtc(outer, DateTime.UtcNow.AddSeconds(10));
        await store.RefreshAsync();
        await WaitListingAsync(store, () => store.IsNestedArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.Listing.Peek().Entries.Count == 2);
        Assert.Equal(["a.txt", "b.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        Assert.NotEqual(oldTemp, store.ArchiveListing.Peek()!.ResolvedArchivePath);
        Assert.True(File.Exists(store.ArchiveListing.Peek()!.ResolvedArchivePath));

        var bRow = store.Listing.Peek().Entries.Single(e => e.Name == "b.txt");
        Assert.True(store.SelectPath(bRow.Path));
        await TempWorkspace.WaitAsync(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Text });
        Assert.Equal("b2", store.Preview.Peek().Data!.Text);
    }

    [Fact]
    public async Task Store_NestedArchive_PreviewImageAndPdfInsideNestedChain()
    {
        using var ws = new TempWorkspace("nested-store-media");
        byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        byte[] pdf = BuildPdf(2, "/Title (Nested PDF) /Author (Tester)");
        byte[] inner = BuildZipBytes(("pixel.png", png), ("report.pdf", pdf));
        string outer = WriteZip(ws, "data/outer.zip", ("inner.zip", inner));
        using var store = NewStore();
        await store.NavigateAsync(ws.Dir("data"));
        await WaitListingAsync(store);
        Assert.True(await store.OpenArchiveChainAsync(Locations.CreateArchiveChain(outer, ["inner.zip"], "")));
        await WaitListingAsync(store, () => store.IsNestedArchiveView && store.ArchiveListing.Peek() is { Loading: false } && store.Listing.Peek().Entries.Count == 2);

        var pngRow = store.Listing.Peek().Entries.Single(e => e.Name == "pixel.png");
        Assert.True(store.SelectPath(pngRow.Path));
        await TempWorkspace.WaitAsync(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Image });
        var image = store.Preview.Peek().Data!;
        Assert.Equal(pngRow.Path, image.Path);
        Assert.NotNull(image.ImageBytes);
        Assert.Equal(1, image.PixelWidth);
        Assert.Equal(1, image.PixelHeight);

        var pdfRow = store.Listing.Peek().Entries.Single(e => e.Name == "report.pdf");
        Assert.True(store.SelectPath(pdfRow.Path));
        await TempWorkspace.WaitAsync(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Document });
        var document = store.Preview.Peek().Data!;
        Assert.Equal(pdfRow.Path, document.Path);
        Assert.Equal("Nested PDF", document.Document!.Title);
        Assert.Equal(2, document.Document.PageCount);

        store.OpenQuickLook();
        await TempWorkspace.WaitAsync(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data is { Kind: PreviewKind.Document });
        Assert.Equal(pdfRow.Path, store.QuickLook.Peek().Data!.Path);
        store.CloseQuickLook();

        Assert.Contains(store.ArchiveCache.TrackedFiles, p => p.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(store.ArchiveCache.TrackedFiles, p => p.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DocumentMetadata_DemoPlaceholderPdf_IsFriendlyPartialDocument()
    {
        string root = FindRepoRoot();
        Assert.False(string.IsNullOrEmpty(root));
        string demo = Path.Combine(root, "demo", "Studio", "Contract (signed).pdf");
        Assert.True(File.Exists(demo));
        var summary = DocumentMetadata.TryRead(demo);
        Assert.NotNull(summary);
        Assert.True(summary!.Succeeded, summary.Message);
        Assert.Equal(DocumentFormat.Pdf, summary.Format);
        Assert.Equal("1.4", summary.PdfVersion);
        Assert.Equal(0, summary.PageCount);
        Assert.False(summary.Encrypted);
        Assert.NotEmpty(summary.Message);
        var preview = PreviewService.Load(demo);
        Assert.Equal(PreviewKind.Document, preview.Kind);
        Assert.Equal(FileKind.Pdf, preview.FileKind);
        Assert.True(preview.Document!.Succeeded);
    }

    [Fact]
    public void DocumentMetadata_Xlsx_ManySheetsTruncateAndMissingWorksheetIsNoted()
    {
        using var ws = new TempWorkspace("xlsx-sheets");
        string many = ws.WriteBytes("many-sheets.xlsx", BuildXlsx(sheets: 40));
        var summary = DocumentMetadata.TryRead(many)!;
        Assert.True(summary.Succeeded, summary.Message);
        Assert.Equal(DocumentMetadata.MaxSheetNames, summary.SheetNames.Count);
        Assert.True(summary.Truncated);
        Assert.Contains("仅列出前 32", summary.Message);
        Assert.Equal("Summary", summary.Sheets[0].Name);

        string workbook = "<?xml version=\"1.0\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Only\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>";
        string missingSheet = ws.WriteBytes("missing-sheet.xlsx", BuildZipBytes(("xl/workbook.xml", Bytes(workbook))));
        var missing = DocumentMetadata.TryRead(missingSheet)!;
        Assert.True(missing.Succeeded, missing.Message);
        Assert.Equal(["Only"], missing.SheetNames);
        Assert.Empty(missing.Sheets[0].Rows);
        Assert.Contains("缺少首个工作表", missing.Message);
    }

    [Fact]
    public void PreviewService_EmptyDocumentFilesReturnFriendlyDocumentFailures()
    {
        using var ws = new TempWorkspace("empty-docs");
        foreach (string ext in new[] { ".pdf", ".docx", ".xlsx", ".pptx" })
        {
            string path = ws.PathOf("empty" + ext);
            File.WriteAllBytes(path, []);
            var preview = PreviewService.Load(path);
            Assert.Equal(PreviewKind.Document, preview.Kind);
            Assert.NotNull(preview.Document);
            Assert.False(preview.Document!.Succeeded);
            Assert.Contains("为空", preview.Document.Message);
        }
    }

    [Fact]
    public void DocumentMetadata_Docx_MinimalAndCaseInsensitiveEntriesWorkWithoutCoreProps()
    {
        using var ws = new TempWorkspace("docx-min");
        string docx = ws.WriteBytes("minimal.docx", BuildZipBytes(("WORD/DOCUMENT.XML", Bytes(BuildDocxXml(["Only paragraph."])))));
        var summary = DocumentMetadata.TryRead(docx)!;
        Assert.True(summary.Succeeded, summary.Message);
        Assert.Equal(DocumentFormat.Docx, summary.Format);
        Assert.Null(summary.Title);
        Assert.Null(summary.Author);
        Assert.Equal(["Only paragraph."], summary.Paragraphs);
        Assert.Equal("Only paragraph.", summary.Text);
        var preview = PreviewService.Load(docx);
        Assert.Equal(PreviewKind.Document, preview.Kind);
        Assert.Single(preview.Document!.Paragraphs);
    }

    [Fact]
    public void Ui_DemoPlaceholderPdf_ShowsFriendlyDocumentCardDarkAndLightWithoutDiagnostics()
    {
        string root = FindRepoRoot();
        string demo = Path.Combine(root, "demo", "Studio", "Contract (signed).pdf");
        Assert.True(File.Exists(demo));
        using var ws = new TempWorkspace("demo-pdf-ui");
        string folder = ws.Dir("Studio");
        string copied = Path.Combine(folder, "Contract (signed).pdf");
        File.Copy(demo, copied);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        app.Pump(3);
        var row = store.Listing.Peek().Entries.Single(e => e.Name == "Contract (signed).pdf");
        Assert.True(store.SelectPath(row.Path));
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Document } && store.Preview.Peek().Data!.Path == row.Path));
        app.Pump(4);
        Assert.NotNull(app.FindById("preview-document-card"));
        Assert.NotNull(app.FindById("preview-document-message"));
        Assert.True(store.Preview.Peek().Data!.Document!.Succeeded);
        Assert.Equal("1.4", store.Preview.Peek().Data!.Document!.PdfVersion);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetLight(true);
        app.Pump(4);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetLight(false);
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
