using System.Diagnostics;
using System.IO.Enumeration;

namespace Awaf.Core;

public sealed record DirectoryListing(
    string Path,
    IReadOnlyList<FileEntry> AllEntries,
    IReadOnlyList<FileEntry> Entries,
    int HiddenCount,
    TimeSpan Elapsed,
    string? Error)
{
    public bool Success => Error is null;
    public int TotalCount => AllEntries.Count;
}

/// <summary>Enumerates a folder off the UI thread and builds immutable file entries.</summary>
public static class DirectoryLister
{
    static readonly EnumerationOptions s_enumeration = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    public static DirectoryListing List(string path, FileListOptions options, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        string full;
        try
        {
            full = PathUtil.NormalizeOrThrow(path);
        }
        catch (Exception ex)
        {
            return new DirectoryListing(path, [], [], 0, sw.Elapsed, ex.Message);
        }

        if (UncPath.IsServerRoot(full, out string server))
            return ListServerShares(full, server, options, sw);

        var directory = new DirectoryInfo(full);
        if (!directory.Exists)
        {
            var file = new FileInfo(full);
            if (file.Exists)
            {
                var single = FromInfo(file);
                return new DirectoryListing(Path.GetDirectoryName(full) ?? full, [single], [single], 0, sw.Elapsed, null);
            }
            return new DirectoryListing(full, [], [], 0, sw.Elapsed, Awaf.Core.Loc.T("文件夹不存在或已被移动。"));
        }

        // Fast path: System.IO.Enumeration.FileSystemEnumerable constructs FileEntry directly from the
        // Win32 find data without allocating a FileInfo/DirectoryInfo object per child (about 3x less
        // garbage and markedly faster on large flat folders). Reparse points still resolve LinkTarget.
        var all = new List<FileEntry>(64);
        int hidden = 0;
        bool showHidden = options.ShowHidden;
        try
        {
            var enumerable = new FileSystemEnumerable<FileEntry?>(
                full,
                (ref FileSystemEntry entry) =>
                {
                    ct.ThrowIfCancellationRequested();
                    FileAttributes attrs = entry.Attributes;
                    bool isHidden = (attrs & FileAttributes.Hidden) != 0;
                    bool isSystem = (attrs & FileAttributes.System) != 0;
                    if (!showHidden && (isHidden || isSystem))
                    {
                        hidden++;
                        return null;
                    }
                    return FromFileSystemEntry(ref entry, attrs);
                },
                s_enumeration);
            foreach (var item in enumerable)
            {
                if (item is not null) all.Add(item);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new DirectoryListing(full, [], [], hidden, sw.Elapsed, FriendlyError(ex));
        }

        var entries = FileSorter.Apply(all, options);
        return new DirectoryListing(full, all, entries, hidden, sw.Elapsed, null);
    }

    /// <summary>
    /// Allocation-light raw child enumeration for recursive scanners (search fallback / filename index). Hidden and
    /// system entries are included; callers apply their own filtering. Inaccessible directories yield nothing.
    /// </summary>
    static DirectoryListing ListServerShares(string path, string server, FileListOptions options, System.Diagnostics.Stopwatch sw)
    {
        NetworkShareEnumeration result;
        try
        {
            result = NetworkShareService.EnumerateShares(server);
        }
        catch (Exception ex)
        {
            return new DirectoryListing(path, [], [], 0, sw.Elapsed, FriendlyError(ex));
        }
        if (!result.Success)
            return new DirectoryListing(path, [], [], 0, sw.Elapsed, result.Error);

        var all = new List<FileEntry>(result.Shares.Count);
        int hidden = 0;
        DateTime now = DateTime.Now;
        foreach (NetworkShare share in result.Shares)
        {
            if (!options.ShowHidden && share.IsHidden)
            {
                hidden++;
                continue;
            }
            all.Add(new FileEntry(
                share.UncPath,
                share.Name,
                null,
                true,
                share.IsHidden,
                false,
                false,
                0,
                now,
                now,
                FileKind.Folder,
                null));
        }
        var sorted = FileSorter.Apply(all, options);
        return new DirectoryListing(path, all, sorted, hidden, sw.Elapsed, null);
    }

    public static IEnumerable<FileEntry> EnumerateChildren(string directory, CancellationToken ct = default)
    {
        return new FileSystemEnumerable<FileEntry>(
            directory,
            (ref FileSystemEntry entry) =>
            {
                ct.ThrowIfCancellationRequested();
                return FromFileSystemEntry(ref entry, entry.Attributes);
            },
            s_enumeration);
    }

    /// <summary>Allocation-light conversion used by the enumeration fast path.</summary>
    static FileEntry FromFileSystemEntry(ref FileSystemEntry entry, FileAttributes attrs)
    {
        bool isDirectory = (attrs & FileAttributes.Directory) != 0;
        bool isReparse = (attrs & FileAttributes.ReparsePoint) != 0;
        long size = 0;
        if (!isDirectory)
        {
            try { size = entry.Length; } catch { size = 0; }
        }
        DateTime modified, created;
        try { modified = entry.LastWriteTimeUtc.LocalDateTime; } catch { modified = DateTime.MinValue; }
        try { created = entry.CreationTimeUtc.LocalDateTime; } catch { created = DateTime.MinValue; }
        string fullPath = entry.ToFullPath();
        string? linkTarget = null;
        if (isReparse)
        {
            try { linkTarget = new FileInfo(fullPath).LinkTarget; } catch { }
        }
        string name = entry.FileName.ToString();
        string? extension = isDirectory ? null : Path.GetExtension(name);
        return new FileEntry(
            fullPath, name, extension, isDirectory,
            (attrs & FileAttributes.Hidden) != 0, (attrs & FileAttributes.System) != 0, isReparse,
            size, modified, created, FileClassifier.Classify(name, isDirectory), linkTarget);
    }

    public static FileEntry FromPath(string path)
    {
        string full = PathUtil.NormalizeOrThrow(path);
        if (Directory.Exists(full))
        {
            var di = new DirectoryInfo(full);
            return FromInfo(di, di.Attributes);
        }
        var fi = new FileInfo(full);
        return FromInfo(fi, fi.Attributes);
    }

    public static FileEntry FromInfo(FileSystemInfo info, FileAttributes? knownAttributes = null)
    {
        FileAttributes attrs;
        try { attrs = knownAttributes ?? info.Attributes; } catch { attrs = FileAttributes.Normal; }
        bool isDirectory = (attrs & FileAttributes.Directory) != 0;
        bool isReparse = (attrs & FileAttributes.ReparsePoint) != 0;
        long size = 0;
        if (!isDirectory && info is FileInfo fi)
        {
            try { size = fi.Length; } catch { size = 0; }
        }
        DateTime modified, created;
        try { modified = info.LastWriteTime; } catch { modified = DateTime.MinValue; }
        try { created = info.CreationTime; } catch { created = DateTime.MinValue; }

        string? linkTarget = null;
        if (isReparse)
        {
            try { linkTarget = info.LinkTarget; } catch { }
        }
        string name = info.Name;
        string? extension = isDirectory ? null : Path.GetExtension(name);
        return new FileEntry(
            info.FullName, name, extension, isDirectory,
            (attrs & FileAttributes.Hidden) != 0, (attrs & FileAttributes.System) != 0, isReparse,
            size, modified, created, FileClassifier.Classify(name, isDirectory), linkTarget);
    }

    public static string FriendlyError(Exception ex) => ex switch
    {
        UnauthorizedAccessException => Awaf.Core.Loc.T("没有权限访问此文件夹。"),
        DirectoryNotFoundException => Awaf.Core.Loc.T("文件夹不存在或已被移动。"),
        DriveNotFoundException => Awaf.Core.Loc.T("驱动器未就绪。"),
        IOException => Awaf.Core.Loc.T("读取文件夹失败：") + ex.Message,
        _ => ex.Message,
    };
}
