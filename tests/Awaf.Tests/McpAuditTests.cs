using System.Text;
using System.Text.Json;
using Awaf.Core;

namespace Awaf.Tests;

public class McpAuditTests
{
    static string J(string value) => JsonSerializer.Serialize(value);

    static string Request(string method, string idJson, string? paramsJson = null) =>
        paramsJson is null
            ? $"{{\"jsonrpc\":\"2.0\",\"id\":{idJson},\"method\":{J(method)}}}"
            : $"{{\"jsonrpc\":\"2.0\",\"id\":{idJson},\"method\":{J(method)},\"params\":{paramsJson}}}";

    static string ToolCall(string name, string argsJson, string idJson = "1") =>
        Request("tools/call", idJson, $"{{\"name\":{J(name)},\"arguments\":{argsJson}}}");

    static string Initialize(string? clientName, string? clientVersion)
    {
        string client = clientName is null && clientVersion is null
            ? ""
            : $",\"clientInfo\":{{\"name\":{J(clientName ?? "")},\"version\":{J(clientVersion ?? "")}}}";
        return Request("initialize", "0", $"{{\"protocolVersion\":\"2025-06-18\"{client}}}");
    }

    static void RunSession(McpServerOptions options, params string[] lines)
    {
        var reader = new StringReader(string.Join("\n", lines) + "\n");
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = LocalMcpServer.Run(reader, output, error, options);
        Assert.Equal(0, exit);
        foreach (string line in output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using var doc = JsonDocument.Parse(line);
            Assert.True(!doc.RootElement.TryGetProperty("error", out JsonElement rpcError), $"Unexpected RPC error: {rpcError}");
        }
    }

    static List<JsonElement> ReadLedger(string path)
    {
        var records = new List<JsonElement>();
        foreach (string line in File.ReadAllLines(path, new UTF8Encoding(false)))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            records.Add(doc.RootElement.Clone());
        }
        return records;
    }

    [Fact]
    public void Ledger_RecordsMetadataForReadWriteBlockedDryRunAndErrors_WithClientAttribution()
    {
        using var ws = new TempWorkspace("mcp-audit");
        ws.Write("docs/notes.txt", "needle inside file");
        const string searchQuery = "notes";
        string ledger = ws.PathOf("ledger/ledger.jsonl");
        var options = new McpServerOptions
        {
            AllowWrite = true,
            AllowedRoots = [ws.Root],
            AuditEnabled = true,
            LedgerPath = ledger,
            ParentProcessNameResolver = _ => "parentproc",
        };
        string createdPath = ws.PathOf("created.txt");
        string secretContent = "TOP_SECRET_CONTENT_12345";
        string folderPlan = ws.PathOf("planned-folder");

        RunSession(options,
            Initialize("claude-code", "2.1.0"),
            ToolCall("awaf_search_files", $"{{\"root\":{J(ws.Root)},\"query\":{J(searchQuery)}}}", "1"),
            ToolCall("awaf_create_file", $"{{\"path\":{J(createdPath)},\"content\":{J(secretContent)}}}", "2"),
            ToolCall("awaf_create_folder", $"{{\"path\":{J(folderPlan)},\"dry_run\":true}}", "3"),
            ToolCall("awaf_delete", $"{{\"paths\":[{J(createdPath)}]}}", "4"),
            ToolCall("awaf_read_text", $"{{\"path\":{J(createdPath)}}}", "5"),
            ToolCall("awaf_search_files", "{\"root\":1}", "6"));

        Assert.True(File.Exists(ledger));
        string raw = File.ReadAllText(ledger, new UTF8Encoding(false));
        Assert.DoesNotContain(secretContent, raw);
        Assert.DoesNotContain("needle inside file", raw);
        byte[] bytes = File.ReadAllBytes(ledger);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);

        List<JsonElement> records = ReadLedger(ledger);
        Assert.Equal(6, records.Count);
        string sessionId = records[0].GetProperty("sessionId").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(sessionId));
        foreach (JsonElement record in records)
        {
            Assert.Equal(sessionId, record.GetProperty("sessionId").GetString());
            Assert.Equal("claude-code", record.GetProperty("client").GetString());
            Assert.Equal("2.1.0", record.GetProperty("clientVersion").GetString());
            Assert.Equal("parentproc", record.GetProperty("parentProcess").GetString());
            Assert.True(record.GetProperty("processId").GetInt32() > 0);
            Assert.True(record.GetProperty("durationMs").GetDouble() >= 0);
            Assert.True(DateTime.TryParse(record.GetProperty("timestampUtc").GetString(), out _));
            Assert.Equal(JsonValueKind.Array, record.GetProperty("paths").ValueKind);
            Assert.True(record.GetProperty("paths").GetArrayLength() <= AgentLedger.MaxPaths);
        }

        // 1: search query is logged, no error, category search.
        JsonElement search = records[0];
        Assert.Equal("awaf_search_files", search.GetProperty("tool").GetString());
        Assert.Equal("search", search.GetProperty("category").GetString());
        Assert.Equal("search", search.GetProperty("operation").GetString());
        Assert.Equal(searchQuery, search.GetProperty("query").GetString());
        Assert.Contains(ws.Root, search.GetProperty("paths").EnumerateArray().Select(p => p.GetString()));
        Assert.True(search.GetProperty("success").GetBoolean());
        Assert.False(search.GetProperty("blocked").GetBoolean());
        Assert.True(search.GetProperty("count").GetInt32() >= 1);

        // 2: write success, targets logged, bytes recorded.
        JsonElement create = records[1];
        Assert.Equal("awaf_create_file", create.GetProperty("tool").GetString());
        Assert.Equal("write", create.GetProperty("category").GetString());
        Assert.Equal("create", create.GetProperty("operation").GetString());
        Assert.Equal(JsonValueKind.Null, create.GetProperty("query").ValueKind);
        Assert.Contains(createdPath, create.GetProperty("paths").EnumerateArray().Select(p => p.GetString()));
        Assert.True(create.GetProperty("success").GetBoolean());
        Assert.Equal(secretContent.Length, create.GetProperty("bytes").GetInt64());
        Assert.Equal(JsonValueKind.Null, create.GetProperty("error").ValueKind);

        // 3: dry-run success.
        JsonElement dry = records[2];
        Assert.True(dry.GetProperty("dryRun").GetBoolean());
        Assert.True(dry.GetProperty("success").GetBoolean());

        // 4: blocked delete (confirm missing).
        JsonElement blocked = records[3];
        Assert.Equal("delete", blocked.GetProperty("operation").GetString());
        Assert.True(blocked.GetProperty("blocked").GetBoolean());
        Assert.False(blocked.GetProperty("success").GetBoolean());
        Assert.Contains(createdPath, blocked.GetProperty("paths").EnumerateArray().Select(p => p.GetString()));
        Assert.False(string.IsNullOrWhiteSpace(blocked.GetProperty("error").GetString()));

        // 5: read bytes logged, no content.
        JsonElement read = records[4];
        Assert.Equal("awaf_read_text", read.GetProperty("tool").GetString());
        Assert.Equal("read", read.GetProperty("category").GetString());
        Assert.Equal(secretContent.Length, read.GetProperty("bytes").GetInt64());

        // 6: bad arguments error is logged.
        JsonElement bad = records[5];
        Assert.False(bad.GetProperty("success").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(bad.GetProperty("error").GetString()));
    }

    [Fact]
    public void Ledger_ClientFallsBackToParentProcessThenUnknown_AndMultipleInitializeUpdates()
    {
        using var ws = new TempWorkspace("mcp-audit-client");
        string parentLedger = ws.PathOf("parent.jsonl");
        var parentOptions = new McpServerOptions
        {
            AuditEnabled = true,
            LedgerPath = parentLedger,
            ParentProcessNameResolver = _ => "CodexDesktop",
        };
        RunSession(parentOptions,
            Initialize(null, null),
            ToolCall("awaf_list_directory", $"{{\"path\":{J(ws.Root)}}}", "1"));
        JsonElement parentRecord = Assert.Single(ReadLedger(parentLedger));
        Assert.Equal("CodexDesktop", parentRecord.GetProperty("client").GetString());
        Assert.Equal("CodexDesktop", parentRecord.GetProperty("parentProcess").GetString());
        Assert.Equal(JsonValueKind.Null, parentRecord.GetProperty("clientVersion").ValueKind);

        string unknownLedger = ws.PathOf("unknown.jsonl");
        var unknownOptions = new McpServerOptions
        {
            AuditEnabled = true,
            LedgerPath = unknownLedger,
            ParentProcessNameResolver = _ => null,
        };
        RunSession(unknownOptions,
            Initialize(null, null),
            ToolCall("awaf_list_directory", $"{{\"path\":{J(ws.Root)}}}", "1"));
        JsonElement unknownRecord = Assert.Single(ReadLedger(unknownLedger));
        Assert.Equal("unknown", unknownRecord.GetProperty("client").GetString());
        Assert.Equal(JsonValueKind.Null, unknownRecord.GetProperty("parentProcess").ValueKind);

        string updateLedger = ws.PathOf("update.jsonl");
        var updateOptions = new McpServerOptions
        {
            AuditEnabled = true,
            LedgerPath = updateLedger,
            ParentProcessNameResolver = _ => "parent",
        };
        RunSession(updateOptions,
            Initialize("first", "1.0"),
            Initialize("second", "2.0"),
            ToolCall("awaf_list_directory", $"{{\"path\":{J(ws.Root)}}}", "1"));
        JsonElement updatedRecord = Assert.Single(ReadLedger(updateLedger));
        Assert.Equal("second", updatedRecord.GetProperty("client").GetString());
        Assert.Equal("2.0", updatedRecord.GetProperty("clientVersion").GetString());
    }

    [Fact]
    public void Ledger_DisabledOrUnwritable_NeverWritesOrBreaksToolResponses()
    {
        using var ws = new TempWorkspace("mcp-audit-disabled");
        string disabledLedger = ws.PathOf("disabled.jsonl");
        var disabledOptions = new McpServerOptions
        {
            AllowWrite = true,
            AuditEnabled = false,
            LedgerPath = disabledLedger,
        };
        RunSession(disabledOptions,
            Initialize("client", "1"),
            ToolCall("awaf_create_folder", $"{{\"path\":{J(ws.PathOf("folder"))}}}", "1"),
            ToolCall("awaf_list_directory", $"{{\"path\":{J(ws.Root)}}}", "2"));
        Assert.False(File.Exists(disabledLedger));
        Assert.True(Directory.Exists(ws.PathOf("folder")));

        string noPathLedger = ws.PathOf("nopath.jsonl");
        var noPathOptions = new McpServerOptions { AllowWrite = true, AuditEnabled = true, LedgerPath = null };
        RunSession(noPathOptions, ToolCall("awaf_list_directory", $"{{\"path\":{J(ws.Root)}}}", "1"));
        Assert.False(File.Exists(noPathLedger));

        string ledgerDirectory = ws.Dir("ledger-is-directory");
        var badOptions = new McpServerOptions
        {
            AllowWrite = true,
            AuditEnabled = true,
            LedgerPath = ledgerDirectory,
        };
        var reader = new StringReader(ToolCall("awaf_create_folder", $"{{\"path\":{J(ws.PathOf("still-works"))}}}") + "\n");
        var output = new StringWriter();
        var error = new StringWriter();
        Assert.Equal(0, LocalMcpServer.Run(reader, output, error, badOptions));
        using var doc = JsonDocument.Parse(output.ToString().Trim());
        JsonElement result = doc.RootElement.GetProperty("result");
        Assert.False(result.GetProperty("isError").GetBoolean());
        Assert.True(Directory.Exists(ws.PathOf("still-works")));

        Assert.False(AgentLedger.Append(ledgerDirectory, new AgentAuditRecord { Tool = "x" }));
        Assert.False(AgentLedger.Append("", new AgentAuditRecord { Tool = "x" }));
        Assert.False(AgentLedger.Append("bad\0path", new AgentAuditRecord { Tool = "x" }));
    }

    [Fact]
    public void AgentLedger_ConcurrentAppendsProduceValidJsonLines()
    {
        using var ws = new TempWorkspace("mcp-audit-concurrent");
        string ledger = ws.PathOf("concurrent.jsonl");
        int total = 64;
        Parallel.For(0, total, i =>
        {
            var record = new AgentAuditRecord
            {
                SessionId = "session-" + i,
                Client = "parallel-ai",
                Tool = "awaf_list_directory",
                Category = "list",
                Operation = "read",
                Paths = [@"C:\Temp\file" + i],
                Count = 1,
                DurationMs = 0.5,
                Success = true,
            };
            Assert.True(AgentLedger.Append(ledger, record));
        });
        List<JsonElement> records = ReadLedger(ledger);
        Assert.Equal(total, records.Count);
        var sessions = records.Select(r => r.GetProperty("sessionId").GetString()).ToHashSet();
        Assert.Equal(total, sessions.Count);
        foreach (JsonElement record in records)
        {
            Assert.Equal("parallel-ai", record.GetProperty("client").GetString());
            Assert.Equal("awaf_list_directory", record.GetProperty("tool").GetString());
            Assert.True(record.GetProperty("durationMs").GetDouble() >= 0);
        }
    }
}
