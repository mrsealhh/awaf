using System.Runtime.InteropServices;

namespace Awaf.Core;

public sealed record QuickPlace(string Id, string Label, string Path, string IconKey, string AccentKey);

public sealed record DriveItem(
    string RootPath,
    string DisplayName,
    string DriveTypeLabel,
    string Format,
    long TotalBytes,
    long FreeBytes,
    bool IsReady,
    bool IsRemovable)
{
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double UsedFraction => TotalBytes > 0 ? Math.Clamp((double)UsedBytes / TotalBytes, 0, 1) : 0;
    public string CapacityText => TotalBytes > 0
        ? Awaf.Core.Loc.T($"{Formatting.Size(FreeBytes)} 可用，共 {Formatting.Size(TotalBytes)}")
        : Awaf.Core.Loc.T("容量未知");
}

/// <summary>Quick-access user folders and mounted drives.</summary>
public static partial class ShellPlaces
{
    static readonly Guid s_downloadsFolder = new("374DE290-123F-4565-9164-39C4925E467B");
    const long QuickPlacesCacheTtlMs = 60_000;
    const long DrivesCacheTtlMs = 10_000;
    static readonly object s_placesGate = new();
    static readonly object s_placesBuildGate = new();
    static readonly object s_drivesBuildGate = new();
    static IReadOnlyList<QuickPlace> s_quickPlacesCache = [];
    static long s_quickPlacesFetchedAt;
    static IReadOnlyList<DriveItem> s_drivesCache = [];
    static long s_drivesFetchedAt;
    static string? s_downloadsPathCache;

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    [LibraryImport("ole32.dll")]
    private static partial void CoTaskMemFree(IntPtr pv);

    static string? KnownFolder(Guid id)
    {
        if (!OperatingSystem.IsWindows()) return null;
        IntPtr ptr = IntPtr.Zero;
        try
        {
            int hr = SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out ptr);
            if (hr != 0 || ptr == IntPtr.Zero) return null;
            return Marshal.PtrToStringUni(ptr);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (ptr != IntPtr.Zero) CoTaskMemFree(ptr);
        }
    }

    static string UserFolder(Environment.SpecialFolder folder, params string[] fallbackParts)
    {
        string path = "";
        try { path = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify); } catch { }
        if (string.IsNullOrWhiteSpace(path) && fallbackParts.Length > 0)
            path = Path.Combine([PathUtil.HomeDirectory, .. fallbackParts]);
        return path;
    }

    public static string DownloadsPath
    {
        get
        {
            lock (s_placesGate)
            {
                if (s_downloadsPathCache is not null) return s_downloadsPathCache;
            }
            string resolved = ResolveDownloadsPath();
            lock (s_placesGate) s_downloadsPathCache = resolved;
            return resolved;
        }
    }

    static string ResolveDownloadsPath()
    {
        string known = KnownFolder(s_downloadsFolder) ?? "";
        if (!string.IsNullOrWhiteSpace(known)) return known;
        string fallback = Path.Combine(PathUtil.HomeDirectory, "Downloads");
        if (Directory.Exists(fallback)) return fallback;
        try
        {
            string? fromRegistry = Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders",
                "{374DE290-123F-4565-9164-39C4925E467B}", null) as string;
            if (!string.IsNullOrWhiteSpace(fromRegistry))
                return Environment.ExpandEnvironmentVariables(fromRegistry);
        }
        catch { }
        return fallback;
    }

    public static IReadOnlyList<QuickPlace> GetQuickPlaces()
    {
        long now = Environment.TickCount64;
        lock (s_placesGate)
        {
            if (s_quickPlacesFetchedAt != 0 && now - s_quickPlacesFetchedAt < QuickPlacesCacheTtlMs)
                return s_quickPlacesCache;
        }

        lock (s_placesBuildGate)
        {
            now = Environment.TickCount64;
            lock (s_placesGate)
            {
                if (s_quickPlacesFetchedAt != 0 && now - s_quickPlacesFetchedAt < QuickPlacesCacheTtlMs)
                    return s_quickPlacesCache;
            }
            string downloadsPath = ResolveDownloadsPath();
            var candidates = new (string Id, string Label, string Path, string IconKey, string AccentKey)[]
            {
                ("desktop", Awaf.Core.Loc.T("桌面"), UserFolder(Environment.SpecialFolder.DesktopDirectory, "Desktop"), "desktop", "sky"),
                ("downloads", Awaf.Core.Loc.T("下载"), downloadsPath, "download", "mint"),
                ("documents", Awaf.Core.Loc.T("文档"), UserFolder(Environment.SpecialFolder.MyDocuments, "Documents"), "document", "amber"),
                ("pictures", Awaf.Core.Loc.T("图片"), UserFolder(Environment.SpecialFolder.MyPictures, "Pictures"), "image", "violet"),
                ("music", Awaf.Core.Loc.T("音乐"), UserFolder(Environment.SpecialFolder.MyMusic, "Music"), "audio", "rose"),
                ("videos", Awaf.Core.Loc.T("视频"), UserFolder(Environment.SpecialFolder.MyVideos, "Videos"), "video", "orange"),
            };

            var defaults = new List<QuickPlace>(candidates.Length);
            foreach (var c in candidates)
            {
                if (string.IsNullOrWhiteSpace(c.Path)) continue;
                // Keep the six canonical slots visible; missing folders still navigate and show a friendly error.
                defaults.Add(new QuickPlace(c.Id, c.Label, c.Path, c.IconKey, c.AccentKey));
            }
            // Windows File Explorer Quick Access pins (folders + files) come first, in Explorer's order, then any
            // canonical known folders that were not already listed by Explorer (e.g. Music / Videos).
            var merged = BuildQuickPlaces(defaults, GetWindowsQuickAccessPins()).ToArray();
            lock (s_placesGate)
            {
                s_quickPlacesCache = merged;
                s_quickPlacesFetchedAt = Environment.TickCount64;
                s_downloadsPathCache = downloadsPath;
            }
            return merged;
        }
    }

    public static QuickPlace? FindQuickPlace(string path)
    {
        foreach (var place in GetQuickPlaces())
        {
            if (string.Equals(Path.TrimEndingDirectorySeparator(place.Path), Path.TrimEndingDirectorySeparator(path), StringComparison.OrdinalIgnoreCase))
                return place;
        }
        return null;
    }

    public static string IconKeyForPath(string path)
    {
        if (Locations.IsArchive(path)) return "archive";
        if (Locations.TryGetLibraryId(path, out string libraryId)) return LibraryCatalog.IconKey(libraryId);
        if (Locations.IsHome(path)) return "home";
        var quick = FindQuickPlace(path);
        if (quick is not null) return quick.IconKey;
        try
        {
            if (PathUtil.IsDriveRoot(path)) return "drive";
            if (string.Equals(Path.TrimEndingDirectorySeparator(path), Path.TrimEndingDirectorySeparator(PathUtil.HomeDirectory), StringComparison.OrdinalIgnoreCase)) return "user";
        }
        catch { }
        return "folder";
    }

    public static IReadOnlyList<DriveItem> GetDrives()
    {
        long now = Environment.TickCount64;
        lock (s_placesGate)
        {
            if (s_drivesFetchedAt != 0 && now - s_drivesFetchedAt < DrivesCacheTtlMs)
                return s_drivesCache;
        }
        lock (s_drivesBuildGate)
        {
            long current = Environment.TickCount64;
            lock (s_placesGate)
            {
                if (s_drivesFetchedAt != 0 && current - s_drivesFetchedAt < DrivesCacheTtlMs)
                    return s_drivesCache;
            }
            var drives = new List<DriveItem>();
            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!drive.IsReady) continue;
                        string root = Path.TrimEndingDirectorySeparator(drive.RootDirectory.FullName);
                        string type = drive.DriveType switch
                        {
                            DriveType.Fixed => Awaf.Core.Loc.T("本地磁盘"),
                            DriveType.Removable => Awaf.Core.Loc.T("可移动磁盘"),
                            DriveType.Network => Awaf.Core.Loc.T("网络驱动器"),
                            DriveType.CDRom => Awaf.Core.Loc.T("光盘驱动器"),
                            DriveType.Ram => Awaf.Core.Loc.T("RAM 磁盘"),
                            _ => Awaf.Core.Loc.T("驱动器"),
                        };
                        string letter = root.EndsWith(':') ? root : drive.Name.TrimEnd('\\');
                        string label = "";
                        try { label = drive.VolumeLabel; } catch { }
                        string display = string.IsNullOrWhiteSpace(label) ? $"{type} ({letter})" : $"{label} ({letter})";
                        drives.Add(new DriveItem(
                            drive.RootDirectory.FullName, display, type,
                            SafeFormat(drive), SafeTotal(drive), SafeFree(drive), true,
                            drive.DriveType == DriveType.Removable));
                    }
                    catch
                    {
                        // Ignore drives that disappear while enumerating.
                    }
                }
            }
            catch
            {
                // Drive enumeration is best effort.
            }
            drives.Sort((a, b) => string.Compare(a.RootPath, b.RootPath, StringComparison.OrdinalIgnoreCase));
            var snapshot = drives.ToArray();
            lock (s_placesGate)
            {
                s_drivesCache = snapshot;
                s_drivesFetchedAt = Environment.TickCount64;
            }
            return snapshot;
        }
    }

    /// <summary>Drops cached quick-access places (including the resolved Downloads path); pins are refreshed on next access.</summary>
    public static void InvalidateQuickPlacesCache()
    {
        lock (s_placesGate)
        {
            s_quickPlacesCache = [];
            s_quickPlacesFetchedAt = 0;
            s_downloadsPathCache = null;
        }
    }

    /// <summary>Drops the cached drive list so the next call re-enumerates mounted drives.</summary>
    public static void InvalidateDrivesCache()
    {
        lock (s_placesGate)
        {
            s_drivesCache = [];
            s_drivesFetchedAt = 0;
        }
    }

    /// <summary>
    /// Drops every process-wide Shell place snapshot (Windows Quick Access pins, quick places, resolved Downloads
    /// path and drives) so explicit memory release/tray idle can reclaim them; each refills lazily on next access.
    /// </summary>
    public static void ReleaseCaches()
    {
        InvalidateWindowsQuickAccessCache();
        InvalidateDrivesCache();
    }

    static string SafeFormat(DriveInfo drive) { try { return drive.DriveFormat; } catch { return ""; } }
    static long SafeTotal(DriveInfo drive) { try { return drive.TotalSize; } catch { return 0; } }
    static long SafeFree(DriveInfo drive) { try { return drive.AvailableFreeSpace; } catch { return 0; } }
}
