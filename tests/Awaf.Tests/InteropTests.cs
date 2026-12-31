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
    public void ToolsList_ReturnsAllToolsWithSchemas()
    {
        var run = RunMcp(Request("tools/list", "7") + "\n");
        Assert.Single(run.Messages);
        JsonElement tools = run.Messages[0].GetProperty("result").GetProperty("tools");
        Assert.Equal(14, tools.GetArrayLength());
        string[] expected = ["awaf_list_directory", "awaf_search_files", "awaf_global_search", "awaf_search_content", "awaf_file_info", "awaf_read_text", "awaf_list_archive",
            "awaf_create_folder", "awaf_create_file", "awaf_write_text", "awaf_copy", "awaf_move", "awaf_rename", "awaf_delete"];
        var names = new List<string>();
        var byName = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (JsonElement tool in tools.EnumerateArray())
        {
            string name = tool.GetProperty("name").GetString()!;
            names.Add(name);
            byName[name] = tool;
            Assert.False(string.IsNullOrWhiteSpace(tool.GetProperty("description").GetString()));
            JsonElement schema = tool.GetProperty("inputSchema");
            Assert.Equal("object", schema.GetProperty("type").GetString());
            Assert.Equal(JsonValueKind.Object, schema.GetProperty("properties").ValueKind);
            Assert.True(schema.GetProperty("required").GetArrayLength() >= 1);
        }
        Assert.Equal(expected, names);

        JsonElement searchProps = byName["awaf_search_files"].GetProperty("inputSchema").GetProperty("properties");
        Assert.Equal("boolean", searchProps.GetProperty("use_index").GetProperty("type").GetString());
        Assert.False(searchProps.GetProperty("use_index").GetProperty("default").GetBoolean());

        JsonElement global = byName["awaf_global_search"].GetProperty("inputSchema");
        JsonElement globalProps = global.GetProperty("properties");
        string[] required = global.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal(["query"], required);
        Assert.Equal("string", globalProps.GetProperty("query").GetProperty("type").GetString());
        Assert.Equal("array", globalProps.GetProperty("roots").GetProperty("type").GetString());
        Assert.Equal("string", globalProps.GetProperty("roots").GetProperty("items").GetProperty("type").GetString());
        Assert.Equal(1, globalProps.GetProperty("roots").GetProperty("minItems").GetInt32());
        Assert.Equal(LocalTools.MaxGlobalRoots, globalProps.GetProperty("roots").GetProperty("maxItems").GetInt32());
        Assert.Equal("integer", globalProps.GetProperty("max_results").GetProperty("type").GetString());
        Assert.Equal(LocalTools.MaxSearchMaxResults, globalProps.GetProperty("max_results").GetProperty("maximum").GetInt32());
        Assert.Equal(LocalTools.DefaultSearchMaxResults, globalProps.GetProperty("max_results").GetProperty("default").GetInt32());
        Assert.Equal("boolean", globalProps.GetProperty("include_hidden").GetProperty("type").GetString());
        Assert.Equal("boolean", globalProps.GetProperty("use_index").GetProperty("type").GetString());
        Assert.True(globalProps.GetProperty("use_index").GetProperty("default").GetBoolean());

        JsonElement content = byName["awaf_search_content"].GetProperty("inputSchema");
        JsonElement contentProps = content.GetProperty("properties");
        string[] contentRequired = content.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal(["query"], contentRequired);
        Assert.Equal("string", contentProps.GetProperty("query").GetProperty("type").GetString());
        Assert.Equal("array", contentProps.GetProperty("roots").GetProperty("type").GetString());
        Assert.Equal("string", contentProps.GetProperty("roots").GetProperty("items").GetProperty("type").GetString());
        Assert.Equal(1, contentProps.GetProperty("roots").GetProperty("minItems").GetInt32());
        Assert.Equal(LocalTools.MaxGlobalRoots, contentProps.GetProperty("roots").GetProperty("maxItems").GetInt32());
        Assert.Equal("integer", contentProps.GetProperty("max_results").GetProperty("type").GetString());
        Assert.Equal(1, contentProps.GetProperty("max_results").GetProperty("minimum").GetInt32());
        Assert.Equal(LocalTools.MaxContentMaxResults, contentProps.GetProperty("max_results").GetProperty("maximum").GetInt32());
        Assert.Equal(LocalTools.DefaultContentMaxResults, contentProps.GetProperty("max_results").GetProperty("default").GetInt32());
        Assert.Equal("integer", contentProps.GetProperty("max_hits_per_file").GetProperty("type").GetString());
        Assert.Equal(1, contentProps.GetProperty("max_hits_per_file").GetProperty("minimum").GetInt32());
        Assert.Equal(LocalTools.MaxContentMaxHitsPerFile, contentProps.GetProperty("max_hits_per_file").GetProperty("maximum").GetInt32());
        Assert.Equal(LocalTools.DefaultContentMaxHitsPerFile, contentProps.GetProperty("max_hits_per_file").GetProperty("default").GetInt32());
        Assert.False(content.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal("boolean", contentProps.GetProperty("include_hidden").GetProperty("type").GetString());
        Assert.False(contentProps.GetProperty("include_hidden").GetProperty("default").GetBoolean());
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
    public void GlobalSearch_Mcp_MergesRootsDedupesSortsAndFilters()
    {
        using var ws = new TempWorkspace("mcp-global");
        string rootA = ws.Dir("rootA");
        string rootB = ws.Dir("rootB");
        ws.Write("rootA/report.txt", "hello");
        ws.Write("rootA/sub/alpha-report.cs", "class A {}");
        ws.Write("rootA/alpha-only.txt", "hello");
        string hidden = ws.Write("rootA/secret-report.txt", "hello");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        ws.Write("rootB/report.txt", "hello");
        ws.Write("rootB/nested/report.md", "# report");

        string rootsJson = $"[{JsonString(rootA)},{JsonString(rootB)}]";
        string indexFileA = FilenameIndex.FilePathForRoot(rootA, null);
        string indexFileB = FilenameIndex.FilePathForRoot(rootB, null);
        bool indexAExisted = File.Exists(indexFileA);
        bool indexBExisted = File.Exists(indexFileB);

        var call = CallMcpTool("awaf_global_search", $"{{\"query\":\"report\",\"roots\":{rootsJson}}}");
        Assert.False(call.IsError, call.Text);
        JsonElement data = call.Data;
        Assert.Equal("report", data.GetProperty("query").GetString());
        Assert.Equal(2, data.GetProperty("roots").GetArrayLength());
        Assert.Equal(0, data.GetProperty("indexed").GetArrayLength());
        Assert.Equal(0, data.GetProperty("rootErrors").GetArrayLength());
        Assert.Equal(2, data.GetProperty("rootStatuses").GetArrayLength());
        foreach (JsonElement status in data.GetProperty("rootStatuses").EnumerateArray())
        {
            Assert.False(status.GetProperty("indexed").GetBoolean());
            Assert.Equal(JsonValueKind.Null, status.GetProperty("error").ValueKind);
        }
        Assert.False(data.GetProperty("truncated").GetBoolean());
        Assert.True(data.GetProperty("elapsedMs").GetDouble() >= 0);
        JsonElement hits = data.GetProperty("hits");
        Assert.Equal(4, hits.GetArrayLength());
        Assert.Equal(["report.txt", "report.txt", "report.md", "alpha-report.cs"],
            hits.EnumerateArray().Select(h => h.GetProperty("name").GetString() ?? "").ToArray());
        Assert.Equal(["rootA", "rootB", "rootB", "rootA"],
            hits.EnumerateArray().Select(h => Path.GetFileName(h.GetProperty("root").GetString() ?? "")).ToArray());
        Assert.Equal([1, 1, 1, 2], hits.EnumerateArray().Select(h => h.GetProperty("score").GetInt32()).ToArray());
        foreach (JsonElement hit in hits.EnumerateArray())
        {
            Assert.False(hit.GetProperty("indexed").GetBoolean());
            Assert.False(string.IsNullOrWhiteSpace(hit.GetProperty("path").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(hit.GetProperty("modified").GetString()));
        }
        Assert.Equal("hello", File.ReadAllText(hits[0].GetProperty("path").GetString()!));

        // Duplicate/overlapping roots are deduplicated: same full path appears only once (first root wins).
        string overlapRoots = $"[{JsonString(rootA)},{JsonString(ws.Root)}]";
        var overlap = CallMcpTool("awaf_global_search", $"{{\"query\":\"alpha report\",\"roots\":{overlapRoots}}}");
        Assert.False(overlap.IsError, overlap.Text);
        Assert.Equal(2, overlap.Data.GetProperty("roots").GetArrayLength());
        JsonElement overlapHits = overlap.Data.GetProperty("hits");
        Assert.Equal(1, overlapHits.GetArrayLength());
        Assert.Equal(Path.Combine(rootA, "sub", "alpha-report.cs"), overlapHits[0].GetProperty("path").GetString());
        Assert.Equal("sub", overlapHits[0].GetProperty("relativeFolder").GetString());

        // Smart filters apply across roots.
        var filtered = CallMcpTool("awaf_global_search", $"{{\"query\":\"report ext:cs\",\"roots\":{rootsJson},\"max_results\":10}}");
        Assert.False(filtered.IsError, filtered.Text);
        Assert.Equal(1, filtered.Data.GetProperty("hits").GetArrayLength());
        Assert.Equal("alpha-report.cs", filtered.Data.GetProperty("hits")[0].GetProperty("name").GetString());
        Assert.Equal("Code", filtered.Data.GetProperty("hits")[0].GetProperty("kind").GetString());
        Assert.False(string.IsNullOrEmpty(filtered.Data.GetProperty("filterSummary").GetString()));

        // Hidden items require include_hidden.
        var withoutHidden = CallMcpTool("awaf_global_search", $"{{\"query\":\"secret\",\"roots\":{rootsJson}}}");
        Assert.False(withoutHidden.IsError);
        Assert.Equal(0, withoutHidden.Data.GetProperty("hits").GetArrayLength());
        var withHidden = CallMcpTool("awaf_global_search", $"{{\"query\":\"secret\",\"roots\":{rootsJson},\"include_hidden\":true}}");
        Assert.False(withHidden.IsError);
        Assert.Equal(1, withHidden.Data.GetProperty("hits").GetArrayLength());
        Assert.Equal("secret-report.txt", withHidden.Data.GetProperty("hits")[0].GetProperty("name").GetString());

        // The MCP global search never builds or saves an index file.
        Assert.Equal(indexAExisted, File.Exists(indexFileA));
        Assert.Equal(indexBExisted, File.Exists(indexFileB));
    }

    [Fact]
    public void GlobalSearch_Mcp_MissingRootsAndBadArgumentsAreHandled()
    {
        using var ws = new TempWorkspace("mcp-global-err");
        string rootA = ws.Dir("rootA");
        ws.Write("rootA/report.txt", "hello");
        string missing = ws.PathOf("does-not-exist");
        string rootsJson = $"[{JsonString(missing)},{JsonString(rootA)}]";

        var partial = CallMcpTool("awaf_global_search", $"{{\"query\":\"report\",\"roots\":{rootsJson}}}");
        Assert.False(partial.IsError, partial.Text);
        Assert.Equal(1, partial.Data.GetProperty("hits").GetArrayLength());
        JsonElement errors = partial.Data.GetProperty("rootErrors");
        Assert.Equal(1, errors.GetArrayLength());
        Assert.Equal(missing, errors[0].GetProperty("root").GetString());
        Assert.False(string.IsNullOrWhiteSpace(errors[0].GetProperty("error").GetString()));
        JsonElement statuses = partial.Data.GetProperty("rootStatuses");
        Assert.Equal(2, statuses.GetArrayLength());
        Assert.False(string.IsNullOrWhiteSpace(statuses[0].GetProperty("error").GetString()));
        Assert.Equal(JsonValueKind.Null, statuses[1].GetProperty("error").ValueKind);

        var allMissing = CallMcpTool("awaf_global_search", $"{{\"query\":\"report\",\"roots\":[{JsonString(missing)}]}}");
        Assert.True(allMissing.IsError);
        Assert.False(string.IsNullOrWhiteSpace(allMissing.Data.GetProperty("error").GetString()));
        Assert.Equal(1, allMissing.Data.GetProperty("rootErrors").GetArrayLength());
        Assert.Equal(0, allMissing.Data.GetProperty("hits").GetArrayLength());
        Assert.False(Directory.Exists(missing));

        var missingQuery = CallMcpTool("awaf_global_search", $"{{\"roots\":{rootsJson}}}");
        Assert.True(missingQuery.IsError);
        var emptyQuery = CallMcpTool("awaf_global_search", $"{{\"query\":\"   \",\"roots\":{rootsJson}}}");
        Assert.True(emptyQuery.IsError);
        var badRoots = CallMcpTool("awaf_global_search", "{\"query\":\"a\",\"roots\":\"C:\\\\\"}");
        Assert.True(badRoots.IsError);
        Assert.Contains("roots", badRoots.Text);
        var badRootItem = CallMcpTool("awaf_global_search", "{\"query\":\"a\",\"roots\":[123]}");
        Assert.True(badRootItem.IsError);
        var badMax = CallMcpTool("awaf_global_search", $"{{\"query\":\"a\",\"roots\":{rootsJson},\"max_results\":\"ten\"}}");
        Assert.True(badMax.IsError);
        var badUseIndex = CallMcpTool("awaf_global_search", $"{{\"query\":\"a\",\"roots\":{rootsJson},\"use_index\":\"yes\"}}");
        Assert.True(badUseIndex.IsError);
        var badHidden = CallMcpTool("awaf_global_search", $"{{\"query\":\"a\",\"roots\":{rootsJson},\"include_hidden\":1}}");
        Assert.True(badHidden.IsError);
    }

    [Fact]
    public void SearchFiles_Mcp_UseIndexIsOptionalAndReadOnly()
    {
        using var ws = new TempWorkspace("mcp-search-index");
        string root = ws.Dir("root");
        ws.Write("root/alpha.txt", "hello");
        string defaultIndex = FilenameIndex.FilePathForRoot(root, null);
        bool existedBefore = File.Exists(defaultIndex);

        var direct = CallMcpTool("awaf_search_files", $"{{\"root\":{JsonString(root)},\"query\":\"alpha\"}}");
        Assert.False(direct.IsError, direct.Text);
        Assert.Equal(1, direct.Data.GetProperty("hits").GetArrayLength());
        Assert.False(direct.Data.GetProperty("indexed").GetBoolean());

        var indexed = CallMcpTool("awaf_search_files", $"{{\"root\":{JsonString(root)},\"query\":\"alpha\",\"use_index\":true}}");
        Assert.False(indexed.IsError, indexed.Text);
        Assert.Equal(1, indexed.Data.GetProperty("hits").GetArrayLength());
        Assert.False(indexed.Data.GetProperty("indexed").GetBoolean());

        var badFlag = CallMcpTool("awaf_search_files", $"{{\"root\":{JsonString(root)},\"query\":\"alpha\",\"use_index\":\"yes\"}}");
        Assert.True(badFlag.IsError);
        Assert.Equal(existedBefore, File.Exists(defaultIndex));
    }

    [Fact]
    public void GlobalSearch_FreshIndexIsReadOnly_AndStaleOrCorruptFallsBack()
    {
        using var ws = new TempWorkspace("local-global-index");
        string root = ws.Dir("root");
        ws.Write("root/indexed-doc.txt", "hello");
        ws.Write("root/sub/other-doc.cs", "class A {}");
        string indexDir = ws.Dir("index");
        var built = FilenameIndex.Build(root);
        built.Save(indexDir);
        string indexPath = FilenameIndex.FilePathForRoot(root, indexDir);
        byte[] indexBefore = File.ReadAllBytes(indexPath);
        DateTime writeBefore = File.GetLastWriteTimeUtc(indexPath);

        // Added after the snapshot: a fresh index query must not see it and must not rebuild/save.
        ws.Write("root/new-doc.txt", "new");

        var fresh = LocalTools.SearchGlobal("doc", [root], indexDirectory: indexDir);
        Assert.True(fresh.Succeeded, fresh.Error);
        Assert.Equal([root], fresh.IndexedRoots.ToArray());
        Assert.Equal(2, fresh.Hits.Count);
        Assert.Contains(fresh.Hits, h => h.Name == "indexed-doc.txt" && h.Indexed);
        Assert.Contains(fresh.Hits, h => h.Name == "other-doc.cs" && h.Indexed);
        Assert.DoesNotContain(fresh.Hits, h => h.Name == "new-doc.txt");
        Assert.Equal(indexBefore, File.ReadAllBytes(indexPath));
        Assert.Equal(writeBefore, File.GetLastWriteTimeUtc(indexPath));
        using var freshJson = JsonDocument.Parse(LocalJson.Serialize(fresh));
        JsonElement serializedFresh = freshJson.RootElement;
        Assert.Equal(1, serializedFresh.GetProperty("indexed").GetArrayLength());
        Assert.Contains(serializedFresh.GetProperty("hits").EnumerateArray(), h => h.GetProperty("indexed").GetBoolean());

        var single = LocalTools.SearchFiles(root, "doc", 100, false, useIndex: true, indexDirectory: indexDir);
        Assert.True(single.Succeeded, single.Error);
        Assert.True(single.Indexed);
        Assert.Equal(2, single.Hits.Count);
        Assert.DoesNotContain(single.Hits, h => h.Name == "new-doc.txt");
        Assert.Equal(indexBefore, File.ReadAllBytes(indexPath));

        // Stale TTL falls back to a direct scan (sees the new file) without rewriting the stale index.
        var stale = LocalTools.SearchGlobal("doc", [root], indexDirectory: indexDir, indexTtl: TimeSpan.Zero);
        Assert.True(stale.Succeeded, stale.Error);
        Assert.Empty(stale.IndexedRoots);
        Assert.Equal(3, stale.Hits.Count);
        Assert.Contains(stale.Hits, h => h.Name == "new-doc.txt" && !h.Indexed);
        Assert.All(stale.Hits, h => Assert.False(h.Indexed));
        Assert.Equal(indexBefore, File.ReadAllBytes(indexPath));
        Assert.Equal(writeBefore, File.GetLastWriteTimeUtc(indexPath));

        // Corrupt index falls back to direct scan and is left untouched (never repaired by search).
        byte[] corrupt = [1, 2, 3, 4, 5, 6, 7, 8, 9];
        IndexFileTestHelper.ReplaceFile(indexPath, corrupt);
        var afterCorrupt = LocalTools.SearchGlobal("doc", [root], indexDirectory: indexDir);
        Assert.True(afterCorrupt.Succeeded, afterCorrupt.Error);
        Assert.Empty(afterCorrupt.IndexedRoots);
        Assert.Equal(3, afterCorrupt.Hits.Count);
        Assert.Equal(corrupt, File.ReadAllBytes(indexPath));

        // use_index:false ignores even a fresh index.
        built.Save(indexDir);
        var noIndex = LocalTools.SearchGlobal("doc", [root], includeHidden: false, useIndex: false, indexDirectory: indexDir);
        Assert.True(noIndex.Succeeded, noIndex.Error);
        Assert.Empty(noIndex.IndexedRoots);
        Assert.Equal(3, noIndex.Hits.Count);
        Assert.All(noIndex.Hits, h => Assert.False(h.Indexed));
    }

    [Fact]
    public void GlobalSearch_ReadOnlyAcrossRootsDoesNotCreateIndexFiles()
    {
        using var ws = new TempWorkspace("local-global-readonly");
        string rootA = ws.Dir("rootA");
        string rootB = ws.Dir("rootB");
        ws.Write("rootA/report.txt", "hello");
        ws.Write("rootA/sub/report-notes.md", "# notes");
        ws.Write("rootB/report.cs", "class B {}");
        string indexDir = ws.PathOf("missing-index-dir");

        static string[] Snapshot(string root) =>
            Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        string[] beforeA = Snapshot(rootA);
        string[] beforeB = Snapshot(rootB);
        var mtimes = beforeA.Concat(beforeB).ToDictionary(p => p, p => File.Exists(p) ? File.GetLastWriteTimeUtc(p) : Directory.GetLastWriteTimeUtc(p));

        var result = LocalTools.SearchGlobal("report", [rootA, rootB], indexDirectory: indexDir);
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(2, result.Roots.Count);
        Assert.Empty(result.IndexedRoots);
        Assert.Equal(3, result.Hits.Count);
        Assert.Equal(2, result.RootStatuses.Count);
        Assert.All(result.RootStatuses, s =>
        {
            Assert.Null(s.Error);
            Assert.False(s.Indexed);
            Assert.True(s.DirectoriesScanned >= 1);
        });
        Assert.False(Directory.Exists(indexDir));
        Assert.Equal(beforeA, Snapshot(rootA));
        Assert.Equal(beforeB, Snapshot(rootB));
        foreach (string path in beforeA.Concat(beforeB))
            Assert.Equal(mtimes[path], File.Exists(path) ? File.GetLastWriteTimeUtc(path) : Directory.GetLastWriteTimeUtc(path));

        var scanOnly = LocalTools.SearchGlobal("report", [rootA, rootB], useIndex: false, indexDirectory: indexDir);
        Assert.True(scanOnly.Succeeded, scanOnly.Error);
        Assert.Equal(3, scanOnly.Hits.Count);
        Assert.False(Directory.Exists(indexDir));
    }

    [Fact]
    public void GlobalSearch_CapsResultsAndRoots_AndOrdersByScoreThenDepth()
    {
        using var ws = new TempWorkspace("local-global-caps");
        string orderRoot = ws.Dir("order");
        ws.Write("order/report", "hello");
        ws.Write("order/report-a.txt", "hello");
        ws.Write("order/report-b.txt", "hello");
        ws.Write("order/sub/report-a.txt", "hello");
        ws.Write("order/quarterly-report.txt", "hello");

        var ordered = LocalTools.SearchGlobal("report", [orderRoot], useIndex: false);
        Assert.True(ordered.Succeeded, ordered.Error);
        Assert.Equal(
            [Path.Combine(orderRoot, "report"), Path.Combine(orderRoot, "report-a.txt"), Path.Combine(orderRoot, "report-b.txt"),
             Path.Combine(orderRoot, "sub", "report-a.txt"), Path.Combine(orderRoot, "quarterly-report.txt")],
            ordered.Hits.Select(h => h.Path).ToArray());
        Assert.Equal([0, 1, 1, 1, 2], ordered.Hits.Select(h => h.Score).ToArray());
        Assert.Equal("sub", ordered.Hits[3].RelativeFolder);

        string itemRoot = ws.Dir("items");
        for (int i = 0; i < 5; i++) ws.Write($"items/item-{i}.txt", "hello");
        string hidden = ws.Write("items/item-secret.txt", "hello");
        File.SetAttributes(hidden, FileAttributes.Hidden);

        var capped = LocalTools.SearchGlobal("item", [itemRoot], maxResults: 2, useIndex: false);
        Assert.True(capped.Succeeded, capped.Error);
        Assert.Equal(2, capped.MaxResults);
        Assert.Equal(2, capped.Hits.Count);
        Assert.True(capped.Truncated);
        Assert.Equal(["item-0.txt", "item-1.txt"], capped.Hits.Select(h => h.Name).ToArray());

        var lowClamp = LocalTools.SearchGlobal("item", [itemRoot], maxResults: 0, useIndex: false);
        Assert.Equal(1, lowClamp.MaxResults);
        Assert.Single(lowClamp.Hits);
        var highClamp = LocalTools.SearchGlobal("item", [itemRoot], maxResults: 99999, useIndex: false);
        Assert.Equal(LocalTools.MaxSearchMaxResults, highClamp.MaxResults);
        Assert.Equal(5, highClamp.Hits.Count);
        Assert.DoesNotContain(highClamp.Hits, h => h.Name == "item-secret.txt");
        var withHidden = LocalTools.SearchGlobal("item", [itemRoot], includeHidden: true, useIndex: false);
        Assert.Equal(6, withHidden.Hits.Count);
        Assert.Contains(withHidden.Hits, h => h.Name == "item-secret.txt");

        // Duplicate roots collapse and the root count is capped at MaxGlobalRoots with a warning.
        var duplicate = LocalTools.SearchGlobal("report", [orderRoot, orderRoot], useIndex: false);
        Assert.Single(duplicate.Roots);
        Assert.Single(duplicate.RootStatuses);

        var manyMissing = new List<string>();
        for (int i = 0; i < LocalTools.MaxGlobalRoots + 3; i++) manyMissing.Add(ws.PathOf("missing-" + i));
        var cappedRoots = LocalTools.SearchGlobal("report", manyMissing, useIndex: false);
        Assert.False(cappedRoots.Succeeded);
        Assert.Equal(LocalTools.MaxGlobalRoots, cappedRoots.Roots.Count);
        Assert.Equal(LocalTools.MaxGlobalRoots, cappedRoots.RootStatuses.Count);
        Assert.Contains(cappedRoots.Warnings, w => w.Contains("上限 16", StringComparison.Ordinal));
        Assert.All(cappedRoots.RootStatuses, s => Assert.False(string.IsNullOrWhiteSpace(s.Error)));
        Assert.Equal("所有搜索根目录均不可用。", cappedRoots.Error);

        var badPath = LocalTools.SearchGlobal("report", [orderRoot, "\0bad"], useIndex: false);
        Assert.True(badPath.Succeeded, badPath.Error);
        Assert.Equal(5, badPath.Hits.Count);
        Assert.Contains(badPath.RootStatuses, s => s.Error is not null);
        Assert.Equal(5, badPath.Hits.Count);
    }

    [Fact]
    public void SearchContent_Mcp_ReturnsHitsSnippetsFiltersAndRespectsBounds()
    {
        using var ws = new TempWorkspace("mcp-search-content");
        string root = ws.Dir("root");
        string missing = ws.PathOf("missing-root");
        ws.Write("root/docs/notes.txt", "first line\nNeedle in a haystack\nlast line\n");
        ws.Write("root/src/app.cs", "// needle here\nclass A {}\n");
        ws.Write("root/payload.png", "needle inside binary extension");
        ws.WriteBytes("root/zero.bin", [.. Encoding.UTF8.GetBytes("needle"), 0, 1, 2]);
        ws.Write("root/other.md", "# no match");
        string hidden = ws.Write("root/secret.txt", "hidden needle");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        string before = string.Join("|", Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal));
        string rootsJson = "[" + JsonString(root) + "]";

        var call = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":{rootsJson}}}");
        Assert.False(call.IsError);
        JsonElement data = call.Data;
        Assert.Equal("needle", data.GetProperty("query").GetString());
        Assert.Equal(1, data.GetProperty("terms").GetArrayLength());
        Assert.Equal("needle", data.GetProperty("terms")[0].GetString());
        Assert.Equal(LocalTools.DefaultContentMaxResults, data.GetProperty("maxResults").GetInt32());
        Assert.Equal(0, data.GetProperty("rootErrors").GetArrayLength());
        Assert.Equal(1, data.GetProperty("rootStatuses").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("error").ValueKind);
        JsonElement hits = data.GetProperty("hits");
        Assert.Equal(2, hits.GetArrayLength());
        var byName = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (JsonElement hit in hits.EnumerateArray()) byName[hit.GetProperty("name").GetString()!] = hit;
        Assert.Equal(["app.cs", "notes.txt"], byName.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        JsonElement notes = byName["notes.txt"];
        Assert.Equal(2, notes.GetProperty("line").GetInt32());
        Assert.Equal(1, notes.GetProperty("column").GetInt32());
        Assert.Contains("Needle", notes.GetProperty("snippet").GetString());
        Assert.Equal("needle", notes.GetProperty("matchedTerm").GetString());
        Assert.Equal("Text", notes.GetProperty("kind").GetString());
        Assert.True(notes.GetProperty("size").GetInt64() > 0);
        Assert.False(string.IsNullOrWhiteSpace(notes.GetProperty("modified").GetString()));
        Assert.Equal(Path.Combine(root, "docs", "notes.txt"), notes.GetProperty("path").GetString(), ignoreCase: true);
        Assert.False(string.IsNullOrWhiteSpace(notes.GetProperty("root").GetString()));
        JsonElement app = byName["app.cs"];
        Assert.Equal(1, app.GetProperty("line").GetInt32());
        Assert.Equal(4, app.GetProperty("column").GetInt32());
        Assert.Contains("needle", app.GetProperty("snippet").GetString());
        Assert.Equal("Code", app.GetProperty("kind").GetString());
        Assert.True(data.GetProperty("scannedFiles").GetInt32() >= 2);
        Assert.True(data.GetProperty("scannedBytes").GetInt64() > 0);
        Assert.True(data.GetProperty("directoriesScanned").GetInt32() >= 2);
        Assert.True(data.GetProperty("elapsedMs").GetDouble() >= 0);
        Assert.False(data.GetProperty("truncated").GetBoolean());
        Assert.Equal(before, string.Join("|", Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal)));

        var withHidden = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":{rootsJson},\"include_hidden\":true}}");
        Assert.False(withHidden.IsError);
        Assert.Equal(3, withHidden.Data.GetProperty("hits").GetArrayLength());
        Assert.Contains(withHidden.Data.GetProperty("hits").EnumerateArray(), h => h.GetProperty("name").GetString() == "secret.txt");

        var filtered = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle ext:cs\",\"roots\":{rootsJson}}}");
        Assert.False(filtered.IsError);
        Assert.Equal(1, filtered.Data.GetProperty("hits").GetArrayLength());
        Assert.Equal("app.cs", filtered.Data.GetProperty("hits")[0].GetProperty("name").GetString());
        Assert.Contains("扩展名", filtered.Data.GetProperty("filterSummary").GetString());

        var limited = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":{rootsJson},\"max_results\":1}}");
        Assert.False(limited.IsError);
        Assert.Equal(1, limited.Data.GetProperty("hits").GetArrayLength());
        Assert.True(limited.Data.GetProperty("truncated").GetBoolean());

        var partial = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":[{JsonString(missing)},{JsonString(root)}]}}");
        Assert.False(partial.IsError);
        Assert.Equal(2, partial.Data.GetProperty("hits").GetArrayLength());
        Assert.Equal(1, partial.Data.GetProperty("rootErrors").GetArrayLength());
        Assert.Equal(missing, partial.Data.GetProperty("rootErrors")[0].GetProperty("root").GetString());

        var allMissing = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":[{JsonString(missing)}]}}");
        Assert.True(allMissing.IsError);
        Assert.Equal(0, allMissing.Data.GetProperty("hits").GetArrayLength());
        Assert.Equal(1, allMissing.Data.GetProperty("rootErrors").GetArrayLength());
        Assert.False(string.IsNullOrWhiteSpace(allMissing.Data.GetProperty("error").GetString()));

        var missingQuery = CallMcpTool("awaf_search_content", $"{{\"roots\":{rootsJson}}}");
        Assert.True(missingQuery.IsError);
        var emptyQuery = CallMcpTool("awaf_search_content", $"{{\"query\":\"   \",\"roots\":{rootsJson}}}");
        Assert.True(emptyQuery.IsError);
        var filterOnly = CallMcpTool("awaf_search_content", $"{{\"query\":\"ext:cs\",\"roots\":{rootsJson}}}");
        Assert.True(filterOnly.IsError);
        Assert.Contains("内容关键字", filterOnly.Data.GetProperty("error").GetString());
        var badRoots = CallMcpTool("awaf_search_content", "{\"query\":\"needle\",\"roots\":\"C:\\\\\"}");
        Assert.True(badRoots.IsError);
        var badRootItem = CallMcpTool("awaf_search_content", "{\"query\":\"needle\",\"roots\":[123]}");
        Assert.True(badRootItem.IsError);
        var badMax = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":{rootsJson},\"max_results\":\"ten\"}}");
        Assert.True(badMax.IsError);
        var badHidden = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":{rootsJson},\"include_hidden\":1}}");
        Assert.True(badHidden.IsError);
    }

    [Fact]
    public void SearchContent_Mcp_SupportsAdvancedOptionsAndContextLines()
    {
        using var ws = new TempWorkspace("mcp-search-content-advanced");
        string root = ws.Dir("root");
        ws.Write("root/src/a.cs", "before line\nAlpha needle 42\nafter line\n");
        ws.Write("root/src/b.txt", "alpha needle 42\n");
        ws.Write("root/src/c.cs", "a+b literal\nother\n");
        string rootsJson = "[" + JsonString(root) + "]";

        var regex = CallMcpTool("awaf_search_content",
            $"{{\"query\":\"Alpha\\\\s+needle\\\\s+\\\\d+\",\"roots\":{rootsJson},\"regex\":true,\"case_sensitive\":true,\"globs\":[\"*.cs\"],\"context_lines\":1,\"timeout_ms\":5000}}");
        Assert.False(regex.IsError);
        Assert.True(regex.Data.GetProperty("engine").GetString() is "rg" or "scan");
        JsonElement hits = regex.Data.GetProperty("hits");
        Assert.Equal(1, hits.GetArrayLength());
        JsonElement hit = hits[0];
        Assert.Equal("a.cs", hit.GetProperty("name").GetString());
        Assert.Equal(["before line"], hit.GetProperty("contextBefore").EnumerateArray().Select(e => e.GetString() ?? "").ToArray());
        Assert.Equal(["after line"], hit.GetProperty("contextAfter").EnumerateArray().Select(e => e.GetString() ?? "").ToArray());

        var fixedLiteral = CallMcpTool("awaf_search_content",
            $"{{\"query\":\"a+b\",\"roots\":{rootsJson},\"regex\":true,\"fixed_strings\":true}}");
        Assert.False(fixedLiteral.IsError);
        Assert.Equal(1, fixedLiteral.Data.GetProperty("hits").GetArrayLength());
        Assert.Equal("c.cs", fixedLiteral.Data.GetProperty("hits")[0].GetProperty("name").GetString());

        var caseSensitiveText = CallMcpTool("awaf_search_content",
            $"{{\"query\":\"Alpha\",\"roots\":{rootsJson},\"case_sensitive\":true}}");
        Assert.False(caseSensitiveText.IsError);
        Assert.Equal(1, caseSensitiveText.Data.GetProperty("hits").GetArrayLength());

        var badContext = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":{rootsJson},\"context_lines\":\"two\"}}");
        Assert.True(badContext.IsError);
    }

    [Fact]
    public void SearchContent_Mcp_SupportsMaxHitsPerFileAndValidatesRange()
    {
        using var ws = new TempWorkspace("mcp-search-content-multihit");
        string root = ws.Dir("root");
        ws.Write("root/a.txt", "needle one\nplain\nxx needle two\nneedle three needle four\n");
        ws.Write("root/b.txt", "needle b\n");
        string rootsJson = "[" + JsonString(root) + "]";

        var defaultCall = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":{rootsJson}}}");
        Assert.False(defaultCall.IsError);
        Assert.Equal(1, defaultCall.Data.GetProperty("maxHitsPerFile").GetInt32());
        JsonElement defaultHits = defaultCall.Data.GetProperty("hits");
        Assert.Equal(2, defaultHits.GetArrayLength());
        Assert.Equal(defaultHits.GetArrayLength(), defaultHits.EnumerateArray().Select(h => h.GetProperty("path").GetString()).Distinct().Count());

        var multi = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":{rootsJson},\"max_hits_per_file\":3}}");
        Assert.False(multi.IsError);
        Assert.Equal(3, multi.Data.GetProperty("maxHitsPerFile").GetInt32());
        JsonElement multiHits = multi.Data.GetProperty("hits");
        Assert.Equal(4, multiHits.GetArrayLength());
        JsonElement[] aHits = multiHits.EnumerateArray().Where(h => h.GetProperty("name").GetString() == "a.txt").ToArray();
        Assert.Equal(3, aHits.Length);
        Assert.Equal([1, 3, 4], aHits.Select(h => h.GetProperty("line").GetInt32()).ToArray());
        Assert.Equal([1, 4, 1], aHits.Select(h => h.GetProperty("column").GetInt32()).ToArray());
        Assert.Equal(1, multiHits.EnumerateArray().Count(h => h.GetProperty("name").GetString() == "b.txt"));
        Assert.False(multi.Data.GetProperty("truncated").GetBoolean());

        var capped = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":{rootsJson},\"max_hits_per_file\":3,\"max_results\":2}}");
        Assert.False(capped.IsError);
        Assert.Equal(2, capped.Data.GetProperty("hits").GetArrayLength());
        Assert.True(capped.Data.GetProperty("truncated").GetBoolean());

        var highClamped = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":{rootsJson},\"max_hits_per_file\":99}}");
        Assert.False(highClamped.IsError);
        Assert.Equal(LocalTools.MaxContentMaxHitsPerFile, highClamped.Data.GetProperty("maxHitsPerFile").GetInt32());
        Assert.Equal(5, highClamped.Data.GetProperty("hits").GetArrayLength());

        var lowClamped = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":{rootsJson},\"max_hits_per_file\":0}}");
        Assert.False(lowClamped.IsError);
        Assert.Equal(1, lowClamped.Data.GetProperty("maxHitsPerFile").GetInt32());
        Assert.Equal(2, lowClamped.Data.GetProperty("hits").GetArrayLength());

        var badType = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":{rootsJson},\"max_hits_per_file\":\"two\"}}");
        Assert.True(badType.IsError);
        var badFloat = CallMcpTool("awaf_search_content", $"{{\"query\":\"needle\",\"roots\":{rootsJson},\"max_hits_per_file\":1.5}}");
        Assert.True(badFloat.IsError);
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
    public void Cli_SearchAllSupportsRepeatedRootsMaxFiltersAndNoIndex()
    {
        using var ws = new TempWorkspace("cli-search-all");
        string rootA = ws.Dir("rootA");
        string rootB = ws.Dir("rootB");
        ws.Write("rootA/report.txt", "hello");
        ws.Write("rootA/sub/alpha-report.cs", "class A {}");
        string hidden = ws.Write("rootA/secret-report.txt", "hello");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        ws.Write("rootB/report.txt", "hello");
        ws.Write("rootB/notes.md", "# report");

        var json = RunCli("--json", "search-all", "report", "--root", rootA, "--root", rootB, "--max", "2");
        Assert.Equal(0, json.Exit);
        Assert.Equal("", json.Err);
        using (var doc = JsonDocument.Parse(json.Out.Trim()))
        {
            JsonElement root = doc.RootElement;
            Assert.Equal("report", root.GetProperty("query").GetString());
            Assert.Equal(2, root.GetProperty("maxResults").GetInt32());
            Assert.Equal(2, root.GetProperty("roots").GetArrayLength());
            Assert.Equal(0, root.GetProperty("indexed").GetArrayLength());
            Assert.Equal(0, root.GetProperty("rootErrors").GetArrayLength());
            Assert.Equal(2, root.GetProperty("rootStatuses").GetArrayLength());
            Assert.True(root.GetProperty("truncated").GetBoolean());
            Assert.Equal(2, root.GetProperty("hits").GetArrayLength());
            Assert.True(root.GetProperty("elapsedMs").GetDouble() >= 0);
            foreach (JsonElement hit in root.GetProperty("hits").EnumerateArray())
            {
                Assert.False(hit.GetProperty("indexed").GetBoolean());
                Assert.Equal(JsonValueKind.Number, hit.GetProperty("score").ValueKind);
                Assert.False(string.IsNullOrWhiteSpace(hit.GetProperty("root").GetString()));
            }
        }

        var human = RunCli("search-all", "report", "ext:cs", "--root=" + rootA, "--root", rootB, "--no-index");
        Assert.Equal(0, human.Exit);
        Assert.Equal("", human.Err);
        Assert.Contains("全局搜索", human.Out);
        Assert.Contains("范围：2 个根目录", human.Out);
        Assert.Contains("索引复用：无（直接扫描）", human.Out);
        Assert.Contains("筛选：", human.Out);
        Assert.Contains("alpha-report.cs", human.Out);
        Assert.Contains("已截断", RunCli("search-all", "report", "--root", rootA, "--max", "1").Out);

        var withoutHidden = RunCli("--json", "search-all", "secret", "--root", rootA);
        Assert.Equal(0, withoutHidden.Exit);
        using (var doc = JsonDocument.Parse(withoutHidden.Out.Trim()))
            Assert.Equal(0, doc.RootElement.GetProperty("hits").GetArrayLength());
        var withHidden = RunCli("--json", "search-all", "secret", "--root", rootA, "--hidden");
        Assert.Equal(0, withHidden.Exit);
        using (var doc = JsonDocument.Parse(withHidden.Out.Trim()))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("hits").GetArrayLength());
            Assert.Equal("secret-report.txt", doc.RootElement.GetProperty("hits")[0].GetProperty("name").GetString());
        }
    }

    [Fact]
    public void Cli_SearchAllReportsMissingRootsAndUsageErrors()
    {
        using var ws = new TempWorkspace("cli-search-all-errors");
        string rootA = ws.Dir("rootA");
        ws.Write("rootA/report.txt", "hello");
        string missing = ws.PathOf("missing-root");

        var allMissing = RunCli("--json", "search-all", "report", "--root", missing);
        Assert.Equal(1, allMissing.Exit);
        Assert.Contains("错误：", allMissing.Err);
        using (var doc = JsonDocument.Parse(allMissing.Out.Trim()))
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("error").GetString()));

        var partial = RunCli("--json", "search-all", "report", "--root", missing, "--root", rootA);
        Assert.Equal(0, partial.Exit);
        Assert.Equal("", partial.Err);
        using (var doc = JsonDocument.Parse(partial.Out.Trim()))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("hits").GetArrayLength());
            Assert.Equal(1, doc.RootElement.GetProperty("rootErrors").GetArrayLength());
            Assert.Equal(missing, doc.RootElement.GetProperty("rootErrors")[0].GetProperty("root").GetString());
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("rootErrors")[0].GetProperty("error").GetString()));
        }

        Assert.Equal(2, RunCli("search-all").Exit);
        Assert.Equal(2, RunCli("search-all", "report", "--bogus").Exit);
        Assert.Equal(2, RunCli("search-all", "report", "--root").Exit);
        Assert.Equal(2, RunCli("search-all", "report", "--max", "abc").Exit);
        var usage = RunCli("search-all", "report", "--root", rootA, "--max", "abc", "--json");
        Assert.Equal(2, usage.Exit);
        using (var doc = JsonDocument.Parse(usage.Out.Trim()))
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("error").GetString()));

        var help = RunCli("--help");
        Assert.Equal(2, help.Exit);
        Assert.Contains("search-all", help.Out);
        Assert.Contains("--no-index", help.Out);
        Assert.Contains("--root", help.Out);
    }

    [Fact]
    public void Cli_SearchContentSupportsHumanJsonRootsMaxFiltersHiddenAndErrors()
    {
        using var ws = new TempWorkspace("cli-search-content");
        string rootA = ws.Dir("rootA");
        string rootB = ws.Dir("rootB");
        string missing = ws.PathOf("missing-root");
        ws.Write("rootA/docs/one.txt", "alpha\nneedle beta\n");
        ws.Write("rootA/src/two.cs", "// needle gamma\nclass A {}\n");
        string hidden = ws.Write("rootA/hidden.txt", "needle secret");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        ws.Write("rootB/three.md", "# needle delta\n");
        ws.Write("rootB/four.md", "needle\n");

        var json = RunCli("--json", "search-content", "needle", "--root", rootA, "--root", rootB, "--max", "2");
        Assert.Equal(0, json.Exit);
        Assert.Equal("", json.Err);
        using (var doc = JsonDocument.Parse(json.Out.Trim()))
        {
            JsonElement root = doc.RootElement;
            Assert.Equal("needle", root.GetProperty("query").GetString());
            Assert.Equal("needle", root.GetProperty("terms")[0].GetString());
            Assert.Equal(2, root.GetProperty("maxResults").GetInt32());
            Assert.Equal(2, root.GetProperty("roots").GetArrayLength());
            Assert.Equal(2, root.GetProperty("rootStatuses").GetArrayLength());
            Assert.Equal(0, root.GetProperty("rootErrors").GetArrayLength());
            Assert.True(root.GetProperty("truncated").GetBoolean());
            Assert.True(root.GetProperty("scannedFiles").GetInt32() >= 2);
            Assert.True(root.GetProperty("scannedBytes").GetInt64() > 0);
            Assert.True(root.GetProperty("elapsedMs").GetDouble() >= 0);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("error").ValueKind);
            JsonElement hits = root.GetProperty("hits");
            Assert.Equal(2, hits.GetArrayLength());
            foreach (JsonElement hit in hits.EnumerateArray())
            {
                Assert.False(string.IsNullOrWhiteSpace(hit.GetProperty("path").GetString()));
                Assert.False(string.IsNullOrWhiteSpace(hit.GetProperty("name").GetString()));
                Assert.True(hit.GetProperty("line").GetInt32() >= 1);
                Assert.True(hit.GetProperty("column").GetInt32() >= 1);
                Assert.Contains("needle", hit.GetProperty("snippet").GetString(), StringComparison.OrdinalIgnoreCase);
                Assert.False(string.IsNullOrWhiteSpace(hit.GetProperty("kind").GetString()));
                Assert.True(hit.GetProperty("size").GetInt64() > 0);
                Assert.False(string.IsNullOrWhiteSpace(hit.GetProperty("modified").GetString()));
            }
        }

        var human = RunCli("search-content", "needle", "ext:cs", "--root=" + rootA);
        Assert.Equal(0, human.Exit);
        Assert.Equal("", human.Err);
        Assert.Contains("内容搜索", human.Out);
        Assert.Contains("命中 1 项", human.Out);
        Assert.Contains("筛选：", human.Out);
        Assert.Contains("two.cs:1:4", human.Out);
        Assert.Contains("// needle gamma", human.Out);

        var multi = RunCli("--json", "search-content", "needle", "gamma", "--root", rootA);
        Assert.Equal(0, multi.Exit);
        using (var doc = JsonDocument.Parse(multi.Out.Trim()))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("hits").GetArrayLength());
            Assert.Equal("two.cs", doc.RootElement.GetProperty("hits")[0].GetProperty("name").GetString());
        }

        var withoutHidden = RunCli("--json", "search-content", "needle", "--root", rootA);
        Assert.Equal(0, withoutHidden.Exit);
        using (var doc = JsonDocument.Parse(withoutHidden.Out.Trim()))
            Assert.Equal(2, doc.RootElement.GetProperty("hits").GetArrayLength());
        var withHidden = RunCli("--json", "search-content", "needle", "--root", rootA, "--hidden");
        Assert.Equal(0, withHidden.Exit);
        using (var doc = JsonDocument.Parse(withHidden.Out.Trim()))
        {
            Assert.Equal(3, doc.RootElement.GetProperty("hits").GetArrayLength());
            Assert.Contains(doc.RootElement.GetProperty("hits").EnumerateArray(), h => h.GetProperty("name").GetString() == "hidden.txt");
        }

        var allMissing = RunCli("--json", "search-content", "needle", "--root", missing);
        Assert.Equal(1, allMissing.Exit);
        Assert.Contains("错误：", allMissing.Err);
        using (var doc = JsonDocument.Parse(allMissing.Out.Trim()))
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("error").GetString()));
        var partial = RunCli("--json", "search-content", "needle", "--root", missing, "--root", rootA);
        Assert.Equal(0, partial.Exit);
        Assert.Equal("", partial.Err);
        using (var doc = JsonDocument.Parse(partial.Out.Trim()))
        {
            Assert.Equal(2, doc.RootElement.GetProperty("hits").GetArrayLength());
            Assert.Equal(1, doc.RootElement.GetProperty("rootErrors").GetArrayLength());
            Assert.Equal(missing, doc.RootElement.GetProperty("rootErrors")[0].GetProperty("root").GetString());
        }

        Assert.Equal(2, RunCli("search-content").Exit);
        Assert.Equal(2, RunCli("search-content", "needle", "--bogus").Exit);
        Assert.Equal(2, RunCli("search-content", "needle", "--root").Exit);
        Assert.Equal(2, RunCli("search-content", "needle", "--max", "abc").Exit);
        var usage = RunCli("search-content", "needle", "--max", "abc", "--json");
        Assert.Equal(2, usage.Exit);
        using (var doc = JsonDocument.Parse(usage.Out.Trim()))
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("error").GetString()));
        var help = RunCli("--help");
        Assert.Equal(2, help.Exit);
        Assert.Contains("search-content", help.Out);
        Assert.Contains("--regex", help.Out);
        Assert.Contains("--glob", help.Out);

        // Advanced content options: regex + case sensitivity + glob + context lines + timeout.
        string advRoot = ws.Dir("advRoot");
        ws.Write("advRoot/a.cs", "before line\nalpha needle 42\nafter line\n");
        ws.Write("advRoot/b.txt", "alpha needle 42\n");
        ws.Write("advRoot/literal.cs", "value a+b here\n");
        var advanced = RunCli("--json", "search-content", "alpha\\s+needle\\s+42", "--regex", "--case-sensitive",
            "--glob", "*.cs", "--context", "1", "--timeout-ms", "5000", "--root", advRoot);
        Assert.Equal(0, advanced.Exit);
        Assert.Equal("", advanced.Err);
        using (var doc = JsonDocument.Parse(advanced.Out.Trim()))
        {
            JsonElement root = doc.RootElement;
            Assert.True(root.GetProperty("engine").GetString() is "rg" or "scan");
            Assert.Equal(1, root.GetProperty("hits").GetArrayLength());
            JsonElement hit = root.GetProperty("hits")[0];
            Assert.Equal("a.cs", hit.GetProperty("name").GetString());
            Assert.Equal(["before line"], hit.GetProperty("contextBefore").EnumerateArray().Select(e => e.GetString() ?? "").ToArray());
            Assert.Equal(["after line"], hit.GetProperty("contextAfter").EnumerateArray().Select(e => e.GetString() ?? "").ToArray());
        }
        var fixedRun = RunCli("--json", "search-content", "a+b", "--regex", "--fixed-strings", "--root", advRoot);
        Assert.Equal(0, fixedRun.Exit);
        using (var doc = JsonDocument.Parse(fixedRun.Out.Trim()))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("hits").GetArrayLength());
            Assert.Equal("literal.cs", doc.RootElement.GetProperty("hits")[0].GetProperty("name").GetString());
        }
        Assert.Equal(2, RunCli("search-content", "needle", "--root", rootA, "--context", "abc").Exit);
        Assert.Equal(2, RunCli("search-content", "needle", "--root", rootA, "--context", "99").Exit);
        Assert.Equal(2, RunCli("search-content", "needle", "--root", rootA, "--timeout-ms", "-1").Exit);
        Assert.Equal(2, RunCli("search-content", "needle", "--root", rootA, "--glob").Exit);

        // Per-file multi-hit CLI option.
        string multiRoot = ws.Dir("multiRoot");
        ws.Write("multiRoot/m.txt", "needle one\nplain\nneedle two\nneedle three\n");
        var multiDefault = RunCli("--json", "search-content", "needle", "--root", multiRoot);
        Assert.Equal(0, multiDefault.Exit);
        using (var doc = JsonDocument.Parse(multiDefault.Out.Trim()))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("maxHitsPerFile").GetInt32());
            Assert.Equal(1, doc.RootElement.GetProperty("hits").GetArrayLength());
        }
        var multiJson = RunCli("--json", "search-content", "needle", "--root", multiRoot, "--max-per-file", "3");
        Assert.Equal(0, multiJson.Exit);
        Assert.Equal("", multiJson.Err);
        using (var doc = JsonDocument.Parse(multiJson.Out.Trim()))
        {
            JsonElement root = doc.RootElement;
            Assert.Equal(3, root.GetProperty("maxHitsPerFile").GetInt32());
            JsonElement hits = root.GetProperty("hits");
            Assert.Equal(3, hits.GetArrayLength());
            Assert.All(hits.EnumerateArray(), h => Assert.Equal("m.txt", h.GetProperty("name").GetString()));
            Assert.Equal([1, 3, 4], hits.EnumerateArray().Select(h => h.GetProperty("line").GetInt32()).ToArray());
            Assert.False(root.GetProperty("truncated").GetBoolean());
        }
        var multiHuman = RunCli("search-content", "needle", "--root", multiRoot, "--max-per-file=2");
        Assert.Equal(0, multiHuman.Exit);
        Assert.Equal("", multiHuman.Err);
        Assert.Contains("命中 2 项", multiHuman.Out);
        Assert.Contains("m.txt:1:1", multiHuman.Out);
        Assert.Contains("m.txt:3:1", multiHuman.Out);
        var multiCapped = RunCli("--json", "search-content", "needle", "--root", multiRoot,
            "--max-per-file", "3", "--max", "2");
        Assert.Equal(0, multiCapped.Exit);
        using (var doc = JsonDocument.Parse(multiCapped.Out.Trim()))
        {
            Assert.Equal(2, doc.RootElement.GetProperty("hits").GetArrayLength());
            Assert.True(doc.RootElement.GetProperty("truncated").GetBoolean());
        }
        Assert.Equal(2, RunCli("search-content", "needle", "--root", multiRoot, "--max-per-file", "0").Exit);
        Assert.Equal(2, RunCli("search-content", "needle", "--root", multiRoot, "--max-per-file", "21").Exit);
        Assert.Equal(2, RunCli("search-content", "needle", "--root", multiRoot, "--max-per-file", "abc").Exit);
        var multiUsage = RunCli("--json", "search-content", "needle", "--root", multiRoot, "--max-per-file", "21");
        Assert.Equal(2, multiUsage.Exit);
        using (var doc = JsonDocument.Parse(multiUsage.Out.Trim()))
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("error").GetString()));
        Assert.Contains("--max-per-file", help.Out);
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
