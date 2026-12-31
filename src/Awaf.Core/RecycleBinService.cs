using System.Security.Principal;

namespace Awaf.Core;

public enum RecycleEntryStatus { Ready, MissingPayload }

public enum RecycleSortColumn { Name, OriginalPath, DeletedAt, Size }

/// <summary>One Windows Recycle Bin record ($I metadata paired with an optional $R payload).</summary>
public sealed record RecycleEntry(
    string OriginalPath,
    string Name,
    string PayloadPath,
    long Size,
    DateTime DeletedAt,
    bool IsDirectory,
    string Drive,
    RecycleEntryStatus Status,
    string InfoPath = "")
{
    public bool IsReady => Status == RecycleEntryStatus.Ready;

    public string StatusLabel => Status switch
    {
        RecycleEntryStatus.Ready => Awaf.Core.Loc.T("可还原"),
        _ => Awaf.Core.Loc.T("文件缺失"),
    };
}

public sealed record RecycleListing(
    IReadOnlyList<RecycleEntry> Entries,
    IReadOnlyList<string> Warnings,
    bool Loading,
    string? Error,
    DateTime LoadedAt)
{
    public bool Success => Error is null && !Loading;

    public static RecycleListing LoadingState() => new([], [], true, null, DateTime.MinValue);
    public static RecycleListing ErrorState(string error) => new([], [], false, string.IsNullOrWhiteSpace(error) ? Awaf.Core.Loc.T("无法读取回收站。") : error, DateTime.Now);
}

public sealed record RecycleListResult(IReadOnlyList<RecycleEntry> Entries, IReadOnlyList<string> Warnings)
{
    public static RecycleListResult Empty { get; } = new([], []);

    public int Count => Entries.Count;
}

/// <summary>
/// Reads Windows Recycle Bin $I/$R pairs directly from each ready fixed drive (or an injected
/// $Recycle.Bin-shaped root for tests), parses $I metadata, filters/sorts entries and permanently
/// deletes or restores selected pairs without shell dialogs or administrator rights.
/// </summary>
public static class RecycleBinService
{
    const int MaxWarnings = 32;

    /// <summary>Scans all accessible records and returns them newest-deleted first.</summary>
    public static IReadOnlyList<RecycleEntry> List(string? recycleBinRootOverride = null) =>
        Scan(recycleBinRootOverride).Entries;

    /// <summary>
    /// Scans every ready fixed drive's $Recycle.Bin (all accessible per-user SID folders, preferring the
    /// current user). When <paramref name="recycleBinRootOverride"/> is supplied only that directory is scanned.
    /// </summary>
    public static RecycleListResult Scan(string? recycleBinRootOverride = null, CancellationToken ct = default)
    {
        var entries = new List<RecycleEntry>();
        var warnings = new List<string>();
        if (!string.IsNullOrWhiteSpace(recycleBinRootOverride))
        {
            ScanBinRoot(recycleBinRootOverride!, entries, warnings, isOverride: true, ct);
        }
        else if (!OperatingSystem.IsWindows())
        {
            AddWarning(warnings, Awaf.Core.Loc.T("回收站仅受 Windows 支持。"));
        }
        else
        {
            var drives = new List<DriveInfo>();
            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (drive.IsReady && drive.DriveType == DriveType.Fixed) drives.Add(drive);
                    }
                    catch { }
                }
            }
            catch { }
            foreach (var drive in drives)
            {
                ct.ThrowIfCancellationRequested();
                string root;
                try { root = Path.Combine(drive.RootDirectory.FullName, "$Recycle.Bin"); }
                catch { continue; }
                if (!Directory.Exists(root)) continue;
                ScanBinRoot(root, entries, warnings, isOverride: false, ct);
            }
        }

        entries.Sort((a, b) =>
        {
            int byDate = b.DeletedAt.CompareTo(a.DeletedAt);
            if (byDate != 0) return byDate;
            int byPath = string.Compare(a.OriginalPath, b.OriginalPath, StringComparison.OrdinalIgnoreCase);
            return byPath != 0 ? byPath : string.CompareOrdinal(a.PayloadPath, b.PayloadPath);
        });
        return new RecycleListResult(entries, warnings);
    }

    static void ScanBinRoot(string binRoot, List<RecycleEntry> entries, List<string> warnings, bool isOverride, CancellationToken ct)
    {
        if (!Directory.Exists(binRoot))
        {
            if (isOverride) AddWarning(warnings, Awaf.Core.Loc.T("回收站目录不存在：") + binRoot);
            return;
        }

        string currentSid = "";
        try { currentSid = WindowsIdentity.GetCurrent().User?.Value ?? ""; } catch { }

        var sidDirectories = new List<string>();
        try
        {
            // An override root may itself contain $I/$R files (useful for isolated tests) or SID folders.
            if (isOverride && Directory.EnumerateFiles(binRoot, "$I*", SearchOption.TopDirectoryOnly).Any())
                sidDirectories.Add(binRoot);
            sidDirectories.AddRange(Directory.GetDirectories(binRoot));
        }
        catch (Exception)
        {
            AddWarning(warnings, Awaf.Core.Loc.T("无法访问回收站目录：") + binRoot);
            return;
        }

        sidDirectories.Sort((a, b) =>
        {
            int rankA = currentSid.Length > 0 && Path.GetFileName(a).Equals(currentSid, StringComparison.OrdinalIgnoreCase) ? 0 : 1;
            int rankB = currentSid.Length > 0 && Path.GetFileName(b).Equals(currentSid, StringComparison.OrdinalIgnoreCase) ? 0 : 1;
            int rank = rankA.CompareTo(rankB);
            return rank != 0 ? rank : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        });

        foreach (string sidDir in sidDirectories)
        {
            ct.ThrowIfCancellationRequested();
            ScanSidDirectory(sidDir, entries, warnings, ct);
        }
    }

    static void ScanSidDirectory(string sidDir, List<RecycleEntry> entries, List<string> warnings, CancellationToken ct)
    {
        string[] infoFiles;
        try
        {
            infoFiles = Directory.GetFiles(sidDir, "$I*", SearchOption.TopDirectoryOnly);
        }
        catch (Exception)
        {
            AddWarning(warnings, Awaf.Core.Loc.T("无法访问回收站目录：") + sidDir);
            return;
        }
        Array.Sort(infoFiles, StringComparer.OrdinalIgnoreCase);

        foreach (string infoPath in infoFiles)
        {
            ct.ThrowIfCancellationRequested();
            string infoName = Path.GetFileName(infoPath);
            if (!infoName.StartsWith("$I", StringComparison.Ordinal)) continue;
            string payloadPath = Path.Combine(sidDir, "$R" + infoName[2..]);
            bool payloadIsDirectory = false;
            bool payloadExists = false;
            try
            {
                payloadIsDirectory = Directory.Exists(payloadPath);
                payloadExists = payloadIsDirectory || File.Exists(payloadPath);
            }
            catch { }

            if (!RecycleBinRestore.TryReadInfoRecord(infoPath, out var record) || record.OriginalPath.Length == 0)
            {
                AddWarning(warnings, Awaf.Core.Loc.T("跳过损坏的回收站记录：") + infoName);
                continue;
            }

            string originalPath = record.OriginalPath;
            string name = "";
            try { name = Path.GetFileName(originalPath.TrimEnd('\\', '/')); } catch { }
            if (string.IsNullOrEmpty(name)) name = Path.GetFileName(payloadPath);

            long size = payloadIsDirectory ? 0 : Math.Max(0, record.FileSize);
            if (!payloadIsDirectory && payloadExists && size == 0)
            {
                try
                {
                    long actual = new FileInfo(payloadPath).Length;
                    if (actual > 0) size = actual;
                }
                catch { }
            }

            DateTime deletedAt = ToLocalDateTime(record.DeletedFileTime);
            string drive = "";
            try { drive = Path.GetPathRoot(payloadPath) ?? ""; } catch { }
            entries.Add(new RecycleEntry(
                originalPath,
                name,
                payloadPath,
                size,
                deletedAt,
                payloadIsDirectory,
                drive,
                payloadExists ? RecycleEntryStatus.Ready : RecycleEntryStatus.MissingPayload,
                infoPath));
        }

        // Surface orphaned $R payloads (missing or unreadable $I metadata) as a bounded warning.
        try
        {
            foreach (string payloadPath in Directory.EnumerateFileSystemEntries(sidDir, "$R*", SearchOption.TopDirectoryOnly))
            {
                ct.ThrowIfCancellationRequested();
                string payloadName = Path.GetFileName(payloadPath);
                if (!payloadName.StartsWith("$R", StringComparison.Ordinal)) continue;
                string infoPath = Path.Combine(sidDir, "$I" + payloadName[2..]);
                if (File.Exists(infoPath)) continue;
                AddWarning(warnings, Awaf.Core.Loc.T("回收站中发现缺少元数据的项目：") + payloadName);
            }
        }
        catch { }
    }

    static DateTime ToLocalDateTime(long fileTime)
    {
        if (fileTime <= 0) return DateTime.MinValue;
        try { return DateTime.FromFileTimeUtc(fileTime).ToLocalTime(); }
        catch { return DateTime.MinValue; }
    }

    static void AddWarning(List<string> warnings, string message)
    {
        if (warnings.Count >= MaxWarnings) return;
        if (warnings.Contains(message, StringComparer.Ordinal)) return;
        warnings.Add(message);
    }

    /// <summary>Filters by name or original path tokens and sorts by one of the Recycle Bin columns.</summary>
    public static List<RecycleEntry> FilterAndSort(
        IEnumerable<RecycleEntry> entries,
        string? filter,
        RecycleSortColumn sort = RecycleSortColumn.Name,
        bool descending = false)
    {
        string[] tokens = FileSorter.SplitFilter(filter);
        var list = new List<RecycleEntry>();
        foreach (var entry in entries)
        {
            bool matches = true;
            for (int t = 0; t < tokens.Length; t++)
            {
                if (entry.Name.Contains(tokens[t], StringComparison.OrdinalIgnoreCase)) continue;
                if (entry.OriginalPath.Contains(tokens[t], StringComparison.OrdinalIgnoreCase)) continue;
                matches = false;
                break;
            }
            if (matches) list.Add(entry);
        }
        list.Sort((a, b) =>
        {
            int result = sort switch
            {
                RecycleSortColumn.OriginalPath => NaturalStringComparer.Instance.Compare(a.OriginalPath, b.OriginalPath),
                RecycleSortColumn.DeletedAt => a.DeletedAt.CompareTo(b.DeletedAt),
                RecycleSortColumn.Size => a.Size.CompareTo(b.Size),
                _ => NaturalStringComparer.Instance.Compare(a.Name, b.Name),
            };
            if (result == 0 && sort != RecycleSortColumn.Name)
                result = NaturalStringComparer.Instance.Compare(a.Name, b.Name);
            if (result == 0)
                result = string.CompareOrdinal(a.PayloadPath, b.PayloadPath);
            return descending ? -result : result;
        });
        return list;
    }

    /// <summary>Restores the given entries to their original locations, deleting the paired $I records.</summary>
    public static Task<FileOperationResult> RestoreAsync(IReadOnlyList<RecycleEntry> entries, CancellationToken ct = default) =>
        RecycleBinRestore.RestoreAsync(entries, ct);

    /// <summary>Permanently deletes the selected pair(s) ($R payload and $I metadata); this cannot be undone.</summary>
    public static Task<FileOperationResult> DeletePermanentlyAsync(IReadOnlyList<RecycleEntry> entries, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var items = new List<FileOperationItem>();
            var errors = new List<string>();
            if (entries is null || entries.Count == 0) return new FileOperationResult(items, errors);
            if (!OperatingSystem.IsWindows())
                return FileOperationResult.Failure(Awaf.Core.Loc.T("回收站仅受 Windows 支持。"));

            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                string name = string.IsNullOrWhiteSpace(entry.Name) ? Path.GetFileName(entry.OriginalPath) : entry.Name;
                if (string.IsNullOrEmpty(name)) name = entry.PayloadPath;
                if (!IsRecyclePair(entry))
                {
                    errors.Add(Awaf.Core.Loc.T($"无法删除“{name}”：回收站记录路径无效。"));
                    continue;
                }
                try
                {
                    bool isDirectory = false;
                    string payload = entry.PayloadPath;
                    if (Directory.Exists(payload))
                    {
                        isDirectory = true;
                        DeleteDirectoryRobust(payload);
                    }
                    else if (File.Exists(payload))
                    {
                        DeleteFileRobust(payload);
                    }
                    if (File.Exists(entry.InfoPath)) DeleteFileRobust(entry.InfoPath);
                    items.Add(new FileOperationItem(entry.OriginalPath, "", isDirectory));
                }
                catch (Exception ex)
                {
                    errors.Add(Awaf.Core.Loc.T($"无法删除“{name}”：{DirectoryLister.FriendlyError(ex)}"));
                }
            }
            return new FileOperationResult(items, errors);
        }, ct);
    }

    /// <summary>Permanently deletes all accessible Recycle Bin entries (scanning when entries are not provided).</summary>
    public static Task<FileOperationResult> EmptyAsync(
        IReadOnlyList<RecycleEntry>? entries = null,
        string? recycleBinRootOverride = null,
        CancellationToken ct = default)
    {
        IReadOnlyList<RecycleEntry> targets = entries ?? Scan(recycleBinRootOverride, ct).Entries;
        if (targets.Count == 0)
            return Task.FromResult(new FileOperationResult([], []));
        return DeletePermanentlyAsync(targets, ct);
    }

    static bool IsRecyclePair(RecycleEntry entry)
    {
        string info = entry.InfoPath ?? "";
        string payload = entry.PayloadPath ?? "";
        if (info.Length == 0 || payload.Length == 0) return false;
        string infoDir, payloadDir;
        string infoName, payloadName;
        try
        {
            infoDir = Path.GetDirectoryName(info) ?? "";
            payloadDir = Path.GetDirectoryName(payload) ?? "";
            infoName = Path.GetFileName(info);
            payloadName = Path.GetFileName(payload);
        }
        catch { return false; }
        if (infoDir.Length == 0 || !string.Equals(Path.TrimEndingDirectorySeparator(infoDir), Path.TrimEndingDirectorySeparator(payloadDir), StringComparison.OrdinalIgnoreCase))
            return false;
        if (!infoName.StartsWith("$I", StringComparison.Ordinal) || !payloadName.StartsWith("$R", StringComparison.Ordinal))
            return false;
        return string.Equals(infoName[2..], payloadName[2..], StringComparison.OrdinalIgnoreCase);
    }

    static void DeleteFileRobust(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        }
        catch { }
        File.Delete(path);
    }

    static void DeleteDirectoryRobust(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
            ClearReadOnlyTree(path);
            Directory.Delete(path, recursive: true);
        }
    }

    static void ClearReadOnlyTree(string root)
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var attributes = File.GetAttributes(file);
                    if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
                }
                catch { }
            }
            foreach (string dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var attributes = File.GetAttributes(dir);
                    if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(dir, attributes & ~FileAttributes.ReadOnly);
                }
                catch { }
            }
        }
        catch { }
    }
}
