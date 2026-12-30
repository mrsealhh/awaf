using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Awaf.Core;

namespace Awaf.IndexService;

internal static class Program
{
    const string PipeName = "awaf-index-v1";
    const string ServiceName = "AwafIndexService";
    static readonly CancellationTokenSource s_stop = new();
    static ServiceStatus s_status;
    static ServiceMainDelegate? s_serviceMain;
    static ServiceCtrlHandlerDelegate? s_handler;

    static int Main(string[] args)
    {
        bool console = args.Contains("--console", StringComparer.OrdinalIgnoreCase);
        string indexDir = ParseOption(args, "--index-dir") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Awaf", "index");
        var options = new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            IdleTrim = TimeSpan.Zero,
            MaxCachedRoots = 8,
            MaxCachedBytes = 1536L * 1024 * 1024,
            EnableUsn = true,
            EnableWatchers = true,
        };
        if (console)
        {
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; s_stop.Cancel(); };
            Console.WriteLine($"Awaf.IndexService listening on \\\\.\\pipe\\{PipeName} (index {indexDir})");
            RunServer(options, s_stop.Token);
            return 0;
        }
        s_serviceMain = ServiceMain;
        var table = new[] { new ServiceTableEntry { ServiceName = ServiceName, ServiceProc = Marshal.GetFunctionPointerForDelegate(s_serviceMain) }, default };
        if (!StartServiceCtrlDispatcherW(table))
            return Marshal.GetLastWin32Error() == 1063 ? RunDirect(options) : 1;
        return 0;
    }

    static int RunDirect(IndexWorkerOptions options)
    {
        RunServer(options, CancellationToken.None);
        return 0;
    }

    static void ServiceMain(int argc, IntPtr argv)
    {
        s_handler = HandleControl;
        IntPtr statusHandle = RegisterServiceCtrlHandlerExW(ServiceName, Marshal.GetFunctionPointerForDelegate(s_handler), IntPtr.Zero);
        if (statusHandle == IntPtr.Zero) return;
        s_status = new ServiceStatus { dwServiceType = 0x10, dwCurrentState = 2, dwCheckPoint = 1, dwWaitHint = 3000 };
        SetServiceStatus(statusHandle, in s_status);
        string indexDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Awaf", "index");
        var options = new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            IdleTrim = TimeSpan.Zero,
            MaxCachedRoots = 8,
            MaxCachedBytes = 1536L * 1024 * 1024,
            EnableUsn = true,
            EnableWatchers = true,
        };
        s_status.dwCurrentState = 4;
        s_status.dwControlsAccepted = 1 | 4;
        s_status.dwCheckPoint = 0;
        s_status.dwWaitHint = 0;
        SetServiceStatus(statusHandle, in s_status);
        var thread = new Thread(() =>
        {
            try { RunServer(options, s_stop.Token); }
            catch { }
            s_status.dwCurrentState = 1;
            s_status.dwControlsAccepted = 0;
            SetServiceStatus(statusHandle, in s_status);
        }) { IsBackground = false, Name = "Awaf.IndexService.Pipe" };
        thread.Start();
    }

    static uint HandleControl(uint control, uint eventType, IntPtr eventData, IntPtr context)
    {
        if (control is 1 or 5) s_stop.Cancel();
        return 0;
    }

    static void RunServer(IndexWorkerOptions options, CancellationToken ct)
    {
        try { Directory.CreateDirectory(options.IndexDirectory); } catch { }
        using var engine = new IndexWorkerEngine(options);
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = CreatePipe();
                pipe.WaitForConnectionAsync(ct).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) { break; }
            catch
            {
                try { Thread.Sleep(250); } catch { }
                continue;
            }
            using (pipe)
            {
                try
                {
                    using var reader = new StreamReader(pipe, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, 8192, leaveOpen: true);
                    using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 8192, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
                    IndexWorkerServer.RunServiceConnection(reader, writer, null, engine, ct);
                }
                catch { }
            }
        }
    }

    static NamedPipeServerStream CreatePipe()
    {
        try
        {
            var security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
            return NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
        }
        catch
        {
            return new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        }
    }

    static string? ParseOption(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ServiceTableEntry
    {
        public string? ServiceName;
        public IntPtr ServiceProc;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ServiceStatus
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate void ServiceMainDelegate(int argc, IntPtr argv);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate uint ServiceCtrlHandlerDelegate(uint control, uint eventType, IntPtr eventData, IntPtr context);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool StartServiceCtrlDispatcherW([In] ServiceTableEntry[] serviceStartTable);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr RegisterServiceCtrlHandlerExW(string serviceName, IntPtr handlerProc, IntPtr context);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool SetServiceStatus(IntPtr handle, in ServiceStatus status);
}
