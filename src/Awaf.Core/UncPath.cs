using System.Globalization;

namespace Awaf.Core;

/// <summary>
/// Parsing and normalization helpers for Windows UNC paths (<c>\\server</c>, <c>\\server\share</c>,
/// <c>\\server\share\folder</c>). Server-root paths (no share) are treated as a navigable location that
/// lists the SMB shares published by the server.
/// </summary>
public static class UncPath
{
    const string Prefix = @"\\";

    /// <summary>True when the raw input looks like a UNC path (backslash or forward-slash leading pair).</summary>
    public static bool LooksLikeUnc(string? input)
    {
        string text = (input ?? "").Trim().Trim('"').Trim();
        return text.StartsWith(@"\\", StringComparison.Ordinal) || text.StartsWith("//", StringComparison.Ordinal);
    }

    /// <summary>
    /// Normalizes a UNC path into canonical backslash form. Returns false with a friendly error for
    /// malformed server/share names. Server roots normalize to <c>\\server</c>; share roots keep their share
    /// and drop any trailing separator.
    /// </summary>
    public static bool TryNormalize(string? input, out string normalized, out string error)
    {
        normalized = "";
        error = "";
        string text = (input ?? "").Trim().Trim('"').Trim();
        if (text.Length == 0)
        {
            error = Awaf.Core.Loc.T("请输入网络路径，例如 \\\\server\\share。");
            return false;
        }
        if (text.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            text = @"\\" + text[8..];
        if (!(text.StartsWith(@"\\", StringComparison.Ordinal) || text.StartsWith("//", StringComparison.Ordinal)))
        {
            error = Awaf.Core.Loc.T("网络路径必须以 \\\\ 开头。");
            return false;
        }
        text = text.Replace('/', '\\');
        string rest = text[2..];
        while (rest.Contains(@"\\", StringComparison.Ordinal))
            rest = rest.Replace(@"\\", @"\", StringComparison.Ordinal);
        rest = rest.TrimEnd('\\');
        string[] parts = rest.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !IsValidName(parts[0]))
        {
            error = Awaf.Core.Loc.T("网络路径格式无效：缺少服务器名称。");
            return false;
        }
        if (parts.Length >= 2 && !IsValidName(parts[1]))
        {
            error = Awaf.Core.Loc.T("网络路径格式无效：共享名称包含非法字符。");
            return false;
        }
        for (int i = 2; i < parts.Length; i++)
        {
            if (!IsValidSegment(parts[i]))
            {
                error = Awaf.Core.Loc.T("网络路径格式无效：文件夹名称包含非法字符。");
                return false;
            }
        }
        normalized = @"\\" + string.Join('\\', parts);
        return true;
    }

    /// <summary>Parses a normalized UNC path into server, optional share and remaining folder segments.</summary>
    public static bool TryParse(string? path, out string server, out string share, out string[] segments)
    {
        server = "";
        share = "";
        segments = [];
        if (string.IsNullOrWhiteSpace(path) || !LooksLikeUnc(path)) return false;
        string text = path.Trim().Replace('/', '\\');
        string rootPrefix = @"\\?\UNC\";
        if (text.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) text = @"\\" + text[rootPrefix.Length..];
        if (!text.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        string[] parts = text[2..].TrimEnd('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !IsValidName(parts[0])) return false;
        server = parts[0];
        if (parts.Length >= 2)
        {
            if (!IsValidName(parts[1])) return false;
            share = parts[1];
        }
        if (parts.Length > 2) segments = parts[2..];
        return true;
    }

    /// <summary>True when the path is a bare UNC server root such as <c>\\server</c> without a share.</summary>
    public static bool IsServerRoot(string? path, out string server)
    {
        server = "";
        if (!TryParse(path, out string parsedServer, out string share, out string[] segments)) return false;
        if (share.Length > 0 || segments.Length > 0) return false;
        server = parsedServer;
        return true;
    }

    public static bool IsServerRoot(string? path) => IsServerRoot(path, out _);

    public static bool IsShareRoot(string? path)
    {
        if (!TryParse(path, out _, out string share, out string[] segments)) return false;
        return share.Length > 0 && segments.Length == 0;
    }

    public static bool IsUnc(string? path) => TryParse(path, out _, out _, out _);

    public static string ServerRoot(string server) => @"\\" + server;

    public static string ShareRoot(string server, string share) => @"\\" + server + "\\" + share;

    public static string SharePath(string server, string share) => ShareRoot(server, share);

    static bool IsValidName(string value)
    {
        if (value.Length == 0 || value is "." or "..") return false;
        foreach (char c in value)
        {
            if (c is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' or '\0') return false;
            if (char.IsControl(c)) return false;
        }
        return true;
    }

    static bool IsValidSegment(string value)
    {
        if (value.Length == 0 || value is "." or "..") return false;
        foreach (char c in value)
        {
            if (c is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' or '\0') return false;
            if (char.IsControl(c)) return false;
        }
        return true;
    }
}
