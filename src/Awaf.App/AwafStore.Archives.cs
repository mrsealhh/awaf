using Awaf.Core;

namespace Awaf.App;

public sealed partial class AwafStore
{
    const string ExtractCanceledMessage = "解压已取消。";

    /// <summary>Context-menu / palette entry: extract the single selected ZIP to a sibling folder or its own folder.</summary>
    public void ExtractSelectedArchive(bool toSubfolder)
    {
        var selected = SelectedEntries();
        if (selected.Count != 1 || !CanExtractArchive(selected[0]))
        {
            Notify("请先选择一个 .zip 压缩包。", NoticeKind.Info);
            return;
        }
        if (toSubfolder) _ = ExtractArchiveToSubfolderAsync(selected[0]);
        else _ = ExtractArchiveHereAsync(selected[0]);
    }

    /// <summary>True for non-directory ZIP entries that carry a usable name and path.</summary>
    public bool CanExtractArchive(FileEntry? entry)
    {
        if (entry is null || entry.IsDirectory) return false;
        if (string.IsNullOrWhiteSpace(entry.Name) || string.IsNullOrWhiteSpace(entry.Path)) return false;
        return string.Equals(Path.GetExtension(entry.Name), ".zip", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Default product action: extracts a ZIP next to the archive into a new uniquely named subfolder,
    /// reloads the folder with that new folder selected, and offers an undo that deletes it.
    /// </summary>
    public async Task<ArchiveExtractResult> ExtractArchiveToSubfolderAsync(FileEntry entry)
    {
        if (_disposed) return FailureResult("", "操作已结束。");
        string zipPath = "";
        var invalid = ValidateArchiveEntry(entry, out zipPath, out string entryError);
        if (invalid is not null)
        {
            Notify(entryError, NoticeKind.Error);
            return invalid;
        }

        string destination = ArchiveService.SuggestExtractDirectory(zipPath);
        bool destinationExisted = PathUtil.Exists(destination);
        var result = await ExtractArchiveAsync(entry, destination, ArchiveConflictPolicy.Rename).ConfigureAwait(true);
        string finalDestination = string.IsNullOrWhiteSpace(result.DestinationDirectory) ? destination : result.DestinationDirectory;

        if (result.Succeeded)
        {
            await RefreshParentSelectingAsync(finalDestination).ConfigureAwait(true);
            bool canUndo = !destinationExisted && Directory.Exists(finalDestination);
            if (canUndo)
            {
                string undoPath = finalDestination;
                PushUndo(new UndoEntry("解压 " + entry.Name, () => UndoDeleteCreatedAsync([undoPath])));
                Notify($"已解压 {result.FilesExtracted} 个文件到“{Path.GetFileName(finalDestination)}”", NoticeKind.Success, "撤销", () => _ = UndoAsync());
            }
            else
            {
                Notify($"已解压 {result.FilesExtracted} 个文件到“{Path.GetFileName(finalDestination)}”", NoticeKind.Success);
            }
            return result;
        }

        bool partial = result.FilesExtracted > 0 || (!destinationExisted && Directory.Exists(finalDestination) && Directory.EnumerateFileSystemEntries(finalDestination).Any());
        if (partial && !IsExtractCanceled(result))
            await RefreshParentSelectingAsync(finalDestination).ConfigureAwait(true);
        else if (IsExtractCanceled(result) && Directory.Exists(finalDestination) && !destinationExisted)
            await RefreshParentSelectingAsync(null).ConfigureAwait(true);

        if (IsExtractCanceled(result))
        {
            Notify(partial ? "解压已取消，已保留已解压的文件。" : "解压已取消。", NoticeKind.Info);
        }
        else if (result.FilesExtracted > 0)
        {
            Notify($"已解压 {result.FilesExtracted} 个文件，但{FirstError(result)}", NoticeKind.Warning);
        }
        else
        {
            Notify("解压失败：" + FirstError(result), NoticeKind.Error);
        }
        return result;
    }

    /// <summary>
    /// Extracts a ZIP into the archive's own folder using the Rename conflict policy
    /// (existing files are preserved; conflicting entries get names like "name (2).ext").
    /// </summary>
    public async Task<ArchiveExtractResult> ExtractArchiveHereAsync(FileEntry entry)
    {
        if (_disposed) return FailureResult("", "操作已结束。");
        string zipPath = "";
        var invalid = ValidateArchiveEntry(entry, out zipPath, out string entryError);
        if (invalid is not null)
        {
            Notify(entryError, NoticeKind.Error);
            return invalid;
        }

        string parent = Path.GetDirectoryName(zipPath) ?? "";
        if (parent.Length == 0)
        {
            const string message = "无法确定压缩包所在的文件夹。";
            Notify(message, NoticeKind.Error);
            return FailureResult(zipPath, message);
        }
        if (!Directory.Exists(parent))
        {
            string message = $"找不到文件夹“{Path.GetFileName(parent)}”。";
            Notify(message, NoticeKind.Error);
            return FailureResult(parent, message);
        }

        var result = await ExtractArchiveAsync(entry, parent, ArchiveConflictPolicy.Rename).ConfigureAwait(true);
        bool inCurrentFolder = !IsHome && string.Equals(parent, CurrentFolder, StringComparison.OrdinalIgnoreCase);

        if (result.Succeeded)
        {
            if (inCurrentFolder) await RefreshSelectingAsync(zipPath).ConfigureAwait(true);
            string message = result.Skipped > 0
                ? $"已解压 {result.FilesExtracted} 个文件到当前文件夹，跳过 {result.Skipped} 项"
                : $"已解压 {result.FilesExtracted} 个文件到当前文件夹";
            Notify(message, NoticeKind.Success);
            return result;
        }

        bool changedFolder = result.FilesExtracted > 0 || IsExtractCanceled(result);
        if (changedFolder && inCurrentFolder)
            await RefreshSelectingAsync(zipPath).ConfigureAwait(true);

        if (IsExtractCanceled(result))
        {
            Notify(result.FilesExtracted > 0 ? "解压已取消，已保留已解压的文件。" : "解压已取消。", NoticeKind.Info);
        }
        else if (result.FilesExtracted > 0)
        {
            Notify($"已解压 {result.FilesExtracted} 个文件，但{FirstError(result)}", NoticeKind.Warning);
        }
        else
        {
            Notify("解压失败：" + FirstError(result), NoticeKind.Error);
        }
        return result;
    }

    /// <summary>
    /// Lower-level extraction entry point: runs <see cref="ArchiveService.ExtractZipAsync"/> as a
    /// cancellable background task with progress updates into the status bar. No refresh or undo is
    /// performed here; callers handle navigation and notifications for successful completions.
    /// </summary>
    public async Task<ArchiveExtractResult> ExtractArchiveAsync(
        FileEntry entry,
        string destinationDirectory,
        ArchiveConflictPolicy policy = ArchiveConflictPolicy.Rename)
    {
        string requestedDestination = destinationDirectory ?? "";
        if (_disposed) return FailureResult(requestedDestination, "操作已结束。");
        if (!CanExtractArchive(entry))
        {
            string message = "只能解压有效的 ZIP 压缩包。";
            Notify(message, NoticeKind.Error);
            return FailureResult(requestedDestination, message);
        }
        if (!PathUtil.TryNormalize(entry.Path, null, out string zipPath, out string pathError))
        {
            string message = "压缩包路径无效：" + pathError;
            Notify(message, NoticeKind.Error);
            return FailureResult(requestedDestination, message);
        }
        if (!PathUtil.TryNormalize(requestedDestination, null, out string destination, out string destinationError))
        {
            string message = "解压目标路径无效：" + destinationError;
            Notify(message, NoticeKind.Error);
            return FailureResult(requestedDestination, message);
        }

        ArchiveExtractResult? published = null;
        await EnqueueOperationAsync(
            "正在解压",
            entry.Name,
            "解压",
            (task, ct, progress) => RunExtractArchiveAsync(zipPath, destination, policy, task, progress, r => published = r, ct),
            indeterminate: true).ConfigureAwait(true);
        return published ?? FailureResult(destination, "操作已结束。");
    }

    async Task<OperationOutcome> RunExtractArchiveAsync(
        string zipPath,
        string destination,
        ArchiveConflictPolicy policy,
        TaskState task,
        IProgress<FileOperationProgress> progress,
        Action<ArchiveExtractResult> publish,
        CancellationToken ct)
    {
        ArchiveExtractResult result;
        try
        {
            var options = new ArchiveExtractOptions(Conflicts: policy);
            result = await AwaitOnUiAsync(ArchiveService.ExtractZipAsync(zipPath, destination, options, progress, ct, task.Gate));
        }
        catch (OperationCanceledException)
        {
            result = new ArchiveExtractResult(false, destination, 0, 0, 0, 0, ExtractCanceledMessage, [ExtractCanceledMessage]);
            publish(result);
            return OperationOutcome.Cancel(ExtractCanceledMessage);
        }
        catch (Exception ex)
        {
            string message = "解压失败：" + ex.Message;
            Notify(message, NoticeKind.Error);
            result = FailureResult(destination, message);
            publish(result);
            return OperationOutcome.Failure(message, result.Errors);
        }

        // A retry from Task Center re-runs only this queued core; repeat a light completion refresh/notice
        // because the high-level caller (e.g. ExtractArchiveToSubfolderAsync) has already returned.
        if (task.RetryCount > 0)
        {
            if (result.Succeeded)
            {
                if (!IsHome) await RefreshParentSelectingAsync(result.DestinationDirectory);
                Notify($"已解压 {result.FilesExtracted} 个文件", NoticeKind.Success);
            }
            else if (!IsExtractCanceled(result))
            {
                Notify("解压未完成：" + FirstError(result), NoticeKind.Warning);
            }
        }

        publish(result);
        if (result.Succeeded)
            return OperationOutcome.Success(result.Message, result.FilesExtracted, result.FilesExtracted, result.BytesExtracted, result.BytesExtracted);
        if (IsExtractCanceled(result))
            return OperationOutcome.Cancel(result.Message);
        return OperationOutcome.Failure(result.Message, result.Errors, result.FilesExtracted, result.FilesExtracted, result.BytesExtracted, result.BytesExtracted);
    }

    ArchiveExtractResult? ValidateArchiveEntry(FileEntry? entry, out string zipPath, out string error)
    {
        zipPath = "";
        error = "";
        if (entry is null || !CanExtractArchive(entry))
        {
            error = "只能解压有效的 ZIP 压缩包。";
            return FailureResult("", error);
        }
        if (!PathUtil.TryNormalize(entry.Path, null, out zipPath, out string pathError))
        {
            error = "压缩包路径无效：" + pathError;
            return FailureResult("", error);
        }
        if (!File.Exists(zipPath))
        {
            error = $"找不到压缩包“{entry.Name}”。";
            return FailureResult("", error);
        }
        return null;
    }

    async Task RefreshParentSelectingAsync(string? selectPath)
    {
        if (IsHome) return;
        string current = CurrentFolder;
        string? parent = string.IsNullOrWhiteSpace(selectPath) ? null : Path.GetDirectoryName(selectPath);
        if (parent is null)
        {
            await RefreshSelectingAsync(selectPath).ConfigureAwait(true);
            return;
        }
        if (string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
            await RefreshSelectingAsync(selectPath).ConfigureAwait(true);
        else
            await NavigateAsync(parent, addToHistory: false, forceReload: true, selectPath: selectPath, notifyOnError: false).ConfigureAwait(true);
    }

    static bool IsExtractCanceled(ArchiveExtractResult result) =>
        !result.Succeeded && string.Equals(result.Message, ExtractCanceledMessage, StringComparison.Ordinal);

    static string FirstError(ArchiveExtractResult result)
    {
        if (result.Errors.Count > 0 && !string.IsNullOrWhiteSpace(result.Errors[0])) return result.Errors[0];
        return string.IsNullOrWhiteSpace(result.Message) ? "未知错误。" : result.Message;
    }

    static ArchiveExtractResult FailureResult(string destination, string message) =>
        new(false, destination, 0, 0, 0, 0, message, [message]);
}
