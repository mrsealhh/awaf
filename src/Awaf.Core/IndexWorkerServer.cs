using System.Text;

namespace Awaf.Core;

/// <summary>
/// stdio server for the isolated filename-index worker. Reads one JSON request per line and writes one JSON
/// response/event per line using UTF-8 without BOM. Single request loop; index refreshes run on the engine's single
/// low-priority background thread, while output writes are serialized by a lock. No ports, sockets or UI.
/// </summary>
public static class IndexWorkerServer
{
    public static int Run(TextReader input, TextWriter output, TextWriter? error = null, CancellationToken ct = default)
    {
        using var engine = new IndexWorkerEngine();
        return Run(input, output, error, engine, ct);
    }

    public static int Run(TextReader input, TextWriter output, TextWriter? error, IndexWorkerEngine engine, CancellationToken ct = default) =>
        RunCore(input, output, error, engine, allowShutdown: true, ct);

    /// <summary>Named-pipe service connection: serves requests against a persistent engine without shutdown op.</summary>
    public static int RunServiceConnection(TextReader input, TextWriter output, TextWriter? error, IndexWorkerEngine engine, CancellationToken ct) =>
        RunCore(input, output, error, engine, allowShutdown: false, ct);

    static int RunCore(TextReader input, TextWriter output, TextWriter? error, IndexWorkerEngine engine, bool allowShutdown, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(engine);
        object outputGate = new();
        int stopped = 0;

        void WriteLine(string json)
        {
            lock (outputGate)
            {
                output.Write(json);
                output.Write('\n');
                output.Flush();
            }
        }

        void OnProgress(string root, IndexBuildProgress progress)
        {
            if (Volatile.Read(ref stopped) != 0) return;
            try { WriteLine(IndexWorkerProtocol.SerializeProgressEvent(root, progress)); } catch { }
        }

        void OnRefresh(string root, IndexRootState state)
        {
            if (Volatile.Read(ref stopped) != 0) return;
            try { WriteLine(IndexWorkerProtocol.SerializeRefreshEvent(root, state)); } catch { }
        }

        engine.ProgressReported += OnProgress;
        engine.RefreshCompleted += OnRefresh;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                string? line = ReadBoundedLine(input, IndexWorkerProtocol.MaxLineChars, out bool tooLong, ct);
                if (line is null) break;
                if (tooLong)
                {
                    WriteLine(IndexWorkerProtocol.SerializeError(null, "line_too_long", Awaf.Core.Loc.T("请求行超过最大长度限制（4 MB）。")));
                    continue;
                }
                if (string.IsNullOrWhiteSpace(line)) continue;

                if (!IndexWorkerProtocol.TryParseRequest(line, out long? id, out IndexWorkerRequest? request, out string parseError) ||
                    request is null)
                {
                    WriteLine(IndexWorkerProtocol.SerializeError(id, "bad_request", parseError));
                    continue;
                }

                try
                {
                    switch (request.Op)
                    {
                        case "ping":
                            WriteLine(IndexWorkerProtocol.SerializePingResponse(id, IndexWorkerOptions.ProtocolVersion, Environment.ProcessId));
                            break;
                        case "status":
                            WriteLine(IndexWorkerProtocol.SerializeStatusResponse(id, engine.GetStatus()));
                            break;
                        case "search":
                        {
                            IndexWorkerSearchResult result = engine.SearchAsync(
                                request.Root!,
                                request.Query ?? "",
                                request.IncludeHidden,
                                request.MaxResults,
                                progress: null,
                                ct).GetAwaiter().GetResult();
                            WriteLine(IndexWorkerProtocol.SerializeSearchResponse(id, result));
                            break;
                        }
                        case "refresh":
                        {
                            var states = new List<IndexRootState>();
                            if (!string.IsNullOrWhiteSpace(request.Root))
                            {
                                IndexWorkerRefreshResult result = engine.RefreshAsync(request.Root!, request.Full, null, ct).GetAwaiter().GetResult();
                                states.Add(result.Index);
                                WriteLine(IndexWorkerProtocol.SerializeRefreshResponse(id, states, result.Cancelled));
                            }
                            else
                            {
                                foreach (IndexRootState rootState in engine.GetRootStates())
                                {
                                    IndexWorkerRefreshResult result = engine.RefreshAsync(rootState.Root, request.Full, null, ct).GetAwaiter().GetResult();
                                    states.Add(result.Index);
                                }
                                WriteLine(IndexWorkerProtocol.SerializeRefreshResponse(id, states, cancelled: false));
                            }
                            break;
                        }
                        case "trim":
                        {
                            IndexTrimResult result = engine.TrimMemoryAsync(true, ct).GetAwaiter().GetResult();
                            WriteLine(IndexWorkerProtocol.SerializeTrimResponse(id, result));
                            break;
                        }
                        case "shutdown" when allowShutdown:
                        {
                            Volatile.Write(ref stopped, 1);
                            WriteLine(IndexWorkerProtocol.SerializeShutdownResponse(id));
                            return 0;
                        }
                        case "shutdown":
                        {
                            WriteLine(IndexWorkerProtocol.SerializeError(id, "shutdown_disabled", Awaf.Core.Loc.T("服务模式不支持关闭引擎。"), request.Op));
                            break;
                        }
                        default:
                            WriteLine(IndexWorkerProtocol.SerializeError(id, "unknown_op", Awaf.Core.Loc.T($"未知操作：{request.Op}"), request.Op));
                            break;
                    }
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) return 0;
                    WriteLine(IndexWorkerProtocol.SerializeError(id, "cancelled", Awaf.Core.Loc.T("操作已取消。"), request.Op));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    if (error is not null)
                    {
                        try { error.WriteLine("awaf-index-worker: " + ex.GetType().Name + ": " + ex.Message); }
                        catch { }
                    }
                    WriteLine(IndexWorkerProtocol.SerializeError(id, "internal_error", ex.Message, request.Op));
                }
            }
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
        finally
        {
            Volatile.Write(ref stopped, 1);
            engine.ProgressReported -= OnProgress;
            engine.RefreshCompleted -= OnRefresh;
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
}
