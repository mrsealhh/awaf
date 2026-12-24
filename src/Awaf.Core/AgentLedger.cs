using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Awaf.Core;

/// <summary>
/// Metadata-only audit record for one MCP <c>tools/call</c>. Written as one JSON line to the durable
/// JSONL ledger (default production path: <c>%LOCALAPPDATA%\Awaf\agent\ledger.jsonl</c>).
/// Schema (camelCase, one object per line, UTF-8 without BOM, '\n' terminated):
/// <code>
/// {
///   "timestampUtc": "2026-01-01T12:34:56.7890123Z",
///   "sessionId": "32-hex-guid",
///   "client": "clientInfo.name | parent process name | unknown",
///   "clientVersion": "optional string or null",
///   "parentProcess": "optional string or null",
///   "processId": 12345,
///   "tool": "awaf_read_text",
///   "category": "list|search|read|write|unknown",
///   "operation": "create|copy|move|rename|delete|write|read|search|unknown",
///   "query": "search query for search tools only, otherwise null",
///   "paths": ["normalized target paths, max 16"],
///   "count": 0,
///   "bytes": 0,
///   "durationMs": 1.23,
///   "success": true,
///   "blocked": false,
///   "dryRun": false,
///   "error": "short error or null"
/// }
/// </code>
/// Arguments are never logged wholesale, and file contents are never logged.
/// </summary>
public sealed class AgentAuditRecord
{
    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;
    public string SessionId { get; init; } = "";
    public string Client { get; init; } = "unknown";
    public string? ClientVersion { get; init; }
    public string? ParentProcess { get; init; }
    public int ProcessId { get; init; }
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

/// <summary>Thread/process-safe append-only JSONL ledger writer. Failures never break tool responses.</summary>
public static class AgentLedger
{
    public const int MaxPaths = 16;
    public const int MaxPathLength = 512;
    public const int MaxQueryLength = 512;
    public const int MaxErrorLength = 240;

    static readonly ConcurrentDictionary<string, object> s_locks = new(StringComparer.OrdinalIgnoreCase);
    static readonly JsonWriterOptions s_writerOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Appends one record. Returns false when the path is empty/invalid or writing fails.</summary>
    public static bool Append(string? ledgerPath, AgentAuditRecord record)
    {
        if (string.IsNullOrWhiteSpace(ledgerPath) || record is null) return false;
        try
        {
            if (ledgerPath.IndexOf('\0') >= 0) return false;
            string full;
            try
            {
                full = Path.GetFullPath(ledgerPath);
            }
            catch
            {
                return false;
            }
            string? directory = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            byte[] line = Encoding.UTF8.GetBytes(Serialize(record) + "\n");
            object gate = s_locks.GetOrAdd(full, static _ => new object());
            lock (gate)
            {
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    try
                    {
                        using var stream = new FileStream(full, FileMode.Append, FileAccess.Write,
                            FileShare.ReadWrite | FileShare.Delete, bufferSize: 4096, FileOptions.None);
                        stream.Write(line, 0, line.Length);
                        stream.Flush(flushToDisk: true);
                        return true;
                    }
                    catch (IOException) when (attempt < 7)
                    {
                        Thread.Sleep(5 * (attempt + 1));
                    }
                    catch (UnauthorizedAccessException) when (attempt < 7)
                    {
                        Thread.Sleep(5 * (attempt + 1));
                    }
                }
            }
        }
        catch
        {
            // Audit failures are best-effort and must never affect tool responses.
        }
        return false;
    }

    public static string Serialize(AgentAuditRecord record)
    {
        using var stream = new MemoryStream(512);
        using (var w = new Utf8JsonWriter(stream, s_writerOptions))
        {
            w.WriteStartObject();
            w.WriteString("timestampUtc", record.TimestampUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            w.WriteString("sessionId", record.SessionId);
            w.WriteString("client", record.Client);
            WriteStringOrNull(w, "clientVersion", record.ClientVersion);
            WriteStringOrNull(w, "parentProcess", record.ParentProcess);
            w.WriteNumber("processId", record.ProcessId);
            w.WriteString("tool", record.Tool);
            w.WriteString("category", record.Category);
            w.WriteString("operation", record.Operation);
            WriteStringOrNull(w, "query", Truncate(record.Query, MaxQueryLength));
            w.WriteStartArray("paths");
            int count = 0;
            foreach (string path in record.Paths ?? [])
            {
                if (count >= MaxPaths) break;
                w.WriteStringValue(Truncate(path, MaxPathLength));
                count++;
            }
            w.WriteEndArray();
            w.WriteNumber("count", record.Count);
            w.WriteNumber("bytes", record.Bytes);
            w.WriteNumber("durationMs", Math.Round(Math.Max(0, record.DurationMs), 3));
            w.WriteBoolean("success", record.Success);
            w.WriteBoolean("blocked", record.Blocked);
            w.WriteBoolean("dryRun", record.DryRun);
            WriteStringOrNull(w, "error", Truncate(record.Error, MaxErrorLength));
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    public static string? ShortError(string? error)
    {
        string text = (error ?? "").Trim().Replace('\r', ' ').Replace('\n', ' ');
        if (text.Length == 0) return null;
        return Truncate(text, MaxErrorLength);
    }

    public static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return value;
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    static void WriteStringOrNull(Utf8JsonWriter w, string name, string? value)
    {
        if (value is null) w.WriteNull(name);
        else w.WriteString(name, value);
    }
}
