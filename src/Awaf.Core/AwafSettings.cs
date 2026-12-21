using System.Text.Json;
using System.Text.Json.Serialization;

namespace Awaf.Core;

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
    public Dictionary<string, FolderViewPreference> FolderViews { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int ActiveTab { get; set; }
    public string? LastFolder { get; set; }

    public const int MaxFolderViews = 128;

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Accent)) Accent = "aurora";
        if (DefaultView is not ("details" or "icons" or "list" or "photos" or "columns")) DefaultView = "details";
        if (SortColumn is not ("Name" or "Modified" or "Type" or "Size")) SortColumn = "Name";
        PinnedFavorites ??= [];
        RecentLocations ??= [];
        RecentFiles ??= [];
        Tabs ??= [];
        if (RecentLocations.Count > 16) RecentLocations.RemoveRange(16, RecentLocations.Count - 16);
        if (RecentFiles.Count > 12) RecentFiles.RemoveRange(12, RecentFiles.Count - 12);
        if (Tabs.Count > 24) Tabs.RemoveRange(24, Tabs.Count - 24);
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
        copy.FolderViews = FolderViews.ToDictionary(kv => kv.Key, kv => kv.Value.Copy(), StringComparer.OrdinalIgnoreCase);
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
