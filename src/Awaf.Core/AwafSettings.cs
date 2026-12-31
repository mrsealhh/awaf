using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Awaf.Core;

/// <summary>Validation and normalization for Theme Studio personalization values.</summary>
public static class ThemeSettingValues
{
    public const double MinGlassOpacity = 0.60;
    public const double MaxGlassOpacity = 1.00;
    public const double DefaultGlassOpacity = 0.85;
    public const double MinBackdropOpacity = 0.05;
    public const double MaxBackdropOpacity = 0.60;
    public const double DefaultBackdropOpacity = 0.28;
    public const double MinPreviewPaneWidth = 220;
    public const double MaxPreviewPaneWidth = 640;
    public const double DefaultPreviewPaneWidth = 318;
    public const bool DefaultSolidMode = true;

    public static readonly string[] PresetIds = ["classic", "midnight", "forest", "sunset", "mono", "minimal"];
    public static readonly string[] DensityIds = ["comfortable", "compact"];

    /// <summary>Solid color mode is the memory-friendly default flat appearance; explicit saved false values are preserved.</summary>
    public static bool NormalizeSolidMode(bool solid) => solid;

    public static string NormalizePreset(string? preset)
    {
        string value = (preset ?? "").Trim().ToLowerInvariant();
        return Array.IndexOf(PresetIds, value) >= 0 ? value : "classic";
    }

    public static string NormalizeDensity(string? density)
    {
        string value = (density ?? "").Trim().ToLowerInvariant();
        return value == "compact" ? "compact" : "comfortable";
    }

    public static double NormalizeGlassOpacity(double opacity)
    {
        if (double.IsNaN(opacity) || double.IsInfinity(opacity)) return DefaultGlassOpacity;
        return Math.Round(Math.Clamp(opacity, MinGlassOpacity, MaxGlassOpacity), 2);
    }

    public static double NormalizeBackdropOpacity(double opacity)
    {
        if (double.IsNaN(opacity) || double.IsInfinity(opacity)) return DefaultBackdropOpacity;
        return Math.Round(Math.Clamp(opacity, MinBackdropOpacity, MaxBackdropOpacity), 2);
    }

    public static double NormalizePreviewPaneWidth(double width)
    {
        if (double.IsNaN(width) || double.IsInfinity(width) || width <= 0) return DefaultPreviewPaneWidth;
        return Math.Round(Math.Clamp(width, MinPreviewPaneWidth, MaxPreviewPaneWidth));
    }

    /// <summary>Trims quotes, expands ~ / environment variables and resolves a full path; returns empty for blank or malformed input.</summary>
    public static string NormalizeBackdropPath(string? raw)
    {
        string text = (raw ?? "").Trim().Trim('"').Trim();
        if (text.Length == 0 || text.IndexOf('\0') >= 0) return "";
        return PathUtil.TryNormalize(text, null, out string full, out _) ? full : "";
    }

    /// <summary>Accepts #RRGGBB (or RRGGBB) and returns lowercase #rrggbb, or empty when invalid.</summary>
    public static string NormalizeHexColor(string? raw)
    {
        string value = (raw ?? "").Trim();
        if (value.StartsWith('#')) value = value[1..];
        if (value.Length != 6) return "";
        foreach (char c in value)
        {
            bool hex = c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';
            if (!hex) return "";
        }
        return "#" + value.ToLowerInvariant();
    }

    public static bool TryNormalizeHexColor(string? raw, out string normalized)
    {
        normalized = NormalizeHexColor(raw);
        return normalized.Length == 7;
    }
}

public sealed record SavedTab(string Path, bool Pinned = false, string? Title = null);

/// <summary>
/// Single source of truth for content-search include/exclude glob pattern parsing: comma/semicolon/whitespace
/// separated tokens, control-char stripping, quote trimming, backslash/"./" normalization, case-insensitive
/// de-duplication and bounded pattern count/length/input size.
/// </summary>
public static class ContentGlobRules
{
    public const int MaxGlobPatterns = 32;
    public const int MaxGlobLength = 80;
    public const int MaxGlobInputLength = 512;

    /// <summary>Parses and sanitizes glob patterns, deduplicating and capping at <see cref="MaxGlobPatterns"/>.</summary>
    public static IReadOnlyList<string> Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<string>();
        var patterns = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int start = -1;
        for (int i = 0; i <= raw.Length; i++)
        {
            char c = i < raw.Length ? raw[i] : ',';
            bool separator = i == raw.Length || c == ',' || c == ';' || char.IsWhiteSpace(c);
            if (!separator)
            {
                if (start < 0) start = i;
                continue;
            }
            if (start < 0) continue;
            string token = raw[start..i];
            start = -1;
            var clean = new StringBuilder(token.Length + 1);
            foreach (char ch in token)
                if (!char.IsControl(ch)) clean.Append(ch);
            token = clean.ToString().Trim();
            if (token.Length >= 2 &&
                ((token[0] == '"' && token[^1] == '"') || (token[0] == '\'' && token[^1] == '\'')))
                token = token[1..^1].Trim();
            if (token.Length == 0) continue;
            bool negate = token[0] == '!';
            if (negate) token = token[1..].Trim();
            if (token.Length == 0) continue;
            token = token.Replace('\\', '/');
            if (token.StartsWith("./", StringComparison.Ordinal)) token = token[2..];
            if (token.Length == 0) continue;
            if (token.Length > MaxGlobLength) token = token[..MaxGlobLength];
            string pattern = negate ? "!" + token : token;
            if (!seen.Add(pattern)) continue;
            patterns.Add(pattern);
            if (patterns.Count >= MaxGlobPatterns) break;
        }
        return patterns.Count == 0 ? Array.Empty<string>() : patterns.ToArray();
    }

    /// <summary>
    /// Parses, sanitizes and re-joins glob patterns into a canonical bounded string (input capped at
    /// <see cref="MaxGlobInputLength"/> chars, max <see cref="MaxGlobPatterns"/> patterns, ", " separated).
    /// </summary>
    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string text = raw.Length > MaxGlobInputLength ? raw[..MaxGlobInputLength] : raw;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            IReadOnlyList<string> patterns = Parse(text);
            if (patterns.Count == 0) return "";
            string joined = string.Join(", ", patterns);
            if (joined.Length <= MaxGlobInputLength) return joined;
            text = joined[..MaxGlobInputLength];
        }
        return string.Join(", ", Parse(text));
    }
}

/// <summary>A persisted quick-search preset (name or content mode, plus optional content advanced options).</summary>
public sealed class SavedSearch
{
    public const int DefaultContentMaxHitsPerFile = 1;
    public const int MinContentMaxHitsPerFile = 1;
    public const int MaxContentMaxHitsPerFile = 20;
    public const int MaxContentContextLines = 3;

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Query { get; set; } = "";
    /// <summary>Either <c>"name"</c> (filename quick search) or <c>"content"</c> (file content search).</summary>
    public string Mode { get; set; } = "name";

    // Additive content-mode advanced options; legacy JSON without these fields defaults to the classic behavior.
    public bool ContentRegex { get; set; }
    public bool ContentCaseSensitive { get; set; }
    public bool ContentFixed { get; set; }
    public int ContentContextLines { get; set; }
    public string ContentGlobs { get; set; } = "";
    public int ContentMaxHitsPerFile { get; set; } = DefaultContentMaxHitsPerFile;

    public SavedSearch() { }

    public SavedSearch(string id, string name, string query, string mode = "name")
    {
        Id = id;
        Name = name;
        Query = query;
        Mode = mode;
    }

    public bool IsContentMode => string.Equals(Mode, "content", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when any content advanced option differs from its classic default.</summary>
    public bool HasContentAdvancedOptions =>
        ContentRegex || ContentCaseSensitive || ContentFixed ||
        ContentContextLines > 0 || !string.IsNullOrWhiteSpace(ContentGlobs) ||
        ContentMaxHitsPerFile > DefaultContentMaxHitsPerFile;

    /// <summary>Short human-readable summary of this preset's content advanced options (empty for defaults/name presets).</summary>
    public string ContentOptionsSummary
    {
        get
        {
            if (!IsContentMode) return "";
            var parts = new List<string>();
            if (ContentFixed && ContentRegex) parts.Add(Awaf.Core.Loc.T("固定字符串（优先于正则）"));
            else if (ContentFixed) parts.Add(Awaf.Core.Loc.T("固定字符串"));
            else if (ContentRegex) parts.Add(Awaf.Core.Loc.T("正则"));
            if (ContentCaseSensitive) parts.Add(Awaf.Core.Loc.T("区分大小写"));
            int context = Math.Clamp(ContentContextLines, 0, MaxContentContextLines);
            if (context > 0) parts.Add(Awaf.Core.Loc.T($"上下文 {context} 行"));
            int globCount = ContentGlobRules.Parse(ContentGlobs).Count;
            if (globCount > 0) parts.Add(Awaf.Core.Loc.T($"Glob {globCount} 条"));
            int maxHits = Math.Clamp(ContentMaxHitsPerFile <= 0 ? DefaultContentMaxHitsPerFile : ContentMaxHitsPerFile,
                MinContentMaxHitsPerFile, MaxContentMaxHitsPerFile);
            if (maxHits > DefaultContentMaxHitsPerFile) parts.Add(Awaf.Core.Loc.T($"每文件 {maxHits} 条"));
            return parts.Count == 0 ? "" : string.Join(" · ", parts);
        }
    }

    public SavedSearch Copy() => new()
    {
        Id = Id,
        Name = Name,
        Query = Query,
        Mode = Mode,
        ContentRegex = ContentRegex,
        ContentCaseSensitive = ContentCaseSensitive,
        ContentFixed = ContentFixed,
        ContentContextLines = ContentContextLines,
        ContentGlobs = ContentGlobs,
        ContentMaxHitsPerFile = ContentMaxHitsPerFile,
    };
}

public sealed class FolderViewPreference
{
    public string View { get; set; } = "details";
    public string SortColumn { get; set; } = "Name";
    public bool SortDescending { get; set; }

    public FolderViewPreference Copy() => new() { View = View, SortColumn = SortColumn, SortDescending = SortDescending };
}

/// <summary>
/// Per-AI-client MCP permission override. <see cref="ClientPattern"/> is matched case-insensitively against the
/// MCP session's <c>clientInfo.name</c> first and then its parent process name; '*' matches any sequence
/// (exact match without '*' always wins over wildcard matches for the same identity).
/// When a rule matches, <see cref="AllowWrite"/> and <see cref="AllowPermanentDelete"/> replace the global
/// defaults for that session, and a non-empty <see cref="AllowedRoots"/> replaces the global allowed roots
/// (an empty list inherits the global allowed roots). Protected system/application paths, drive-root guards,
/// 8 MiB content limits and confirm requirements are always enforced regardless of any rule.
/// </summary>
public sealed class McpClientPolicy
{
    public string ClientPattern { get; set; } = "";
    public bool AllowWrite { get; set; }
    public bool AllowPermanentDelete { get; set; }
    public List<string> AllowedRoots { get; set; } = [];

    public McpClientPolicy Copy() => new()
    {
        ClientPattern = ClientPattern,
        AllowWrite = AllowWrite,
        AllowPermanentDelete = AllowPermanentDelete,
        AllowedRoots = AllowedRoots is null ? [] : [.. AllowedRoots],
    };

    /// <summary>Case-insensitive wildcard match where '*' matches any sequence (including empty).</summary>
    public static bool MatchesPattern(string? pattern, string? clientName)
    {
        string p = (pattern ?? "").Trim();
        string s = (clientName ?? "").Trim();
        if (p.Length == 0 || s.Length == 0) return false;
        int pi = 0, si = 0, star = -1, match = 0;
        while (si < s.Length)
        {
            if (pi < p.Length && p[pi] == '*')
            {
                star = pi++;
                match = si;
            }
            else if (pi < p.Length && char.ToLowerInvariant(p[pi]) == char.ToLowerInvariant(s[si]))
            {
                pi++;
                si++;
            }
            else if (star >= 0)
            {
                pi = star + 1;
                si = ++match;
            }
            else
            {
                return false;
            }
        }
        while (pi < p.Length && p[pi] == '*') pi++;
        return pi == p.Length;
    }

    /// <summary>True when the pattern has no '*' wildcard (an exact, case-insensitive match).</summary>
    public static bool IsExactPattern(string? pattern) => (pattern ?? "").IndexOf('*') < 0;

    /// <summary>Number of literal (non-'*') characters; used to rank wildcard specificity.</summary>
    public static int LiteralCount(string? pattern)
    {
        int count = 0;
        foreach (char c in pattern ?? "") if (c != '*') count++;
        return count;
    }
}

public sealed partial class AwafSettings
{
    public int SchemaVersion { get; set; } = 1;
    public int ShortcutConfigVersion { get; set; } = ShortcutCatalog.ConfigVersion;
    /// <summary>UI language preference: "auto" (follow Windows display language), "zh" or "en".</summary>
    public string UiLanguage { get; set; } = "auto";
    public Dictionary<string, string> ShortcutOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool IsLight { get; set; }
    public string Accent { get; set; } = "aurora";
    public string ThemePreset { get; set; } = "classic";
    public bool SolidMode { get; set; } = ThemeSettingValues.DefaultSolidMode;
    public string AccentCustom { get; set; } = "";
    public double GlassOpacity { get; set; } = ThemeSettingValues.DefaultGlassOpacity;
    public string Density { get; set; } = "comfortable";
    public string BackdropImagePath { get; set; } = "";
    public double BackdropOpacity { get; set; } = ThemeSettingValues.DefaultBackdropOpacity;
    public bool ShowHidden { get; set; }
    public bool ShowExtensions { get; set; } = true;
    public bool FoldersFirst { get; set; } = true;
    public bool UseShellIcons { get; set; } = true;
    public bool ShowPreview { get; set; } = true;
    public double PreviewPaneWidth { get; set; } = ThemeSettingValues.DefaultPreviewPaneWidth;
    public bool ReduceMotion { get; set; }
    public bool RestoreSession { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;
    public bool KeepIndexResident { get; set; } = true;
    public bool UseEverythingEngine { get; set; }
    public string EverythingDllPath { get; set; } = "";
    public bool UseIndexService { get; set; } = true;
    public string? SkippedUpdateVersion { get; set; }
    public string DefaultView { get; set; } = "details";
    public string SortColumn { get; set; } = "Name";
    public bool SortDescending { get; set; }
    public bool SingleClickOpen { get; set; }
    /// <summary>When true (default) folder rows and properties compute recursive folder sizes in the background.</summary>
    public bool ComputeFolderSizes { get; set; } = true;
    public bool DualPane { get; set; }
    public string DualPaneSecondaryPath { get; set; } = "";
    public List<string> PinnedFavorites { get; set; } = [];
    public List<string> CollapsedSidebarSections { get; set; } = [];
    public List<string> RecentLocations { get; set; } = [];
    public List<string> RecentFiles { get; set; } = [];
    public List<SavedSearch> SavedSearches { get; set; } = [];
    public List<SavedTab> Tabs { get; set; } = [];
    public List<LibraryCollection> Libraries { get; set; } = LibraryCatalog.CreateDefaults();
    public Dictionary<string, FolderViewPreference> FolderViews { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int ActiveTab { get; set; }
    public string? LastFolder { get; set; }
    public bool McpAllowWrite { get; set; }
    public List<string> McpAllowedRoots { get; set; } = [];
    public bool McpAllowPermanentDelete { get; set; }
    public bool McpRequireApproval { get; set; }
    public bool McpAuditEnabled { get; set; } = true;
    public List<McpClientPolicy> McpClientPolicies { get; set; } = [];

    public const int MaxMcpAllowedRoots = 32;
    public const int MaxMcpClientPolicies = 32;
    public const int MaxMcpClientPatternLength = 96;
    public const int McpApprovalMaxPending = 32;
    public const int CurrentSchemaVersion = 1;
    public const int CurrentShortcutConfigVersion = ShortcutCatalog.ConfigVersion;
    public const int MaxShortcutOverrides = 64;
    public const int MaxFolderViews = 128;
    public const int MaxSavedSearches = 20;
    public const int MaxSavedSearchNameLength = 40;
    public const int MaxSavedSearchQueryLength = 200;

    /// <summary>Known collapsible sidebar section ids in display order.</summary>
    public static readonly string[] SidebarSectionIds = ["favorites", "recent", "libraries", "pinned", "drives", "tabs"];

    /// <summary>Returns the canonical lower-case section id, or null when unknown.</summary>
    public static string? NormalizeSidebarSectionId(string? sectionId)
    {
        string key = (sectionId ?? "").Trim().ToLowerInvariant();
        return Array.IndexOf(SidebarSectionIds, key) >= 0 ? key : null;
    }

    /// <summary>Normalizes persisted collapsed sidebar section ids: whitelisted, lower-case, de-duplicated and ordered.</summary>
    public static List<string> NormalizeCollapsedSidebarSections(IEnumerable<string?>? raw)
    {
        var result = new List<string>();
        if (raw is null) return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? item in raw)
        {
            string? key = NormalizeSidebarSectionId(item);
            if (key is not null) seen.Add(key);
        }
        foreach (string key in SidebarSectionIds)
            if (seen.Contains(key)) result.Add(key);
        return result;
    }

    public static string NormalizeSavedSearchMode(string? mode) =>
        string.Equals((mode ?? "").Trim(), "content", StringComparison.OrdinalIgnoreCase) ? "content" : "name";

    /// <summary>
    /// Normalizes saved search presets: trims, drops blank queries, clamps name (40) and query (200) lengths,
    /// normalizes mode to name/content, removes duplicate ids and duplicate (mode, query) pairs (first wins,
    /// regardless of options), fills missing ids/names deterministically, bounds content advanced options
    /// (context 0..3, max hits 1..20, globs normalized to max 32 patterns / 512 chars, name presets reset to
    /// defaults) and keeps at most <see cref="MaxSavedSearches"/> entries.
    /// </summary>
    public static List<SavedSearch> NormalizeSavedSearches(IEnumerable<SavedSearch?>? raw)
    {
        var result = new List<SavedSearch>();
        if (raw is null) return result;
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (SavedSearch? item in raw)
        {
            if (item is null) continue;
            string query = (item.Query ?? "").Trim();
            if (query.Length == 0) continue;
            if (query.Length > MaxSavedSearchQueryLength) query = query[..MaxSavedSearchQueryLength].TrimEnd();
            if (query.Length == 0) continue;
            string mode = NormalizeSavedSearchMode(item.Mode);
            string name = (item.Name ?? "").Trim();
            if (name.Length == 0) name = query;
            if (name.Length > MaxSavedSearchNameLength) name = name[..MaxSavedSearchNameLength].TrimEnd();
            if (name.Length == 0) name = query[..Math.Min(query.Length, MaxSavedSearchNameLength)].TrimEnd();
            string id = (item.Id ?? "").Trim();
            if (id.Length == 0) id = AutoSavedSearchId(query, mode);
            string key = mode + "\n" + query;
            if (!ids.Add(id) || !keys.Add(key)) continue;
            bool content = mode == "content";
            var saved = new SavedSearch(id, name, query, mode)
            {
                ContentRegex = content && item.ContentRegex,
                ContentCaseSensitive = content && item.ContentCaseSensitive,
                ContentFixed = content && item.ContentFixed,
                ContentContextLines = content ? Math.Clamp(item.ContentContextLines, 0, SavedSearch.MaxContentContextLines) : 0,
                ContentGlobs = content ? ContentGlobRules.Normalize(item.ContentGlobs) : "",
                ContentMaxHitsPerFile = content
                    ? Math.Clamp(item.ContentMaxHitsPerFile <= 0 ? SavedSearch.DefaultContentMaxHitsPerFile : item.ContentMaxHitsPerFile,
                        SavedSearch.MinContentMaxHitsPerFile, SavedSearch.MaxContentMaxHitsPerFile)
                    : SavedSearch.DefaultContentMaxHitsPerFile,
            };
            result.Add(saved);
            if (result.Count >= MaxSavedSearches) break;
        }
        return result;
    }

    static string AutoSavedSearchId(string query, string mode)
    {
        uint hash = 2166136261;
        foreach (char c in (mode + "\n" + query).ToLowerInvariant())
        {
            hash ^= c;
            hash *= 16777619;
        }
        return "auto-" + hash.ToString("x8", System.Globalization.CultureInfo.InvariantCulture);
    }

    public void Normalize()
    {
        if (SchemaVersion <= 0 || SchemaVersion > CurrentSchemaVersion) SchemaVersion = CurrentSchemaVersion;
        ShortcutConfigVersion = CurrentShortcutConfigVersion;
        ShortcutOverrides = ShortcutCatalog.NormalizeOverrides(ShortcutOverrides);
        if (string.IsNullOrWhiteSpace(Accent)) Accent = "aurora";
        ThemePreset = ThemeSettingValues.NormalizePreset(ThemePreset);
        SolidMode = ThemeSettingValues.NormalizeSolidMode(SolidMode);
        AccentCustom = ThemeSettingValues.NormalizeHexColor(AccentCustom);
        GlassOpacity = ThemeSettingValues.NormalizeGlassOpacity(GlassOpacity);
        Density = ThemeSettingValues.NormalizeDensity(Density);
        BackdropImagePath = ThemeSettingValues.NormalizeBackdropPath(BackdropImagePath);
        BackdropOpacity = ThemeSettingValues.NormalizeBackdropOpacity(BackdropOpacity);
        PreviewPaneWidth = ThemeSettingValues.NormalizePreviewPaneWidth(PreviewPaneWidth);
        if (DefaultView is not ("details" or "icons" or "list" or "photos" or "columns")) DefaultView = "details";
        if (SortColumn is not ("Name" or "Modified" or "Type" or "Size")) SortColumn = "Name";
        DualPaneSecondaryPath = (DualPaneSecondaryPath ?? "").Trim();
        PinnedFavorites ??= [];
        CollapsedSidebarSections = NormalizeCollapsedSidebarSections(CollapsedSidebarSections);
        RecentLocations ??= [];
        RecentFiles ??= [];
        SavedSearches = NormalizeSavedSearches(SavedSearches);
        Tabs ??= [];
        if (RecentLocations.Count > 16) RecentLocations.RemoveRange(16, RecentLocations.Count - 16);
        if (RecentFiles.Count > 12) RecentFiles.RemoveRange(12, RecentFiles.Count - 12);
        if (Tabs.Count > 24) Tabs.RemoveRange(24, Tabs.Count - 24);
        Libraries = LibraryCatalog.NormalizeCollections(Libraries);
        FolderViews ??= new(StringComparer.OrdinalIgnoreCase);
        // Rebuild case-insensitively, drop malformed entries and keep the most recent bounded set.
        var normalized = new Dictionary<string, FolderViewPreference>(StringComparer.OrdinalIgnoreCase);
        var keys = FolderViews.Keys.ToList();
        foreach (string rawKey in keys)
        {
            var pref = FolderViews[rawKey];
            if (pref is null || string.IsNullOrWhiteSpace(rawKey)) continue;
            string key = NormalizeFolderKey(rawKey);
            if (key.Length == 0) continue;
            string view = pref.View is "icons" or "list" or "photos" or "columns" ? pref.View : "details";
            string sort = pref.SortColumn is "Name" or "Modified" or "Type" or "Size" ? pref.SortColumn : "Name";
            normalized[key] = new FolderViewPreference { View = view, SortColumn = sort, SortDescending = pref.SortDescending };
        }
        if (normalized.Count > MaxFolderViews)
        {
            var bounded = new Dictionary<string, FolderViewPreference>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in normalized.Reverse().Take(MaxFolderViews).Reverse())
                bounded[pair.Key] = pair.Value;
            normalized = bounded;
        }
        FolderViews = normalized;
        McpAllowedRoots = NormalizeMcpAllowedRoots(McpAllowedRoots);
        McpClientPolicies = NormalizeMcpClientPolicies(McpClientPolicies);
        WindowPlacement = WindowPlacementRules.NormalizeForStorage(WindowPlacement);
    }

    /// <summary>
    /// Normalizes per-client MCP rules deterministically: trims patterns, drops blank/null entries, clamps
    /// pattern length to <see cref="MaxMcpClientPatternLength"/>, removes duplicate patterns (case-insensitive,
    /// first wins), normalizes/bounds allowed roots and keeps at most <see cref="MaxMcpClientPolicies"/> rules.
    /// </summary>
    public static List<McpClientPolicy> NormalizeMcpClientPolicies(IEnumerable<McpClientPolicy?>? raw)
    {
        var result = new List<McpClientPolicy>();
        if (raw is null) return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (McpClientPolicy? item in raw)
        {
            if (item is null) continue;
            string pattern = (item.ClientPattern ?? "").Trim();
            if (pattern.Length > MaxMcpClientPatternLength) pattern = pattern[..MaxMcpClientPatternLength].TrimEnd();
            if (pattern.Length == 0) continue;
            if (!seen.Add(pattern)) continue;
            result.Add(new McpClientPolicy
            {
                ClientPattern = pattern,
                AllowWrite = item.AllowWrite,
                AllowPermanentDelete = item.AllowPermanentDelete,
                AllowedRoots = NormalizeMcpAllowedRoots(item.AllowedRoots),
            });
            if (result.Count >= MaxMcpClientPolicies) break;
        }
        return result;
    }

    /// <summary>Trims MCP allowed roots, canonicalizes fully-qualified paths and keeps distinct entries (max 32).</summary>
    public static List<string> NormalizeMcpAllowedRoots(IEnumerable<string?>? raw)
    {
        var result = new List<string>();
        if (raw is null) return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? item in raw)
        {
            string text = (item ?? "").Trim().Trim('"').Trim();
            if (text.Length == 0) continue;
            string normalized = text;
            try
            {
                if (Path.IsPathFullyQualified(text) && PathUtil.TryNormalize(text, null, out string full, out _))
                    normalized = full;
            }
            catch
            {
                // Keep the trimmed raw value when canonicalization is not possible.
            }
            if (!seen.Add(normalized)) continue;
            result.Add(normalized);
            if (result.Count >= MaxMcpAllowedRoots) break;
        }
        return result;
    }

    public static string NormalizeFolderKey(string path)
    {
        string p = (path ?? "").Trim();
        if (p.Length == 0) return "";
        try { p = Path.GetFullPath(p); } catch { }
        // Preserve drive roots such as "C:\" while dropping trailing separators from normal folders.
        if (p.Length > 3) p = p.TrimEnd('\\', '/');
        return p;
    }

    public AwafSettings Clone()
    {
        var copy = (AwafSettings)MemberwiseClone();
        copy.PinnedFavorites = [.. PinnedFavorites];
        copy.CollapsedSidebarSections = CollapsedSidebarSections is null ? [] : [.. CollapsedSidebarSections];
        copy.RecentLocations = [.. RecentLocations];
        copy.RecentFiles = [.. RecentFiles];
        copy.SavedSearches = SavedSearches is null ? [] : [.. SavedSearches.Select(s => s.Copy())];
        copy.Tabs = [.. Tabs];
        copy.Libraries = LibraryCatalog.CloneCollections(Libraries);
        copy.FolderViews = FolderViews.ToDictionary(kv => kv.Key, kv => kv.Value.Copy(), StringComparer.OrdinalIgnoreCase);
        copy.McpAllowedRoots = McpAllowedRoots is null ? [] : [.. McpAllowedRoots];
        copy.McpClientPolicies = McpClientPolicies is null ? [] : [.. McpClientPolicies.Select(rule => rule.Copy())];
        copy.BackdropImagePath = BackdropImagePath;
        copy.BackdropOpacity = BackdropOpacity;
        copy.SolidMode = SolidMode;
        copy.WindowPlacement = WindowPlacement?.Copy();
        copy.ShortcutConfigVersion = ShortcutConfigVersion;
        copy.ShortcutOverrides = ShortcutOverrides is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(ShortcutOverrides, StringComparer.OrdinalIgnoreCase);
        return copy;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(AwafSettings))]
internal sealed partial class AwafJsonContext : JsonSerializerContext;

public static class AppPaths
{
    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Awaf");

    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public static string LogFile => Path.Combine(DataDirectory, "awaf.log");
    public static string AgentLedgerFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "Awaf", "agent", "ledger.jsonl");
    public static string AgentApprovalsFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "Awaf", "agent", "approvals.json");

    public static void Log(string scope, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            File.AppendAllText(LogFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {scope}: {ex}\n");
        }
        catch { }
    }

    public static void Log(string scope, string message)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            File.AppendAllText(LogFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {scope}: {message}\n");
        }
        catch { }
    }
}

public static class SettingsStore
{
    public static string BackupPath(string? path = null) => (path ?? AppPaths.SettingsFile) + ".bak";

    public static AwafSettings Load(string? path = null)
    {
        string file = path ?? AppPaths.SettingsFile;
        if (TryLoadFile(file, out AwafSettings primary)) return primary;
        string backup = BackupPath(file);
        if (TryLoadFile(backup, out AwafSettings fromBackup))
        {
            // Primary is missing or corrupt: restore it from the last known-good backup.
            TryCopyAtomic(backup, file);
            return fromBackup;
        }
        return new AwafSettings();
    }

    /// <summary>
    /// Side-effect-free settings load for MCP mode: reads the primary file, then the backup, and returns defaults
    /// without creating, repairing or writing any settings file.
    /// </summary>
    public static AwafSettings LoadReadOnly(string? path = null)
    {
        string file = path ?? AppPaths.SettingsFile;
        if (TryLoadFile(file, out AwafSettings primary)) return primary;
        if (TryLoadFile(BackupPath(file), out AwafSettings backup)) return backup;
        return new AwafSettings();
    }

    /// <summary>Explicitly restores the primary settings file from <c>settings.json.bak</c>.</summary>
    public static bool RestoreFromBackup(string? path = null)
    {
        string file = path ?? AppPaths.SettingsFile;
        string backup = BackupPath(file);
        try
        {
            if (!File.Exists(backup)) return false;
            if (!TryParseSettings(File.ReadAllText(backup, Encoding.UTF8), out _)) return false;
            return TryCopyAtomic(backup, file);
        }
        catch (Exception ex)
        {
            AppPaths.Log("settings-restore", ex);
            return false;
        }
    }

    static bool TryLoadFile(string file, out AwafSettings settings)
    {
        settings = new AwafSettings();
        try
        {
            if (!File.Exists(file)) return false;
            string json = File.ReadAllText(file, Encoding.UTF8);
            if (!TryParseSettings(json, out AwafSettings parsed)) return false;
            parsed.Normalize();
            settings = parsed;
            return true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("settings-load", ex);
            return false;
        }
    }

    static bool TryParseSettings(string json, out AwafSettings settings)
    {
        settings = new AwafSettings();
        try
        {
            var loaded = JsonSerializer.Deserialize(json, AwafJsonContext.Default.AwafSettings);
            if (loaded is null) return false;
            if (loaded.SchemaVersion < 0 || loaded.SchemaVersion > AwafSettings.CurrentSchemaVersion) return false;
            settings = loaded;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool Save(AwafSettings settings, string? path = null)
    {
        string file = path ?? AppPaths.SettingsFile;
        try
        {
            settings.Normalize();
            string? dir = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            TryBackupExisting(file);
            string json = JsonSerializer.Serialize(settings, AwafJsonContext.Default.AwafSettings);
            string temp = file + ".tmp";
            try
            {
                File.WriteAllText(temp, json, new UTF8Encoding(false));
                File.Move(temp, file, overwrite: true);
                return true;
            }
            catch
            {
                TryDelete(temp);
                throw;
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("settings-save", ex);
            return false;
        }
    }

    /// <summary>Copies the previous primary to .bak only when it is valid; a corrupt primary never clobbers a good backup.</summary>
    static void TryBackupExisting(string file)
    {
        string backup = BackupPath(file);
        string temp = backup + ".tmp";
        try
        {
            if (!File.Exists(file)) return;
            string existing = File.ReadAllText(file, Encoding.UTF8);
            if (!TryParseSettings(existing, out _)) return;
            string? dir = Path.GetDirectoryName(backup);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(temp, existing, new UTF8Encoding(false));
            File.Move(temp, backup, overwrite: true);
        }
        catch (Exception ex)
        {
            TryDelete(temp);
            AppPaths.Log("settings-backup", ex);
        }
    }

    static bool TryCopyAtomic(string source, string destination)
    {
        string temp = destination + ".tmp";
        try
        {
            string? dir = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = File.ReadAllText(source, Encoding.UTF8);
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, destination, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            TryDelete(temp);
            AppPaths.Log("settings-restore", ex);
            return false;
        }
    }

    static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Best-effort temp cleanup; never mask the primary save/load result.
        }
    }
}
