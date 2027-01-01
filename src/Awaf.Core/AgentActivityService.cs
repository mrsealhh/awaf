using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Awaf.Core;

/// <summary>Supported aggregation windows for <see cref="AgentActivityService"/>.</summary>
public static class AgentActivityPeriods
{
    public const string Last24Hours = "24h";
    public const string Last7Days = "7d";
    public const string Last30Days = "30d";

    public static readonly IReadOnlyList<string> All = [Last24Hours, Last7Days, Last30Days];

    /// <summary>Normalizes user/palette input to 24h, 7d or 30d (defaults to 24h).</summary>
    public static string Normalize(string? period)
    {
        switch ((period ?? "").Trim().ToLowerInvariant())
        {
            case "7d":
            case "7":
            case "7days":
            case "week":
                return Last7Days;
            case "30d":
            case "30":
            case "30days":
            case "month":
                return Last30Days;
            default:
                return Last24Hours;
        }
    }

    public static string Label(string? period) => Normalize(period) switch
    {
        Last7Days => Awaf.Core.Loc.T("近 7 天"),
        Last30Days => Awaf.Core.Loc.T("近 30 天"),
        _ => Awaf.Core.Loc.T("近 24 小时"),
    };

    public static string ShortLabel(string? period) => Normalize(period) switch
    {
        Last7Days => Awaf.Core.Loc.T("7 天"),
        Last30Days => Awaf.Core.Loc.T("30 天"),
        _ => Awaf.Core.Loc.T("24 小时"),
    };

    public static TimeSpan Window(string? period) => Normalize(period) switch
    {
        Last7Days => TimeSpan.FromDays(7),
        Last30Days => TimeSpan.FromDays(30),
        _ => TimeSpan.FromHours(24),
    };
}

/// <summary>Aggregated counts for one period. Failures exclude blocked calls (they have their own counter).</summary>
public sealed class AgentActivityTotals
{
    public int Calls { get; init; }
    public int Searches { get; init; }
    public int Reads { get; init; }
    public int Writes { get; init; }
    public int Deletes { get; init; }
    public int Failures { get; init; }
    public int Blocked { get; init; }
    public int DryRun { get; init; }
    public long BytesTotal { get; init; }
    public long BytesRead { get; init; }
    public long BytesWritten { get; init; }
    public int Clients { get; init; }
    public int Tools { get; init; }
    public double P50Ms { get; init; }
    public double P95Ms { get; init; }
}

/// <summary>Per-AI (client) activity breakdown, sorted by calls descending then client name.</summary>
public sealed class AgentActivityClientStat
{
    public string Client { get; init; } = "";
    public int Calls { get; init; }
    public int Searches { get; init; }
    public int Reads { get; init; }
    public int Writes { get; init; }
    public int Deletes { get; init; }
    public int Failures { get; init; }
    public int Blocked { get; init; }
    public int DryRun { get; init; }
    public long Bytes { get; init; }
    public long BytesRead { get; init; }
    public long BytesWritten { get; init; }
    public double P50Ms { get; init; }
    public double P95Ms { get; init; }
    public DateTime LastActiveUtc { get; init; }
}

/// <summary>Per-tool activity breakdown, sorted by calls descending then tool name.</summary>
public sealed class AgentActivityToolStat
{
    public string Tool { get; init; } = "";
    public int Calls { get; init; }
    public int Failures { get; init; }
    public int Blocked { get; init; }
    public int DryRun { get; init; }
    public double P50Ms { get; init; }
    public double P95Ms { get; init; }
}

/// <summary>One timeline bucket: hourly for 24h, daily for 7d/30d.</summary>
public sealed class AgentActivityBucket
{
    public DateTime BucketStartUtc { get; init; }
    public string Label { get; init; } = "";
    public int Calls { get; init; }
    public int Searches { get; init; }
    public int Reads { get; init; }
    public int Writes { get; init; }
    public int Deletes { get; init; }
    public int Failures { get; init; }
    public int Blocked { get; init; }
    public int DryRun { get; init; }
}

/// <summary>Compact metadata row for the recent activity timeline (no file contents).</summary>
public sealed class AgentActivityEntry
{
    public DateTime TimestampUtc { get; init; }
    public DateTime Timestamp => TimestampUtc;
    public string Client { get; init; } = "unknown";
    public string Tool { get; init; } = "";
    public string Category { get; init; } = "unknown";
    public string Operation { get; init; } = "unknown";
    public string? Query { get; init; }
    public IReadOnlyList<string> Paths { get; init; } = [];
    public int Count { get; init; }
    public long Bytes { get; init; }
    public double DurationMs { get; init; }
    public bool Success { get; init; }
    public bool Blocked { get; init; }
    public bool DryRun { get; init; }
    public string? Error { get; init; }
}

/// <summary>Bounded, immutable aggregation of the metadata-only AI audit ledger for one period.</summary>
public sealed class AgentActivitySnapshot
{
    public string Period { get; init; } = AgentActivityPeriods.Last24Hours;
    public string PeriodLabel { get; init; } = AgentActivityPeriods.Label(AgentActivityPeriods.Last24Hours);
    public DateTime GeneratedAtUtc { get; init; }
    public DateTime FromUtc { get; init; }
    public string LedgerPath { get; init; } = "";
    public bool LedgerExists { get; init; }
    public int LinesRead { get; init; }
    public int ParsedRecords { get; init; }
    /// <summary>Records whose timestamp falls inside the selected period (the records aggregated here).</summary>
    public int TotalRecords { get; init; }
    public int SkippedLines { get; init; }
    public int BlankLines { get; init; }
    public bool Truncated { get; init; }
    public string? Error { get; init; }
    public AgentActivityTotals Totals { get; init; } = new();
    public IReadOnlyList<AgentActivityClientStat> Clients { get; init; } = [];
    public IReadOnlyList<AgentActivityToolStat> Tools { get; init; } = [];
    public IReadOnlyList<AgentActivityBucket> Timeline { get; init; } = [];
    public IReadOnlyList<AgentActivityEntry> Recent { get; init; } = [];
}

/// <summary>
/// Reads the metadata-only <see cref="AgentLedger"/> JSONL file and aggregates calls, searches, reads,
/// writes, deletes, failures, blocks, bytes, latency percentiles, recent rows and timeline buckets.
/// Never reads or returns file contents; only the metadata fields written by <see cref="AgentLedger"/>.
/// </summary>
public static class AgentActivityService
{
    public const int DefaultMaxLines = 500_000;
    public const int MaxLineChars = 32 * 1024;
    public const int RecentLimit = 100;
    public const int MaxRecentPaths = 3;
    public const int MaxClientLength = 96;
    public const int MaxToolLength = 128;
    public const int MaxQueryLength = 240;
    public const int MaxPathLength = 240;
    public const int MaxErrorLength = 200;

    const int ReadBufferChars = 8192;

    /// <summary>
    /// Builds a snapshot for the period ending at <paramref name="nowUtc"/> (UTC; defaults to now).
    /// Missing/empty paths yield a valid empty snapshot; malformed, oversized and unparsable lines are skipped
    /// and only the first <paramref name="maxLines"/> physical lines are considered.
    /// </summary>
    public static AgentActivitySnapshot BuildSnapshot(
        string? ledgerPath,
        string? period = null,
        DateTime? nowUtc = null,
        int maxLines = DefaultMaxLines,
        CancellationToken cancellationToken = default)
    {
        string normalizedPeriod = AgentActivityPeriods.Normalize(period);
        DateTime now = NormalizeUtc(nowUtc ?? DateTime.UtcNow);
        DateTime fromUtc = now - AgentActivityPeriods.Window(normalizedPeriod);
        string displayPath = (ledgerPath ?? "").Trim();
        if (displayPath.Length == 0)
            return BuildEmpty(normalizedPeriod, now, "", null);

        // Read the current ledger plus any rotated ledgers (.1 newest .. .3 oldest) in oldest-to-newest order
        // so bounded maxLines keeps consistent physical order and recent entry sequence ties favor newer files.
        IReadOnlyList<string> ledgerFiles = AgentLedger.EnumerateExistingLedgerFiles(displayPath);
        if (ledgerFiles.Count == 0)
            return BuildEmpty(normalizedPeriod, now, displayPath, null);

        if (maxLines < 1) maxLines = 1;

        var overall = new TotalsAccumulator();
        var overallDurations = new List<double>(256);
        var clientMap = new Dictionary<string, ClientAccumulator>(StringComparer.OrdinalIgnoreCase);
        var toolMap = new Dictionary<string, ToolAccumulator>(StringComparer.OrdinalIgnoreCase);
        var buckets = CreateBuckets(normalizedPeriod, now);
        var recent = new List<RecentItem>(RecentLimit + 1);
        long recentSeq = 0;
        int linesRead = 0;
        int blankLines = 0;
        int skippedLines = 0;
        int parsedRecords = 0;
        int totalRecords = 0;
        bool truncated = false;
        string? readError = null;

        void ProcessLine(StringBuilder rawLine, bool oversized)
        {
            if (oversized)
            {
                skippedLines++;
                return;
            }
            if (rawLine.Length == 0)
            {
                blankLines++;
                return;
            }
            string text = rawLine.ToString();
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(text);
            }
            catch (JsonException)
            {
                skippedLines++;
                return;
            }
            using (document)
            {
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !TryReadTimestamp(root, out DateTime timestampUtc))
                {
                    skippedLines++;
                    return;
                }
                parsedRecords++;
                if (timestampUtc < fromUtc || timestampUtc > now) return;
                totalRecords++;

                string client = Clip(ReadString(root, "client", "unknown").Trim(), MaxClientLength);
                if (client.Length == 0) client = "unknown";
                string tool = Clip(ReadString(root, "tool", "unknown").Trim(), MaxToolLength);
                if (tool.Length == 0) tool = "unknown";
                string category = ReadKey(root, "category");
                string operation = ReadKey(root, "operation");
                Classify(category, operation, out bool isSearch, out bool isRead, out bool isWrite, out bool isDelete);
                long bytes = ReadNonNegativeLong(root, "bytes");
                double durationMs = Math.Round(ReadNonNegativeDouble(root, "durationMs"), 3);
                bool success = ReadBool(root, "success");
                bool blocked = ReadBool(root, "blocked");
                bool dryRun = ReadBool(root, "dryRun");
                bool failure = !success && !blocked;

                overall.Add(isSearch, isRead, isWrite, isDelete, failure, blocked, dryRun, bytes);
                overallDurations.Add(durationMs);

                if (!clientMap.TryGetValue(client, out var clientAcc))
                {
                    clientAcc = new ClientAccumulator(client);
                    clientMap.Add(client, clientAcc);
                }
                clientAcc.Add(timestampUtc, isSearch, isRead, isWrite, isDelete, failure, blocked, dryRun, bytes, durationMs);

                if (!toolMap.TryGetValue(tool, out var toolAcc))
                {
                    toolAcc = new ToolAccumulator(tool);
                    toolMap.Add(tool, toolAcc);
                }
                toolAcc.Add(failure, blocked, dryRun, durationMs);

                int bucketIndex = BucketIndex(buckets, timestampUtc, normalizedPeriod);
                if (bucketIndex >= 0) buckets[bucketIndex].Add(isSearch, isRead, isWrite, isDelete, failure, blocked, dryRun);

                // Only parse the richer display fields when this row can enter the bounded recent window.
                long sequence = recentSeq++;
                if (recent.Count >= RecentLimit)
                {
                    var oldest = recent[^1];
                    bool newerThanOldest = timestampUtc > oldest.Entry.TimestampUtc ||
                        (timestampUtc == oldest.Entry.TimestampUtc && sequence > oldest.Sequence);
                    if (!newerThanOldest) return;
                }
                var entry = new AgentActivityEntry
                {
                    TimestampUtc = timestampUtc,
                    Client = client,
                    Tool = tool,
                    Category = category,
                    Operation = operation,
                    Query = ClipNullable(ReadNullableString(root, "query"), MaxQueryLength),
                    Paths = ReadRecentPaths(root),
                    Count = ReadCount(root, "count"),
                    Bytes = bytes,
                    DurationMs = durationMs,
                    Success = success,
                    Blocked = blocked,
                    DryRun = dryRun,
                    Error = ClipNullable(ReadNullableString(root, "error"), MaxErrorLength),
                };
                InsertRecent(recent, entry, sequence);
            }
        }

        try
        {
            bool stop = false;
            foreach (string filePath in ledgerFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (stop) break;
                try
                {
                    using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete, bufferSize: 32 * 1024, FileOptions.SequentialScan);
                    using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 32 * 1024);
                    char[] buffer = ArrayPool<char>.Shared.Rent(ReadBufferChars);
                    var line = new StringBuilder(512);
                    bool oversized = false;
                    try
                    {
                        while (!stop)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            int read = reader.Read(buffer, 0, buffer.Length);
                            if (read <= 0) break;
                            for (int i = 0; i < read; i++)
                            {
                                char c = buffer[i];
                                if (c == '\n')
                                {
                                    linesRead++;
                                    ProcessLine(line, oversized);
                                    line.Clear();
                                    oversized = false;
                                    if (linesRead >= maxLines)
                                    {
                                        truncated = i < read - 1 || reader.Peek() >= 0 || HasRemainingFileBytes(ledgerFiles, filePath);
                                        stop = true;
                                        break;
                                    }
                                }
                                else if (c == '\r')
                                {
                                    // Handles CRLF and lone CR-only blank lines without retaining the terminator.
                                }
                                else if (!oversized)
                                {
                                    if (line.Length >= MaxLineChars)
                                    {
                                        oversized = true;
                                        line.Clear();
                                    }
                                    else
                                    {
                                        line.Append(c);
                                    }
                                }
                            }
                        }
                        if (!stop && (oversized || line.Length > 0))
                        {
                            linesRead++;
                            ProcessLine(line, oversized);
                            if (linesRead >= maxLines)
                            {
                                truncated = HasRemainingFileBytes(ledgerFiles, filePath);
                                stop = true;
                            }
                        }
                    }
                    finally
                    {
                        ArrayPool<char>.Shared.Return(buffer);
                    }
                }
                catch (FileNotFoundException)
                {
                    // A rotated ledger may disappear concurrently; continue with the remaining files.
                }
                catch (DirectoryNotFoundException)
                {
                    // Same as above: the directory vanished between enumeration and open.
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            readError = FriendlyError(ex);
        }

        if (readError is not null)
            return BuildEmpty(normalizedPeriod, now, displayPath, readError, ledgerExists: true);

        var sortedDurations = overallDurations;
        sortedDurations.Sort();
        double p50 = PercentileFromSorted(sortedDurations, 0.50);
        double p95 = PercentileFromSorted(sortedDurations, 0.95);

        var clients = new List<AgentActivityClientStat>(clientMap.Count);
        foreach (var acc in clientMap.Values)
        {
            acc.Durations.Sort();
            clients.Add(new AgentActivityClientStat
            {
                Client = acc.Client,
                Calls = acc.Calls,
                Searches = acc.Searches,
                Reads = acc.Reads,
                Writes = acc.Writes,
                Deletes = acc.Deletes,
                Failures = acc.Failures,
                Blocked = acc.Blocked,
                DryRun = acc.DryRun,
                Bytes = acc.Bytes,
                BytesRead = acc.BytesRead,
                BytesWritten = acc.BytesWritten,
                P50Ms = PercentileFromSorted(acc.Durations, 0.50),
                P95Ms = PercentileFromSorted(acc.Durations, 0.95),
                LastActiveUtc = acc.LastActiveUtc,
            });
        }
        clients.Sort(static (a, b) =>
        {
            int byCalls = b.Calls.CompareTo(a.Calls);
            return byCalls != 0 ? byCalls : StringComparer.OrdinalIgnoreCase.Compare(a.Client, b.Client);
        });

        var tools = new List<AgentActivityToolStat>(toolMap.Count);
        foreach (var acc in toolMap.Values)
        {
            acc.Durations.Sort();
            tools.Add(new AgentActivityToolStat
            {
                Tool = acc.Tool,
                Calls = acc.Calls,
                Failures = acc.Failures,
                Blocked = acc.Blocked,
                DryRun = acc.DryRun,
                P50Ms = PercentileFromSorted(acc.Durations, 0.50),
                P95Ms = PercentileFromSorted(acc.Durations, 0.95),
            });
        }
        tools.Sort(static (a, b) =>
        {
            int byCalls = b.Calls.CompareTo(a.Calls);
            return byCalls != 0 ? byCalls : StringComparer.OrdinalIgnoreCase.Compare(a.Tool, b.Tool);
        });

        var bucketResults = new List<AgentActivityBucket>(buckets.Length);
        foreach (var bucket in buckets) bucketResults.Add(bucket.ToImmutable());

        var recentEntries = new List<AgentActivityEntry>(recent.Count);
        foreach (var item in recent) recentEntries.Add(item.Entry);

        return new AgentActivitySnapshot
        {
            Period = normalizedPeriod,
            PeriodLabel = AgentActivityPeriods.Label(normalizedPeriod),
            GeneratedAtUtc = now,
            FromUtc = fromUtc,
            LedgerPath = displayPath,
            LedgerExists = true,
            LinesRead = linesRead,
            ParsedRecords = parsedRecords,
            TotalRecords = totalRecords,
            SkippedLines = skippedLines,
            BlankLines = blankLines,
            Truncated = truncated,
            Totals = overall.ToImmutable(clients.Count, tools.Count, p50, p95),
            Clients = clients,
            Tools = tools,
            Timeline = bucketResults,
            Recent = recentEntries,
        };
    }

    /// <summary>Creates a valid empty snapshot (also used when the ledger is disabled, missing or unreadable).</summary>
    public static AgentActivitySnapshot BuildEmpty(
        string? period = null,
        DateTime? nowUtc = null,
        string? ledgerPath = null,
        string? error = null,
        bool ledgerExists = false)
    {
        string normalizedPeriod = AgentActivityPeriods.Normalize(period);
        DateTime now = NormalizeUtc(nowUtc ?? DateTime.UtcNow);
        var buckets = CreateBuckets(normalizedPeriod, now);
        var timeline = new List<AgentActivityBucket>(buckets.Length);
        foreach (var bucket in buckets) timeline.Add(bucket.ToImmutable());
        return new AgentActivitySnapshot
        {
            Period = normalizedPeriod,
            PeriodLabel = AgentActivityPeriods.Label(normalizedPeriod),
            GeneratedAtUtc = now,
            FromUtc = now - AgentActivityPeriods.Window(normalizedPeriod),
            LedgerPath = (ledgerPath ?? "").Trim(),
            LedgerExists = ledgerExists,
            TotalRecords = 0,
            Error = error,
            Totals = new AgentActivityTotals(),
            Clients = [],
            Tools = [],
            Timeline = timeline,
            Recent = [],
        };
    }

    /// <summary>Pretty-printed JSON summary report (metadata only, bounded size).</summary>
    public static string BuildJsonReport(AgentActivitySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        using var stream = new MemoryStream(1024);
        var options = new JsonWriterOptions
        {
            Indented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        using (var w = new Utf8JsonWriter(stream, options))
        {
            w.WriteStartObject();
            w.WriteString("schema", "awaf.agent-activity.v1");
            w.WriteString("period", snapshot.Period);
            w.WriteString("periodLabel", snapshot.PeriodLabel);
            WriteTimestamp(w, "generatedAtUtc", snapshot.GeneratedAtUtc);
            WriteTimestamp(w, "fromUtc", snapshot.FromUtc);
            w.WriteString("ledgerPath", snapshot.LedgerPath);
            w.WriteBoolean("ledgerExists", snapshot.LedgerExists);
            w.WriteNumber("linesRead", snapshot.LinesRead);
            w.WriteNumber("parsedRecords", snapshot.ParsedRecords);
            w.WriteNumber("totalRecords", snapshot.TotalRecords);
            w.WriteNumber("skippedLines", snapshot.SkippedLines);
            w.WriteNumber("blankLines", snapshot.BlankLines);
            w.WriteBoolean("truncated", snapshot.Truncated);
            if (snapshot.Error is null) w.WriteNull("error");
            else w.WriteString("error", snapshot.Error);

            var t = snapshot.Totals;
            w.WriteStartObject("totals");
            w.WriteNumber("calls", t.Calls);
            w.WriteNumber("searches", t.Searches);
            w.WriteNumber("reads", t.Reads);
            w.WriteNumber("writes", t.Writes);
            w.WriteNumber("deletes", t.Deletes);
            w.WriteNumber("failures", t.Failures);
            w.WriteNumber("blocked", t.Blocked);
            w.WriteNumber("dryRun", t.DryRun);
            w.WriteNumber("bytesTotal", t.BytesTotal);
            w.WriteNumber("bytesRead", t.BytesRead);
            w.WriteNumber("bytesWritten", t.BytesWritten);
            w.WriteNumber("clients", t.Clients);
            w.WriteNumber("tools", t.Tools);
            w.WriteNumber("p50Ms", t.P50Ms);
            w.WriteNumber("p95Ms", t.P95Ms);
            w.WriteEndObject();

            w.WriteStartArray("clients");
            foreach (var c in snapshot.Clients)
            {
                w.WriteStartObject();
                w.WriteString("client", c.Client);
                w.WriteNumber("calls", c.Calls);
                w.WriteNumber("searches", c.Searches);
                w.WriteNumber("reads", c.Reads);
                w.WriteNumber("writes", c.Writes);
                w.WriteNumber("deletes", c.Deletes);
                w.WriteNumber("failures", c.Failures);
                w.WriteNumber("blocked", c.Blocked);
                w.WriteNumber("dryRun", c.DryRun);
                w.WriteNumber("bytes", c.Bytes);
                w.WriteNumber("bytesRead", c.BytesRead);
                w.WriteNumber("bytesWritten", c.BytesWritten);
                w.WriteNumber("p50Ms", c.P50Ms);
                w.WriteNumber("p95Ms", c.P95Ms);
                WriteTimestamp(w, "lastActiveUtc", c.LastActiveUtc);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("tools");
            foreach (var tool in snapshot.Tools)
            {
                w.WriteStartObject();
                w.WriteString("tool", tool.Tool);
                w.WriteNumber("calls", tool.Calls);
                w.WriteNumber("failures", tool.Failures);
                w.WriteNumber("blocked", tool.Blocked);
                w.WriteNumber("dryRun", tool.DryRun);
                w.WriteNumber("p50Ms", tool.P50Ms);
                w.WriteNumber("p95Ms", tool.P95Ms);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("timeline");
            foreach (var bucket in snapshot.Timeline)
            {
                w.WriteStartObject();
                WriteTimestamp(w, "bucketStartUtc", bucket.BucketStartUtc);
                w.WriteString("label", bucket.Label);
                w.WriteNumber("calls", bucket.Calls);
                w.WriteNumber("searches", bucket.Searches);
                w.WriteNumber("reads", bucket.Reads);
                w.WriteNumber("writes", bucket.Writes);
                w.WriteNumber("deletes", bucket.Deletes);
                w.WriteNumber("failures", bucket.Failures);
                w.WriteNumber("blocked", bucket.Blocked);
                w.WriteNumber("dryRun", bucket.DryRun);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("recent");
            foreach (var entry in snapshot.Recent)
            {
                w.WriteStartObject();
                WriteTimestamp(w, "timestampUtc", entry.TimestampUtc);
                w.WriteString("client", entry.Client);
                w.WriteString("tool", entry.Tool);
                w.WriteString("category", entry.Category);
                w.WriteString("operation", entry.Operation);
                if (entry.Query is null) w.WriteNull("query");
                else w.WriteString("query", entry.Query);
                w.WriteStartArray("paths");
                foreach (string path in entry.Paths) w.WriteStringValue(path);
                w.WriteEndArray();
                w.WriteNumber("count", entry.Count);
                w.WriteNumber("bytes", entry.Bytes);
                w.WriteNumber("durationMs", entry.DurationMs);
                w.WriteBoolean("success", entry.Success);
                w.WriteBoolean("blocked", entry.Blocked);
                w.WriteBoolean("dryRun", entry.DryRun);
                if (entry.Error is null) w.WriteNull("error");
                else w.WriteString("error", entry.Error);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>CSV summary with one row per AI client (header only when there are no clients).</summary>
    public static string BuildCsv(AgentActivitySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var sb = new StringBuilder(256);
        sb.Append("client,calls,searches,reads,writes,deletes,failures,blocked,dryRun,bytes,bytesRead,bytesWritten,p50Ms,p95Ms,lastActiveUtc\r\n");
        foreach (var c in snapshot.Clients)
        {
            AppendCsv(sb, c.Client);
            sb.Append(',').Append(c.Calls.ToString(CultureInfo.InvariantCulture));
            sb.Append(',').Append(c.Searches.ToString(CultureInfo.InvariantCulture));
            sb.Append(',').Append(c.Reads.ToString(CultureInfo.InvariantCulture));
            sb.Append(',').Append(c.Writes.ToString(CultureInfo.InvariantCulture));
            sb.Append(',').Append(c.Deletes.ToString(CultureInfo.InvariantCulture));
            sb.Append(',').Append(c.Failures.ToString(CultureInfo.InvariantCulture));
            sb.Append(',').Append(c.Blocked.ToString(CultureInfo.InvariantCulture));
            sb.Append(',').Append(c.DryRun.ToString(CultureInfo.InvariantCulture));
            sb.Append(',').Append(c.Bytes.ToString(CultureInfo.InvariantCulture));
            sb.Append(',').Append(c.BytesRead.ToString(CultureInfo.InvariantCulture));
            sb.Append(',').Append(c.BytesWritten.ToString(CultureInfo.InvariantCulture));
            sb.Append(',').Append(c.P50Ms.ToString("0.###", CultureInfo.InvariantCulture));
            sb.Append(',').Append(c.P95Ms.ToString("0.###", CultureInfo.InvariantCulture));
            sb.Append(',').Append(c.LastActiveUtc.ToString("O", CultureInfo.InvariantCulture));
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Removes the current ledger (truncated in place to preserve the append-only writer's sharing mode) plus all
    /// rotated ledgers (<c>.1</c> through <c>.3</c>). Returns true when no ledger files remain; false for invalid
    /// paths or I/O failures.
    /// </summary>
    public static bool ClearLedger(string? ledgerPath)
    {
        string path = (ledgerPath ?? "").Trim();
        if (path.Length == 0 || path.IndexOf('\0') >= 0) return false;
        try
        {
            if (Directory.Exists(path)) return false;
            string full = Path.GetFullPath(path);
            bool ok = true;
            if (File.Exists(full))
            {
                try
                {
                    using var stream = new FileStream(full, FileMode.Open, FileAccess.Write,
                        FileShare.ReadWrite | FileShare.Delete, bufferSize: 4096, FileOptions.None);
                    stream.SetLength(0);
                    stream.Flush(flushToDisk: true);
                }
                catch
                {
                    ok = false;
                }
            }
            for (int i = 1; i <= AgentLedger.MaxRotatedFiles; i++)
            {
                string rotated = AgentLedger.RotatedPath(full, i);
                try
                {
                    if (File.Exists(rotated)) File.Delete(rotated);
                }
                catch
                {
                    ok = false;
                }
            }
            return ok;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True when the current ledger or any rotated ledger file exists for this path.</summary>
    public static bool LedgerExists(string? ledgerPath) => AgentLedger.EnumerateExistingLedgerFiles(ledgerPath).Count > 0;

    static bool HasRemainingFileBytes(IReadOnlyList<string> files, string currentFile)
    {
        bool after = false;
        for (int i = 0; i < files.Count; i++)
        {
            if (after)
            {
                try
                {
                    if (new FileInfo(files[i]).Length > 0) return true;
                }
                catch
                {
                    // Ignore a concurrently removed rotated file.
                }
            }
            else if (string.Equals(files[i], currentFile, StringComparison.OrdinalIgnoreCase))
            {
                after = true;
            }
        }
        return false;
    }

    /// <summary>Nearest-rank percentile over a non-empty ascending sorted list; includes zero durations.</summary>
    public static double PercentileFromSorted(IReadOnlyList<double> sorted, double percentile)
    {
        int count = sorted.Count;
        if (count == 0) return 0;
        double p = Math.Clamp(percentile, 0, 1);
        int rank = (int)Math.Ceiling(p * count);
        int index = Math.Clamp(rank - 1, 0, count - 1);
        return Math.Round(sorted[index], 3);
    }

    static DateTime NormalizeUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    static bool TryReadTimestamp(JsonElement root, out DateTime utc)
    {
        utc = default;
        if (!root.TryGetProperty("timestampUtc", out JsonElement element) || element.ValueKind != JsonValueKind.String) return false;
        string? raw = element.GetString();
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces, out DateTimeOffset parsed))
        {
            utc = parsed.UtcDateTime;
            return true;
        }
        return false;
    }

    static string ReadString(JsonElement root, string name, string fallback)
    {
        if (!root.TryGetProperty(name, out JsonElement element) || element.ValueKind != JsonValueKind.String) return fallback;
        return element.GetString() ?? fallback;
    }

    static string? ReadNullableString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out JsonElement element) || element.ValueKind != JsonValueKind.String) return null;
        string value = (element.GetString() ?? "").Trim();
        return value.Length == 0 ? null : value;
    }

    static string ReadKey(JsonElement root, string name)
    {
        string value = ReadString(root, name, "unknown").Trim().ToLowerInvariant();
        if (value.Length == 0) return "unknown";
        return value.Length > 32 ? value[..32] : value;
    }

    static bool ReadBool(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out JsonElement element)) return false;
        return element.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => bool.TryParse(element.GetString(), out bool parsed) && parsed,
            JsonValueKind.Number => element.TryGetDouble(out double number) && number != 0,
            _ => false,
        };
    }

    static long ReadNonNegativeLong(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out JsonElement element) || element.ValueKind != JsonValueKind.Number) return 0;
        if (element.TryGetInt64(out long integer)) return Math.Max(0, integer);
        if (!element.TryGetDouble(out double number) || double.IsNaN(number) || double.IsInfinity(number) || number <= 0) return 0;
        if (number >= long.MaxValue) return long.MaxValue;
        return (long)Math.Round(number, MidpointRounding.AwayFromZero);
    }

    static double ReadNonNegativeDouble(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out JsonElement element)) return 0;
        double value;
        if (element.ValueKind == JsonValueKind.Number)
        {
            if (!element.TryGetDouble(out value)) return 0;
        }
        else if (element.ValueKind == JsonValueKind.String)
        {
            if (!double.TryParse(element.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return 0;
        }
        else
        {
            return 0;
        }
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0) return 0;
        return value;
    }

    static int ReadCount(JsonElement root, string name)
    {
        long value = ReadNonNegativeLong(root, name);
        return value > int.MaxValue ? int.MaxValue : (int)value;
    }

    static IReadOnlyList<string> ReadRecentPaths(JsonElement root)
    {
        if (!root.TryGetProperty("paths", out JsonElement element) || element.ValueKind != JsonValueKind.Array) return [];
        var paths = new List<string>(MaxRecentPaths);
        foreach (JsonElement item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) continue;
            string raw = (item.GetString() ?? "").Trim();
            if (raw.Length == 0) continue;
            paths.Add(Clip(raw, MaxPathLength));
            if (paths.Count >= MaxRecentPaths) break;
        }
        return paths.Count == 0 ? [] : paths;
    }

    static string Clip(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    static string? ClipNullable(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return null;
        string trimmed = value.Trim();
        if (trimmed.Length == 0) return null;
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    static void Classify(string category, string operation, out bool isSearch, out bool isRead, out bool isWrite, out bool isDelete)
    {
        isDelete = operation == "delete";
        isSearch = !isDelete && (category == "search" || operation == "search");
        isRead = !isDelete && !isSearch &&
            (category is "read" or "list" || operation is "read" or "list");
        isWrite = !isDelete && !isSearch &&
            (category == "write" || operation is "create" or "copy" or "move" or "rename" or "write");
        if (!isSearch && !isRead && !isWrite && !isDelete && operation == "list") isRead = true;
    }

    static BucketAccumulator[] CreateBuckets(string period, DateTime nowUtc)
    {
        int count = period == AgentActivityPeriods.Last24Hours ? 24 : period == AgentActivityPeriods.Last7Days ? 7 : 30;
        DateTime firstStart = period == AgentActivityPeriods.Last24Hours
            ? FloorUtcHour(nowUtc).AddHours(-(count - 1))
            : FloorUtcDay(nowUtc).AddDays(-(count - 1));
        var buckets = new BucketAccumulator[count];
        for (int i = 0; i < count; i++)
        {
            DateTime start = period == AgentActivityPeriods.Last24Hours ? firstStart.AddHours(i) : firstStart.AddDays(i);
            buckets[i] = new BucketAccumulator(start, BucketLabel(start, period));
        }
        return buckets;
    }

    static int BucketIndex(BucketAccumulator[] buckets, DateTime timestampUtc, string period)
    {
        if (buckets.Length == 0) return -1;
        DateTime first = buckets[0].BucketStartUtc;
        if (timestampUtc < first) return -1;
        double units = period == AgentActivityPeriods.Last24Hours
            ? (timestampUtc - first).TotalHours
            : (timestampUtc - first).TotalDays;
        if (units < 0) return -1;
        int index = (int)Math.Floor(units);
        return index >= 0 && index < buckets.Length ? index : -1;
    }

    static DateTime FloorUtcHour(DateTime utc) =>
        new(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, DateTimeKind.Utc);

    static DateTime FloorUtcDay(DateTime utc) =>
        new(utc.Year, utc.Month, utc.Day, 0, 0, 0, DateTimeKind.Utc);

    static string BucketLabel(DateTime bucketStartUtc, string period)
    {
        DateTime local = bucketStartUtc.Kind == DateTimeKind.Utc ? bucketStartUtc.ToLocalTime() : bucketStartUtc;
        return period == AgentActivityPeriods.Last24Hours
            ? local.ToString("HH:00", CultureInfo.InvariantCulture)
            : local.ToString("MM-dd", CultureInfo.InvariantCulture);
    }

    static void InsertRecent(List<RecentItem> recent, AgentActivityEntry entry, long sequence)
    {
        int lo = 0;
        int hi = recent.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            RecentItem item = recent[mid];
            bool itemNewer = item.Entry.TimestampUtc > entry.TimestampUtc ||
                (item.Entry.TimestampUtc == entry.TimestampUtc && item.Sequence > sequence);
            if (itemNewer) lo = mid + 1;
            else hi = mid;
        }
        if (lo >= RecentLimit) return;
        recent.Insert(lo, new RecentItem(entry, sequence));
        if (recent.Count > RecentLimit) recent.RemoveAt(recent.Count - 1);
    }

    static string FriendlyError(Exception ex)
    {
        string message = ex.Message.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (message.Length == 0) message = ex.GetType().Name;
        return message.Length <= 160 ? message : message[..160];
    }

    static void AppendCsv(StringBuilder sb, string value)
    {
        bool needsQuote = value.IndexOfAny([',', '"', '\r', '\n']) >= 0;
        if (!needsQuote)
        {
            sb.Append(value);
            return;
        }
        sb.Append('"');
        foreach (char c in value)
        {
            if (c == '"') sb.Append('"');
            sb.Append(c);
        }
        sb.Append('"');
    }

    static void WriteTimestamp(Utf8JsonWriter writer, string name, DateTime value)
    {
        if (value == default)
        {
            writer.WriteNull(name);
            return;
        }
        DateTime utc = value.Kind == DateTimeKind.Utc ? value : NormalizeUtc(value);
        writer.WriteString(name, utc.ToString("O", CultureInfo.InvariantCulture));
    }

    readonly record struct RecentItem(AgentActivityEntry Entry, long Sequence);

    sealed class TotalsAccumulator
    {
        int _calls, _searches, _reads, _writes, _deletes, _failures, _blocked, _dryRun;
        long _bytesTotal, _bytesRead, _bytesWritten;

        public void Add(bool search, bool read, bool write, bool delete, bool failure, bool blocked, bool dryRun, long bytes)
        {
            _calls++;
            if (search) _searches++;
            if (read) _reads++;
            if (write) _writes++;
            if (delete) _deletes++;
            if (failure) _failures++;
            if (blocked) _blocked++;
            if (dryRun) _dryRun++;
            _bytesTotal += bytes;
            if (read) _bytesRead += bytes;
            if (write || delete) _bytesWritten += bytes;
        }

        public AgentActivityTotals ToImmutable(int clients, int tools, double p50, double p95) => new()
        {
            Calls = _calls,
            Searches = _searches,
            Reads = _reads,
            Writes = _writes,
            Deletes = _deletes,
            Failures = _failures,
            Blocked = _blocked,
            DryRun = _dryRun,
            BytesTotal = _bytesTotal,
            BytesRead = _bytesRead,
            BytesWritten = _bytesWritten,
            Clients = clients,
            Tools = tools,
            P50Ms = p50,
            P95Ms = p95,
        };
    }

    sealed class ClientAccumulator
    {
        public ClientAccumulator(string client) => Client = client;

        public string Client { get; }
        public int Calls, Searches, Reads, Writes, Deletes, Failures, Blocked, DryRun;
        public long Bytes, BytesRead, BytesWritten;
        public DateTime LastActiveUtc;
        public readonly List<double> Durations = new();

        public void Add(DateTime timestampUtc, bool search, bool read, bool write, bool delete, bool failure, bool blocked, bool dryRun, long bytes, double durationMs)
        {
            Calls++;
            if (search) Searches++;
            if (read) Reads++;
            if (write) Writes++;
            if (delete) Deletes++;
            if (failure) Failures++;
            if (blocked) Blocked++;
            if (dryRun) DryRun++;
            Bytes += bytes;
            if (read) BytesRead += bytes;
            if (write || delete) BytesWritten += bytes;
            if (timestampUtc > LastActiveUtc) LastActiveUtc = timestampUtc;
            Durations.Add(durationMs);
        }
    }

    sealed class ToolAccumulator
    {
        public ToolAccumulator(string tool) => Tool = tool;

        public string Tool { get; }
        public int Calls, Failures, Blocked, DryRun;
        public readonly List<double> Durations = new();

        public void Add(bool failure, bool blocked, bool dryRun, double durationMs)
        {
            Calls++;
            if (failure) Failures++;
            if (blocked) Blocked++;
            if (dryRun) DryRun++;
            Durations.Add(durationMs);
        }
    }

    sealed class BucketAccumulator
    {
        public BucketAccumulator(DateTime startUtc, string label)
        {
            BucketStartUtc = startUtc;
            Label = label;
        }

        public DateTime BucketStartUtc { get; }
        public string Label { get; }
        int _calls, _searches, _reads, _writes, _deletes, _failures, _blocked, _dryRun;

        public void Add(bool search, bool read, bool write, bool delete, bool failure, bool blocked, bool dryRun)
        {
            _calls++;
            if (search) _searches++;
            if (read) _reads++;
            if (write) _writes++;
            if (delete) _deletes++;
            if (failure) _failures++;
            if (blocked) _blocked++;
            if (dryRun) _dryRun++;
        }

        public AgentActivityBucket ToImmutable() => new()
        {
            BucketStartUtc = BucketStartUtc,
            Label = Label,
            Calls = _calls,
            Searches = _searches,
            Reads = _reads,
            Writes = _writes,
            Deletes = _deletes,
            Failures = _failures,
            Blocked = _blocked,
            DryRun = _dryRun,
        };
    }
}
