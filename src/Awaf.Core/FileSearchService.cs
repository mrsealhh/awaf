using System.Diagnostics;

namespace Awaf.Core;

public sealed record SearchHit(FileEntry Entry, string RelativeFolder, int Score);

public sealed record SearchOutcome(
    string Root,
    string Query,
    IReadOnlyList<SearchHit> Hits,
    int DirectoriesScanned,
    bool Truncated,
    TimeSpan Elapsed,
    string? Error = null);

/// <summary>
/// Name search under a folder. Runs entirely off the UI thread (the caller wraps it in Task.Run) and never follows
/// directory reparse points, so it cannot walk into cycles or leave the selected root.
/// </summary>
public static class FileSearchService
{
    static readonly EnumerationOptions s_enumeration = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    public static SearchOutcome Search(
        string root,
        string query,
        bool includeHidden = false,
        int maxResults = 1000,
        int maxDirectories = 50000,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        string fullRoot;
        try { fullRoot = PathUtil.NormalizeOrThrow(root); }
        catch (Exception ex) { return new SearchOutcome(root, query, [], 0, false, sw.Elapsed, ex.Message); }

        string[] tokens = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
            return new SearchOutcome(fullRoot, query, [], 0, false, sw.Elapsed);

        if (!Directory.Exists(fullRoot))
            return new SearchOutcome(fullRoot, query, [], 0, false, sw.Elapsed, "搜索位置不存在或已被移动。");

        var hits = new List<SearchHit>();
        var queue = new Queue<string>();
        queue.Enqueue(fullRoot);
        int dirs = 0;
        bool truncated = false;
        string? error = null;

        try
        {
            while (queue.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                if (dirs >= maxDirectories) { truncated = true; break; }
                string dir = queue.Dequeue();
                dirs++;
                IEnumerable<FileSystemInfo> children;
                try
                {
                    children = new DirectoryInfo(dir).EnumerateFileSystemInfos("*", s_enumeration);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
                {
                    continue;
                }

                foreach (var info in children)
                {
                    ct.ThrowIfCancellationRequested();
                    FileAttributes attrs;
                    try { attrs = info.Attributes; } catch { continue; }
                    bool hidden = (attrs & (FileAttributes.Hidden | FileAttributes.System)) != 0;
                    if (!includeHidden && hidden) continue;

                    bool isDir = (attrs & FileAttributes.Directory) != 0;
                    bool isReparse = (attrs & FileAttributes.ReparsePoint) != 0;
                    var entry = DirectoryLister.FromInfo(info, attrs);

                    int score = MatchScore(entry.Name, tokens);
                    if (score >= 0)
                    {
                        string relative = Path.GetRelativePath(fullRoot, dir);
                        if (relative == ".") relative = "";
                        hits.Add(new SearchHit(entry, relative, score));
                        if (hits.Count >= maxResults)
                        {
                            truncated = true;
                            break;
                        }
                    }

                    if (isDir && !isReparse) queue.Enqueue(entry.Path);
                }
                if (truncated) break;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            error = DirectoryLister.FriendlyError(ex);
        }

        hits.Sort(static (a, b) =>
        {
            int c = a.Score.CompareTo(b.Score);
            if (c != 0) return c;
            int depth = Depth(a.RelativeFolder).CompareTo(Depth(b.RelativeFolder));
            if (depth != 0) return depth;
            c = NaturalStringComparer.Instance.Compare(a.Entry.Name, b.Entry.Name);
            if (c != 0) return c;
            return string.Compare(a.RelativeFolder, b.RelativeFolder, StringComparison.OrdinalIgnoreCase);
        });

        return new SearchOutcome(fullRoot, query, hits, dirs, truncated, sw.Elapsed, error);
    }

    static int Depth(string relativeFolder) =>
        relativeFolder.Length == 0 ? 0 : relativeFolder.Count(c => c == Path.DirectorySeparatorChar) + 1;

    static int MatchScore(string name, string[] tokens)
    {
        for (int i = 0; i < tokens.Length; i++)
        {
            if (name.IndexOf(tokens[i], StringComparison.OrdinalIgnoreCase) < 0) return -1;
        }
        if (name.Equals(string.Join(' ', tokens), StringComparison.OrdinalIgnoreCase)) return 0;
        if (name.StartsWith(tokens[0], StringComparison.OrdinalIgnoreCase)) return 1;
        return 2;
    }
}
