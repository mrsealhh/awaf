using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Awaf.Core;

/// <summary>Parsed request line for the index worker protocol.</summary>
public sealed record IndexWorkerRequest(
    long? Id,
    string Op,
    string? Root,
    string? Query,
    bool IncludeHidden,
    int MaxResults,
    bool Full);

/// <summary>One parsed line from the worker: a response, a background progress event or a refresh event.</summary>
public sealed record IndexWorkerIncoming(
    string Kind,
    long? Id,
    bool Ok,
    string? Op,
    string? Error,
    string? Code,
    IndexWorkerSearchResult? Search,
    IndexWorkerStatus? Status,
    IndexTrimResult? Trim,
    IndexRootState? Index,
    IReadOnlyList<IndexRootState>? Indexes,
    bool Cancelled,
    string? EventRoot,
    IndexBuildProgress? Progress,
    int? Pid);

/// <summary>
/// Newline-delimited JSON protocol shared by the <c>--index-worker</c> process and <see cref="IndexWorkerEngine"/>.
/// All output is compact UTF-8 without BOM; every line is a complete JSON object. No network or socket APIs are used.
/// </summary>
public static class IndexWorkerProtocol
{
    public const int MaxLineChars = 4 * 1024 * 1024;

    static readonly JsonWriterOptions s_writerOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    static string WriteJson(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer, s_writerOptions))
        {
            write(writer);
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    static void WriteId(Utf8JsonWriter w, long? id, string propertyName = "id")
    {
        if (id.HasValue) w.WriteNumber(propertyName, id.Value);
        else w.WriteNull(propertyName);
    }

    static void WriteNullableString(Utf8JsonWriter w, string name, string? value)
    {
        if (value is null) w.WriteNull(name);
        else w.WriteString(name, value);
    }

    static void WriteStringArray(Utf8JsonWriter w, string name, IReadOnlyList<string>? values)
    {
        if (values is null)
        {
            w.WriteNull(name);
            return;
        }
        w.WriteStartArray(name);
        for (int i = 0; i < values.Count; i++) w.WriteStringValue(values[i]);
        w.WriteEndArray();
    }

    // ---- Client request serializers ------------------------------------------------------------

    public static string SerializePing(long id) => WriteJson(w =>
    {
        w.WriteStartObject();
        WriteId(w, id);
        w.WriteString("op", "ping");
        w.WriteEndObject();
    });

    public static string SerializeStatus(long id) => WriteJson(w =>
    {
        w.WriteStartObject();
        WriteId(w, id);
        w.WriteString("op", "status");
        w.WriteEndObject();
    });

    public static string SerializeSearch(long id, string root, string query, bool includeHidden, int maxResults) => WriteJson(w =>
    {
        w.WriteStartObject();
        WriteId(w, id);
        w.WriteString("op", "search");
        w.WriteString("root", root);
        w.WriteString("query", query);
        w.WriteBoolean("includeHidden", includeHidden);
        w.WriteNumber("maxResults", maxResults);
        w.WriteEndObject();
    });

    public static string SerializeRefresh(long id, string? root, bool full = true) => WriteJson(w =>
    {
        w.WriteStartObject();
        WriteId(w, id);
        w.WriteString("op", "refresh");
        if (root is null) w.WriteNull("root");
        else w.WriteString("root", root);
        w.WriteBoolean("full", full);
        w.WriteEndObject();
    });

    public static string SerializeTrim(long id) => WriteJson(w =>
    {
        w.WriteStartObject();
        WriteId(w, id);
        w.WriteString("op", "trim");
        w.WriteEndObject();
    });

    public static string SerializeShutdown(long id) => WriteJson(w =>
    {
        w.WriteStartObject();
        WriteId(w, id);
        w.WriteString("op", "shutdown");
        w.WriteEndObject();
    });

    // ---- Server response/event serializers ----------------------------------------------------

    public static string SerializePingResponse(long? id, int protocolVersion, int pid) => WriteJson(w =>
    {
        w.WriteStartObject();
        WriteId(w, id);
        w.WriteBoolean("ok", true);
        w.WriteString("op", "ping");
        w.WriteBoolean("pong", true);
        w.WriteNumber("protocolVersion", protocolVersion);
        w.WriteNumber("pid", pid);
        w.WriteEndObject();
    });

    public static string SerializeError(long? id, string code, string message, string? op = null) => WriteJson(w =>
    {
        w.WriteStartObject();
        WriteId(w, id);
        w.WriteBoolean("ok", false);
        if (op is not null) w.WriteString("op", op);
        w.WriteString("code", code);
        w.WriteString("error", message);
        w.WriteEndObject();
    });

    public static string SerializeStatusResponse(long? id, IndexWorkerStatus status) => WriteJson(w =>
    {
        w.WriteStartObject();
        WriteId(w, id);
        w.WriteBoolean("ok", true);
        w.WriteString("op", "status");
        w.WritePropertyName("status");
        WriteStatus(w, status);
        w.WriteEndObject();
    });

    public static string SerializeSearchResponse(long? id, IndexWorkerSearchResult result) => WriteJson(w =>
    {
        w.WriteStartObject();
        WriteId(w, id);
        w.WriteBoolean("ok", true);
        w.WriteString("op", "search");
        w.WritePropertyName("outcome");
        WriteOutcome(w, result.Outcome);
        w.WritePropertyName("index");
        WriteRootState(w, result.Index);
        w.WriteEndObject();
    });

    public static string SerializeRefreshResponse(long? id, IReadOnlyList<IndexRootState> states, bool cancelled) => WriteJson(w =>
    {
        w.WriteStartObject();
        WriteId(w, id);
        w.WriteBoolean("ok", true);
        w.WriteString("op", "refresh");
        w.WriteBoolean("cancelled", cancelled);
        if (states.Count > 0)
        {
            w.WritePropertyName("index");
            WriteRootState(w, states[0]);
        }
        else
        {
            w.WriteNull("index");
        }
        w.WriteStartArray("indexes");
        for (int i = 0; i < states.Count; i++) WriteRootState(w, states[i]);
        w.WriteEndArray();
        w.WriteEndObject();
    });

    public static string SerializeTrimResponse(long? id, IndexTrimResult result) => WriteJson(w =>
    {
        w.WriteStartObject();
        WriteId(w, id);
        w.WriteBoolean("ok", true);
        w.WriteString("op", "trim");
        w.WritePropertyName("trim");
        WriteTrim(w, result);
        w.WriteEndObject();
    });

    public static string SerializeShutdownResponse(long? id) => WriteJson(w =>
    {
        w.WriteStartObject();
        WriteId(w, id);
        w.WriteBoolean("ok", true);
        w.WriteString("op", "shutdown");
        w.WriteBoolean("shutdown", true);
        w.WriteEndObject();
    });

    public static string SerializeProgressEvent(string root, IndexBuildProgress progress) => WriteJson(w =>
    {
        w.WriteStartObject();
        w.WriteString("event", "progress");
        w.WriteString("root", root);
        w.WriteNumber("directoriesScanned", progress.DirectoriesScanned);
        w.WriteNumber("entriesFound", progress.EntriesFound);
        w.WriteString("currentFolder", progress.CurrentFolder);
        w.WriteEndObject();
    });

    public static string SerializeRefreshEvent(string root, IndexRootState state) => WriteJson(w =>
    {
        w.WriteStartObject();
        w.WriteString("event", "refresh");
        w.WriteString("root", root);
        w.WritePropertyName("index");
        WriteRootState(w, state);
        w.WriteEndObject();
    });

    static void WriteRootState(Utf8JsonWriter w, IndexRootState state)
    {
        w.WriteStartObject();
        w.WriteString("root", state.Root);
        w.WriteString("state", state.State);
        w.WriteBoolean("fresh", state.Fresh);
        w.WriteBoolean("refreshing", state.Refreshing);
        w.WriteBoolean("loaded", state.Loaded);
        w.WriteNumber("builtAtUtcTicks", state.BuiltAtUtcTicks);
        w.WriteNumber("entryCount", state.EntryCount);
        w.WriteNumber("directoriesScanned", state.DirectoriesScanned);
        w.WriteBoolean("truncated", state.Truncated);
        w.WriteBoolean("persisted", state.Persisted);
        w.WriteBoolean("watcherActive", state.WatcherActive);
        w.WriteNumber("dirtyFolderCount", state.DirtyFolderCount);
        WriteNullableString(w, "lastError", state.LastError);
        w.WriteString("engineMode", state.EngineMode);
        w.WriteBoolean("usnAvailable", state.UsnAvailable);
        WriteNullableString(w, "usnUnavailableReason", state.UsnUnavailableReason);
        w.WriteNumber("lastUsn", state.LastUsn);
        w.WriteNumber("journalId", state.JournalId);
        w.WriteNumber("lastSyncUtcTicks", state.LastSyncUtcTicks);
        w.WriteEndObject();
    }

    static void WriteStatus(Utf8JsonWriter w, IndexWorkerStatus status)
    {
        w.WriteStartObject();
        w.WriteNumber("pid", status.Pid);
        w.WriteString("indexDirectory", status.IndexDirectory);
        w.WriteNumber("ttlSeconds", status.TtlSeconds);
        w.WriteNumber("maxEntries", status.MaxEntries);
        w.WriteNumber("maxDirectories", status.MaxDirectories);
        w.WriteNumber("maxDepth", status.MaxDepth);
        w.WriteNumber("maxCachedRoots", status.MaxCachedRoots);
        w.WriteNumber("maxCachedBytes", status.MaxCachedBytes);
        w.WriteNumber("cachedRoots", status.CachedRoots);
        w.WriteNumber("cachedBytes", status.CachedBytes);
        w.WriteNumber("workingSetBytes", status.WorkingSetBytes);
        w.WriteBoolean("usnEnabled", status.UsnEnabled);
        w.WriteNumber("lastUsnSyncUtcTicks", status.LastUsnSyncUtcTicks);
        w.WriteStartArray("roots");
        for (int i = 0; i < status.Roots.Count; i++) WriteRootState(w, status.Roots[i]);
        w.WriteEndArray();
        w.WriteEndObject();
    }

    static void WriteOutcome(Utf8JsonWriter w, SearchOutcome outcome)
    {
        w.WriteStartObject();
        w.WriteString("root", outcome.Root);
        w.WriteString("query", outcome.Query);
        w.WriteStartArray("hits");
        for (int i = 0; i < outcome.Hits.Count; i++)
        {
            SearchHit hit = outcome.Hits[i];
            FileEntry entry = hit.Entry;
            w.WriteStartObject();
            w.WriteString("path", entry.Path);
            w.WriteString("name", entry.Name);
            WriteNullableString(w, "extension", entry.Extension);
            w.WriteBoolean("isDirectory", entry.IsDirectory);
            w.WriteBoolean("isHidden", entry.IsHidden);
            w.WriteBoolean("isSystem", entry.IsSystem);
            w.WriteBoolean("isReparsePoint", entry.IsReparsePoint);
            w.WriteNumber("size", entry.Size);
            w.WriteNumber("modifiedTicks", entry.Modified.Ticks);
            w.WriteNumber("createdTicks", entry.Created.Ticks);
            w.WriteNumber("kind", (int)entry.Kind);
            WriteNullableString(w, "linkTarget", entry.LinkTarget);
            w.WriteString("relativeFolder", hit.RelativeFolder);
            w.WriteNumber("score", hit.Score);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteNumber("directoriesScanned", outcome.DirectoriesScanned);
        w.WriteBoolean("truncated", outcome.Truncated);
        w.WriteNumber("elapsedMs", outcome.Elapsed.TotalMilliseconds);
        WriteNullableString(w, "error", outcome.Error);
        w.WriteBoolean("fromIndex", outcome.FromIndex);
        WriteNullableString(w, "filterSummary", outcome.FilterSummary);
        WriteStringArray(w, "filterLabels", outcome.FilterLabels);
        WriteStringArray(w, "warnings", outcome.Warnings);
        w.WriteEndObject();
    }

    static void WriteTrim(Utf8JsonWriter w, IndexTrimResult result)
    {
        w.WriteStartObject();
        w.WriteNumber("beforeWorkingSetBytes", result.BeforeWorkingSetBytes);
        w.WriteNumber("afterWorkingSetBytes", result.AfterWorkingSetBytes);
        w.WriteNumber("beforeManagedBytes", result.BeforeManagedBytes);
        w.WriteNumber("afterManagedBytes", result.AfterManagedBytes);
        w.WriteNumber("clearedRoots", result.ClearedRoots);
        w.WriteNumber("clearedWatchers", result.ClearedWatchers);
        w.WriteEndObject();
    }

    // ---- Server request parser -----------------------------------------------------------------

    public static bool TryParseRequest(string line, out long? id, out IndexWorkerRequest? request, out string error)
    {
        id = null;
        request = null;
        error = "";
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException ex)
        {
            error = Awaf.Core.Loc.T("无法解析 JSON 请求：") + ex.Message;
            return false;
        }
        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = Awaf.Core.Loc.T("请求必须是 JSON 对象。");
                return false;
            }
            if (root.TryGetProperty("id", out JsonElement idElement) && idElement.ValueKind != JsonValueKind.Null)
            {
                if (idElement.ValueKind != JsonValueKind.Number || !idElement.TryGetInt64(out long parsedId))
                {
                    error = Awaf.Core.Loc.T("id 必须是整数或 null。");
                    return false;
                }
                id = parsedId;
            }
            if (!root.TryGetProperty("op", out JsonElement opElement) || opElement.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(opElement.GetString()))
            {
                error = Awaf.Core.Loc.T("缺少 op。");
                return false;
            }
            string op = opElement.GetString()!;
            string? requestRoot = null;
            string? query = null;
            bool includeHidden = false;
            int maxResults = 1000;
            bool full = true;

            if (op == "search")
            {
                if (!root.TryGetProperty("root", out JsonElement rootElement) || rootElement.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(rootElement.GetString()))
                {
                    error = Awaf.Core.Loc.T("search 需要 root 字符串。");
                    return false;
                }
                if (!root.TryGetProperty("query", out JsonElement queryElement) || queryElement.ValueKind != JsonValueKind.String)
                {
                    error = Awaf.Core.Loc.T("search 需要 query 字符串。");
                    return false;
                }
                requestRoot = rootElement.GetString();
                query = queryElement.GetString() ?? "";
                if (root.TryGetProperty("includeHidden", out JsonElement hiddenElement) && hiddenElement.ValueKind != JsonValueKind.Null)
                {
                    if (hiddenElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        error = Awaf.Core.Loc.T("includeHidden 必须是布尔值。");
                        return false;
                    }
                    includeHidden = hiddenElement.GetBoolean();
                }
                if (root.TryGetProperty("maxResults", out JsonElement maxElement) && maxElement.ValueKind != JsonValueKind.Null)
                {
                    if (maxElement.ValueKind != JsonValueKind.Number || !maxElement.TryGetInt32(out maxResults) ||
                        maxResults < 1 || maxResults > 100_000)
                    {
                        error = Awaf.Core.Loc.T("maxResults 必须是 1 到 100000 的整数。");
                        return false;
                    }
                }
            }
            else if (op == "refresh")
            {
                if (root.TryGetProperty("root", out JsonElement rootElement) && rootElement.ValueKind != JsonValueKind.Null)
                {
                    if (rootElement.ValueKind != JsonValueKind.String) { error = Awaf.Core.Loc.T("refresh 的 root 必须是字符串或 null。"); return false; }
                    requestRoot = rootElement.GetString();
                    if (requestRoot is not null && string.IsNullOrWhiteSpace(requestRoot)) requestRoot = null;
                }
                if (root.TryGetProperty("full", out JsonElement fullElement) && fullElement.ValueKind != JsonValueKind.Null)
                {
                    if (fullElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        error = Awaf.Core.Loc.T("full 必须是布尔值。");
                        return false;
                    }
                    full = fullElement.GetBoolean();
                }
            }

            request = new IndexWorkerRequest(id, op, requestRoot, query, includeHidden, maxResults, full);
            return true;
        }
    }

    // ---- Client incoming parser ----------------------------------------------------------------

    public static bool TryParseIncoming(string line, out IndexWorkerIncoming? incoming, out string error)
    {
        incoming = null;
        error = "";
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException ex)
        {
            error = Awaf.Core.Loc.T("无法解析工作进程输出：") + ex.Message;
            return false;
        }
        using (document)
        {
            try
            {
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    error = Awaf.Core.Loc.T("工作进程输出不是 JSON 对象。");
                    return false;
                }
                if (root.TryGetProperty("event", out JsonElement eventElement) && eventElement.ValueKind == JsonValueKind.String)
                {
                    string eventName = eventElement.GetString() ?? "";
                    switch (eventName)
                    {
                        case "progress":
                        {
                            string eventRoot = RequiredString(root, "root");
                            var progress = new IndexBuildProgress(
                                OptionalInt(root, "directoriesScanned"),
                                OptionalInt(root, "entriesFound"),
                                OptionalString(root, "currentFolder") ?? "");
                            incoming = new IndexWorkerIncoming("progress", null, true, null, null, null, null, null, null, null, null, false, eventRoot, progress, null);
                            return true;
                        }
                        case "refresh":
                        {
                            string eventRoot = RequiredString(root, "root");
                            IndexRootState state = ParseRootState(RequiredObject(root, "index"));
                            incoming = new IndexWorkerIncoming("refresh", null, true, null, null, null, null, null, null, state, null, false, eventRoot, null, null);
                            return true;
                        }
                        default:
                            error = Awaf.Core.Loc.T("未知事件：") + eventName;
                            return false;
                    }
                }

                long? id = null;
                if (root.TryGetProperty("id", out JsonElement idElement) && idElement.ValueKind != JsonValueKind.Null)
                {
                    if (idElement.ValueKind != JsonValueKind.Number || !idElement.TryGetInt64(out long parsedId))
                    {
                        error = Awaf.Core.Loc.T("响应 id 无效。");
                        return false;
                    }
                    id = parsedId;
                }
                bool ok = root.TryGetProperty("ok", out JsonElement okElement) && okElement.ValueKind == JsonValueKind.True;
                string? op = OptionalString(root, "op");
                if (!ok)
                {
                    string message = OptionalString(root, "error") ?? Awaf.Core.Loc.T("未知错误。");
                    string? code = OptionalString(root, "code");
                    incoming = new IndexWorkerIncoming("response", id, false, op, message, code, null, null, null, null, null, false, null, null, null);
                    return true;
                }

                switch (op)
                {
                    case "ping":
                    {
                        int? pid = root.TryGetProperty("pid", out JsonElement pidElement) && pidElement.TryGetInt32(out int p) ? p : null;
                        incoming = new IndexWorkerIncoming("response", id, true, op, null, null, null, null, null, null, null, false, null, null, pid);
                        return true;
                    }
                    case "status":
                    {
                        IndexWorkerStatus status = ParseStatus(RequiredObject(root, "status"));
                        incoming = new IndexWorkerIncoming("response", id, true, op, null, null, null, status, null, null, null, false, null, null, status.Pid);
                        return true;
                    }
                    case "search":
                    {
                        SearchOutcome outcome = ParseOutcome(RequiredObject(root, "outcome"));
                        IndexRootState state = ParseRootState(RequiredObject(root, "index"));
                        incoming = new IndexWorkerIncoming("response", id, true, op, null, null, new IndexWorkerSearchResult(outcome, state), null, null, state, null, false, null, null, null);
                        return true;
                    }
                    case "refresh":
                    {
                        bool cancelled = root.TryGetProperty("cancelled", out JsonElement cancelledElement) && cancelledElement.ValueKind == JsonValueKind.True;
                        var states = new List<IndexRootState>();
                        if (root.TryGetProperty("indexes", out JsonElement indexesElement) && indexesElement.ValueKind == JsonValueKind.Array)
                        {
                            foreach (JsonElement item in indexesElement.EnumerateArray())
                                states.Add(ParseRootState(item));
                        }
                        else if (root.TryGetProperty("index", out JsonElement singleElement) && singleElement.ValueKind == JsonValueKind.Object)
                        {
                            states.Add(ParseRootState(singleElement));
                        }
                        IndexRootState? first = states.Count > 0 ? states[0] : null;
                        incoming = new IndexWorkerIncoming("response", id, true, op, null, null, null, null, null, first, states, cancelled, null, null, null);
                        return true;
                    }
                    case "trim":
                    {
                        IndexTrimResult trim = ParseTrim(RequiredObject(root, "trim"));
                        incoming = new IndexWorkerIncoming("response", id, true, op, null, null, null, null, trim, null, null, false, null, null, null);
                        return true;
                    }
                    default:
                    {
                        incoming = new IndexWorkerIncoming("response", id, true, op, null, null, null, null, null, null, null, false, null, null, null);
                        return true;
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
            {
                error = Awaf.Core.Loc.T("工作进程输出格式无效：") + ex.Message;
                return false;
            }
        }
    }

    static string RequiredString(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
            throw new JsonException(Awaf.Core.Loc.T($"缺少字符串字段 {name}。"));
        return value.GetString() ?? "";
    }

    static JsonElement RequiredObject(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Object)
            throw new JsonException(Awaf.Core.Loc.T($"缺少对象字段 {name}。"));
        return value;
    }

    static string? OptionalString(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.String) throw new JsonException(Awaf.Core.Loc.T($"字段 {name} 必须是字符串或 null。"));
        return value.GetString();
    }

    static int OptionalInt(JsonElement obj, string name, int fallback = 0)
    {
        if (!obj.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null) return fallback;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int parsed)) throw new JsonException(Awaf.Core.Loc.T($"字段 {name} 必须是整数。"));
        return parsed;
    }

    static long OptionalLong(JsonElement obj, string name, long fallback = 0)
    {
        if (!obj.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null) return fallback;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out long parsed)) throw new JsonException(Awaf.Core.Loc.T($"字段 {name} 必须是整数。"));
        return parsed;
    }

    static ulong OptionalULong(JsonElement obj, string name, ulong fallback = 0)
    {
        if (!obj.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null) return fallback;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetUInt64(out ulong parsed)) throw new JsonException(Awaf.Core.Loc.T($"字段 {name} 必须是非负整数。"));
        return parsed;
    }

    static double OptionalDouble(JsonElement obj, string name, double fallback = 0)
    {
        if (!obj.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null) return fallback;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double parsed)) throw new JsonException(Awaf.Core.Loc.T($"字段 {name} 必须是数值。"));
        return parsed;
    }

    static bool OptionalBool(JsonElement obj, string name, bool fallback = false)
    {
        if (!obj.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null) return fallback;
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new JsonException(Awaf.Core.Loc.T($"字段 {name} 必须是布尔值。"));
        return value.GetBoolean();
    }

    static IReadOnlyList<string>? OptionalStringList(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.Array) throw new JsonException(Awaf.Core.Loc.T($"字段 {name} 必须是数组或 null。"));
        var list = new List<string>();
        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) throw new JsonException(Awaf.Core.Loc.T($"字段 {name} 只能包含字符串。"));
            list.Add(item.GetString() ?? "");
        }
        return list;
    }

    static IndexRootState ParseRootState(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object) throw new JsonException(Awaf.Core.Loc.T("索引状态必须是对象。"));
        return new IndexRootState(
            Root: RequiredString(obj, "root"),
            State: OptionalString(obj, "state") ?? "missing",
            Fresh: OptionalBool(obj, "fresh"),
            Refreshing: OptionalBool(obj, "refreshing"),
            Loaded: OptionalBool(obj, "loaded"),
            BuiltAtUtcTicks: OptionalLong(obj, "builtAtUtcTicks"),
            EntryCount: OptionalInt(obj, "entryCount"),
            DirectoriesScanned: OptionalInt(obj, "directoriesScanned"),
            Truncated: OptionalBool(obj, "truncated"),
            Persisted: OptionalBool(obj, "persisted"),
            WatcherActive: OptionalBool(obj, "watcherActive"),
            DirtyFolderCount: OptionalInt(obj, "dirtyFolderCount"),
            LastError: OptionalString(obj, "lastError"),
            EngineMode: OptionalString(obj, "engineMode") ?? "scan",
            UsnAvailable: OptionalBool(obj, "usnAvailable"),
            UsnUnavailableReason: OptionalString(obj, "usnUnavailableReason"),
            LastUsn: OptionalLong(obj, "lastUsn"),
            JournalId: OptionalULong(obj, "journalId"),
            LastSyncUtcTicks: OptionalLong(obj, "lastSyncUtcTicks"));
    }

    static IndexWorkerStatus ParseStatus(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object) throw new JsonException(Awaf.Core.Loc.T("status 必须是对象。"));
        var roots = new List<IndexRootState>();
        if (obj.TryGetProperty("roots", out JsonElement rootsElement) && rootsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in rootsElement.EnumerateArray()) roots.Add(ParseRootState(item));
        }
        return new IndexWorkerStatus(
            OptionalInt(obj, "pid"),
            OptionalString(obj, "indexDirectory") ?? "",
            OptionalDouble(obj, "ttlSeconds"),
            OptionalInt(obj, "maxEntries"),
            OptionalInt(obj, "maxDirectories"),
            OptionalInt(obj, "maxDepth"),
            OptionalInt(obj, "maxCachedRoots"),
            OptionalLong(obj, "maxCachedBytes"),
            OptionalInt(obj, "cachedRoots"),
            OptionalLong(obj, "cachedBytes"),
            OptionalLong(obj, "workingSetBytes"),
            roots,
            UsnEnabled: OptionalBool(obj, "usnEnabled"),
            LastUsnSyncUtcTicks: OptionalLong(obj, "lastUsnSyncUtcTicks"));
    }

    static IndexTrimResult ParseTrim(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object) throw new JsonException(Awaf.Core.Loc.T("trim 必须是对象。"));
        return new IndexTrimResult(
            OptionalLong(obj, "beforeWorkingSetBytes"),
            OptionalLong(obj, "afterWorkingSetBytes"),
            OptionalLong(obj, "beforeManagedBytes"),
            OptionalLong(obj, "afterManagedBytes"),
            OptionalInt(obj, "clearedRoots"),
            OptionalInt(obj, "clearedWatchers"));
    }

    static SearchOutcome ParseOutcome(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object) throw new JsonException(Awaf.Core.Loc.T("outcome 必须是对象。"));
        var hits = new List<SearchHit>();
        if (obj.TryGetProperty("hits", out JsonElement hitsElement))
        {
            if (hitsElement.ValueKind != JsonValueKind.Array) throw new JsonException(Awaf.Core.Loc.T("hits 必须是数组。"));
            foreach (JsonElement item in hitsElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) throw new JsonException(Awaf.Core.Loc.T("hit 必须是对象。"));
                int kindValue = OptionalInt(item, "kind");
                if (kindValue < 0 || kindValue > (int)FileKind.Ebook) kindValue = 0;
                var entry = new FileEntry(
                    RequiredString(item, "path"),
                    RequiredString(item, "name"),
                    OptionalString(item, "extension"),
                    OptionalBool(item, "isDirectory"),
                    OptionalBool(item, "isHidden"),
                    OptionalBool(item, "isSystem"),
                    OptionalBool(item, "isReparsePoint"),
                    OptionalLong(item, "size"),
                    new DateTime(OptionalLong(item, "modifiedTicks")),
                    new DateTime(OptionalLong(item, "createdTicks")),
                    (FileKind)kindValue,
                    OptionalString(item, "linkTarget"));
                hits.Add(new SearchHit(entry, OptionalString(item, "relativeFolder") ?? "", OptionalInt(item, "score")));
            }
        }
        return new SearchOutcome(
            Root: RequiredString(obj, "root"),
            Query: OptionalString(obj, "query") ?? "",
            Hits: hits,
            DirectoriesScanned: OptionalInt(obj, "directoriesScanned"),
            Truncated: OptionalBool(obj, "truncated"),
            Elapsed: TimeSpan.FromMilliseconds(OptionalDouble(obj, "elapsedMs")),
            Error: OptionalString(obj, "error"),
            FromIndex: OptionalBool(obj, "fromIndex"),
            FilterSummary: OptionalString(obj, "filterSummary"),
            FilterLabels: OptionalStringList(obj, "filterLabels"),
            Warnings: OptionalStringList(obj, "warnings"));
    }
}
