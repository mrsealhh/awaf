using System.Runtime.InteropServices;

namespace Awaf.Core;

/// <summary>An SMB share published by a Windows/Samba server.</summary>
public sealed record NetworkShare(string Name, string UncPath, string Comment, bool IsSpecial)
{
    public bool IsHidden => IsSpecial || Name.EndsWith('$');
}

/// <summary>Result of enumerating shares on a server with <c>NetShareEnum</c>.</summary>
public sealed record NetworkShareEnumeration(IReadOnlyList<NetworkShare> Shares, string? Error, int ErrorCode)
{
    public bool Success => Error is null;
}

/// <summary>
/// Enumerates SMB shares published by a UNC server root (<c>\\server</c>) through NetShareEnum so typing a
/// server-only UNC path in the address bar lists its shares instead of reporting "not found".
/// Non-Windows hosts return a friendly error (the Awaf desktop app runs on Windows).
/// </summary>
public static class NetworkShareService
{
    const int ErrorSuccess = 0;
    const int ErrorMoreData = 234;
    const int MaxPreferredLength = -1;
    const int ShareTypeDisk = 0;
    const uint ShareTypeSpecial = 0x80000000;
    const uint ShareTypeTemporary = 0x40000000;

    public static NetworkShareEnumeration EnumerateShares(string? serverOrPath)
    {
        string server = NormalizeServer(serverOrPath);
        if (server.Length == 0)
            return new NetworkShareEnumeration([], Awaf.Core.Loc.T("网络路径格式无效：缺少服务器名称。"), 87);
        if (!OperatingSystem.IsWindows())
            return new NetworkShareEnumeration([], Awaf.Core.Loc.T("仅 Windows 支持浏览网络共享。"), 50);
        return EnumerateWindows(server);
    }

    static string NormalizeServer(string? input)
    {
        string text = (input ?? "").Trim().Trim('"').Trim();
        if (text.Length == 0) return "";
        if (UncPath.IsServerRoot(text, out string server)) return server;
        if (UncPath.TryParse(text, out server, out _, out _)) return server;
        return text.Trim('\\', '/');
    }

    static NetworkShareEnumeration EnumerateWindows(string server)
    {
        var shares = new List<NetworkShare>();
        int resume = 0;
        while (true)
        {
            int result = NetShareEnum(@"\\" + server, 1, out IntPtr buffer, MaxPreferredLength, out int entriesRead, out _, ref resume);
            try
            {
                if (result != ErrorSuccess && result != ErrorMoreData)
                    return new NetworkShareEnumeration(shares, FriendlyError(result, server), result);
                if (buffer != IntPtr.Zero && entriesRead > 0)
                {
                    int stride = Marshal.SizeOf<ShareInfo1>();
                    for (int i = 0; i < entriesRead; i++)
                    {
                        IntPtr entryPtr = IntPtr.Add(buffer, i * stride);
                        var info = Marshal.PtrToStructure<ShareInfo1>(entryPtr);
                        string name = Marshal.PtrToStringUni(info.Name) ?? "";
                        if (name.Length == 0) continue;
                        uint kind = info.Type & 0xFFFF;
                        if (kind != ShareTypeDisk) continue;
                        bool temporary = (info.Type & ShareTypeTemporary) != 0;
                        if (temporary) continue;
                        bool special = (info.Type & ShareTypeSpecial) != 0 || name.EndsWith('$');
                        string comment = Marshal.PtrToStringUni(info.Remark) ?? "";
                        shares.Add(new NetworkShare(name, UncPath.ShareRoot(server, name), comment, special));
                    }
                }
                if (result != ErrorMoreData) break;
                if (entriesRead <= 0) break;
            }
            finally
            {
                if (buffer != IntPtr.Zero) NetApiBufferFree(buffer);
            }
        }
        shares.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        return new NetworkShareEnumeration(shares, null, 0);
    }

    static string FriendlyError(int code, string server) => code switch
    {
        5 => Awaf.Core.Loc.T($"无法访问 \\\\{server}：没有权限查看网络共享（拒绝访问）。"),
        53 or 67 or 1231 or 1232 => Awaf.Core.Loc.T($"找不到网络路径 \\\\{server}。请检查服务器名称、网络连接或 VPN。"),
        1219 or 1326 => Awaf.Core.Loc.T($"无法连接 \\\\{server}：网络凭据冲突或用户名密码不被接受。"),
        1222 or 1722 or 1723 => Awaf.Core.Loc.T($"无法连接 \\\\{server}：RPC 服务不可用或无法访问。"),
        123 or 87 or 124 => Awaf.Core.Loc.T($"服务器名称 \\\\{server} 格式无效。"),
        _ => Awaf.Core.Loc.T($"无法连接网络共享 \\\\{server}（错误 {code.ToString(System.Globalization.CultureInfo.InvariantCulture)}）。"),
    };

    [StructLayout(LayoutKind.Sequential)]
    struct ShareInfo1
    {
        public IntPtr Name;
        public uint Type;
        public IntPtr Remark;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int NetShareEnum(
        string serverName,
        int level,
        out IntPtr buffer,
        int preferredMaximumLength,
        out int entriesRead,
        out int totalEntries,
        ref int resumeHandle);

    [DllImport("netapi32.dll")]
    static extern int NetApiBufferFree(IntPtr buffer);
}
