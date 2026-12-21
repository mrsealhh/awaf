using System.Diagnostics;

namespace Awaf.Core;

public sealed record FileOperationProgress(
    string Kind,
    string CurrentName,
    int Completed,
    int Total,
    long BytesDone,
    long BytesTotal);

public sealed record FileOperationItem(string Source, string Destination, bool IsDirectory);

public sealed record FileOperationResult(
    IReadOnlyList<FileOperationItem> Items,
    IReadOnlyList<string> Errors)
{
    public bool Succeeded => Errors.Count == 0;
    public static FileOperationResult Success(params FileOperationItem[] items) => new(items, []);
    public static FileOperationResult Failure(string error) => new([], [error]);
}

/// <summary>
/// File-system mutations with progress, cancellation and deterministic conflict handling.
/// Copying into a folder uses the " - Copy" naming convention; moves and renames use "name (2)".
/// </summary>
public sealed class FileOperationService
{
    static readonly EnumerationOptions s_enumeration = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    sealed record WorkItem(string Source, string Destination, bool IsDirectory, long Size);
    sealed record WorkGroup(string Source, string Destination, bool IsDirectory, List<WorkItem> Plan);

    public Task<FileOperationResult> CreateFolderAsync(string parentDirectory, string name, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            if (!FileNameValidator.TryValidateFolderName(name, out string error)) return FileOperationResult.Failure(error);
            try
            {
                string parent = PathUtil.NormalizeOrThrow(parentDirectory);
                if (!Directory.Exists(parent)) return FileOperationResult.Failure("目标文件夹不存在。");
                string dest = Path.Combine(parent, name);
                if (PathUtil.Exists(dest)) return FileOperationResult.Failure("已存在同名文件或文件夹。");
                Directory.CreateDirectory(dest);
                return FileOperationResult.Success(new FileOperationItem("", dest, true));
            }
            catch (Exception ex) { return FileOperationResult.Failure(DirectoryLister.FriendlyError(ex)); }
        }, ct);
    }

    public Task<FileOperationResult> CreateFileAsync(string parentDirectory, string name, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            if (!FileNameValidator.TryValidate(name, out string error)) return FileOperationResult.Failure(error);
            try
            {
                string parent = PathUtil.NormalizeOrThrow(parentDirectory);
                if (!Directory.Exists(parent)) return FileOperationResult.Failure("目标文件夹不存在。");
                string dest = Path.Combine(parent, name);
                if (PathUtil.Exists(dest)) return FileOperationResult.Failure("已存在同名文件或文件夹。");
                using (File.Create(dest)) { }
                return FileOperationResult.Success(new FileOperationItem("", dest, false));
            }
            catch (Exception ex) { return FileOperationResult.Failure(DirectoryLister.FriendlyError(ex)); }
        }, ct);
    }

    public Task<FileOperationResult> RenameAsync(string path, string newName, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            if (!FileNameValidator.TryValidate(newName, out string error)) return FileOperationResult.Failure(error);
            try
            {
                string src = PathUtil.NormalizeOrThrow(path);
                bool isDir = Directory.Exists(src);
                if (!isDir && !File.Exists(src)) return FileOperationResult.Failure("项目不存在或已被移动。");
                string? parent = Path.GetDirectoryName(src);
                if (string.IsNullOrEmpty(parent)) return FileOperationResult.Failure("无法重命名根目录。");
                string dest = Path.Combine(parent, newName);
                if (string.Equals(src, dest, StringComparison.Ordinal)) return FileOperationResult.Success();
                bool sameIgnoringCase = string.Equals(src, dest, StringComparison.OrdinalIgnoreCase);
                if (!sameIgnoringCase && PathUtil.Exists(dest)) return FileOperationResult.Failure($"已存在名为“{newName}”的项目。");

                if (sameIgnoringCase)
                {
                    string temp = Path.Combine(parent, ".awaf-rename-" + Guid.NewGuid().ToString("N"));
                    MoveRaw(src, temp, isDir);
                    try { MoveRaw(temp, dest, isDir); }
                    catch
                    {
                        try { MoveRaw(temp, src, isDir); } catch { }
                        throw;
                    }
                }
                else
                {
                    MoveRaw(src, dest, isDir);
                }
                return FileOperationResult.Success(new FileOperationItem(src, dest, isDir));
            }
            catch (Exception ex) { return FileOperationResult.Failure(DirectoryLister.FriendlyError(ex)); }
        }, ct);
    }

    public Task<FileOperationResult> CopyAsync(
        IReadOnlyList<string> sources,
        string destinationDirectory,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(() => CopyCore(sources, destinationDirectory, progress, ct), ct);
    }

    public Task<FileOperationResult> MoveAsync(
        IReadOnlyList<string> sources,
        string destinationDirectory,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(() => MoveCore(sources, destinationDirectory, progress, ct), ct);
    }

    public Task<FileOperationResult> DeletePermanentAsync(
        IReadOnlyList<string> paths,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var items = new List<FileOperationItem>();
            var errors = new List<string>();
            int completed = 0;
            foreach (string raw in paths)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    string path = PathUtil.NormalizeOrThrow(raw);
                    bool isDir = Directory.Exists(path);
                    if (!isDir && !File.Exists(path)) { errors.Add($"找不到“{Path.GetFileName(path)}”。"); continue; }
                    DeletePathPermanently(path);
                    items.Add(new FileOperationItem(path, "", isDir));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { errors.Add(DirectoryLister.FriendlyError(ex)); }
                completed++;
                progress?.Report(new FileOperationProgress("删除", Path.GetFileName(raw), completed, paths.Count, completed, paths.Count));
            }
            return new FileOperationResult(items, errors);
        }, ct);
    }

    public Task<FileOperationResult> DeleteToRecycleBinAsync(
        IReadOnlyList<string> paths,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var items = new List<FileOperationItem>();
            var errors = new List<string>();
            if (!OperatingSystem.IsWindows())
                return FileOperationResult.Failure("回收站仅受 Windows 支持。");
            int completed = 0;
            foreach (string raw in paths)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    string path = PathUtil.NormalizeOrThrow(raw);
                    bool isDir = Directory.Exists(path);
                    if (!isDir && !File.Exists(path)) { errors.Add($"找不到“{Path.GetFileName(path)}”。"); continue; }
                    if (isDir)
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,
                            Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
                    else
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,
                            Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
                    items.Add(new FileOperationItem(path, "", isDir));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { errors.Add($"无法将“{Path.GetFileName(raw)}”移到回收站：{DirectoryLister.FriendlyError(ex)}"); }
                completed++;
                progress?.Report(new FileOperationProgress("移到回收站", Path.GetFileName(raw), completed, paths.Count, completed, paths.Count));
            }
            return new FileOperationResult(items, errors);
        }, ct);
    }

    // ---- Core copy ---------------------------------------------------------------------------------------

    FileOperationResult CopyCore(IReadOnlyList<string> sources, string destinationDirectory, IProgress<FileOperationProgress>? progress, CancellationToken ct)
    {
        var errors = new List<string>();
        var groups = new List<WorkGroup>();
        string destDir;
        try
        {
            destDir = PathUtil.NormalizeOrThrow(destinationDirectory);
            if (!Directory.Exists(destDir)) return FileOperationResult.Failure("目标文件夹不存在。");
        }
        catch (Exception ex) { return FileOperationResult.Failure(ex.Message); }

        foreach (string raw in sources)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                string src = PathUtil.NormalizeOrThrow(raw);
                bool isDir = Directory.Exists(src);
                if (!isDir && !File.Exists(src)) { errors.Add($"找不到“{Path.GetFileName(src)}”。"); continue; }
                if (isDir && PathUtil.IsSameOrDescendant(destDir, src))
                {
                    errors.Add($"不能将“{Path.GetFileName(src)}”复制到它自身或子文件夹中。");
                    continue;
                }
                string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(src));
                string dest = PathUtil.GetUniqueDestination(destDir, name, isDir, copyStyle: true);
                var plan = new List<WorkItem>();
                BuildCopyPlan(src, dest, plan, errors, ct);
                groups.Add(new WorkGroup(src, dest, isDir, plan));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { errors.Add(DirectoryLister.FriendlyError(ex)); }
        }

        int total = groups.Sum(g => g.Plan.Count);
        long totalBytes = groups.Sum(g => g.Plan.Sum(i => i.Size));
        var tracker = new ProgressTracker("复制", total, totalBytes, progress);
        int completed = 0;
        long bytesDone = 0;
        var items = new List<FileOperationItem>();

        foreach (var group in groups)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var work in group.Plan)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (work.IsDirectory)
                    {
                        Directory.CreateDirectory(work.Destination);
                    }
                    else
                    {
                        string? parent = Path.GetDirectoryName(work.Destination);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                        if (!File.Exists(work.Destination))
                        {
                            File.Copy(work.Source, work.Destination, overwrite: false);
                            try { File.SetLastWriteTime(work.Destination, File.GetLastWriteTime(work.Source)); } catch { }
                            try
                            {
                                var attrs = File.GetAttributes(work.Source);
                                File.SetAttributes(work.Destination, attrs & ~(FileAttributes.ReparsePoint | FileAttributes.Offline));
                            }
                            catch { }
                        }
                    }
                    bytesDone += work.Size;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    errors.Add($"复制“{Path.GetFileName(work.Source)}”失败：{DirectoryLister.FriendlyError(ex)}");
                }
                completed++;
                tracker.Report(Path.GetFileName(work.Source), completed, bytesDone);
            }
            if (PathUtil.Exists(group.Destination))
                items.Add(new FileOperationItem(group.Source, group.Destination, group.IsDirectory));
        }
        tracker.Complete();
        return new FileOperationResult(items, errors);
    }

    void BuildCopyPlan(string source, string destination, List<WorkItem> plan, List<string> errors, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Directory.Exists(source))
        {
            var info = new DirectoryInfo(source);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                errors.Add($"已跳过符号链接文件夹“{info.Name}”。");
                return;
            }
            plan.Add(new WorkItem(source, destination, true, 0));
            foreach (var child in info.EnumerateFileSystemInfos("*", s_enumeration))
            {
                ct.ThrowIfCancellationRequested();
                BuildCopyPlan(child.FullName, Path.Combine(destination, child.Name), plan, errors, ct);
            }
        }
        else
        {
            var file = new FileInfo(source);
            long size = 0;
            try { size = file.Length; } catch { }
            plan.Add(new WorkItem(source, destination, false, size));
        }
    }

    // ---- Core move ---------------------------------------------------------------------------------------

    FileOperationResult MoveCore(IReadOnlyList<string> sources, string destinationDirectory, IProgress<FileOperationProgress>? progress, CancellationToken ct)
    {
        var items = new List<FileOperationItem>();
        var errors = new List<string>();
        string destDir;
        try
        {
            destDir = PathUtil.NormalizeOrThrow(destinationDirectory);
            if (!Directory.Exists(destDir)) return FileOperationResult.Failure("目标文件夹不存在。");
        }
        catch (Exception ex) { return FileOperationResult.Failure(ex.Message); }

        var pending = new List<(string Source, string Dest, bool IsDir)>();
        foreach (string raw in sources)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                string src = PathUtil.NormalizeOrThrow(raw);
                bool isDir = Directory.Exists(src);
                if (!isDir && !File.Exists(src)) { errors.Add($"找不到“{Path.GetFileName(src)}”。"); continue; }
                string? parent = Path.GetDirectoryName(src);
                if (!string.IsNullOrEmpty(parent) && string.Equals(Path.TrimEndingDirectorySeparator(parent), destDir, StringComparison.OrdinalIgnoreCase))
                    continue; // already in the destination folder
                if (isDir && PathUtil.IsSameOrDescendant(destDir, src))
                {
                    errors.Add($"不能将“{Path.GetFileName(src)}”移动到它自身或子文件夹中。");
                    continue;
                }
                string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(src));
                string dest = PathUtil.GetUniqueDestination(destDir, name, isDir, copyStyle: false);
                pending.Add((src, dest, isDir));
            }
            catch (Exception ex) { errors.Add(DirectoryLister.FriendlyError(ex)); }
        }

        int total = pending.Count;
        int completed = 0;
        foreach (var (src, dest, isDir) in pending)
        {
            ct.ThrowIfCancellationRequested();
            bool moved = false;
            try
            {
                MoveRaw(src, dest, isDir);
                moved = true;
            }
            catch (OperationCanceledException) { throw; }
            catch (IOException)
            {
                // Cross-volume move: copy the tree, then remove the original only when everything copied.
                try
                {
                    var errorsBefore = errors.Count;
                    var plan = new List<WorkItem>();
                    BuildCopyPlan(src, dest, plan, errors, ct);
                    int done = 0; long bytes = 0; long totalBytes = plan.Sum(p => p.Size);
                    foreach (var work in plan)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (errors.Count > errorsBefore) throw new IOException("复制阶段出现错误，已保留源文件夹。");
                        if (work.IsDirectory) Directory.CreateDirectory(work.Destination);
                        else
                        {
                            string? parent = Path.GetDirectoryName(work.Destination);
                            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                            File.Copy(work.Source, work.Destination, overwrite: false);
                        }
                        done++; bytes += work.Size;
                        progress?.Report(new FileOperationProgress("移动", Path.GetFileName(work.Source), completed, total, bytes, totalBytes));
                    }
                    DeletePathPermanently(src);
                    moved = true;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { errors.Add($"移动“{Path.GetFileName(src)}”失败：{DirectoryLister.FriendlyError(ex)}"); }
            }
            catch (Exception ex) { errors.Add($"移动“{Path.GetFileName(src)}”失败：{DirectoryLister.FriendlyError(ex)}"); }

            if (moved) items.Add(new FileOperationItem(src, dest, isDir));
            completed++;
            progress?.Report(new FileOperationProgress("移动", Path.GetFileName(src), completed, total, completed, total));
        }
        return new FileOperationResult(items, errors);
    }

    static void MoveRaw(string source, string destination, bool isDirectory)
    {
        if (isDirectory) Directory.Move(source, destination);
        else File.Move(source, destination);
    }

    static void DeletePathPermanently(string path)
    {
        var attrs = File.GetAttributes(path);
        bool isDir = (attrs & FileAttributes.Directory) != 0;
        bool isReparse = (attrs & FileAttributes.ReparsePoint) != 0;
        if (isDir && !isReparse)
        {
            foreach (var child in new DirectoryInfo(path).EnumerateFileSystemInfos("*", s_enumeration))
                DeletePathPermanently(child.FullName);
            File.SetAttributes(path, FileAttributes.Normal);
            Directory.Delete(path, recursive: false);
            return;
        }
        File.SetAttributes(path, FileAttributes.Normal);
        if (isDir) Directory.Delete(path, recursive: false);
        else File.Delete(path);
    }

    sealed class ProgressTracker
    {
        readonly string _kind;
        readonly int _total;
        readonly long _totalBytes;
        readonly IProgress<FileOperationProgress>? _sink;
        readonly Stopwatch _clock = Stopwatch.StartNew();
        long _lastMs = -1000;

        public ProgressTracker(string kind, int total, long totalBytes, IProgress<FileOperationProgress>? sink)
        {
            _kind = kind; _total = total; _totalBytes = totalBytes; _sink = sink;
        }

        public void Report(string currentName, int completed, long bytesDone)
        {
            if (_sink is null) return;
            long now = _clock.ElapsedMilliseconds;
            if (completed < _total && now - _lastMs < 80 && completed % 24 != 0) return;
            _lastMs = now;
            _sink.Report(new FileOperationProgress(_kind, currentName, completed, _total, bytesDone, _totalBytes));
        }

        public void Complete()
        {
            if (_sink is null || _total == 0) return;
            _sink.Report(new FileOperationProgress(_kind, "", _total, _total, _totalBytes, _totalBytes));
        }
    }
}
