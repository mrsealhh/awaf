namespace Awaf.Core;

/// <summary>
/// Permission policy for MCP write operations.
/// Read tools keep their existing permissions; every mutating tool must pass <see cref="TryAuthorizeWrite"/>.
/// Protected locations (always denied for writes): Windows directory, Program Files / Program Files (x86) /
/// ProgramW6432, directories containing "$Recycle.Bin" or "System Volume Information", Awaf roaming data
/// (%APPDATA%\Awaf), Awaf local data (%LOCALAPPDATA%\Awaf, including updates and the agent ledger) and the
/// running Awaf executable directory. ProgramData is not protected by default.
/// </summary>
public sealed class McpPolicy
{
    public const int MaxAllowedRoots = 32;

    public McpPolicy(McpServerOptions options)
    {
        AllowWrite = options.AllowWrite;
        AllowPermanentDelete = options.AllowPermanentDelete;
        var roots = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in options.AllowedRoots ?? [])
        {
            string candidate = (raw ?? "").Trim().Trim('"').Trim();
            if (candidate.Length == 0) continue;
            string normalized;
            if (Path.IsPathFullyQualified(candidate) && PathUtil.TryNormalize(candidate, null, out string full, out _))
                normalized = full;
            else
                normalized = candidate;
            if (!seen.Add(normalized)) continue;
            roots.Add(normalized);
            if (roots.Count >= MaxAllowedRoots) break;
        }
        AllowedRoots = roots;
    }

    public static McpPolicy ReadOnly { get; } = new(new McpServerOptions());

    public bool AllowWrite { get; }
    public bool AllowPermanentDelete { get; }
    public IReadOnlyList<string> AllowedRoots { get; }

    static readonly Lazy<string[]> s_protectedRoots = new(BuildProtectedRoots, LazyThreadSafetyMode.ExecutionAndPublication);

    public static McpPolicy FromOptions(McpServerOptions options) => new(options);

    /// <summary>
    /// Validates that <paramref name="raw"/> is a fully-qualified local path and not a virtual, archive,
    /// recycle, library or home pseudo path. Returns the normalized full path on success.
    /// </summary>
    public bool TryNormalizePath(string? raw, out string full, out string error)
    {
        full = "";
        error = "";
        string text = (raw ?? "").Trim().Trim('"').Trim();
        if (text.Length == 0)
        {
            error = "路径不能为空。";
            return false;
        }
        if (text.IndexOf('\0') >= 0)
        {
            error = "路径包含无效字符。";
            return false;
        }
        if (IsVirtualOrSpecialLocation(text, out string specialError))
        {
            error = specialError;
            return false;
        }
        try
        {
            if (!Path.IsPathFullyQualified(text))
            {
                error = "必须使用完整的绝对本地路径。";
                return false;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "路径格式无效：" + ex.Message;
            return false;
        }
        if (!PathUtil.TryNormalize(text, null, out string normalized, out error))
            return false;
        if (IsVirtualOrSpecialLocation(normalized, out specialError))
        {
            error = specialError;
            return false;
        }
        if (!Path.IsPathFullyQualified(normalized))
        {
            error = "必须使用完整的绝对本地路径。";
            return false;
        }
        full = normalized;
        return true;
    }

    static bool IsVirtualOrSpecialLocation(string path, out string error)
    {
        error = "";
        if (path.StartsWith("awaf://", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("::", StringComparison.Ordinal))
        {
            error = "不支持虚拟路径、压缩包内部路径或资源库路径。";
            return true;
        }
        if (Locations.IsArchive(path) || Locations.IsLibrary(path) || Locations.IsRecycle(path) || Locations.IsHome(path))
        {
            error = "不支持虚拟路径、压缩包内部路径或资源库路径。";
            return true;
        }
        return false;
    }

    /// <summary>
    /// Checks whether a write operation at <paramref name="raw"/> is allowed.
    /// <paramref name="blocked"/> is true for policy refusals (write disabled, protected path, outside allowed roots);
    /// false for malformed/non-local path input.
    /// </summary>
    public bool TryAuthorizeWrite(string? raw, out string full, out string error, out bool blocked)
    {
        full = "";
        error = "";
        blocked = false;
        if (!AllowWrite)
        {
            error = "写操作未启用：请在设置中开启 MCP 写入（McpAllowWrite，或高级用法 --allow-write）。";
            blocked = true;
            return false;
        }
        if (!TryNormalizePath(raw, out full, out error))
            return false;
        if (IsProtectedPath(full))
        {
            error = "拒绝写入受保护的系统或应用位置：" + full;
            blocked = true;
            return false;
        }
        if (AllowedRoots.Count > 0 && !IsUnderAllowedRoot(full))
        {
            error = "路径不在允许写入的根目录（McpAllowedRoots）内：" + full;
            blocked = true;
            return false;
        }
        return true;
    }

    public bool IsUnderAllowedRoot(string fullPath)
    {
        foreach (string root in AllowedRoots)
        {
            if (PathUtil.IsSameOrDescendant(fullPath, root)) return true;
        }
        return false;
    }

    public static bool IsProtectedPath(string fullPath)
    {
        try
        {
            if (!Path.IsPathFullyQualified(fullPath)) return false;
            foreach (string root in s_protectedRoots.Value)
            {
                if (root.Length > 0 && PathUtil.IsSameOrDescendant(fullPath, root)) return true;
            }
            foreach (string segment in fullPath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (segment.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) ||
                    segment.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
        catch
        {
            // Fail closed when a path cannot be inspected.
            return true;
        }
    }

    static string[] BuildProtectedRoots()
    {
        var roots = new List<string>();
        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                if (PathUtil.TryNormalize(path, null, out string full, out _)) roots.Add(full);
            }
            catch
            {
                // Ignore malformed environment-derived roots.
            }
        }

        Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        Add(Environment.GetEnvironmentVariable("ProgramW6432"));
        Add(AppPaths.DataDirectory);
        try
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
            if (!string.IsNullOrWhiteSpace(local)) Add(Path.Combine(local, "Awaf"));
        }
        catch
        {
            // LocalApplicationData unavailable.
        }
        Add(UpdateInstaller.UpdateDirectory);
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe)) Add(Path.GetDirectoryName(exe));
            Add(AppContext.BaseDirectory);
        }
        catch
        {
            // Process path unavailable.
        }
        return roots.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
