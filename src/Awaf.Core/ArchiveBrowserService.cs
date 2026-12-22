using System.Globalization;

namespace Awaf.Core;

/// <summary>Immutable snapshot of one archive directory listing for the read-only virtual archive browser.</summary>
public sealed record ArchiveBrowseResult
{
    public static readonly IReadOnlyDictionary<string, int> EmptyDirectoryCounts =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    public bool Succeeded { get; init; }
    public bool Loading { get; init; }
    public string ArchivePath { get; init; } = "";
    public string ArchiveName { get; init; } = "";
    public string InnerDirectory { get; init; } = "";
    public string Location { get; init; } = "";
    public ArchiveFormat? Format { get; init; }
    public IReadOnlyList<FileEntry> AllEntries { get; init; } = [];
    public IReadOnlyList<FileEntry> Entries { get; init; } = [];
    public string? Error { get; init; }
    public string Message { get; init; } = "";
    public int TotalEntries { get; init; }
    public int FileCount { get; init; }
    public int DirectoryCount { get; init; }
    public int CurrentEntryCount { get; init; }
    public int SkippedEntries { get; init; }
    public long TotalUncompressedBytes { get; init; }
    public long TotalCompressedBytes { get; init; }
    public bool Truncated { get; init; }
    public IReadOnlyDictionary<string, int> DirectoryItemCounts { get; init; } = EmptyDirectoryCounts;

    public bool Success => Succeeded && !Loading && Error is null;
    public string FormatLabel => ArchiveBrowserService.FormatLabel(Format);
}

/// <summary>
/// Builds bounded read-only virtual directory listings from <see cref="ArchiveService.List"/>.
/// Entries are exposed as ordinary <see cref="FileEntry"/> rows whose Path is an
/// <c>awaf://archive/...</c> virtual location, so existing sorting, filtering, selection,
/// preview and Quick Look flows work unchanged.
/// </summary>
public static class ArchiveBrowserService
{
    public const int ListLimit = 20000;
    public const int MaxEntries = 20000;
    public const long MaxArchiveBytes = 1024L * 1024 * 1024;

    sealed class Node
    {
        public string Name = "";
        public string FullPath = "";
        public bool IsDirectory;
        public long Size;
        public long CompressedSize;
    }

    public static string FormatLabel(ArchiveFormat? format) => format switch
    {
        ArchiveFormat.Zip => "ZIP",
        ArchiveFormat.Tar => "TAR",
        ArchiveFormat.TarGz => "TAR.GZ",
        ArchiveFormat.GZip => "GZ",
        _ => "归档",
    };

    /// <summary>True for the archive file name extensions supported by archive browsing / extraction.</summary>
    public static bool IsArchiveFileName(string? nameOrPath)
    {
        if (string.IsNullOrWhiteSpace(nameOrPath)) return false;
        string name = nameOrPath.Trim();
        try { name = Path.GetFileName(name); } catch { }
        return name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Normalizes an inner directory path to '/'-joined segments without leading/trailing slashes.</summary>
    public static string NormalizeInnerPath(string? innerDirectory)
    {
        if (string.IsNullOrWhiteSpace(innerDirectory)) return "";
        string raw = innerDirectory.Replace('\\', '/');
        var parts = new List<string>();
        foreach (string part in raw.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                continue;
            }
            parts.Add(part);
        }
        return string.Join('/', parts);
    }

    public static string ArchiveNameFor(string? archivePath)
    {
        string path = archivePath ?? "";
        string name = "";
        try { name = Path.GetFileName(path); } catch { }
        return string.IsNullOrEmpty(name) ? path : name;
    }

    public static ArchiveBrowseResult LoadingState(string archivePath, string? innerDirectory = null)
    {
        string archive = archivePath ?? "";
        string inner = NormalizeInnerPath(innerDirectory);
        return new ArchiveBrowseResult
        {
            Loading = true,
            ArchivePath = archive,
            ArchiveName = ArchiveNameFor(archive),
            InnerDirectory = inner,
            Location = Locations.ArchiveLocation(archive, inner),
            Format = ArchiveService.DetectFormat(archive),
            Message = "正在读取归档…",
        };
    }

    public static ArchiveBrowseResult Failure(string archivePath, string? innerDirectory, string error, ArchiveFormat? format = null)
    {
        string archive = archivePath ?? "";
        string inner = NormalizeInnerPath(innerDirectory);
        return new ArchiveBrowseResult
        {
            ArchivePath = archive,
            ArchiveName = ArchiveNameFor(archive),
            InnerDirectory = inner,
            Location = Locations.ArchiveLocation(archive, inner),
            Format = format ?? ArchiveService.DetectFormat(archive),
            Error = error,
            Message = error,
        };
    }

    /// <summary>Lists one inner archive directory as virtual <see cref="FileEntry"/> rows (filtered and sorted).</summary>
    public static List<FileEntry> List(string archivePath, string? innerDirectory = null, FileListOptions? options = null, CancellationToken ct = default) =>
        ListDirectory(archivePath, innerDirectory, options, ct).Entries.ToList();

    /// <summary>
    /// Scans the archive with <see cref="ArchiveService.List(string, int, int, CancellationToken)"/> (bounded to
    /// 20000 scanned entries and 1 GB archive size), synthesizes implicit directories, and returns the rows for
    /// <paramref name="innerDirectory"/>. Unsafe traversal entries and TAR special/symlink entries are skipped.
    /// </summary>
    public static ArchiveBrowseResult ListDirectory(string archivePath, string? innerDirectory = null, FileListOptions? options = null, CancellationToken ct = default)
    {
        string rawArchive = archivePath ?? "";
        string normalizedInner = NormalizeInnerPath(innerDirectory);
        if (rawArchive.IndexOf('\0') >= 0)
            return FailureWithName(rawArchive, ArchiveNameFor(rawArchive), normalizedInner, "压缩包路径无效：路径包含非法字符。");
        bool pathValid = PathUtil.TryNormalize(rawArchive, null, out string normalizedArchive, out string pathError);
        string archiveFull = pathValid ? normalizedArchive : rawArchive.Trim();
        string archiveName = ArchiveNameFor(archiveFull);
        if (!pathValid)
            return FailureWithName(archiveFull, archiveName, normalizedInner, "压缩包路径无效：" + pathError);
        if (string.IsNullOrWhiteSpace(archiveFull))
            return FailureWithName(archiveFull, archiveName, normalizedInner, "未指定要浏览的压缩包。");

        ArchiveListResult listed;
        try
        {
            listed = ArchiveService.List(archiveFull, ListLimit, MaxEntries, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return FailureWithName(archiveFull, archiveName, normalizedInner, "无法读取压缩包：" + ex.Message);
        }
        if (!listed.Succeeded)
        {
            string error = string.IsNullOrWhiteSpace(listed.Error) ? listed.Message : listed.Error!;
            if (string.IsNullOrWhiteSpace(error)) error = "无法读取压缩包。";
            return new ArchiveBrowseResult
            {
                ArchivePath = archiveFull,
                ArchiveName = archiveName,
                InnerDirectory = normalizedInner,
                Location = Locations.ArchiveLocation(archiveFull, normalizedInner),
                Format = listed.Format,
                Error = error,
                Message = string.IsNullOrWhiteSpace(listed.Message) ? error : listed.Message,
            };
        }

        var dirs = new Dictionary<string, Dictionary<string, Node>>(StringComparer.OrdinalIgnoreCase);
        var canonical = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, Node> EnsureDirectory(string path)
        {
            if (dirs.TryGetValue(path, out var existing)) return existing;
            var map = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);
            dirs[path] = map;
            canonical[path] = path;
            return map;
        }
        EnsureDirectory("");

        int skipped = 0;
        foreach (var info in listed.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (info.Unsafe || info.Special) { skipped++; continue; }
            if (!TryNormalizeEntryPath(info.Name, out string[] segments) || segments.Length == 0) { skipped++; continue; }
            string parentPath = "";
            for (int i = 0; i < segments.Length; i++)
            {
                string candidatePath = i == 0 ? segments[i] : parentPath + "/" + segments[i];
                bool leaf = i == segments.Length - 1;
                bool childIsDir = !leaf || info.IsDirectory;
                var parentMap = EnsureDirectory(parentPath);
                if (!parentMap.TryGetValue(segments[i], out var node))
                {
                    node = new Node { Name = segments[i], FullPath = candidatePath, IsDirectory = childIsDir };
                    parentMap[segments[i]] = node;
                }
                else if (childIsDir)
                {
                    node.IsDirectory = true;
                }
                if (childIsDir)
                {
                    EnsureDirectory(node.FullPath);
                    parentPath = node.FullPath;
                }
                else
                {
                    if (!node.IsDirectory)
                    {
                        node.Size = info.Size;
                        node.CompressedSize = info.CompressedSize;
                    }
                    parentPath = node.FullPath;
                }
            }
        }

        string canonicalInner;
        if (normalizedInner.Length == 0)
        {
            canonicalInner = "";
        }
        else if (!canonical.TryGetValue(normalizedInner, out canonicalInner!))
        {
            string missing = $"归档中不存在文件夹“{normalizedInner}”。";
            return new ArchiveBrowseResult
            {
                ArchivePath = archiveFull,
                ArchiveName = archiveName,
                InnerDirectory = normalizedInner,
                Location = Locations.ArchiveLocation(archiveFull, normalizedInner),
                Format = listed.Format,
                Error = missing,
                Message = string.IsNullOrWhiteSpace(listed.Message) ? missing : listed.Message,
                TotalEntries = listed.TotalEntries,
                FileCount = listed.FileCount,
                DirectoryCount = listed.DirectoryCount,
                SkippedEntries = skipped,
                TotalUncompressedBytes = listed.TotalUncompressedBytes,
                TotalCompressedBytes = listed.TotalCompressedBytes,
                Truncated = listed.Truncated,
            };
        }

        var children = dirs[canonicalInner];
        var all = new List<FileEntry>(children.Count);
        foreach (var node in children.Values)
        {
            string? extension = node.IsDirectory ? null : Path.GetExtension(node.Name);
            var kind = FileClassifier.Classify(node.Name, node.IsDirectory);
            all.Add(new FileEntry(
                Locations.ArchiveLocation(archiveFull, node.FullPath),
                node.Name,
                extension,
                node.IsDirectory,
                IsHidden: false,
                IsSystem: false,
                IsReparsePoint: false,
                node.IsDirectory ? 0 : node.Size,
                DateTime.MinValue,
                DateTime.MinValue,
                kind));
        }
        var deterministic = FileSorter.Apply(all, new FileListOptions(ShowHidden: true, FoldersFirst: true));
        var filtered = FileSorter.Apply(all, options ?? new FileListOptions());
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in dirs)
        {
            string key = canonical.TryGetValue(pair.Key, out string? c) ? c : pair.Key;
            counts[key] = pair.Value.Count;
        }
        string message = string.IsNullOrWhiteSpace(listed.Message)
            ? $"共 {listed.TotalEntries.ToString(CultureInfo.InvariantCulture)} 个条目。"
            : listed.Message;
        return new ArchiveBrowseResult
        {
            Succeeded = true,
            ArchivePath = archiveFull,
            ArchiveName = archiveName,
            InnerDirectory = canonicalInner,
            Location = Locations.ArchiveLocation(archiveFull, canonicalInner),
            Format = listed.Format,
            AllEntries = deterministic,
            Entries = filtered,
            Message = message,
            TotalEntries = listed.TotalEntries,
            FileCount = listed.FileCount,
            DirectoryCount = listed.DirectoryCount,
            CurrentEntryCount = all.Count,
            SkippedEntries = skipped,
            TotalUncompressedBytes = listed.TotalUncompressedBytes,
            TotalCompressedBytes = listed.TotalCompressedBytes,
            Truncated = listed.Truncated,
            DirectoryItemCounts = counts,
        };
    }

    /// <summary>
    /// Resolves a virtual archive entry location (file or directory below the archive root) into
    /// its real archive path and normalized inner entry path.
    /// </summary>
    public static bool TryGetEntry(string? virtualPath, out string archivePath, out string entryPath)
    {
        if (Locations.TryParseArchiveLocation(virtualPath, out archivePath, out string inner) && inner.Length > 0)
        {
            entryPath = inner;
            return true;
        }
        entryPath = "";
        return false;
    }

    /// <summary>True when an archive entry path contains only safe, relative segments.</summary>
    public static bool TryNormalizeEntryPath(string? raw, out string[] segments)
    {
        segments = [];
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string name = raw.Replace('\\', '/');
        if (name.IndexOf('\0') >= 0) return false;
        if (name.StartsWith('/')) return false;
        if (name.Length >= 2 && char.IsLetter(name[0]) && name[1] == ':') return false;
        var parts = new List<string>();
        foreach (string part in name.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..") return false;
            if (part.Contains(':') || !FileNameValidator.TryValidate(part, out _)) return false;
            parts.Add(part);
        }
        if (parts.Count == 0) return false;
        segments = parts.ToArray();
        return true;
    }

    static ArchiveBrowseResult FailureWithName(string archivePath, string archiveName, string inner, string error) => new()
    {
        ArchivePath = archivePath,
        ArchiveName = archiveName,
        InnerDirectory = inner,
        Location = Locations.ArchiveLocation(archivePath, inner),
        Format = ArchiveService.DetectFormat(archivePath),
        Error = error,
        Message = error,
    };
}
