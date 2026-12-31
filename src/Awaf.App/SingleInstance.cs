using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Awaf.Core;

namespace Awaf.App;

/// <summary>Pure message encoding and naming helpers for single-instance activation.</summary>
public static class SingleInstanceProtocol
{
    public const string ActivateVerb = "ACTIVATE";
    public const string Ack = "OK";
    public const string ErrorAck = "ERR";
    public const int MaxMessageBytes = 16384;

    /// <summary>Encodes a first-line verb plus optional base64 UTF-8 path (safe for spaces/newlines/Unicode).</summary>
    public static string EncodeMessage(string? path)
    {
        string? trimmed = string.IsNullOrWhiteSpace(path) ? null : path.Trim();
        if (trimmed is null) return ActivateVerb;
        return ActivateVerb + " " + Convert.ToBase64String(Encoding.UTF8.GetBytes(trimmed));
    }

    public static bool TryDecodeMessage(string? message, out string? path)
    {
        path = null;
        if (string.IsNullOrEmpty(message)) return false;
        string line = message.TrimEnd('\r', '\n');
        if (string.Equals(line, ActivateVerb, StringComparison.Ordinal)) return true;
        if (!line.StartsWith(ActivateVerb + " ", StringComparison.Ordinal)) return false;
        string payload = line[(ActivateVerb.Length + 1)..].Trim();
        if (payload.Length == 0) return true;
        try
        {
            string decoded = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            if (decoded.Length == 0 || decoded.IndexOf('\0') >= 0) return false;
            path = decoded;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>First non-flag argument (used for initial launch location and second-instance forwarding).</summary>
    public static string? ExtractFirstPath(string[] args)
    {
        if (args is null) return null;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i] ?? "";
            if (arg.Length == 0) continue;
            if (arg.StartsWith("--", StringComparison.Ordinal)) continue;
            return arg;
        }
        return null;
    }

    public static bool HasFlag(string[] args, string flag)
    {
        if (args is null) return false;
        foreach (string arg in args)
            if (string.Equals(arg, flag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static string DefaultScope()
    {
        // Avoid Process.GetCurrentProcess().SessionId on the startup critical path; the raw Win32 pair is a few µs.
        uint session = 0;
        try { _ = ProcessIdToSessionId(GetCurrentProcessId(), out session); } catch { session = 0; }
        return Sanitize(Environment.UserName) + "." + session.ToString(CultureInfo.InvariantCulture);
    }

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentProcessId();

    [DllImport("kernel32.dll")]
    static extern bool ProcessIdToSessionId(uint dwProcessId, out uint pSessionId);

    public static string MutexName(string scope) => @"Local\Awaf.SingleInstance." + SanitizeScope(scope);

    public static string PipeName(string scope) => "Awaf.SingleInstance." + SanitizeScope(scope);

    static string Sanitize(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (char c in value)
            sb.Append(char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_');
        return sb.Length == 0 ? "user" : sb.ToString();
    }

    static string SanitizeScope(string scope) =>
        string.IsNullOrWhiteSpace(scope) ? DefaultScope() : Sanitize(scope.Trim());
}

/// <summary>
/// Per-user/session single-instance guard: a named mutex elects the first instance and a current-user-only
/// named pipe forwards activation paths to it. All server work runs on a dedicated background thread (never the
/// UI thread and never the thread pool) and can be deferred until the first window is shown; failures are logged
/// and never crash the host. A second instance retries TrySend for its timeout, so a deferred listener loses nothing.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    readonly Mutex _mutex;
    readonly string _pipeName;
    readonly Action<string?> _onActivate;
    readonly object _serverGate = new();
    Thread? _serverThread;
    NamedPipeServerStream? _activeServer;
    bool _serverStarted;
    volatile bool _disposed;

    SingleInstance(Mutex mutex, string pipeName, Action<string?> onActivate, bool deferServerStart)
    {
        _mutex = mutex;
        _pipeName = pipeName;
        _onActivate = onActivate;
        if (!deferServerStart) StartServer();
    }

    /// <summary>True once the activation pipe server thread has been started (or deferred and not yet started).</summary>
    public bool IsServerStarted
    {
        get { lock (_serverGate) return _serverStarted; }
    }

    /// <summary>
    /// Starts the activation pipe listener on a dedicated background thread (optionally after <paramref name="delayMs"/>).
    /// Safe to call repeatedly and after a deferred acquire; never blocks the calling (UI) thread. A second instance
    /// launched before the listener is ready keeps retrying for its timeout, so deferring loses no activation requests.
    /// </summary>
    public void StartServer(int delayMs = 0)
    {
        Thread thread;
        lock (_serverGate)
        {
            if (_disposed || _serverStarted) return;
            _serverStarted = true;
            thread = new Thread(() => ServerThreadMain(Math.Max(0, delayMs)))
            {
                IsBackground = true,
                Name = "Awaf.SingleInstance",
            };
            _serverThread = thread;
        }
        try
        {
            thread.Start();
        }
        catch (Exception ex)
        {
            AppPaths.Log("single-instance-start", ex);
            lock (_serverGate) { _serverStarted = false; _serverThread = null; }
        }
    }

    /// <summary>Acquires the per-scope mutex and (unless deferred) starts the activation pipe listener. Returns null when another instance owns it.</summary>
    public static SingleInstance? TryAcquire(Action<string?> onActivate, string? scope = null, bool deferServerStart = false)
    {
        string resolved = string.IsNullOrWhiteSpace(scope) ? SingleInstanceProtocol.DefaultScope() : scope.Trim();
        Mutex? mutex = null;
        try
        {
            bool createdNew;
            try
            {
                mutex = new Mutex(initiallyOwned: true, SingleInstanceProtocol.MutexName(resolved), out createdNew);
            }
            catch (AbandonedMutexException)
            {
                // A crashed previous instance left the mutex abandoned; take ownership.
                mutex = new Mutex(initiallyOwned: true, SingleInstanceProtocol.MutexName(resolved), out createdNew);
                createdNew = true;
            }
            if (!createdNew)
            {
                mutex.Dispose();
                return null;
            }
            return new SingleInstance(mutex, SingleInstanceProtocol.PipeName(resolved), onActivate ?? (_ => { }), deferServerStart);
        }
        catch (Exception ex)
        {
            AppPaths.Log("single-instance-acquire", ex);
            try { mutex?.Dispose(); } catch { }
            return null;
        }
    }

    /// <summary>Sends an activation message to the primary instance, retrying until timeout. Returns false on timeout/failure.</summary>
    public static bool TrySend(string? path, string? scope = null, int timeoutMs = 4000)
    {
        string resolved = string.IsNullOrWhiteSpace(scope) ? SingleInstanceProtocol.DefaultScope() : scope.Trim();
        return TrySendToPipe(SingleInstanceProtocol.PipeName(resolved), SingleInstanceProtocol.EncodeMessage(path), timeoutMs);
    }

    public static bool TrySendToPipe(string pipeName, string message, int timeoutMs = 4000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(0, timeoutMs));
        bool firstAttempt = true;
        while (true)
        {
            int remaining = (int)Math.Max(0, (deadline - DateTime.UtcNow).TotalMilliseconds);
            if (!firstAttempt && remaining <= 0) return false;
            firstAttempt = false;
            int connectTimeout = Math.Max(50, Math.Min(500, remaining == 0 ? 100 : remaining));
            try
            {
                using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                client.Connect(connectTimeout);
                using var writer = new StreamWriter(client, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
                writer.WriteLine(message);
                using var reader = new StreamReader(client, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
                Task<string?> readTask = reader.ReadLineAsync();
                if (readTask.Wait(1000) && string.Equals(readTask.Result, SingleInstanceProtocol.Ack, StringComparison.Ordinal))
                    return true;
            }
            catch (Exception)
            {
                // Pipe busy / not created yet / server shutting down; retry until deadline.
            }
            if (DateTime.UtcNow >= deadline) return false;
            Thread.Sleep(50);
        }
    }

    // ---- Dedicated listener thread ---------------------------------------------------------------------

    void ServerThreadMain(int delayMs)
    {
        if (delayMs > 0)
        {
            long deadline = Environment.TickCount64 + delayMs;
            while (!_disposed)
            {
                long remaining = deadline - Environment.TickCount64;
                if (remaining <= 0) break;
                Thread.Sleep((int)Math.Min(20, remaining));
            }
        }

        while (!_disposed)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                lock (_serverGate)
                {
                    if (_disposed)
                    {
                        try { pipe.Dispose(); } catch { }
                        break;
                    }
                    _activeServer = pipe;
                }
                pipe.WaitForConnection();
                HandleConnection(pipe);
            }
            catch (ObjectDisposedException)
            {
                // Dispose closed the listening/connected pipe to wake this thread.
                break;
            }
            catch (Exception ex)
            {
                if (_disposed) break;
                AppPaths.Log("single-instance-server", ex);
                Thread.Sleep(50);
            }
            finally
            {
                if (ReferenceEquals(_activeServer, pipe)) _activeServer = null;
                try { pipe?.Dispose(); } catch { }
            }
        }
        _activeServer = null;
    }

    void HandleConnection(NamedPipeServerStream pipe)
    {
        string? line = ReadBoundedLine(pipe, SingleInstanceProtocol.MaxMessageBytes);
        string? path = null;
        bool valid = line is not null && SingleInstanceProtocol.TryDecodeMessage(line, out path);
        string ack = valid ? SingleInstanceProtocol.Ack : SingleInstanceProtocol.ErrorAck;
        byte[] ackBytes = Encoding.UTF8.GetBytes(ack + "\n");
        try
        {
            pipe.Write(ackBytes, 0, ackBytes.Length);
            pipe.Flush();
        }
        catch (Exception)
        {
            return;
        }
        if (!valid) return;
        try { _onActivate(path); }
        catch (Exception ex) { AppPaths.Log("single-instance-activate", ex); }
    }

    static string? ReadBoundedLine(Stream stream, int maxBytes)
    {
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[256];
        while (buffer.Length <= maxBytes)
        {
            int read = stream.Read(chunk, 0, chunk.Length);
            if (read <= 0) break;
            int newline = Array.IndexOf(chunk, (byte)'\n', 0, read);
            if (newline >= 0)
            {
                buffer.Write(chunk, 0, newline);
                break;
            }
            buffer.Write(chunk, 0, read);
        }
        if (buffer.Length > maxBytes) return null;
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    public static void ShowAlreadyRunningNotice()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            MessageBoxW(IntPtr.Zero,
                Awaf.Core.Loc.T("Awaf 已在运行，但未能接收新的打开请求。\n请通过任务栏或系统托盘切换到现有窗口。"),
                "Awaf", 0x00000000 | 0x00000040 | 0x00010000);
        }
        catch (Exception ex) { AppPaths.Log("single-instance-notice", ex); }
    }

    public void Dispose()
    {
        Thread? thread;
        NamedPipeServerStream? server;
        lock (_serverGate)
        {
            if (_disposed) return;
            _disposed = true;
            thread = _serverThread;
            server = _activeServer;
            _activeServer = null;
        }
        try { server?.Dispose(); } catch { }
        if (thread is not null && thread != Thread.CurrentThread)
        {
            try { thread.Join(1000); } catch { }
        }
        try { _mutex.ReleaseMutex(); } catch { }
        try { _mutex.Dispose(); } catch { }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int MessageBoxW(IntPtr hWnd, string lpText, string lpCaption, uint uType);
}
