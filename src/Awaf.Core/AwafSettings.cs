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

    public static readonly string[] PresetIds = ["classic", "midnight", "forest", "sunset", "mono", "minimal"];
    public static readonly string[] DensityIds = ["comfortable", "compact"];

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

public sealed class FolderViewPreference
{
    public string View { get; set; } = "details";
    public string SortColumn { get; set; } = "Name";
    public bool SortDescending { get; set; }

    public FolderViewPreference Copy() => new() { View = View, SortColumn = SortColumn, SortDescending = SortDescending };
}

public sealed class AwafSettings
{
    public int SchemaVersion { get; set; } = 1;
    public bool IsLight { get; set; }
    public string Accent { get; set; } = "aurora";
    public string ThemePreset { get; set; } = "classic";
    public string AccentCustom { get; set; } = "";
    public double GlassOpacity { get; set; } = ThemeSettingValues.DefaultGlassOpacity;
    public string Density { get; set; } = "comfortable";
    public string BackdropImagePath { get; set; } = "";
    public double BackdropOpacity { get; set; } = ThemeSettingValues.DefaultBackdropOpacity;
    public bool ShowHidden { get; set; }
    public bool ShowExtensions { get; set; } = true;
    public bool FoldersFirst { get; set; } = true;
    public bool ShowPreview { get; set; } = true;
    public bool ReduceMotion { get; set; }
    public bool RestoreSession { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;
    public string? SkippedUpdateVersion { get; set; }
    public string DefaultView { get; set; } = "details";
    public string SortColumn { get; set; } = "Name";
    public bool SortDescending { get; set; }
    public bool SingleClickOpen { get; set; }
    public List<string> PinnedFavorites { get; set; } = [];
    public List<string> RecentLocations { get; set; } = [];
    public List<string> RecentFiles { get; set; } = [];
    public List<SavedTab> Tabs { get; set; } = [];
    public List<LibraryCollection> Libraries { get; set; } = LibraryCatalog.CreateDefaults();
    public Dictionary<string, FolderViewPreference> FolderViews { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int ActiveTab { get; set; }
    public string? LastFolder { get; set; }

    public const int MaxFolderViews = 128;

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Accent)) Accent = "aurora";
        ThemePreset = ThemeSettingValues.NormalizePreset(ThemePreset);
        AccentCustom = ThemeSettingValues.NormalizeHexColor(AccentCustom);
        GlassOpacity = ThemeSettingValues.NormalizeGlassOpacity(GlassOpacity);
        Density = ThemeSettingValues.NormalizeDensity(Density);
        BackdropImagePath = ThemeSettingValues.NormalizeBackdropPath(BackdropImagePath);
        BackdropOpacity = ThemeSettingValues.NormalizeBackdropOpacity(BackdropOpacity);
        if (DefaultView is not ("details" or "icons" or "list" or "photos" or "columns")) DefaultView = "details";
        if (SortColumn is not ("Name" or "Modified" or "Type" or "Size")) SortColumn = "Name";
        PinnedFavorites ??= [];
        RecentLocations ??= [];
        RecentFiles ??= [];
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
        copy.RecentLocations = [.. RecentLocations];
        copy.RecentFiles = [.. RecentFiles];
        copy.Tabs = [.. Tabs];
        copy.Libraries = LibraryCatalog.CloneCollections(Libraries);
        copy.FolderViews = FolderViews.ToDictionary(kv => kv.Key, kv => kv.Value.Copy(), StringComparer.OrdinalIgnoreCase);
        copy.BackdropImagePath = BackdropImagePath;
        copy.BackdropOpacity = BackdropOpacity;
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
    public static AwafSettings Load(string? path = null)
    {
        string file = path ?? AppPaths.SettingsFile;
        try
        {
            if (File.Exists(file))
            {
                string json = File.ReadAllText(file);
                var loaded = JsonSerializer.Deserialize(json, AwafJsonContext.Default.AwafSettings);
                if (loaded is not null)
                {
                    loaded.Normalize();
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("settings-load", ex);
        }
        return new AwafSettings();
    }

    public static bool Save(AwafSettings settings, string? path = null)
    {
        string file = path ?? AppPaths.SettingsFile;
        try
        {
            settings.Normalize();
            string? dir = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(settings, AwafJsonContext.Default.AwafSettings);
            string temp = file + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, file, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("settings-save", ex);
            return false;
        }
    }
}
