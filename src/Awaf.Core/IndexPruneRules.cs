using System.IO;

namespace Awaf.Core;

/// <summary>
/// Rules deciding which directories have their contents skipped while building a filename index.
/// <para>
/// The directory entry itself may still be indexed (so users can see and navigate to <c>node_modules</c> or
/// <c>bin</c>); callers apply these rules only when deciding whether to <em>descend</em> into a directory.
/// The root directory passed by the caller is never skipped, regardless of its name.
/// </para>
/// <para>
/// Default rules cover well-known system/virtual folders and generated development/dependency folders,
/// plus <c>bin</c> and <c>obj</c> only when the parent directory contains a sibling project/solution file
/// (<c>.csproj</c>, <c>.sln</c>, <c>.slnx</c>, <c>.fsproj</c>, <c>.vbproj</c>, <c>.vcxproj</c>, <c>.proj</c>).
/// <c>Recovery</c> is skipped only when it looks like the Windows recovery folder (direct child of a drive
/// root, or carrying the System/Hidden attribute) so a user folder with the same name is still walked.
/// </para>
/// <para>
/// Instances are immutable and safe to share across threads. Names are matched case-insensitively.
/// </para>
/// </summary>
public sealed class IndexPruneRules
{
    /// <summary>Environment variable read by <see cref="FromEnvironment"/>.</summary>
    public const string EnvironmentVariable = "AWAF_INDEX_PRUNE";

    static readonly char[] s_tokenSeparators = [';', ','];

    static readonly string[] s_defaultNames =
    [
        // System / virtual folders.
        "$Recycle.Bin",
        "System Volume Information",
        "$WinREAgent",
        "Recovery",
        "PerfLogs",
        // Dependency, VCS and build-tool output folders.
        "node_modules",
        "bower_components",
        ".git",
        ".hg",
        ".svn",
        "__pycache__",
        ".venv",
        "venv",
        "target",
        ".vs",
        ".idea",
        ".gradle",
        ".next",
        ".nuget",
        ".pytest_cache",
        ".mypy_cache",
        ".tox",
        ".terraform",
        ".dart_tool",
        ".cache",
    ];

    static readonly HashSet<string> s_projectExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".csproj", ".sln", ".slnx", ".fsproj", ".vbproj", ".vcxproj", ".proj",
    };

    readonly HashSet<string> _names;
    readonly bool _skipBinNearProject;
    readonly bool _skipObjNearProject;
    readonly string[] _namesView;

    IndexPruneRules(HashSet<string> names, bool skipBinNearProject, bool skipObjNearProject)
    {
        _names = names;
        _skipBinNearProject = skipBinNearProject;
        _skipObjNearProject = skipObjNearProject;
        _namesView = [.. names.OrderBy(static n => n, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Built-in rules, independent of environment variables.</summary>
    public static IndexPruneRules Default { get; } = new(new HashSet<string>(s_defaultNames, StringComparer.OrdinalIgnoreCase), skipBinNearProject: true, skipObjNearProject: true);

    /// <summary>Names of the unconditional skip rules in this instance (sorted; does not include conditional <c>bin</c>/<c>obj</c>).</summary>
    public IReadOnlyList<string> SkippedNames => _namesView;

    /// <summary>
    /// Creates rules from optional extra names. Each entry follows the same token syntax as
    /// <see cref="Parse"/> (<c>+name</c>/<c>name</c> adds, <c>-name</c> removes, <c>-*</c> clears defaults).
    /// </summary>
    public static IndexPruneRules Create(IEnumerable<string>? extraNames = null, bool includeDefaults = true)
    {
        var names = includeDefaults
            ? new HashSet<string>(s_defaultNames, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool skipBin = includeDefaults;
        bool skipObj = includeDefaults;
        if (extraNames is not null)
        {
            foreach (string? raw in extraNames)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                ApplyToken(raw.Trim(), names, ref skipBin, ref skipObj);
            }
        }
        return new IndexPruneRules(names, skipBin, skipObj);
    }

    /// <summary>
    /// Parses a rule specification (semicolon or comma separated). Tokens:
    /// <c>name</c> or <c>+name</c> add an extra skipped directory name,
    /// <c>-name</c> removes a default/extra name (re-enabling it),
    /// <c>-*</c> clears all defaults and disables the conditional <c>bin</c>/<c>obj</c> rule.
    /// <c>bin</c> and <c>obj</c> always use the sibling-project-file condition.
    /// </summary>
    public static IndexPruneRules Parse(string? spec, bool includeDefaults = true) =>
        Create(SplitTokens(spec), includeDefaults);

    /// <summary>Reads <see cref="EnvironmentVariable"/>; returns <see cref="Default"/> when unset or blank.</summary>
    public static IndexPruneRules FromEnvironment(bool includeDefaults = true)
    {
        string? spec = Environment.GetEnvironmentVariable(EnvironmentVariable);
        return string.IsNullOrWhiteSpace(spec) ? Default : Parse(spec, includeDefaults);
    }

    /// <summary>
    /// True when <paramref name="name"/> is unconditionally skipped by this instance's name rules
    /// (built-in defaults plus additions/removals). Conditional <c>bin</c>/<c>obj</c> rules return false here.
    /// </summary>
    public bool IsDefaultSkippedName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        return _names.Contains(name);
    }

    /// <summary>
    /// True when the contents of the directory should not be enumerated/indexed.
    /// <paramref name="isRoot"/> always wins and returns false. <paramref name="fullPath"/> is needed to apply
    /// the conditional <c>bin</c>/<c>obj</c> and <c>Recovery</c> checks; without it those names are never skipped
    /// (except <c>Recovery</c> queried by name only).
    /// </summary>
    public bool ShouldSkipDirectoryContents(string name, string? fullPath = null, bool isRoot = false) =>
        ShouldSkipDirectoryContents(name, fullPath, isRoot, 0);

    /// <summary>
    /// Attribute-aware overload for callers that already have the directory attributes (for example MFT/USN
    /// records), avoiding an extra file-system query for <c>Recovery</c>.
    /// </summary>
    public bool ShouldSkipDirectoryContents(string name, string? fullPath, bool isRoot, FileAttributes attributes)
    {
        if (isRoot) return false;
        if (string.IsNullOrEmpty(name)) return false;
        if (name is "." or "..") return false;

        if (name.Equals("bin", StringComparison.OrdinalIgnoreCase))
            return _skipBinNearProject && fullPath is not null && HasSiblingProjectFile(fullPath);
        if (name.Equals("obj", StringComparison.OrdinalIgnoreCase))
            return _skipObjNearProject && fullPath is not null && HasSiblingProjectFile(fullPath);

        if (name.Equals("Recovery", StringComparison.OrdinalIgnoreCase))
        {
            if (!_names.Contains("Recovery")) return false;
            if (fullPath is null) return true;
            if ((attributes & (FileAttributes.System | FileAttributes.Hidden)) != 0) return true;
            return IsDriveRootChild(fullPath);
        }

        return _names.Contains(name);
    }

    static void ApplyToken(string token, HashSet<string> names, ref bool skipBin, ref bool skipObj)
    {
        if (token.Length == 0) return;
        if (token == "-*")
        {
            names.Clear();
            skipBin = false;
            skipObj = false;
            return;
        }
        if (token[0] == '-')
        {
            string name = token[1..].Trim();
            if (name.Length == 0) return;
            if (name.Equals("bin", StringComparison.OrdinalIgnoreCase)) { skipBin = false; return; }
            if (name.Equals("obj", StringComparison.OrdinalIgnoreCase)) { skipObj = false; return; }
            names.Remove(name);
            return;
        }
        string added = token[0] == '+' ? token[1..].Trim() : token;
        if (added.Length == 0) return;
        if (added.Equals("bin", StringComparison.OrdinalIgnoreCase)) { skipBin = true; return; }
        if (added.Equals("obj", StringComparison.OrdinalIgnoreCase)) { skipObj = true; return; }
        names.Add(added);
    }

    static string[] SplitTokens(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return [];
        string[] parts = spec.Split(s_tokenSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts;
    }

    static bool HasSiblingProjectFile(string directoryPath)
    {
        string? parent;
        try { parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(directoryPath)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) return false;
        try
        {
            foreach (string file in Directory.EnumerateFiles(parent, "*", SearchOption.TopDirectoryOnly))
            {
                if (s_projectExtensions.Contains(Path.GetExtension(file))) return true;
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
        }
        return false;
    }

    static bool IsDriveRootChild(string fullPath)
    {
        try
        {
            string root = Path.GetPathRoot(fullPath) ?? "";
            if (root.Length == 0) return false;
            string trimmed = Path.TrimEndingDirectorySeparator(fullPath);
            string? parent = Path.GetDirectoryName(trimmed);
            if (string.IsNullOrEmpty(parent)) return false;
            return string.Equals(
                Path.TrimEndingDirectorySeparator(parent),
                Path.TrimEndingDirectorySeparator(root),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
