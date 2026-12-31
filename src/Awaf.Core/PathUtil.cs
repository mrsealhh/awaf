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
            error = Awaf.Core.Loc.T("请输入路径。");
            return false;
        }
        try
        {
            text = Environment.ExpandEnvironmentVariables(text);
            if (text == "~" || text.StartsWith("~\\", StringComparison.Ordinal) || text.StartsWith("~/", StringComparison.Ordinal))
                text = HomeDirectory + text[1..];
            if (UncPath.LooksLikeUnc(text))
                return UncPath.TryNormalize(text, out normalized, out error);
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
            error = Awaf.Core.Loc.T("路径格式无效：") + ex.Message;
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
        if (Locations.TryParseArchiveChain(path, out ArchiveLocationChain chain))
        {
            if (chain.InnerDirectory.Length > 0)
            {
                int slash = chain.InnerDirectory.LastIndexOf('/');
                return Locations.ArchiveLocation(new ArchiveLocationChain(chain.OuterArchivePath, chain.NestedArchivePaths, slash < 0 ? "" : chain.InnerDirectory[..slash]));
            }
            if (chain.NestedArchivePaths.Count > 0)
            {
                string lastLink = chain.NestedArchivePaths[^1];
                string[] parentLinks = chain.NestedArchivePaths.Take(chain.NestedArchivePaths.Count - 1).ToArray();
                int slash = lastLink.LastIndexOf('/');
                return Locations.ArchiveLocation(new ArchiveLocationChain(chain.OuterArchivePath, parentLinks, slash < 0 ? "" : lastLink[..slash]));
            }
            return Path.GetDirectoryName(chain.OuterArchivePath) ?? "";
        }
        if (Locations.TryGetLibraryId(path, out _)) return "";
        if (Locations.IsHome(path)) return "";
        if (string.IsNullOrWhiteSpace(path)) return "";
        if (UncPath.TryParse(path, out string server, out string share, out string[] uncSegments))
        {
            if (uncSegments.Length > 0)
            {
                if (uncSegments.Length == 1)
                    return share.Length == 0 ? UncPath.ServerRoot(server) : UncPath.ShareRoot(server, share);
                return @"\\" + server + "\\" + share + "\\" + string.Join('\\', uncSegments[..^1]);
            }
            if (share.Length > 0) return UncPath.ServerRoot(server);
            return "";
        }
        string full = NormalizeOrThrow(path);
        var parent = Directory.GetParent(full);
        return parent is null ? full : Path.TrimEndingDirectorySeparator(parent.FullName);
    }

    public static bool IsDriveRoot(string path)
    {
        if (UncPath.IsServerRoot(path) || UncPath.IsShareRoot(path)) return true;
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
        if (Locations.TryParseArchiveChain(location, out ArchiveLocationChain chain))
        {
            string archiveName = Path.GetFileName(chain.OuterArchivePath);
            if (string.IsNullOrEmpty(archiveName)) archiveName = chain.OuterArchivePath;
            var parts = new List<string> { archiveName };
            foreach (string link in chain.NestedArchivePaths)
                parts.AddRange(link.Split('/', StringSplitOptions.RemoveEmptyEntries));
            if (chain.InnerDirectory.Length > 0)
                parts.AddRange(chain.InnerDirectory.Split('/', StringSplitOptions.RemoveEmptyEntries));
            return string.Join(" › ", parts);
        }
        if (Locations.TryGetLibraryId(location, out string libraryId)) return LibraryCatalog.TabTitle(libraryId);
        if (Locations.IsHome(location)) return Awaf.Core.Loc.T("主页");
        if (string.IsNullOrWhiteSpace(location)) return Awaf.Core.Loc.T("主页");
        if (UncPath.TryParse(location, out string uncServer, out string uncShare, out string[] uncSegments))
        {
            if (uncSegments.Length > 0) return uncSegments[^1];
            if (uncShare.Length > 0) return uncShare;
            return uncServer;
        }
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
                return string.IsNullOrWhiteSpace(label) ? Awaf.Core.Loc.T($"本地磁盘 ({letter})") : $"{label} ({letter})";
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
        if (Locations.TryParseArchiveChain(path, out ArchiveLocationChain chain))
        {
            string realParent = "";
            try { realParent = Path.GetDirectoryName(chain.OuterArchivePath) ?? ""; } catch { }
            string archiveName = Path.GetFileName(chain.OuterArchivePath);
            if (string.IsNullOrEmpty(archiveName)) archiveName = chain.OuterArchivePath;
            if (realParent.Length > 0 && !Locations.IsArchive(realParent))
            {
                string parentLabel = Path.GetFileName(realParent);
                if (string.IsNullOrEmpty(parentLabel)) parentLabel = realParent;
                result.Add(new PathCrumb(parentLabel, realParent, IsDriveRoot(realParent)));
            }
            result.Add(new PathCrumb(archiveName, Locations.ArchiveLocation(new ArchiveLocationChain(chain.OuterArchivePath, [], "")), false));
            var nestedPrefix = new List<string>();
            foreach (string link in chain.NestedArchivePaths)
            {
                string[] linkParts = link.Split('/', StringSplitOptions.RemoveEmptyEntries);
                string currentDir = "";
                for (int i = 0; i < linkParts.Length; i++)
                {
                    currentDir = currentDir.Length == 0 ? linkParts[i] : currentDir + "/" + linkParts[i];
                    if (i < linkParts.Length - 1)
                    {
                        result.Add(new PathCrumb(linkParts[i], Locations.ArchiveLocation(new ArchiveLocationChain(chain.OuterArchivePath, nestedPrefix.ToArray(), currentDir)), false));
                    }
                    else
                    {
                        nestedPrefix.Add(link);
                        result.Add(new PathCrumb(linkParts[i], Locations.ArchiveLocation(new ArchiveLocationChain(chain.OuterArchivePath, nestedPrefix.ToArray(), "")), false));
                    }
                }
            }
            if (chain.InnerDirectory.Length > 0)
            {
                string archiveCurrent = "";
                foreach (string part in chain.InnerDirectory.Split('/', StringSplitOptions.RemoveEmptyEntries))
                {
                    archiveCurrent = archiveCurrent.Length == 0 ? part : archiveCurrent + "/" + part;
                    result.Add(new PathCrumb(part, Locations.ArchiveLocation(new ArchiveLocationChain(chain.OuterArchivePath, nestedPrefix.ToArray(), archiveCurrent)), false));
                }
            }
            return result;
        }
        if (Locations.TryGetLibraryId(path, out string libraryId))
        {
            result.Add(new PathCrumb(Awaf.Core.Loc.T("聚合"), "awaf://library", true));
            result.Add(new PathCrumb(LibraryCatalog.LabelFor(libraryId), path, false));
            return result;
        }
        if (Locations.IsHome(path) || string.IsNullOrWhiteSpace(path)) return result;
        if (UncPath.TryParse(path, out string uncServer, out string uncShare, out string[] uncSegments))
        {
            result.Add(new PathCrumb(uncServer, UncPath.ServerRoot(uncServer), uncShare.Length == 0));
            if (uncShare.Length == 0) return result;
            string currentShare = UncPath.ShareRoot(uncServer, uncShare);
            result.Add(new PathCrumb(uncShare, currentShare, uncSegments.Length == 0));
            for (int i = 0; i < uncSegments.Length; i++)
            {
                currentShare += "\\" + uncSegments[i];
                result.Add(new PathCrumb(uncSegments[i], currentShare, i == uncSegments.Length - 1));
            }
            return result;
        }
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
