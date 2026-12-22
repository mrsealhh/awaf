using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Awaf.Core;

/// <summary>
/// Crash-recovery snapshot of the live workspace (paths only, never file contents or secrets).
/// Written while the app runs; removed on clean exit and consumed on the next startup.
/// </summary>
public sealed class SessionRecoverySnapshot
{
    public int SchemaVersion { get; set; } = SessionRecoveryStore.CurrentSchemaVersion;
    public DateTimeOffset SavedAtUtc { get; set; }
    public List<SavedTab> Tabs { get; set; } = [];
    public int ActiveTab { get; set; }
    public List<string> RecentLocations { get; set; } = [];
    public List<string> RecentFiles { get; set; } = [];
    public string? LastFolder { get; set; }

    public void Normalize()
    {
        Tabs = NormalizeTabs(Tabs);
        RecentLocations = NormalizePaths(RecentLocations, SessionRecoveryStore.MaxRecentLocations);
        RecentFiles = NormalizePaths(RecentFiles, SessionRecoveryStore.MaxRecentFiles);
        ActiveTab = Tabs.Count == 0 ? 0 : Math.Clamp(ActiveTab, 0, Tabs.Count - 1);
        LastFolder = string.IsNullOrWhiteSpace(LastFolder) ? null : LastFolder.Trim();
        if (SavedAtUtc == default) SavedAtUtc = DateTimeOffset.UtcNow;
    }

    public SessionRecoverySnapshot Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        SavedAtUtc = SavedAtUtc,
        Tabs = Tabs is null ? [] : [.. Tabs],
        ActiveTab = ActiveTab,
        RecentLocations = RecentLocations is null ? [] : [.. RecentLocations],
        RecentFiles = RecentFiles is null ? [] : [.. RecentFiles],
        LastFolder = LastFolder,
    };

    internal static List<SavedTab> NormalizeTabs(IEnumerable<SavedTab?>? raw)
    {
        var result = new List<SavedTab>();
        if (raw is null) return result;
        foreach (SavedTab? item in raw)
        {
            if (item is null) continue;
            string path = (item.Path ?? "").Trim();
            if (path.Length == 0) continue;
            string? title = (item.Title ?? "").Trim();
            if (title.Length == 0) title = null;
            else if (title.Length > 120) title = title[..120].TrimEnd();
            result.Add(new SavedTab(path, item.Pinned, title));
            if (result.Count >= SessionRecoveryStore.MaxTabs) break;
        }
        return result;
    }

    internal static List<string> NormalizePaths(IEnumerable<string?>? raw, int max)
    {
        var result = new List<string>();
        if (raw is null || max <= 0) return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? item in raw)
        {
            string value = (item ?? "").Trim();
            if (value.Length == 0) continue;
            if (!seen.Add(value)) continue;
            result.Add(value);
            if (result.Count >= max) break;
        }
        return result;
    }
}

/// <summary>
/// Atomic persistence for crash-recovery snapshots. Invalid, unsupported, oversized or corrupt
/// snapshots are ignored safely so startup can always fall back to the regular settings file.
/// </summary>
public static class SessionRecoveryStore
{
    public const int CurrentSchemaVersion = 1;
    public const int MaxTabs = 24;
    public const int MaxRecentLocations = 16;
    public const int MaxRecentFiles = 12;
    public const int MaxSnapshotBytes = 256 * 1024;

    /// <summary>Default snapshot location lives next to the settings file so tests and portable profiles stay isolated.</summary>
    public static string DefaultPathFor(string settingsPath) => settingsPath + ".recovery";

    public static bool Exists(string path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(path);

    public static SessionRecoverySnapshot? Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            if (!File.Exists(path)) return null;
            long length = new FileInfo(path).Length;
            if (length <= 0 || length > MaxSnapshotBytes) return null;
            string json = File.ReadAllText(path, Encoding.UTF8);
            var loaded = JsonSerializer.Deserialize(json, SessionRecoveryJsonContext.Default.SessionRecoverySnapshot);
            if (loaded is null || loaded.SchemaVersion != CurrentSchemaVersion) return null;
            loaded.Normalize();
            return loaded;
        }
        catch (Exception ex)
        {
            AppPaths.Log("session-recovery-load", ex);
            return null;
        }
    }

    public static bool Save(SessionRecoverySnapshot snapshot, string path)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (string.IsNullOrWhiteSpace(path)) return false;
        string temp = path + ".tmp";
        try
        {
            var normalized = snapshot.Clone();
            normalized.Normalize();
            string json = JsonSerializer.Serialize(normalized, SessionRecoveryJsonContext.Default.SessionRecoverySnapshot);
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            TryDelete(temp);
            AppPaths.Log("session-recovery-save", ex);
            return false;
        }
    }

    public static void Delete(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        TryDelete(path);
        TryDelete(path + ".tmp");
    }

    static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup: recovery must never block shutdown.
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(SessionRecoverySnapshot))]
internal sealed partial class SessionRecoveryJsonContext : JsonSerializerContext;
