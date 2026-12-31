using System.Diagnostics;

namespace Awaf.Core;

public sealed record FileOperationProgress(
    string Kind,
    string CurrentName,
    int Completed,
    int Total,
    long BytesDone,
    long BytesTotal);

public sealed record FileOperationItem(string Source, string Destination, bool IsDirectory, bool Overwritten = false);

public sealed record FileOperationResult(
    IReadOnlyList<FileOperationItem> Items,
    IReadOnlyList<string> Errors,
    int Skipped = 0)
{
    public bool Succeeded => Errors.Count == 0;
    public static FileOperationResult Success(params FileOperationItem[] items) => new(items, []);
    public static FileOperationResult Failure(string error) => new([], [error]);
}

/// <summary>User decision for a destination name collision.</summary>
public enum FileConflictDecision
{
    /// <summary>Replace the existing destination (merge directories, overwrite conflicting files).</summary>
    Replace,
    /// <summary>Leave the destination untouched and skip this source item.</summary>
    Skip,
    /// <summary>Keep both by picking the next free " - Copy" / " (2)" style name.</summary>
    Rename,
}

/// <summary>Describes a top-level destination collision offered to a <see cref="FileConflictResolver"/>.</summary>
public sealed record FileConflictInfo(string SourcePath, string DestinationPath, string Name, bool IsDirectory, bool IsMove);

/// <summary>Asynchronous collision resolver (the UI prompts the user; null keeps the legacy auto-rename behaviour).</summary>
public delegate Task<FileConflictDecision> FileConflictResolver(FileConflictInfo conflict, CancellationToken ct);

/// <summary>
/// File-system mutations with progress, cancellation and deterministic conflict handling.
/// Copying into a folder uses the " - Copy" naming convention; moves and renames use "name (2)".
/// </summary>
public sealed class FileOperationService
{
    readonly OperationJournalService? _journals;

    public FileOperationService() { }

    public FileOperationService(OperationJournalService? journals)
    {
        _journals = journals;
    }

    static readonly EnumerationOptions s_enumeration = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    sealed record WorkItem(string Source, string Destination, bool IsDirectory, long Size);
    sealed record WorkGroup(string Source, string Destination, bool IsDirectory, List<WorkItem> Plan, bool Overwrite);

    public Task<FileOperationResult> CreateFolderAsync(string parentDirectory, string name, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            if (!FileNameValidator.TryValidateFolderName(name, out string error)) return FileOperationResult.Failure(error);
            try
            {
                string parent = PathUtil.NormalizeOrThrow(parentDirectory);
                if (!Directory.Exists(parent)) return FileOperationResult.Failure(Awaf.Core.Loc.T("目标文件夹不存在。"));
                string dest = Path.Combine(parent, name);
                if (PathUtil.Exists(dest)) return FileOperationResult.Failure(Awaf.Core.Loc.T("已存在同名文件或文件夹。"));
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
                if (!Directory.Exists(parent)) return FileOperationResult.Failure(Awaf.Core.Loc.T("目标文件夹不存在。"));
                string dest = Path.Combine(parent, name);
                if (PathUtil.Exists(dest)) return FileOperationResult.Failure(Awaf.Core.Loc.T("已存在同名文件或文件夹。"));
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
                if (!isDir && !File.Exists(src)) return FileOperationResult.Failure(Awaf.Core.Loc.T("项目不存在或已被移动。"));
                string? parent = Path.GetDirectoryName(src);
                if (string.IsNullOrEmpty(parent)) return FileOperationResult.Failure(Awaf.Core.Loc.T("无法重命名根目录。"));
                string dest = Path.Combine(parent, newName);
                if (string.Equals(src, dest, StringComparison.Ordinal)) return FileOperationResult.Success();
                bool sameIgnoringCase = string.Equals(src, dest, StringComparison.OrdinalIgnoreCase);
                if (!sameIgnoringCase && PathUtil.Exists(dest)) return FileOperationResult.Failure(Awaf.Core.Loc.T($"已存在名为“{newName}”的项目。"));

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

    /// <summary>
    /// Renames a batch using a template with {name}, {n}/{nn}/{nnn...}, and {ext} tokens. Original extensions are
    /// preserved automatically unless {ext} appears. All names are validated first, then renamed in two phases
    /// (source → temporary → final) so reordering and collisions inside the batch are safe; any failure rolls back.
    /// </summary>
    public Task<FileOperationResult> RenameBatchAsync(IReadOnlyList<string> paths, string template, CancellationToken ct = default)
    {
        return Task.Run(() => RenameBatchCore(paths, template, ct), ct);
    }

    sealed record BatchItem(string Source, string Destination, string Parent, string Temp, bool IsDirectory);

    FileOperationResult RenameBatchCore(IReadOnlyList<string> paths, string template, CancellationToken ct)
    {
        template = (template ?? "").Trim();
        if (template.Length == 0) return FileOperationResult.Failure(Awaf.Core.Loc.T("请输入命名模板。"));
        if (!TryValidateTemplate(template, out bool usesName, out bool usesNumber, out bool usesExt, out string templateError))
            return FileOperationResult.Failure(templateError);
        if (!usesName && !usesNumber)
            return FileOperationResult.Failure(Awaf.Core.Loc.T("模板至少需要包含 {name} 或 {n} 序号变量。"));
        if (paths.Count == 0) return FileOperationResult.Success();

        var errors = new List<string>();
        var planned = new List<BatchItem>();
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int index = 1;
        foreach (string raw in paths)
        {
            ct.ThrowIfCancellationRequested();
            index++;
            try
            {
                string source = PathUtil.NormalizeOrThrow(raw);
                bool isDir = Directory.Exists(source);
                if (!isDir && !File.Exists(source)) { errors.Add(Awaf.Core.Loc.T($"找不到“{Path.GetFileName(source)}”。")); continue; }
                if (PathUtil.IsDriveRoot(source)) { errors.Add(Awaf.Core.Loc.T("无法重命名驱动器。")); continue; }
                string? parent = Path.GetDirectoryName(source);
                if (string.IsNullOrEmpty(parent)) { errors.Add(Awaf.Core.Loc.T("无法重命名根目录。")); continue; }
                string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(source));
                string baseName = isDir ? name : Path.GetFileNameWithoutExtension(name);
                string extWithDot = isDir ? "" : Path.GetExtension(name);
                string extToken = extWithDot.StartsWith('.') ? extWithDot[1..] : extWithDot;
                string rendered = ExpandTemplate(template, baseName, index - 1, extToken).Trim();
                if (!isDir && extWithDot.Length > 0 && !usesExt) rendered += extWithDot;
                if (!FileNameValidator.TryValidate(rendered, out string nameError))
                {
                    errors.Add(Awaf.Core.Loc.T($"“{name}”会变成无效名称：{nameError}"));
                    continue;
                }
                string destination = Path.Combine(parent, rendered);
                if (!sources.Add(source)) { errors.Add(Awaf.Core.Loc.T($"重复选择了“{name}”。")); continue; }
                planned.Add(new BatchItem(source, destination, parent, Path.Combine(parent, ".awaf-batch-" + Guid.NewGuid().ToString("N")), isDir));
            }
            catch (Exception ex)
            {
                errors.Add(DirectoryLister.FriendlyError(ex));
            }
        }

        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in planned)
        {
            if (!destinations.Add(item.Destination))
                errors.Add(Awaf.Core.Loc.T("批量重命名后的名称重复：") + Path.GetFileName(item.Destination));
            else if (!sources.Contains(item.Destination) && PathUtil.Exists(item.Destination))
                errors.Add(Awaf.Core.Loc.T("目标名称已存在：") + Path.GetFileName(item.Destination));
        }
        if (errors.Count > 0) return new FileOperationResult([], errors);

        // Phase 1: source → temporary names.
        var staged = new List<BatchItem>();
        foreach (var item in planned)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                MoveRaw(item.Source, item.Temp, item.IsDirectory);
                staged.Add(item);
            }
            catch (OperationCanceledException) { RollbackBatch(staged, []); throw; }
            catch (Exception ex)
            {
                errors.Add(Awaf.Core.Loc.T($"无法重命名“{Path.GetFileName(item.Source)}”：{DirectoryLister.FriendlyError(ex)}"));
                break;
            }
        }
        if (errors.Count > 0)
        {
            RollbackBatch(staged, []);
            return new FileOperationResult([], errors);
        }

        // Phase 2: temporary → final names.
        var finalized = new List<BatchItem>();
        foreach (var item in staged)
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                MoveRaw(item.Temp, item.Destination, item.IsDirectory);
                finalized.Add(item);
            }
            catch (OperationCanceledException) { RollbackBatch(staged, finalized); throw; }
            catch (Exception ex)
            {
                errors.Add(Awaf.Core.Loc.T($"无法完成重命名“{Path.GetFileName(item.Destination)}”：{DirectoryLister.FriendlyError(ex)}"));
                RollbackBatch(staged, finalized);
                break;
            }
        }
        if (errors.Count > 0) return new FileOperationResult([], errors);

        var resultItems = finalized.Select(i => new FileOperationItem(i.Source, i.Destination, i.IsDirectory)).ToList();
        return new FileOperationResult(resultItems, []);
    }

    static void RollbackBatch(List<BatchItem> staged, List<BatchItem> finalized)
    {
        // Move finalized items back to their temporary names first so no final name blocks another item.
        for (int i = finalized.Count - 1; i >= 0; i--)
        {
            var item = finalized[i];
            try { if (PathUtil.Exists(item.Destination) && !PathUtil.Exists(item.Temp)) MoveRaw(item.Destination, item.Temp, item.IsDirectory); } catch { }
        }
        for (int i = staged.Count - 1; i >= 0; i--)
        {
            var item = staged[i];
            try { if (PathUtil.Exists(item.Temp) && !PathUtil.Exists(item.Source)) MoveRaw(item.Temp, item.Source, item.IsDirectory); } catch { }
        }
    }

    static bool TryValidateTemplate(string template, out bool usesName, out bool usesNumber, out bool usesExt, out string error)
    {
        usesName = usesNumber = usesExt = false;
        error = "";
        for (int i = 0; i < template.Length; i++)
        {
            char c = template[i];
            if (c == '}') { error = Awaf.Core.Loc.T("模板中存在多余的 }。"); return false; }
            if (c != '{') continue;
            int close = template.IndexOf('}', i + 1);
            if (close < 0) { error = Awaf.Core.Loc.T("模板中的 { 缺少对应的 }。"); return false; }
            string token = template[(i + 1)..close].ToLowerInvariant();
            if (token == "name") usesName = true;
            else if (token == "ext") usesExt = true;
            else if (token.Length is >= 1 and <= 6 && token.All(ch => ch == 'n')) usesNumber = true;
            else { error = Awaf.Core.Loc.T($"未知模板变量：{{{template[(i + 1)..close]}}}。可用变量：{{name}}、{{n}}、{{nn}}、{{ext}}。"); return false; }
            i = close;
        }
        return true;
    }

    static string ExpandTemplate(string template, string baseName, int index, string extToken)
    {
        var builder = new System.Text.StringBuilder(template.Length + baseName.Length + 8);
        for (int i = 0; i < template.Length; i++)
        {
            char c = template[i];
            if (c != '{') { builder.Append(c); continue; }
            int close = template.IndexOf('}', i + 1);
            string token = template[(i + 1)..close].ToLowerInvariant();
            if (token == "name") builder.Append(baseName);
            else if (token == "ext") builder.Append(extToken);
            else builder.Append(index.ToString(new string('0', token.Length)));
            i = close;
        }
        return builder.ToString();
    }

    const int CopyBufferSize = 256 * 1024;

    static void Checkpoint(OperationPauseGate? gate, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (gate is not null) gate.WaitIfPaused(ct);
        else ct.ThrowIfCancellationRequested();
    }

    static void TryDeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            try { File.SetAttributes(path, FileAttributes.Normal); } catch { }
            File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup of an incomplete copy.
        }
    }

    /// <summary>
    /// Streams a single file with cooperative pause checkpoints and cancellation. The destination is created
    /// exclusively and removed again if the copy is cancelled or fails, so no partial target is left behind.
    /// </summary>
    static void CopyFilePausable(string source, string destination, OperationPauseGate? gate, Action<long>? onProgress, CancellationToken ct, bool overwrite = false, Action<string>? onTempCreated = null, Action<string>? onTempRemoved = null)
    {
        Checkpoint(gate, ct);
        bool created = false;
        bool tempTracked = false;
        long copied = 0;
        string? directory = Path.GetDirectoryName(destination);
        string tempPath = overwrite && !string.IsNullOrEmpty(directory)
            ? Path.Combine(directory, ".awaf-copy-" + Guid.NewGuid().ToString("N") + ".part")
            : destination;
        try
        {
            if (overwrite && !string.Equals(tempPath, destination, StringComparison.OrdinalIgnoreCase))
            {
                onTempCreated?.Invoke(tempPath);
                tempTracked = true;
            }
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferSize, FileOptions.SequentialScan))
            using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyBufferSize, FileOptions.SequentialScan))
            {
                created = true;
                byte[] buffer = new byte[CopyBufferSize];
                while (true)
                {
                    Checkpoint(gate, ct);
                    int read = input.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;
                    // Pausing after the read keeps the last un-written chunk in memory, so no bytes hit disk while paused.
                    Checkpoint(gate, ct);
                    output.Write(buffer, 0, read);
                    onProgress?.Invoke(copied += read);
                }
            }
            if (overwrite && !string.Equals(tempPath, destination, StringComparison.OrdinalIgnoreCase))
            {
                // Atomic replace only after the complete stream was written: cancel/failure leaves the old file intact.
                File.Move(tempPath, destination, overwrite: true);
                created = false;
                if (tempTracked)
                {
                    onTempRemoved?.Invoke(tempPath);
                    tempTracked = false;
                }
            }
        }
        catch
        {
            // The using blocks above have already closed the streams.
            if (created) TryDeleteFile(tempPath);
            if (tempTracked) onTempRemoved?.Invoke(tempPath);
            throw;
        }
        Checkpoint(gate, ct);
    }

#pragma warning disable CA1068 // Optional gate trails the token to preserve the existing source-compatible parameter order.
    public Task<FileOperationResult> CopyAsync(
        IReadOnlyList<string> sources,
        string destinationDirectory,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default,
        OperationPauseGate? gate = null,
        FileConflictResolver? conflictResolver = null,
        OperationJournalService? journal = null)
    {
        return Task.Run(() => CopyCoreAsync(sources, destinationDirectory, progress, gate, conflictResolver, ct, journal ?? _journals), ct);
    }

    public Task<FileOperationResult> MoveAsync(
        IReadOnlyList<string> sources,
        string destinationDirectory,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default,
        OperationPauseGate? gate = null,
        FileConflictResolver? conflictResolver = null,
        OperationJournalService? journal = null)
    {
        return Task.Run(() => MoveCoreAsync(sources, destinationDirectory, progress, gate, conflictResolver, ct, journal ?? _journals), ct);
    }

    public Task<FileOperationResult> DeletePermanentAsync(
        IReadOnlyList<string> paths,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default,
        OperationPauseGate? gate = null)
    {
        return Task.Run(() =>
        {
            var items = new List<FileOperationItem>();
            var errors = new List<string>();
            int completed = 0;
            foreach (string raw in paths)
            {
                Checkpoint(gate, ct);
                try
                {
                    string path = PathUtil.NormalizeOrThrow(raw);
                    bool isDir = Directory.Exists(path);
                    if (!isDir && !File.Exists(path)) { errors.Add(Awaf.Core.Loc.T($"找不到“{Path.GetFileName(path)}”。")); continue; }
                    DeletePathPermanently(path, gate, ct);
                    items.Add(new FileOperationItem(path, "", isDir));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { errors.Add(DirectoryLister.FriendlyError(ex)); }
                completed++;
                progress?.Report(new FileOperationProgress(Awaf.Core.Loc.T("删除"), Path.GetFileName(raw), completed, paths.Count, completed, paths.Count));
            }
            return new FileOperationResult(items, errors);
        }, ct);
    }

    public Task<FileOperationResult> DeleteToRecycleBinAsync(
        IReadOnlyList<string> paths,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default,
        OperationPauseGate? gate = null)
    {
        return Task.Run(() =>
        {
            var items = new List<FileOperationItem>();
            var errors = new List<string>();
            if (!OperatingSystem.IsWindows())
                return FileOperationResult.Failure(Awaf.Core.Loc.T("回收站仅受 Windows 支持。"));
            int completed = 0;
            foreach (string raw in paths)
            {
                Checkpoint(gate, ct);
                try
                {
                    string path = PathUtil.NormalizeOrThrow(raw);
                    bool isDir = Directory.Exists(path);
                    if (!isDir && !File.Exists(path)) { errors.Add(Awaf.Core.Loc.T($"找不到“{Path.GetFileName(path)}”。")); continue; }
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
                catch (Exception ex) { errors.Add(Awaf.Core.Loc.T($"无法将“{Path.GetFileName(raw)}”移到回收站：{DirectoryLister.FriendlyError(ex)}")); }
                completed++;
                progress?.Report(new FileOperationProgress(Awaf.Core.Loc.T("移到回收站"), Path.GetFileName(raw), completed, paths.Count, completed, paths.Count));
            }
            return new FileOperationResult(items, errors);
        }, ct);
    }
#pragma warning restore CA1068

    // ---- Core copy ---------------------------------------------------------------------------------------

    async Task<FileOperationResult> CopyCoreAsync(IReadOnlyList<string> sources, string destinationDirectory, IProgress<FileOperationProgress>? progress, OperationPauseGate? gate, FileConflictResolver? conflictResolver, CancellationToken ct, OperationJournalService? journalService = null)
    {
        var errors = new List<string>();
        var groups = new List<WorkGroup>();
        var journalItems = new List<OperationJournalItem>();
        var groupJournalIndexes = new List<int>();
        int skipped = 0;
        string destDir;
        try
        {
            destDir = PathUtil.NormalizeOrThrow(destinationDirectory);
            if (!Directory.Exists(destDir)) return FileOperationResult.Failure(Awaf.Core.Loc.T("目标文件夹不存在。"));
        }
        catch (Exception ex) { return FileOperationResult.Failure(ex.Message); }

        foreach (string raw in sources)
        {
            Checkpoint(gate, ct);
            try
            {
                string src = PathUtil.NormalizeOrThrow(raw);
                bool isDir = Directory.Exists(src);
                if (!isDir && !File.Exists(src)) { errors.Add(Awaf.Core.Loc.T($"找不到“{Path.GetFileName(src)}”。")); continue; }
                if (isDir && PathUtil.IsSameOrDescendant(destDir, src))
                {
                    errors.Add(Awaf.Core.Loc.T($"不能将“{Path.GetFileName(src)}”复制到它自身或子文件夹中。"));
                    continue;
                }
                string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(src));
                string dest = Path.Combine(destDir, name);
                bool overwrite = false;
                bool samePath = string.Equals(Path.TrimEndingDirectorySeparator(src), Path.TrimEndingDirectorySeparator(dest), StringComparison.OrdinalIgnoreCase);
                if (PathUtil.Exists(dest) && !samePath)
                {
                    FileConflictDecision decision = conflictResolver is null
                        ? FileConflictDecision.Rename
                        : await conflictResolver(new FileConflictInfo(src, dest, name, isDir, IsMove: false), ct).ConfigureAwait(false);
                    if (decision == FileConflictDecision.Skip)
                    {
                        skipped++;
                        journalItems.Add(new OperationJournalItem
                        {
                            Source = src,
                            Destination = dest,
                            IsDirectory = isDir,
                            Status = OperationJournalItemStatus.Skipped,
                            CompletedAtUtc = DateTimeOffset.UtcNow,
                        });
                        continue;
                    }
                    if (decision == FileConflictDecision.Replace)
                    {
                        overwrite = true;
                        if (!isDir && Directory.Exists(dest)) DeletePathPermanently(dest, gate, ct);
                        else if (isDir && File.Exists(dest)) DeletePathPermanently(dest, gate, ct);
                    }
                    else
                    {
                        dest = PathUtil.GetUniqueDestination(destDir, name, isDir, copyStyle: true);
                    }
                }
                else if (samePath || PathUtil.Exists(dest))
                {
                    // Same-folder copy (copy-paste onto itself) duplicates without prompting, matching Explorer.
                    dest = PathUtil.GetUniqueDestination(destDir, name, isDir, copyStyle: true);
                }
                var plan = new List<WorkItem>();
                BuildCopyPlan(src, dest, plan, errors, gate, ct);
                groups.Add(new WorkGroup(src, dest, isDir, plan, overwrite));
                journalItems.Add(new OperationJournalItem
                {
                    Source = src,
                    Destination = dest,
                    IsDirectory = isDir,
                    Overwrite = overwrite,
                    Status = OperationJournalItemStatus.Pending,
                    Size = plan.Sum(i => i.Size),
                });
                groupJournalIndexes.Add(journalItems.Count - 1);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { errors.Add(DirectoryLister.FriendlyError(ex)); }
        }

        int total = groups.Sum(g => g.Plan.Count);
        long totalBytes = groups.Sum(g => g.Plan.Sum(i => i.Size));
        OperationJournal? journal = journalService is not null && journalItems.Count > 0
            ? journalService.Begin(OperationJournalKind.Copy, destDir, journalItems, totalBytes)
            : null;
        Action<string>? onTempCreated = journal is not null && journalService is not null ? p => journalService.RecordTempFile(journal, p) : null;
        Action<string>? onTempRemoved = journal is not null && journalService is not null ? p => journalService.RemoveTempFile(journal, p) : null;
        var tracker = new ProgressTracker(Awaf.Core.Loc.T("复制"), total, totalBytes, progress);
        int completed = 0;
        long bytesDone = 0;
        var items = new List<FileOperationItem>();

        try
        {
            for (int groupIndex = 0; groupIndex < groups.Count; groupIndex++)
            {
                var group = groups[groupIndex];
                OperationJournalItem? journalItem = journal is not null && groupJournalIndexes[groupIndex] < journal.Items.Count
                    ? journal.Items[groupJournalIndexes[groupIndex]]
                    : null;
                int errorsBeforeGroup = errors.Count;
                Checkpoint(gate, ct);
                foreach (var work in group.Plan)
                {
                    Checkpoint(gate, ct);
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
                            if (group.Overwrite || !File.Exists(work.Destination))
                            {
                                long baseBytes = bytesDone;
                                CopyFilePausable(work.Source, work.Destination, gate,
                                    copied => tracker.Report(Path.GetFileName(work.Source), completed, baseBytes + Math.Min(copied, work.Size)), ct, overwrite: group.Overwrite,
                                    onTempCreated: onTempCreated, onTempRemoved: onTempRemoved);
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
                        errors.Add(Awaf.Core.Loc.T($"复制“{Path.GetFileName(work.Source)}”失败：{DirectoryLister.FriendlyError(ex)}"));
                    }
                    completed++;
                    tracker.Report(Path.GetFileName(work.Source), completed, bytesDone);
                }
                if (PathUtil.Exists(group.Destination))
                    items.Add(new FileOperationItem(group.Source, group.Destination, group.IsDirectory, group.Overwrite));
                if (journal is not null && journalService is not null && journalItem is not null)
                {
                    if (errors.Count > errorsBeforeGroup)
                        journalService.RecordItem(journal, journalItem, OperationJournalItemStatus.Failed, errors[^1]);
                    else if (PathUtil.Exists(group.Destination))
                        journalService.RecordItem(journal, journalItem, OperationJournalItemStatus.Completed);
                    else
                        journalService.RecordItem(journal, journalItem, OperationJournalItemStatus.Failed, Awaf.Core.Loc.T("目标未生成。"));
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (journal is not null && journalService is not null)
                journalService.Finish(journal, OperationJournalStatus.Cancelled, Awaf.Core.Loc.T("已取消"));
            throw;
        }
        catch (Exception ex)
        {
            if (journal is not null && journalService is not null)
                journalService.Finish(journal, OperationJournalStatus.Failed, ex.Message);
            throw;
        }
        tracker.Complete();
        if (journal is not null && journalService is not null)
        {
            if (errors.Count > 0)
                journalService.Finish(journal, OperationJournalStatus.Failed, errors[0]);
            else
                journalService.Finish(journal, OperationJournalStatus.Completed);
        }
        return new FileOperationResult(items, errors, skipped);
    }

    void BuildCopyPlan(string source, string destination, List<WorkItem> plan, List<string> errors, OperationPauseGate? gate, CancellationToken ct)
    {
        Checkpoint(gate, ct);
        if (Directory.Exists(source))
        {
            var info = new DirectoryInfo(source);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                errors.Add(Awaf.Core.Loc.T($"已跳过符号链接文件夹“{info.Name}”。"));
                return;
            }
            plan.Add(new WorkItem(source, destination, true, 0));
            foreach (var child in info.EnumerateFileSystemInfos("*", s_enumeration))
            {
                Checkpoint(gate, ct);
                BuildCopyPlan(child.FullName, Path.Combine(destination, child.Name), plan, errors, gate, ct);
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

    async Task<FileOperationResult> MoveCoreAsync(IReadOnlyList<string> sources, string destinationDirectory, IProgress<FileOperationProgress>? progress, OperationPauseGate? gate, FileConflictResolver? conflictResolver, CancellationToken ct, OperationJournalService? journalService = null)
    {
        var items = new List<FileOperationItem>();
        var errors = new List<string>();
        var journalItems = new List<OperationJournalItem>();
        var pendingJournalIndexes = new List<int>();
        int skipped = 0;
        string destDir;
        try
        {
            destDir = PathUtil.NormalizeOrThrow(destinationDirectory);
            if (!Directory.Exists(destDir)) return FileOperationResult.Failure(Awaf.Core.Loc.T("目标文件夹不存在。"));
        }
        catch (Exception ex) { return FileOperationResult.Failure(ex.Message); }

        var pending = new List<(string Source, string Dest, bool IsDir, bool Overwrite)>();
        foreach (string raw in sources)
        {
            Checkpoint(gate, ct);
            try
            {
                string src = PathUtil.NormalizeOrThrow(raw);
                bool isDir = Directory.Exists(src);
                if (!isDir && !File.Exists(src)) { errors.Add(Awaf.Core.Loc.T($"找不到“{Path.GetFileName(src)}”。")); continue; }
                string? parent = Path.GetDirectoryName(src);
                if (!string.IsNullOrEmpty(parent) && string.Equals(Path.TrimEndingDirectorySeparator(parent), destDir, StringComparison.OrdinalIgnoreCase))
                    continue; // already in the destination folder
                if (isDir && PathUtil.IsSameOrDescendant(destDir, src))
                {
                    errors.Add(Awaf.Core.Loc.T($"不能将“{Path.GetFileName(src)}”移动到它自身或子文件夹中。"));
                    continue;
                }
                string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(src));
                string dest = Path.Combine(destDir, name);
                bool overwrite = false;
                if (PathUtil.Exists(dest))
                {
                    FileConflictDecision decision = conflictResolver is null
                        ? FileConflictDecision.Rename
                        : await conflictResolver(new FileConflictInfo(src, dest, name, isDir, IsMove: true), ct).ConfigureAwait(false);
                    if (decision == FileConflictDecision.Skip)
                    {
                        skipped++;
                        journalItems.Add(new OperationJournalItem
                        {
                            Source = src,
                            Destination = dest,
                            IsDirectory = isDir,
                            Status = OperationJournalItemStatus.Skipped,
                            CompletedAtUtc = DateTimeOffset.UtcNow,
                        });
                        continue;
                    }
                    if (decision == FileConflictDecision.Replace) overwrite = true;
                    else dest = PathUtil.GetUniqueDestination(destDir, name, isDir, copyStyle: false);
                }
                pending.Add((src, dest, isDir, overwrite));
                journalItems.Add(new OperationJournalItem
                {
                    Source = src,
                    Destination = dest,
                    IsDirectory = isDir,
                    Overwrite = overwrite,
                    Status = OperationJournalItemStatus.Pending,
                    Size = isDir ? 0 : TryGetFileSize(src),
                });
                pendingJournalIndexes.Add(journalItems.Count - 1);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { errors.Add(DirectoryLister.FriendlyError(ex)); }
        }

        long totalBytes = journalItems.Sum(i => i.Size);
        OperationJournal? journal = journalService is not null && journalItems.Count > 0
            ? journalService.Begin(OperationJournalKind.Move, destDir, journalItems, totalBytes)
            : null;
        Action<string>? onTempCreated = journal is not null && journalService is not null ? p => journalService.RecordTempFile(journal, p) : null;
        Action<string>? onTempRemoved = journal is not null && journalService is not null ? p => journalService.RemoveTempFile(journal, p) : null;
        int total = pending.Count;
        int completed = 0;
        try
        {
            for (int pendingIndex = 0; pendingIndex < pending.Count; pendingIndex++)
            {
                var (src, dest, isDir, overwrite) = pending[pendingIndex];
                OperationJournalItem? journalItem = journal is not null && pendingJournalIndexes[pendingIndex] < journal.Items.Count
                    ? journal.Items[pendingJournalIndexes[pendingIndex]]
                    : null;
                int errorsBeforeItem = errors.Count;
                Checkpoint(gate, ct);
                bool moved = false;
                bool fallback = false;
                bool mergeDirectory = overwrite && isDir && Directory.Exists(dest);
                if (mergeDirectory)
                {
                    fallback = true;
                }
                else
                {
                    try
                    {
                        if (overwrite)
                        {
                            if (!isDir && Directory.Exists(dest)) DeletePathPermanently(dest, gate, ct);
                            else if (isDir && File.Exists(dest)) DeletePathPermanently(dest, gate, ct);
                        }
                        MoveRaw(src, dest, isDir, overwrite);
                        moved = true;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (IOException)
                    {
                        // Cross-volume move (or an overwrite directory merge): copy the tree, then remove the source only when everything copied.
                        fallback = true;
                    }
                    catch (Exception ex) { errors.Add(Awaf.Core.Loc.T($"移动“{Path.GetFileName(src)}”失败：{DirectoryLister.FriendlyError(ex)}")); }
                }
                if (!moved && fallback)
                {
                    try
                    {
                        var errorsBefore = errors.Count;
                        var plan = new List<WorkItem>();
                        BuildCopyPlan(src, dest, plan, errors, gate, ct);
                        long bytes = 0; long totalBytesPlan = plan.Sum(p => p.Size);
                        foreach (var work in plan)
                        {
                            Checkpoint(gate, ct);
                            if (errors.Count > errorsBefore) throw new IOException(Awaf.Core.Loc.T("复制阶段出现错误，已保留源文件夹。"));
                            if (work.IsDirectory) Directory.CreateDirectory(work.Destination);
                            else
                            {
                                string? parent = Path.GetDirectoryName(work.Destination);
                                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                                if (overwrite || !File.Exists(work.Destination))
                                {
                                    long itemBase = bytes;
                                    CopyFilePausable(work.Source, work.Destination, gate,
                                        copied => progress?.Report(new FileOperationProgress(Awaf.Core.Loc.T("移动"), Path.GetFileName(work.Source), completed, total, itemBase + Math.Min(copied, work.Size), totalBytesPlan)), ct, overwrite: overwrite,
                                        onTempCreated: onTempCreated, onTempRemoved: onTempRemoved);
                                }
                            }
                            bytes += work.Size;
                            progress?.Report(new FileOperationProgress(Awaf.Core.Loc.T("移动"), Path.GetFileName(work.Source), completed, total, bytes, totalBytesPlan));
                        }
                        Checkpoint(gate, ct);
                        DeletePathPermanently(src, gate, ct);
                        moved = true;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { errors.Add(Awaf.Core.Loc.T($"移动“{Path.GetFileName(src)}”失败：{DirectoryLister.FriendlyError(ex)}")); }
                }

                if (moved) items.Add(new FileOperationItem(src, dest, isDir, overwrite));
                if (journal is not null && journalService is not null && journalItem is not null)
                {
                    if (moved)
                        journalService.RecordItem(journal, journalItem, OperationJournalItemStatus.Completed);
                    else
                        journalService.RecordItem(journal, journalItem, OperationJournalItemStatus.Failed,
                            errors.Count > errorsBeforeItem ? errors[^1] : Awaf.Core.Loc.T("移动失败。"));
                }
                completed++;
                progress?.Report(new FileOperationProgress(Awaf.Core.Loc.T("移动"), Path.GetFileName(src), completed, total, completed, total));
            }
        }
        catch (OperationCanceledException)
        {
            if (journal is not null && journalService is not null)
                journalService.Finish(journal, OperationJournalStatus.Cancelled, Awaf.Core.Loc.T("已取消"));
            throw;
        }
        catch (Exception ex)
        {
            if (journal is not null && journalService is not null)
                journalService.Finish(journal, OperationJournalStatus.Failed, ex.Message);
            throw;
        }
        if (journal is not null && journalService is not null)
        {
            if (errors.Count > 0)
                journalService.Finish(journal, OperationJournalStatus.Failed, errors[0]);
            else
                journalService.Finish(journal, OperationJournalStatus.Completed);
        }
        return new FileOperationResult(items, errors, skipped);
    }

    static long TryGetFileSize(string path)
    {
        try { return new FileInfo(path).Length; }
        catch { return 0; }
    }

    // ---- Journal resume ----------------------------------------------------------------------------------

    /// <summary>
    /// Resumes the remaining pending top-level items of a journal. Completed items are skipped, already
    /// materialised destinations are recognised safely, and any remaining collision is routed through the
    /// same <see cref="FileConflictResolver"/> used by normal copy/move operations.
    /// </summary>
    public Task<FileOperationResult> ResumeJournalAsync(
        OperationJournal journal,
        OperationJournalService journalService,
        IProgress<FileOperationProgress>? progress = null,
        OperationPauseGate? gate = null,
        FileConflictResolver? conflictResolver = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(journalService);
        return Task.Run(() => ResumeJournalCoreAsync(journal, journalService, progress, gate, conflictResolver, ct), ct);
    }

    async Task<FileOperationResult> ResumeJournalCoreAsync(
        OperationJournal journal,
        OperationJournalService journalService,
        IProgress<FileOperationProgress>? progress,
        OperationPauseGate? gate,
        FileConflictResolver? conflictResolver,
        CancellationToken ct)
    {
        var resultItems = new List<FileOperationItem>();
        var errors = new List<string>();
        int skipped = 0;
        bool isMove = journal.Kind == OperationJournalKind.Move;
        string verb = isMove ? Awaf.Core.Loc.T("移动") : Awaf.Core.Loc.T("复制");
        journal.Status = OperationJournalStatus.InProgress;
        journal.Error = null;
        journal.FinishedAtUtc = null;
        journalService.Save(journal);
        journalService.CleanupTempFiles(journal, scanDestinations: true);

        Action<string> onTempCreated = p => journalService.RecordTempFile(journal, p);
        Action<string> onTempRemoved = p => journalService.RemoveTempFile(journal, p);
        int total = journal.Items.Count;
        int completed = journal.Items.Count(i => i.Status == OperationJournalItemStatus.Completed);
        long totalBytes = journal.TotalBytes > 0 ? journal.TotalBytes : journal.Items.Sum(i => Math.Max(0, i.Size));
        long bytesDone = journal.Items.Where(i => i.Status == OperationJournalItemStatus.Completed).Sum(i => Math.Max(0, i.Size));
        var tracker = new ProgressTracker(verb, total, totalBytes, progress);

        try
        {
            foreach (var item in journal.Items)
            {
                Checkpoint(gate, ct);
                if (item.Status == OperationJournalItemStatus.Completed)
                {
                    resultItems.Add(new FileOperationItem(item.Source, item.Destination, item.IsDirectory, item.Overwrite));
                    continue;
                }
                if (item.Status != OperationJournalItemStatus.Pending) continue;

                string src = item.Source;
                string dest = item.Destination;
                bool isDir = item.IsDirectory;
                bool overwrite = item.Overwrite;
                string? itemError = null;
                try
                {
                    bool sourceIsDirectory = Directory.Exists(src);
                    bool sourceExists = sourceIsDirectory || File.Exists(src);
                    if (!sourceExists)
                    {
                        if (PathUtil.Exists(dest))
                        {
                            // Crash after the destination materialised but before the journal recorded completion.
                            journalService.RecordItem(journal, item, OperationJournalItemStatus.Completed);
                            completed++;
                            bytesDone += Math.Max(0, item.Size);
                            tracker.Report(Path.GetFileName(src), completed, bytesDone);
                            resultItems.Add(new FileOperationItem(src, dest, isDir, overwrite));
                            continue;
                        }
                        itemError = Awaf.Core.Loc.T($"找不到“{Path.GetFileName(src)}”。");
                        journalService.RecordItem(journal, item, OperationJournalItemStatus.Failed, itemError);
                        errors.Add(itemError);
                        completed++;
                        tracker.Report(Path.GetFileName(src), completed, bytesDone);
                        continue;
                    }
                    if (sourceIsDirectory != isDir)
                    {
                        isDir = sourceIsDirectory;
                        item.IsDirectory = isDir;
                        journalService.Save(journal);
                    }
                    if (!isMove && !overwrite && PathUtil.Exists(dest) && LooksLikeCompletedCopy(src, dest, isDir))
                    {
                        journalService.RecordItem(journal, item, OperationJournalItemStatus.Completed);
                        completed++;
                        bytesDone += Math.Max(0, item.Size);
                        tracker.Report(Path.GetFileName(src), completed, bytesDone);
                        resultItems.Add(new FileOperationItem(src, dest, isDir, overwrite));
                        continue;
                    }
                    bool partialDirectoryResume = isDir && Directory.Exists(dest) && Directory.Exists(src) && LooksLikePartialDirectoryCopy(src, dest);
                    if (PathUtil.Exists(dest) && !overwrite && !partialDirectoryResume)
                    {
                        FileConflictDecision decision = conflictResolver is null
                            ? FileConflictDecision.Rename
                            : await conflictResolver(new FileConflictInfo(src, dest, Path.GetFileName(Path.TrimEndingDirectorySeparator(src)), isDir, isMove), ct).ConfigureAwait(false);
                        if (decision == FileConflictDecision.Skip)
                        {
                            journalService.RecordItem(journal, item, OperationJournalItemStatus.Skipped);
                            skipped++;
                            completed++;
                            tracker.Report(Path.GetFileName(src), completed, bytesDone);
                            continue;
                        }
                        if (decision == FileConflictDecision.Replace)
                        {
                            overwrite = true;
                            item.Overwrite = true;
                            if (!isDir && Directory.Exists(dest)) DeletePathPermanently(dest, gate, ct);
                            else if (isDir && File.Exists(dest)) DeletePathPermanently(dest, gate, ct);
                        }
                        else
                        {
                            string? destDir = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dest));
                            if (string.IsNullOrWhiteSpace(destDir)) destDir = journal.DestinationDirectory;
                            string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(src));
                            dest = PathUtil.GetUniqueDestination(destDir, name, isDir, copyStyle: !isMove);
                            item.Destination = dest;
                            journalService.Save(journal);
                        }
                    }

                    if (isMove)
                    {
                        bool moved = false;
                        bool fallback = false;
                        bool mergeDirectory = (overwrite || partialDirectoryResume) && isDir && Directory.Exists(dest);
                        if (mergeDirectory) fallback = true;
                        else
                        {
                            try
                            {
                                if (overwrite)
                                {
                                    if (!isDir && Directory.Exists(dest)) DeletePathPermanently(dest, gate, ct);
                                    else if (isDir && File.Exists(dest)) DeletePathPermanently(dest, gate, ct);
                                }
                                MoveRaw(src, dest, isDir, overwrite);
                                moved = true;
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (IOException) { fallback = true; }
                            catch (Exception ex) { itemError = Awaf.Core.Loc.T($"移动“{Path.GetFileName(src)}”失败：{DirectoryLister.FriendlyError(ex)}"); }
                        }
                        if (!moved && fallback)
                        {
                            try
                            {
                                var planErrors = new List<string>();
                                var plan = new List<WorkItem>();
                                BuildCopyPlan(src, dest, plan, planErrors, gate, ct);
                                if (planErrors.Count > 0) throw new IOException(planErrors[0]);
                                long bytes = 0;
                                long planTotalBytes = plan.Sum(p => p.Size);
                                foreach (var work in plan)
                                {
                                    Checkpoint(gate, ct);
                                    if (work.IsDirectory) Directory.CreateDirectory(work.Destination);
                                    else
                                    {
                                        string? parent = Path.GetDirectoryName(work.Destination);
                                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                                        if (overwrite || !File.Exists(work.Destination))
                                        {
                                            long itemBase = bytes;
                                            CopyFilePausable(work.Source, work.Destination, gate,
                                                copied => progress?.Report(new FileOperationProgress(verb, Path.GetFileName(work.Source), completed, total, itemBase + Math.Min(copied, work.Size), totalBytes)),
                                                ct, overwrite: overwrite, onTempCreated: onTempCreated, onTempRemoved: onTempRemoved);
                                        }
                                    }
                                    bytes += work.Size;
                                }
                                Checkpoint(gate, ct);
                                DeletePathPermanently(src, gate, ct);
                                moved = true;
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex) { itemError = Awaf.Core.Loc.T($"移动“{Path.GetFileName(src)}”失败：{DirectoryLister.FriendlyError(ex)}"); }
                        }
                        if (!moved)
                        {
                            itemError ??= Awaf.Core.Loc.T($"移动“{Path.GetFileName(src)}”失败。");
                            journalService.RecordItem(journal, item, OperationJournalItemStatus.Failed, itemError);
                            errors.Add(itemError);
                            completed++;
                            tracker.Report(Path.GetFileName(src), completed, bytesDone);
                            continue;
                        }
                    }
                    else
                    {
                        var planErrors = new List<string>();
                        var plan = new List<WorkItem>();
                        BuildCopyPlan(src, dest, plan, planErrors, gate, ct);
                        if (planErrors.Count > 0)
                        {
                            itemError = planErrors[0];
                            journalService.RecordItem(journal, item, OperationJournalItemStatus.Failed, itemError);
                            errors.Add(itemError);
                            completed++;
                            tracker.Report(Path.GetFileName(src), completed, bytesDone);
                            continue;
                        }
                        long bytes = 0;
                        foreach (var work in plan)
                        {
                            Checkpoint(gate, ct);
                            try
                            {
                                if (work.IsDirectory) Directory.CreateDirectory(work.Destination);
                                else
                                {
                                    string? parent = Path.GetDirectoryName(work.Destination);
                                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                                    if (overwrite || !File.Exists(work.Destination))
                                    {
                                        long baseBytes = bytesDone + bytes;
                                        CopyFilePausable(work.Source, work.Destination, gate,
                                            copied => tracker.Report(Path.GetFileName(work.Source), completed, baseBytes + Math.Min(copied, work.Size)), ct, overwrite: overwrite,
                                            onTempCreated: onTempCreated, onTempRemoved: onTempRemoved);
                                        try { File.SetLastWriteTime(work.Destination, File.GetLastWriteTime(work.Source)); } catch { }
                                        try
                                        {
                                            var attrs = File.GetAttributes(work.Source);
                                            File.SetAttributes(work.Destination, attrs & ~(FileAttributes.ReparsePoint | FileAttributes.Offline));
                                        }
                                        catch { }
                                    }
                                }
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex)
                            {
                                itemError ??= Awaf.Core.Loc.T($"复制“{Path.GetFileName(work.Source)}”失败：{DirectoryLister.FriendlyError(ex)}");
                            }
                            bytes += work.Size;
                            tracker.Report(Path.GetFileName(work.Source), completed, bytesDone + bytes);
                        }
                        if (itemError is not null)
                        {
                            journalService.RecordItem(journal, item, OperationJournalItemStatus.Failed, itemError);
                            errors.Add(itemError);
                            completed++;
                            tracker.Report(Path.GetFileName(src), completed, bytesDone);
                            continue;
                        }
                    }

                    bytesDone += Math.Max(0, item.Size);
                    journalService.RecordItem(journal, item, OperationJournalItemStatus.Completed);
                    completed++;
                    tracker.Report(Path.GetFileName(src), completed, bytesDone);
                    resultItems.Add(new FileOperationItem(src, dest, isDir, overwrite));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    itemError = Awaf.Core.Loc.T($"{verb}“{Path.GetFileName(src)}”失败：{DirectoryLister.FriendlyError(ex)}");
                    journalService.RecordItem(journal, item, OperationJournalItemStatus.Failed, itemError);
                    errors.Add(itemError);
                    completed++;
                    tracker.Report(Path.GetFileName(src), completed, bytesDone);
                }
            }
        }
        catch (OperationCanceledException)
        {
            journalService.SetStatus(journal, OperationJournalStatus.Cancelled, Awaf.Core.Loc.T("已取消"));
            throw;
        }
        catch (Exception ex)
        {
            journalService.SetStatus(journal, OperationJournalStatus.Failed, ex.Message);
            throw;
        }
        tracker.Complete();
        bool anyFailed = errors.Count > 0 || journal.Items.Any(i => i.Status == OperationJournalItemStatus.Failed);
        if (anyFailed)
        {
            string? error = errors.FirstOrDefault() ?? journal.Items.FirstOrDefault(i => i.Status == OperationJournalItemStatus.Failed)?.Error;
            journalService.Finish(journal, OperationJournalStatus.Failed, error);
        }
        else
        {
            journalService.Finish(journal, OperationJournalStatus.Completed);
        }
        return new FileOperationResult(resultItems, errors, skipped);
    }

    static bool LooksLikeCompletedCopy(string source, string destination, bool isDirectory)
    {
        if (isDirectory) return false;
        try
        {
            if (!File.Exists(source) || !File.Exists(destination)) return false;
            var src = new FileInfo(source);
            var dst = new FileInfo(destination);
            if (src.Length != dst.Length) return false;
            // CopyFilePausable preserves the source write timestamp exactly on the destination.
            return src.LastWriteTimeUtc.Ticks == dst.LastWriteTimeUtc.Ticks;
        }
        catch
        {
            return false;
        }
    }

    static bool LooksLikePartialDirectoryCopy(string source, string destination)
    {
        try
        {
            if (!Directory.Exists(source) || !Directory.Exists(destination)) return false;
            foreach (string file in Directory.EnumerateFiles(source, "*", s_enumeration))
            {
                string target = Path.Combine(destination, Path.GetFileName(file));
                if (!File.Exists(target)) continue;
                var src = new FileInfo(file);
                var dst = new FileInfo(target);
                if (src.Length == dst.Length && src.LastWriteTimeUtc.Ticks == dst.LastWriteTimeUtc.Ticks)
                    return true;
            }
        }
        catch
        {
            // Fall through to normal conflict handling.
        }
        return false;
    }

    static void MoveRaw(string source, string destination, bool isDirectory, bool overwrite = false)
    {
        if (isDirectory) Directory.Move(source, destination);
        else File.Move(source, destination, overwrite);
    }

    static void DeletePathPermanently(string path, OperationPauseGate? gate = null, CancellationToken ct = default)
    {
        Checkpoint(gate, ct);
        var attrs = File.GetAttributes(path);
        bool isDir = (attrs & FileAttributes.Directory) != 0;
        bool isReparse = (attrs & FileAttributes.ReparsePoint) != 0;
        if (isDir && !isReparse)
        {
            foreach (var child in new DirectoryInfo(path).EnumerateFileSystemInfos("*", s_enumeration))
                DeletePathPermanently(child.FullName, gate, ct);
            Checkpoint(gate, ct);
            File.SetAttributes(path, FileAttributes.Normal);
            Directory.Delete(path, recursive: false);
            return;
        }
        Checkpoint(gate, ct);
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
