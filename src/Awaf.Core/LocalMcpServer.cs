using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Awaf.Core;

/// <summary>
/// Local, read-only MCP server speaking JSON-RPC 2.0 over newline-delimited stdio.
/// No sockets, no listening ports, no UI, no settings writes and no stdout output other than JSON-RPC responses.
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

    sealed class ToolArgumentException(string message) : Exception(message);

    public static int Run(TextReader input, TextWriter output, TextWriter? error = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                string? line = ReadBoundedLine(input, MaxLineChars, out bool tooLong, ct);
                if (line is null) break;
                if (tooLong)
                {
                    WriteError(output, null, -32700, "请求行超过最大长度限制（1 MB）。");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(line)) continue;

                try
                {
                    ProcessLine(line, output);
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
                    WriteError(output, null, -32603, "服务器内部错误。");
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

    static void ProcessLine(string line, TextWriter output)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            WriteError(output, null, -32700, "无法解析 JSON 请求。");
            return;
        }
        using (doc)
        {
            HandleRoot(doc.RootElement, output);
        }
    }

    static void HandleRoot(JsonElement root, TextWriter output)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            WriteError(output, null, -32600, "无效的 JSON-RPC 请求。");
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
                WriteError(output, null, -32600, "无效的 JSON-RPC 请求 id。");
                return;
            }
        }

        if (!root.TryGetProperty("jsonrpc", out JsonElement version) ||
            version.ValueKind != JsonValueKind.String ||
            !string.Equals(version.GetString(), "2.0", StringComparison.Ordinal))
        {
            WriteError(output, hasId ? id : null, -32600, "无效的 JSON-RPC 请求：jsonrpc 必须为 \"2.0\"。");
            return;
        }

        if (!root.TryGetProperty("method", out JsonElement methodElement) ||
            methodElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrEmpty(methodElement.GetString()))
        {
            WriteError(output, hasId ? id : null, -32600, "无效的 JSON-RPC 请求：缺少 method。");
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
                HandleInitialize(root, id, output);
                return;
            case "ping":
                WriteResult(output, id, static w => { w.WriteStartObject(); w.WriteEndObject(); });
                return;
            case "tools/list":
                WriteResult(output, id, WriteToolsList);
                return;
            case "tools/call":
                HandleToolsCall(root, id, output);
                return;
            default:
                WriteError(output, id, -32601, $"未知方法：{method}");
                return;
        }
    }

    static void HandleInitialize(JsonElement root, JsonElement id, TextWriter output)
    {
        string? requested = null;
        if (root.TryGetProperty("params", out JsonElement parameters) && parameters.ValueKind != JsonValueKind.Null)
        {
            if (parameters.ValueKind != JsonValueKind.Object)
            {
                WriteError(output, id, -32602, "无效的参数：params 必须是对象。");
                return;
            }
            if (parameters.TryGetProperty("protocolVersion", out JsonElement pv) && pv.ValueKind != JsonValueKind.Null)
            {
                if (pv.ValueKind != JsonValueKind.String)
                {
                    WriteError(output, id, -32602, "无效的参数：protocolVersion 必须是字符串。");
                    return;
                }
                requested = pv.GetString();
            }
        }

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

    static void HandleToolsCall(JsonElement root, JsonElement id, TextWriter output)
    {
        if (!root.TryGetProperty("params", out JsonElement parameters) || parameters.ValueKind != JsonValueKind.Object)
        {
            WriteError(output, id, -32602, "无效的参数：缺少 params 对象。");
            return;
        }
        if (!parameters.TryGetProperty("name", out JsonElement nameElement) ||
            nameElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(nameElement.GetString()))
        {
            WriteError(output, id, -32602, "无效的参数：缺少工具名称 name。");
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
                WriteError(output, id, -32602, "无效的参数：arguments 必须是对象。");
                return;
            }
        }

        string toolName = nameElement.GetString()!;
        string text;
        bool isError;
        try
        {
            (text, isError) = CallTool(toolName, arguments);
        }
        catch (ToolArgumentException ex)
        {
            text = LocalJson.Error(ex.Message);
            isError = true;
        }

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
    }

    static (string Text, bool IsError) CallTool(string name, JsonElement args)
    {
        switch (name)
        {
            case "awaf_list_directory":
            {
                string path = RequireString(args, "path");
                int? limit = OptionalInt(args, "limit");
                bool showHidden = OptionalBool(args, "show_hidden") ?? false;
                LocalListDirectoryResult result = LocalTools.ListDirectory(path, limit ?? LocalTools.DefaultListLimit, showHidden);
                return (LocalJson.Serialize(result), !result.Succeeded);
            }
            case "awaf_search_files":
            {
                string root = RequireString(args, "root");
                string query = RequireString(args, "query");
                int? max = OptionalInt(args, "max_results");
                bool includeHidden = OptionalBool(args, "include_hidden") ?? false;
                bool useIndex = OptionalBool(args, "use_index") ?? false;
                LocalSearchResult result = LocalTools.SearchFiles(root, query, max ?? LocalTools.DefaultSearchMaxResults, includeHidden, useIndex: useIndex);
                return (LocalJson.Serialize(result), !result.Succeeded);
            }
            case "awaf_global_search":
            {
                string query = RequireString(args, "query");
                IReadOnlyList<string>? roots = OptionalStringList(args, "roots");
                int? max = OptionalInt(args, "max_results");
                bool includeHidden = OptionalBool(args, "include_hidden") ?? false;
                bool useIndex = OptionalBool(args, "use_index") ?? true;
                LocalGlobalSearchResult result = LocalTools.SearchGlobal(query, roots, max ?? LocalTools.DefaultSearchMaxResults, includeHidden, useIndex);
                return (LocalJson.Serialize(result), !result.Succeeded);
            }
            case "awaf_search_content":
            {
                string query = RequireString(args, "query");
                IReadOnlyList<string>? roots = OptionalStringList(args, "roots");
                int? max = OptionalInt(args, "max_results");
                bool includeHidden = OptionalBool(args, "include_hidden") ?? false;
                LocalContentSearchResult result = LocalTools.SearchContent(
                    query, roots, max ?? LocalTools.DefaultContentMaxResults, includeHidden);
                return (LocalJson.Serialize(result), !result.Succeeded);
            }
            case "awaf_file_info":
            {
                string path = RequireString(args, "path");
                bool hash = OptionalBool(args, "hash") ?? false;
                LocalFileInfoResult result = LocalTools.FileInfo(path, hash);
                return (LocalJson.Serialize(result), !result.Succeeded);
            }
            case "awaf_read_text":
            {
                string path = RequireString(args, "path");
                int? maxChars = OptionalInt(args, "max_chars");
                LocalReadTextResult result = LocalTools.ReadText(path, maxChars ?? LocalTools.DefaultReadTextChars);
                return (LocalJson.Serialize(result), !result.Succeeded);
            }
            case "awaf_list_archive":
            {
                string path = RequireString(args, "path");
                int? limit = OptionalInt(args, "limit");
                LocalArchiveResult result = LocalTools.ListArchive(path, limit ?? LocalTools.DefaultArchiveLimit);
                return (LocalJson.Serialize(result), !result.Succeeded);
            }
            default:
                return (LocalJson.Error($"未知工具：{name}"), true);
        }
    }

    static string RequireString(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            throw new ToolArgumentException($"缺少参数 {name}。");
        if (value.ValueKind != JsonValueKind.String)
            throw new ToolArgumentException($"参数 {name} 必须是字符串。");
        return value.GetString() ?? "";
    }

    static int? OptionalInt(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int number))
            throw new ToolArgumentException($"参数 {name} 必须是整数。");
        return number;
    }

    static bool? OptionalBool(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new ToolArgumentException($"参数 {name} 必须是布尔值。");
        return value.GetBoolean();
    }

    static IReadOnlyList<string>? OptionalStringList(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.Array)
            throw new ToolArgumentException($"参数 {name} 必须是字符串数组。");
        var list = new List<string>();
        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
                throw new ToolArgumentException($"参数 {name} 必须是字符串数组。");
            list.Add(item.GetString() ?? "");
        }
        return list;
    }

    static void WriteToolsList(Utf8JsonWriter w)
    {
        w.WriteStartObject();
        w.WriteStartArray("tools");

        WriteToolStart(w, "awaf_list_directory", "只读列出一个文件夹的内容（有数量上限，默认不显示隐藏/系统项）。");
        WriteProperty(w, "path", "string", "要列出的文件夹路径。");
        WriteIntProperty(w, "limit", "最多返回的条目数量。", 1, LocalTools.MaxListLimit, LocalTools.DefaultListLimit);
        WriteBoolProperty(w, "show_hidden", "是否包含隐藏和系统项。", false);
        WriteSchemaEnd(w, ["path"]);

        WriteToolStart(w, "awaf_search_files", "只读递归搜索文件夹（支持 Awaf 智能筛选：type:/ext:/size:/modified:），不写入索引或任何文件。");
        WriteProperty(w, "root", "string", "搜索起始文件夹路径。");
        WriteProperty(w, "query", "string", "搜索关键字及可选智能筛选，例如 ext:cs size:>1mb。");
        WriteIntProperty(w, "max_results", "最多返回的命中数量。", 1, LocalTools.MaxSearchMaxResults, LocalTools.DefaultSearchMaxResults);
        WriteBoolProperty(w, "include_hidden", "是否包含隐藏和系统项。", false);
        WriteBoolProperty(w, "use_index", "是否只读复用新鲜的持久化文件名索引（不会构建或写入索引）；默认 false 始终直接扫描。", false);
        WriteSchemaEnd(w, ["root", "query"]);

        WriteToolStart(w, "awaf_global_search", "只读跨多个根目录全局搜索（支持 Awaf 智能筛选 type:/ext:/size:/modified:）。默认复用新鲜的文件名索引但不构建、不刷新、不写入索引；索引缺失、过期或损坏时回退直接扫描。结果按路径去重并按匹配分数排序。");
        WriteProperty(w, "query", "string", "搜索关键字及可选智能筛选，例如 report ext:pdf size:>1mb。");
        w.WriteStartObject("roots");
        w.WriteString("type", "array");
        w.WriteString("description", "搜索根目录列表（1-16 个，自动去重）；省略或为空时使用所有就绪的固定磁盘。");
        w.WriteStartObject("items");
        w.WriteString("type", "string");
        w.WriteEndObject();
        w.WriteNumber("minItems", 1);
        w.WriteNumber("maxItems", LocalTools.MaxGlobalRoots);
        w.WriteEndObject();
        WriteIntProperty(w, "max_results", "最多返回的命中数量（合并所有根目录后截断）。", 1, LocalTools.MaxSearchMaxResults, LocalTools.DefaultSearchMaxResults);
        WriteBoolProperty(w, "include_hidden", "是否包含隐藏和系统项。", false);
        WriteBoolProperty(w, "use_index", "是否只读复用新鲜的持久化文件名索引（不会构建或写入索引）；默认 true。", true);
        WriteSchemaEnd(w, ["query"]);

        WriteToolStart(w, "awaf_search_content", "只读有界全文内容搜索：按 UTF-8/UTF-16 文本解码扫描文本、代码、Markdown、配置文件，多个关键字按不区分大小写的 AND 匹配（引号内为短语），支持 Awaf 智能筛选 type:/ext:/size:/modified: 作为附加文件筛选。跳过二进制/媒体/压缩包/可执行文件、重解析点和含 NUL 的二进制文件；不写入任何文件或索引。");
        WriteProperty(w, "query", "string", "要搜索的文件内容关键字（至少一个内容词），可附加 type:/ext:/size:/modified: 筛选，例如 needle ext:cs size:>1kb。");
        w.WriteStartObject("roots");
        w.WriteString("type", "array");
        w.WriteString("description", "搜索根目录列表（1-16 个，自动去重）；省略或为空时使用所有就绪的固定磁盘。");
        w.WriteStartObject("items");
        w.WriteString("type", "string");
        w.WriteEndObject();
        w.WriteNumber("minItems", 1);
        w.WriteNumber("maxItems", LocalTools.MaxGlobalRoots);
        w.WriteEndObject();
        WriteIntProperty(w, "max_results", "最多返回的文件命中数量（每个文件最多一条，截断时 truncated 为 true）。", 1, LocalTools.MaxContentMaxResults, LocalTools.DefaultContentMaxResults);
        WriteBoolProperty(w, "include_hidden", "是否包含隐藏和系统文件。", false);
        WriteSchemaEnd(w, ["query"]);

        WriteToolStart(w, "awaf_file_info", "只读读取文件或文件夹的元数据，可选计算常规文件的 SHA-256（最大 64 MB）。");
        WriteProperty(w, "path", "string", "文件或文件夹路径。");
        WriteBoolProperty(w, "hash", "是否计算 SHA-256 哈希。", false);
        WriteSchemaEnd(w, ["path"]);

        WriteToolStart(w, "awaf_read_text", "只读读取文本文件的开头部分（UTF-8，最大 64 KB / 16000 字符），拒绝二进制文件和压缩包。");
        WriteProperty(w, "path", "string", "文本文件路径。");
        WriteIntProperty(w, "max_chars", "最多返回的字符数量。", 1, LocalTools.MaxReadTextChars, LocalTools.DefaultReadTextChars);
        WriteSchemaEnd(w, ["path"]);

        WriteToolStart(w, "awaf_list_archive", "只读列出 ZIP、TAR、TAR.GZ/TGZ 或 GZ 压缩包的条目，不解压任何内容。");
        WriteProperty(w, "path", "string", "压缩包文件路径。");
        WriteIntProperty(w, "limit", "最多返回的条目数量。", 1, LocalTools.MaxArchiveLimit, LocalTools.DefaultArchiveLimit);
        WriteSchemaEnd(w, ["path"]);

        w.WriteEndArray();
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
