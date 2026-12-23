using Awaf.Core;

namespace Awaf.App;

public sealed partial class AwafStore
{
    const string ExtractCanceledMessage = "解压已取消。";
    const string CompressCanceledMessage = "压缩已取消。";

    /// <summary>Context-menu / palette entry: extract the single selected archive to a sibling folder or its own folder.</summary>
    public void ExtractSelectedArchive(bool toSubfolder)
    {
        if (IsRecycleView)
        {
            Notify("回收站是虚拟位置，无法解压条目；请先还原项目到原位置后再操作。", NoticeKind.Info);
            return;
        }
        if (IsArchiveView)
        {
            Notify("归档视图是只读虚拟位置，归档内条目不能直接解压；请解压整个压缩包或退出归档后再操作。", NoticeKind.Info);
            return;
        }
        if (IsLibraryView)
        {
            Notify("聚合视图是只读虚拟列表，无法解压；请打开来源文件夹后再操作。", NoticeKind.Info);
            return;
        }
        var selected = SelectedEntries();
        if (selected.Count != 1 || !CanExtractArchive(selected[0]))
        {
            Notify("请先选择一个 ZIP、TAR、TAR.GZ 或 GZ 压缩包。", NoticeKind.Info);
            return;
        }
        if (toSubfolder) _ = ExtractArchiveToSubfolderAsync(selected[0]);
        else _ = ExtractArchiveHereAsync(selected[0]);
    }

    /// <summary>True for non-directory ZIP, TAR, TAR.GZ/TGZ and GZ entries that carry a usable name and path.</summary>
    public bool CanExtractArchive(FileEntry? entry)
    {
        if (entry is null || entry.IsDirectory) return false;
        if (string.IsNullOrWhiteSpace(entry.Name) || string.IsNullOrWhiteSpace(entry.Path)) return false;
        string name = entry.Name.Trim();
        return name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Default product action: extracts an archive next to it into a new uniquely named subfolder,
    /// reloads the folder with that new folder selected, and offers an undo that deletes it.
    /// </summary>
    public async Task<ArchiveExtractResult> ExtractArchiveToSubfolderAsync(FileEntry entry)
    {
        if (_disposed) return FailureResult("", "操作已结束。");
        if (IsRecycleView)
        {
            const string blocked = "回收站是虚拟位置，无法解压条目；请先还原项目到原位置后再操作。";
            Notify(blocked, NoticeKind.Info);
            return FailureResult("", blocked);
        }
        if (Locations.IsArchive(entry.Path))
        {
            const string blocked = "归档视图是只读虚拟位置，归档内条目不能直接解压；请解压整个压缩包或退出归档后再操作。";
            Notify(blocked, NoticeKind.Info);
            return FailureResult("", blocked);
        }
        if (IsLibraryView)
        {
            const string blocked = "聚合视图是只读虚拟列表，无法解压；请打开来源文件夹后再操作。";
            Notify(blocked, NoticeKind.Info);
            return FailureResult("", blocked);
        }
        string archivePath = "";
        var invalid = ValidateArchiveEntry(entry, out archivePath, out string entryError);
        if (invalid is not null)
        {
            Notify(entryError, NoticeKind.Error);
            return invalid;
        }

        string destination = ArchiveService.SuggestExtractDirectory(archivePath);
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
                PushUndo(new UndoEntry("解压 " + entry.Name, () => UndoDeleteCreatedAsync([undoPath]))
                {
                    Kind = OperationKind.Extract,
                    Detail = entry.Name + " → " + Path.GetFileName(undoPath),
                    Redo = () => RedoExtractAsync(archivePath, undoPath),
                });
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
    /// Extracts an archive into its own folder using the Rename conflict policy
    /// (existing files are preserved; conflicting entries get names like "name (2).ext").
    /// </summary>
    public async Task<ArchiveExtractResult> ExtractArchiveHereAsync(FileEntry entry)
    {
        if (_disposed) return FailureResult("", "操作已结束。");
        if (IsRecycleView)
        {
            const string blocked = "回收站是虚拟位置，无法解压条目；请先还原项目到原位置后再操作。";
            Notify(blocked, NoticeKind.Info);
            return FailureResult("", blocked);
        }
        if (Locations.IsArchive(entry.Path))
        {
            const string blocked = "归档视图是只读虚拟位置，归档内条目不能直接解压；请解压整个压缩包或退出归档后再操作。";
            Notify(blocked, NoticeKind.Info);
            return FailureResult("", blocked);
        }
        if (IsLibraryView)
        {
            const string blocked = "聚合视图是只读虚拟列表，无法解压；请打开来源文件夹后再操作。";
            Notify(blocked, NoticeKind.Info);
            return FailureResult("", blocked);
        }
        string archivePath = "";
        var invalid = ValidateArchiveEntry(entry, out archivePath, out string entryError);
        if (invalid is not null)
        {
            Notify(entryError, NoticeKind.Error);
            return invalid;
        }

        string parent = Path.GetDirectoryName(archivePath) ?? "";
        if (parent.Length == 0)
        {
            const string message = "无法确定压缩包所在的文件夹。";
            Notify(message, NoticeKind.Error);
            return FailureResult(archivePath, message);
        }
        if (!Directory.Exists(parent))
        {
            string message = $"找不到文件夹“{Path.GetFileName(parent)}”。";
            Notify(message, NoticeKind.Error);
            return FailureResult(parent, message);
        }

        var result = await ExtractArchiveAsync(entry, parent, ArchiveConflictPolicy.Rename).ConfigureAwait(true);
        InvalidateListingCacheForFolder(parent);
        bool inCurrentFolder = !IsHome && string.Equals(parent, CurrentFolder, StringComparison.OrdinalIgnoreCase);

        if (result.Succeeded)
        {
            if (inCurrentFolder) await RefreshSelectingAsync(archivePath).ConfigureAwait(true);
            ClearRedoHistory();
            string message = result.Skipped > 0
                ? $"已解压 {result.FilesExtracted} 个文件到当前文件夹，跳过 {result.Skipped} 项"
                : $"已解压 {result.FilesExtracted} 个文件到当前文件夹";
            Notify(message, NoticeKind.Success);
            return result;
        }

        bool changedFolder = result.FilesExtracted > 0 || IsExtractCanceled(result);
        if (changedFolder && inCurrentFolder)
            await RefreshSelectingAsync(archivePath).ConfigureAwait(true);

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
    /// Lower-level extraction entry point: runs <see cref="ArchiveService.ExtractAsync"/> as a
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
        if (Locations.IsArchive(entry.Path))
        {
            const string blocked = "归档视图是只读虚拟位置，归档内条目不能直接解压；请解压整个压缩包或退出归档后再操作。";
            Notify(blocked, NoticeKind.Info);
            return FailureResult(requestedDestination, blocked);
        }
        if (!CanExtractArchive(entry))
        {
            string message = "只能解压有效的 ZIP、TAR、TAR.GZ 或 GZ 压缩包。";
            Notify(message, NoticeKind.Error);
            return FailureResult(requestedDestination, message);
        }
        if (!PathUtil.TryNormalize(entry.Path, null, out string archivePath, out string pathError))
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
            (task, ct, progress) => RunExtractArchiveAsync(archivePath, destination, policy, task, progress, r => published = r, ct),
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
            result = await AwaitOnUiAsync(ArchiveService.ExtractAsync(zipPath, destination, options, progress, task.Cts.Token, task.Gate));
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

    ArchiveExtractResult? ValidateArchiveEntry(FileEntry? entry, out string archivePath, out string error)
    {
        archivePath = "";
        error = "";
        if (entry is null || !CanExtractArchive(entry))
        {
            error = "只能解压有效的 ZIP、TAR、TAR.GZ 或 GZ 压缩包。";
            return FailureResult("", error);
        }
        if (!PathUtil.TryNormalize(entry.Path, null, out archivePath, out string pathError))
        {
            error = "压缩包路径无效：" + pathError;
            return FailureResult("", error);
        }
        if (!File.Exists(archivePath))
        {
            error = $"找不到压缩包“{entry.Name}”。";
            return FailureResult("", error);
        }
        return null;
    }

    // ---- ZIP creation ---------------------------------------------------------------------------------

    /// <summary>True when the current folder is not Home and there is a usable selection to compress.</summary>
    public bool CanCompressSelection() => CanCompressSelection(SelectedEntries());

    /// <summary>True for a non-empty selection inside a real folder (Home and vault-style views are excluded).</summary>
    public bool CanCompressSelection(IReadOnlyList<FileEntry>? entries)
    {
        if (IsLibraryView || IsArchiveView || IsRecycleView || IsHome || string.IsNullOrWhiteSpace(CurrentFolder)) return false;
        if (entries is null || entries.Count == 0) return false;
        foreach (var entry in entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Name) || string.IsNullOrWhiteSpace(entry.Path)) return false;
        }
        return true;
    }

    /// <summary>Compresses the current selection into a new unique ZIP in the current folder.</summary>
    public async Task<ArchiveCreateResult> CompressSelectedAsync() => await CompressSelectedAsAsync(ArchiveFormat.Zip).ConfigureAwait(true);

    /// <summary>Compresses the current selection into a new unique archive in the requested format.</summary>
    public Task<ArchiveCreateResult> CompressSelectedAsync(ArchiveFormat format) => CompressSelectedAsAsync(format);

    /// <summary>Compresses the current selection into a new unique TAR, TAR.GZ or ZIP in the current folder.</summary>
    public async Task<ArchiveCreateResult> CompressSelectedAsAsync(ArchiveFormat format)
    {
        if (_disposed) return CompressFailureResult("", "操作已结束。");
        if (IsRecycleView)
        {
            const string blocked = "回收站是虚拟位置，无法压缩；请先还原项目到原位置后再操作。";
            Notify(blocked, NoticeKind.Info);
            return CompressFailureResult("", blocked);
        }
        if (IsArchiveView)
        {
            const string blocked = "归档视图是只读虚拟位置，无法压缩；请退出归档后再操作。";
            Notify(blocked, NoticeKind.Info);
            return CompressFailureResult("", blocked);
        }
        if (IsLibraryView)
        {
            const string blocked = "聚合视图是只读虚拟列表，无法压缩；请打开来源文件夹后再操作。";
            Notify(blocked, NoticeKind.Info);
            return CompressFailureResult("", blocked);
        }
        if (IsHome)
        {
            const string message = "主页不支持压缩操作。";
            Notify(message, NoticeKind.Info);
            return CompressFailureResult("", message);
        }
        if (format is not (ArchiveFormat.Zip or ArchiveFormat.Tar or ArchiveFormat.TarGz))
        {
            const string message = "不支持的压缩格式：仅支持创建 ZIP、TAR 和 TAR.GZ 压缩包。";
            Notify(message, NoticeKind.Error);
            return CompressFailureResult("", message);
        }
        var selected = SelectedEntries();
        if (selected.Count == 0)
        {
            const string message = "请先选择要压缩的文件或文件夹。";
            Notify(message, NoticeKind.Info);
            return CompressFailureResult("", message);
        }
        return await CompressSelectionToAsync(selected, format).ConfigureAwait(true);
    }

    /// <summary>Fire-and-forget convenience wrapper for context menus and the command palette.</summary>
    public void CompressSelected()
    {
        _ = CompressSelectedAsync();
    }

    /// <summary>
    /// Compresses the entries into a new unique ZIP in the current folder (named after the single
    /// selected item, or "Archive.zip" for multi-selection), refreshes and selects the archive, and
    /// pushes an undo that deletes the newly created archive.
    /// </summary>
    public Task<ArchiveCreateResult> CompressSelectionToZipAsync(IReadOnlyList<FileEntry> entries) =>
        CompressSelectionToAsync(entries, ArchiveFormat.Zip);

    /// <summary>
    /// Compresses the entries into a new unique archive in the current folder using the requested
    /// format (ZIP, TAR or TAR.GZ), named after the single selected item or "Archive" for
    /// multi-selection, refreshes and selects the archive, and pushes an undo that deletes it.
    /// </summary>
    public async Task<ArchiveCreateResult> CompressSelectionToAsync(IReadOnlyList<FileEntry> entries, ArchiveFormat format)
    {
        if (_disposed) return CompressFailureResult("", "操作已结束。");
        if (IsRecycleView)
        {
            const string blocked = "回收站是虚拟位置，无法压缩；请先还原项目到原位置后再操作。";
            Notify(blocked, NoticeKind.Info);
            return CompressFailureResult("", blocked);
        }
        if (IsArchiveView)
        {
            const string blocked = "归档视图是只读虚拟位置，无法压缩；请退出归档后再操作。";
            Notify(blocked, NoticeKind.Info);
            return CompressFailureResult("", blocked);
        }
        if (IsLibraryView)
        {
            const string blocked = "聚合视图是只读虚拟列表，无法压缩；请打开来源文件夹后再操作。";
            Notify(blocked, NoticeKind.Info);
            return CompressFailureResult("", blocked);
        }
        if (IsHome)
        {
            const string message = "主页不支持压缩操作。";
            Notify(message, NoticeKind.Info);
            return CompressFailureResult("", message);
        }
        if (format is not (ArchiveFormat.Zip or ArchiveFormat.Tar or ArchiveFormat.TarGz))
        {
            const string message = "不支持的压缩格式：仅支持创建 ZIP、TAR 和 TAR.GZ 压缩包。";
            Notify(message, NoticeKind.Error);
            return CompressFailureResult("", message);
        }
        if (entries is null || entries.Count == 0)
        {
            const string message = "请先选择要压缩的文件或文件夹。";
            Notify(message, NoticeKind.Info);
            return CompressFailureResult("", message);
        }

        string targetDirectory = CurrentFolder;
        if (string.IsNullOrWhiteSpace(targetDirectory))
        {
            try
            {
                if (PathUtil.TryNormalize(entries[0].Path, null, out string firstPath, out _))
                    targetDirectory = Path.GetDirectoryName(firstPath) ?? "";
            }
            catch
            {
                targetDirectory = "";
            }
        }
        if (string.IsNullOrWhiteSpace(targetDirectory) || !Directory.Exists(targetDirectory))
        {
            const string message = "无法确定压缩包保存文件夹。";
            Notify(message, NoticeKind.Error);
            return CompressFailureResult("", message);
        }

        string baseName;
        if (entries.Count == 1)
        {
            var single = entries[0];
            string rawName = single?.Name ?? "";
            if (string.IsNullOrWhiteSpace(rawName))
            {
                baseName = "Archive";
            }
            else if (single is not null && single.IsDirectory)
            {
                baseName = rawName.Trim();
            }
            else
            {
                baseName = ArchiveService.GetArchiveBaseName(rawName).Trim();
            }
            if (string.IsNullOrWhiteSpace(baseName)) baseName = "Archive";
        }
        else
        {
            baseName = "Archive";
        }

        string destination = ArchiveService.SuggestArchivePath(targetDirectory, baseName, format);
        string[] sourcePaths = entries.Where(e => e is not null && !string.IsNullOrWhiteSpace(e.Path)).Select(e => e.Path).ToArray();
        var result = await CompressAsync(entries, destination, format).ConfigureAwait(true);
        string finalZip = string.IsNullOrWhiteSpace(result.ZipPath) ? destination : result.ZipPath;
        bool archiveCreated = File.Exists(finalZip) && (result.FilesAdded > 0 || result.DirectoriesAdded > 0);

        if (result.Succeeded && archiveCreated)
        {
            await RefreshParentSelectingAsync(finalZip).ConfigureAwait(true);
            string undoZip = finalZip;
            PushUndo(new UndoEntry("压缩 " + Path.GetFileName(finalZip), () => UndoDeleteCreatedAsync([undoZip]))
            {
                Kind = OperationKind.Compress,
                Detail = undoZip,
                Redo = () => RedoCompressAsync(sourcePaths, undoZip, format),
            });
            string message = result.FilesAdded > 0
                ? $"已压缩 {result.FilesAdded} 个文件到“{Path.GetFileName(finalZip)}”"
                : $"已创建压缩包“{Path.GetFileName(finalZip)}”";
            if (result.Skipped > 0) message += $"，跳过 {result.Skipped} 项";
            Notify(message, NoticeKind.Success, "撤销", () => _ = UndoAsync());
            return result;
        }

        if (IsCompressCanceled(result))
        {
            Notify("压缩已取消。", NoticeKind.Info);
            return result;
        }

        if (archiveCreated)
        {
            await RefreshParentSelectingAsync(finalZip).ConfigureAwait(true);
            string undoZip = finalZip;
            PushUndo(new UndoEntry("压缩 " + Path.GetFileName(finalZip), () => UndoDeleteCreatedAsync([undoZip]))
            {
                Kind = OperationKind.Compress,
                Detail = undoZip,
                Redo = () => RedoCompressAsync(sourcePaths, undoZip, format),
            });
            Notify($"已压缩 {result.FilesAdded} 个文件到“{Path.GetFileName(finalZip)}”，但{FirstError(result)}", NoticeKind.Warning, "撤销", () => _ = UndoAsync());
            return result;
        }

        Notify("压缩失败：" + FirstError(result), NoticeKind.Error);
        return result;
    }

    /// <summary>
    /// Lower-level ZIP creation entry point: runs <see cref="ArchiveService.CreateZipAsync"/> as a
    /// cancellable background task with progress updates into the status bar. No refresh, undo or
    /// success notification is performed here; callers handle navigation for completed archives.
    /// </summary>
    public Task<ArchiveCreateResult> CompressAsync(IReadOnlyList<FileEntry> entries, string destinationPath) =>
        CompressAsync(entries, destinationPath, ArchiveFormat.Zip);

    /// <summary>
    /// Lower-level archive creation entry point for ZIP, TAR and TAR.GZ. Runs the format-specific
    /// <see cref="ArchiveService"/> writer as a cancellable, pausable background task with progress
    /// updates into the status bar. No refresh, undo or success notification is performed here.
    /// </summary>
    public async Task<ArchiveCreateResult> CompressAsync(IReadOnlyList<FileEntry> entries, string destinationPath, ArchiveFormat format)
    {
        string requested = destinationPath ?? "";
        if (_disposed) return CompressFailureResult(requested, "操作已结束。") with { Format = format };
        if (format is not (ArchiveFormat.Zip or ArchiveFormat.Tar or ArchiveFormat.TarGz))
        {
            const string message = "不支持的压缩格式：仅支持创建 ZIP、TAR 和 TAR.GZ 压缩包。";
            Notify(message, NoticeKind.Error);
            return CompressFailureResult(requested, message) with { Format = format };
        }
        if (entries is null || entries.Count == 0)
        {
            const string message = "请先选择要压缩的文件或文件夹。";
            Notify(message, NoticeKind.Info);
            return CompressFailureResult(requested, message) with { Format = format };
        }

        var sourcePaths = new List<string>(entries.Count);
        foreach (var entry in entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Path))
            {
                const string message = "压缩项目路径无效。";
                Notify(message, NoticeKind.Error);
                return CompressFailureResult(requested, message) with { Format = format };
            }
            if (!PathUtil.TryNormalize(entry.Path, null, out string normalized, out string pathError))
            {
                string message = "压缩项目路径无效：" + pathError;
                Notify(message, NoticeKind.Error);
                return CompressFailureResult(requested, message) with { Format = format };
            }
            sourcePaths.Add(normalized);
        }

        if (!PathUtil.TryNormalize(requested, null, out string zipPath, out string destinationError))
        {
            string message = "压缩包保存路径无效：" + destinationError;
            Notify(message, NoticeKind.Error);
            return CompressFailureResult(requested, message) with { Format = format };
        }

        string formatLabel = format switch
        {
            ArchiveFormat.Tar => "TAR",
            ArchiveFormat.TarGz => "TAR.GZ",
            _ => "ZIP",
        };
        string kindLabel = format == ArchiveFormat.Zip ? "压缩" : "压缩为 " + formatLabel;
        string label = format == ArchiveFormat.Zip ? "正在压缩" : "正在压缩为 " + formatLabel;
        string detail = entries.Count == 1 ? entries[0].Name : $"{entries.Count} 个项目";
        ArchiveCreateResult? published = null;
        await EnqueueOperationAsync(
            label,
            detail,
            kindLabel,
            (task, ct, progress) => RunCompressArchiveAsync(sourcePaths, zipPath, format, task, progress, r => published = r, ct),
            indeterminate: true).ConfigureAwait(true);
        return published ?? (CompressFailureResult(zipPath, "操作已结束。") with { Format = format });
    }

    async Task<OperationOutcome> RunCompressArchiveAsync(
        IReadOnlyList<string> sourcePaths,
        string zipPath,
        ArchiveFormat format,
        TaskState task,
        IProgress<FileOperationProgress> progress,
        Action<ArchiveCreateResult> publish,
        CancellationToken ct)
    {
        ArchiveCreateResult result;
        try
        {
            result = await AwaitOnUiAsync(ArchiveService.CreateArchiveAsync(
                sourcePaths, zipPath, format, null, progress, task.Cts.Token, task.Gate)).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            result = CompressFailureResult(zipPath, CompressCanceledMessage) with { Format = format };
            publish(result);
            return OperationOutcome.Cancel(CompressCanceledMessage);
        }
        catch (Exception ex)
        {
            string message = "压缩失败：" + ex.Message;
            result = CompressFailureResult(zipPath, message) with { Format = format };
            publish(result);
            return OperationOutcome.Failure(message, result.Errors);
        }
        publish(result);
        if (task.RetryCount > 0)
        {
            if (result.Succeeded)
            {
                if (!IsHome) await RefreshParentSelectingAsync(result.ZipPath).ConfigureAwait(true);
                Notify($"已压缩 {result.FilesAdded} 个文件", NoticeKind.Success);
            }
            else if (!IsCompressCanceled(result))
            {
                Notify("压缩未完成：" + FirstError(result), NoticeKind.Warning);
            }
        }
        if (result.Succeeded) return OperationOutcome.Success($"已压缩 {result.FilesAdded} 个文件", result.FilesAdded, result.FilesAdded, result.BytesWritten, result.BytesWritten);
        if (IsCompressCanceled(result)) return OperationOutcome.Cancel(result.Message);
        return OperationOutcome.Failure(result.Message, result.Errors);
    }

    async Task RefreshParentSelectingAsync(string? selectPath)
    {
        if (IsHome) return;
        string current = CurrentFolder;
        string? parent = string.IsNullOrWhiteSpace(selectPath) ? null : Path.GetDirectoryName(selectPath);
        if (!string.IsNullOrWhiteSpace(parent)) InvalidateListingCacheForFolder(parent);
        if (parent is null)
        {
            await RefreshSelectingAsync(selectPath).ConfigureAwait(true);
            return;
        }
        if (string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
            await RefreshSelectingAsync(selectPath).ConfigureAwait(true);
        else
            await NavigateAsync(parent, addToHistory: IsArchiveView, forceReload: true, selectPath: selectPath, notifyOnError: false).ConfigureAwait(true);
    }

    static bool IsExtractCanceled(ArchiveExtractResult result) =>
        !result.Succeeded && string.Equals(result.Message, ExtractCanceledMessage, StringComparison.Ordinal);

    static bool IsCompressCanceled(ArchiveCreateResult result) =>
        !result.Succeeded && string.Equals(result.Message, CompressCanceledMessage, StringComparison.Ordinal);

    static string FirstError(ArchiveExtractResult result)
    {
        if (result.Errors.Count > 0 && !string.IsNullOrWhiteSpace(result.Errors[0])) return result.Errors[0];
        return string.IsNullOrWhiteSpace(result.Message) ? "未知错误。" : result.Message;
    }

    static string FirstError(ArchiveCreateResult result)
    {
        if (result.Errors.Count > 0 && !string.IsNullOrWhiteSpace(result.Errors[0])) return result.Errors[0];
        return string.IsNullOrWhiteSpace(result.Message) ? "未知错误。" : result.Message;
    }

    static ArchiveExtractResult FailureResult(string destination, string message) =>
        new(false, destination, 0, 0, 0, 0, message, [message]);

    static ArchiveCreateResult CompressFailureResult(string zipPath, string message) =>
        new(false, zipPath, 0, 0, 0, 0, message, [message]);
}
