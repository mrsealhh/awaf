namespace Awaf.Core;

/// <summary>
/// Permission policy for MCP write operations.
/// Read tools keep their existing permissions; every mutating tool must pass <see cref="TryAuthorizeWrite"/>.
/// Effective policy precedence for a session:
/// (1) a matching per-client rule (<see cref="McpServerOptions.ClientPolicies"/>) replaces AllowWrite,
/// AllowPermanentDelete and (when its AllowedRoots list is non-empty) the global AllowedRoots; an empty rule root
/// list inherits the global roots. Rules are matched against <c>clientInfo.name</c> first and then the parent
/// process name; within one identity an exact (wildcard-free) case-insensitive match always beats wildcard matches,
/// and more specific wildcard patterns (more literal characters) beat broader ones, ties keeping rule order.
/// (2) with no matching rule, the global options apply unchanged.
/// (3) protected locations, drive-root guards and 8 MiB content limits are always enforced regardless of any rule.
/// Protected locations (always denied for writes): Windows directory, Program Files / Program Files (x86) /
/// ProgramW6432, directories containing "$Recycle.Bin" or "System Volume Information", Awaf roaming data
/// (%APPDATA%\Awaf), Awaf local data (%LOCALAPPDATA%\Awaf, including updates and the agent ledger) and the
/// running Awaf executable directory. ProgramData is not protected by default.
/// </summary>
public sealed class McpPolicy
{
    public const int MaxAllowedRoots = 32;

    public McpPolicy(McpServerOptions options)
        : this(options, options?.AllowWrite ?? false, options?.AllowPermanentDelete ?? false, NormalizeRoots(options?.AllowedRoots), null)
    {
    }

    McpPolicy(McpServerOptions options, bool allowWrite, bool allowPermanentDelete, IReadOnlyList<string> roots, string? matchedPattern)
    {
        Options = options;
        AllowWrite = allowWrite;
        AllowPermanentDelete = allowPermanentDelete;
        AllowedRoots = roots;
        MatchedClientPattern = matchedPattern;
    }

    static IReadOnlyList<string> NormalizeRoots(IEnumerable<string?>? raw)
    {
        var roots = new List<string>();
        if (raw is null) return roots;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? rawRoot in raw)
        {
            string candidate = (rawRoot ?? "").Trim().Trim('"').Trim();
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
        return roots;
    }

    public static McpPolicy ReadOnly { get; } = new(new McpServerOptions());

    public bool AllowWrite { get; }
    public bool AllowPermanentDelete { get; }
    public IReadOnlyList<string> AllowedRoots { get; }
    /// <summary>The per-client rule pattern that produced this policy, or null when global defaults applied.</summary>
    public string? MatchedClientPattern { get; }
    internal McpServerOptions? Options { get; }

    static readonly Lazy<string[]> s_protectedRoots = new(BuildProtectedRoots, LazyThreadSafetyMode.ExecutionAndPublication);

    public static McpPolicy FromOptions(McpServerOptions options) => new(options);

    /// <summary>
    /// Resolves the effective policy for one MCP session identity. See the type remarks for the exact
    /// precedence between per-client rules and global options.
    /// </summary>
    public static McpPolicy ForClient(McpServerOptions options, string? clientName, string? parentProcessName)
    {
        options ??= new McpServerOptions();
        McpClientPolicy? matched = MatchClientPolicy(options.ClientPolicies, clientName, parentProcessName);
        if (matched is null) return new McpPolicy(options);
        IReadOnlyList<string> roots = matched.AllowedRoots is { Count: > 0 }
            ? NormalizeRoots(matched.AllowedRoots)
            : NormalizeRoots(options.AllowedRoots);
        return new McpPolicy(options, matched.AllowWrite, matched.AllowPermanentDelete, roots, matched.ClientPattern);
    }

    static McpClientPolicy? MatchClientPolicy(IReadOnlyList<McpClientPolicy>? rules, string? clientName, string? parentProcessName)
    {
        if (rules is null || rules.Count == 0) return null;
        List<McpClientPolicy> normalized = AwafSettings.NormalizeMcpClientPolicies(rules);
        if (normalized.Count == 0) return null;
        string?[] identities = [CleanIdentity(clientName), CleanIdentity(parentProcessName)];
        foreach (string? identity in identities)
        {
            if (identity is null) continue;
            McpClientPolicy? best = null;
            bool bestExact = false;
            int bestLiteral = -1;
            foreach (McpClientPolicy rule in normalized)
            {
                if (!McpClientPolicy.MatchesPattern(rule.ClientPattern, identity)) continue;
                bool exact = McpClientPolicy.IsExactPattern(rule.ClientPattern);
                int literal = McpClientPolicy.LiteralCount(rule.ClientPattern);
                if (best is null || (exact && !bestExact) || (exact == bestExact && literal > bestLiteral))
                {
                    best = rule;
                    bestExact = exact;
                    bestLiteral = literal;
                    if (exact) break;
                }
            }
            if (best is not null) return best;
        }
        return null;
    }

    static string? CleanIdentity(string? raw)
    {
        string text = (raw ?? "").Trim();
        return text.Length == 0 ? null : text;
    }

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
            error = Awaf.Core.Loc.T("路径不能为空。");
            return false;
        }
        if (text.IndexOf('\0') >= 0)
        {
            error = Awaf.Core.Loc.T("路径包含无效字符。");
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
                error = Awaf.Core.Loc.T("必须使用完整的绝对本地路径。");
                return false;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = Awaf.Core.Loc.T("路径格式无效：") + ex.Message;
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
            error = Awaf.Core.Loc.T("必须使用完整的绝对本地路径。");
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
            error = Awaf.Core.Loc.T("不支持虚拟路径、压缩包内部路径或资源库路径。");
            return true;
        }
        if (Locations.IsArchive(path) || Locations.IsLibrary(path) || Locations.IsRecycle(path) || Locations.IsHome(path))
        {
            error = Awaf.Core.Loc.T("不支持虚拟路径、压缩包内部路径或资源库路径。");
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
            error = Awaf.Core.Loc.T("写操作未启用：请在设置中开启 MCP 写入（McpAllowWrite，或高级用法 --allow-write）。");
            blocked = true;
            return false;
        }
        if (!TryNormalizePath(raw, out full, out error))
            return false;
        if (IsProtectedPath(full))
        {
            error = Awaf.Core.Loc.T("拒绝写入受保护的系统或应用位置：") + full;
            blocked = true;
            return false;
        }
        if (AllowedRoots.Count > 0 && !IsUnderAllowedRoot(full))
        {
            error = Awaf.Core.Loc.T("路径不在允许写入的根目录（McpAllowedRoots）内：") + full;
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
