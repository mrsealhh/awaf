using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Awaf.Core;

/// <summary>
/// Options for the per-user resident Agent Broker and its MCP stdio proxy.
/// The broker itself only needs <see cref="McpOptions"/>, <see cref="PipeName"/> and <see cref="IdleTimeout"/>;
/// the remaining settings control how a <c>--mcp</c> front session launches/connects to the broker.
/// </summary>
public sealed class AgentBrokerOptions
{
    /// <summary>MCP options shared by the broker server (policy, audit ledger, test hooks).</summary>
    public McpServerOptions McpOptions { get; init; } = new();

    /// <summary>Explicit named-pipe name override (otherwise environment / per-user default is used).</summary>
    public string? PipeName { get; init; }

    /// <summary>Idle timeout after the last active connection closes.</summary>
    public TimeSpan IdleTimeout { get; init; } = AgentBroker.DefaultIdleTimeout;

    /// <summary>Additional CLI flags forwarded when spawning <c>Awaf.exe --agent-broker</c>.</summary>
    public IReadOnlyList<string> SpawnArguments { get; init; } = [];

    /// <summary>
    /// Optional per-connection options factory. When set, the broker calls it for every new connection so
    /// persisted settings changes take effect for new MCP sessions without restarting the resident broker.
    /// Falls back to <see cref="McpOptions"/> when null or when the factory throws.
    /// </summary>
    public Func<McpServerOptions>? McpOptionsFactory { get; init; }

    /// <summary>
    /// Optional test hook that starts the broker process. Receives the resolved pipe name and the full
    /// argument list (including the leading <c>--agent-broker</c>). Returning null disables spawning.
    /// </summary>
    public Func<string, IReadOnlyList<string>, Process?>? BrokerProcessLauncher { get; init; }

    /// <summary>Timeout for one named-pipe connect attempt.</summary>
    public int ConnectTimeoutMs { get; init; } = 400;

    /// <summary>Total time to keep retrying connect after spawning a broker process.</summary>
    public TimeSpan SpawnConnectTimeout { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Delay between connect retries after spawning.</summary>
    public int SpawnRetryDelayMs { get; init; } = 100;

    /// <summary>Maximum time to wait for all in-flight requests to drain after stdin EOF.</summary>
    public TimeSpan PendingDrainTimeout { get; init; } = TimeSpan.FromSeconds(15);
}

public enum AgentBrokerHealthState
{
    Running,
    NotRunning,
    Disabled,
    Unknown,
}

public sealed record AgentBrokerHealth(
    AgentBrokerHealthState State,
    bool Running,
    bool DisabledByEnvironment,
    string PipeName,
    string LockFilePath,
    DateTimeOffset? LockFileModifiedAt,
    TimeSpan? LockFileAge,
    string Message)
{
    public string StatusKey => State switch
    {
        AgentBrokerHealthState.Running => "running",
        AgentBrokerHealthState.NotRunning => "not-running",
        AgentBrokerHealthState.Disabled => "disabled",
        _ => "unknown",
    };

    public string StatusText => State switch
    {
        AgentBrokerHealthState.Running => Awaf.Core.Loc.T("运行中"),
        AgentBrokerHealthState.NotRunning => Awaf.Core.Loc.T("未运行"),
        AgentBrokerHealthState.Disabled => Awaf.Core.Loc.T("已禁用"),
        _ => Awaf.Core.Loc.T("未知"),
    };
}

/// <summary>
/// Named-pipe naming and configuration helpers for the resident per-user Agent Broker.
/// No TCP/UDP/HTTP is used: only a current-user-only Windows named pipe.
/// </summary>
public static class AgentBroker
{
    public const string PipeEnvVar = "AWAF_AGENT_BROKER_PIPE";
    public const string IdleSecondsEnvVar = "AWAF_AGENT_BROKER_IDLE_SECONDS";
    public const string DisableBrokerEnvVar = "AWAF_MCP_NO_BROKER";
    public const string PipeNamePrefix = "Awaf.AgentBroker.v1.";

    public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Resolves the pipe name: explicit override, then <c>AWAF_AGENT_BROKER_PIPE</c>, then the stable per-user default.
    /// </summary>
    public static string ResolvePipeName(string? overridePipeName = null)
    {
        if (!string.IsNullOrWhiteSpace(overridePipeName)) return overridePipeName.Trim();
        string? env = Environment.GetEnvironmentVariable(PipeEnvVar);
        if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
        return DefaultPipeName();
    }

    /// <summary>Stable per-user pipe name derived from Windows domain/user/machine identity.</summary>
    public static string DefaultPipeName()
    {
        string user = (Environment.UserDomainName ?? "") + "\\" + (Environment.UserName ?? "") + "@" + (Environment.MachineName ?? "");
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(user.Normalize(NormalizationForm.FormC).ToLowerInvariant()));
        string token = Convert.ToHexString(hash.AsSpan(0, 8)).ToLowerInvariant();
        return PipeNamePrefix + token;
    }

    /// <summary>Resolves the idle timeout: explicit CLI value, then env var, then the default.</summary>
    public static TimeSpan ResolveIdleTimeout(double? explicitSeconds = null)
    {
        if (explicitSeconds is double seconds && IsValidSeconds(seconds))
            return FromSeconds(seconds);
        string? env = Environment.GetEnvironmentVariable(IdleSecondsEnvVar);
        if (TryParseSeconds(env, out double envSeconds))
            return FromSeconds(envSeconds);
        return DefaultIdleTimeout;
    }

    public static bool TryParseSeconds(string? text, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            return false;
        if (!IsValidSeconds(value)) return false;
        seconds = value;
        return true;
    }

    /// <summary>Reads <c>--idle-seconds N</c> from an argument list (starting at <paramref name="startIndex"/>).</summary>
    public static double? ParseIdleSecondsArgument(string[] args, int startIndex = 1)
    {
        if (args is null) return null;
        for (int i = Math.Max(0, startIndex); i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--idle-seconds", StringComparison.OrdinalIgnoreCase) &&
                TryParseSeconds(args[i + 1], out double seconds))
            {
                return seconds;
            }
        }
        return null;
    }

    /// <summary>True when broker proxying is disabled via <c>AWAF_MCP_NO_BROKER=1</c>.</summary>
    public static bool IsBrokerDisabledByEnvironment()
    {
        string? value = Environment.GetEnvironmentVariable(DisableBrokerEnvVar);
        if (string.IsNullOrWhiteSpace(value)) return false;
        string v = value.Trim();
        return v == "1" ||
               v.Equals("true", StringComparison.OrdinalIgnoreCase) ||
               v.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
               v.Equals("on", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Lock file path used by the per-pipe resident broker singleton guard.</summary>
    public static string LockFilePath(string? overridePipeName = null)
    {
        string pipeName = ResolvePipeName(overridePipeName);
        return Path.Combine(Path.GetTempPath(), "awaf-agent-broker-" + HashName(pipeName) + ".lock");
    }

    internal static string HashName(string value)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(hash.AsSpan(0, 12)).ToLowerInvariant();
    }

    /// <summary>
    /// Reports whether the resident broker is likely running for the resolved pipe by inspecting the lock file
    /// and its exclusive lock contention. This never spawns a broker, never connects to or sends traffic over the
    /// named pipe, never kills anything, and never throws.
    /// </summary>
    public static AgentBrokerHealth GetHealth(string? overridePipeName = null, string? lockFilePathOverride = null)
    {
        string pipeName = "";
        string lockPath = "";
        try
        {
            pipeName = ResolvePipeName(overridePipeName);
            lockPath = string.IsNullOrWhiteSpace(lockFilePathOverride)
                ? LockFilePath(pipeName)
                : Path.GetFullPath(lockFilePathOverride);
            bool disabled = IsBrokerDisabledByEnvironment();

            DateTimeOffset? modified = null;
            TimeSpan? age = null;
            bool exists = false;
            try
            {
                if (File.Exists(lockPath))
                {
                    exists = true;
                    DateTime utc = File.GetLastWriteTimeUtc(lockPath);
                    if (utc.Year > 1601)
                    {
                        modified = new DateTimeOffset(utc, TimeSpan.Zero);
                        age = DateTimeOffset.UtcNow - modified.Value;
                        if (age < TimeSpan.Zero) age = TimeSpan.Zero;
                    }
                }
            }
            catch
            {
                // Metadata is best-effort; lock state detection below remains authoritative.
            }

            if (disabled)
            {
                return new AgentBrokerHealth(
                    AgentBrokerHealthState.Disabled,
                    false,
                    true,
                    pipeName,
                    lockPath,
                    modified,
                    age,
                    Awaf.Core.Loc.T("常驻 Agent Broker 已通过环境变量 AWAF_MCP_NO_BROKER 禁用。"));
            }

            if (!exists)
            {
                return new AgentBrokerHealth(
                    AgentBrokerHealthState.NotRunning,
                    false,
                    false,
                    pipeName,
                    lockPath,
                    modified,
                    age,
                    Awaf.Core.Loc.T("未发现 Broker 锁文件，常驻 Agent Broker 尚未运行（首次 MCP 会话会按需启动）。"));
            }

            bool locked = false;
            bool unknown = false;
            try
            {
                using var probe = new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.None, 1, FileOptions.None);
                locked = false;
            }
            catch (IOException)
            {
                // Sharing violation means the broker holds the exclusive lock handle; a missing file is a race.
                if (File.Exists(lockPath)) locked = true;
            }
            catch (UnauthorizedAccessException)
            {
                unknown = true;
            }
            catch (Exception)
            {
                unknown = true;
            }

            if (unknown)
            {
                return new AgentBrokerHealth(
                    AgentBrokerHealthState.Unknown,
                    false,
                    false,
                    pipeName,
                    lockPath,
                    modified,
                    age,
                    Awaf.Core.Loc.T("无法检测 Broker 锁文件占用状态。"));
            }
            if (locked)
            {
                return new AgentBrokerHealth(
                    AgentBrokerHealthState.Running,
                    true,
                    false,
                    pipeName,
                    lockPath,
                    modified,
                    age,
                    Awaf.Core.Loc.T("常驻 Agent Broker 正在运行。"));
            }
            return new AgentBrokerHealth(
                AgentBrokerHealthState.NotRunning,
                false,
                false,
                pipeName,
                lockPath,
                modified,
                age,
                Awaf.Core.Loc.T("发现未被占用的残留锁文件，常驻 Agent Broker 未运行。"));
        }
        catch (Exception)
        {
            return new AgentBrokerHealth(
                AgentBrokerHealthState.Unknown,
                false,
                false,
                pipeName,
                lockPath,
                null,
                null,
                Awaf.Core.Loc.T("无法检测常驻 Agent Broker 状态。"));
        }
    }

    static bool IsValidSeconds(double value) =>
        !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0;

    static TimeSpan FromSeconds(double seconds)
    {
        if (seconds <= 0) return TimeSpan.Zero;
        return TimeSpan.FromSeconds(Math.Min(seconds, 86400d));
    }
}

/// <summary>
/// Resident per-user broker server listening on a current-user-only named pipe.
/// Each pipe connection runs an independent <see cref="LocalMcpServer"/> session over newline-delimited JSON.
/// The server exits after the configured idle timeout once no connections remain active.
/// </summary>
public static class AgentBrokerServer
{
    public static Task<int> RunAsync(AgentBrokerOptions options, CancellationToken ct = default) =>
        RunAsync(options, options?.IdleTimeout ?? AgentBroker.DefaultIdleTimeout, ct);

    public static async Task<int> RunAsync(AgentBrokerOptions options, TimeSpan idleTimeout, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!OperatingSystem.IsWindows()) return 0;
        string pipeName = AgentBroker.ResolvePipeName(options.PipeName);
        if (string.IsNullOrWhiteSpace(pipeName)) return 0;
        if (idleTimeout < TimeSpan.Zero) idleTimeout = TimeSpan.Zero;

        // Per-pipe process singleton guard. A shared file handle is used instead of a named Mutex so ownership
        // is not tied to a thread across awaits. Stale files are harmless and removed on close.
        FileStream? lockHandle = null;
        try
        {
            string lockPath = AgentBroker.LockFilePath(pipeName);
            try
            {
                lockHandle = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another broker already owns this pipe name.
                return 0;
            }

            var gate = new object();
            int active = 0;
            DateTime? idleSince = DateTime.UtcNow;
            using var serverCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var connections = new ConcurrentDictionary<Task, byte>();
            var streams = new ConcurrentDictionary<NamedPipeServerStream, byte>();

            async Task HandleConnectionAsync(NamedPipeServerStream stream, CancellationToken token)
            {
                try
                {
                    using (stream)
                    {
                        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
                        using var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
                        McpServerOptions connectionOptions = options.McpOptions;
                        if (options.McpOptionsFactory is not null)
                        {
                            try { connectionOptions = options.McpOptionsFactory() ?? connectionOptions; }
                            catch { /* Keep the broker's last known options. */ }
                        }
                        await Task.Run(() =>
                        {
                            try
                            {
                                LocalMcpServer.Run(reader, writer, null, connectionOptions, token);
                            }
                            catch
                            {
                                // A broken/malformed connection must never take down the broker.
                            }
                        }, CancellationToken.None).ConfigureAwait(false);
                    }
                }
                catch
                {
                    // Per-connection isolation.
                }
                finally
                {
                    streams.TryRemove(stream, out _);
                    lock (gate)
                    {
                        if (active > 0) active--;
                        if (active == 0) idleSince = DateTime.UtcNow;
                    }
                }
            }

            async Task IdleMonitorAsync()
            {
                try
                {
                    while (!serverCts.IsCancellationRequested)
                    {
                        TimeSpan delay;
                        bool expired = false;
                        lock (gate)
                        {
                            if (active == 0)
                            {
                                idleSince ??= DateTime.UtcNow;
                                TimeSpan remaining = idleTimeout - (DateTime.UtcNow - idleSince.Value);
                                if (remaining <= TimeSpan.Zero)
                                {
                                    expired = true;
                                    delay = TimeSpan.Zero;
                                }
                                else
                                {
                                    delay = remaining < TimeSpan.FromMilliseconds(200) ? remaining : TimeSpan.FromMilliseconds(200);
                                }
                            }
                            else
                            {
                                idleSince = null;
                                delay = TimeSpan.FromMilliseconds(200);
                            }
                        }
                        if (expired)
                        {
                            try { serverCts.Cancel(); } catch { }
                            return;
                        }
                        if (delay < TimeSpan.FromMilliseconds(10)) delay = TimeSpan.FromMilliseconds(10);
                        await Task.Delay(delay, serverCts.Token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch
                {
                    // Idle monitoring must never fault the broker.
                }
            }

            Task idleTask = Task.Run(IdleMonitorAsync, CancellationToken.None);
            NamedPipeServerStream? listener = null;
            try
            {
                while (!serverCts.IsCancellationRequested)
                {
                    if (listener is null)
                    {
                        try
                        {
                            listener = CreatePipeServer(pipeName);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
                        {
                            break;
                        }
                    }

                    bool connected = false;
                    try
                    {
                        await listener.WaitForConnectionAsync(serverCts.Token).ConfigureAwait(false);
                        connected = true;
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                    catch (IOException)
                    {
                        // Listener instance broken; recreate on next iteration.
                    }
                    if (serverCts.IsCancellationRequested) break;

                    if (!connected)
                    {
                        try { listener.Dispose(); } catch { }
                        listener = null;
                        continue;
                    }

                    NamedPipeServerStream connectionStream = listener;
                    listener = null;
                    lock (gate)
                    {
                        active++;
                        idleSince = null;
                    }
                    if (serverCts.IsCancellationRequested)
                    {
                        try { connectionStream.Dispose(); } catch { }
                        lock (gate)
                        {
                            if (active > 0) active--;
                            if (active == 0) idleSince = DateTime.UtcNow;
                        }
                        break;
                    }
                    streams.TryAdd(connectionStream, 0);
                    Task task = Task.Run(() => HandleConnectionAsync(connectionStream, serverCts.Token), CancellationToken.None);
                    connections.TryAdd(task, 0);
                    _ = task.ContinueWith(static (t, state) =>
                    {
                        var dict = (ConcurrentDictionary<Task, byte>)state!;
                        dict.TryRemove(t, out _);
                        _ = t.Exception;
                    }, connections, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                }
            }
            finally
            {
                try { listener?.Dispose(); } catch { }
                try { serverCts.Cancel(); } catch { }
                foreach (var entry in streams)
                {
                    try { entry.Key.Dispose(); } catch { }
                }
                try
                {
                    await idleTask.WaitAsync(TimeSpan.FromMilliseconds(1000), CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                    _ = idleTask.Exception;
                }
                Task[] pending = [.. connections.Keys];
                if (pending.Length > 0)
                {
                    try
                    {
                        await Task.WhenAll(pending).WaitAsync(TimeSpan.FromMilliseconds(2000), CancellationToken.None).ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                    foreach (Task task in pending) _ = task.Exception;
                }
            }
            return 0;
        }
        finally
        {
            try { lockHandle?.Dispose(); } catch { }
        }
    }

    static NamedPipeServerStream CreatePipeServer(string pipeName) =>
        new(pipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
}

/// <summary>
/// MCP stdio front-end proxy for the resident Agent Broker. Connects to the per-user pipe (spawning the broker
/// on demand), forwards newline-delimited JSON-RPC traffic, and reports whether fallback to a direct in-process
/// <see cref="LocalMcpServer.Run(TextReader, TextWriter, TextWriter?, McpServerOptions, CancellationToken)"/>
/// is needed when no broker can be reached.
/// </summary>
public static class AgentBrokerClient
{
    public static bool TryRunProxy(TextReader input, TextWriter output, TextWriter? error, AgentBrokerOptions options, CancellationToken ct, out int exitCode)
    {
        (bool handled, int code) = TryRunProxyAsync(input, output, error, options, ct).GetAwaiter().GetResult();
        exitCode = code;
        return handled;
    }

    public static async Task<(bool Handled, int ExitCode)> TryRunProxyAsync(TextReader input, TextWriter output, TextWriter? error, AgentBrokerOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        if (!OperatingSystem.IsWindows()) return (false, 0);
        string pipeName = AgentBroker.ResolvePipeName(options.PipeName);
        if (string.IsNullOrWhiteSpace(pipeName) || ct.IsCancellationRequested) return (false, 0);

        NamedPipeClientStream? client = await TryConnectAsync(pipeName, Math.Max(1, options.ConnectTimeoutMs), ct).ConfigureAwait(false);
        Process? spawned = null;
        bool proxyStarted = false;
        try
        {
            if (client is null)
            {
                var arguments = new List<string> { "--agent-broker" };
                if (options.SpawnArguments is not null) arguments.AddRange(options.SpawnArguments);
                try
                {
                    spawned = (options.BrokerProcessLauncher ?? DefaultLaunch)(pipeName, arguments);
                }
                catch
                {
                    spawned = null;
                }
                if (spawned is null) return (false, 0);

                DateTime deadline = DateTime.UtcNow + options.SpawnConnectTimeout;
                int retryDelay = Math.Max(10, options.SpawnRetryDelayMs);
                while (client is null && !ct.IsCancellationRequested)
                {
                    int remaining = (int)Math.Max(0, (deadline - DateTime.UtcNow).TotalMilliseconds);
                    if (remaining <= 0) break;
                    client = await TryConnectAsync(pipeName, Math.Min(Math.Max(50, options.ConnectTimeoutMs), remaining), ct).ConfigureAwait(false);
                    if (client is not null) break;

                    bool exited;
                    try { exited = spawned.HasExited; } catch { exited = true; }
                    if (exited)
                    {
                        // The spawned process exited (possibly because another broker already existed); one last try.
                        client = await TryConnectAsync(pipeName, Math.Min(150, Math.Max(50, remaining)), ct).ConfigureAwait(false);
                        break;
                    }
                    try
                    {
                        await Task.Delay(retryDelay, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }

            if (client is null)
            {
                KillSpawned(spawned);
                spawned?.Dispose();
                spawned = null;
                return (false, 0);
            }

            proxyStarted = true;
            int exit = await ProxyAsync(client, input, output, error, options, ct).ConfigureAwait(false);
            return (true, exit);
        }
        catch (OperationCanceledException)
        {
            if (!proxyStarted) KillSpawned(spawned);
            return (proxyStarted, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException or InvalidOperationException or PlatformNotSupportedException)
        {
            if (!proxyStarted) KillSpawned(spawned);
            return (proxyStarted, 0);
        }
        finally
        {
            try { client?.Dispose(); } catch { }
            try { spawned?.Dispose(); } catch { }
        }
    }

    static Process? DefaultLaunch(string pipeName, IReadOnlyList<string> arguments)
    {
        string? executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable)) return null;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            foreach (string arg in arguments) psi.ArgumentList.Add(arg);
            if (!string.IsNullOrWhiteSpace(pipeName))
                psi.Environment[AgentBroker.PipeEnvVar] = pipeName;
            return Process.Start(psi);
        }
        catch
        {
            return null;
        }
    }

    static async Task<NamedPipeClientStream?> TryConnectAsync(string pipeName, int timeoutMs, CancellationToken ct)
    {
        var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(Math.Max(1, timeoutMs));
            await client.ConnectAsync(timeoutCts.Token).ConfigureAwait(false);
            return client;
        }
        catch (OperationCanceledException)
        {
            client.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or PlatformNotSupportedException or InvalidOperationException)
        {
            client.Dispose();
            return null;
        }
    }

    static void KillSpawned(Process? process)
    {
        if (process is null) return;
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: false);
                process.WaitForExit(1500);
            }
        }
        catch
        {
            // Best effort; never kill anything we did not spawn.
        }
    }

    static async Task<int> ProxyAsync(NamedPipeClientStream client, TextReader input, TextWriter output, TextWriter? error, AgentBrokerOptions options, CancellationToken ct)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CancellationToken token = linkedCts.Token;
        var pipeReader = new StreamReader(client, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        var pipeWriter = new StreamWriter(client, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        var gate = new object();
        int pending = 0;
        bool writerDone = false;
        bool failed = false;
        var drain = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        void MarkFailed()
        {
            lock (gate) failed = true;
            drain.TrySetResult(false);
            try { linkedCts.Cancel(); } catch { }
        }

        Task writerTask = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    string? line = ReadBoundedLine(input, LocalMcpServer.MaxLineChars, out bool tooLong);
                    if (line is null) break;
                    if (token.IsCancellationRequested) return;
                    if (tooLong)
                    {
                        // Forward as an over-limit line so the broker returns the same -32700 error as direct mode.
                        line = new string('x', LocalMcpServer.MaxLineChars + 1);
                    }
                    else if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    bool expectsResponse = ExpectsResponse(line);
                    if (expectsResponse)
                    {
                        lock (gate)
                        {
                            if (failed) return;
                            pending++;
                        }
                    }
                    await pipeWriter.WriteLineAsync(line.AsMemory(), token).ConfigureAwait(false);
                }
                lock (gate)
                {
                    writerDone = true;
                    if (pending == 0 && !failed) drain.TrySetResult(true);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
                MarkFailed();
            }
        }, CancellationToken.None);

        Task readerTask = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    string? line = await pipeReader.ReadLineAsync(token).ConfigureAwait(false);
                    if (line is null) break;
                    if (line.Length == 0) continue;
                    output.Write(line);
                    output.Write('\n');
                    output.Flush();
                    bool drained = false;
                    lock (gate)
                    {
                        if (pending > 0) pending--;
                        if (pending == 0 && writerDone && !failed) drained = true;
                    }
                    if (drained) drain.TrySetResult(true);
                }
                bool expected;
                lock (gate) expected = writerDone && pending == 0 && !failed;
                if (expected) drain.TrySetResult(true);
                else MarkFailed();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
                MarkFailed();
            }
        }, CancellationToken.None);

        bool ok = false;
        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            Task cancelTask = Task.Delay(Timeout.Infinite, waitCts.Token);
            Task first = await Task.WhenAny(writerTask, readerTask, drain.Task, cancelTask).ConfigureAwait(false);
            if (first == drain.Task)
            {
                ok = await drain.Task.ConfigureAwait(false);
            }
            else if (first == cancelTask)
            {
                ok = false;
            }
            else if (first == writerTask)
            {
                if (!writerTask.IsFaulted)
                {
                    Task timeoutTask = Task.Delay(options.PendingDrainTimeout <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : options.PendingDrainTimeout, waitCts.Token);
                    Task completed = await Task.WhenAny(drain.Task, readerTask, timeoutTask, cancelTask).ConfigureAwait(false);
                    if (completed == drain.Task)
                        ok = await drain.Task.ConfigureAwait(false);
                    else
                        ok = false;
                }
            }
            else
            {
                // Reader ended first: either the pipe closed prematurely or we are already drained.
                if (drain.Task.IsCompleted)
                {
                    ok = await drain.Task.ConfigureAwait(false);
                }
                else if (writerTask.IsCompleted && !writerTask.IsFaulted)
                {
                    lock (gate) ok = pending == 0 && !failed;
                }
                else
                {
                    ok = false;
                }
            }
        }
        finally
        {
            try { waitCts.Cancel(); } catch { }
            try { linkedCts.Cancel(); } catch { }
            try { client.Dispose(); } catch { }
            await ObserveQuietlyAsync(writerTask, 1500).ConfigureAwait(false);
            await ObserveQuietlyAsync(readerTask, 1500).ConfigureAwait(false);
            try { pipeReader.Dispose(); } catch { }
            try { pipeWriter.Dispose(); } catch { }
        }

        if (!ok)
        {
            try { error?.WriteLine("awaf-mcp: agent broker connection interrupted; response stream may be incomplete"); } catch { }
        }
        return 0;
    }

    static async Task ObserveQuietlyAsync(Task task, int timeoutMs)
    {
        try
        {
            await task.WaitAsync(TimeSpan.FromMilliseconds(Math.Max(1, timeoutMs))).ConfigureAwait(false);
            _ = task.Exception;
        }
        catch (TimeoutException)
        {
            _ = task.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        catch
        {
            _ = task.Exception;
        }
    }

    /// <summary>
    /// Mirrors <see cref="LocalMcpServer"/> response semantics to count only lines that will produce one response.
    /// </summary>
    internal static bool ExpectsResponse(string line)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            return true;
        }
        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return true;

            bool hasValidId = false;
            if (root.TryGetProperty("id", out JsonElement idElement))
            {
                if (idElement.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.Null)
                    hasValidId = true;
                else
                    return true;
            }

            if (!root.TryGetProperty("jsonrpc", out JsonElement version) ||
                version.ValueKind != JsonValueKind.String ||
                !string.Equals(version.GetString(), "2.0", StringComparison.Ordinal))
            {
                return true;
            }

            if (!root.TryGetProperty("method", out JsonElement methodElement) ||
                methodElement.ValueKind != JsonValueKind.String ||
                string.IsNullOrEmpty(methodElement.GetString()))
            {
                return true;
            }
            string method = methodElement.GetString()!;

            if (method.StartsWith("notifications/", StringComparison.Ordinal))
                return hasValidId && method == "notifications/initialized";
            if (!hasValidId) return false;
            return true;
        }
    }

    internal static string? ReadBoundedLine(TextReader input, int maxChars, out bool tooLong)
    {
        tooLong = false;
        var sb = new StringBuilder(128);
        bool sawAny = false;
        while (true)
        {
            int c = input.Read();
            if (c < 0)
            {
                if (tooLong) return "";
                return sawAny ? sb.ToString() : null;
            }
            if (c == '\n' || c == '\r') break;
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
