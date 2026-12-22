using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Awaf.Core;

namespace Awaf.Tests;

public class InteropTests
{
    static readonly UTF8Encoding s_utf8 = new(false);

    static string JsonString(string value) =>
        "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n") + "\"";

    static string Request(string method, string idJson, string? paramsJson = null) =>
        paramsJson is null
            ? $"{{\"jsonrpc\":\"2.0\",\"id\":{idJson},\"method\":{JsonString(method)}}}"
            : $"{{\"jsonrpc\":\"2.0\",\"id\":{idJson},\"method\":{JsonString(method)},\"params\":{paramsJson}}}";

    static (int Exit, List<JsonElement> Messages, string Out, string Err) RunMcp(string input)
    {
        var reader = new StringReader(input);
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = LocalMcpServer.Run(reader, output, error);
        string text = output.ToString();
        var messages = new List<JsonElement>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using var doc = JsonDocument.Parse(line);
            messages.Add(doc.RootElement.Clone());
        }
        return (exit, messages, text, error.ToString());
    }

    static (int Exit, List<JsonElement> Messages, string Out, string Err) RunMcpLines(params string[] lines) =>
        RunMcp(string.Join('\n', lines) + "\n");

    static (JsonElement Response, bool IsError, string Text, JsonElement Data) CallMcpTool(string name, string argumentsJson, string idJson = "1")
    {
        string paramsJson = $"{{\"name\":{JsonString(name)},\"arguments\":{argumentsJson}}}";
        var run = RunMcp(Request("tools/call", idJson, paramsJson) + "\n");
        Assert.Equal(0, run.Exit);
        Assert.Single(run.Messages);
        JsonElement response = run.Messages[0];
        Assert.True(!response.TryGetProperty("error", out JsonElement rpcError), $"MCP error {rpcError} stderr={run.Err} raw={run.Out}");
        JsonElement result = response.GetProperty("result");
        bool isError = result.GetProperty("isError").GetBoolean();
        string text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        using var doc = JsonDocument.Parse(text);
        return (response, isError, text, doc.RootElement.Clone());
    }

    static (int Exit, string Out, string Err) RunCli(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int exit = LocalCli.RunCli(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Awaf.Core", "LocalTools.cs"))) return dir.FullName;
        }
        throw new InvalidOperationException("Repository root not found.");
    }

    static string CreateZip(string path, params (string Name, string Content)[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            if (name.EndsWith('/')) continue;
            using var entryStream = entry.Open();
            byte[] bytes = s_utf8.GetBytes(content);
            entryStream.Write(bytes, 0, bytes.Length);
        }
        return path;
    }

    static string CreateTar(string path, bool gzip, params (string Name, string Content, bool IsDirectory)[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
        Stream target = gzip ? new GZipStream(file, CompressionLevel.Optimal, leaveOpen: true) : file;
        using (var writer = new TarWriter(target, TarEntryFormat.Pax, leaveOpen: false))
        {
            foreach (var (name, content, isDirectory) in entries)
            {
                if (isDirectory)
                {
                    writer.WriteEntry(new PaxTarEntry(TarEntryType.Directory, name));
                }
                else
                {
                    var entry = new PaxTarEntry(TarEntryType.RegularFile, name)
                    {
                        DataStream = new MemoryStream(s_utf8.GetBytes(content)),
                    };
                    writer.WriteEntry(entry);
                }
            }
        }
        return path;
    }

    static string CreateGz(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var gzip = new GZipStream(file, CompressionLevel.Optimal);
        gzip.Write(content, 0, content.Length);
        return path;
    }

    // ---- MCP protocol ---------------------------------------------------------------------------

    [Fact]
    public void Initialize_ReturnsDefaultProtocolAndCapabilities()
    {
        var run = RunMcp(Request("initialize", "1", "{\"protocolVersion\":\"2099-01-01\",\"clientInfo\":{\"name\":\"test\"}}") + "\n");
        Assert.Equal(0, run.Exit);
        Assert.Empty(run.Err);
        Assert.Single(run.Messages);
        JsonElement response = run.Messages[0];
        Assert.Equal("2.0", response.GetProperty("jsonrpc").GetString());
        Assert.Equal(1, response.GetProperty("id").GetInt32());
        JsonElement result = response.GetProperty("result");
        Assert.Equal("2025-06-18", result.GetProperty("protocolVersion").GetString());
        Assert.False(result.GetProperty("capabilities").GetProperty("tools").GetProperty("listChanged").GetBoolean());
        Assert.Equal("awaf-local", result.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.False(string.IsNullOrWhiteSpace(result.GetProperty("serverInfo").GetProperty("version").GetString()));
    }

    [Fact]
    public void Initialize_EchoesSupportedProtocolVersions()
    {
        string input = Request("initialize", "1", "{\"protocolVersion\":\"2024-11-05\"}") + "\n" +
                       Request("initialize", "2", "{\"protocolVersion\":\"2025-06-18\"}") + "\n";
        var run = RunMcp(input);
        Assert.Equal(2, run.Messages.Count);
        Assert.Equal("2024-11-05", run.Messages[0].GetProperty("result").GetProperty("protocolVersion").GetString());
        Assert.Equal("2025-06-18", run.Messages[1].GetProperty("result").GetProperty("protocolVersion").GetString());
    }

    [Fact]
    public void InitializedNotification_HasNoResponse_AndPingWorks()
    {
        string input =
            Request("initialize", "1", "{\"protocolVersion\":\"2025-06-18\"}") + "\n" +
            "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n" +
            Request("ping", "2") + "\n";
        var run = RunMcp(input);
        Assert.Equal(0, run.Exit);
        Assert.Equal(2, run.Messages.Count);
        Assert.Equal("ping", "ping");
        Assert.Equal(1, run.Messages[0].GetProperty("id").GetInt32());
        Assert.Equal(2, run.Messages[1].GetProperty("id").GetInt32());
        JsonElement pingResult = run.Messages[1].GetProperty("result");
        Assert.Equal(JsonValueKind.Object, pingResult.ValueKind);
        Assert.Empty(pingResult.EnumerateObject());
    }

    [Fact]
    public void Ping_PreservesStringAndNumericIds()
    {
        var run = RunMcpLines(
            Request("ping", "\"abc-123\""),
            Request("ping", "42"),
            Request("ping", "null"));
        Assert.Equal(3, run.Messages.Count);
        Assert.Equal(JsonValueKind.String, run.Messages[0].GetProperty("id").ValueKind);
        Assert.Equal("abc-123", run.Messages[0].GetProperty("id").GetString());
        Assert.Equal(JsonValueKind.Number, run.Messages[1].GetProperty("id").ValueKind);
        Assert.Equal(42, run.Messages[1].GetProperty("id").GetInt32());
        Assert.Equal(JsonValueKind.Null, run.Messages[2].GetProperty("id").ValueKind);
    }

    [Fact]
    public void ToolsList_ReturnsFiveToolsWithSchemas()
    {
        var run = RunMcp(Request("tools/list", "7") + "\n");
        Assert.Single(run.Messages);
        JsonElement tools = run.Messages[0].GetProperty("result").GetProperty("tools");
        Assert.Equal(5, tools.GetArrayLength());
        string[] expected = ["awaf_list_directory", "awaf_search_files", "awaf_file_info", "awaf_read_text", "awaf_list_archive"];
        var names = new List<string>();
        foreach (JsonElement tool in tools.EnumerateArray())
        {
            string name = tool.GetProperty("name").GetString()!;
            names.Add(name);
            Assert.False(string.IsNullOrWhiteSpace(tool.GetProperty("description").GetString()));
            JsonElement schema = tool.GetProperty("inputSchema");
            Assert.Equal("object", schema.GetProperty("type").GetString());
            Assert.Equal(JsonValueKind.Object, schema.GetProperty("properties").ValueKind);
            Assert.True(schema.GetProperty("required").GetArrayLength() >= 1);
        }
        Assert.Equal(expected, names);
    }

    // ---- MCP tools ------------------------------------------------------------------------------

    [Fact]
    public void ListDirectory_ReturnsEntriesAndTruncates()
    {
        using var ws = new TempWorkspace("mcp-list");
        ws.Write("alpha.txt", "hello");
        ws.Write("beta.txt", "hello");
        ws.Write("gamma.txt", "hello");
        ws.Dir("sub");

        var full = CallMcpTool("awaf_list_directory", $"{{\"path\":{JsonString(ws.Root)}}}");
        Assert.False(full.IsError);
        Assert.Equal(4, full.Data.GetProperty("total").GetInt32());
        Assert.Equal(4, full.Data.GetProperty("shown").GetInt32());
        Assert.False(full.Data.GetProperty("truncated").GetBoolean());
        JsonElement sub = full.Data.GetProperty("entries").EnumerateArray().First(e => e.GetProperty("name").GetString() == "sub");
        Assert.True(sub.GetProperty("isDirectory").GetBoolean());
        JsonElement alpha = full.Data.GetProperty("entries").EnumerateArray().First(e => e.GetProperty("name").GetString() == "alpha.txt");
        Assert.False(alpha.GetProperty("isDirectory").GetBoolean());
        Assert.Equal(5, alpha.GetProperty("size").GetInt64());
        Assert.Equal("Text", alpha.GetProperty("kind").GetString());
        Assert.Equal(".txt", alpha.GetProperty("extension").GetString());
        Assert.False(string.IsNullOrWhiteSpace(alpha.GetProperty("modified").GetString()));

        var limited = CallMcpTool("awaf_list_directory", $"{{\"path\":{JsonString(ws.Root)},\"limit\":2}}");
        Assert.False(limited.IsError);
        Assert.Equal(4, limited.Data.GetProperty("total").GetInt32());
        Assert.Equal(2, limited.Data.GetProperty("shown").GetInt32());
        Assert.Equal(2, limited.Data.GetProperty("entries").GetArrayLength());
        Assert.True(limited.Data.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public void ListDirectory_HiddenEntriesRequireShowHidden()
    {
        using var ws = new TempWorkspace("mcp-hidden");
        ws.Write("visible.txt", "hello");
        string hidden = ws.Write("secret.txt", "hello");
        File.SetAttributes(hidden, FileAttributes.Hidden);

        var without = CallMcpTool("awaf_list_directory", $"{{\"path\":{JsonString(ws.Root)}}}");
        Assert.False(without.IsError);
        Assert.Equal(1, without.Data.GetProperty("total").GetInt32());
        Assert.Equal(1, without.Data.GetProperty("hiddenCount").GetInt32());

        var with = CallMcpTool("awaf_list_directory", $"{{\"path\":{JsonString(ws.Root)},\"show_hidden\":true}}");
        Assert.False(with.IsError);
        Assert.Equal(2, with.Data.GetProperty("total").GetInt32());
        Assert.Contains(with.Data.GetProperty("entries").EnumerateArray(), e => e.GetProperty("isHidden").GetBoolean());
    }

    [Fact]
    public void ListDirectory_MissingOrFileReturnsToolError()
    {
        using var ws = new TempWorkspace("mcp-list-err");
        string file = ws.Write("file.txt", "hello");

        var missing = CallMcpTool("awaf_list_directory", $"{{\"path\":{JsonString(ws.PathOf("no-such-folder"))}}}");
        Assert.True(missing.IsError);
        Assert.False(string.IsNullOrWhiteSpace(missing.Data.GetProperty("error").GetString()));

        var isFile = CallMcpTool("awaf_list_directory", $"{{\"path\":{JsonString(file)}}}");
        Assert.True(isFile.IsError);
        Assert.Contains("error", isFile.Text);

        var noArg = CallMcpTool("awaf_list_directory", "{}");
        Assert.True(noArg.IsError);
        Assert.Contains("path", noArg.Text);
    }

    [Fact]
    public void SearchFiles_SupportsSmartFilters_AndIsStrictlyReadOnly()
    {
        using var ws = new TempWorkspace("mcp-search");
        ws.Write("alpha.cs", "class A {}");
        ws.Write("alpha.txt", "hello");
        ws.Write("nested/deep-alpha.cs", "class B {}");

        string[] before = Directory.GetFileSystemEntries(ws.Root, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        var mtimes = before.ToDictionary(p => p, p => File.Exists(p) ? File.GetLastWriteTimeUtc(p) : Directory.GetLastWriteTimeUtc(p));

        var call = CallMcpTool("awaf_search_files", $"{{\"root\":{JsonString(ws.Root)},\"query\":\"alpha ext:cs\"}}");
        Assert.False(call.IsError);
        Assert.Equal(2, call.Data.GetProperty("hits").GetArrayLength());
        Assert.True(call.Data.GetProperty("directoriesScanned").GetInt32() >= 2);
        Assert.False(call.Data.GetProperty("truncated").GetBoolean());
        Assert.False(string.IsNullOrEmpty(call.Data.GetProperty("filterSummary").GetString()));
        Assert.True(call.Data.GetProperty("elapsedMs").GetDouble() >= 0);
        foreach (JsonElement hit in call.Data.GetProperty("hits").EnumerateArray())
        {
            Assert.Equal("Code", hit.GetProperty("kind").GetString());
            Assert.EndsWith(".cs", hit.GetProperty("name").GetString());
            Assert.False(string.IsNullOrWhiteSpace(hit.GetProperty("path").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(hit.GetProperty("modified").GetString()));
        }

        string[] after = Directory.GetFileSystemEntries(ws.Root, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        Assert.Equal(before, after);
        foreach (string path in after)
        {
            Assert.Equal(mtimes[path], File.Exists(path) ? File.GetLastWriteTimeUtc(path) : Directory.GetLastWriteTimeUtc(path));
        }
        Assert.DoesNotContain(after, p => Path.GetFileName(p).Contains("index", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SearchFiles_RespectsMaxResultsAndHiddenFlag()
    {
        using var ws = new TempWorkspace("mcp-search-limits");
        for (int i = 0; i < 5; i++) ws.Write($"item-{i}.txt", "hello");
        string hidden = ws.Write("item-secret.txt", "hello");
        File.SetAttributes(hidden, FileAttributes.Hidden);

        var limited = CallMcpTool("awaf_search_files", $"{{\"root\":{JsonString(ws.Root)},\"query\":\"item\",\"max_results\":2}}");
        Assert.False(limited.IsError);
        Assert.Equal(2, limited.Data.GetProperty("hits").GetArrayLength());
        Assert.True(limited.Data.GetProperty("truncated").GetBoolean());

        var hiddenExcluded = CallMcpTool("awaf_search_files", $"{{\"root\":{JsonString(ws.Root)},\"query\":\"secret\"}}");
        Assert.False(hiddenExcluded.IsError);
        Assert.Equal(0, hiddenExcluded.Data.GetProperty("hits").GetArrayLength());

        var hiddenIncluded = CallMcpTool("awaf_search_files", $"{{\"root\":{JsonString(ws.Root)},\"query\":\"secret\",\"include_hidden\":true}}");
        Assert.False(hiddenIncluded.IsError);
        Assert.Equal(1, hiddenIncluded.Data.GetProperty("hits").GetArrayLength());
    }

    [Fact]
    public void SearchFiles_MissingRootOrEmptyQueryReturnsToolError()
    {
        using var ws = new TempWorkspace("mcp-search-err");
        var missing = CallMcpTool("awaf_search_files", $"{{\"root\":{JsonString(ws.PathOf("nope"))},\"query\":\"a\"}}");
        Assert.True(missing.IsError);
        Assert.Contains("error", missing.Text);

        var empty = CallMcpTool("awaf_search_files", $"{{\"root\":{JsonString(ws.Root)},\"query\":\"   \"}}");
        Assert.True(empty.IsError);
    }

    [Fact]
    public void FileInfo_ReportsMetadataAndSha256()
    {
        using var ws = new TempWorkspace("mcp-info");
        byte[] bytes = s_utf8.GetBytes("hello awaf");
        string file = ws.WriteBytes("data.bin", bytes);

        var plain = CallMcpTool("awaf_file_info", $"{{\"path\":{JsonString(file)}}}");
        Assert.False(plain.IsError);
        Assert.True(plain.Data.GetProperty("exists").GetBoolean());
        Assert.False(plain.Data.GetProperty("isDirectory").GetBoolean());
        Assert.Equal(bytes.Length, plain.Data.GetProperty("size").GetInt64());
        Assert.Equal(JsonValueKind.Null, plain.Data.GetProperty("hash").ValueKind);
        Assert.Equal("Other", plain.Data.GetProperty("kind").GetString());
        Assert.Equal(".bin", plain.Data.GetProperty("extension").GetString());
        Assert.Equal(JsonValueKind.Array, plain.Data.GetProperty("attributes").ValueKind);
        Assert.False(string.IsNullOrWhiteSpace(plain.Data.GetProperty("created").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(plain.Data.GetProperty("modified").GetString()));

        var hashed = CallMcpTool("awaf_file_info", $"{{\"path\":{JsonString(file)},\"hash\":true}}");
        Assert.False(hashed.IsError);
        string expected = Convert.ToHexStringLower(SHA256.HashData(bytes));
        Assert.Equal(expected, hashed.Data.GetProperty("hash").GetString());
        Assert.Equal("SHA-256", hashed.Data.GetProperty("hashAlgorithm").GetString());

        var dir = CallMcpTool("awaf_file_info", $"{{\"path\":{JsonString(ws.Root)}}}");
        Assert.False(dir.IsError);
        Assert.True(dir.Data.GetProperty("isDirectory").GetBoolean());

        var missing = CallMcpTool("awaf_file_info", $"{{\"path\":{JsonString(ws.PathOf("missing.txt"))}}}");
        Assert.True(missing.IsError);
        Assert.False(missing.Data.GetProperty("exists").GetBoolean());
    }

    [Fact]
    public void FileInfo_HashOnDirectoryReturnsToolError()
    {
        using var ws = new TempWorkspace("mcp-info-dir");
        var result = CallMcpTool("awaf_file_info", $"{{\"path\":{JsonString(ws.Root)},\"hash\":true}}");
        Assert.True(result.IsError);
        Assert.Contains("error", result.Text);
    }

    [Fact]
    public void ReadText_ReturnsTextAndTruncatesByChars()
    {
        using var ws = new TempWorkspace("mcp-read");
        string file = ws.Write("note.txt", "abcdefghij");

        var full = CallMcpTool("awaf_read_text", $"{{\"path\":{JsonString(file)}}}");
        Assert.False(full.IsError);
        Assert.Equal("abcdefghij", full.Data.GetProperty("text").GetString());
        Assert.False(full.Data.GetProperty("truncated").GetBoolean());
        Assert.Equal(10, full.Data.GetProperty("byteCount").GetInt64());
        Assert.Equal(10, full.Data.GetProperty("bytesRead").GetInt32());

        var cut = CallMcpTool("awaf_read_text", $"{{\"path\":{JsonString(file)},\"max_chars\":4}}");
        Assert.False(cut.IsError);
        Assert.Equal("abcd", cut.Data.GetProperty("text").GetString());
        Assert.True(cut.Data.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public void ReadText_CapsBytesAndHandlesUtf8TailSafely()
    {
        using var ws = new TempWorkspace("mcp-read-bytes");
        string ascii = ws.Write("big.txt", new string('x', 70000));
        var asciiResult = CallMcpTool("awaf_read_text", $"{{\"path\":{JsonString(ascii)},\"max_chars\":16000}}");
        Assert.False(asciiResult.IsError);
        Assert.True(asciiResult.Data.GetProperty("truncated").GetBoolean());
        Assert.Equal(70000, asciiResult.Data.GetProperty("byteCount").GetInt64());
        Assert.Equal(LocalTools.MaxReadTextBytes, asciiResult.Data.GetProperty("bytesRead").GetInt32());
        Assert.Equal(16000, asciiResult.Data.GetProperty("text").GetString()!.Length);

        // 3-byte characters make a 64 KB cutoff land inside a UTF-8 sequence; the tool must trim it cleanly.
        string multi = ws.Write("multi.txt", new string('你', 30000));
        var multiResult = CallMcpTool("awaf_read_text", $"{{\"path\":{JsonString(multi)},\"max_chars\":16000}}");
        Assert.False(multiResult.IsError);
        Assert.True(multiResult.Data.GetProperty("truncated").GetBoolean());
        Assert.Equal(16000, multiResult.Data.GetProperty("text").GetString()!.Length);
        Assert.DoesNotContain('\uFFFD', multiResult.Data.GetProperty("text").GetString()!);
    }

    [Fact]
    public void ReadText_HandlesUtf8BomAndUtf16()
    {
        using var ws = new TempWorkspace("mcp-read-bom");
        string utf8Bom = ws.WriteBytes("bom.txt", [0xEF, 0xBB, 0xBF, .. s_utf8.GetBytes("你好ABC")]);
        var bomResult = CallMcpTool("awaf_read_text", $"{{\"path\":{JsonString(utf8Bom)}}}");
        Assert.False(bomResult.IsError);
        Assert.Equal("你好ABC", bomResult.Data.GetProperty("text").GetString());
        Assert.Equal("utf-8-bom", bomResult.Data.GetProperty("encoding").GetString());

        byte[] utf16 = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("hello utf16")];
        string utf16File = ws.WriteBytes("utf16.txt", utf16);
        var utf16Result = CallMcpTool("awaf_read_text", $"{{\"path\":{JsonString(utf16File)}}}");
        Assert.False(utf16Result.IsError);
        Assert.Equal("hello utf16", utf16Result.Data.GetProperty("text").GetString());
        Assert.Equal("utf-16-le", utf16Result.Data.GetProperty("encoding").GetString());
    }

    [Fact]
    public void ReadText_RejectsBinaryDirectoriesAndArchives()
    {
        using var ws = new TempWorkspace("mcp-read-reject");
        string binary = ws.WriteBytes("binary.txt", [0x89, 0x50, 0x4E, 0x47, 0x00, 0x01, 0x02]);
        var binResult = CallMcpTool("awaf_read_text", $"{{\"path\":{JsonString(binary)}}}");
        Assert.True(binResult.IsError);
        Assert.Contains("error", binResult.Text);

        string invalid = ws.WriteBytes("data.bin", [0xFF, 0xFF, 0xFF]);
        var invalidResult = CallMcpTool("awaf_read_text", $"{{\"path\":{JsonString(invalid)}}}");
        Assert.True(invalidResult.IsError);

        var dirResult = CallMcpTool("awaf_read_text", $"{{\"path\":{JsonString(ws.Root)}}}");
        Assert.True(dirResult.IsError);

        string zip = CreateZip(ws.PathOf("archive.zip"), ("a.txt", "hello"));
        var zipResult = CallMcpTool("awaf_read_text", $"{{\"path\":{JsonString(zip)}}}");
        Assert.True(zipResult.IsError);

        var missing = CallMcpTool("awaf_read_text", $"{{\"path\":{JsonString(ws.PathOf("missing.txt"))}}}");
        Assert.True(missing.IsError);
    }

    [Fact]
    public void ListArchive_ZipReportsEntriesAndSizes()
    {
        using var ws = new TempWorkspace("mcp-zip");
        string zip = CreateZip(ws.PathOf("sample.zip"), ("dir/", ""), ("dir/a.txt", "hello world"), ("b.bin", new string('z', 200)));

        var result = CallMcpTool("awaf_list_archive", $"{{\"path\":{JsonString(zip)}}}");
        Assert.False(result.IsError);
        Assert.Equal("zip", result.Data.GetProperty("format").GetString());
        Assert.Equal(3, result.Data.GetProperty("totalEntries").GetInt32());
        Assert.Equal(2, result.Data.GetProperty("fileCount").GetInt32());
        Assert.Equal(1, result.Data.GetProperty("directoryCount").GetInt32());
        Assert.Equal(211, result.Data.GetProperty("totalUncompressedBytes").GetInt64());
        Assert.True(result.Data.GetProperty("totalCompressedBytes").GetInt64() > 0);
        Assert.True(result.Data.GetProperty("compressionRatio").GetDouble() > 0);
        Assert.False(result.Data.GetProperty("truncated").GetBoolean());
        JsonElement entries = result.Data.GetProperty("entries");
        Assert.Equal(3, entries.GetArrayLength());
        JsonElement dir = entries.EnumerateArray().First(e => e.GetProperty("name").GetString() == "dir/");
        Assert.True(dir.GetProperty("isDirectory").GetBoolean());
        JsonElement file = entries.EnumerateArray().First(e => e.GetProperty("name").GetString() == "dir/a.txt");
        Assert.Equal(11, file.GetProperty("size").GetInt64());
        Assert.False(file.GetProperty("isDirectory").GetBoolean());

        var limited = CallMcpTool("awaf_list_archive", $"{{\"path\":{JsonString(zip)},\"limit\":1}}");
        Assert.False(limited.IsError);
        Assert.Equal(1, limited.Data.GetProperty("entries").GetArrayLength());
        Assert.Equal(3, limited.Data.GetProperty("totalEntries").GetInt32());
        Assert.True(limited.Data.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public void ListArchive_TarAndTgzReportEntries()
    {
        using var ws = new TempWorkspace("mcp-tar");
        string tar = CreateTar(ws.PathOf("sample.tar"), false, ("folder/", "", true), ("folder/a.txt", "abc", false), ("b.txt", "hello", false));
        var tarResult = CallMcpTool("awaf_list_archive", $"{{\"path\":{JsonString(tar)}}}");
        Assert.False(tarResult.IsError);
        Assert.Equal("tar", tarResult.Data.GetProperty("format").GetString());
        Assert.Equal(3, tarResult.Data.GetProperty("totalEntries").GetInt32());
        Assert.Equal(2, tarResult.Data.GetProperty("fileCount").GetInt32());
        Assert.Equal(1, tarResult.Data.GetProperty("directoryCount").GetInt32());
        Assert.Equal(8, tarResult.Data.GetProperty("totalUncompressedBytes").GetInt64());

        string tgz = CreateTar(ws.PathOf("sample.tar.gz"), true, ("folder/", "", true), ("folder/a.txt", "abc", false));
        var tgzResult = CallMcpTool("awaf_list_archive", $"{{\"path\":{JsonString(tgz)}}}");
        Assert.False(tgzResult.IsError);
        Assert.Equal("tar.gz", tgzResult.Data.GetProperty("format").GetString());
        Assert.Equal(2, tgzResult.Data.GetProperty("totalEntries").GetInt32());
        Assert.Equal(1, tgzResult.Data.GetProperty("fileCount").GetInt32());
        Assert.Equal(1, tgzResult.Data.GetProperty("directoryCount").GetInt32());
    }

    [Fact]
    public void ListArchive_GzAndCorruptArchivesReturnCleanResults()
    {
        using var ws = new TempWorkspace("mcp-gz");
        string gz = CreateGz(ws.PathOf("note.txt.gz"), s_utf8.GetBytes("hello gz"));
        var gzResult = CallMcpTool("awaf_list_archive", $"{{\"path\":{JsonString(gz)}}}");
        Assert.False(gzResult.IsError);
        Assert.Equal("gzip", gzResult.Data.GetProperty("format").GetString());
        Assert.Equal(1, gzResult.Data.GetProperty("totalEntries").GetInt32());
        JsonElement entry = gzResult.Data.GetProperty("entries")[0];
        Assert.Equal("note.txt", entry.GetProperty("name").GetString());
        Assert.Equal(8, entry.GetProperty("size").GetInt64());

        string badZip = ws.Write("bad.zip", "this is not a zip archive");
        var badZipResult = CallMcpTool("awaf_list_archive", $"{{\"path\":{JsonString(badZip)}}}");
        Assert.True(badZipResult.IsError);
        Assert.Contains("error", badZipResult.Text);

        string badGz = ws.Write("bad.gz", "this is not gzip");
        var badGzResult = CallMcpTool("awaf_list_archive", $"{{\"path\":{JsonString(badGz)}}}");
        Assert.True(badGzResult.IsError);

        string badTar = ws.Write("bad.tar", new string('x', 1024));
        var badTarResult = CallMcpTool("awaf_list_archive", $"{{\"path\":{JsonString(badTar)}}}");
        Assert.True(badTarResult.IsError);

        var missing = CallMcpTool("awaf_list_archive", $"{{\"path\":{JsonString(ws.PathOf("missing.zip"))}}}");
        Assert.True(missing.IsError);
    }

    [Fact]
    public void ArchiveService_ListEnforcesMaxEntryBound()
    {
        using var ws = new TempWorkspace("archive-bound");
        string zip = CreateZip(ws.PathOf("many.zip"), ("a.txt", "a"), ("b.txt", "b"), ("c.txt", "c"));
        ArchiveListResult bounded = ArchiveService.List(zip, limit: 10, maxEntries: 1);
        Assert.False(bounded.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(bounded.Error));
        Assert.Contains("上限", bounded.Error!);
    }

    // ---- JSON-RPC errors & robustness -----------------------------------------------------------

    [Fact]
    public void ToolsCall_UnknownToolAndBadArgumentsReturnIsError()
    {
        var unknown = CallMcpTool("awaf_not_a_tool", "{}");
        Assert.True(unknown.IsError);
        Assert.Contains("error", unknown.Text);

        var wrongType = CallMcpTool("awaf_list_directory", "{\"path\":123}");
        Assert.True(wrongType.IsError);
        Assert.Contains("path", wrongType.Text);

        var badLimit = CallMcpTool("awaf_list_directory", "{\"path\":\"C:\\\\\",\"limit\":\"ten\"}");
        Assert.True(badLimit.IsError);

        var badBool = CallMcpTool("awaf_file_info", "{\"path\":\"C:\\\\\",\"hash\":\"yes\"}");
        Assert.True(badBool.IsError);
    }

    [Fact]
    public void JsonRpc_MalformedAndInvalidRequestsReturnStandardErrors()
    {
        var malformed = RunMcpLines("{not json");
        Assert.Single(malformed.Messages);
        Assert.Equal(-32700, malformed.Messages[0].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(JsonValueKind.Null, malformed.Messages[0].GetProperty("id").ValueKind);

        var notObject = RunMcpLines("[1,2,3]");
        Assert.Equal(-32600, notObject.Messages[0].GetProperty("error").GetProperty("code").GetInt32());

        var badVersion = RunMcpLines("{\"jsonrpc\":\"1.0\",\"id\":9,\"method\":\"ping\"}");
        Assert.Equal(-32600, badVersion.Messages[0].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(9, badVersion.Messages[0].GetProperty("id").GetInt32());

        var noMethod = RunMcpLines("{\"jsonrpc\":\"2.0\",\"id\":3}");
        Assert.Equal(-32600, noMethod.Messages[0].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(3, noMethod.Messages[0].GetProperty("id").GetInt32());
    }

    [Fact]
    public void JsonRpc_UnknownMethodAndInvalidParamsReturnErrors()
    {
        var unknown = RunMcpLines(Request("does/not/exist", "\"u1\""));
        Assert.Single(unknown.Messages);
        Assert.Equal(-32601, unknown.Messages[0].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal("u1", unknown.Messages[0].GetProperty("id").GetString());

        var missingParams = RunMcpLines(Request("tools/call", "5"));
        Assert.Equal(-32602, missingParams.Messages[0].GetProperty("error").GetProperty("code").GetInt32());

        var missingName = RunMcpLines(Request("tools/call", "6", "{}"));
        Assert.Equal(-32602, missingName.Messages[0].GetProperty("error").GetProperty("code").GetInt32());

        var badArguments = RunMcpLines(Request("tools/call", "7", "{\"name\":\"awaf_file_info\",\"arguments\":[1]}"));
        Assert.Equal(-32602, badArguments.Messages[0].GetProperty("error").GetProperty("code").GetInt32());

        var badInit = RunMcpLines(Request("initialize", "8", "[]"));
        Assert.Equal(-32602, badInit.Messages[0].GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public void Mcp_ReportsOversizedLineAndContinuesWithNextRequest()
    {
        string huge = new string('x', LocalMcpServer.MaxLineChars + 50);
        string input = huge + "\n" + Request("ping", "11") + "\n";
        var run = RunMcp(input);
        Assert.Equal(2, run.Messages.Count);
        Assert.Equal(-32700, run.Messages[0].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(JsonValueKind.Null, run.Messages[0].GetProperty("id").ValueKind);
        Assert.Equal(11, run.Messages[1].GetProperty("id").GetInt32());
    }

    [Fact]
    public void Mcp_IgnoresBlankLinesAndHandlesEofCleanly()
    {
        string input = "\n\n   \n" + Request("ping", "1") + "\n\n";
        var run = RunMcp(input);
        Assert.Equal(0, run.Exit);
        Assert.Single(run.Messages);
        Assert.Equal(1, run.Messages[0].GetProperty("id").GetInt32());

        var empty = RunMcp("");
        Assert.Equal(0, empty.Exit);
        Assert.Empty(empty.Messages);
    }

    // ---- CLI ------------------------------------------------------------------------------------

    [Fact]
    public void Cli_NoArgsAndHelpPrintUsageAndReturnTwo()
    {
        var noArgs = RunCli();
        Assert.Equal(2, noArgs.Exit);
        Assert.Contains("用法", noArgs.Err);
        Assert.Equal("", noArgs.Out);

        var help = RunCli("--help");
        Assert.Equal(2, help.Exit);
        Assert.Contains("--mcp", help.Out);
        Assert.Contains("search", help.Out);

        var unknown = RunCli("frobnicate");
        Assert.Equal(2, unknown.Exit);
        Assert.Contains("未知命令", unknown.Err);
    }

    [Fact]
    public void Cli_ListHumanAndJsonSupportSpacesHiddenAndLimit()
    {
        using var ws = new TempWorkspace("cli-list");
        string dir = ws.Dir("My Folder");
        File.WriteAllText(Path.Combine(dir, "alpha note.txt"), "hello", s_utf8);
        File.WriteAllText(Path.Combine(dir, "beta note.txt"), "hello", s_utf8);
        string hidden = Path.Combine(dir, "hidden note.txt");
        File.WriteAllText(hidden, "hello", s_utf8);
        File.SetAttributes(hidden, FileAttributes.Hidden);

        var human = RunCli("list", dir);
        Assert.Equal(0, human.Exit);
        Assert.Equal("", human.Err);
        Assert.Contains("目录：", human.Out);
        Assert.Contains("alpha note.txt", human.Out);
        Assert.DoesNotContain("hidden note.txt", human.Out);

        var json = RunCli("--json", "list", dir, "--hidden", "--limit", "2");
        Assert.Equal(0, json.Exit);
        Assert.Equal("", json.Err);
        using var doc = JsonDocument.Parse(json.Out.Trim());
        Assert.Equal(3, doc.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(2, doc.RootElement.GetProperty("shown").GetInt32());
        Assert.True(doc.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal(2, doc.RootElement.GetProperty("entries").GetArrayLength());
        Assert.Equal(dir, doc.RootElement.GetProperty("path").GetString());
    }

    [Fact]
    public void Cli_SearchHumanAndJsonSupportSpacesSmartFiltersAndMultiWordQueries()
    {
        using var ws = new TempWorkspace("cli-search");
        string dir = ws.Dir("Search Root");
        File.WriteAllText(Path.Combine(dir, "alpha report.cs"), "class A {}", s_utf8);
        File.WriteAllText(Path.Combine(dir, "alpha report.txt"), "hello", s_utf8);
        string sub = Directory.CreateDirectory(Path.Combine(dir, "nested one")).FullName;
        File.WriteAllText(Path.Combine(sub, "deep alpha report.cs"), "class B {}", s_utf8);

        var json = RunCli("search", dir, "alpha", "report", "ext:cs", "--max", "10", "--json");
        Assert.Equal(0, json.Exit);
        Assert.Equal("", json.Err);
        using var doc = JsonDocument.Parse(json.Out.Trim());
        Assert.Equal("alpha report ext:cs", doc.RootElement.GetProperty("query").GetString());
        Assert.Equal(2, doc.RootElement.GetProperty("hits").GetArrayLength());
        Assert.False(doc.RootElement.GetProperty("truncated").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("directoriesScanned").GetInt32() >= 2);
        var folders = doc.RootElement.GetProperty("hits").EnumerateArray().Select(h => h.GetProperty("relativeFolder").GetString()).ToList();
        Assert.Contains("", folders);
        Assert.Contains("nested one", folders);

        var human = RunCli("search", dir, "alpha", "report");
        Assert.Equal(0, human.Exit);
        Assert.Contains("搜索：", human.Out);
        Assert.Contains("alpha report.cs", human.Out);

        var missingQuery = RunCli("search", dir);
        Assert.Equal(2, missingQuery.Exit);
    }

    [Fact]
    public void Cli_InfoAndReadSupportHumanAndJsonModes()
    {
        using var ws = new TempWorkspace("cli-info-read");
        byte[] bytes = s_utf8.GetBytes("0123456789");
        string file = ws.WriteBytes("note.txt", bytes);

        var infoHuman = RunCli("info", file, "--hash");
        Assert.Equal(0, infoHuman.Exit);
        Assert.Contains("文件信息：", infoHuman.Out);
        Assert.Contains(Convert.ToHexStringLower(SHA256.HashData(bytes)), infoHuman.Out);

        var infoJson = RunCli("info", file, "--hash", "--json");
        Assert.Equal(0, infoJson.Exit);
        using (var doc = JsonDocument.Parse(infoJson.Out.Trim()))
        {
            Assert.True(doc.RootElement.GetProperty("exists").GetBoolean());
            Assert.Equal(bytes.Length, doc.RootElement.GetProperty("size").GetInt64());
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), doc.RootElement.GetProperty("hash").GetString());
        }

        var readHuman = RunCli("read", file, "--max-chars", "4");
        Assert.Equal(0, readHuman.Exit);
        Assert.Contains("文本内容：", readHuman.Out);
        Assert.Contains("0123", readHuman.Out);
        Assert.DoesNotContain("456789", readHuman.Out);

        var readJson = RunCli("--json", "read", file, "--max-chars=6");
        Assert.Equal(0, readJson.Exit);
        using (var doc = JsonDocument.Parse(readJson.Out.Trim()))
        {
            Assert.Equal("012345", doc.RootElement.GetProperty("text").GetString());
            Assert.True(doc.RootElement.GetProperty("truncated").GetBoolean());
            Assert.Equal(10, doc.RootElement.GetProperty("byteCount").GetInt64());
        }
    }

    [Fact]
    public void Cli_ArchiveSupportsHumanAndJsonModes()
    {
        using var ws = new TempWorkspace("cli-archive");
        string zip = CreateZip(ws.PathOf("My Archive.zip"), ("dir/", ""), ("dir/a.txt", "hello"));

        var human = RunCli("archive", zip);
        Assert.Equal(0, human.Exit);
        Assert.Contains("压缩包：", human.Out);
        Assert.Contains("dir/a.txt", human.Out);

        var json = RunCli("archive", zip, "--limit", "1", "--json");
        Assert.Equal(0, json.Exit);
        using var doc = JsonDocument.Parse(json.Out.Trim());
        Assert.Equal("zip", doc.RootElement.GetProperty("format").GetString());
        Assert.Equal(2, doc.RootElement.GetProperty("totalEntries").GetInt32());
        Assert.Equal(1, doc.RootElement.GetProperty("entries").GetArrayLength());
        Assert.True(doc.RootElement.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public void Cli_ErrorsGoToStderrWithNonZeroExitAndJsonErrorDocument()
    {
        using var ws = new TempWorkspace("cli-errors");
        var missing = RunCli("list", ws.PathOf("missing"));
        Assert.Equal(1, missing.Exit);
        Assert.Equal("", missing.Out);
        Assert.Contains("错误：", missing.Err);

        var missingJson = RunCli("list", ws.PathOf("missing"), "--json");
        Assert.Equal(1, missingJson.Exit);
        Assert.Contains("错误：", missingJson.Err);
        using (var doc = JsonDocument.Parse(missingJson.Out.Trim()))
        {
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("error").GetString()));
        }

        var badOption = RunCli("list", ws.Root, "--limit", "abc");
        Assert.Equal(2, badOption.Exit);
        Assert.Contains("正整数", badOption.Err);

        var usageJson = RunCli("list", "--json");
        Assert.Equal(2, usageJson.Exit);
        using (var doc = JsonDocument.Parse(usageJson.Out.Trim()))
        {
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("error").GetString()));
        }

        string binary = ws.WriteBytes("bad.txt", [0x00, 0x01, 0x02]);
        var readError = RunCli("read", binary);
        Assert.Equal(1, readError.Exit);
        Assert.Contains("错误：", readError.Err);
    }

    [Fact]
    public void Cli_SupportsEqualsOptionsAndDoubleDashPositionals()
    {
        using var ws = new TempWorkspace("cli-options");
        ws.Write("one.txt", "hello");
        ws.Write("two.txt", "hello");
        ws.Write("-dash.txt", "hello");

        var equals = RunCli("list", ws.Root, "--limit=1", "--json");
        Assert.Equal(0, equals.Exit);
        using (var doc = JsonDocument.Parse(equals.Out.Trim()))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("shown").GetInt32());
            Assert.True(doc.RootElement.GetProperty("truncated").GetBoolean());
        }

        var dashQuery = RunCli("search", ws.Root, "--", "-dash", "--json");
        Assert.Equal(0, dashQuery.Exit);
        using (var doc = JsonDocument.Parse(dashQuery.Out.Trim()))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("hits").GetArrayLength());
            Assert.Equal("-dash.txt", doc.RootElement.GetProperty("hits")[0].GetProperty("name").GetString());
        }
    }

    // ---- Static integration checks --------------------------------------------------------------

    [Fact]
    public void Core_LocalInteropSourcesContainNoNetworkOrSocketCode()
    {
        string core = Path.Combine(RepoRoot(), "src", "Awaf.Core");
        string[] files = ["LocalTools.cs", "LocalMcpServer.cs", "LocalCli.cs"];
        string[] forbidden = ["System.Net", "System.Net.Sockets", "TcpListener", "TcpClient", "UdpClient", "HttpListener", "WebSocket", "HttpClient", "NetworkStream", "Dns."];
        foreach (string file in files)
        {
            string text = File.ReadAllText(Path.Combine(core, file));
            foreach (string token in forbidden)
            {
                Assert.DoesNotContain(token, text, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void Program_WiresMcpAndCliBeforeUiStore()
    {
        string program = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Awaf.App", "Program.cs"));
        int applyUpdate = program.IndexOf("RunApplyUpdate", StringComparison.Ordinal);
        int mcp = program.IndexOf("\"--mcp\"", StringComparison.Ordinal);
        int cli = program.IndexOf("\"--cli\"", StringComparison.Ordinal);
        int store = program.IndexOf("new AwafStore(", StringComparison.Ordinal);
        Assert.True(applyUpdate >= 0);
        Assert.True(mcp > applyUpdate);
        Assert.True(cli > mcp);
        Assert.True(store > cli);
    }
}
