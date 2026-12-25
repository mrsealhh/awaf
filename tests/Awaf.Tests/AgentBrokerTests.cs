using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Awaf.Core;

namespace Awaf.Tests;

public class AgentBrokerTests
{
    static string J(string value) => JsonSerializer.Serialize(value);

    static string Request(string method, string idJson, string? paramsJson = null) =>
        paramsJson is null
            ? $"{{\"jsonrpc\":\"2.0\",\"id\":{idJson},\"method\":{J(method)}}}"
            : $"{{\"jsonrpc\":\"2.0\",\"id\":{idJson},\"method\":{J(method)},\"params\":{paramsJson}}}";

    static string ToolCall(string name, string argsJson, string idJson = "1") =>
        Request("tools/call", idJson, $"{{\"name\":{J(name)},\"arguments\":{argsJson}}}");

    static string Initialize(string idJson, string? clientName, string? clientVersion)
    {
        string client = clientName is null
            ? ""
            : $",\"clientInfo\":{{\"name\":{J(clientName)},\"version\":{J(clientVersion ?? "")}}}";
        return Request("initialize", idJson, $"{{\"protocolVersion\":\"2025-06-18\"{client}}}");
    }

    static string UniquePipe(string label) => "Awaf.AgentBroker.v1.test-" + label + "-" + Guid.NewGuid().ToString("N");

    static List<JsonElement> ParseLines(string output)
    {
        var messages = new List<JsonElement>();
        foreach (string raw in output.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            using var doc = JsonDocument.Parse(line);
            messages.Add(doc.RootElement.Clone());
        }
        return messages;
    }

    static (bool Handled, int ExitCode, string Output, string Errors) RunProxyWithOptions(AgentBrokerOptions options, params string[] lines)
    {
        var input = new StringReader(string.Join("\n", lines) + "\n");
        var output = new StringWriter();
        var error = new StringWriter();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        bool handled = AgentBrokerClient.TryRunProxy(input, output, error, options, cts.Token, out int exit);
        return (handled, exit, output.ToString(), error.ToString());
    }

    static async Task WaitForPipeReadyAsync(string pipeName, int timeoutMs = 6000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            try
            {
                using var probe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                using var cts = new CancellationTokenSource(150);
                await probe.ConnectAsync(cts.Token);
                return;
            }
            catch
            {
                await Task.Delay(25);
            }
        }
        Assert.Fail($"Broker pipe '{pipeName}' did not become ready within {timeoutMs} ms.");
    }

    static async Task<bool> CompletesWithinAsync(Task task, int timeoutMs)
    {
        try
        {
            await task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs));
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    static async Task EnsureCompletedAsync(Task task)
    {
        try { await task.WaitAsync(TimeSpan.FromSeconds(6)); }
        catch { }
    }

    static AgentBrokerOptions ProxyOptions(string pipeName, TimeSpan? drainTimeout = null) => new()
    {
        PipeName = pipeName,
        ConnectTimeoutMs = 400,
        SpawnConnectTimeout = TimeSpan.FromMilliseconds(200),
        SpawnRetryDelayMs = 25,
        PendingDrainTimeout = drainTimeout ?? TimeSpan.FromSeconds(5),
        BrokerProcessLauncher = (_, _) => null,
    };

    [Fact]
    public async Task Broker_ProxyConcurrentClients_WritesAuditLedger_AndExitsAfterIdle()
    {
        using var ws = new TempWorkspace("broker-multi");
        ws.Write("docs/notes.txt", "needle inside file");
        string ledger = ws.PathOf("ledger/ledger.jsonl");
        string pipeName = UniquePipe("multi");
        TimeSpan idle = TimeSpan.FromSeconds(2);
        var mcpOptions = new McpServerOptions
        {
            AllowWrite = false,
            AllowedRoots = [ws.Root],
            AuditEnabled = true,
            LedgerPath = ledger,
            ParentProcessNameResolver = _ => "broker-test-parent",
        };
        var brokerOptions = new AgentBrokerOptions
        {
            PipeName = pipeName,
            IdleTimeout = idle,
            McpOptions = mcpOptions,
        };

        Task<int> brokerTask = AgentBrokerServer.RunAsync(brokerOptions, idle, CancellationToken.None);
        try
        {
            await WaitForPipeReadyAsync(pipeName);

            var results = await Task.WhenAll(
                Task.Run(() => RunProxyWithOptions(
                    ProxyOptions(pipeName),
                    Initialize("\"a:init\"", "client-a", "1.0.0"),
                    "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}",
                    Request("ping", "\"a:ping\""),
                    Request("tools/list", "\"a:list\""),
                    ToolCall("awaf_list_directory", $"{{\"path\":{J(ws.Root)}}}", "\"a:call\""))),
                Task.Run(() => RunProxyWithOptions(
                    ProxyOptions(pipeName),
                    Initialize("\"b:init\"", "client-b", "2.0.0"),
                    "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}",
                    Request("ping", "\"b:ping\""),
                    Request("tools/list", "\"b:list\""),
                    ToolCall("awaf_list_directory", $"{{\"path\":{J(ws.Root)}}}", "\"b:call\""))));

            foreach (var result in results)
            {
                Assert.True(result.Handled, "Proxy should have connected to the broker.");
                Assert.Equal(0, result.ExitCode);
                Assert.Equal("", result.Errors.Trim());
            }

            List<JsonElement> a = ParseLines(results[0].Output);
            List<JsonElement> b = ParseLines(results[1].Output);
            Assert.Equal(4, a.Count);
            Assert.Equal(4, b.Count);
            List<string> aIds = a.Select(m => m.GetProperty("id").ToString()).ToList();
            List<string> bIds = b.Select(m => m.GetProperty("id").ToString()).ToList();
            Assert.Equal(["a:init", "a:ping", "a:list", "a:call"], aIds);
            Assert.Equal(["b:init", "b:ping", "b:list", "b:call"], bIds);
            foreach (JsonElement message in a.Concat(b))
                Assert.True(!message.TryGetProperty("error", out JsonElement rpcError), $"Unexpected RPC error: {rpcError}");

            JsonElement tools = a[2].GetProperty("result").GetProperty("tools");
            Assert.True(tools.GetArrayLength() >= 14, $"Expected at least 14 tools, got {tools.GetArrayLength()}.");
            Assert.False(a[3].GetProperty("result").GetProperty("isError").GetBoolean());

            List<JsonElement> records = await ReadLedgerAsync(ledger, 2);
            Assert.Equal(2, records.Count);
            Assert.Contains(records, r => r.GetProperty("client").GetString() == "client-a");
            Assert.Contains(records, r => r.GetProperty("client").GetString() == "client-b");
            Assert.NotEqual(records[0].GetProperty("sessionId").GetString(), records[1].GetProperty("sessionId").GetString());

            // No active connections: broker should exit on its own after the idle timeout.
            Assert.True(await CompletesWithinAsync(brokerTask, 8000), "Broker did not exit after idle timeout.");
            Assert.Equal(0, await brokerTask);
        }
        finally
        {
            if (!brokerTask.IsCompleted)
                await EnsureCompletedAsync(brokerTask);
        }
    }

    [Fact]
    public async Task Broker_SecondInstanceOnSamePipe_ExitsCleanly_AndFirstStillServes()
    {
        string pipeName = UniquePipe("singleton");
        TimeSpan idle = TimeSpan.FromSeconds(2);
        var firstOptions = new AgentBrokerOptions { PipeName = pipeName, IdleTimeout = idle };
        var secondOptions = new AgentBrokerOptions { PipeName = pipeName, IdleTimeout = idle };
        Task<int> firstTask = AgentBrokerServer.RunAsync(firstOptions, idle, CancellationToken.None);
        try
        {
            await WaitForPipeReadyAsync(pipeName);
            Task<int> secondTask = AgentBrokerServer.RunAsync(secondOptions, idle, CancellationToken.None);
            Assert.True(await CompletesWithinAsync(secondTask, 4000), "Second broker should exit immediately.");
            Assert.Equal(0, await secondTask);

            var result = RunProxyWithOptions(ProxyOptions(pipeName), Request("ping", "1"));
            Assert.True(result.Handled);
            Assert.Equal(0, result.ExitCode);
            List<JsonElement> messages = ParseLines(result.Output);
            Assert.Single(messages);
            Assert.Equal("1", messages[0].GetProperty("id").ToString());

            Assert.True(await CompletesWithinAsync(firstTask, 8000), "First broker did not exit after idle timeout.");
            Assert.Equal(0, await firstTask);
        }
        finally
        {
            if (!firstTask.IsCompleted)
                await EnsureCompletedAsync(firstTask);
        }
    }

    [Fact]
    public async Task Proxy_WhenBrokerUnavailable_FallsBackWithoutConsumingStdinOrSpawning()
    {
        string pipeName = UniquePipe("absent");
        int launcherCalls = 0;
        IReadOnlyList<string>? seenArgs = null;
        var options = new AgentBrokerOptions
        {
            PipeName = pipeName,
            ConnectTimeoutMs = 100,
            SpawnConnectTimeout = TimeSpan.FromMilliseconds(300),
            SpawnRetryDelayMs = 25,
            PendingDrainTimeout = TimeSpan.FromSeconds(3),
            SpawnArguments = ["--no-audit", "--idle-seconds", "2"],
            BrokerProcessLauncher = (_, args) =>
            {
                Interlocked.Increment(ref launcherCalls);
                seenArgs = args;
                return null;
            },
        };

        string inputText = string.Join("\n",
            Initialize("1", "fallback-client", "1.0.0"),
            "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}",
            Request("ping", "2"),
            Request("tools/list", "3")) + "\n";
        var input = new StringReader(inputText);
        var output = new StringWriter();
        var error = new StringWriter();
        bool handled = AgentBrokerClient.TryRunProxy(input, output, error, options, CancellationToken.None, out int exit);
        Assert.False(handled);
        Assert.Equal(0, exit);
        Assert.Equal(1, launcherCalls);
        Assert.NotNull(seenArgs);
        Assert.Equal("--agent-broker", seenArgs![0]);
        Assert.Contains("--no-audit", seenArgs);
        Assert.Contains("--idle-seconds", seenArgs);
        Assert.Equal("", output.ToString());
        Assert.Equal('{', (char)input.Read());

        // Direct in-process fallback still produces the same JSON-RPC responses.
        var directOptions = new McpServerOptions { ParentProcessNameResolver = _ => "compat-direct" };
        var directInput = new StringReader(inputText);
        var directOutput = new StringWriter();
        var directError = new StringWriter();
        Assert.Equal(0, LocalMcpServer.Run(directInput, directOutput, directError, directOptions));
        List<JsonElement> messages = ParseLines(directOutput.ToString());
        Assert.Equal(3, messages.Count);
        Assert.Equal("2", messages[1].GetProperty("id").ToString());
        Assert.True(messages[2].GetProperty("result").GetProperty("tools").GetArrayLength() >= 14);
    }

    [Fact]
    public async Task Proxy_MalformedNotificationsAndOverlongLines_DrainCorrectly()
    {
        string pipeName = UniquePipe("framing");
        var brokerOptions = new AgentBrokerOptions { PipeName = pipeName, IdleTimeout = TimeSpan.FromSeconds(2) };
        Task<int> brokerTask = AgentBrokerServer.RunAsync(brokerOptions, TimeSpan.FromSeconds(2), CancellationToken.None);
        try
        {
            await WaitForPipeReadyAsync(pipeName);

            var drain = TimeSpan.FromSeconds(4);
            var sw = Stopwatch.StartNew();
            var result = RunProxyWithOptions(ProxyOptions(pipeName, drain),
                "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/progress\"}",
                "{\"jsonrpc\":\"2.0\",\"id\":\"n1\",\"method\":\"notifications/progress\"}",
                "{\"jsonrpc\":\"2.0\",\"method\":\"tools/list\"}",
                "{not-json",
                "{\"method\":\"ping\"}",
                Request("ping", "5"),
                Request("notifications/initialized", "6"),
                Request("ping", "7"));
            sw.Stop();

            Assert.True(result.Handled);
            Assert.Equal(0, result.ExitCode);
            Assert.Equal("", result.Errors.Trim());
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"Proxy took too long to drain: {sw.Elapsed}");

            List<JsonElement> messages = ParseLines(result.Output);
            Assert.Equal(5, messages.Count);
            Assert.Equal(-32700, messages[0].GetProperty("error").GetProperty("code").GetInt32());
            Assert.Equal(JsonValueKind.Null, messages[0].GetProperty("id").ValueKind);
            Assert.Equal(-32600, messages[1].GetProperty("error").GetProperty("code").GetInt32());
            Assert.Equal("5", messages[2].GetProperty("id").ToString());
            Assert.Equal("6", messages[3].GetProperty("id").ToString());
            Assert.Equal(JsonValueKind.Object, messages[3].GetProperty("result").ValueKind);
            Assert.Equal("7", messages[4].GetProperty("id").ToString());

            // A line above LocalMcpServer.MaxLineChars must be bounded/drained and rejected with -32700.
            string hugeLine = "{\"jsonrpc\":\"2.0\",\"id\":\"big\",\"method\":\"ping\",\"params\":{\"pad\":\"" +
                              new string('a', LocalMcpServer.MaxLineChars + 64) + "\"}}";
            var hugeResult = RunProxyWithOptions(ProxyOptions(pipeName, drain), hugeLine, Request("ping", "\"after\""));
            Assert.True(hugeResult.Handled);
            Assert.Equal(0, hugeResult.ExitCode);
            List<JsonElement> hugeMessages = ParseLines(hugeResult.Output);
            Assert.Equal(2, hugeMessages.Count);
            Assert.Equal(-32700, hugeMessages[0].GetProperty("error").GetProperty("code").GetInt32());
            Assert.True(hugeMessages[1].GetProperty("id").ToString() == "after", "Output: " + hugeResult.Output);

            Assert.True(await CompletesWithinAsync(brokerTask, 8000), "Broker did not exit after idle timeout.");
            Assert.Equal(0, await brokerTask);
        }
        finally
        {
            if (!brokerTask.IsCompleted)
                await EnsureCompletedAsync(brokerTask);
        }
    }

    static async Task<List<JsonElement>> ReadLedgerAsync(string path, int expectedCount)
    {
        var sw = Stopwatch.StartNew();
        string content = "";
        while (sw.ElapsedMilliseconds < 10000)
        {
            try
            {
                if (File.Exists(path))
                {
                    using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var sr = new StreamReader(fs, new UTF8Encoding(false));
                    content = await sr.ReadToEndAsync();
                    List<JsonElement> parsed = ParseLines(content);
                    if (parsed.Count >= expectedCount) return parsed;
                }
            }
            catch (IOException)
            {
            }
            catch (JsonException)
            {
            }
            await Task.Delay(25);
        }
        Assert.Fail($"Ledger '{path}' did not reach {expectedCount} records. Content: {content}");
        return [];
    }

    [Fact]
    public async Task HugeLine_ResponseCountsAsPending_AndDoesNotLeakPending()
    {
        // Directly verify response expectation logic mirrors LocalMcpServer for framing edge cases.
        Assert.True(AgentBrokerClient.ExpectsResponse("{not-json"));
        Assert.True(AgentBrokerClient.ExpectsResponse("{\"method\":\"ping\"}"));
        Assert.False(AgentBrokerClient.ExpectsResponse("{\"jsonrpc\":\"2.0\",\"method\":\"ping\"}"));
        Assert.True(AgentBrokerClient.ExpectsResponse("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"notifications/initialized\"}"));
        Assert.False(AgentBrokerClient.ExpectsResponse("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}"));
        Assert.False(AgentBrokerClient.ExpectsResponse("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/progress\"}"));
        Assert.False(AgentBrokerClient.ExpectsResponse("{\"jsonrpc\":\"2.0\",\"method\":\"tools/list\"}"));
        Assert.True(AgentBrokerClient.ExpectsResponse("{\"jsonrpc\":\"2.0\",\"id\":null,\"method\":\"ping\"}"));
        Assert.True(AgentBrokerClient.ExpectsResponse("{\"jsonrpc\":\"2.0\",\"id\":{},\"method\":\"ping\"}"));

        // A well-formed ping followed by malformed input drains both responses promptly.
        string pipeName = UniquePipe("counts");
        Task<int> brokerTask = AgentBrokerServer.RunAsync(
            new AgentBrokerOptions { PipeName = pipeName, IdleTimeout = TimeSpan.FromSeconds(2) },
            TimeSpan.FromSeconds(2), CancellationToken.None);
        try
        {
            await WaitForPipeReadyAsync(pipeName);
            var result = RunProxyWithOptions(ProxyOptions(pipeName, TimeSpan.FromSeconds(3)),
                Request("ping", "1"), "{broken", Request("ping", "2"));
            Assert.True(result.Handled);
            List<JsonElement> messages = ParseLines(result.Output);
            Assert.Equal(3, messages.Count);
            Assert.Equal("1", messages[0].GetProperty("id").ToString());
            Assert.Equal(-32700, messages[1].GetProperty("error").GetProperty("code").GetInt32());
            Assert.Equal("2", messages[2].GetProperty("id").ToString());
            Assert.True(await CompletesWithinAsync(brokerTask, 8000), "Broker did not exit after idle timeout.");
            Assert.Equal(0, await brokerTask);
        }
        finally
        {
            if (!brokerTask.IsCompleted)
                await EnsureCompletedAsync(brokerTask);
        }
    }

    [Fact]
    public async Task Broker_OptionsFactory_ReloadsPerConnectionPolicy()
    {
        using var ws = new TempWorkspace("broker-factory");
        string pipeName = UniquePipe("factory");
        TimeSpan idle = TimeSpan.FromSeconds(2);
        string targetDir = ws.PathOf("created");
        bool allowWrite = false;
        var baseOptions = new McpServerOptions
        {
            AllowWrite = false,
            AllowedRoots = [ws.Root],
            AuditEnabled = false,
            ParentProcessNameResolver = _ => "factory-parent",
        };
        var brokerOptions = new AgentBrokerOptions
        {
            PipeName = pipeName,
            IdleTimeout = idle,
            McpOptions = baseOptions,
            McpOptionsFactory = () => new McpServerOptions
            {
                AllowWrite = allowWrite,
                AllowedRoots = [ws.Root],
                AuditEnabled = false,
                ParentProcessNameResolver = _ => "factory-parent",
            },
        };

        Task<int> brokerTask = AgentBrokerServer.RunAsync(brokerOptions, idle, CancellationToken.None);
        try
        {
            await WaitForPipeReadyAsync(pipeName);
            string args = $"{{\"path\":{J(targetDir)}}}";
            var denied = RunProxyWithOptions(
                ProxyOptions(pipeName),
                Initialize("\"1:init\"", "client-1", "1.0.0"),
                ToolCall("awaf_create_folder", args, "\"1:call\""));
            Assert.True(denied.Handled);
            Assert.False(Directory.Exists(targetDir));
            List<JsonElement> deniedMessages = ParseLines(denied.Output);
            Assert.True(deniedMessages[1].GetProperty("result").GetProperty("isError").GetBoolean());

            allowWrite = true;
            var allowed = RunProxyWithOptions(
                ProxyOptions(pipeName),
                Initialize("\"2:init\"", "client-2", "1.0.0"),
                ToolCall("awaf_create_folder", args, "\"2:call\""));
            Assert.True(allowed.Handled);
            Assert.True(Directory.Exists(targetDir));
            List<JsonElement> allowedMessages = ParseLines(allowed.Output);
            Assert.False(allowedMessages[1].GetProperty("result").GetProperty("isError").GetBoolean());

            Assert.True(await CompletesWithinAsync(brokerTask, 8000), "Broker did not exit after idle timeout.");
            Assert.Equal(0, await brokerTask);
        }
        finally
        {
            if (!brokerTask.IsCompleted)
                await EnsureCompletedAsync(brokerTask);
        }
    }

    [Fact]
    public async Task Broker_OptionsFactory_ReloadsPerClientPolicyForNewConnections()
    {
        using var ws = new TempWorkspace("broker-client-factory");
        string pipeName = UniquePipe("client-factory");
        TimeSpan idle = TimeSpan.FromSeconds(4);
        string root = ws.Dir("work");
        string codexTarget = Path.Combine(root, "codex.txt");
        string claudeTarget = Path.Combine(root, "claude.txt");
        bool allowCodex = false;
        var baseOptions = new McpServerOptions
        {
            AllowWrite = false,
            AllowedRoots = [root],
            AuditEnabled = false,
            ParentProcessNameResolver = _ => "factory-parent",
        };
        var brokerOptions = new AgentBrokerOptions
        {
            PipeName = pipeName,
            IdleTimeout = idle,
            McpOptions = baseOptions,
            McpOptionsFactory = () => new McpServerOptions
            {
                AllowWrite = false,
                AllowedRoots = [root],
                AuditEnabled = false,
                ParentProcessNameResolver = _ => "factory-parent",
                ClientPolicies =
                [
                    new McpClientPolicy { ClientPattern = "claude-code", AllowWrite = false },
                    new McpClientPolicy { ClientPattern = "Codex", AllowWrite = allowCodex, AllowedRoots = [root] },
                ],
            },
        };

        Task<int> brokerTask = AgentBrokerServer.RunAsync(brokerOptions, idle, CancellationToken.None);
        try
        {
            await WaitForPipeReadyAsync(pipeName);

            var denied = RunProxyWithOptions(
                ProxyOptions(pipeName),
                Initialize("\"1:init\"", "Codex", "1.0.0"),
                ToolCall("awaf_create_file", $"{{\"path\":{J(codexTarget)},\"content\":\"x\"}}", "\"1:call\""));
            Assert.True(denied.Handled);
            Assert.False(File.Exists(codexTarget));
            List<JsonElement> deniedMessages = ParseLines(denied.Output);
            Assert.True(deniedMessages[1].GetProperty("result").GetProperty("isError").GetBoolean());

            allowCodex = true;
            var allowed = RunProxyWithOptions(
                ProxyOptions(pipeName),
                Initialize("\"2:init\"", "Codex", "1.0.0"),
                ToolCall("awaf_create_file", $"{{\"path\":{J(codexTarget)},\"content\":\"x\"}}", "\"2:call\""));
            Assert.True(allowed.Handled);
            Assert.True(File.Exists(codexTarget));
            List<JsonElement> allowedMessages = ParseLines(allowed.Output);
            Assert.False(allowedMessages[1].GetProperty("result").GetProperty("isError").GetBoolean());

            var claudeDenied = RunProxyWithOptions(
                ProxyOptions(pipeName),
                Initialize("\"3:init\"", "claude-code", "1.0.0"),
                ToolCall("awaf_create_file", $"{{\"path\":{J(claudeTarget)},\"content\":\"x\"}}", "\"3:call\""));
            Assert.True(claudeDenied.Handled);
            Assert.False(File.Exists(claudeTarget));
            List<JsonElement> claudeMessages = ParseLines(claudeDenied.Output);
            Assert.True(claudeMessages[1].GetProperty("result").GetProperty("isError").GetBoolean());

            Assert.True(await CompletesWithinAsync(brokerTask, 12000), "Broker did not exit after idle timeout.");
            Assert.Equal(0, await brokerTask);
        }
        finally
        {
            if (!brokerTask.IsCompleted)
                await EnsureCompletedAsync(brokerTask);
        }
    }

    [Fact]
    public void PipeNaming_IdleTimeout_AndDisableFlags_RespectOverridesAndEnvironment()
    {
        string defaultPipe = AgentBroker.DefaultPipeName();
        Assert.StartsWith(AgentBroker.PipeNamePrefix, defaultPipe);
        Assert.Equal(defaultPipe, AgentBroker.DefaultPipeName());
        Assert.DoesNotContain(" ", defaultPipe);

        string? oldPipe = Environment.GetEnvironmentVariable(AgentBroker.PipeEnvVar);
        string? oldIdle = Environment.GetEnvironmentVariable(AgentBroker.IdleSecondsEnvVar);
        string? oldDisable = Environment.GetEnvironmentVariable(AgentBroker.DisableBrokerEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(AgentBroker.PipeEnvVar, null);
            Assert.Equal(defaultPipe, AgentBroker.ResolvePipeName());
            Assert.Equal("custom-explicit", AgentBroker.ResolvePipeName("custom-explicit"));

            Environment.SetEnvironmentVariable(AgentBroker.PipeEnvVar, "env-pipe-name");
            Assert.Equal("env-pipe-name", AgentBroker.ResolvePipeName());
            Assert.Equal("explicit-wins", AgentBroker.ResolvePipeName("explicit-wins"));

            Environment.SetEnvironmentVariable(AgentBroker.IdleSecondsEnvVar, null);
            Assert.Equal(AgentBroker.DefaultIdleTimeout, AgentBroker.ResolveIdleTimeout());
            Assert.Equal(TimeSpan.FromSeconds(2.5), AgentBroker.ResolveIdleTimeout(2.5));

            Environment.SetEnvironmentVariable(AgentBroker.IdleSecondsEnvVar, "7");
            Assert.Equal(TimeSpan.FromSeconds(7), AgentBroker.ResolveIdleTimeout());
            Assert.Equal(TimeSpan.FromSeconds(3), AgentBroker.ResolveIdleTimeout(3));
            Environment.SetEnvironmentVariable(AgentBroker.IdleSecondsEnvVar, "not-a-number");
            Assert.Equal(AgentBroker.DefaultIdleTimeout, AgentBroker.ResolveIdleTimeout());

            Assert.Equal(0d, AgentBroker.ParseIdleSecondsArgument(["--mcp", "--idle-seconds", "0"]));
            Assert.Equal(12d, AgentBroker.ParseIdleSecondsArgument(["--mcp", "--idle-seconds", "12"]));
            Assert.Null(AgentBroker.ParseIdleSecondsArgument(["--mcp", "--idle-seconds", "-1"]));
            Assert.Null(AgentBroker.ParseIdleSecondsArgument(["--mcp"]));
            Assert.False(AgentBroker.TryParseSeconds("-2", out _));
            Assert.False(AgentBroker.TryParseSeconds("NaN", out _));
            Assert.False(AgentBroker.TryParseSeconds("", out _));
            Assert.True(AgentBroker.TryParseSeconds("0.25", out double parsed));
            Assert.Equal(0.25, parsed);

            Environment.SetEnvironmentVariable(AgentBroker.DisableBrokerEnvVar, null);
            Assert.False(AgentBroker.IsBrokerDisabledByEnvironment());
            Environment.SetEnvironmentVariable(AgentBroker.DisableBrokerEnvVar, "0");
            Assert.False(AgentBroker.IsBrokerDisabledByEnvironment());
            Environment.SetEnvironmentVariable(AgentBroker.DisableBrokerEnvVar, "1");
            Assert.True(AgentBroker.IsBrokerDisabledByEnvironment());
            Environment.SetEnvironmentVariable(AgentBroker.DisableBrokerEnvVar, "true");
            Assert.True(AgentBroker.IsBrokerDisabledByEnvironment());
        }
        finally
        {
            Environment.SetEnvironmentVariable(AgentBroker.PipeEnvVar, oldPipe);
            Environment.SetEnvironmentVariable(AgentBroker.IdleSecondsEnvVar, oldIdle);
            Environment.SetEnvironmentVariable(AgentBroker.DisableBrokerEnvVar, oldDisable);
        }
    }

    [Fact]
    public void BrokerHealth_LockFileStates_NeverSpawnsOrConnects()
    {
        using var ws = new TempWorkspace("broker-health");
        string pipeName = UniquePipe("health");
        string lockPath = ws.PathOf("broker.lock");
        Assert.Contains("awaf-agent-broker-", AgentBroker.LockFilePath(pipeName));
        Assert.EndsWith(".lock", AgentBroker.LockFilePath(pipeName));

        string? oldDisable = Environment.GetEnvironmentVariable(AgentBroker.DisableBrokerEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(AgentBroker.DisableBrokerEnvVar, null);

            var absent = AgentBroker.GetHealth(pipeName, lockPath);
            Assert.Equal(AgentBrokerHealthState.NotRunning, absent.State);
            Assert.False(absent.Running);
            Assert.False(absent.DisabledByEnvironment);
            Assert.Equal(pipeName, absent.PipeName);
            Assert.Equal(Path.GetFullPath(lockPath), absent.LockFilePath);
            Assert.Null(absent.LockFileModifiedAt);
            Assert.Equal("not-running", absent.StatusKey);
            Assert.Equal("未运行", absent.StatusText);

            long mtimeBefore = DateTimeOffset.UtcNow.AddSeconds(-5).ToUnixTimeSeconds();
            using (var handle = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.None))
            {
                var running = AgentBroker.GetHealth(pipeName, lockPath);
                Assert.Equal(AgentBrokerHealthState.Running, running.State);
                Assert.True(running.Running);
                Assert.False(running.DisabledByEnvironment);
                Assert.NotNull(running.LockFileModifiedAt);
                Assert.NotNull(running.LockFileAge);
                Assert.Equal("running", running.StatusKey);
                Assert.Equal("运行中", running.StatusText);
                Assert.Contains("正在运行", running.Message);
            }

            var stale = AgentBroker.GetHealth(pipeName, lockPath);
            Assert.Equal(AgentBrokerHealthState.NotRunning, stale.State);
            Assert.False(stale.Running);
            Assert.NotNull(stale.LockFileModifiedAt);
            Assert.NotNull(stale.LockFileAge);
            Assert.Contains("残留", stale.Message);
            Assert.True(stale.LockFileModifiedAt!.Value.ToUnixTimeSeconds() >= mtimeBefore - 1);

            Environment.SetEnvironmentVariable(AgentBroker.DisableBrokerEnvVar, "1");
            var disabled = AgentBroker.GetHealth(pipeName, lockPath);
            Assert.Equal(AgentBrokerHealthState.Disabled, disabled.State);
            Assert.False(disabled.Running);
            Assert.True(disabled.DisabledByEnvironment);
            Assert.Equal("disabled", disabled.StatusKey);
            Assert.Equal("已禁用", disabled.StatusText);

            // Never throws, even with invalid override input.
            var weird = AgentBroker.GetHealth(pipeName, "\0bad\0path");
            Assert.True(Enum.IsDefined(weird.State));
        }
        finally
        {
            Environment.SetEnvironmentVariable(AgentBroker.DisableBrokerEnvVar, oldDisable);
        }
    }
}
