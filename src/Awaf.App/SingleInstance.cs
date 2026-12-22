using System.Diagnostics;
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

    public static string DefaultScope() =>
        Sanitize(Environment.UserName) + "." + Process.GetCurrentProcess().SessionId.ToString(CultureInfo.InvariantCulture);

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
/// named pipe forwards activation paths to it. All server work runs asynchronously; failures are logged and
/// never crash the host.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    readonly Mutex _mutex;
    readonly string _pipeName;
    readonly Action<string?> _onActivate;
    readonly CancellationTokenSource _cts = new();
    readonly Task _serverTask;
    NamedPipeServerStream? _activeServer;
    bool _disposed;

    SingleInstance(Mutex mutex, string pipeName, Action<string?> onActivate)
    {
        _mutex = mutex;
        _pipeName = pipeName;
        _onActivate = onActivate;
        _serverTask = Task.Run(() => ServerLoopAsync(_cts.Token));
    }

    /// <summary>Acquires the per-scope mutex and starts the activation pipe server. Returns null when another instance owns it.</summary>
    public static SingleInstance? TryAcquire(Action<string?> onActivate, string? scope = null)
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
            return new SingleInstance(mutex, SingleInstanceProtocol.PipeName(resolved), onActivate ?? (_ => { }));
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

    async Task ServerLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                _activeServer = pipe;
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                await HandleConnectionAsync(pipe, ct).ConfigureAwait(false);
                pipe.Dispose();
                pipe = null;
                _activeServer = null;
            }
            catch (OperationCanceledException)
            {
                try { pipe?.Dispose(); } catch { }
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) break;
                AppPaths.Log("single-instance-server", ex);
                try { pipe?.Dispose(); } catch { }
                _activeServer = null;
                try { await Task.Delay(50, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
        _activeServer = null;
    }

    async Task HandleConnectionAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        string? line = await ReadBoundedLineAsync(pipe, SingleInstanceProtocol.MaxMessageBytes, ct).ConfigureAwait(false);
        string? path = null;
        bool valid = line is not null && SingleInstanceProtocol.TryDecodeMessage(line, out path);
        string ack = valid ? SingleInstanceProtocol.Ack : SingleInstanceProtocol.ErrorAck;
        byte[] ackBytes = Encoding.UTF8.GetBytes(ack + "\n");
        try
        {
            await pipe.WriteAsync(ackBytes, ct).ConfigureAwait(false);
            await pipe.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return;
        }
        if (!valid) return;
        try { _onActivate(path); }
        catch (Exception ex) { AppPaths.Log("single-instance-activate", ex); }
    }

    static async Task<string?> ReadBoundedLineAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[256];
        while (buffer.Length <= maxBytes)
        {
            int read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), ct).ConfigureAwait(false);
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
                "Awaf 已在运行，但未能接收新的打开请求。\n请通过任务栏或系统托盘切换到现有窗口。",
                "Awaf", 0x00000000 | 0x00000040 | 0x00010000);
        }
        catch (Exception ex) { AppPaths.Log("single-instance-notice", ex); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _cts.Cancel(); } catch { }
        NamedPipeServerStream? server = _activeServer;
        _activeServer = null;
        try { server?.Dispose(); } catch { }
        try { _serverTask.Wait(1000); } catch { }
        try { _mutex.ReleaseMutex(); } catch { }
        try { _mutex.Dispose(); } catch { }
        try { _cts.Dispose(); } catch { }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int MessageBoxW(IntPtr hWnd, string lpText, string lpCaption, uint uType);
}
