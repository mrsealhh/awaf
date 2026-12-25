using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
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

/// <summary>
/// Thread/process-safe append-only JSONL ledger writer with bounded retention. Failures never break tool responses.
/// Before an append would push the current file past <see cref="MaxLedgerBytes"/>, the current file is rotated to
/// <c>ledger.jsonl.1</c>, <c>.1</c> to <c>.2</c> and <c>.2</c> to <c>.3</c> (the previous <c>.3</c> is dropped),
/// keeping the current file plus up to <see cref="MaxRotatedFiles"/> rotated files. Rotation is best-effort:
/// if it fails, the append still proceeds against the current file.
/// </summary>
public static class AgentLedger
{
    public const int MaxPaths = 16;
    public const int MaxPathLength = 512;
    public const int MaxQueryLength = 512;
    public const int MaxErrorLength = 240;
    /// <summary>Current ledger rotates before an append would push it past 8 MiB.</summary>
    public const long MaxLedgerBytes = 8L * 1024 * 1024;
    /// <summary>Number of historical rotated ledgers kept (<c>.1</c> newest through <c>.3</c> oldest).</summary>
    public const int MaxRotatedFiles = 3;

    static readonly ConcurrentDictionary<string, object> s_locks = new(StringComparer.OrdinalIgnoreCase);
    static readonly JsonWriterOptions s_writerOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Path of rotated ledger number <paramref name="index"/> (1 = newest).</summary>
    public static string RotatedPath(string ledgerPath, int index) => ledgerPath + "." + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Returns existing files for a ledger in read order (oldest first): <c>.3</c>, <c>.2</c>, <c>.1</c>, then the
    /// current file. Empty for blank/invalid paths or when no file exists.
    /// </summary>
    public static IReadOnlyList<string> EnumerateExistingLedgerFiles(string? ledgerPath)
    {
        var files = new List<string>();
        string path = (ledgerPath ?? "").Trim();
        if (path.Length == 0 || path.IndexOf('\0') >= 0) return files;
        try
        {
            string full = Path.GetFullPath(path);
            if (Directory.Exists(full)) return files;
            for (int i = MaxRotatedFiles; i >= 1; i--)
            {
                string rotated = RotatedPath(full, i);
                if (File.Exists(rotated)) files.Add(rotated);
            }
            if (File.Exists(full)) files.Add(full);
        }
        catch
        {
            // Unresolvable path: treat as no ledger files.
        }
        return files;
    }

    /// <summary>Appends one record, rotating first when the current file would exceed the size cap.
    /// Returns false when the path is empty/invalid or writing fails.</summary>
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
                Mutex? processLock = TryAcquireProcessLock(full);
                try
                {
                    TryRotate(full, line.Length);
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
                finally
                {
                    if (processLock is not null)
                    {
                        try { processLock.ReleaseMutex(); } catch { }
                        try { processLock.Dispose(); } catch { }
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

    static Mutex? TryAcquireProcessLock(string fullPath)
    {
        Mutex? mutex = null;
        try
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant()));
            string name = "Local\\Awaf.AgentLedger." + Convert.ToHexString(hash.AsSpan(0, 16)).ToLowerInvariant();
            mutex = new Mutex(false, name);
            bool acquired;
            try
            {
                acquired = mutex.WaitOne(TimeSpan.FromSeconds(5));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }
            if (acquired) return mutex;
            try { mutex.Dispose(); } catch { }
            return null;
        }
        catch
        {
            // Named mutex unavailable (e.g. unsupported platform): keep the in-process lock only.
            try { mutex?.Dispose(); } catch { }
            return null;
        }
    }

    static void TryRotate(string fullPath, int pendingBytes)
    {
        try
        {
            var info = new FileInfo(fullPath);
            if (!info.Exists || info.Length <= 0) return;
            if (info.Length + pendingBytes <= MaxLedgerBytes) return;
            for (int i = MaxRotatedFiles; i >= 2; i--)
            {
                string source = RotatedPath(fullPath, i - 1);
                string destination = RotatedPath(fullPath, i);
                if (!File.Exists(source)) continue;
                File.Move(source, destination, overwrite: true);
            }
            File.Move(fullPath, RotatedPath(fullPath, 1), overwrite: true);
        }
        catch
        {
            // Best-effort retention: keep appending to the current file if rotation fails.
        }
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
