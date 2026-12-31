using System.Diagnostics.CodeAnalysis;

namespace Awaf.Core;

/// <summary>
/// One user-editable aggregated library category ( downloads / documents / pictures / music / videos ).
/// The category id is stable across versions; <see cref="Name"/> is the localized display name.
/// </summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Domain term: a configured collection of aggregated source folders.")]
public sealed class LibraryCollection
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public List<string> Directories { get; set; } = [];

    public LibraryCollection Clone() => new()
    {
        Id = Id,
        Name = Name,
        Enabled = Enabled,
        Directories = [.. Directories],
    };

    public bool Matches(FileKind kind) => LibraryCatalog.MatchesCategory(Id, kind);
}

/// <summary>
/// Built-in aggregated library definitions, Windows known-folder defaults, category kind filters
/// and normalization helpers shared by settings, the aggregator and UI.
/// </summary>
public static class LibraryCatalog
{
    public const int MaxSourcesPerLibrary = 16;

    public const string DownloadsId = "downloads";
    public const string DocumentsId = "documents";
    public const string PicturesId = "pictures";
    public const string MusicId = "music";
    public const string VideosId = "videos";

    /// <summary>Canonical category order used for defaults and for unknown/missing slots.</summary>
    public static readonly string[] Ids = [DownloadsId, DocumentsId, PicturesId, MusicId, VideosId];

    public static string NormalizeId(string? id) => (id ?? "").Trim().ToLowerInvariant();

    public static bool IsKnown(string? id) => Array.IndexOf(Ids, NormalizeId(id)) >= 0;

    public static string DefaultLabel(string id) => NormalizeId(id) switch
    {
        DownloadsId => Awaf.Core.Loc.T("下载"),
        DocumentsId => Awaf.Core.Loc.T("文档"),
        PicturesId => Awaf.Core.Loc.T("图片"),
        MusicId => Awaf.Core.Loc.T("音乐"),
        VideosId => Awaf.Core.Loc.T("视频"),
        _ => Awaf.Core.Loc.T("聚合"),
    };

    public static string LabelFor(string? id) => DefaultLabel(NormalizeId(id));

    static string DefaultKey(string id) => NormalizeId(id) switch
    {
        DownloadsId => "下载",
        DocumentsId => "文档",
        PicturesId => "图片",
        MusicId => "音乐",
        VideosId => "视频",
        _ => "聚合",
    };

    /// <summary>Returns the localized default label for built-in categories even when the persisted name is stale.</summary>
    public static string DisplayName(LibraryCollection collection)
    {
        string id = NormalizeId(collection.Id);
        string key = DefaultKey(id);
        string name = (collection.Name ?? "").Trim();
        if (name.Length == 0 || name == key || name == Loc.T(key) || name == DefaultLabel(id)) return DefaultLabel(id);
        return name;
    }

    public static string TabTitle(string? id) => Awaf.Core.Loc.T("聚合 · ") + LabelFor(id);

    public static string IconKey(string id) => NormalizeId(id) switch
    {
        DownloadsId => "download",
        DocumentsId => "document",
        PicturesId => "image",
        MusicId => "audio",
        VideosId => "video",
        _ => "folder",
    };

    public static string Tone(string id) => NormalizeId(id) switch
    {
        DownloadsId => "mint",
        DocumentsId => "blue",
        PicturesId => "violet",
        MusicId => "rose",
        VideosId => "orange",
        _ => "slate",
    };

    /// <summary>
    /// Files matching a category:<br/>
    /// · downloads — every file kind (including unknown extensions and executables/archives)<br/>
    /// · documents — Document, Markdown, Text, Pdf, Spreadsheet, Presentation, Ebook, Config and Code<br/>
    /// · pictures — Image (Vector/SVG and Design files are not included)<br/>
    /// · music — Audio<br/>
    /// · videos — Video<br/>
    /// Folders never match; aggregation only lists files.
    /// </summary>
    public static bool MatchesCategory(string? id, FileKind kind)
    {
        if (kind == FileKind.Folder) return false;
        return NormalizeId(id) switch
        {
            DownloadsId => true,
            DocumentsId => kind is FileKind.Document or FileKind.Markdown or FileKind.Text or FileKind.Pdf
                or FileKind.Spreadsheet or FileKind.Presentation or FileKind.Ebook or FileKind.Config or FileKind.Code,
            PicturesId => kind == FileKind.Image,
            MusicId => kind == FileKind.Audio,
            VideosId => kind == FileKind.Video,
            _ => false,
        };
    }

    /// <summary>Default source directory for a category resolved from Windows known folders, or empty when unavailable.</summary>
    public static string DefaultDirectoryFor(string id)
    {
        string[] paths = DefaultDirectoriesFor(id).ToArray();
        return paths.Length > 0 ? paths[0] : "";
    }

    /// <summary>Default source directories for a category; never throws when a known folder cannot be resolved.</summary>
    public static IReadOnlyList<string> DefaultDirectoriesFor(string id)
    {
        var result = new List<string>(1);
        string? raw = NormalizeId(id) switch
        {
            DownloadsId => SafeDownloads(),
            DocumentsId => SafeFolder(Environment.SpecialFolder.MyDocuments, "Documents"),
            PicturesId => SafeFolder(Environment.SpecialFolder.MyPictures, "Pictures"),
            MusicId => SafeFolder(Environment.SpecialFolder.MyMusic, "Music"),
            VideosId => SafeFolder(Environment.SpecialFolder.MyVideos, "Videos"),
            _ => null,
        };
        if (!string.IsNullOrWhiteSpace(raw) && PathUtil.TryNormalize(raw, null, out string normalized, out _))
            result.Add(normalized);
        return result;
    }

    static string? SafeDownloads()
    {
        try
        {
            string path = ShellPlaces.DownloadsPath;
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }
        catch
        {
            return SafeFolder(Environment.SpecialFolder.UserProfile, "Downloads");
        }
    }

    static string? SafeFolder(Environment.SpecialFolder folder, string fallbackName)
    {
        try
        {
            string path = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
            if (!string.IsNullOrWhiteSpace(path)) return path;
        }
        catch
        {
            // Known folder lookup may fail in constrained profiles; fall back to the user profile folder.
        }
        string home = PathUtil.HomeDirectory;
        if (string.IsNullOrWhiteSpace(home)) return null;
        try { return Path.Combine(home, fallbackName); } catch { return null; }
    }

    public static LibraryCollection CreateDefault(string id)
    {
        string normalized = NormalizeId(id);
        return new LibraryCollection
        {
            Id = normalized,
            Name = DefaultLabel(normalized),
            Enabled = true,
            Directories = DefaultDirectoriesFor(normalized).ToList(),
        };
    }

    public static List<LibraryCollection> CreateDefaults() => [.. Ids.Select(CreateDefault)];

    /// <summary>
    /// Normalizes the persisted library list: drops null/unknown/duplicate ids, preserves the custom order of
    /// known categories, appends missing known categories with their defaults, and bounds/normalizes each source list.
    /// </summary>
    public static List<LibraryCollection> NormalizeCollections(IEnumerable<LibraryCollection>? input)
    {
        var result = new List<LibraryCollection>(Ids.Length);
        bool HasId(string id)
        {
            for (int i = 0; i < result.Count; i++)
                if (string.Equals(result[i].Id, id, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        if (input is not null)
        {
            foreach (var raw in input)
            {
                if (raw is null) continue;
                string id = NormalizeId(raw.Id);
                if (!IsKnown(id) || HasId(id)) continue;
                string name = string.IsNullOrWhiteSpace(raw.Name) ? DefaultLabel(id) : raw.Name.Trim();
                if (name.Length > 32) name = name[..32].TrimEnd();
                if (name.Length == 0) name = DefaultLabel(id);
                result.Add(new LibraryCollection
                {
                    Id = id,
                    Name = name,
                    Enabled = raw.Enabled,
                    Directories = NormalizeDirectories(raw.Directories),
                });
            }
        }
        foreach (string id in Ids)
        {
            if (!HasId(id)) result.Add(CreateDefault(id));
        }
        return result;
    }

    /// <summary>
    /// Validates a user-entered source folder path: expands env vars and ~, requires a fully-qualified path
    /// (relative paths would silently depend on the process working directory) and rejects control characters.
    /// Does not require the folder to exist so callers can decide how to report missing folders.
    /// </summary>
    public static bool TryNormalizeSource(string? raw, out string normalized, out string error)
    {
        normalized = "";
        error = "";
        string text = (raw ?? "").Trim().Trim('"').Trim();
        if (text.Length == 0)
        {
            error = Awaf.Core.Loc.T("请输入文件夹路径。");
            return false;
        }
        foreach (char c in text)
        {
            if (c < 0x20 || c == '\u007f')
            {
                error = Awaf.Core.Loc.T("路径格式无效。");
                return false;
            }
        }
        string expanded;
        try { expanded = Environment.ExpandEnvironmentVariables(text); } catch { error = Awaf.Core.Loc.T("路径格式无效。"); return false; }
        if (expanded == "~" || expanded.StartsWith("~\\", StringComparison.Ordinal) || expanded.StartsWith("~/", StringComparison.Ordinal))
            expanded = PathUtil.HomeDirectory + expanded[1..];
        if (OperatingSystem.IsWindows()) expanded = expanded.Replace('/', '\\');
        if (expanded.Length == 0 || !Path.IsPathFullyQualified(expanded))
        {
            error = Awaf.Core.Loc.T("请输入完整的文件夹路径（例如 D:\\资料 或 ~\\Documents）。");
            return false;
        }
        if (expanded.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || expanded.Contains('\0'))
        {
            error = Awaf.Core.Loc.T("路径格式无效。");
            return false;
        }
        if (!PathUtil.TryNormalize(expanded, null, out normalized, out error)) return false;
        return normalized.Length > 0;
    }

    /// <summary>Normalizes source folders: expands env vars/~, drops blank/invalid entries, dedupes case-insensitively and caps at 16.</summary>
    public static List<string> NormalizeDirectories(IEnumerable<string?>? directories)
    {
        var result = new List<string>();
        if (directories is null) return result;
        foreach (string? raw in directories)
        {
            if (result.Count >= MaxSourcesPerLibrary) break;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (!TryNormalizeSource(raw, out string normalized, out _)) continue;
            if (normalized.Length == 0) continue;
            bool duplicate = false;
            for (int i = 0; i < result.Count; i++)
                if (string.Equals(result[i], normalized, StringComparison.OrdinalIgnoreCase)) { duplicate = true; break; }
            if (!duplicate) result.Add(normalized);
        }
        return result;
    }

    public static List<LibraryCollection> CloneCollections(IEnumerable<LibraryCollection>? source)
    {
        var result = new List<LibraryCollection>();
        if (source is null) return result;
        foreach (var item in source)
            if (item is not null) result.Add(item.Clone());
        return result;
    }

    /// <summary>
    /// Builds the friendly "来源位置" hint for an aggregated file: the root folder name plus the relative
    /// folder path inside it, e.g. "Downloads / Reports / 2026". Returns empty when nothing matches.
    /// </summary>
    public static string RelativeFolder(string filePath, IReadOnlyList<string>? sources)
    {
        if (string.IsNullOrWhiteSpace(filePath) || sources is null) return "";
        string? bestRoot = null;
        foreach (string root in sources)
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            if (!IsUnder(filePath, root)) continue;
            if (bestRoot is null || root.Length > bestRoot.Length) bestRoot = root;
        }
        if (bestRoot is null) return "";
        string trimmedRoot = bestRoot.Length > 0 && (bestRoot[^1] == Path.DirectorySeparatorChar || bestRoot[^1] == Path.AltDirectorySeparatorChar)
            ? bestRoot[..^1]
            : bestRoot;
        if (trimmedRoot.Length == 0) trimmedRoot = bestRoot;
        int offset = trimmedRoot.EndsWith(Path.DirectorySeparatorChar) ? trimmedRoot.Length : trimmedRoot.Length + 1;
        if (offset >= filePath.Length) return "";
        string relative = filePath[offset..];
        int lastSep = relative.LastIndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
        string folder = lastSep > 0 ? relative[..lastSep] : "";
        string rootLabel = Path.GetFileName(trimmedRoot);
        if (string.IsNullOrEmpty(rootLabel)) rootLabel = trimmedRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (rootLabel.Length == 0) rootLabel = trimmedRoot;
        if (folder.Length == 0) return rootLabel;
        return rootLabel + " / " + folder.Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');
    }

    static bool IsUnder(string filePath, string root)
    {
        string trimmed = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (trimmed.Length == 0) trimmed = root;
        if (filePath.Length <= trimmed.Length + 1) return false;
        if (!filePath.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase)) return false;
        char next = filePath[trimmed.Length];
        if (next == Path.DirectorySeparatorChar || next == Path.AltDirectorySeparatorChar) return true;
        // Drive root passed without its trailing separator ("C:" -> "C:\...").
        return trimmed.Length == 2 && trimmed[1] == ':' && root.Length > trimmed.Length && filePath[trimmed.Length] == Path.DirectorySeparatorChar;
    }
}
