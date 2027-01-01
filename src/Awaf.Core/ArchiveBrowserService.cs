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
    /// <summary>Normalized entry paths of nested archives inside the outer archive (empty for single-level).</summary>
    public IReadOnlyList<string> NestedArchivePaths { get; init; } = [];
    /// <summary>Real (outer or cached nested) archive file path actually read for this listing.</summary>
    public string ResolvedArchivePath { get; init; } = "";

    public bool Success => Succeeded && !Loading && Error is null;
    public bool IsNested => NestedArchivePaths.Count > 0;
    public string FormatLabel => ArchiveBrowserService.FormatLabel(Format);
    public string ArchiveChainLabel => ArchiveBrowserService.ChainLabel(ArchiveName, NestedArchivePaths);
}

/// <summary>
/// Builds bounded read-only virtual directory listings from <see cref="ArchiveService.List"/> and
/// the system bsdtar bridge for 7z/RAR. Entries are exposed as ordinary <see cref="FileEntry"/> rows
/// whose Path is an <c>awaf://archive/...</c> virtual location, so existing sorting, filtering,
/// selection, preview and Quick Look flows work unchanged. Nested archives extend the location with
/// additional percent-encoded <c>!/&lt;entry&gt;</c> chain segments.
/// </summary>
public static class ArchiveBrowserService
{
    public const int ListLimit = 20000;
    public const int MaxEntries = 20000;
    public const long MaxArchiveBytes = 1024L * 1024 * 1024;

    static readonly Lazy<ArchiveNestedCache> s_defaultNestedCache = new(static () => new ArchiveNestedCache());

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
        ArchiveFormat.SevenZip => "7Z",
        ArchiveFormat.Rar => "RAR",
        _ => Awaf.Core.Loc.T("归档"),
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
            || name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
            || ArchiveService.IsSystemArchiveName(name);
    }

    /// <summary>Detects the browse format, including best-effort 7z/RAR support through system bsdtar.</summary>
    public static ArchiveFormat? DetectBrowseFormat(string? archivePath)
    {
        ArchiveFormat? system = ArchiveService.DetectSystemArchiveFormatByExtension(archivePath);
        return system ?? ArchiveService.DetectFormat(archivePath);
    }

    /// <summary>Human readable chain label such as "outer.zip › inner.zip".</summary>
    public static string ChainLabel(string archiveName, IReadOnlyList<string>? nestedArchivePaths)
    {
        if (nestedArchivePaths is null || nestedArchivePaths.Count == 0) return archiveName;
        var parts = new List<string> { archiveName };
        foreach (string link in nestedArchivePaths)
            parts.AddRange(link.Split('/', StringSplitOptions.RemoveEmptyEntries));
        return string.Join(" › ", parts);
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

    static ArchiveFormat? DetectChainFormat(ArchiveLocationChain chain)
    {
        if (chain.NestedArchivePaths.Count > 0)
            return DetectBrowseFormat(chain.NestedArchivePaths[^1]);
        return DetectBrowseFormat(chain.OuterArchivePath);
    }

    static string[] NormalizeNestedLinks(IReadOnlyList<string>? nestedArchivePaths)
    {
        if (nestedArchivePaths is null || nestedArchivePaths.Count == 0) return [];
        var links = new string[nestedArchivePaths.Count];
        for (int i = 0; i < links.Length; i++) links[i] = NormalizeInnerPath(nestedArchivePaths[i]);
        return links;
    }

    static ArchiveLocationChain CanonicalChain(ArchiveLocationChain chain, string? inner = null) =>
        new(chain.OuterArchivePath, chain.NestedArchivePaths, inner ?? chain.InnerDirectory);

    public static ArchiveBrowseResult LoadingState(string archivePath, string? innerDirectory = null) =>
        LoadingState(Locations.CreateArchiveChain(archivePath, null, innerDirectory));

    public static ArchiveBrowseResult LoadingState(ArchiveLocationChain chain)
    {
        string archive = chain.OuterArchivePath ?? "";
        string inner = NormalizeInnerPath(chain.InnerDirectory);
        string[] nested = NormalizeNestedLinks(chain.NestedArchivePaths);
        var canonical = new ArchiveLocationChain(archive, nested, inner);
        return new ArchiveBrowseResult
        {
            Loading = true,
            ArchivePath = archive,
            ArchiveName = ArchiveNameFor(archive),
            InnerDirectory = inner,
            Location = Locations.ArchiveLocation(canonical),
            Format = DetectChainFormat(canonical),
            Message = Awaf.Core.Loc.T("正在读取归档…"),
            NestedArchivePaths = nested,
        };
    }

    public static ArchiveBrowseResult Failure(string archivePath, string? innerDirectory, string error, ArchiveFormat? format = null) =>
        FailureWithName(archivePath ?? "", ArchiveNameFor(archivePath), NormalizeInnerPath(innerDirectory), error, [], format);

    public static ArchiveBrowseResult Failure(ArchiveLocationChain chain, string error, ArchiveFormat? format = null)
    {
        string[] nested = NormalizeNestedLinks(chain.NestedArchivePaths);
        string inner = NormalizeInnerPath(chain.InnerDirectory);
        return FailureWithName(chain.OuterArchivePath ?? "", ArchiveNameFor(chain.OuterArchivePath), inner, error, nested, format);
    }

    /// <summary>Lists one inner archive directory as virtual <see cref="FileEntry"/> rows (filtered and sorted).</summary>
    public static List<FileEntry> List(string archivePath, string? innerDirectory = null, FileListOptions? options = null, CancellationToken ct = default) =>
        ListDirectory(archivePath, innerDirectory, options, ct).Entries.ToList();

    /// <summary>
    /// Lists one inner archive directory (single-level v0.8 API). Uses the shared bounded nested
    /// archive cache only when the location contains nested archive chain segments.
    /// </summary>
    public static ArchiveBrowseResult ListDirectory(string archivePath, string? innerDirectory = null, FileListOptions? options = null, CancellationToken ct = default) =>
        ListDirectoryWithCache(Locations.CreateArchiveChain(archivePath ?? "", null, innerDirectory), options, null, ct);

    /// <summary>
    /// Lists the directory of the deepest archive in <paramref name="chain"/> using the supplied
    /// bounded nested archive cache (or the shared cache when null).
    /// </summary>
    public static ArchiveBrowseResult ListDirectoryWithCache(
        ArchiveLocationChain chain,
        FileListOptions? options = null,
        ArchiveNestedCache? nestedCache = null,
        CancellationToken ct = default)
    {
        string rawArchive = chain.OuterArchivePath ?? "";
        string normalizedInner = NormalizeInnerPath(chain.InnerDirectory);
        string[] rawNested = chain.NestedArchivePaths?.ToArray() ?? [];

        if (rawArchive.IndexOf('\0') >= 0)
            return FailureWithName(rawArchive, ArchiveNameFor(rawArchive), normalizedInner, Awaf.Core.Loc.T("压缩包路径无效：路径包含非法字符。"), rawNested);
        bool pathValid = PathUtil.TryNormalize(rawArchive, null, out string normalizedArchive, out string pathError);
        string archiveFull = pathValid ? normalizedArchive : rawArchive.Trim();
        string archiveName = ArchiveNameFor(archiveFull);
        if (!pathValid)
            return FailureWithName(archiveFull, archiveName, normalizedInner, Awaf.Core.Loc.T("压缩包路径无效：") + pathError, rawNested);
        if (string.IsNullOrWhiteSpace(archiveFull))
            return FailureWithName(archiveFull, archiveName, normalizedInner, Awaf.Core.Loc.T("未指定要浏览的压缩包。"), rawNested);

        var nestedLinks = new List<string>(rawNested.Length);
        foreach (string rawLink in rawNested)
        {
            if (!TryNormalizeEntryPath(rawLink, out string[] segments) || segments.Length == 0 ||
                !string.Equals(string.Join('/', segments), rawLink, StringComparison.Ordinal))
                return FailureWithName(archiveFull, archiveName, normalizedInner, Awaf.Core.Loc.T($"嵌套归档路径“{rawLink}”无效。"), rawNested);
            nestedLinks.Add(rawLink);
        }
        string[] nested = nestedLinks.ToArray();
        var canonicalChain = new ArchiveLocationChain(archiveFull, nested, normalizedInner);
        string resolvedArchive = archiveFull;
        if (nested.Length > 0)
        {
            ArchiveNestedCache cache = nestedCache ?? s_defaultNestedCache.Value;
            ArchiveNestedResolveResult resolved;
            try
            {
                resolved = cache.Resolve(archiveFull, nested, ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                return FailureWithName(archiveFull, archiveName, normalizedInner, Awaf.Core.Loc.T("无法打开嵌套归档：") + ex.Message, nested);
            }
            if (!resolved.Succeeded)
                return FailureWithName(archiveFull, archiveName, normalizedInner, resolved.Error ?? Awaf.Core.Loc.T("无法打开嵌套归档。"), nested, DetectChainFormat(canonicalChain));
            resolvedArchive = resolved.ArchivePath;
        }

        ArchiveListResult listed;
        try
        {
            listed = ArchiveService.IsSystemArchiveName(resolvedArchive)
                ? ArchiveService.ListSystemArchive(resolvedArchive, ListLimit, MaxEntries, ct)
                : ArchiveService.List(resolvedArchive, ListLimit, MaxEntries, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return FailureWithName(archiveFull, archiveName, normalizedInner, Awaf.Core.Loc.T("无法读取压缩包：") + ex.Message, nested);
        }
        if (!listed.Succeeded)
        {
            string error = string.IsNullOrWhiteSpace(listed.Error) ? listed.Message : listed.Error!;
            if (string.IsNullOrWhiteSpace(error)) error = Awaf.Core.Loc.T("无法读取压缩包。");
            return new ArchiveBrowseResult
            {
                ArchivePath = archiveFull,
                ArchiveName = archiveName,
                InnerDirectory = normalizedInner,
                Location = Locations.ArchiveLocation(canonicalChain),
                Format = listed.Format,
                Error = error,
                Message = string.IsNullOrWhiteSpace(listed.Message) ? error : listed.Message,
                NestedArchivePaths = nested,
                ResolvedArchivePath = resolvedArchive,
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
            string missing = Awaf.Core.Loc.T($"归档中不存在文件夹“{normalizedInner}”。");
            return new ArchiveBrowseResult
            {
                ArchivePath = archiveFull,
                ArchiveName = archiveName,
                InnerDirectory = normalizedInner,
                Location = Locations.ArchiveLocation(canonicalChain),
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
                NestedArchivePaths = nested,
                ResolvedArchivePath = resolvedArchive,
            };
        }

        var children = dirs[canonicalInner];
        var all = new List<FileEntry>(children.Count);
        foreach (var node in children.Values)
        {
            string? extension = node.IsDirectory ? null : Path.GetExtension(node.Name);
            var kind = FileClassifier.Classify(node.Name, node.IsDirectory);
            var entryChain = new ArchiveLocationChain(archiveFull, nested, node.FullPath);
            all.Add(new FileEntry(
                Locations.ArchiveLocation(entryChain),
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
            ? Awaf.Core.Loc.T($"共 {listed.TotalEntries.ToString(CultureInfo.InvariantCulture)} 个条目。")
            : listed.Message;
        var finalChain = new ArchiveLocationChain(archiveFull, nested, canonicalInner);
        return new ArchiveBrowseResult
        {
            Succeeded = true,
            ArchivePath = archiveFull,
            ArchiveName = archiveName,
            InnerDirectory = canonicalInner,
            Location = Locations.ArchiveLocation(finalChain),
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
            NestedArchivePaths = nested,
            ResolvedArchivePath = resolvedArchive,
        };
    }

    /// <summary>
    /// Resolves a virtual archive entry location (file or directory below the archive root) into
    /// its real archive path and normalized inner entry path.
    /// </summary>
    public static bool TryGetEntry(string? virtualPath, out string archivePath, out string entryPath)
    {
        archivePath = "";
        if (Locations.TryParseArchiveChain(virtualPath, out ArchiveLocationChain chain) && chain.InnerDirectory.Length > 0)
        {
            archivePath = chain.OuterArchivePath;
            entryPath = chain.InnerDirectory;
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

    static ArchiveBrowseResult FailureWithName(
        string archivePath,
        string archiveName,
        string inner,
        string error,
        string[]? nested = null,
        ArchiveFormat? format = null)
    {
        string[] links = nested ?? [];
        var chain = new ArchiveLocationChain(archivePath, links, inner);
        return new ArchiveBrowseResult
        {
            ArchivePath = archivePath,
            ArchiveName = archiveName,
            InnerDirectory = inner,
            Location = Locations.ArchiveLocation(chain),
            Format = format ?? DetectChainFormat(chain),
            Error = error,
            Message = error,
            NestedArchivePaths = links,
        };
    }
}
