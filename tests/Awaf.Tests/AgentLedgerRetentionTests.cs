using System.Text;
using System.Text.Json;
using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class AgentLedgerRetentionTests
{
    static readonly DateTime Now = new(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);
    static readonly UTF8Encoding Utf8 = new(false);

    static string JsonLine(
        DateTime timestampUtc,
        string sessionId,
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
        string[]? paths = null,
        string? error = null)
    {
        return AgentLedger.Serialize(new AgentAuditRecord
        {
            TimestampUtc = timestampUtc,
            SessionId = sessionId,
            Client = client,
            Tool = tool,
            Category = category,
            Operation = operation,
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

    static List<JsonElement> ReadFileRecords(string file)
    {
        var records = new List<JsonElement>();
        if (!File.Exists(file)) return records;
        foreach (string line in File.ReadAllLines(file, Utf8))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            records.Add(doc.RootElement.Clone());
        }
        return records;
    }

    static List<JsonElement> ReadRecords(string ledger)
    {
        var records = new List<JsonElement>();
        foreach (string file in AgentLedger.EnumerateExistingLedgerFiles(ledger))
            records.AddRange(ReadFileRecords(file));
        return records;
    }

    static void WriteNearLimit(string path, long targetBytes, bool append = false)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string filler = JsonLine(Now.AddHours(-1), "filler", "filler-ai");
        int lineBytes = Utf8.GetByteCount(filler) + 1;
        long existing = append && File.Exists(path) ? new FileInfo(path).Length : 0;
        long remaining = Math.Max(0, targetBytes - existing);
        long count = remaining / lineBytes;
        using var stream = new FileStream(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write,
            FileShare.ReadWrite | FileShare.Delete, 64 * 1024);
        using var writer = new StreamWriter(stream, Utf8, 64 * 1024);
        for (long i = 0; i < count; i++)
        {
            writer.Write(filler);
            writer.Write('\n');
        }
    }

    [Fact]
    public void Append_RotatesAtEightMiBBoundary_KeepsAtMostThreeRotatedFiles()
    {
        using var ws = new TempWorkspace("ledger-rotate");
        string ledger = ws.PathOf("data/ledger.jsonl");
        WriteNearLimit(ledger, AgentLedger.MaxLedgerBytes - 16);
        long prefillLength = new FileInfo(ledger).Length;
        Assert.InRange(prefillLength, AgentLedger.MaxLedgerBytes - 2048, AgentLedger.MaxLedgerBytes);

        AgentAuditRecord Record(string sessionId) => new()
        {
            TimestampUtc = Now,
            SessionId = sessionId,
            Client = "claude-code",
            Tool = "awaf_read_text",
            Category = "read",
            Operation = "read",
            Paths = [new string('p', 200)],
            Success = true,
            DurationMs = 2,
        };

        // First append pushes the current file past the limit, so the filler rotates to .1 first.
        Assert.True(AgentLedger.Append(ledger, Record("s1")));
        Assert.True(File.Exists(ledger));
        Assert.True(File.Exists(ledger + ".1"));
        Assert.False(File.Exists(ledger + ".2"));
        Assert.True(new FileInfo(ledger).Length <= AgentLedger.MaxLedgerBytes);
        var current1 = ReadFileRecords(ledger);
        Assert.Single(current1);
        Assert.Equal("s1", current1[0].GetProperty("sessionId").GetString());
        Assert.InRange(new FileInfo(ledger + ".1").Length, AgentLedger.MaxLedgerBytes - 2048, AgentLedger.MaxLedgerBytes);
        Assert.Contains(ReadFileRecords(ledger + ".1"), r => r.GetProperty("sessionId").GetString() == "filler");

        // Fill current again and append s2: .1 moves to .2, current moves to .1.
        WriteNearLimit(ledger, AgentLedger.MaxLedgerBytes - 16, append: true);
        Assert.True(AgentLedger.Append(ledger, Record("s2")));
        Assert.True(File.Exists(ledger + ".1"));
        Assert.True(File.Exists(ledger + ".2"));
        Assert.False(File.Exists(ledger + ".3"));
        Assert.True(new FileInfo(ledger).Length <= AgentLedger.MaxLedgerBytes);
        var rotated2 = ReadFileRecords(ledger + ".2");
        Assert.Contains(rotated2, r => r.GetProperty("sessionId").GetString() == "filler");

        // Third rotation fills .3.
        WriteNearLimit(ledger, AgentLedger.MaxLedgerBytes - 16, append: true);
        Assert.True(AgentLedger.Append(ledger, Record("s3")));
        Assert.True(File.Exists(ledger + ".1"));
        Assert.True(File.Exists(ledger + ".2"));
        Assert.True(File.Exists(ledger + ".3"));
        Assert.False(File.Exists(ledger + ".4"));
        var oldest3 = ReadFileRecords(ledger + ".3");
        Assert.Contains(oldest3, r => r.GetProperty("sessionId").GetString() == "filler");
        Assert.Equal("s3", Assert.Single(ReadFileRecords(ledger)).GetProperty("sessionId").GetString());

        // Fourth rotation keeps all three earlier records in rotated files and drops the oldest filler.
        WriteNearLimit(ledger, AgentLedger.MaxLedgerBytes - 16, append: true);
        Assert.True(AgentLedger.Append(ledger, Record("s4")));
        Assert.True(File.Exists(ledger + ".1"));
        Assert.True(File.Exists(ledger + ".2"));
        Assert.True(File.Exists(ledger + ".3"));
        Assert.False(File.Exists(ledger + ".4"));
        Assert.Equal(4, AgentLedger.EnumerateExistingLedgerFiles(ledger).Count);
        Assert.Equal("s4", Assert.Single(ReadFileRecords(ledger)).GetProperty("sessionId").GetString());
        var sessionsAfterFour = ReadRecords(ledger)
            .Select(r => r.GetProperty("sessionId").GetString())
            .OfType<string>()
            .Where(s => s.StartsWith('s'))
            .ToList();
        Assert.Equal(["s1", "s2", "s3", "s4"], sessionsAfterFour.OrderBy(s => s).ToArray());

        // Fifth rotation drops the oldest rotated file (s1) while keeping only three rotated files.
        WriteNearLimit(ledger, AgentLedger.MaxLedgerBytes - 16, append: true);
        Assert.True(AgentLedger.Append(ledger, Record("s5")));
        Assert.True(File.Exists(ledger + ".1"));
        Assert.True(File.Exists(ledger + ".2"));
        Assert.True(File.Exists(ledger + ".3"));
        Assert.False(File.Exists(ledger + ".4"));
        Assert.Equal(4, AgentLedger.EnumerateExistingLedgerFiles(ledger).Count);
        var sessionsAfterFive = ReadRecords(ledger)
            .Select(r => r.GetProperty("sessionId").GetString())
            .OfType<string>()
            .Where(s => s.StartsWith('s'))
            .ToList();
        Assert.Equal(["s2", "s3", "s4", "s5"], sessionsAfterFive.OrderBy(s => s).ToArray());
        Assert.Equal("s5", Assert.Single(ReadFileRecords(ledger)).GetProperty("sessionId").GetString());

        // Newest-first rotated order in Enumeration: .1 then .2 then .3 then current oldest-first for reading.
        IReadOnlyList<string> files = AgentLedger.EnumerateExistingLedgerFiles(ledger);
        Assert.Equal(ledger + ".3", files[0]);
        Assert.Equal(ledger + ".2", files[1]);
        Assert.Equal(ledger + ".1", files[2]);
        Assert.Equal(ledger, files[3]);
        foreach (string file in files)
            Assert.True(new FileInfo(file).Length <= AgentLedger.MaxLedgerBytes, $"{file} exceeded cap");
    }

    [Fact]
    public void Append_ConcurrentThreadsAcrossRotation_PreserveEveryValidLineUnique()
    {
        using var ws = new TempWorkspace("ledger-rotate-concurrent");
        string ledger = ws.PathOf("ledger.jsonl");
        WriteNearLimit(ledger, AgentLedger.MaxLedgerBytes - 1024);
        const int total = 96;
        Parallel.For(0, total, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            var record = new AgentAuditRecord
            {
                TimestampUtc = Now.AddMilliseconds(i),
                SessionId = "concurrent-" + i,
                Client = "parallel-ai",
                Tool = "awaf_read_text",
                Category = "read",
                Operation = "read",
                Paths = [@"C:\Temp\file-" + i],
                Count = 1,
                Bytes = i,
                DurationMs = i,
                Success = true,
            };
            Assert.True(AgentLedger.Append(ledger, record));
        });

        Assert.False(File.Exists(ledger + ".4"));
        Assert.True(File.Exists(ledger + ".1"));
        IReadOnlyList<string> files = AgentLedger.EnumerateExistingLedgerFiles(ledger);
        Assert.InRange(files.Count, 2, 4);
        foreach (string file in files)
            Assert.True(new FileInfo(file).Length <= AgentLedger.MaxLedgerBytes, $"{file} exceeded cap");

        var appended = new List<string>();
        int fillerRecords = 0;
        foreach (JsonElement record in ReadRecords(ledger))
        {
            Assert.Equal(JsonValueKind.Object, record.ValueKind);
            string sessionId = record.GetProperty("sessionId").GetString()!;
            if (sessionId == "filler")
            {
                fillerRecords++;
                continue;
            }
            Assert.Equal("parallel-ai", record.GetProperty("client").GetString());
            Assert.True(record.GetProperty("success").GetBoolean());
            appended.Add(sessionId);
        }
        Assert.True(fillerRecords > 0);
        Assert.Equal(total, appended.Count);
        Assert.Equal(total, appended.Distinct(StringComparer.Ordinal).Count());
        for (int i = 0; i < total; i++)
            Assert.Contains("concurrent-" + i, appended);
    }

    [Fact]
    public void BuildSnapshot_ReadsCurrentAndRotatedLedgers_WithinBoundedLinesAndOrdering()
    {
        using var ws = new TempWorkspace("ledger-rotate-stats");
        string ledger = ws.PathOf("rotated/ledger.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(ledger)!);
        File.WriteAllText(ledger + ".3", JsonLine(Now.AddHours(-5), "r3", "claude-code", durationMs: 30, bytes: 10) + "\n", Utf8);
        File.WriteAllText(ledger + ".2", JsonLine(Now.AddHours(-4), "r2", "codex", durationMs: 40, bytes: 20) + "\n", Utf8);
        File.WriteAllText(ledger + ".1", JsonLine(Now.AddHours(-3), "r1", "claude-code", durationMs: 50, bytes: 30) + "\n", Utf8);
        File.WriteAllText(ledger, JsonLine(Now.AddHours(-2), "r0", "cursor", durationMs: 60, bytes: 40) + "\n", Utf8);

        var snapshot = AgentActivityService.BuildSnapshot(ledger, "24h", Now);
        Assert.True(snapshot.LedgerExists);
        Assert.Null(snapshot.Error);
        Assert.False(snapshot.Truncated);
        Assert.Equal(4, snapshot.LinesRead);
        Assert.Equal(4, snapshot.ParsedRecords);
        Assert.Equal(4, snapshot.TotalRecords);
        Assert.Equal(4, snapshot.Totals.Calls);
        Assert.Equal(100, snapshot.Totals.BytesTotal);
        Assert.Equal(60, snapshot.Totals.P95Ms);
        Assert.Equal(3, snapshot.Clients.Count);
        Assert.Equal("claude-code", snapshot.Clients[0].Client);
        Assert.Equal(2, snapshot.Clients[0].Calls);
        Assert.Equal(["cursor", "claude-code", "codex", "claude-code"], snapshot.Recent.Select(r => r.Client).ToArray());
        Assert.Equal([40L, 30L, 20L, 10L], snapshot.Recent.Select(r => r.Bytes).ToArray());
        Assert.Equal(4, snapshot.Timeline.Sum(b => b.Calls));

        // maxLines budget spans files oldest-to-newest so the first physical lines are read and truncation reported.
        var capped = AgentActivityService.BuildSnapshot(ledger, "24h", Now, maxLines: 2);
        Assert.True(capped.LedgerExists);
        Assert.Equal(2, capped.LinesRead);
        Assert.Equal(2, capped.TotalRecords);
        Assert.True(capped.Truncated);
        Assert.Equal(30, capped.Totals.BytesTotal);

        var exact = AgentActivityService.BuildSnapshot(ledger, "24h", Now, maxLines: 4);
        Assert.Equal(4, exact.TotalRecords);
        Assert.False(exact.Truncated);

        // Current file missing while rotated files exist still produces stats.
        File.Delete(ledger);
        var rotatedOnly = AgentActivityService.BuildSnapshot(ledger, "24h", Now);
        Assert.True(rotatedOnly.LedgerExists);
        Assert.Equal(3, rotatedOnly.TotalRecords);
        Assert.Equal(60, rotatedOnly.Totals.BytesTotal);
        Assert.False(rotatedOnly.Truncated);

        // New append recreates current next to surviving rotated files; records are not double counted.
        Assert.True(AgentLedger.Append(ledger, new AgentAuditRecord
        {
            TimestampUtc = Now.AddHours(-1),
            SessionId = "rnew",
            Client = "new-ai",
            Tool = "awaf_list_directory",
            Category = "list",
            Operation = "list",
            Bytes = 50,
            Count = 1,
            DurationMs = 10,
            Success = true,
        }));
        var recreated = AgentActivityService.BuildSnapshot(ledger, "24h", Now);
        Assert.True(recreated.LedgerExists);
        Assert.Equal(4, recreated.TotalRecords);
        Assert.Equal(110, recreated.Totals.BytesTotal);
        Assert.Equal("new-ai", recreated.Recent[0].Client);

        // No files at all remains an empty snapshot.
        File.Delete(ledger);
        File.Delete(ledger + ".1");
        File.Delete(ledger + ".2");
        File.Delete(ledger + ".3");
        var missing = AgentActivityService.BuildSnapshot(ledger, "24h", Now);
        Assert.False(missing.LedgerExists);
        Assert.Equal(0, missing.TotalRecords);
    }

    [Fact]
    public void ClearLedger_TruncatesCurrentAndDeletesAllRotatedFiles()
    {
        using var ws = new TempWorkspace("ledger-rotate-clear");
        string ledger = ws.PathOf("ledger.jsonl");
        File.WriteAllText(ledger + ".3", JsonLine(Now.AddHours(-4), "c3") + "\n", Utf8);
        File.WriteAllText(ledger + ".2", JsonLine(Now.AddHours(-3), "c2") + "\n", Utf8);
        File.WriteAllText(ledger + ".1", JsonLine(Now.AddHours(-2), "c1") + "\n", Utf8);
        File.WriteAllText(ledger, JsonLine(Now.AddHours(-1), "c0") + "\n", Utf8);
        Assert.Equal(4, AgentActivityService.BuildSnapshot(ledger, "24h", Now).TotalRecords);

        Assert.True(AgentActivityService.ClearLedger(ledger));
        Assert.True(File.Exists(ledger));
        Assert.Equal(0, new FileInfo(ledger).Length);
        Assert.False(File.Exists(ledger + ".1"));
        Assert.False(File.Exists(ledger + ".2"));
        Assert.False(File.Exists(ledger + ".3"));
        var cleared = AgentActivityService.BuildSnapshot(ledger, "24h", Now);
        Assert.True(cleared.LedgerExists);
        Assert.Equal(0, cleared.LinesRead);
        Assert.Equal(0, cleared.TotalRecords);

        // The writer keeps working after clear.
        Assert.True(AgentLedger.Append(ledger, new AgentAuditRecord
        {
            TimestampUtc = Now,
            SessionId = "after-clear",
            Client = "ai",
            Tool = "awaf_read_text",
            Category = "read",
            Operation = "read",
            Success = true,
        }));
        Assert.Equal(1, AgentActivityService.BuildSnapshot(ledger, "24h", Now).TotalRecords);

        // Current file absent but rotated files present: rotated files are removed and true is returned.
        File.Delete(ledger);
        File.WriteAllText(ledger + ".1", JsonLine(Now.AddHours(-2), "o1") + "\n", Utf8);
        File.WriteAllText(ledger + ".2", JsonLine(Now.AddHours(-3), "o2") + "\n", Utf8);
        Assert.True(AgentActivityService.ClearLedger(ledger));
        Assert.False(File.Exists(ledger + ".1"));
        Assert.False(File.Exists(ledger + ".2"));

        // Existing invalid-path semantics are preserved.
        Assert.False(AgentActivityService.ClearLedger(ws.Dir("a-directory")));
        Assert.False(AgentActivityService.ClearLedger(null));
        Assert.False(AgentActivityService.ClearLedger("   "));
        Assert.False(AgentActivityService.ClearLedger("bad\0path"));
        Assert.True(AgentActivityService.ClearLedger(ws.PathOf("not-there.jsonl")));
        Assert.False(AgentActivityService.LedgerExists(ws.PathOf("not-there.jsonl")));
        Assert.False(AgentActivityService.LedgerExists(null));
        Assert.False(AgentActivityService.LedgerExists(""));
    }

    [Fact]
    public void Store_AgentActivity_ReadsAndClearsRotatedLedgers()
    {
        using var ws = new TempWorkspace("ledger-rotate-store");
        string ledger = ws.PathOf("ledger.jsonl");
        DateTime now = DateTime.UtcNow;
        File.WriteAllText(ledger + ".1", JsonLine(now.AddMinutes(-5), "old", "claude-code", bytes: 12) + "\n", Utf8);
        File.WriteAllText(ledger, JsonLine(now.AddMinutes(-1), "new", "codex", bytes: 24) + "\n", Utf8);

        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        store.AgentLedgerPathOverride = ledger;
        Assert.True(AgentActivityService.LedgerExists(ledger));
        store.OpenAgentActivity();
        Assert.False(store.AgentActivityLoading.Peek());
        var snapshot = store.AgentActivitySnapshot;
        Assert.NotNull(snapshot);
        Assert.Equal(2, snapshot!.TotalRecords);
        Assert.Equal(36, snapshot.Totals.BytesTotal);
        Assert.Equal(["codex", "claude-code"], snapshot.Recent.Select(r => r.Client).ToArray());

        Assert.True(store.ClearAgentActivityLedger());
        Assert.True(File.Exists(ledger));
        Assert.False(File.Exists(ledger + ".1"));
        Assert.Equal(0, store.AgentActivitySnapshot!.TotalRecords);
    }
}
