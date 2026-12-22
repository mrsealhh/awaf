using System.Text.RegularExpressions;

namespace Awaf.Core;

public sealed record PathCrumb(string Label, string Path, bool IsRoot);

/// <summary>Path normalization, breadcrumbs, friendly names and conflict-free destination naming.</summary>
public static partial class PathUtil
{
    [GeneratedRegex(@"^[A-Za-z]:(\\|/)")]
    private static partial Regex DrivePathRegex();

    public static string HomeDirectory =>
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } home
            ? home
            : Environment.GetFolderPath(Environment.SpecialFolder.Personal);

    /// <summary>Resolves user input (quotes, env vars, ~, relative paths, forward slashes) to a full path.</summary>
    public static bool TryNormalize(string? input, string? currentDirectory, out string normalized, out string error)
    {
        normalized = "";
        error = "";
        string text = (input ?? "").Trim().Trim('"').Trim();
        if (text.Length == 0)
        {
            error = "请输入路径。";
            return false;
        }
        try
        {
            text = Environment.ExpandEnvironmentVariables(text);
            if (text == "~" || text.StartsWith("~\\", StringComparison.Ordinal) || text.StartsWith("~/", StringComparison.Ordinal))
                text = HomeDirectory + text[1..];
            if (OperatingSystem.IsWindows()) text = text.Replace('/', '\\');
            if (text.StartsWith(@"\\", StringComparison.Ordinal) is false && !Path.IsPathFullyQualified(text) &&
                !string.IsNullOrWhiteSpace(currentDirectory))
                text = Path.Combine(currentDirectory!, text);
            string full = Path.GetFullPath(text);
            normalized = Path.TrimEndingDirectorySeparator(full);
            if (normalized.Length == 0) normalized = full;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            error = "路径格式无效：" + ex.Message;
            return false;
        }
    }

    public static string NormalizeOrThrow(string input, string? currentDirectory = null)
    {
        if (!TryNormalize(input, currentDirectory, out string path, out string error))
            throw new ArgumentException(error, nameof(input));
        return path;
    }

    /// <summary>True when <paramref name="candidate"/> is the same as, or lives under, <paramref name="root"/>.</summary>
    public static bool IsSameOrDescendant(string candidate, string root)
    {
        if (!TryNormalize(candidate, null, out string c, out _) || !TryNormalize(root, null, out string r, out _)) return false;
        if (string.Equals(c, r, StringComparison.OrdinalIgnoreCase)) return true;
        string prefix = r.EndsWith(Path.DirectorySeparatorChar) ? r : r + Path.DirectorySeparatorChar;
        return c.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static string GetParent(string? path)
    {
        if (Locations.TryParseArchiveLocation(path, out string archivePath, out string innerDirectory))
        {
            if (innerDirectory.Length == 0) return Path.GetDirectoryName(archivePath) ?? "";
            int slash = innerDirectory.LastIndexOf('/');
            return Locations.ArchiveLocation(archivePath, slash < 0 ? "" : innerDirectory[..slash]);
        }
        if (Locations.TryGetLibraryId(path, out _)) return "";
        if (Locations.IsHome(path)) return "";
        if (string.IsNullOrWhiteSpace(path)) return "";
        string full = NormalizeOrThrow(path);
        var parent = Directory.GetParent(full);
        return parent is null ? full : Path.TrimEndingDirectorySeparator(parent.FullName);
    }

    public static bool IsDriveRoot(string path)
    {
        try
        {
            string full = NormalizeOrThrow(path);
            string? root = Path.GetPathRoot(full);
            return root is not null && string.Equals(Path.TrimEndingDirectorySeparator(full), Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Friendly name for tabs and headers (drive names use the volume label when available).</summary>
    public static string GetDisplayName(string? location)
    {
        if (Locations.TryParseArchiveLocation(location, out string archivePath, out string innerDirectory))
        {
            string archiveName = Path.GetFileName(archivePath);
            if (string.IsNullOrEmpty(archiveName)) archiveName = archivePath;
            if (innerDirectory.Length == 0) return archiveName;
            return archiveName + " › " + string.Join(" › ", innerDirectory.Split('/', StringSplitOptions.RemoveEmptyEntries));
        }
        if (Locations.TryGetLibraryId(location, out string libraryId)) return LibraryCatalog.TabTitle(libraryId);
        if (Locations.IsHome(location)) return "主页";
        if (string.IsNullOrWhiteSpace(location)) return "主页";
        string path = location;
        try
        {
            string full = NormalizeOrThrow(location);
            if (IsDriveRoot(full))
            {
                var drive = new DriveInfo(full);
                string letter = full.TrimEnd('\\');
                string label = "";
                try { label = drive.IsReady ? drive.VolumeLabel : ""; } catch { }
                return string.IsNullOrWhiteSpace(label) ? $"本地磁盘 ({letter})" : $"{label} ({letter})";
            }
            string name = Path.GetFileName(full);
            return string.IsNullOrWhiteSpace(name) ? full : name;
        }
        catch
        {
            return path;
        }
    }

    /// <summary>Breadcrumb segments from the drive root (or UNC share root) down to the folder.</summary>
    public static IReadOnlyList<PathCrumb> SplitSegments(string path)
    {
        var result = new List<PathCrumb>();
        if (Locations.TryParseArchiveLocation(path, out string archivePath, out string innerDirectory))
        {
            string realParent = "";
            try { realParent = Path.GetDirectoryName(archivePath) ?? ""; } catch { }
            string archiveName = Path.GetFileName(archivePath);
            if (string.IsNullOrEmpty(archiveName)) archiveName = archivePath;
            if (realParent.Length > 0 && !Locations.IsArchive(realParent))
            {
                string parentLabel = Path.GetFileName(realParent);
                if (string.IsNullOrEmpty(parentLabel)) parentLabel = realParent;
                result.Add(new PathCrumb(parentLabel, realParent, IsDriveRoot(realParent)));
            }
            result.Add(new PathCrumb(archiveName, Locations.ArchiveLocation(archivePath), false));
            if (innerDirectory.Length > 0)
            {
                string archiveCurrent = "";
                foreach (string part in innerDirectory.Split('/', StringSplitOptions.RemoveEmptyEntries))
                {
                    archiveCurrent = archiveCurrent.Length == 0 ? part : archiveCurrent + "/" + part;
                    result.Add(new PathCrumb(part, Locations.ArchiveLocation(archivePath, archiveCurrent), false));
                }
            }
            return result;
        }
        if (Locations.TryGetLibraryId(path, out string libraryId))
        {
            result.Add(new PathCrumb("聚合", "awaf://library", true));
            result.Add(new PathCrumb(LibraryCatalog.LabelFor(libraryId), path, false));
            return result;
        }
        if (Locations.IsHome(path) || string.IsNullOrWhiteSpace(path)) return result;
        string full;
        try { full = NormalizeOrThrow(path); } catch { return result; }
        string? root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root)) return [new PathCrumb(full, full, true)];

        string rootTrim = Path.TrimEndingDirectorySeparator(root);
        string rootLabel = root.Length >= 2 && root[1] == ':' ? root[..2] : rootTrim.TrimStart('\\');
        result.Add(new PathCrumb(rootLabel, rootTrim, true));
        string remainder = full[root.Length..].Trim(Path.DirectorySeparatorChar);
        if (remainder.Length == 0) return result;

        string current = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        foreach (string part in remainder.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            result.Add(new PathCrumb(part, Path.TrimEndingDirectorySeparator(current), false));
        }
        return result;
    }

    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>
    /// Returns a free path in <paramref name="directory"/>. Copy style uses "name - Copy", "name - Copy (2)";
    /// move/rename style uses "name (2)", "name (3)".
    /// </summary>
    public static string GetUniqueDestination(string directory, string desiredName, bool isDirectory, bool copyStyle)
    {
        string candidate = Path.Combine(directory, desiredName);
        if (!Exists(candidate)) return candidate;

        string stem = isDirectory ? desiredName : Path.GetFileNameWithoutExtension(desiredName);
        string ext = isDirectory ? "" : Path.GetExtension(desiredName);

        if (copyStyle)
        {
            candidate = Path.Combine(directory, $"{stem} - Copy{ext}");
            if (!Exists(candidate)) return candidate;
            for (int n = 2; n < 100000; n++)
            {
                candidate = Path.Combine(directory, $"{stem} - Copy ({n}){ext}");
                if (!Exists(candidate)) return candidate;
            }
        }

        for (int n = 2; n < 100000; n++)
        {
            candidate = Path.Combine(directory, $"{stem} ({n}){ext}");
            if (!Exists(candidate)) return candidate;
        }
        return Path.Combine(directory, $"{stem} - {Guid.NewGuid():N}{ext}");
    }

    public static bool LooksLikeUnc(string? path) => path is not null && path.StartsWith(@"\\", StringComparison.Ordinal);
}
