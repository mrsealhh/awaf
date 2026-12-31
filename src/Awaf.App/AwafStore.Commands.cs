using System.Security.Cryptography;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    // ---- Notices & dialogs -----------------------------------------------------------------------------

    public void Notify(string text, NoticeKind kind = NoticeKind.Info, string? actionLabel = null, Action? action = null)
    {
        int id = ++_noticeSeq;
        Notice.Value = new NoticeState(id, text, kind, actionLabel, action);
        _ = DismissNoticeLaterAsync(id, action is null ? 4600 : 7600);
    }

    async Task DismissNoticeLaterAsync(int id, int delayMs)
    {
        await Task.Delay(delayMs).ConfigureAwait(false);
        await SwitchToUiThread();
        if (_disposed) return;
        if (id == _noticeSeq && Notice.Peek()?.Id == id) Notice.Value = null;
    }

    public void DismissNotice()
    {
        _noticeSeq++;
        Notice.Value = null;
    }

    public void CloseDialog()
    {
        Dialog.Value = null;
        HashState.Value = null;
        FocusListSoon();
        if (Watching.Peek()) ScheduleWatchRefresh();
    }

    public async Task SubmitDialogAsync(string value)
    {
        var dialog = Dialog.Peek();
        if (dialog?.OnConfirm is null) return;
        try
        {
            await AwaitOnUiAsync(dialog.OnConfirm(value));
        }
        catch (Exception ex)
        {
            Notify(Awaf.Core.Loc.T("操作失败：") + ex.Message, NoticeKind.Error);
        }
    }

    void OpenPrompt(string title, string message, string initialValue, string confirmLabel, Func<string, Task> onConfirm, string? placeholder = null)
    {
        CommandOpen.Value = false;
        QuickLookOpen.Value = false;
        SettingsOpen.Value = false;
        DialogInput.Value = initialValue;
        Dialog.Value = new DialogState(DialogKind.Prompt, title, message, confirmLabel, false, initialValue, placeholder, onConfirm);
        FocusLater(DialogInputRef);
    }

    void OpenConfirm(string title, string message, string confirmLabel, bool danger, Func<Task> onConfirm)
    {
        CommandOpen.Value = false;
        QuickLookOpen.Value = false;
        SettingsOpen.Value = false;
        DialogInput.Value = "";
        Dialog.Value = new DialogState(DialogKind.Confirm, title, message, confirmLabel, danger, OnConfirm: _ => onConfirm());
    }

    public void OpenShortcutsDialog()
    {
        Dialog.Value = new DialogState(DialogKind.Shortcuts, Awaf.Core.Loc.T("键盘快捷键"), Awaf.Core.Loc.T("所有常用操作都可以脱离鼠标完成。"));
    }

    public void OpenAboutDialog()
    {
        Dialog.Value = new DialogState(DialogKind.About, Awaf.Core.Loc.T("关于 Awaf"), "Awa File Explorer · Orbit through your files.");
    }

    public void OpenSettings() => OpenSettings(null);

    public void OpenSettings(string? category)
    {
        if (AgentActivityOpen.Peek()) CloseAgentActivity();
        CommandOpen.Value = false;
        RefreshBackdrop();
        RefreshAgentApprovals();
        SettingsQuery.Value = "";
        if (!string.IsNullOrWhiteSpace(category)) SetSettingsCategory(category);
        else if (Array.IndexOf(SettingsCategoryIds, SettingsCategory.Peek()) < 0)
            SettingsCategory.Value = "appearance";
        SettingsOpen.Value = true;
        Persist();
    }

    public void CloseSettings()
    {
        if (KeymapCapturingAction.Peek() is not null) CancelShortcutCapture();
        if (!SettingsOpen.Peek()) return;
        SettingsOpen.Value = false;
        SettingsQuery.Value = "";
        SchedulePostUseMemoryTrim();
    }

    // ---- File mutations --------------------------------------------------------------------------------

    static string UniqueName(string directory, string baseName, string extension)
    {
        string candidate = Path.Combine(directory, baseName + extension);
        if (!PathUtil.Exists(candidate)) return baseName + extension;
        for (int n = 2; n < 100000; n++)
        {
            string name = $"{baseName} ({n}){extension}";
            if (!PathUtil.Exists(Path.Combine(directory, name))) return name;
        }
        return $"{baseName} ({Guid.NewGuid():N}){extension}";
    }

    public void PromptNewFolder()
    {
        if (IsSecondaryActive) { PromptNewFolderSecondary(); return; }
        if (IsRecycleView)
        {
            Notify(Awaf.Core.Loc.T("回收站是虚拟位置，无法新建文件夹；请先还原项目或返回文件夹。"), NoticeKind.Info);
            return;
        }
        if (IsArchiveView)
        {
            Notify(Awaf.Core.Loc.T("归档视图是只读虚拟位置，无法新建文件夹；请退出归档后在真实文件夹中操作。"), NoticeKind.Info);
            return;
        }
        if (IsLibraryView)
        {
            Notify(Awaf.Core.Loc.T("聚合视图是只读虚拟列表，无法新建文件夹；请打开来源文件夹后再操作，或使用“管理来源”调整聚合目录。"), NoticeKind.Info);
            return;
        }
        string parent = CurrentFolder;
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
        {
            Notify(Awaf.Core.Loc.T("请先打开一个文件夹，再新建文件夹。"), NoticeKind.Info);
            return;
        }
        string initial = UniqueName(parent, Awaf.Core.Loc.T("新建文件夹"), "");
        OpenPrompt(Awaf.Core.Loc.T("新建文件夹"), Awaf.Core.Loc.T("输入文件夹名称"), initial, Awaf.Core.Loc.T("创建"), async value =>
        {
            string name = (value ?? "").Trim();
            if (!FileNameValidator.TryValidateFolderName(name, out string error)) { Notify(error, NoticeKind.Error); return; }
            var result = await AwaitOnUiAsync(_ops.CreateFolderAsync(parent, name));
            if (!result.Succeeded) { Notify(result.Errors[0], NoticeKind.Error); return; }
            string created = result.Items[0].Destination;
            InvalidateListingCacheForFolder(parent);
            CloseDialog();
            await RefreshSelectingAsync(created);
            PushUndo(new UndoEntry(Awaf.Core.Loc.T("新建文件夹"), () => UndoDeleteCreatedAsync([created]))
            {
                Kind = OperationKind.NewFolder,
                Detail = created,
                Redo = () => RedoCreateAsync(parent, name, isDirectory: true, created),
            });
            Notify(Awaf.Core.Loc.T("已创建文件夹"), NoticeKind.Success, Awaf.Core.Loc.T("撤销"), () => _ = UndoAsync());
        }, Awaf.Core.Loc.T("例如：项目资料"));
    }

    public void PromptNewFile()
    {
        if (IsSecondaryActive) { PromptNewFileSecondary(); return; }
        if (IsRecycleView)
        {
            Notify(Awaf.Core.Loc.T("回收站是虚拟位置，无法新建文件；请先还原项目或返回文件夹。"), NoticeKind.Info);
            return;
        }
        if (IsArchiveView)
        {
            Notify(Awaf.Core.Loc.T("归档视图是只读虚拟位置，无法新建文件；请退出归档后在真实文件夹中操作。"), NoticeKind.Info);
            return;
        }
        if (IsLibraryView)
        {
            Notify(Awaf.Core.Loc.T("聚合视图是只读虚拟列表，无法新建文件；请打开来源文件夹后再操作。"), NoticeKind.Info);
            return;
        }
        string parent = CurrentFolder;
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
        {
            Notify(Awaf.Core.Loc.T("请先打开一个文件夹，再新建文件。"), NoticeKind.Info);
            return;
        }
        string initial = UniqueName(parent, Awaf.Core.Loc.T("新建文本文档"), ".txt");
        OpenPrompt(Awaf.Core.Loc.T("新建文件"), Awaf.Core.Loc.T("输入文件名（含扩展名）"), initial, Awaf.Core.Loc.T("创建"), async value =>
        {
            string name = (value ?? "").Trim();
            if (!FileNameValidator.TryValidate(name, out string error)) { Notify(error, NoticeKind.Error); return; }
            var result = await AwaitOnUiAsync(_ops.CreateFileAsync(parent, name));
            if (!result.Succeeded) { Notify(result.Errors[0], NoticeKind.Error); return; }
            string created = result.Items[0].Destination;
            InvalidateListingCacheForFolder(parent);
            CloseDialog();
            await RefreshSelectingAsync(created);
            PushUndo(new UndoEntry(Awaf.Core.Loc.T("新建文件"), () => UndoDeleteCreatedAsync([created]))
            {
                Kind = OperationKind.NewFile,
                Detail = created,
                Redo = () => RedoCreateAsync(parent, name, isDirectory: false, created),
            });
            Notify(Awaf.Core.Loc.T("已创建文件"), NoticeKind.Success, Awaf.Core.Loc.T("撤销"), () => _ = UndoAsync());
        }, Awaf.Core.Loc.T("例如：笔记.md"));
    }

    public void PromptRename()
    {
        if (IsSecondaryActive) { PromptRenameSecondary(); return; }
        if (IsRecycleView)
        {
            Notify(Awaf.Core.Loc.T("回收站是虚拟位置，无法重命名项目；请先还原到原位置后再重命名。"), NoticeKind.Info);
            return;
        }
        if (IsArchiveView)
        {
            Notify(Awaf.Core.Loc.T("归档视图是只读虚拟位置，无法重命名条目；请退出归档后再操作。"), NoticeKind.Info);
            return;
        }
        var selected = SelectedEntries();
        if (selected.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("请选择要重命名的项目。"), NoticeKind.Info);
            return;
        }
        if (selected.Count > 1)
        {
            PromptBatchRename(selected);
            return;
        }
        var entry = selected[0];
        if (PathUtil.IsDriveRoot(entry.Path))
        {
            Notify(Awaf.Core.Loc.T("无法重命名驱动器。"), NoticeKind.Warning);
            return;
        }
        string oldName = entry.Name;
        string oldPath = entry.Path;
        string parent = Path.GetDirectoryName(oldPath) ?? "";
        OpenPrompt(Awaf.Core.Loc.T("重命名"), Awaf.Core.Loc.T("输入新的名称"), oldName, Awaf.Core.Loc.T("重命名"), async value =>
        {
            string newName = (value ?? "").Trim();
            if (string.Equals(newName, oldName, StringComparison.Ordinal)) { CloseDialog(); return; }
            if (!FileNameValidator.TryValidate(newName, out string error)) { Notify(error, NoticeKind.Error); return; }
            var result = await AwaitOnUiAsync(_ops.RenameAsync(oldPath, newName));
            if (!result.Succeeded) { Notify(result.Errors[0], NoticeKind.Error); return; }
            string newPath = result.Items.Count > 0 ? result.Items[0].Destination : Path.Combine(parent, newName);
            InvalidateListingCacheForItem(oldPath);
            InvalidateListingCacheForItem(newPath);
            InvalidateListingCacheForFolder(parent);
            CloseDialog();
            await RefreshSelectingAsync(newPath);
            PushUndo(new UndoEntry(Awaf.Core.Loc.T("重命名 ") + oldName, () => UndoRenameAsync(newPath, oldName, oldPath))
            {
                Kind = OperationKind.Rename,
                Detail = oldName + " → " + newName,
                Redo = () => RedoRenameAsync(oldPath, newName, newPath),
            });
            Notify(Awaf.Core.Loc.T("已重命名"), NoticeKind.Success, Awaf.Core.Loc.T("撤销"), () => _ = UndoAsync());
        }, Awaf.Core.Loc.T("输入新名称"));
    }

    void PromptBatchRename(IReadOnlyList<FileEntry> selected)
    {
        string[] paths = selected.Select(e => e.Path).ToArray();
        int count = paths.Length;
        OpenPrompt(Awaf.Core.Loc.T("批量重命名"), Awaf.Core.Loc.T($"将重命名 {count} 个项目。可用变量：{{name}} 原名、{{n}} / {{nn}} 序号、{{ext}} 扩展名；未写 {{ext}} 时自动保留原扩展名。"), "{name}_{n}", Awaf.Core.Loc.T("重命名"), async value =>
        {
            string template = (value ?? "").Trim();
            var result = await AwaitOnUiAsync(_ops.RenameBatchAsync(paths, template));
            if (!result.Succeeded)
            {
                Notify(result.Errors.Count > 0 ? result.Errors[0] : Awaf.Core.Loc.T("批量重命名失败。"), NoticeKind.Error);
                return;
            }
            var items = result.Items.ToArray();
            foreach (var item in items)
            {
                InvalidateListingCacheForItem(item.Source);
                InvalidateListingCacheForItem(item.Destination);
            }
            CloseDialog();
            string? first = items.Length > 0 ? items[0].Destination : null;
            await RefreshSelectingAsync(first);
            PushUndo(new UndoEntry(Awaf.Core.Loc.T($"批量重命名 {items.Length} 项"), () => UndoBatchRenameAsync(items))
            {
                Kind = OperationKind.BatchRename,
                Detail = BatchRenameDetail(items),
                Redo = () => RedoBatchRenameAsync(items),
            });
            Notify(Awaf.Core.Loc.T($"已重命名 {items.Length} 项"), NoticeKind.Success, Awaf.Core.Loc.T("撤销"), () => _ = UndoAsync());
        }, Awaf.Core.Loc.T("例如：Project_{n} 或 {name}_{nn}"));
    }

    static string BatchRenameDetail(IReadOnlyList<FileOperationItem> items)
    {
        if (items.Count == 0) return "";
        string first = $"{Path.GetFileName(items[0].Source)} → {Path.GetFileName(items[0].Destination)}";
        if (items.Count == 1) return first;
        return Awaf.Core.Loc.T($"{items.Count} 项 · {first} 等");
    }

    public void CopySelection(bool cut)
    {
        if (IsSecondaryActive) { CopySecondarySelection(cut); return; }
        if (IsRecycleView)
        {
            Notify(Awaf.Core.Loc.T("回收站是虚拟位置，无法复制或剪切项目；请先还原到原位置后再操作。"), NoticeKind.Info);
            return;
        }
        if (IsArchiveView)
        {
            Notify(Awaf.Core.Loc.T("归档视图是只读虚拟位置，无法复制或剪切条目；可解压整个压缩包或退出归档后操作。"), NoticeKind.Info);
            return;
        }
        var selected = SelectedEntries();
        if (selected.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("请先选择要") + (cut ? Awaf.Core.Loc.T("剪切") : Awaf.Core.Loc.T("复制")) + Awaf.Core.Loc.T("的项目。"), NoticeKind.Info);
            return;
        }
        string[] paths = DragOutData.SelectPaths(selected);
        if (paths.Length == 0)
        {
            Notify(Awaf.Core.Loc.T("所选项目不是可复制或剪切的本地文件。"), NoticeKind.Info);
            return;
        }
        CopyPathsToClipboard(paths, cut);
    }

    public void ClearClipboard() => ClearClipboardInternal();

    public void ShowMoreRows() => VisibleLimit.Value = Math.Min(VisibleLimit.Peek() + 400, 100000);

    public void CycleSortColumn()
    {
        SortColumn next = SortColumn.Peek() switch
        {
            Awaf.Core.SortColumn.Name => Awaf.Core.SortColumn.Modified,
            Awaf.Core.SortColumn.Modified => Awaf.Core.SortColumn.Type,
            Awaf.Core.SortColumn.Type => Awaf.Core.SortColumn.Size,
            _ => Awaf.Core.SortColumn.Name,
        };
        SetSort(next, false);
    }

    public Task PasteAsync()
    {
        if (IsSecondaryActive) return PasteIntoFolderAsync(SecondaryTab.Location);
        if (IsRecycleView)
        {
            Notify(Awaf.Core.Loc.T("回收站是虚拟位置，无法粘贴；请先还原项目或返回文件夹。"), NoticeKind.Info);
            return Task.CompletedTask;
        }
        if (IsArchiveView)
        {
            Notify(Awaf.Core.Loc.T("归档视图是只读虚拟位置，无法粘贴；请退出归档后在真实文件夹中操作。"), NoticeKind.Info);
            return Task.CompletedTask;
        }
        if (IsLibraryView)
        {
            Notify(Awaf.Core.Loc.T("聚合视图是只读虚拟列表，无法粘贴；请打开目标来源文件夹后再操作。"), NoticeKind.Info);
            return Task.CompletedTask;
        }
        return PasteIntoFolderAsync(CurrentFolder);
    }

    /// <summary>Pastes the system clipboard (falling back to the internal clipboard) into a real destination folder.</summary>
    public Task PasteIntoFolderAsync(string destinationFolder)
    {
        var clip = ResolveClipboardForPaste(out long clipSequence);
        if (clip is null) { Notify(Awaf.Core.Loc.T("剪贴板为空或没有可粘贴的文件，请先复制或剪切文件。"), NoticeKind.Info); return Task.CompletedTask; }
        if (string.IsNullOrWhiteSpace(destinationFolder) || IsVirtualLocation(destinationFolder) || !Directory.Exists(destinationFolder))
        {
            Notify(Awaf.Core.Loc.T("目标文件夹不存在或不可用，无法粘贴。"), NoticeKind.Info);
            return Task.CompletedTask;
        }
        string dest = destinationFolder;
        return EnqueueOperationAsync(
            clip.Cut ? Awaf.Core.Loc.T("正在移动") : Awaf.Core.Loc.T("正在复制"),
            clip.Label,
            clip.Cut ? Awaf.Core.Loc.T("移动") : Awaf.Core.Loc.T("复制"),
            (task, ct, progress) => RunPasteAsync(clip, clipSequence, dest, task, ct, progress),
            indeterminate: true);
    }

    async Task<OperationOutcome> RunPasteAsync(
        ClipboardState clip, long clipSequence, string dest, TaskState task, CancellationToken ct, IProgress<FileOperationProgress> progress)
    {
        FileOperationResult result;
        var session = new ConflictSession();
        var resolver = CreateConflictResolver(session);
        try
        {
            result = clip.Cut
                ? await AwaitOnUiAsync(_ops.MoveAsync(clip.Paths, dest, progress, ct, task.Gate, resolver))
                : await AwaitOnUiAsync(_ops.CopyAsync(clip.Paths, dest, progress, ct, task.Gate, resolver));
        }
        catch (OperationCanceledException)
        {
            Notify(Awaf.Core.Loc.T("操作已取消。"), NoticeKind.Info);
            return OperationOutcome.Cancel();
        }
        catch (Exception ex)
        {
            Notify(Awaf.Core.Loc.T("操作失败：") + ex.Message, NoticeKind.Error);
            return OperationOutcome.Failure(Awaf.Core.Loc.T("操作失败：") + ex.Message, [ex.Message]);
        }

        if (clip.Cut && result.Items.Count > 0)
            CompleteCutPasteClipboardClear(clip, clipSequence);
        InvalidateListingCacheForFolder(dest);
        if (clip.Cut) InvalidateListingCacheForItems(clip.Paths);
        string? select = result.Items.Count > 0 ? result.Items[0].Destination : null;
        await AfterDropRefreshAsync(select, dest, TabIndexForFolder(dest), copy: !clip.Cut, clip.Paths.ToArray()).ConfigureAwait(true);

        string verb = clip.Cut ? Awaf.Core.Loc.T("移动") : Awaf.Core.Loc.T("复制");
        string extra = result.Skipped > 0 ? Awaf.Core.Loc.T($"，已跳过 {result.Skipped} 项") : "";
        if (result.Items.Count > 0)
        {
            var items = result.Items.ToArray();
            bool overwritten = items.Any(i => i.Overwritten);
            string destinationDir = Path.GetDirectoryName(items[0].Destination) ?? "";
            string detail = items.Length == 1 ? items[0].Destination : Awaf.Core.Loc.T($"{items.Length} 项 → {destinationDir}");
            if (!overwritten)
            {
                UndoEntry undo = clip.Cut
                    ? new UndoEntry(verb + " " + items.Length + Awaf.Core.Loc.T(" 项"), () => UndoMoveItemsAsync(items))
                    {
                        Kind = OperationKind.Move,
                        Detail = detail,
                        Redo = () => RedoMoveItemsAsync(items),
                    }
                    : new UndoEntry(verb + " " + items.Length + Awaf.Core.Loc.T(" 项"), () => UndoDeleteCreatedAsync(items.Select(i => i.Destination).ToArray()))
                    {
                        Kind = OperationKind.Copy,
                        Detail = detail,
                        Redo = () => RedoCopyItemsAsync(items),
                    };
                PushUndo(undo);
            }
            if (result.Errors.Count > 0)
                Notify(Awaf.Core.Loc.T($"已{verb} {items.Length} 项{extra}，{result.Errors.Count} 项未完成：{result.Errors[0]}"), NoticeKind.Warning, overwritten ? null : Awaf.Core.Loc.T("撤销"), overwritten ? null : () => _ = UndoAsync());
            else if (overwritten)
                Notify(Awaf.Core.Loc.T($"已{verb} {items.Length} 项{extra}（含覆盖，覆盖项无法撤销）"), NoticeKind.Success);
            else
                Notify(Awaf.Core.Loc.T($"已{verb} {items.Length} 项{extra}"), NoticeKind.Success, Awaf.Core.Loc.T("撤销"), () => _ = UndoAsync());
        }
        else if (result.Skipped > 0)
        {
            Notify(Awaf.Core.Loc.T($"已跳过 {result.Skipped} 项同名项目"), NoticeKind.Info);
        }
        else if (result.Errors.Count > 0)
        {
            Notify(Awaf.Core.Loc.T("操作未完成：") + result.Errors[0], NoticeKind.Error);
        }

        if (result.Errors.Count > 0)
        {
            string summary = result.Items.Count > 0
                ? Awaf.Core.Loc.T($"已{verb} {result.Items.Count} 项{extra}，{result.Errors.Count} 项未完成")
                : Awaf.Core.Loc.T("操作未完成：") + result.Errors[0];
            return OperationOutcome.Failure(summary, result.Errors, result.Items.Count, clip.Paths.Count);
        }
        if (result.Items.Count > 0)
            return OperationOutcome.Success(Awaf.Core.Loc.T($"已{verb} {result.Items.Count} 项{extra}"), result.Items.Count, clip.Paths.Count);
        if (result.Skipped > 0)
            return OperationOutcome.Success(Awaf.Core.Loc.T($"已跳过 {result.Skipped} 项"), 0, clip.Paths.Count);
        return OperationOutcome.Success(clip.Cut ? Awaf.Core.Loc.T("没有可移动的项目") : Awaf.Core.Loc.T("没有可复制的项目"), 0, clip.Paths.Count);
    }

    public void DeleteSelection(bool permanent)
    {
        if (IsSecondaryActive) { DeleteSecondarySelection(permanent); return; }
        if (IsRecycleView)
        {
            DeleteSelectedRecyclePermanently();
            return;
        }
        if (IsArchiveView)
        {
            Notify(Awaf.Core.Loc.T("归档视图是只读虚拟位置，无法删除归档内的条目；请退出归档后再操作。"), NoticeKind.Info);
            return;
        }
        var targets = SelectedEntries();
        if (targets.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("请先选择要删除的项目。"), NoticeKind.Info);
            return;
        }
        if (permanent)
        {
            OpenConfirm(Awaf.Core.Loc.T("永久删除"), Awaf.Core.Loc.T($"将永久删除 {targets.Count} 个项目，此操作无法撤销，也不会经过回收站。"), Awaf.Core.Loc.T("永久删除"), true,
                async () => { CloseDialog(); await PerformDeleteAsync(targets, true).ConfigureAwait(true); });
        }
        else
        {
            _ = PerformDeleteAsync(targets, false);
        }
    }

    Task PerformDeleteAsync(IReadOnlyList<FileEntry> targets, bool permanent)
    {
        string[] paths = targets.Select(t => t.Path).ToArray();
        string label = permanent ? Awaf.Core.Loc.T("正在永久删除") : Awaf.Core.Loc.T("正在移到回收站");
        string kind = permanent ? Awaf.Core.Loc.T("永久删除") : Awaf.Core.Loc.T("移到回收站");
        return EnqueueOperationAsync(
            label,
            Awaf.Core.Loc.T($"{paths.Length} 个项目"),
            kind,
            (task, ct, progress) => RunDeleteAsync(paths, permanent, task, ct, progress),
            indeterminate: true);
    }

    async Task<OperationOutcome> RunDeleteAsync(
        string[] paths, bool permanent, TaskState task, CancellationToken ct, IProgress<FileOperationProgress> progress)
    {
        DateTime startedUtc = DateTime.UtcNow;
        FileOperationResult result;
        try
        {
            result = permanent
                ? await AwaitOnUiAsync(_ops.DeletePermanentAsync(paths, progress, ct, task.Gate))
                : await AwaitOnUiAsync(_ops.DeleteToRecycleBinAsync(paths, progress, ct, task.Gate));
        }
        catch (OperationCanceledException)
        {
            InvalidateListingCacheForItems(paths);
            if (!IsHome) await RefreshSelectingAsync(null);
            Notify(Awaf.Core.Loc.T("删除已取消。"), NoticeKind.Info);
            return OperationOutcome.Cancel();
        }
        catch (Exception ex)
        {
            Notify(Awaf.Core.Loc.T("删除失败：") + ex.Message, NoticeKind.Error);
            return OperationOutcome.Failure(Awaf.Core.Loc.T("删除失败：") + ex.Message, [ex.Message]);
        }
        InvalidateListingCacheForItems(paths);
        if (!IsHome) await RefreshSelectingAsync(null);
        if (result.Errors.Count > 0)
        {
            Notify(Awaf.Core.Loc.T($"已处理 {result.Items.Count} 项，{result.Errors.Count} 项失败：{result.Errors[0]}"), NoticeKind.Warning);
            return OperationOutcome.Failure(Awaf.Core.Loc.T($"已处理 {result.Items.Count} 项，{result.Errors.Count} 项失败"), result.Errors, result.Items.Count, paths.Length);
        }
        if (result.Items.Count > 0)
        {
            string message = permanent ? Awaf.Core.Loc.T($"已永久删除 {result.Items.Count} 项") : Awaf.Core.Loc.T($"已把 {result.Items.Count} 项移到回收站");
            if (permanent)
            {
                ClearRedoHistory();
                Notify(message, NoticeKind.Success);
            }
            else
            {
                string[] deletedPaths = result.Items.Select(i => i.Source).ToArray();
                string label = deletedPaths.Length == 1 ? Awaf.Core.Loc.T("移到回收站") : Awaf.Core.Loc.T($"移到回收站 {deletedPaths.Length} 项");
                PushUndo(new UndoEntry(label, () => UndoRecycleAsync(deletedPaths, startedUtc))
                {
                    Kind = OperationKind.RecycleDelete,
                    Detail = deletedPaths.Length == 1 ? deletedPaths[0] : Awaf.Core.Loc.T($"{deletedPaths.Length} 项 · {deletedPaths[0]}"),
                    Redo = () => RedoRecycleAsync(deletedPaths),
                });
                Notify(message, NoticeKind.Success, Awaf.Core.Loc.T("撤销"), () => _ = UndoAsync());
            }
            return OperationOutcome.Success(message, result.Items.Count, paths.Length);
        }
        return OperationOutcome.Success(Awaf.Core.Loc.T("没有删除任何项目"), 0, paths.Length);
    }

    Task<bool> RefreshPrimarySelectingAsync(string? selectPath) =>
        IsHome ? Task.FromResult(true) : NavigateAsync(ActiveTabModel.Location, addToHistory: false, forceReload: true, selectPath: selectPath, notifyOnError: false);

    public async Task<bool> RefreshSelectingAsync(string? selectPath)
    {
        InvalidateFolderSizes();
        bool ok = await RefreshPrimarySelectingAsync(selectPath).ConfigureAwait(true);
        if (DualPaneEnabled.Peek() && _secondaryTab is not null)
            await RefreshSecondaryIfLoadedAsync().ConfigureAwait(true);
        return ok;
    }

    // Undo/redo stack management and helpers live in AwafStore.History.cs.

    // ---- Properties ------------------------------------------------------------------------------------

    public void ShowProperties(FileEntry entry)
    {
        if (Locations.TryParseRecycleItemLocation(entry.Path, out _) && RecycleEntryForPath(entry.Path) is { } recycle)
        {
            Dialog.Value = new DialogState(DialogKind.Properties, Awaf.Core.Loc.T("属性"), PropertyPath: entry.Path, IsFolder: recycle.IsDirectory,
                PropertyName: recycle.Name, PropertyEntry: entry, PropertyRecycleEntry: recycle);
            HashState.Value = null;
            return;
        }
        if (Locations.TryParseArchiveLocation(entry.Path, out string archivePath, out string inner) && inner.Length > 0)
        {
            Dialog.Value = new DialogState(DialogKind.Properties, Awaf.Core.Loc.T("属性"), PropertyPath: entry.Path, IsFolder: entry.IsDirectory,
                PropertyName: entry.Name, PropertyEntry: entry, PropertyArchivePath: archivePath);
            HashState.Value = null;
            return;
        }
        Dialog.Value = new DialogState(DialogKind.Properties, Awaf.Core.Loc.T("属性"), PropertyPath: entry.Path, IsFolder: entry.IsDirectory, PropertyName: entry.Name);
        if (entry.IsDirectory)
        {
            HashState.Value = null;
            return;
        }
        HashState.Value = new HashState(null, true);
        _ = ComputeHashAsync(entry.Path);
    }

    public void ShowSelectedProperties()
    {
        var selected = ActivePaneSelectedEntries();
        if (selected.Count != 1)
        {
            Notify(Awaf.Core.Loc.T("请选择一个项目以查看属性。"), NoticeKind.Info);
            return;
        }
        ShowProperties(selected[0]);
    }

    async Task ComputeHashAsync(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) { HashState.Value = new HashState(null, false, Awaf.Core.Loc.T("文件不存在。")); return; }
            if (info.Length > 256L * 1024 * 1024)
            {
                HashState.Value = new HashState(null, false, Awaf.Core.Loc.T("文件大于 256 MB，未计算 SHA-256。"));
                return;
            }
            string hash = await RunOnUiAsync(() =>
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return Convert.ToHexString(SHA256.HashData(stream));
            });
            if (Dialog.Peek()?.PropertyPath == path && Dialog.Peek()?.Kind == DialogKind.Properties)
                HashState.Value = new HashState(hash, false);
        }
        catch (Exception ex)
        {
            if (Dialog.Peek()?.PropertyPath == path)
                HashState.Value = new HashState(null, false, Awaf.Core.Loc.T("无法计算哈希：") + ex.Message);
        }
    }

    // ---- Context menu ----------------------------------------------------------------------------------

    public void OpenRowContextMenu(FileEntry entry, double x, double y)
    {
        if (DualPaneEnabled.Peek() && ActivePane.Peek() != PaneSide.Primary) ActivatePane(PaneSide.Primary);
        if (!_selected.Contains(entry.Path))
        {
            int index = IndexOfRow(CurrentRows, entry.Path);
            SelectSingle(entry.Path, index);
        }
        var targets = SelectedEntries();
        if (targets.Count == 0) targets = [entry];
        if (TabMenu.Peek() is not null) TabMenu.Value = null;
        ContextMenu.Value = new ContextMenuState(x, y, entry, targets, false);
        ShowContextMenuPopup();
    }

    public void OpenBackgroundContextMenu(double x, double y)
    {
        if (DualPaneEnabled.Peek() && ActivePane.Peek() != PaneSide.Primary) ActivatePane(PaneSide.Primary);
        if (TabMenu.Peek() is not null) TabMenu.Value = null;
        ContextMenu.Value = new ContextMenuState(x, y, null, [], true);
        ShowContextMenuPopup();
    }

    public void CloseContextMenu()
    {
        if (ContextMenu.Peek() is null)
        {
            if (TabMenu.Peek() is null) HideContextMenuPopup();
            return;
        }
        ContextMenu.Value = null;
        if (TabMenu.Peek() is null) HideContextMenuPopup();
        SchedulePostUseMemoryTrim();
    }

}
