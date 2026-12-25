using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Awaf.Core;

/// <summary>
/// Options controlling one <see cref="LocalMcpServer"/> stdio session.
/// The default instance is strictly read-only and does not write an audit ledger, so direct
/// <c>LocalMcpServer.Run(reader, writer, error, ct)</c> calls (and headless tests) never touch user directories.
/// Production <c>Awaf.exe --mcp</c> builds these options from persisted settings and enables the ledger.
/// </summary>
public sealed class McpServerOptions
{
    /// <summary>Allow write tools (create/write/copy/move/rename/delete). Default false (read-only).</summary>
    public bool AllowWrite { get; init; }

    /// <summary>
    /// When non-empty, every write target must live inside one of these fully-qualified roots
    /// (case-insensitive, directory-boundary safe). Empty means any non-protected local path is allowed.
    /// </summary>
    public IReadOnlyList<string> AllowedRoots { get; init; } = [];

    /// <summary>Allow permanent deletion (otherwise only the recycle bin is available). Default false.</summary>
    public bool AllowPermanentDelete { get; init; }

    /// <summary>
    /// When true, high-risk write tools do not execute immediately: non-dry-run deletes and
    /// copy/move operations using <c>conflict=overwrite</c> with <c>confirm=true</c> are queued in the local
    /// approval file and must be approved by the local user in the Awaf settings UI. Default false preserves
    /// existing workflows. Policy/protected-path/allowed-root/confirm checks still run before queueing and
    /// again when the queued operation is approved.
    /// </summary>
    public bool RequireApproval { get; init; }

    /// <summary>Path of the local pending-approval queue JSON file.</summary>
    public string ApprovalPath { get; init; } = AppPaths.AgentApprovalsFile;

    /// <summary>Write metadata-only audit records for all tool calls. Default false for direct Run calls.</summary>
    public bool AuditEnabled { get; init; }

    /// <summary>
    /// Optional per-client permission rules matched against the session's <c>clientInfo.name</c> first and
    /// then its parent process name. Empty keeps global <see cref="AllowWrite"/>/<see cref="AllowPermanentDelete"/>/
    /// <see cref="AllowedRoots"/> behavior.
    /// </summary>
    public IReadOnlyList<McpClientPolicy> ClientPolicies { get; init; } = [];

    /// <summary>JSONL ledger path. Required together with <see cref="AuditEnabled"/> for audit writes.</summary>
    public string? LedgerPath { get; init; }

    /// <summary>
    /// Optional test hook resolving the parent process name for the given process id.
    /// When null, the built-in Windows parent-process lookup is used (falling back to null).
    /// </summary>
    public Func<int, string?>? ParentProcessNameResolver { get; init; }
}

/// <summary>Mutable per-stdio-session identity captured from the MCP initialize handshake.</summary>
public sealed class McpSession
{
    public string SessionId { get; } = Guid.NewGuid().ToString("N");
    public string? ClientName { get; set; }
    public string? ClientVersion { get; set; }
    public string? ParentProcessName { get; set; }
    public int ProcessId { get; } = Environment.ProcessId;

    /// <summary>Preferred client attribution: clientInfo.name, then parent process name, then "unknown".</summary>
    public string EffectiveClient
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(ClientName)) return ClientName!;
            if (!string.IsNullOrWhiteSpace(ParentProcessName)) return ParentProcessName!;
            return "unknown";
        }
    }
}

/// <summary>Internal per-run context shared by the server loop and write tool implementations.</summary>
internal sealed class McpToolContext
{
    public McpToolContext(McpServerOptions options)
    {
        Options = options;
        Session = new McpSession();
        Session.ParentProcessName = ResolveParentProcessName(options, Session.ProcessId);
        Policy = McpPolicy.ForClient(options, Session.ClientName, Session.ParentProcessName);
    }

    public McpServerOptions Options { get; }
    public McpPolicy Policy { get; private set; }
    public McpSession Session { get; }

    /// <summary>Re-resolves <see cref="Policy"/> after the initialize handshake updates the client identity.</summary>
    public void RefreshPolicy()
    {
        Policy = McpPolicy.ForClient(Options, Session.ClientName, Session.ParentProcessName);
    }

    static string? ResolveParentProcessName(McpServerOptions options, int processId)
    {
        try
        {
            string? raw = options.ParentProcessNameResolver is not null
                ? options.ParentProcessNameResolver(processId)
                : NativeParentProcess.TryGetParentProcessName(processId);
            string value = (raw ?? "").Trim();
            if (value.Length == 0) return null;
            return value.Length > 128 ? value[..128] : value;
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>Metadata collected for one tool invocation and written to the audit ledger.</summary>
internal sealed class McpToolAuditInfo
{
    public string Category { get; set; } = "unknown";
    public string Operation { get; set; } = "unknown";
    public string? Query { get; set; }
    public List<string> Paths { get; } = [];
    public int Count { get; set; }
    public long Bytes { get; set; }
    public bool Blocked { get; set; }
    public bool DryRun { get; set; }
    public string? Error { get; set; }
}

/// <summary>Best-effort Windows parent process name lookup via NtQueryInformationProcess. Never throws.</summary>
internal static class NativeParentProcess
{
    const int ProcessBasicInformationClass = 0;
    const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessBasicInformation
    {
        public IntPtr ExitStatus;
        public IntPtr PebBaseAddress;
        public IntPtr AffinityMask;
        public IntPtr BasePriority;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
    }

    [DllImport("ntdll.dll")]
    static extern int NtQueryInformationProcess(
        IntPtr processHandle,
        int processInformationClass,
        out ProcessBasicInformation processInformation,
        int processInformationLength,
        out int returnLength);

    public static string? TryGetParentProcessName(int processId)
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return null;
            int parentPid = GetParentProcessId(processId);
            if (parentPid <= 0 || parentPid == processId) return null;
            using Process parent = Process.GetProcessById(parentPid);
            string name = parent.ProcessName;
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch
        {
            return null;
        }
    }

    static int GetParentProcessId(int processId)
    {
        IntPtr handle;
        if (processId == Environment.ProcessId)
        {
            using Process current = Process.GetCurrentProcess();
            handle = current.Handle;
            return QueryParentPid(handle);
        }
        using Process process = Process.GetProcessById(processId);
        handle = process.Handle;
        return QueryParentPid(handle);
    }

    static int QueryParentPid(IntPtr handle)
    {
        int size = Marshal.SizeOf<ProcessBasicInformation>();
        int status = NtQueryInformationProcess(handle, ProcessBasicInformationClass, out ProcessBasicInformation info, size, out int returned);
        if (status == StatusInfoLengthMismatch && returned > size)
        {
            // Unexpected layout: fail gracefully instead of reading uninitialized memory.
            return -1;
        }
        if (status != 0) return -1;
        long parent = info.InheritedFromUniqueProcessId.ToInt64();
        return parent > 0 && parent <= int.MaxValue ? (int)parent : -1;
    }
}
