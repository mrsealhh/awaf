using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Awaf.Core;

/// <summary>
/// One pending high-risk MCP operation waiting for a local human decision. Stored atomically in
/// <c>%LOCALAPPDATA%\Awaf\agent\approvals.json</c> (or <see cref="McpServerOptions.ApprovalPath"/> for tests).
/// The record only contains metadata needed to revalidate and execute the operation (never file contents).
/// </summary>
public sealed class AgentApprovalRequest
{
    public string Id { get; set; } = "";
    public string Tool { get; set; } = "";
    public string Operation { get; set; } = "";
    public string Client { get; set; } = "unknown";
    public string? ClientVersion { get; set; }
    public string? ParentProcess { get; set; }
    public string SessionId { get; set; } = "";
    public int ProcessId { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public List<string> Paths { get; set; } = [];
    public List<string> Sources { get; set; } = [];
    public string? Destination { get; set; }
    public bool Permanent { get; set; }
    public bool Confirm { get; set; }
    public string? Conflict { get; set; }
    public string Message { get; set; } = "";

    public AgentApprovalRequest Copy() => new()
    {
        Id = Id,
        Tool = Tool,
        Operation = Operation,
        Client = Client,
        ClientVersion = ClientVersion,
        ParentProcess = ParentProcess,
        SessionId = SessionId,
        ProcessId = ProcessId,
        CreatedUtc = CreatedUtc,
        ExpiresUtc = ExpiresUtc,
        Paths = Paths is null ? [] : [.. Paths],
        Sources = Sources is null ? [] : [.. Sources],
        Destination = Destination,
        Permanent = Permanent,
        Confirm = Confirm,
        Conflict = Conflict,
        Message = Message,
    };

    /// <summary>True when the request's deadline passed or it is older than the 24h retention window.</summary>
    public bool IsExpired(DateTime nowUtc) =>
        ExpiresUtc <= nowUtc || CreatedUtc <= nowUtc - AgentApprovalService.Lifetime;
}

public enum AgentApprovalOutcome
{
    Approved,
    Rejected,
    Expired,
    NotFound,
    Denied,
    Failed,
    Error,
}

/// <summary>Result of approving or rejecting one pending operation.</summary>
public sealed class AgentApprovalDecision
{
    public AgentApprovalOutcome Outcome { get; init; }
    /// <summary>True only when an approved operation executed successfully.</summary>
    public bool Succeeded { get; init; }
    /// <summary>True when approval passed policy and execution was attempted (false for pending/rejected/denied).</summary>
    public bool Executed { get; init; }
    public string ApprovalId { get; init; } = "";
    public string Tool { get; init; } = "";
    public string Operation { get; init; } = "";
    public string Message { get; init; } = "";
    public IReadOnlyList<string> Paths { get; init; } = [];
    public string? Error { get; init; }
    public int Count { get; init; }
    public long Bytes { get; init; }
}

/// <summary>Consistent read of the approval queue for the UI.</summary>
public sealed class AgentApprovalSnapshot
{
    public IReadOnlyList<AgentApprovalRequest> Pending { get; init; } = [];
    /// <summary>Number of expired records removed while loading this snapshot.</summary>
    public int ExpiredCount { get; init; }
    public string Error { get; init; } = "";
}

public sealed class AgentApprovalEnqueueResult
{
    public bool Queued { get; init; }
    public AgentApprovalRequest? Approval { get; init; }
    public string Error { get; init; } = "";
}

/// <summary>
/// Local-only approval queue for high-risk MCP write operations. MCP tools can only enqueue requests and
/// no MCP tool exposes approval. Approval revalidates the current policy (write enabled, allowed roots,
/// protected paths, permanent-delete policy and confirm semantics) and re-executes through the same write-tool
/// implementation as MCP (and therefore the same <see cref="FileOperationService"/> behavior).
/// </summary>
public sealed class AgentApprovalService
{
    public const int MaxPending = AwafSettings.McpApprovalMaxPending;
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    static readonly ConcurrentDictionary<string, object> s_locks = new(StringComparer.OrdinalIgnoreCase);
    static readonly UTF8Encoding s_utf8 = new(false);
    static readonly JsonWriterOptions s_writerOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public AgentApprovalService(string? path = null)
    {
        string raw = (path ?? "").Trim();
        if (raw.Length == 0) raw = AppPaths.AgentApprovalsFile;
        try
        {
            FilePath = raw.IndexOf('\0') >= 0 ? raw : Path.GetFullPath(raw);
        }
        catch
        {
            FilePath = raw;
        }
    }

    public string FilePath { get; }

    /// <summary>Loads the queue, prunes expired records, and returns the current pending set.</summary>
    public AgentApprovalSnapshot Inspect(DateTime? now = null)
    {
        DateTime nowUtc = NormalizeNow(now);
        return WithLock(() =>
        {
            if (!TryReadRaw(out List<AgentApprovalRequest> raw, out string error))
                return new AgentApprovalSnapshot { Error = error };

            var pending = new List<AgentApprovalRequest>();
            int expired = 0;
            foreach (AgentApprovalRequest request in raw)
            {
                if (request.IsExpired(nowUtc))
                {
                    expired++;
                    continue;
                }
                pending.Add(request.Copy());
            }
            pending.Sort(CompareRequests);
            if (pending.Count > MaxPending)
            {
                expired += pending.Count - MaxPending;
                pending.RemoveRange(MaxPending, pending.Count - MaxPending);
            }
            if (expired > 0 || raw.Count != pending.Count)
            {
                if (!TryWriteLocked(pending, out string writeError) && error.Length == 0)
                    error = writeError;
            }
            return new AgentApprovalSnapshot { Pending = pending, ExpiredCount = expired, Error = error };
        });
    }

    public IReadOnlyList<AgentApprovalRequest> ListPending(DateTime? now = null) => Inspect(now).Pending;

    public IReadOnlyList<AgentApprovalRequest> LoadPending(DateTime? now = null) => Inspect(now).Pending;

    /// <summary>Adds a new pending request, pruning expired records and enforcing <see cref="MaxPending"/>.</summary>
    public AgentApprovalEnqueueResult Add(AgentApprovalRequest? request, DateTime? now = null)
    {
        if (request is null) return new AgentApprovalEnqueueResult { Error = Awaf.Core.Loc.T("审批请求无效。") };
        DateTime nowUtc = NormalizeNow(now);
        return WithLock(() =>
        {
            if (!TryReadRaw(out List<AgentApprovalRequest> raw, out string error))
                return new AgentApprovalEnqueueResult { Error = error };

            var active = new List<AgentApprovalRequest>();
            foreach (AgentApprovalRequest existing in raw)
            {
                if (!existing.IsExpired(nowUtc)) active.Add(existing);
            }
            if (active.Count >= MaxPending)
                return new AgentApprovalEnqueueResult { Error = Awaf.Core.Loc.T($"待审批操作已达上限（{MaxPending}），请先在 Awaf 设置中批准或拒绝现有审批。") };

            AgentApprovalRequest item = request.Copy();
            item.Id = (item.Id ?? "").Trim();
            if (item.Id.Length == 0 || active.Any(existing => string.Equals(existing.Id, item.Id, StringComparison.OrdinalIgnoreCase)))
                item.Id = NewId(active);
            item.Tool = (item.Tool ?? "").Trim();
            item.Operation = (item.Operation ?? "").Trim();
            if (item.Tool.Length == 0 || item.Operation.Length == 0)
                return new AgentApprovalEnqueueResult { Error = Awaf.Core.Loc.T("审批请求缺少工具或操作类型。") };
            item.Client = Truncate((item.Client ?? "").Trim(), 128) ?? "";
            if (item.Client.Length == 0) item.Client = "unknown";
            item.ClientVersion = Truncate((item.ClientVersion ?? "").Trim(), 128);
            item.ParentProcess = Truncate((item.ParentProcess ?? "").Trim(), 128);
            item.SessionId = Truncate((item.SessionId ?? "").Trim(), 128) ?? "";
            item.Paths = NormalizePaths(item.Paths);
            item.Sources = NormalizePaths(item.Sources);
            if (!string.IsNullOrWhiteSpace(item.Destination)) item.Destination = item.Destination!.Trim();
            item.Message = Truncate((item.Message ?? "").Trim(), 512) ?? "";
            item.CreatedUtc = NormalizeStoredUtc(item.CreatedUtc, nowUtc);
            item.ExpiresUtc = NormalizeStoredUtc(item.ExpiresUtc, item.CreatedUtc + Lifetime);
            active.Add(item);
            active.Sort(CompareRequests);
            if (!TryWriteLocked(active, out error))
                return new AgentApprovalEnqueueResult { Error = error };
            return new AgentApprovalEnqueueResult { Queued = true, Approval = item.Copy() };
        });
    }

    /// <summary>Removes one pending request by id without executing it.</summary>
    public bool Remove(string? id, DateTime? now = null)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        string target = id.Trim();
        DateTime nowUtc = NormalizeNow(now);
        return WithLock(() =>
        {
            if (!TryReadRaw(out List<AgentApprovalRequest> raw, out _)) return false;
            var remaining = new List<AgentApprovalRequest>();
            bool removed = false;
            foreach (AgentApprovalRequest request in raw)
            {
                if (request.IsExpired(nowUtc)) continue;
                if (!removed && string.Equals(request.Id, target, StringComparison.OrdinalIgnoreCase))
                {
                    removed = true;
                    continue;
                }
                remaining.Add(request);
            }
            if (!removed) return false;
            return TryWriteLocked(remaining, out _);
        });
    }

    public AgentApprovalDecision Reject(string? id, DateTime? now = null)
    {
        DateTime nowUtc = NormalizeNow(now);
        string targetId = (id ?? "").Trim();
        if (targetId.Length == 0)
            return new AgentApprovalDecision { Outcome = AgentApprovalOutcome.NotFound, Message = Awaf.Core.Loc.T("未找到待审批操作（可能已被处理）。") };
        return WithLock(() =>
        {
            if (!TryReadRaw(out List<AgentApprovalRequest> raw, out string error))
                return new AgentApprovalDecision { Outcome = AgentApprovalOutcome.Error, ApprovalId = targetId, Message = error, Error = error };
            AgentApprovalRequest? target = raw.FirstOrDefault(r => string.Equals(r.Id, targetId, StringComparison.OrdinalIgnoreCase));
            if (target is null)
                return new AgentApprovalDecision { Outcome = AgentApprovalOutcome.NotFound, ApprovalId = targetId, Message = Awaf.Core.Loc.T("未找到待审批操作（可能已被处理）。") };
            bool expired = target.IsExpired(nowUtc);
            var remaining = raw.Where(r => !string.Equals(r.Id, target.Id, StringComparison.OrdinalIgnoreCase) && !r.IsExpired(nowUtc)).ToList();
            if (!TryWriteLocked(remaining, out error))
                return new AgentApprovalDecision { Outcome = AgentApprovalOutcome.Error, ApprovalId = target.Id, Tool = target.Tool, Operation = target.Operation, Message = error, Error = error };
            return DecisionFor(target, expired ? AgentApprovalOutcome.Expired : AgentApprovalOutcome.Rejected,
                expired ? Awaf.Core.Loc.T("审批已过期，未执行操作。") : Awaf.Core.Loc.T("已拒绝该操作，未执行。"));
        });
    }

    /// <summary>
    /// Revalidates the request against <paramref name="options"/> (current persisted policy/settings) and executes
    /// it locally through the same write-tool path used by MCP. The pending record is removed before execution so
    /// it cannot be approved twice.
    /// </summary>
    public AgentApprovalDecision Approve(string? id, McpServerOptions? options = null, DateTime? now = null)
    {
        DateTime nowUtc = NormalizeNow(now);
        string targetId = (id ?? "").Trim();
        if (targetId.Length == 0)
            return new AgentApprovalDecision { Outcome = AgentApprovalOutcome.NotFound, Message = Awaf.Core.Loc.T("未找到待审批操作（可能已被处理）。") };

        (AgentApprovalDecision? Early, AgentApprovalRequest? Target) result = WithLock(() =>
        {
            if (!TryReadRaw(out List<AgentApprovalRequest> raw, out string error))
                return (new AgentApprovalDecision { Outcome = AgentApprovalOutcome.Error, ApprovalId = targetId, Message = error, Error = error }, (AgentApprovalRequest?)null);
            AgentApprovalRequest? target = raw.FirstOrDefault(r => string.Equals(r.Id, targetId, StringComparison.OrdinalIgnoreCase));
            if (target is null)
                return (new AgentApprovalDecision { Outcome = AgentApprovalOutcome.NotFound, ApprovalId = targetId, Message = Awaf.Core.Loc.T("未找到待审批操作（可能已被处理）。") }, null);
            bool expired = target.IsExpired(nowUtc);
            var remaining = raw.Where(r => !string.Equals(r.Id, target.Id, StringComparison.OrdinalIgnoreCase) && !r.IsExpired(nowUtc)).ToList();
            if (!TryWriteLocked(remaining, out error))
                return (new AgentApprovalDecision { Outcome = AgentApprovalOutcome.Error, ApprovalId = target.Id, Tool = target.Tool, Operation = target.Operation, Message = error, Error = error }, null);
            if (expired)
                return (DecisionFor(target, AgentApprovalOutcome.Expired, Awaf.Core.Loc.T("审批已过期，未执行操作。")), null);
            return ((AgentApprovalDecision?)null, target.Copy());
        });
        if (result.Early is not null) return result.Early;
        return ExecuteApproved(result.Target!, options ?? new McpServerOptions(), nowUtc);
    }

    static AgentApprovalDecision ExecuteApproved(AgentApprovalRequest request, McpServerOptions options, DateTime nowUtc)
    {
        var stopwatch = Stopwatch.StartNew();
        var audit = new McpToolAuditInfo { Category = "write", Operation = request.Operation };
        bool isError = true;
        try
        {
            JsonElement args = BuildToolArguments(request);
            var context = new McpToolContext(options);
            context.Session.ClientName = request.Client;
            context.Session.ParentProcessName = request.ParentProcess;
            context.Session.ClientVersion = request.ClientVersion;
            context.RefreshPolicy();
            (_, isError) = LocalAgentFileTools.Handle(request.Tool, args, context, audit, approvalGranted: true);
        }
        catch (Exception ex)
        {
            audit.Error = DirectoryLister.FriendlyError(ex);
            isError = true;
        }
        double durationMs = stopwatch.Elapsed.TotalMilliseconds;
        bool success = !isError && !audit.Blocked;
        if (options.AuditEnabled && !string.IsNullOrWhiteSpace(options.LedgerPath))
            AppendLedger(options, request, audit, success, durationMs, nowUtc);

        List<string> paths = audit.Paths.Count > 0 ? NormalizeAuditPaths(audit.Paths) : NormalizeAuditPaths(request.Paths);
        string errorText = audit.Error ?? (success ? "" : Awaf.Core.Loc.T("操作未成功。"));
        AgentApprovalOutcome outcome = success
            ? AgentApprovalOutcome.Approved
            : audit.Blocked ? AgentApprovalOutcome.Denied : AgentApprovalOutcome.Failed;
        return new AgentApprovalDecision
        {
            Outcome = outcome,
            Succeeded = success,
            Executed = !audit.Blocked,
            ApprovalId = request.Id,
            Tool = request.Tool,
            Operation = request.Operation,
            Paths = paths,
            Message = success ? Awaf.Core.Loc.T("已批准并执行：") + Describe(request) : errorText,
            Error = success ? null : errorText,
            Count = audit.Count,
            Bytes = audit.Bytes,
        };
    }

    static string Describe(AgentApprovalRequest request)
    {
        string op = request.Operation switch
        {
            "delete" => request.Permanent ? Awaf.Core.Loc.T("永久删除") : Awaf.Core.Loc.T("删除到回收站"),
            "copy" => Awaf.Core.Loc.T("覆盖复制"),
            "move" => Awaf.Core.Loc.T("覆盖移动"),
            _ => request.Operation,
        };
        return op + "（" + request.Tool + "）";
    }

    static JsonElement BuildToolArguments(AgentApprovalRequest request)
    {
        using var stream = new MemoryStream(256);
        using (var w = new Utf8JsonWriter(stream, s_writerOptions))
        {
            w.WriteStartObject();
            if (request.Operation == "delete" || string.Equals(request.Tool, "awaf_delete", StringComparison.OrdinalIgnoreCase))
            {
                w.WriteStartArray("paths");
                foreach (string path in request.Paths) w.WriteStringValue(path);
                w.WriteEndArray();
                w.WriteBoolean("permanent", request.Permanent);
                w.WriteBoolean("confirm", request.Confirm);
                w.WriteBoolean("dry_run", false);
            }
            else
            {
                IReadOnlyList<string> sources = request.Sources.Count > 0 ? request.Sources : request.Paths;
                w.WriteStartArray("sources");
                foreach (string source in sources) w.WriteStringValue(source);
                w.WriteEndArray();
                w.WriteString("destination", request.Destination ?? "");
                w.WriteString("conflict", string.IsNullOrWhiteSpace(request.Conflict) ? "overwrite" : request.Conflict);
                w.WriteBoolean("confirm", request.Confirm);
                w.WriteBoolean("dry_run", false);
            }
            w.WriteEndObject();
        }
        using JsonDocument doc = JsonDocument.Parse(stream.ToArray());
        return doc.RootElement.Clone();
    }

    static void AppendLedger(McpServerOptions options, AgentApprovalRequest request, McpToolAuditInfo audit, bool success, double durationMs, DateTime nowUtc)
    {
        try
        {
            var record = new AgentAuditRecord
            {
                TimestampUtc = nowUtc,
                SessionId = string.IsNullOrWhiteSpace(request.SessionId) ? "approval:" + request.Id : request.SessionId,
                Client = "local-ui",
                ClientVersion = null,
                ParentProcess = request.ParentProcess,
                ProcessId = Environment.ProcessId,
                Tool = request.Tool,
                Category = "write",
                Operation = request.Operation,
                Query = null,
                Paths = audit.Paths.Count > 0 ? NormalizeAuditPaths(audit.Paths) : NormalizeAuditPaths(request.Paths),
                Count = audit.Count,
                Bytes = audit.Bytes,
                DurationMs = durationMs,
                Success = success && !audit.Blocked,
                Blocked = audit.Blocked,
                DryRun = false,
                Error = AgentLedger.ShortError(audit.Error),
            };
            AgentLedger.Append(options.LedgerPath, record);
        }
        catch
        {
            // Audit writes are best effort and never change the approval result.
        }
    }

    static AgentApprovalDecision DecisionFor(AgentApprovalRequest request, AgentApprovalOutcome outcome, string message, string? error = null) => new()
    {
        Outcome = outcome,
        Succeeded = false,
        Executed = false,
        ApprovalId = request.Id,
        Tool = request.Tool,
        Operation = request.Operation,
        Paths = NormalizeAuditPaths(request.Paths),
        Message = message,
        Error = error,
    };

    static List<string> NormalizeAuditPaths(IEnumerable<string>? raw)
    {
        var result = new List<string>();
        if (raw is null) return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string item in raw)
        {
            if (string.IsNullOrWhiteSpace(item)) continue;
            string normalized = item.Trim();
            if (PathUtil.TryNormalize(normalized, null, out string full, out _)) normalized = full;
            normalized = AgentLedger.Truncate(normalized, AgentLedger.MaxPathLength) ?? "";
            if (normalized.Length == 0 || !seen.Add(normalized)) continue;
            result.Add(normalized);
            if (result.Count >= AgentLedger.MaxPaths) break;
        }
        return result;
    }

    static List<string> NormalizePaths(IEnumerable<string?>? raw)
    {
        var result = new List<string>();
        if (raw is null) return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? item in raw)
        {
            string text = (item ?? "").Trim();
            if (text.Length == 0) continue;
            if (!seen.Add(text)) continue;
            result.Add(AgentLedger.Truncate(text, 1024) ?? "");
            if (result.Count >= 128) break;
        }
        return result;
    }

    static int CompareRequests(AgentApprovalRequest a, AgentApprovalRequest b)
    {
        int byTime = a.CreatedUtc.CompareTo(b.CreatedUtc);
        return byTime != 0 ? byTime : string.CompareOrdinal(a.Id, b.Id);
    }

    static string NewId(IReadOnlyList<AgentApprovalRequest> existing)
    {
        for (int i = 0; i < 8; i++)
        {
            string id = Guid.NewGuid().ToString("N");
            if (!existing.Any(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase))) return id;
        }
        return Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")[..8];
    }

    static DateTime NormalizeNow(DateTime? now)
    {
        DateTime value = now ?? DateTime.UtcNow;
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };
    }

    static DateTime NormalizeStoredUtc(DateTime value, DateTime fallback)
    {
        if (value == default) return fallback;
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };
    }

    static string? Truncate(string? value, int maxLength) =>
        string.IsNullOrEmpty(value) ? null : value.Length <= maxLength ? value : value[..maxLength];

    bool TryReadRaw(out List<AgentApprovalRequest> records, out string error)
    {
        records = [];
        error = "";
        string path = FilePath;
        if (string.IsNullOrWhiteSpace(path) || path.IndexOf('\0') >= 0)
        {
            error = Awaf.Core.Loc.T("审批队列路径无效。");
            return false;
        }
        try
        {
            if (Directory.Exists(path))
            {
                error = Awaf.Core.Loc.T("审批队列路径是目录，无法读取。");
                return false;
            }
            if (!File.Exists(path)) return true;
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0) return true;
            AgentApprovalRequest[]? parsed = JsonSerializer.Deserialize(bytes, AgentApprovalJsonContext.Default.AgentApprovalRequestArray);
            if (parsed is null) return true;
            foreach (AgentApprovalRequest? item in parsed)
            {
                if (item is null) continue;
                string id = (item.Id ?? "").Trim();
                string tool = (item.Tool ?? "").Trim();
                if (id.Length == 0 || tool.Length == 0) continue;
                AgentApprovalRequest copy = item.Copy();
                copy.Id = id;
                copy.Tool = tool;
                copy.Operation = (copy.Operation ?? "").Trim();
                copy.Client = string.IsNullOrWhiteSpace(copy.Client) ? "unknown" : copy.Client.Trim();
                records.Add(copy);
            }
            return true;
        }
        catch (Exception ex)
        {
            error = Awaf.Core.Loc.T("无法读取审批队列：") + DirectoryLister.FriendlyError(ex);
            return false;
        }
    }

    bool TryWriteLocked(IReadOnlyList<AgentApprovalRequest> records, out string error)
    {
        error = "";
        string path = FilePath;
        if (string.IsNullOrWhiteSpace(path) || path.IndexOf('\0') >= 0)
        {
            error = Awaf.Core.Loc.T("审批队列路径无效。");
            return false;
        }
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (Directory.Exists(path))
            {
                error = Awaf.Core.Loc.T("审批队列路径是目录，无法写入。");
                return false;
            }
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            AgentApprovalRequest[] payload = records.Select(r => r.Copy()).ToArray();
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload, AgentApprovalJsonContext.Default.AgentApprovalRequestArray);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            error = Awaf.Core.Loc.T("无法写入审批队列：") + DirectoryLister.FriendlyError(ex);
            return false;
        }
    }

    T WithLock<T>(Func<T> action)
    {
        string key = string.IsNullOrWhiteSpace(FilePath) ? "(default)" : FilePath;
        object gate = s_locks.GetOrAdd(key, static _ => new object());
        lock (gate)
        {
            Mutex? processLock = TryAcquireProcessLock(key);
            try
            {
                return action();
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

    static Mutex? TryAcquireProcessLock(string fullPath)
    {
        Mutex? mutex = null;
        try
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant()));
            string name = "Local\\Awaf.AgentApproval." + Convert.ToHexString(hash.AsSpan(0, 16)).ToLowerInvariant();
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
            try { mutex?.Dispose(); } catch { }
            return null;
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(AgentApprovalRequest[]))]
internal sealed partial class AgentApprovalJsonContext : JsonSerializerContext;
