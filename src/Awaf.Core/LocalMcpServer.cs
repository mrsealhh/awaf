using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Awaf.Core;

/// <summary>
/// Local MCP server speaking JSON-RPC 2.0 over newline-delimited stdio.
/// Read tools are always available; write tools are gated by <see cref="McpServerOptions"/> and <see cref="McpPolicy"/>.
/// No sockets, no listening ports, no UI, no settings writes and no stdout output other than JSON-RPC responses.
/// Direct <c>Run(reader, writer, error, ct)</c> calls use read-only options with audit disabled.
/// </summary>
public static class LocalMcpServer
{
    public const int MaxLineChars = 1024 * 1024;
    public const string DefaultProtocolVersion = "2025-06-18";
    public const string ServerName = "awaf-local";

    static readonly JsonWriterOptions s_writerOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    internal sealed class ToolArgumentException(string message) : Exception(message);

    public static int Run(TextReader input, TextWriter output, TextWriter? error = null, CancellationToken ct = default) =>
        Run(input, output, error, new McpServerOptions(), ct);

    public static int Run(TextReader input, TextWriter output, TextWriter? error, McpServerOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        var context = new McpToolContext(options ?? new McpServerOptions());
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                string? line = ReadBoundedLine(input, MaxLineChars, out bool tooLong, ct);
                if (line is null) break;
                if (tooLong)
                {
                    WriteError(output, null, -32700, Awaf.Core.Loc.T("请求行超过最大长度限制（1 MB）。"));
                    continue;
                }
                if (string.IsNullOrWhiteSpace(line)) continue;

                try
                {
                    ProcessLine(line, output, context);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    if (error is not null)
                    {
                        try { error.WriteLine("awaf-local: internal error (" + ex.GetType().Name + ")"); }
                        catch { /* stderr is best effort only */ }
                    }
                    WriteError(output, null, -32603, Awaf.Core.Loc.T("服务器内部错误。"));
                }
            }
            output.Flush();
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (ObjectDisposedException)
        {
            return 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    static string? ReadBoundedLine(TextReader input, int maxChars, out bool tooLong, CancellationToken ct)
    {
        tooLong = false;
        var sb = new StringBuilder(128);
        bool sawAny = false;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int c = input.Read();
            if (c < 0)
            {
                if (tooLong) return "";
                return sawAny ? sb.ToString() : null;
            }
            if (c == '\n') break;
            if (c == '\r') break;
            sawAny = true;
            if (!tooLong)
            {
                if (sb.Length >= maxChars)
                {
                    tooLong = true;
                    sb.Clear();
                }
                else
                {
                    sb.Append((char)c);
                }
            }
        }
        return tooLong ? "" : sb.ToString();
    }

    static void ProcessLine(string line, TextWriter output, McpToolContext context)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            WriteError(output, null, -32700, Awaf.Core.Loc.T("无法解析 JSON 请求。"));
            return;
        }
        using (doc)
        {
            HandleRoot(doc.RootElement, output, context);
        }
    }

    static void HandleRoot(JsonElement root, TextWriter output, McpToolContext context)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            WriteError(output, null, -32600, Awaf.Core.Loc.T("无效的 JSON-RPC 请求。"));
            return;
        }

        bool hasId = false;
        JsonElement id = default;
        if (root.TryGetProperty("id", out JsonElement idElement))
        {
            if (idElement.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.Null)
            {
                hasId = true;
                id = idElement;
            }
            else
            {
                WriteError(output, null, -32600, Awaf.Core.Loc.T("无效的 JSON-RPC 请求 id。"));
                return;
            }
        }

        if (!root.TryGetProperty("jsonrpc", out JsonElement version) ||
            version.ValueKind != JsonValueKind.String ||
            !string.Equals(version.GetString(), "2.0", StringComparison.Ordinal))
        {
            WriteError(output, hasId ? id : null, -32600, Awaf.Core.Loc.T("无效的 JSON-RPC 请求：jsonrpc 必须为 \"2.0\"。"));
            return;
        }

        if (!root.TryGetProperty("method", out JsonElement methodElement) ||
            methodElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrEmpty(methodElement.GetString()))
        {
            WriteError(output, hasId ? id : null, -32600, Awaf.Core.Loc.T("无效的 JSON-RPC 请求：缺少 method。"));
            return;
        }
        string method = methodElement.GetString()!;

        if (method.StartsWith("notifications/", StringComparison.Ordinal))
        {
            // Notifications never receive a response. Respond only if a client unexpectedly attached an id
            // to initialized, to avoid leaving a strict client waiting forever.
            if (hasId && method == "notifications/initialized")
                WriteResult(output, id, static w => { w.WriteStartObject(); w.WriteEndObject(); });
            return;
        }

        if (!hasId)
        {
            // Any other notification: process nothing and never respond.
            return;
        }

        switch (method)
        {
            case "initialize":
                HandleInitialize(root, id, output, context);
                return;
            case "ping":
                WriteResult(output, id, static w => { w.WriteStartObject(); w.WriteEndObject(); });
                return;
            case "tools/list":
                WriteResult(output, id, WriteToolsList);
                return;
            case "tools/call":
                HandleToolsCall(root, id, output, context);
                return;
            default:
                WriteError(output, id, -32601, Awaf.Core.Loc.T($"未知方法：{method}"));
                return;
        }
    }

    static void HandleInitialize(JsonElement root, JsonElement id, TextWriter output, McpToolContext context)
    {
        string? requested = null;
        if (root.TryGetProperty("params", out JsonElement parameters) && parameters.ValueKind != JsonValueKind.Null)
        {
            if (parameters.ValueKind != JsonValueKind.Object)
            {
                WriteError(output, id, -32602, Awaf.Core.Loc.T("无效的参数：params 必须是对象。"));
                return;
            }
            if (parameters.TryGetProperty("protocolVersion", out JsonElement pv) && pv.ValueKind != JsonValueKind.Null)
            {
                if (pv.ValueKind != JsonValueKind.String)
                {
                    WriteError(output, id, -32602, Awaf.Core.Loc.T("无效的参数：protocolVersion 必须是字符串。"));
                    return;
                }
                requested = pv.GetString();
            }
            if (parameters.TryGetProperty("clientInfo", out JsonElement clientInfo) && clientInfo.ValueKind == JsonValueKind.Object)
            {
                if (clientInfo.TryGetProperty("name", out JsonElement clientName) && clientName.ValueKind == JsonValueKind.String)
                    context.Session.ClientName = CleanIdentity(clientName.GetString()) ?? context.Session.ClientName;
                if (clientInfo.TryGetProperty("version", out JsonElement clientVersion) && clientVersion.ValueKind == JsonValueKind.String)
                    context.Session.ClientVersion = CleanIdentity(clientVersion.GetString()) ?? context.Session.ClientVersion;
            }
        }
        // The handshake determines clientInfo.name, which takes precedence over the parent process name
        // when resolving per-client permission rules.
        context.RefreshPolicy();

        string protocol = requested is "2024-11-05" or "2025-06-18" ? requested : DefaultProtocolVersion;
        string serverVersion = typeof(LocalMcpServer).Assembly.GetName().Version?.ToString() ?? "0.0.0";
        WriteResult(output, id, w =>
        {
            w.WriteStartObject();
            w.WriteString("protocolVersion", protocol);
            w.WriteStartObject("capabilities");
            w.WriteStartObject("tools");
            w.WriteBoolean("listChanged", false);
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteStartObject("serverInfo");
            w.WriteString("name", ServerName);
            w.WriteString("version", serverVersion);
            w.WriteEndObject();
            w.WriteEndObject();
        });
    }

    static void HandleToolsCall(JsonElement root, JsonElement id, TextWriter output, McpToolContext context)
    {
        if (!root.TryGetProperty("params", out JsonElement parameters) || parameters.ValueKind != JsonValueKind.Object)
        {
            WriteError(output, id, -32602, Awaf.Core.Loc.T("无效的参数：缺少 params 对象。"));
            return;
        }
        if (!parameters.TryGetProperty("name", out JsonElement nameElement) ||
            nameElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(nameElement.GetString()))
        {
            WriteError(output, id, -32602, Awaf.Core.Loc.T("无效的参数：缺少工具名称 name。"));
            return;
        }

        JsonElement arguments = default;
        if (parameters.TryGetProperty("arguments", out JsonElement argsElement))
        {
            if (argsElement.ValueKind == JsonValueKind.Object)
            {
                arguments = argsElement;
            }
            else if (argsElement.ValueKind != JsonValueKind.Null)
            {
                WriteError(output, id, -32602, Awaf.Core.Loc.T("无效的参数：arguments 必须是对象。"));
                return;
            }
        }

        string toolName = nameElement.GetString()!;
        string text;
        bool isError;
        var audit = new McpToolAuditInfo();
        long startTimestamp = Stopwatch.GetTimestamp();
        try
        {
            (text, isError) = CallTool(toolName, arguments, context, audit);
        }
        catch (ToolArgumentException ex)
        {
            text = LocalJson.Error(ex.Message);
            isError = true;
            audit.Error = ex.Message;
        }
        catch (Exception ex)
        {
            text = LocalJson.Error(Awaf.Core.Loc.T("操作失败：") + DirectoryLister.FriendlyError(ex));
            isError = true;
            audit.Error = DirectoryLister.FriendlyError(ex);
        }
        double durationMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;

        WriteResult(output, id, w =>
        {
            w.WriteStartObject();
            w.WriteStartArray("content");
            w.WriteStartObject();
            w.WriteString("type", "text");
            w.WriteString("text", text);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteBoolean("isError", isError);
            w.WriteEndObject();
        });

        if (context.Options.AuditEnabled && !string.IsNullOrWhiteSpace(context.Options.LedgerPath))
        {
            string? error = AgentLedger.ShortError(audit.Error);
            var record = new AgentAuditRecord
            {
                TimestampUtc = DateTime.UtcNow,
                SessionId = context.Session.SessionId,
                Client = context.Session.EffectiveClient,
                ClientVersion = context.Session.ClientVersion,
                ParentProcess = context.Session.ParentProcessName,
                ProcessId = context.Session.ProcessId,
                Tool = toolName,
                Category = audit.Category,
                Operation = audit.Operation,
                Query = audit.Query,
                Paths = NormalizeAuditPaths(audit.Paths),
                Count = audit.Count,
                Bytes = audit.Bytes,
                DurationMs = durationMs,
                Success = !isError && !audit.Blocked,
                Blocked = audit.Blocked,
                DryRun = audit.DryRun,
                Error = error,
            };
            AgentLedger.Append(context.Options.LedgerPath, record);
        }
    }

    static IReadOnlyList<string> NormalizeAuditPaths(IEnumerable<string>? raw)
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
            if (normalized.Length == 0) continue;
            if (!seen.Add(normalized)) continue;
            result.Add(normalized);
            if (result.Count >= AgentLedger.MaxPaths) break;
        }
        return result;
    }

    static string? CleanIdentity(string? value)
    {
        string text = (value ?? "").Trim();
        if (text.Length == 0) return null;
        return text.Length > 128 ? text[..128] : text;
    }

    static string? TryGetAuditString(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    static List<string> TryGetAuditStringList(JsonElement args, string name)
    {
        var list = new List<string>();
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Array)
            return list;
        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                string? text = item.GetString();
                if (!string.IsNullOrWhiteSpace(text)) list.Add(text);
            }
        }
        return list;
    }

    static void AuditReadError(McpToolAuditInfo audit, string? error)
    {
        if (!string.IsNullOrEmpty(error)) audit.Error = error;
    }

    static (string Text, bool IsError) CallTool(string name, JsonElement args, McpToolContext context, McpToolAuditInfo audit)
    {
        switch (name)
        {
            case "awaf_list_directory":
            {
                audit.Category = "list";
                audit.Operation = "read";
                string? auditPath = TryGetAuditString(args, "path");
                if (auditPath is not null) audit.Paths.Add(auditPath);
                string path = RequireString(args, "path");
                int? limit = OptionalInt(args, "limit");
                bool showHidden = OptionalBool(args, "show_hidden") ?? false;
                LocalListDirectoryResult result = LocalTools.ListDirectory(path, limit ?? LocalTools.DefaultListLimit, showHidden);
                audit.Count = result.Shown;
                AuditReadError(audit, result.Error);
                return (LocalJson.Serialize(result), !result.Succeeded);
            }
            case "awaf_search_files":
            {
                audit.Category = "search";
                audit.Operation = "search";
                audit.Query = TryGetAuditString(args, "query");
                string? auditRoot = TryGetAuditString(args, "root");
                if (auditRoot is not null) audit.Paths.Add(auditRoot);
                string root = RequireString(args, "root");
                string query = RequireString(args, "query");
                int? max = OptionalInt(args, "max_results");
                bool includeHidden = OptionalBool(args, "include_hidden") ?? false;
                bool useIndex = OptionalBool(args, "use_index") ?? false;
                LocalSearchResult result = LocalTools.SearchFiles(root, query, max ?? LocalTools.DefaultSearchMaxResults, includeHidden, useIndex: useIndex);
                audit.Count = result.Hits.Count;
                AuditReadError(audit, result.Error);
                return (LocalJson.Serialize(result), !result.Succeeded);
            }
            case "awaf_global_search":
            {
                audit.Category = "search";
                audit.Operation = "search";
                audit.Query = TryGetAuditString(args, "query");
                audit.Paths.AddRange(TryGetAuditStringList(args, "roots"));
                string query = RequireString(args, "query");
                IReadOnlyList<string>? roots = OptionalStringList(args, "roots");
                int? max = OptionalInt(args, "max_results");
                bool includeHidden = OptionalBool(args, "include_hidden") ?? false;
                bool useIndex = OptionalBool(args, "use_index") ?? true;
                LocalGlobalSearchResult result = LocalTools.SearchGlobal(query, roots, max ?? LocalTools.DefaultSearchMaxResults, includeHidden, useIndex);
                audit.Count = result.Hits.Count;
                audit.Paths.AddRange(result.Roots.Where(r => !string.IsNullOrWhiteSpace(r)));
                AuditReadError(audit, result.Error);
                return (LocalJson.Serialize(result), !result.Succeeded);
            }
            case "awaf_search_content":
            {
                audit.Category = "search";
                audit.Operation = "search";
                audit.Query = TryGetAuditString(args, "query");
                audit.Paths.AddRange(TryGetAuditStringList(args, "roots"));
                string query = RequireString(args, "query");
                IReadOnlyList<string>? roots = OptionalStringList(args, "roots");
                int? max = OptionalInt(args, "max_results");
                bool includeHidden = OptionalBool(args, "include_hidden") ?? false;
                bool regex = OptionalBool(args, "regex") ?? false;
                bool fixedStrings = OptionalBool(args, "fixed_strings") ?? false;
                bool caseSensitive = OptionalBool(args, "case_sensitive") ?? false;
                IReadOnlyList<string>? globs = OptionalStringList(args, "globs");
                int contextLines = Math.Clamp(OptionalInt(args, "context_lines") ?? 0, 0, 50);
                int timeoutMs = Math.Clamp(OptionalInt(args, "timeout_ms") ?? 0, 0, 600000);
                int maxHitsPerFile = Math.Clamp(
                    OptionalInt(args, "max_hits_per_file") ?? LocalTools.DefaultContentMaxHitsPerFile,
                    1, LocalTools.MaxContentMaxHitsPerFile);
                ContentSearchOptions? contentOptions = null;
                if (regex || fixedStrings || caseSensitive || (globs is { Count: > 0 }) || contextLines > 0 || timeoutMs > 0
                    || maxHitsPerFile > LocalTools.DefaultContentMaxHitsPerFile)
                {
                    List<string>? cleanGlobs = null;
                    if (globs is { Count: > 0 })
                    {
                        cleanGlobs = [];
                        foreach (string? rawGlob in globs)
                        {
                            string trimmedGlob = (rawGlob ?? "").Trim();
                            if (trimmedGlob.Length == 0) continue;
                            cleanGlobs.Add(trimmedGlob);
                            if (cleanGlobs.Count >= 32) break;
                        }
                    }
                    contentOptions = new ContentSearchOptions
                    {
                        Regex = regex,
                        FixedStrings = fixedStrings,
                        CaseSensitive = caseSensitive,
                        Globs = cleanGlobs is { Count: > 0 } ? cleanGlobs : null,
                        ContextLines = contextLines,
                        TimeoutMs = timeoutMs,
                        MaxHitsPerFile = maxHitsPerFile,
                    };
                }
                LocalContentSearchResult result = LocalTools.SearchContent(
                    query, roots, max ?? LocalTools.DefaultContentMaxResults, includeHidden, contentOptions);
                audit.Count = result.Hits.Count;
                audit.Paths.AddRange(result.Roots.Where(r => !string.IsNullOrWhiteSpace(r)));
                AuditReadError(audit, result.Error);
                return (LocalJson.Serialize(result), !result.Succeeded);
            }
            case "awaf_file_info":
            {
                audit.Category = "read";
                audit.Operation = "read";
                string? auditPath = TryGetAuditString(args, "path");
                if (auditPath is not null) audit.Paths.Add(auditPath);
                string path = RequireString(args, "path");
                bool hash = OptionalBool(args, "hash") ?? false;
                LocalFileInfoResult result = LocalTools.FileInfo(path, hash);
                audit.Count = 1;
                AuditReadError(audit, result.Error);
                return (LocalJson.Serialize(result), !result.Succeeded);
            }
            case "awaf_read_text":
            {
                audit.Category = "read";
                audit.Operation = "read";
                string? auditPath = TryGetAuditString(args, "path");
                if (auditPath is not null) audit.Paths.Add(auditPath);
                string path = RequireString(args, "path");
                int? maxChars = OptionalInt(args, "max_chars");
                LocalReadTextResult result = LocalTools.ReadText(path, maxChars ?? LocalTools.DefaultReadTextChars);
                audit.Count = 1;
                audit.Bytes = result.BytesRead;
                AuditReadError(audit, result.Error);
                return (LocalJson.Serialize(result), !result.Succeeded);
            }
            case "awaf_list_archive":
            {
                audit.Category = "read";
                audit.Operation = "read";
                string? auditPath = TryGetAuditString(args, "path");
                if (auditPath is not null) audit.Paths.Add(auditPath);
                string path = RequireString(args, "path");
                int? limit = OptionalInt(args, "limit");
                LocalArchiveResult result = LocalTools.ListArchive(path, limit ?? LocalTools.DefaultArchiveLimit);
                audit.Count = result.Entries.Count;
                AuditReadError(audit, result.Error);
                return (LocalJson.Serialize(result), !result.Succeeded);
            }
            case "awaf_create_folder":
            case "awaf_create_file":
            case "awaf_write_text":
            case "awaf_copy":
            case "awaf_move":
            case "awaf_rename":
            case "awaf_delete":
                return LocalAgentFileTools.Handle(name, args, context, audit);
            default:
                audit.Error = Awaf.Core.Loc.T($"未知工具：{name}");
                return (LocalJson.Error(Awaf.Core.Loc.T($"未知工具：{name}")), true);
        }
    }

    static string RequireString(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            throw new ToolArgumentException(Awaf.Core.Loc.T($"缺少参数 {name}。"));
        if (value.ValueKind != JsonValueKind.String)
            throw new ToolArgumentException(Awaf.Core.Loc.T($"参数 {name} 必须是字符串。"));
        return value.GetString() ?? "";
    }

    static int? OptionalInt(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int number))
            throw new ToolArgumentException(Awaf.Core.Loc.T($"参数 {name} 必须是整数。"));
        return number;
    }

    static bool? OptionalBool(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new ToolArgumentException(Awaf.Core.Loc.T($"参数 {name} 必须是布尔值。"));
        return value.GetBoolean();
    }

    static IReadOnlyList<string>? OptionalStringList(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.Array)
            throw new ToolArgumentException(Awaf.Core.Loc.T($"参数 {name} 必须是字符串数组。"));
        var list = new List<string>();
        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
                throw new ToolArgumentException(Awaf.Core.Loc.T($"参数 {name} 必须是字符串数组。"));
            list.Add(item.GetString() ?? "");
        }
        return list;
    }

    static void WriteToolsList(Utf8JsonWriter w)
    {
        w.WriteStartObject();
        w.WriteStartArray("tools");

        WriteToolStart(w, "awaf_list_directory", Awaf.Core.Loc.T("只读列出一个文件夹的内容（有数量上限，默认不显示隐藏/系统项）。"));
        WriteProperty(w, "path", "string", Awaf.Core.Loc.T("要列出的文件夹路径。"));
        WriteIntProperty(w, "limit", Awaf.Core.Loc.T("最多返回的条目数量。"), 1, LocalTools.MaxListLimit, LocalTools.DefaultListLimit);
        WriteBoolProperty(w, "show_hidden", Awaf.Core.Loc.T("是否包含隐藏和系统项。"), false);
        WriteSchemaEnd(w, ["path"]);

        WriteToolStart(w, "awaf_search_files", Awaf.Core.Loc.T("只读递归搜索文件夹（支持 Awaf 智能筛选：type:/ext:/size:/modified:），不写入索引或任何文件。"));
        WriteProperty(w, "root", "string", Awaf.Core.Loc.T("搜索起始文件夹路径。"));
        WriteProperty(w, "query", "string", Awaf.Core.Loc.T("搜索关键字及可选智能筛选，例如 ext:cs size:>1mb。"));
        WriteIntProperty(w, "max_results", Awaf.Core.Loc.T("最多返回的命中数量。"), 1, LocalTools.MaxSearchMaxResults, LocalTools.DefaultSearchMaxResults);
        WriteBoolProperty(w, "include_hidden", Awaf.Core.Loc.T("是否包含隐藏和系统项。"), false);
        WriteBoolProperty(w, "use_index", Awaf.Core.Loc.T("是否只读复用新鲜的持久化文件名索引（不会构建或写入索引）；默认 false 始终直接扫描。"), false);
        WriteSchemaEnd(w, ["root", "query"]);

        WriteToolStart(w, "awaf_global_search", Awaf.Core.Loc.T("只读跨多个根目录全局搜索（支持 Awaf 智能筛选 type:/ext:/size:/modified:）。默认复用新鲜的文件名索引但不构建、不刷新、不写入索引；索引缺失、过期或损坏时回退直接扫描。结果按路径去重并按匹配分数排序。"));
        WriteProperty(w, "query", "string", Awaf.Core.Loc.T("搜索关键字及可选智能筛选，例如 report ext:pdf size:>1mb。"));
        w.WriteStartObject("roots");
        w.WriteString("type", "array");
        w.WriteString("description", Awaf.Core.Loc.T("搜索根目录列表（1-16 个，自动去重）；省略或为空时使用所有就绪的固定磁盘。"));
        w.WriteStartObject("items");
        w.WriteString("type", "string");
        w.WriteEndObject();
        w.WriteNumber("minItems", 1);
        w.WriteNumber("maxItems", LocalTools.MaxGlobalRoots);
        w.WriteEndObject();
        WriteIntProperty(w, "max_results", Awaf.Core.Loc.T("最多返回的命中数量（合并所有根目录后截断）。"), 1, LocalTools.MaxSearchMaxResults, LocalTools.DefaultSearchMaxResults);
        WriteBoolProperty(w, "include_hidden", Awaf.Core.Loc.T("是否包含隐藏和系统项。"), false);
        WriteBoolProperty(w, "use_index", Awaf.Core.Loc.T("是否只读复用新鲜的持久化文件名索引（不会构建或写入索引）；默认 true。"), true);
        WriteSchemaEnd(w, ["query"]);

        WriteToolStart(w, "awaf_search_content", Awaf.Core.Loc.T("只读有界全文内容搜索：优先使用 ripgrep 后端，缺失时透明回退内置扫描；支持多词 AND、引号短语、Awaf 智能筛选 type:/ext:/size:/modified: 以及正则/固定字符串/大小写/glob/上下文/超时/每文件多命中（max_hits_per_file）等高级选项。跳过二进制/媒体/压缩包/可执行文件、重解析点和含 NUL 的二进制文件；不写入任何文件或索引。"));
        WriteProperty(w, "query", "string", Awaf.Core.Loc.T("要搜索的文件内容关键字（至少一个内容词），可附加 type:/ext:/size:/modified: 筛选，例如 needle ext:cs size:>1kb。"));
        w.WriteStartObject("roots");
        w.WriteString("type", "array");
        w.WriteString("description", Awaf.Core.Loc.T("搜索根目录列表（1-16 个，自动去重）；省略或为空时使用所有就绪的固定磁盘。"));
        w.WriteStartObject("items");
        w.WriteString("type", "string");
        w.WriteEndObject();
        w.WriteNumber("minItems", 1);
        w.WriteNumber("maxItems", LocalTools.MaxGlobalRoots);
        w.WriteEndObject();
        WriteIntProperty(w, "max_results", Awaf.Core.Loc.T("最多返回的命中数量（总数上限，截断时 truncated 为 true）。"), 1, LocalTools.MaxContentMaxResults, LocalTools.DefaultContentMaxResults);
        WriteIntProperty(w, "max_hits_per_file", Awaf.Core.Loc.T("每个文件最多返回的命中数量（1-20，默认 1 即每个文件最多一条；超过每文件上限不设置 truncated）。"), 1, LocalTools.MaxContentMaxHitsPerFile, LocalTools.DefaultContentMaxHitsPerFile);
        WriteBoolProperty(w, "include_hidden", Awaf.Core.Loc.T("是否包含隐藏和系统文件。"), false);
        WriteBoolProperty(w, "regex", Awaf.Core.Loc.T("把 query 当作正则表达式匹配（默认按智能筛选 + 多词 AND 字面匹配；与 fixed_strings 同时为 true 时以固定字符串为准）。"), false);
        WriteBoolProperty(w, "fixed_strings", Awaf.Core.Loc.T("固定字符串匹配：不解析智能筛选或正则，整个 query 作为单个字面字符串。"), false);
        WriteBoolProperty(w, "case_sensitive", Awaf.Core.Loc.T("区分大小写（默认不区分）。"), false);
        WriteStringArrayProperty(w, "globs", Awaf.Core.Loc.T("可选 include/exclude glob 规则（例如 *.cs、!bin/**，最多 32 条）。"), 32);
        WriteIntProperty(w, "context_lines", Awaf.Core.Loc.T("每个命中附带匹配行前后上下文行数（0 表示不附带）。"), 0, 50, 0);
        WriteIntProperty(w, "timeout_ms", Awaf.Core.Loc.T("整体搜索超时毫秒数（0 表示不超时；超时会终止 ripgrep 进程并返回错误）。"), 0, 600000, 0);
        WriteSchemaEnd(w, ["query"]);

        WriteToolStart(w, "awaf_file_info", Awaf.Core.Loc.T("只读读取文件或文件夹的元数据，可选计算常规文件的 SHA-256（最大 64 MB）。"));
        WriteProperty(w, "path", "string", Awaf.Core.Loc.T("文件或文件夹路径。"));
        WriteBoolProperty(w, "hash", Awaf.Core.Loc.T("是否计算 SHA-256 哈希。"), false);
        WriteSchemaEnd(w, ["path"]);

        WriteToolStart(w, "awaf_read_text", Awaf.Core.Loc.T("只读读取文本文件的开头部分（UTF-8，最大 64 KB / 16000 字符），拒绝二进制文件和压缩包。"));
        WriteProperty(w, "path", "string", Awaf.Core.Loc.T("文本文件路径。"));
        WriteIntProperty(w, "max_chars", Awaf.Core.Loc.T("最多返回的字符数量。"), 1, LocalTools.MaxReadTextChars, LocalTools.DefaultReadTextChars);
        WriteSchemaEnd(w, ["path"]);

        WriteToolStart(w, "awaf_list_archive", Awaf.Core.Loc.T("只读列出 ZIP、TAR、TAR.GZ/TGZ 或 GZ 压缩包的条目，不解压任何内容。"));
        WriteProperty(w, "path", "string", Awaf.Core.Loc.T("压缩包文件路径。"));
        WriteIntProperty(w, "limit", Awaf.Core.Loc.T("最多返回的条目数量。"), 1, LocalTools.MaxArchiveLimit, LocalTools.DefaultArchiveLimit);
        WriteSchemaEnd(w, ["path"]);

        WriteToolStart(w, "awaf_create_folder", Awaf.Core.Loc.T("写入工具：在绝对本地路径创建单个新文件夹（父文件夹必须存在，目标已存在时报错，不覆盖）。需要开启 MCP 写入权限（设置 McpAllowWrite 或 --allow-write），并受受保护路径与允许根目录限制；dry_run=true 仅预览不修改文件系统。"));
        WriteProperty(w, "path", "string", Awaf.Core.Loc.T("要创建的文件夹绝对路径。"));
        WriteBoolProperty(w, "dry_run", Awaf.Core.Loc.T("仅校验并返回计划，不实际创建。"), false);
        WriteSchemaEnd(w, ["path"]);

        WriteToolStart(w, "awaf_create_file", Awaf.Core.Loc.T("写入工具：创建新的 UTF-8 文本文件（不覆盖，目标已存在时报错；内容可选，最大 8 MiB；父文件夹必须存在）。需要开启 MCP 写入权限；dry_run=true 仅预览不写入。"));
        WriteProperty(w, "path", "string", Awaf.Core.Loc.T("要创建的文件的绝对路径。"));
        WriteProperty(w, "content", "string", Awaf.Core.Loc.T("可选的 UTF-8 文本内容，省略则创建空文件。"));
        WriteBoolProperty(w, "dry_run", Awaf.Core.Loc.T("仅校验并返回计划，不实际创建。"), false);
        WriteSchemaEnd(w, ["path"]);

        WriteToolStart(w, "awaf_write_text", Awaf.Core.Loc.T("写入工具：以 UTF-8 原子写入/覆盖或追加文本文件（同目录临时文件后替换，最大 8 MiB；append=true 追加到现有文件，否则覆盖/新建）。需要开启 MCP 写入权限；dry_run=true 仅预览不写入。"));
        WriteProperty(w, "path", "string", Awaf.Core.Loc.T("要写入的文本文件绝对路径。"));
        WriteProperty(w, "content", "string", Awaf.Core.Loc.T("要写入的 UTF-8 文本内容。"));
        WriteBoolProperty(w, "append", Awaf.Core.Loc.T("是否追加到现有文件末尾（默认 false 覆盖/新建）。"), false);
        WriteBoolProperty(w, "dry_run", Awaf.Core.Loc.T("仅校验并返回计划，不实际写入。"), false);
        WriteSchemaEnd(w, ["path", "content"]);

        WriteToolStart(w, "awaf_copy", Awaf.Core.Loc.T("写入/复制工具：把一个或多个源项目复制到已存在的目标文件夹。需要开启 MCP 写入权限且目标文件夹在允许根目录内。conflict 处理同名冲突：fail 预检失败且不产生任何修改（默认）、rename 自动重命名、skip 跳过、overwrite 覆盖（必须显式 confirm=true）。dry_run=true 仅返回计划不复制。"));
        WriteStringArrayProperty(w, "sources", Awaf.Core.Loc.T("源文件或文件夹绝对路径列表。"), 1, LocalAgentFileTools.MaxBatchItems);
        WriteProperty(w, "destination", "string", Awaf.Core.Loc.T("已存在的目标文件夹绝对路径。"));
        WriteEnumProperty(w, "conflict", Awaf.Core.Loc.T("同名冲突处理策略。"), ["fail", "rename", "overwrite", "skip"], "fail");
        WriteBoolProperty(w, "confirm", Awaf.Core.Loc.T("conflict=overwrite 时必须为 true 以确认覆盖。"), false);
        WriteBoolProperty(w, "dry_run", Awaf.Core.Loc.T("仅校验并返回计划，不实际复制。"), false);
        WriteSchemaEnd(w, ["sources", "destination"]);

        WriteToolStart(w, "awaf_move", Awaf.Core.Loc.T("写入/移动工具：把一个或多个源项目移动到已存在的目标文件夹（同文件夹移动为无操作，禁止移动到自身或子文件夹）。需要开启 MCP 写入权限且源与目标都在允许根目录内。conflict 处理同名冲突：fail 预检失败且不产生任何修改（默认）、rename 自动重命名、skip 跳过、overwrite 覆盖（必须显式 confirm=true）。dry_run=true 仅返回计划不移动。"));
        WriteStringArrayProperty(w, "sources", Awaf.Core.Loc.T("源文件或文件夹绝对路径列表。"), 1, LocalAgentFileTools.MaxBatchItems);
        WriteProperty(w, "destination", "string", Awaf.Core.Loc.T("已存在的目标文件夹绝对路径。"));
        WriteEnumProperty(w, "conflict", Awaf.Core.Loc.T("同名冲突处理策略。"), ["fail", "rename", "overwrite", "skip"], "fail");
        WriteBoolProperty(w, "confirm", Awaf.Core.Loc.T("conflict=overwrite 时必须为 true 以确认覆盖。"), false);
        WriteBoolProperty(w, "dry_run", Awaf.Core.Loc.T("仅校验并返回计划，不实际移动。"), false);
        WriteSchemaEnd(w, ["sources", "destination"]);

        WriteToolStart(w, "awaf_rename", Awaf.Core.Loc.T("写入工具：在同一文件夹内重命名文件或文件夹（new_name 必须是合法单段名称，不能包含路径分隔符；禁止重命名驱动器根目录）。需要开启 MCP 写入权限且路径在允许根目录内；dry_run=true 仅预览不重命名。"));
        WriteProperty(w, "path", "string", Awaf.Core.Loc.T("要重命名的项目绝对路径。"));
        WriteProperty(w, "new_name", "string", Awaf.Core.Loc.T("新的文件或文件夹名称（不含路径分隔符）。"));
        WriteBoolProperty(w, "dry_run", Awaf.Core.Loc.T("仅校验并返回计划，不实际重命名。"), false);
        WriteSchemaEnd(w, ["path", "new_name"]);

        WriteToolStart(w, "awaf_delete", Awaf.Core.Loc.T("写入/删除工具：删除一个或多个项目。默认移到回收站；permanent=true 永久删除需要开启 McpAllowPermanentDelete。实际删除必须 confirm=true（dry_run=true 预览时除外）；禁止删除驱动器根目录与受保护位置。需要开启 MCP 写入权限且路径在允许根目录内。"));
        WriteStringArrayProperty(w, "paths", Awaf.Core.Loc.T("要删除的项目绝对路径列表。"), 1, LocalAgentFileTools.MaxBatchItems);
        WriteBoolProperty(w, "permanent", Awaf.Core.Loc.T("是否永久删除（需要 McpAllowPermanentDelete，默认 false 移到回收站）。"), false);
        WriteBoolProperty(w, "confirm", Awaf.Core.Loc.T("实际删除必须为 true 以确认操作。"), false);
        WriteBoolProperty(w, "dry_run", Awaf.Core.Loc.T("仅校验并返回计划，不实际删除。"), false);
        WriteSchemaEnd(w, ["paths"]);

        w.WriteEndArray();
        w.WriteEndObject();
    }

    static void WriteStringArrayProperty(Utf8JsonWriter w, string name, string description, int minItems, int maxItems)
    {
        w.WriteStartObject(name);
        w.WriteString("type", "array");
        w.WriteString("description", description);
        w.WriteStartObject("items");
        w.WriteString("type", "string");
        w.WriteEndObject();
        w.WriteNumber("minItems", minItems);
        w.WriteNumber("maxItems", maxItems);
        w.WriteEndObject();
    }

    static void WriteEnumProperty(Utf8JsonWriter w, string name, string description, string[] values, string defaultValue)
    {
        w.WriteStartObject(name);
        w.WriteString("type", "string");
        w.WriteString("description", description);
        w.WriteStartArray("enum");
        foreach (string value in values) w.WriteStringValue(value);
        w.WriteEndArray();
        w.WriteString("default", defaultValue);
        w.WriteEndObject();
    }

    static void WriteToolStart(Utf8JsonWriter w, string name, string description)
    {
        w.WriteStartObject();
        w.WriteString("name", name);
        w.WriteString("description", description);
        w.WriteStartObject("inputSchema");
        w.WriteString("type", "object");
        w.WriteStartObject("properties");
    }

    static void WriteProperty(Utf8JsonWriter w, string name, string type, string description)
    {
        w.WriteStartObject(name);
        w.WriteString("type", type);
        w.WriteString("description", description);
        w.WriteEndObject();
    }

    static void WriteIntProperty(Utf8JsonWriter w, string name, string description, int min, int max, int defaultValue)
    {
        w.WriteStartObject(name);
        w.WriteString("type", "integer");
        w.WriteString("description", description);
        w.WriteNumber("minimum", min);
        w.WriteNumber("maximum", max);
        w.WriteNumber("default", defaultValue);
        w.WriteEndObject();
    }

    static void WriteBoolProperty(Utf8JsonWriter w, string name, string description, bool defaultValue)
    {
        w.WriteStartObject(name);
        w.WriteString("type", "boolean");
        w.WriteString("description", description);
        w.WriteBoolean("default", defaultValue);
        w.WriteEndObject();
    }

    static void WriteStringArrayProperty(Utf8JsonWriter w, string name, string description, int maxItems)
    {
        w.WriteStartObject(name);
        w.WriteString("type", "array");
        w.WriteString("description", description);
        w.WriteStartObject("items");
        w.WriteString("type", "string");
        w.WriteEndObject();
        w.WriteNumber("maxItems", maxItems);
        w.WriteEndObject();
    }

    static void WriteSchemaEnd(Utf8JsonWriter w, string[] required)
    {
        w.WriteEndObject(); // properties
        w.WriteStartArray("required");
        foreach (string name in required) w.WriteStringValue(name);
        w.WriteEndArray();
        w.WriteBoolean("additionalProperties", false);
        w.WriteEndObject(); // inputSchema
        w.WriteEndObject(); // tool
    }

    static void WriteResult(TextWriter output, JsonElement? id, Action<Utf8JsonWriter> writeResult)
    {
        string line = WriteJson(w =>
        {
            w.WriteStartObject();
            w.WriteString("jsonrpc", "2.0");
            w.WritePropertyName("id");
            if (id.HasValue) id.Value.WriteTo(w); else w.WriteNullValue();
            w.WritePropertyName("result");
            writeResult(w);
            w.WriteEndObject();
        });
        WriteLine(output, line);
    }

    static void WriteError(TextWriter output, JsonElement? id, int code, string message)
    {
        string line = WriteJson(w =>
        {
            w.WriteStartObject();
            w.WriteString("jsonrpc", "2.0");
            w.WritePropertyName("id");
            if (id.HasValue) id.Value.WriteTo(w); else w.WriteNullValue();
            w.WriteStartObject("error");
            w.WriteNumber("code", code);
            w.WriteString("message", message);
            w.WriteEndObject();
            w.WriteEndObject();
        });
        WriteLine(output, line);
    }

    static string WriteJson(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream(256);
        using (var writer = new Utf8JsonWriter(stream, s_writerOptions))
        {
            write(writer);
        }
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    static void WriteLine(TextWriter output, string line)
    {
        output.Write(line);
        output.Write('\n');
        output.Flush();
    }
}
