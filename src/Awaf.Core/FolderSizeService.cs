namespace Awaf.Core;

/// <summary>Result of a bounded recursive folder-size calculation.</summary>
public sealed record FolderSizeResult(
    long Bytes,
    long FileCount,
    long DirectoryCount,
    bool Truncated,
    IReadOnlyList<string> Errors);

/// <summary>
/// Bounded, allocation-light recursive folder size calculator. Reparse points are skipped so symlink/junction
/// loops cannot run away; inaccessible entries are skipped and reported; entry and depth limits keep large trees
/// predictable on the background worker.
/// </summary>
public static class FolderSizeService
{
    public const int DefaultMaxEntries = 200_000;
    public const int DefaultMaxDepth = 32;

    public static Task<FolderSizeResult> CalculateAsync(
        string folderPath,
        CancellationToken ct = default)
    {
        return Task.Run(() => Calculate(folderPath, ct: ct), ct);
    }

    public static FolderSizeResult Calculate(
        string folderPath,
        int maxEntries = DefaultMaxEntries,
        int maxDepth = DefaultMaxDepth,
        CancellationToken ct = default)
    {
        var errors = new List<string>();
        long bytes = 0;
        long files = 0;
        long directories = 0;
        long visited = 0;
        bool truncated = false;
        int entryCap = Math.Max(1, maxEntries);
        int depthCap = Math.Max(0, maxDepth);

        string root;
        try
        {
            root = PathUtil.NormalizeOrThrow(folderPath);
        }
        catch (Exception ex)
        {
            return new FolderSizeResult(0, 0, 0, false, [DirectoryLister.FriendlyError(ex)]);
        }
        if (!Directory.Exists(root))
            return new FolderSizeResult(0, 0, 0, false, [Awaf.Core.Loc.T("文件夹不存在或已被移动。")]);

        var stack = new Stack<(string Path, int Depth)>();
        stack.Push((root, 0));
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, depth) = stack.Pop();
            if (depth > depthCap)
            {
                truncated = true;
                continue;
            }
            try
            {
                var info = new DirectoryInfo(dir);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 && !string.Equals(dir, root, StringComparison.OrdinalIgnoreCase))
                {
                    directories++;
                    continue;
                }
                foreach (var entry in DirectoryLister.EnumerateChildren(dir, ct))
                {
                    ct.ThrowIfCancellationRequested();
                    if (visited >= entryCap)
                    {
                        truncated = true;
                        break;
                    }
                    visited++;
                    if (entry.IsDirectory)
                    {
                        directories++;
                        if (!entry.IsReparsePoint) stack.Push((entry.Path, depth + 1));
                    }
                    else
                    {
                        files++;
                        bytes += Math.Max(0, entry.Size);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (errors.Count < 8) errors.Add(DirectoryLister.FriendlyError(ex));
            }
            if (truncated) break;
        }
        return new FolderSizeResult(bytes, files, directories, truncated, errors);
    }
}
