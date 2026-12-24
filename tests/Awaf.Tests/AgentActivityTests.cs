using System.Text;
using System.Text.Json;
using Awaf.App;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class AgentActivityTests
{
    static readonly DateTime Now = new(2026, 3, 10, 12, 34, 56, 789, DateTimeKind.Utc);

    static void Append(
        string ledger,
        DateTime timestampUtc,
        string client,
        string tool,
        string category,
        string operation,
        bool success = true,
        bool blocked = false,
        bool dryRun = false,
        double durationMs = 1,
        long bytes = 0,
        int count = 0,
        string? query = null,
        string[]? paths = null,
        string? error = null)
    {
        Assert.True(AgentLedger.Append(ledger, new AgentAuditRecord
        {
            TimestampUtc = timestampUtc,
            SessionId = "session-test",
            Client = client,
            Tool = tool,
            Category = category,
            Operation = operation,
            Query = query,
            Paths = paths ?? [],
            Count = count,
            Bytes = bytes,
            DurationMs = durationMs,
            Success = success,
            Blocked = blocked,
            DryRun = dryRun,
            Error = error,
        }));
    }

    static string Line(
        DateTime timestampUtc,
        string client = "ai",
        string tool = "awaf_read_text",
        string category = "read",
        string operation = "read",
        bool success = true,
        bool blocked = false,
        bool dryRun = false,
        double durationMs = 1,
        long bytes = 0,
        int count = 0,
        string? query = null,
        string[]? paths = null,
        string? error = null)
    {
        return AgentLedger.Serialize(new AgentAuditRecord
        {
            TimestampUtc = timestampUtc,
            SessionId = "session-raw",
            Client = client,
            Tool = tool,
            Category = category,
            Operation = operation,
            Query = query,
            Paths = paths ?? [],
            Count = count,
            Bytes = bytes,
            DurationMs = durationMs,
            Success = success,
            Blocked = blocked,
            DryRun = dryRun,
            Error = error,
        });
    }

    static string WriteLedger(TempWorkspace ws, string relative, params string[] lines)
    {
        string path = ws.PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        return path;
    }

    static void AssertNoDiagnostics(HeadlessApp app)
    {
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    static void WaitForSnapshot(HeadlessApp app, AwafStore store, string period, int expectedRecords)
    {
        bool ok = app.WaitUntil(() =>
        {
            var snapshot = store.AgentActivitySnapshot;
            return !store.AgentActivityLoading.Peek() && snapshot is not null &&
                snapshot.Period == period && snapshot.TotalRecords == expectedRecords;
        });
        Assert.True(ok, $"snapshot did not settle: period={period}, expected={expectedRecords}, current={store.AgentActivitySnapshot?.Period}/{store.AgentActivitySnapshot?.TotalRecords}, loading={store.AgentActivityLoading.Peek()}");
        app.Pump(3);
    }

    // ---- Core service ---------------------------------------------------------------------------------

    [Fact]
    public void BuildSnapshot_AggregatesTotalsClientsToolsPercentilesTimelineAndRecent()
    {
        using var ws = new TempWorkspace("agent-activity-core");
        string ledger = ws.PathOf("账本 数据/ledger.jsonl");
        DateTime searchAt = Now.AddMinutes(-30);
        DateTime readAt = Now.AddHours(-2);
        DateTime listAt = Now.AddHours(-3);
        DateTime createAt = Now.AddHours(-4);
        DateTime deleteAt = Now.AddHours(-5);
        DateTime writeFailAt = Now.AddHours(-6);
        DateTime dryRunAt = Now.AddHours(-7);
        DateTime unknownAt = Now.AddHours(-8);

        Append(ledger, searchAt, "claude-code", "awaf_search_files", "search", "search",
            durationMs: 10, bytes: 100, count: 5, query: "needle",
            paths: [@"C:\data\一.txt", @"C:\data\二.txt", @"C:\data\三.txt", @"C:\data\四.txt"]);
        Append(ledger, readAt, "claude-code", "awaf_read_text", "read", "read",
            durationMs: 20, bytes: 2048, count: 1, paths: [@"C:\data\一.txt"]);
        Append(ledger, listAt, "codex", "awaf_list_directory", "list", "list", durationMs: 0, count: 3);
        Append(ledger, createAt, "codex", "awaf_create_file", "write", "create", durationMs: 40, bytes: 512, count: 1);
        Append(ledger, deleteAt, "codex", "awaf_delete", "write", "delete", success: false, blocked: true,
            durationMs: 80, error: "delete requires confirm");
        Append(ledger, writeFailAt, "claude-code", "awaf_write_file", "write", "write", success: false,
            durationMs: 100, bytes: 3072, error: "access denied");
        Append(ledger, dryRunAt, "cursor", "awaf_create_folder", "write", "create", dryRun: true, durationMs: 5);
        Append(ledger, unknownAt, "", "", "", "", durationMs: 60, bytes: 7);

        // Entries outside 24h but inside 7d/30d, plus a future entry.
        Append(ledger, Now.AddHours(-25), "claude-code", "awaf_read_text", "read", "read", durationMs: 35, bytes: 500);
        Append(ledger, Now.AddDays(-3), "codex", "awaf_search_files", "search", "search",
            durationMs: 15, bytes: 50, count: 1, query: "old");
        Append(ledger, Now.AddDays(-10), "cursor", "awaf_read_text", "read", "read", durationMs: 25, bytes: 2048);
        Append(ledger, Now.AddHours(1), "claude-code", "awaf_read_text", "read", "read", durationMs: 999, bytes: 1);

        // Malformed, blank, array, invalid timestamp and oversized lines must be skipped tolerantly.
        File.AppendAllText(ledger,
            "{not json}\n\n[1,2,3]\n{\"timestampUtc\":\"not-a-date\",\"client\":\"bad\"}\n" +
            new string('x', AgentActivityService.MaxLineChars + 64) + "\n", new UTF8Encoding(false));

        var snapshot = AgentActivityService.BuildSnapshot(ledger, "24h", Now);

        Assert.Equal("24h", snapshot.Period);
        Assert.Equal("近 24 小时", snapshot.PeriodLabel);
        Assert.Equal(Now, snapshot.GeneratedAtUtc);
        Assert.Equal(Now.AddHours(-24), snapshot.FromUtc);
        Assert.Equal(ledger, snapshot.LedgerPath);
        Assert.True(snapshot.LedgerExists);
        Assert.Null(snapshot.Error);
        Assert.False(snapshot.Truncated);
        Assert.Equal(17, snapshot.LinesRead);
        Assert.Equal(12, snapshot.ParsedRecords);
        Assert.Equal(8, snapshot.TotalRecords);
        Assert.Equal(4, snapshot.SkippedLines);
        Assert.Equal(1, snapshot.BlankLines);

        var totals = snapshot.Totals;
        Assert.Equal(8, totals.Calls);
        Assert.Equal(1, totals.Searches);
        Assert.Equal(2, totals.Reads);
        Assert.Equal(3, totals.Writes);
        Assert.Equal(1, totals.Deletes);
        Assert.Equal(1, totals.Failures);
        Assert.Equal(1, totals.Blocked);
        Assert.Equal(1, totals.DryRun);
        Assert.Equal(5739, totals.BytesTotal);
        Assert.Equal(2048, totals.BytesRead);
        Assert.Equal(3584, totals.BytesWritten);
        Assert.Equal(4, totals.Clients);
        Assert.Equal(8, totals.Tools);
        Assert.Equal(20, totals.P50Ms);
        Assert.Equal(100, totals.P95Ms);

        Assert.Equal(4, snapshot.Clients.Count);
        Assert.Equal("claude-code", snapshot.Clients[0].Client);
        Assert.Equal("codex", snapshot.Clients[1].Client);
        Assert.Equal("cursor", snapshot.Clients[2].Client);
        Assert.Equal("unknown", snapshot.Clients[3].Client);

        var claude = snapshot.Clients[0];
        Assert.Equal(3, claude.Calls);
        Assert.Equal(1, claude.Searches);
        Assert.Equal(1, claude.Reads);
        Assert.Equal(1, claude.Writes);
        Assert.Equal(0, claude.Deletes);
        Assert.Equal(1, claude.Failures);
        Assert.Equal(0, claude.Blocked);
        Assert.Equal(0, claude.DryRun);
        Assert.Equal(5220, claude.Bytes);
        Assert.Equal(2048, claude.BytesRead);
        Assert.Equal(3072, claude.BytesWritten);
        Assert.Equal(20, claude.P50Ms);
        Assert.Equal(100, claude.P95Ms);
        Assert.Equal(searchAt, claude.LastActiveUtc);

        var codex = snapshot.Clients[1];
        Assert.Equal(3, codex.Calls);
        Assert.Equal(0, codex.Searches);
        Assert.Equal(1, codex.Reads);
        Assert.Equal(1, codex.Writes);
        Assert.Equal(1, codex.Deletes);
        Assert.Equal(0, codex.Failures);
        Assert.Equal(1, codex.Blocked);
        Assert.Equal(512, codex.Bytes);
        Assert.Equal(40, codex.P50Ms);
        Assert.Equal(80, codex.P95Ms);
        Assert.Equal(listAt, codex.LastActiveUtc);

        var cursor = snapshot.Clients[2];
        Assert.Equal(1, cursor.Calls);
        Assert.Equal(1, cursor.Writes);
        Assert.Equal(1, cursor.DryRun);
        Assert.Equal(0, cursor.Bytes);
        Assert.Equal(5, cursor.P50Ms);
        Assert.Equal(5, cursor.P95Ms);
        Assert.Equal(dryRunAt, cursor.LastActiveUtc);

        var unknown = snapshot.Clients[3];
        Assert.Equal(1, unknown.Calls);
        Assert.Equal(7, unknown.Bytes);
        Assert.Equal(60, unknown.P50Ms);
        Assert.Equal(60, unknown.P95Ms);
        Assert.Equal(unknownAt, unknown.LastActiveUtc);

        Assert.Equal(8, snapshot.Tools.Count);
        Assert.Equal("awaf_create_file", snapshot.Tools[0].Tool);
        Assert.Equal("awaf_create_folder", snapshot.Tools[1].Tool);
        var deleteTool = snapshot.Tools.Single(t => t.Tool == "awaf_delete");
        Assert.Equal(1, deleteTool.Calls);
        Assert.Equal(0, deleteTool.Failures);
        Assert.Equal(1, deleteTool.Blocked);
        Assert.Equal(80, deleteTool.P50Ms);
        Assert.Equal(80, deleteTool.P95Ms);
        var writeTool = snapshot.Tools.Single(t => t.Tool == "awaf_write_file");
        Assert.Equal(1, writeTool.Failures);
        Assert.Equal(100, writeTool.P50Ms);
        Assert.Equal(100, writeTool.P95Ms);
        var searchTool = snapshot.Tools.Single(t => t.Tool == "awaf_search_files");
        Assert.Equal(10, searchTool.P50Ms);
        Assert.Equal(10, searchTool.P95Ms);
        var folderTool = snapshot.Tools.Single(t => t.Tool == "awaf_create_folder");
        Assert.Equal(1, folderTool.DryRun);

        Assert.Equal(24, snapshot.Timeline.Count);
        Assert.Equal(new DateTime(2026, 3, 9, 13, 0, 0, DateTimeKind.Utc), snapshot.Timeline[0].BucketStartUtc);
        Assert.Equal(new DateTime(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc), snapshot.Timeline[23].BucketStartUtc);
        Assert.Equal(snapshot.Timeline[23].BucketStartUtc.ToLocalTime().ToString("HH:00"), snapshot.Timeline[23].Label);
        Assert.Equal(8, snapshot.Timeline.Sum(b => b.Calls));
        Assert.Equal(1, snapshot.Timeline[23].Calls);
        Assert.Equal(1, snapshot.Timeline[23].Searches);
        Assert.Equal(1, snapshot.Timeline[21].Reads); // read 2h ago
        Assert.Equal(1, snapshot.Timeline[20].Reads); // list 3h ago
        Assert.Equal(1, snapshot.Timeline[19].Writes); // create 4h ago
        Assert.Equal(1, snapshot.Timeline[18].Blocked);
        Assert.Equal(1, snapshot.Timeline[18].Deletes);
        Assert.Equal(1, snapshot.Timeline[17].Failures);
        Assert.Equal(1, snapshot.Timeline[17].Writes);
        Assert.Equal(1, snapshot.Timeline[16].DryRun);
        Assert.Equal(1, snapshot.Timeline[15].Calls);

        Assert.Equal(8, snapshot.Recent.Count);
        var newest = snapshot.Recent[0];
        Assert.Equal(searchAt, newest.TimestampUtc);
        Assert.Equal(searchAt, newest.Timestamp);
        Assert.Equal("claude-code", newest.Client);
        Assert.Equal("awaf_search_files", newest.Tool);
        Assert.Equal("search", newest.Category);
        Assert.Equal("search", newest.Operation);
        Assert.Equal("needle", newest.Query);
        Assert.Equal(3, newest.Paths.Count);
        Assert.Equal(@"C:\data\三.txt", newest.Paths[2]);
        Assert.Equal(5, newest.Count);
        Assert.Equal(100, newest.Bytes);
        Assert.Equal(10, newest.DurationMs);
        Assert.True(newest.Success);
        Assert.False(newest.Blocked);
        Assert.False(newest.DryRun);
        Assert.Null(newest.Error);

        Assert.Equal("claude-code", snapshot.Recent[1].Client);
        Assert.Equal("awaf_read_text", snapshot.Recent[1].Tool);
        Assert.True(snapshot.Recent[1].Success);
        Assert.Equal("codex", snapshot.Recent[2].Client);
        Assert.Equal("awaf_list_directory", snapshot.Recent[2].Tool);
        Assert.Equal("codex", snapshot.Recent[3].Client);
        Assert.Equal("awaf_create_file", snapshot.Recent[3].Tool);
        Assert.Equal("codex", snapshot.Recent[4].Client);
        Assert.True(snapshot.Recent[4].Blocked);
        Assert.Equal("delete requires confirm", snapshot.Recent[4].Error);
        Assert.Equal("claude-code", snapshot.Recent[5].Client);
        Assert.Equal("awaf_write_file", snapshot.Recent[5].Tool);
        Assert.False(snapshot.Recent[5].Success);
        Assert.Equal("access denied", snapshot.Recent[5].Error);
        Assert.Equal(dryRunAt, snapshot.Recent[6].TimestampUtc);
        Assert.True(snapshot.Recent[6].DryRun);
        Assert.Equal("unknown", snapshot.Recent[7].Client);
        Assert.Equal("unknown", snapshot.Recent[7].Tool);
        Assert.Equal("unknown", snapshot.Recent[7].Category);
        Assert.Equal("unknown", snapshot.Recent[7].Operation);

        // Period filtering: 7d includes 24h + 25h-old + 3d-old; 30d adds the 10d-old record.
        var week = AgentActivityService.BuildSnapshot(ledger, "7d", Now);
        Assert.Equal("7d", week.Period);
        Assert.Equal(10, week.TotalRecords);
        Assert.Equal(10, week.Totals.Calls);
        Assert.Equal(2, week.Totals.Searches);
        Assert.Equal(3, week.Totals.Reads);
        Assert.Equal(6289, week.Totals.BytesTotal);
        Assert.Equal(7, week.Timeline.Count);
        Assert.Equal(new DateTime(2026, 3, 4, 0, 0, 0, DateTimeKind.Utc), week.Timeline[0].BucketStartUtc);
        Assert.Equal(new DateTime(2026, 3, 10, 0, 0, 0, DateTimeKind.Utc), week.Timeline[6].BucketStartUtc);
        Assert.Equal(10, week.Timeline.Sum(b => b.Calls));
        Assert.Equal(4, week.Clients[0].Calls);
        Assert.Equal(5720, week.Clients[0].Bytes);
        Assert.Equal(searchAt, week.Clients[0].LastActiveUtc);

        var month = AgentActivityService.BuildSnapshot(ledger, "30d", Now);
        Assert.Equal("30d", month.Period);
        Assert.Equal(11, month.TotalRecords);
        Assert.Equal(11, month.Totals.Calls);
        Assert.Equal(4, month.Totals.Reads);
        Assert.Equal(8337, month.Totals.BytesTotal);
        Assert.Equal("cursor", month.Clients[2].Client);
        Assert.Equal(2, month.Clients[2].Calls);
        Assert.Equal(2048, month.Clients[2].BytesRead);
        Assert.Equal(30, month.Timeline.Count);
        Assert.Equal(new DateTime(2026, 2, 9, 0, 0, 0, DateTimeKind.Utc), month.Timeline[0].BucketStartUtc);
        Assert.Equal(11, month.Timeline.Sum(b => b.Calls));

        // Unknown period falls back to 24h.
        var fallback = AgentActivityService.BuildSnapshot(ledger, "bogus", Now);
        Assert.Equal("24h", fallback.Period);
        Assert.Equal(8, fallback.TotalRecords);
    }

    [Fact]
    public void BuildSnapshot_MissingOrDisabledLedger_ReturnsValidEmptySnapshot()
    {
        using var ws = new TempWorkspace("agent-activity-missing");
        string missing = ws.PathOf("no such folder/ledger.jsonl");

        var snapshot = AgentActivityService.BuildSnapshot(missing, "7d", Now);
        Assert.Equal("7d", snapshot.Period);
        Assert.Equal(Now, snapshot.GeneratedAtUtc);
        Assert.Equal(Now.AddDays(-7), snapshot.FromUtc);
        Assert.Equal(missing, snapshot.LedgerPath);
        Assert.False(snapshot.LedgerExists);
        Assert.Null(snapshot.Error);
        Assert.Equal(0, snapshot.LinesRead);
        Assert.Equal(0, snapshot.ParsedRecords);
        Assert.Equal(0, snapshot.TotalRecords);
        Assert.Equal(0, snapshot.SkippedLines);
        Assert.False(snapshot.Truncated);
        Assert.Equal(0, snapshot.Totals.Calls);
        Assert.Equal(0, snapshot.Totals.P50Ms);
        Assert.Equal(0, snapshot.Totals.P95Ms);
        Assert.Empty(snapshot.Clients);
        Assert.Empty(snapshot.Tools);
        Assert.Empty(snapshot.Recent);
        Assert.Equal(7, snapshot.Timeline.Count);
        Assert.All(snapshot.Timeline, b => Assert.Equal(0, b.Calls));

        var disabled = AgentActivityService.BuildSnapshot(null, "24h", Now);
        Assert.Equal("", disabled.LedgerPath);
        Assert.False(disabled.LedgerExists);
        Assert.Equal(24, disabled.Timeline.Count);

        var empty = AgentActivityService.BuildEmpty("24h", Now);
        Assert.Equal(24, empty.Timeline.Count);
        Assert.Equal(0, empty.TotalRecords);
    }

    [Fact]
    public void BuildSnapshot_CapsLinesAndReportsTruncation_AndParsesTrailingLine()
    {
        using var ws = new TempWorkspace("agent-activity-cap");
        string ledger = ws.PathOf("ledger.jsonl");
        var lines = new List<string>();
        for (int i = 0; i < 5; i++)
        {
            lines.Add(Line(Now.AddMinutes(-i - 1), durationMs: i + 1, bytes: 10));
        }
        File.WriteAllText(ledger, string.Join("\n", lines) + "\n", new UTF8Encoding(false));

        var capped = AgentActivityService.BuildSnapshot(ledger, "24h", Now, maxLines: 3);
        Assert.Equal(3, capped.LinesRead);
        Assert.Equal(3, capped.ParsedRecords);
        Assert.Equal(3, capped.TotalRecords);
        Assert.True(capped.Truncated);
        Assert.Equal(3, capped.Totals.Calls);

        var exact = AgentActivityService.BuildSnapshot(ledger, "24h", Now, maxLines: 5);
        Assert.Equal(5, exact.LinesRead);
        Assert.Equal(5, exact.TotalRecords);
        Assert.False(exact.Truncated);

        // A final line without a trailing newline is still parsed.
        string noTrailing = ws.PathOf("no-trailing.jsonl");
        File.WriteAllText(noTrailing, string.Join("\n", lines.Take(2)), new UTF8Encoding(false));
        var trailing = AgentActivityService.BuildSnapshot(noTrailing, "24h", Now);
        Assert.Equal(2, trailing.LinesRead);
        Assert.Equal(2, trailing.TotalRecords);
        Assert.False(trailing.Truncated);

        // Oversized line in the middle does not swallow the following valid line.
        string mixed = ws.PathOf("mixed.jsonl");
        File.WriteAllText(mixed,
            Line(Now.AddMinutes(-1)) + "\n" +
            new string('y', AgentActivityService.MaxLineChars + 10) + "\n" +
            Line(Now.AddMinutes(-2)) + "\n", new UTF8Encoding(false));
        var tolerant = AgentActivityService.BuildSnapshot(mixed, "24h", Now);
        Assert.Equal(3, tolerant.LinesRead);
        Assert.Equal(2, tolerant.TotalRecords);
        Assert.Equal(1, tolerant.SkippedLines);
    }

    [Fact]
    public void BuildSnapshot_RecentIsSortedNewestFirstAndLimitedTo100()
    {
        using var ws = new TempWorkspace("agent-activity-recent");
        string path = ws.PathOf("recent.jsonl");
        var sb = new StringBuilder();
        for (int i = 0; i < 130; i++)
        {
            sb.Append(Line(Now.AddMinutes(-i), durationMs: i, bytes: i)).Append('\n');
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));

        var snapshot = AgentActivityService.BuildSnapshot(path, "24h", Now);
        Assert.Equal(130, snapshot.TotalRecords);
        Assert.Equal(100, snapshot.Recent.Count);
        Assert.Equal(0, snapshot.Recent[0].DurationMs);
        Assert.Equal(Now, snapshot.Recent[0].TimestampUtc);
        Assert.Equal(99, snapshot.Recent[99].DurationMs);
        Assert.Equal(Now.AddMinutes(-99), snapshot.Recent[99].TimestampUtc);
        Assert.DoesNotContain(snapshot.Recent, e => e.DurationMs >= 100);
        Assert.Equal(64, snapshot.Totals.P50Ms);
        Assert.Equal(123, snapshot.Totals.P95Ms);
    }

    [Fact]
    public void PercentileFromSorted_UsesNearestRankAndIncludesZeroDurations()
    {
        Assert.Equal(0, AgentActivityService.PercentileFromSorted([], 0.5));
        Assert.Equal(0, AgentActivityService.PercentileFromSorted([0, 0, 10, 20], 0.5));
        Assert.Equal(20, AgentActivityService.PercentileFromSorted([0, 0, 10, 20], 0.95));
        Assert.Equal(20, AgentActivityService.PercentileFromSorted([10, 20, 30, 40], 0.5));
        Assert.Equal(40, AgentActivityService.PercentileFromSorted([10, 20, 30, 40], 0.95));
        Assert.Equal(5, AgentActivityService.PercentileFromSorted([5], 0.5));
        Assert.Equal(5, AgentActivityService.PercentileFromSorted([5], 0.95));

        using var ws = new TempWorkspace("agent-activity-zero");
        string path = WriteLedger(ws, "zero.jsonl",
            Line(Now.AddMinutes(-1), durationMs: 0),
            Line(Now.AddMinutes(-2), durationMs: 0),
            Line(Now.AddMinutes(-3), durationMs: 50));
        var snapshot = AgentActivityService.BuildSnapshot(path, "24h", Now);
        Assert.Equal(0, snapshot.Totals.P50Ms);
        Assert.Equal(50, snapshot.Totals.P95Ms);
        Assert.Equal(0, snapshot.Recent[0].DurationMs);
    }

    [Fact]
    public void JsonReportCsvAndClearLedger_WorkAndEscapeMetadata()
    {
        using var ws = new TempWorkspace("agent-activity-report");
        string ledger = ws.PathOf("reports/ledger.jsonl");
        Append(ledger, Now.AddMinutes(-5), "claude, \"code\"", "awaf_search_files", "search", "search",
            durationMs: 12.5, bytes: 128, count: 2, query: "needle" + new string('q', 20), paths: [@"C:\a\b.txt"], error: null);
        Append(ledger, Now.AddMinutes(-10), "codex", "awaf_create_file", "write", "create",
            durationMs: 30, bytes: 512, count: 1);

        var snapshot = AgentActivityService.BuildSnapshot(ledger, "24h", Now);
        Assert.Equal(2, snapshot.Totals.Calls);

        string json = AgentActivityService.BuildJsonReport(snapshot);
        using (var doc = JsonDocument.Parse(json))
        {
            var root = doc.RootElement;
            Assert.Equal("awaf.agent-activity.v1", root.GetProperty("schema").GetString());
            Assert.Equal("24h", root.GetProperty("period").GetString());
            Assert.Equal(ledger, root.GetProperty("ledgerPath").GetString());
            Assert.Equal(2, root.GetProperty("totalRecords").GetInt32());
            Assert.Equal(2, root.GetProperty("totals").GetProperty("calls").GetInt32());
            Assert.Equal(1, root.GetProperty("totals").GetProperty("searches").GetInt32());
            Assert.Equal(640, root.GetProperty("totals").GetProperty("bytesTotal").GetInt64());
            Assert.Equal(0, root.GetProperty("totals").GetProperty("bytesRead").GetInt64());
            Assert.Equal(512, root.GetProperty("totals").GetProperty("bytesWritten").GetInt64());
            Assert.Equal(2, root.GetProperty("clients").GetArrayLength());
            Assert.Equal("claude, \"code\"", root.GetProperty("clients")[0].GetProperty("client").GetString());
            Assert.Equal(2, root.GetProperty("tools").GetArrayLength());
            Assert.Equal(24, root.GetProperty("timeline").GetArrayLength());
            Assert.Equal(2, root.GetProperty("recent").GetArrayLength());
            Assert.Equal("needle" + new string('q', 20), root.GetProperty("recent")[0].GetProperty("query").GetString());
        }
        Assert.Contains("\n", json);
        Assert.Contains("claude, \\\"code\\\"", json);

        string csv = AgentActivityService.BuildCsv(snapshot);
        string[] csvLines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, csvLines.Length);
        Assert.StartsWith("client,calls,searches,reads,writes,deletes,failures,blocked,dryRun,bytes,bytesRead,bytesWritten,p50Ms,p95Ms,lastActiveUtc", csvLines[0]);
        Assert.Contains("\"claude, \"\"code\"\"\"", csvLines[1]);
        Assert.StartsWith("codex,1,0,0,1,0,0,0,0,512,0,512,30,30,", csvLines[2]);
        var emptyCsv = AgentActivityService.BuildCsv(AgentActivityService.BuildEmpty("24h", Now));
        Assert.Single(emptyCsv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));

        // Clear truncates in place and the append-only writer keeps working afterwards.
        Assert.True(AgentActivityService.ClearLedger(ledger));
        Assert.True(File.Exists(ledger));
        Assert.Equal(0, new FileInfo(ledger).Length);
        Assert.Equal(0, AgentActivityService.BuildSnapshot(ledger, "24h", Now).TotalRecords);
        Append(ledger, Now.AddMinutes(-1), "codex", "awaf_read_text", "read", "read", durationMs: 2, bytes: 8);
        Assert.Equal(1, AgentActivityService.BuildSnapshot(ledger, "24h", Now).TotalRecords);

        Assert.True(AgentActivityService.ClearLedger(ws.PathOf("not-there.jsonl")));
        Assert.False(AgentActivityService.ClearLedger(ws.Dir("a-directory")));
        Assert.False(AgentActivityService.ClearLedger(null));
        Assert.False(AgentActivityService.ClearLedger("   "));
        Assert.False(AgentActivityService.ClearLedger("bad\0path"));
    }

    // ---- Store wiring / isolation ---------------------------------------------------------------------

    [Fact]
    public void DefaultHeadlessStores_NeverResolveOrReadRealUserLedger()
    {
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        Assert.Equal("", store.AgentActivityLedgerPath);
        Assert.Null(store.AgentActivitySnapshot);
        store.OpenAgentActivity();
        Assert.True(store.AgentActivityOpen.Peek());
        Assert.False(store.AgentActivityLoading.Peek());
        var snapshot = store.AgentActivitySnapshot;
        Assert.NotNull(snapshot);
        Assert.Equal(0, snapshot!.TotalRecords);
        Assert.Equal("", snapshot.LedgerPath);
        Assert.Equal("24h", snapshot.Period);
        store.CloseAgentActivity();

        using var ws = new TempWorkspace("agent-activity-isolated");
        using var persisted = new AwafStore(persist: true, settingsPath: ws.PathOf("profile/settings.json"), restoreSession: false, autoLoad: false, indexDirectory: ws.Dir("index"));
        Assert.Equal("", persisted.AgentActivityLedgerPath);
        persisted.OpenAgentActivity();
        Assert.Equal(0, persisted.AgentActivitySnapshot!.TotalRecords);
        Assert.Equal("", persisted.AgentActivitySnapshot.LedgerPath);
        Assert.False(File.Exists(Awaf.Core.AppPaths.AgentLedgerFile) && persisted.AgentActivitySnapshot.LinesRead > 0);

        // An explicit override opts a headless store into a temporary ledger, and stores without a
        // mounted dispatcher load synchronously so pure store tests observe state right away.
        string tempLedger = ws.PathOf("temp ledger/账本.jsonl");
        Append(tempLedger, DateTime.UtcNow.AddMinutes(-1), "claude-code", "awaf_search_files", "search", "search",
            durationMs: 4, bytes: 12, count: 1, query: "needle");
        persisted.AgentLedgerPathOverride = tempLedger;
        Assert.Equal(tempLedger, persisted.AgentActivityLedgerPath);
        Assert.Null(persisted.AgentActivitySnapshot);
        persisted.OpenAgentActivity();
        Assert.False(persisted.AgentActivityLoading.Peek());
        Assert.Equal(1, persisted.AgentActivitySnapshot!.TotalRecords);
        Assert.Equal("24h", persisted.AgentActivitySnapshot.Period);
        persisted.SetAgentActivityPeriod("7d");
        Assert.False(persisted.AgentActivityLoading.Peek());
        Assert.Equal("7d", persisted.AgentActivitySnapshot.Period);
        Assert.Equal(1, persisted.AgentActivitySnapshot.TotalRecords);
        persisted.AgentLedgerPathOverride = "";
        Assert.Equal("", persisted.AgentActivityLedgerPath);
    }

    // ---- Headless UI ----------------------------------------------------------------------------------

    static AwafStore NewUiStore()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false);
    }

    static void AssertFullViewport(Element overlay, double width, double height)
    {
        var rect = overlay.BoundingRect;
        Assert.InRange(rect.X, -0.5, 0.5);
        Assert.InRange(rect.Y, -0.5, 0.5);
        Assert.InRange(rect.Width, width - 1, width + 1);
        Assert.InRange(rect.Height, height - 1, height + 1);
    }

    static void ClickAt(HeadlessApp app, float x, float y)
    {
        var p = new Point(x, y);
        app.Window.SendPointer(new RawPointerEvent(RawPointerEventType.Move, PointerType.Mouse, 1, p, PointerButtons.None, PointerButtons.None, KeyModifiers.None, TimeSpan.Zero, 0.5f, 0, 0));
        app.Window.SendPointer(new RawPointerEvent(RawPointerEventType.Down, PointerType.Mouse, 1, p, PointerButtons.Left, PointerButtons.Left, KeyModifiers.None, TimeSpan.Zero, 0.5f, 0, 0));
        app.Window.SendPointer(new RawPointerEvent(RawPointerEventType.Up, PointerType.Mouse, 1, p, PointerButtons.Left, PointerButtons.None, KeyModifiers.None, TimeSpan.Zero, 0.5f, 0, 0));
        app.Pump(3);
    }

    [Fact]
    public void Headless_AgentActivityOverlay_ShowsStatsSwitchesPeriodsRefreshesCopiesAndClears()
    {
        using var ws = new TempWorkspace("agent-activity-ui");
        string ledger = ws.PathOf("账本 目录/ledger.jsonl");
        string searchPath = ws.Write("docs/报告 2026.txt", "needle content SECRET_NOT_IN_LEDGER");
        DateTime now = DateTime.UtcNow;
        Append(ledger, now.AddMinutes(-30), "claude-code", "awaf_search_files", "search", "search",
            durationMs: 12, bytes: 150, count: 2, query: "needle", paths: [searchPath]);
        Append(ledger, now.AddHours(-2), "claude-code", "awaf_create_file", "write", "create",
            durationMs: 30, bytes: 256, count: 1, paths: [ws.PathOf("created.txt")]);
        Append(ledger, now.AddHours(-3), "codex", "awaf_list_directory", "list", "list", durationMs: 5, bytes: 1024, count: 4);
        Append(ledger, now.AddHours(-4), "codex", "awaf_delete", "write", "delete", success: false, blocked: true,
            durationMs: 70, error: "需要确认");
        Append(ledger, now.AddHours(-5), "cursor", "awaf_write_file", "write", "write", success: false,
            durationMs: 80, error: "磁盘已满");
        Append(ledger, now.AddDays(-3), "codex", "awaf_search_files", "search", "search",
            durationMs: 15, bytes: 50, count: 1, query: "old-query");
        Append(ledger, now.AddDays(-10), "cursor", "awaf_read_text", "read", "read", durationMs: 25, bytes: 2048);

        using var store = NewUiStore();
        store.AgentLedgerPathOverride = ledger;
        using var app = HeadlessApp.Start(store, 1440, 900);
        app.Pump(3);
        Assert.Equal(ledger, store.AgentActivityLedgerPath);

        // Open from the sidebar footer entry.
        app.Click(app.RequireById("side-agent-activity"));
        WaitForSnapshot(app, store, "24h", 5);
        Assert.True(store.AgentActivityOpen.Peek());
        Assert.NotNull(app.FindById("agent-activity-overlay"));
        Assert.NotNull(app.FindById("agent-activity-panel"));
        AssertFullViewport(app.RequireById("agent-activity-overlay"), 1440, 900);
        var panelRect = app.RequireById("agent-activity-panel").BoundingRect;
        Assert.InRange(panelRect.X, 0, 1440 - panelRect.Width + 0.5);
        Assert.InRange(panelRect.Y, 0, 900 - panelRect.Height + 0.5);

        Assert.Contains("AI 活动", app.RequireById("agent-activity-panel").TextContent);
        Assert.Contains("近 24 小时", app.RequireById("agent-activity-subtitle").TextContent);
        Assert.Contains("5 次调用", app.RequireById("agent-activity-subtitle").TextContent);
        Assert.Contains("3 个 AI", app.RequireById("agent-activity-subtitle").TextContent);
        Assert.Contains(ledger, app.RequireById("agent-activity-ledger-path").TextContent);
        Assert.NotNull(app.FindById("aa-timeline"));

        Assert.Equal("5", app.RequireById("aa-total-calls").TextContent);
        Assert.Equal("1", app.RequireById("aa-total-search").TextContent);
        Assert.Equal("3", app.RequireById("aa-total-write").TextContent); // 2 writes + 1 delete
        Assert.Equal("2", app.RequireById("aa-total-errors").TextContent); // 1 failure + 1 blocked
        Assert.Contains("读取 1", app.RequireById("agent-activity-cards").TextContent);

        // Summary cards expose bytes and latency too.
        Assert.NotNull(app.FindById("aa-total-bytes"));
        Assert.Contains("P50", app.RequireById("aa-total-latency").TextContent);
        Assert.Equal("3", app.RequireById("aa-agent-count").TextContent);
        // 3 AI rows, sorted by calls desc then name.
        var claudeRow = app.RequireById("aa-agent-claude-code");
        var codexRow = app.RequireById("aa-agent-codex");
        var cursorRow = app.RequireById("aa-agent-cursor");
        Assert.NotNull(claudeRow);
        Assert.NotNull(codexRow);
        Assert.NotNull(cursorRow);
        Assert.Contains("claude-code", claudeRow.TextContent);
        Assert.Contains("2 次调用", claudeRow.TextContent);
        Assert.Contains("搜索 1", claudeRow.TextContent);
        Assert.Contains("读取 0", claudeRow.TextContent);
        Assert.Contains("写入 1", claudeRow.TextContent);
        Assert.Contains("删除 0", claudeRow.TextContent);
        Assert.Contains("失败 0", claudeRow.TextContent);
        Assert.Contains("拦截 0", claudeRow.TextContent);
        Assert.Contains("P50 12 ms", claudeRow.TextContent);
        Assert.Contains("P95 30 ms", claudeRow.TextContent);
        Assert.Contains("406 B", claudeRow.TextContent);
        Assert.Contains("codex", codexRow.TextContent);
        Assert.Contains("读取 1", codexRow.TextContent);
        Assert.Contains("删除 1", codexRow.TextContent);
        Assert.Contains("拦截 1", codexRow.TextContent);
        Assert.Contains("失败 1", cursorRow.TextContent);
        Assert.Equal("aa-agent-claude-code", claudeRow.Id);
        Assert.True(claudeRow.BoundingRect.Y <= codexRow.BoundingRect.Y);

        // Recent entries newest first, with query/paths/status/bytes/error details.
        Assert.NotNull(app.FindById("aa-entry-0"));
        Assert.NotNull(app.FindById("aa-entry-4"));
        Assert.Null(app.FindById("aa-entry-5"));
        string entry0 = app.RequireById("aa-entry-0").TextContent;
        Assert.Contains("claude-code", entry0);
        Assert.Contains("awaf_search_files", entry0);
        Assert.Contains("查询：needle", entry0);
        Assert.Contains("报告 2026.txt", entry0);
        Assert.Contains("成功", entry0);
        Assert.Contains("12 ms", entry0);
        Assert.Contains("2 项", entry0);
        Assert.Contains("150 B", entry0);
        string blockedEntry = app.RequireById("aa-entry-3").TextContent;
        Assert.Contains("codex", blockedEntry);
        Assert.Contains("已拦截", blockedEntry);
        Assert.Contains("错误：需要确认", blockedEntry);
        string failedEntry = app.RequireById("aa-entry-4").TextContent;
        Assert.Contains("cursor", failedEntry);
        Assert.Contains("失败", failedEntry);
        Assert.Contains("错误：磁盘已满", failedEntry);
        Assert.DoesNotContain("SECRET_NOT_IN_LEDGER", app.RequireById("agent-activity-panel").TextContent);

        // Copy JSON report.
        app.Click(app.RequireById("agent-activity-copy"));
        Assert.True(app.WaitUntil(() => !string.IsNullOrEmpty(app.Platform.HeadlessClipboard.Text)), "clipboard was not populated with the report");
        string? copied = app.Platform.HeadlessClipboard.Text;
        Assert.False(string.IsNullOrEmpty(copied));
        string copiedText = copied!;
        Assert.DoesNotContain("SECRET_NOT_IN_LEDGER", copiedText);
        using (var doc = JsonDocument.Parse(copiedText))
        {
            Assert.Equal("24h", doc.RootElement.GetProperty("period").GetString());
            Assert.Equal(5, doc.RootElement.GetProperty("totals").GetProperty("calls").GetInt32());
            Assert.Equal(3, doc.RootElement.GetProperty("clients").GetArrayLength());
            Assert.Equal("needle", doc.RootElement.GetProperty("recent")[0].GetProperty("query").GetString());
        }
        Assert.True(app.WaitUntil(() => store.Notice.Peek() is { Kind: NoticeKind.Success } notice && notice.Text.Contains("已复制")));

        // Period switching: 7d adds the 3-day-old search, 30d adds the 10-day-old read.
        app.Click(app.RequireById("agent-activity-period-7d"));
        WaitForSnapshot(app, store, "7d", 6);
        Assert.Equal("6", app.RequireById("aa-total-calls").TextContent);
        Assert.Equal("2", app.RequireById("aa-total-search").TextContent);
        Assert.Contains("is-active", app.RequireById("agent-activity-period-7d").Classes);
        Assert.DoesNotContain("is-active", app.RequireById("agent-activity-period-24h").Classes);
        Assert.NotNull(app.FindById("aa-entry-5"));
        Assert.Contains("old-query", app.RequireById("aa-entry-5").TextContent);

        app.Click(app.RequireById("agent-activity-period-30d"));
        WaitForSnapshot(app, store, "30d", 7);
        Assert.Equal("7", app.RequireById("aa-total-calls").TextContent);
        Assert.Equal("2", app.RequireById("aa-total-search").TextContent);
        Assert.NotNull(app.FindById("aa-entry-6"));
        Assert.Contains("awaf_read_text", app.RequireById("aa-entry-6").TextContent);

        app.Click(app.RequireById("agent-activity-period-24h"));
        WaitForSnapshot(app, store, "24h", 5);
        Assert.Equal("5", app.RequireById("aa-total-calls").TextContent);

        // Refresh after a new ledger append.
        Append(ledger, DateTime.UtcNow, "claude-code", "awaf_read_text", "read", "read",
            durationMs: 9, bytes: 4096, count: 1, paths: [searchPath]);
        app.Click(app.RequireById("agent-activity-refresh"));
        WaitForSnapshot(app, store, "24h", 6);
        Assert.Equal("6", app.RequireById("aa-total-calls").TextContent);
        Assert.Contains("awaf_read_text", app.RequireById("aa-entry-0").TextContent);
        Assert.Contains("4 KB", app.RequireById("aa-entry-0").TextContent);

        // Clear requires confirmation, clears the ledger file, and refreshes to the empty state.
        app.Click(app.RequireById("agent-activity-clear"));
        app.Pump(3);
        Assert.Equal(DialogKind.Confirm, store.Dialog.Peek()?.Kind);
        Assert.NotNull(app.FindById("dialog-confirm"));
        app.Click(app.RequireById("dialog-confirm"));
        Assert.True(app.WaitUntil(() =>
        {
            try
            {
                return !store.AgentActivityLoading.Peek() &&
                    store.AgentActivitySnapshot is { TotalRecords: 0, LedgerExists: true } &&
                    new FileInfo(ledger).Length == 0;
            }
            catch { return false; }
        }));
        app.Pump(4);
        Assert.True(store.AgentActivityOpen.Peek());
        Assert.Equal("0", app.RequireById("aa-total-calls").TextContent);
        string emptyText = app.RequireById("agent-activity-empty").TextContent;
        Assert.Contains("暂无 AI 调用记录", emptyText);
        Assert.Contains("在设置 → AI 集成与 MCP 一键接入后，AI 的搜索与文件操作会记录在这里（仅元数据，不含文件内容）", emptyText);
        Assert.NotNull(app.FindById("agent-activity-recent-empty"));
        Assert.Contains("已清空 AI 活动记录", store.Notice.Peek()?.Text ?? "");

        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.False(store.AgentActivityOpen.Peek());
        Assert.Null(app.FindById("agent-activity-overlay"));
        AssertNoDiagnostics(app);
    }

    [Fact]
    public void Headless_AgentActivityOverlay_EmptyStatePaletteEscapeBackdropAndMutualExclusion()
    {
        using var store = NewUiStore();
        using var app = HeadlessApp.Start(store, 1440, 900);
        app.Pump(3);

        // Sidebar entry opens an isolated empty view (no ledger resolved, no warning).
        Assert.NotNull(app.FindById("side-agent-activity"));
        app.Click(app.RequireById("side-agent-activity"));
        app.Pump(4);
        Assert.True(store.AgentActivityOpen.Peek());
        Assert.False(store.AgentActivityLoading.Peek());
        Assert.NotNull(app.FindById("agent-activity-overlay"));
        Assert.NotNull(app.FindById("agent-activity-panel"));
        AssertFullViewport(app.RequireById("agent-activity-overlay"), 1440, 900);
        Assert.Equal("0", app.RequireById("aa-total-calls").TextContent);
        Assert.Contains("记录文件：未启用", app.RequireById("agent-activity-ledger-path").TextContent);
        string emptyText = app.RequireById("agent-activity-empty").TextContent;
        Assert.Contains("暂无 AI 调用记录", emptyText);
        Assert.Contains("仅元数据，不含文件内容", emptyText);
        Assert.NotNull(app.FindById("agent-activity-recent-empty"));
        Assert.NotNull(app.FindById("agent-activity-period-24h"));
        Assert.NotNull(app.FindById("agent-activity-period-7d"));
        Assert.NotNull(app.FindById("agent-activity-period-30d"));
        Assert.NotNull(app.FindById("agent-activity-refresh"));
        Assert.NotNull(app.FindById("agent-activity-copy"));
        Assert.NotNull(app.FindById("agent-activity-clear"));
        Assert.NotNull(app.FindById("agent-activity-close"));
        Assert.True(app.RequireById("agent-activity-clear").IsDisabled);
        Assert.DoesNotContain("disabled", app.RequireById("agent-activity-copy").Classes);
        Assert.Contains("is-active", app.RequireById("agent-activity-period-24h").Classes);

        // Backdrop click outside the panel closes the modal.
        ClickAt(app, 6f, 6f);
        Assert.False(store.AgentActivityOpen.Peek());
        Assert.Null(app.FindById("agent-activity-overlay"));

        // Command palette entry has expected metadata and opens the overlay.
        var item = store.BuildPaletteItems("AI 活动").FirstOrDefault(i => i.Id == "cmd-agent-activity");
        Assert.NotNull(item);
        Assert.Equal("AI 活动", item!.Title);
        Assert.Contains("按 AI 区分", item.Subtitle);
        Assert.Contains("mcp", item.Keywords.ToLowerInvariant());
        store.ExecutePaletteItem(item);
        app.Pump(4);
        Assert.True(store.AgentActivityOpen.Peek());
        Assert.NotNull(app.FindById("agent-activity-overlay"));

        // Esc closes.
        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.False(store.AgentActivityOpen.Peek());
        Assert.Null(app.FindById("agent-activity-overlay"));

        // Mutual exclusion with Task Center and History in both directions.
        store.OpenTaskCenter();
        app.Pump(3);
        Assert.True(store.TaskCenterOpen.Peek());
        store.OpenAgentActivity();
        app.Pump(4);
        Assert.False(store.TaskCenterOpen.Peek());
        Assert.False(store.HistoryOpen.Peek());
        Assert.True(store.AgentActivityOpen.Peek());
        Assert.Null(app.FindById("task-center-overlay"));
        Assert.NotNull(app.FindById("agent-activity-overlay"));

        store.OpenHistory();
        app.Pump(3);
        Assert.True(store.HistoryOpen.Peek());
        Assert.False(store.AgentActivityOpen.Peek());
        Assert.Null(app.FindById("agent-activity-overlay"));
        Assert.NotNull(app.FindById("history-overlay"));

        store.OpenAgentActivity();
        app.Pump(4);
        Assert.True(store.AgentActivityOpen.Peek());
        Assert.False(store.HistoryOpen.Peek());
        Assert.Null(app.FindById("history-overlay"));

        store.OpenTaskCenter();
        app.Pump(3);
        Assert.True(store.TaskCenterOpen.Peek());
        Assert.False(store.AgentActivityOpen.Peek());
        store.CloseTaskCenter();
        app.Pump(3);

        app.Click(app.RequireById("side-agent-activity"));
        app.Pump(4);
        Assert.True(store.AgentActivityOpen.Peek());
        app.Click(app.RequireById("agent-activity-close"));
        app.Pump(3);
        Assert.False(store.AgentActivityOpen.Peek());
        Assert.Null(app.FindById("agent-activity-overlay"));
        AssertNoDiagnostics(app);
    }

    [Fact]
    public void AgentActivity_CssAndThemes_StayIsolatedAndRenderWithoutDiagnostics()
    {
        string css = AppStyles.Css;
        Assert.Contains(".agent-activity-backdrop { position: fixed; left: 0; top: 0; right: 0; bottom: 0; z-index: 47;", css);
        Assert.Contains(".agent-activity-backdrop.solid-mode { background-color: var(--solid-overlay-dim); backdrop-filter: none; }", css);
        Assert.Contains(".app-scope.solid-mode .agent-activity-panel", css);
        Assert.Contains(".app-scope.solid-mode .aa-agent-row", css);
        Assert.Contains(".aa-entry-row.status-blocked .aa-entry-icon", css);

        using var ws = new TempWorkspace("agent-activity-theme");
        string ledger = ws.PathOf("ledger.jsonl");
        Append(ledger, DateTime.UtcNow.AddMinutes(-5), "claude-code", "awaf_search_files", "search", "search",
            durationMs: 10, bytes: 64, count: 1, query: "needle");
        using var store = NewUiStore();
        store.AgentLedgerPathOverride = ledger;
        using var app = HeadlessApp.Start(store, 1280, 800);
        store.OpenAgentActivity();
        Assert.True(app.WaitUntil(() => store.AgentActivitySnapshot?.TotalRecords == 1 && !store.AgentActivityLoading.Peek()));
        app.Pump(4);

        store.SolidMode.Value = false;
        store.IsLight.Value = false;
        app.Pump(4);

        var overlay = app.RequireById("agent-activity-overlay");
        Assert.Contains("app-scope", overlay.ClassNames());
        Assert.DoesNotContain("solid-mode", overlay.ClassNames());

        store.IsLight.Value = true;
        app.Pump(4);
        overlay = app.RequireById("agent-activity-overlay");
        Assert.Contains("theme-light", overlay.ClassNames());
        Assert.Contains("claude-code", app.RequireById("aa-agent-claude-code").TextContent);

        store.IsLight.Value = false;
        store.SolidMode.Value = true;
        app.Pump(4);
        overlay = app.RequireById("agent-activity-overlay");
        Assert.Contains("theme-dark", overlay.ClassNames());
        Assert.Contains("solid-mode", overlay.ClassNames());
        Assert.NotNull(app.FindById("aa-entry-0"));

        store.SolidMode.Value = false;
        store.ReduceMotion.Value = true;
        app.Pump(4);
        Assert.NotNull(app.FindById("agent-activity-panel"));
        AssertNoDiagnostics(app);
    }
}
