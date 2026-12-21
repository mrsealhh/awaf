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
        await Task.Delay(delayMs).ConfigureAwait(true);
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
        if (Watching.Peek()) ScheduleWatchRefresh();
    }

    public async Task SubmitDialogAsync(string value)
    {
        var dialog = Dialog.Peek();
        if (dialog?.OnConfirm is null) return;
        try
        {
            await dialog.OnConfirm(value).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Notify("操作失败：" + ex.Message, NoticeKind.Error);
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
        Dialog.Value = new DialogState(DialogKind.Shortcuts, "键盘快捷键", "所有常用操作都可以脱离鼠标完成。");
    }

    public void OpenAboutDialog()
    {
        Dialog.Value = new DialogState(DialogKind.About, "关于 Awaf", "Awa File Explorer · Orbit through your files.");
    }

    public void OpenSettings()
    {
        CommandOpen.Value = false;
        SettingsOpen.Value = true;
        Persist();
    }

    public void CloseSettings() => SettingsOpen.Value = false;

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
        string parent = CurrentFolder;
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
        {
            Notify("请先打开一个文件夹，再新建文件夹。", NoticeKind.Info);
            return;
        }
        string initial = UniqueName(parent, "新建文件夹", "");
        OpenPrompt("新建文件夹", "输入文件夹名称", initial, "创建", async value =>
        {
            string name = (value ?? "").Trim();
            if (!FileNameValidator.TryValidateFolderName(name, out string error)) { Notify(error, NoticeKind.Error); return; }
            var result = await _ops.CreateFolderAsync(parent, name).ConfigureAwait(true);
            if (!result.Succeeded) { Notify(result.Errors[0], NoticeKind.Error); return; }
            string created = result.Items[0].Destination;
            CloseDialog();
            await RefreshSelectingAsync(created).ConfigureAwait(true);
            PushUndo(new UndoEntry("新建文件夹", () => UndoDeleteCreatedAsync([created])));
            Notify("已创建文件夹", NoticeKind.Success, "撤销", () => _ = UndoAsync());
        }, "例如：项目资料");
    }

    public void PromptNewFile()
    {
        string parent = CurrentFolder;
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
        {
            Notify("请先打开一个文件夹，再新建文件。", NoticeKind.Info);
            return;
        }
        string initial = UniqueName(parent, "新建文本文档", ".txt");
        OpenPrompt("新建文件", "输入文件名（含扩展名）", initial, "创建", async value =>
        {
            string name = (value ?? "").Trim();
            if (!FileNameValidator.TryValidate(name, out string error)) { Notify(error, NoticeKind.Error); return; }
            var result = await _ops.CreateFileAsync(parent, name).ConfigureAwait(true);
            if (!result.Succeeded) { Notify(result.Errors[0], NoticeKind.Error); return; }
            string created = result.Items[0].Destination;
            CloseDialog();
            await RefreshSelectingAsync(created).ConfigureAwait(true);
            PushUndo(new UndoEntry("新建文件", () => UndoDeleteCreatedAsync([created])));
            Notify("已创建文件", NoticeKind.Success, "撤销", () => _ = UndoAsync());
        }, "例如：笔记.md");
    }

    public void PromptRename()
    {
        var selected = SelectedEntries();
        if (selected.Count == 0)
        {
            Notify("请选择要重命名的项目。", NoticeKind.Info);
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
            Notify("无法重命名驱动器。", NoticeKind.Warning);
            return;
        }
        string oldName = entry.Name;
        string oldPath = entry.Path;
        string parent = Path.GetDirectoryName(oldPath) ?? "";
        OpenPrompt("重命名", "输入新的名称", oldName, "重命名", async value =>
        {
            string newName = (value ?? "").Trim();
            if (string.Equals(newName, oldName, StringComparison.Ordinal)) { CloseDialog(); return; }
            if (!FileNameValidator.TryValidate(newName, out string error)) { Notify(error, NoticeKind.Error); return; }
            var result = await _ops.RenameAsync(oldPath, newName).ConfigureAwait(true);
            if (!result.Succeeded) { Notify(result.Errors[0], NoticeKind.Error); return; }
            string newPath = result.Items.Count > 0 ? result.Items[0].Destination : Path.Combine(parent, newName);
            CloseDialog();
            await RefreshSelectingAsync(newPath).ConfigureAwait(true);
            PushUndo(new UndoEntry("重命名 " + oldName, () => UndoRenameAsync(newPath, oldName)));
            Notify("已重命名", NoticeKind.Success, "撤销", () => _ = UndoAsync());
        }, "输入新名称");
    }

    void PromptBatchRename(IReadOnlyList<FileEntry> selected)
    {
        string[] paths = selected.Select(e => e.Path).ToArray();
        int count = paths.Length;
        OpenPrompt("批量重命名", $"将重命名 {count} 个项目。可用变量：{{name}} 原名、{{n}} / {{nn}} 序号、{{ext}} 扩展名；未写 {{ext}} 时自动保留原扩展名。", "{name}_{n}", "重命名", async value =>
        {
            string template = (value ?? "").Trim();
            var result = await _ops.RenameBatchAsync(paths, template).ConfigureAwait(true);
            if (!result.Succeeded)
            {
                Notify(result.Errors.Count > 0 ? result.Errors[0] : "批量重命名失败。", NoticeKind.Error);
                return;
            }
            var items = result.Items.ToArray();
            CloseDialog();
            string? first = items.Length > 0 ? items[0].Destination : null;
            await RefreshSelectingAsync(first).ConfigureAwait(true);
            PushUndo(new UndoEntry($"批量重命名 {items.Length} 项", () => UndoBatchRenameAsync(items)));
            Notify($"已重命名 {items.Length} 项", NoticeKind.Success, "撤销", () => _ = UndoAsync());
        }, "例如：Project_{n} 或 {name}_{nn}");
    }

    async Task UndoBatchRenameAsync(IReadOnlyList<FileOperationItem> items)
    {
        var errors = new List<string>();
        string? firstRestored = null;
        foreach (var item in items)
        {
            if (!PathUtil.Exists(item.Destination)) { errors.Add($"找不到“{Path.GetFileName(item.Destination)}”。"); continue; }
            string oldName = Path.GetFileName(item.Source);
            var result = await _ops.RenameAsync(item.Destination, oldName).ConfigureAwait(true);
            if (result.Succeeded) firstRestored ??= item.Source;
            else errors.Add(result.Errors.Count > 0 ? result.Errors[0] : "还原名称失败。");
        }
        if (firstRestored is not null && !IsHome) await RefreshSelectingAsync(firstRestored).ConfigureAwait(true);
        if (errors.Count > 0) throw new InvalidOperationException(errors[0]);
    }

    public void CopySelection(bool cut)
    {
        var selected = SelectedEntries();
        if (selected.Count == 0)
        {
            Notify("请先选择要" + (cut ? "剪切" : "复制") + "的项目。", NoticeKind.Info);
            return;
        }
        _clipboard = new ClipboardState(selected.Select(e => e.Path).ToArray(), cut);
        ClipboardVersion.Value++;
        Notify(cut ? $"已剪切 {selected.Count} 项，按 Ctrl+V 粘贴到目标文件夹" : $"已复制 {selected.Count} 项，按 Ctrl+V 粘贴到目标文件夹", NoticeKind.Info);
    }

    public void ClearClipboard()
    {
        if (_clipboard is null) return;
        _clipboard = null;
        ClipboardVersion.Value++;
    }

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

    public async Task PasteAsync()
    {
        var clip = _clipboard;
        if (clip is null) { Notify("剪贴板为空，请先复制或剪切文件。", NoticeKind.Info); return; }
        string dest = CurrentFolder;
        if (string.IsNullOrEmpty(dest) || !Directory.Exists(dest))
        {
            Notify("请先打开目标文件夹，再粘贴。", NoticeKind.Info);
            return;
        }
        var task = AddTask(clip.Cut ? "正在移动" : "正在复制", clip.Label, indeterminate: true);
        var progress = new Progress<FileOperationProgress>(p => UpdateTask(task, p));
        FileOperationResult result;
        try
        {
            result = clip.Cut
                ? await _ops.MoveAsync(clip.Paths, dest, progress, task.Cts.Token).ConfigureAwait(true)
                : await _ops.CopyAsync(clip.Paths, dest, progress, task.Cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            RemoveTask(task);
            Notify("操作已取消。", NoticeKind.Info);
            return;
        }
        catch (Exception ex)
        {
            RemoveTask(task);
            Notify("操作失败：" + ex.Message, NoticeKind.Error);
            return;
        }
        RemoveTask(task);

        if (clip.Cut && result.Items.Count > 0)
        {
            _clipboard = null;
            ClipboardVersion.Value++;
        }
        string? select = result.Items.Count > 0 ? result.Items[0].Destination : null;
        if (!IsHome) await RefreshSelectingAsync(select).ConfigureAwait(true);

        if (result.Items.Count > 0)
        {
            string verb = clip.Cut ? "移动" : "复制";
            var items = result.Items.ToArray();
            UndoEntry undo = clip.Cut
                ? new UndoEntry(verb + " " + items.Length + " 项", () => UndoMoveItemsAsync(items))
                : new UndoEntry(verb + " " + items.Length + " 项", () => UndoDeleteCreatedAsync(items.Select(i => i.Destination).ToArray()));
            PushUndo(undo);
            if (result.Errors.Count > 0)
                Notify($"已{verb} {items.Length} 项，{result.Errors.Count} 项未完成：{result.Errors[0]}", NoticeKind.Warning, "撤销", () => _ = UndoAsync());
            else
                Notify($"已{verb} {items.Length} 项", NoticeKind.Success, "撤销", () => _ = UndoAsync());
        }
        else if (result.Errors.Count > 0)
        {
            Notify("操作未完成：" + result.Errors[0], NoticeKind.Error);
        }
    }

    public void DeleteSelection(bool permanent)
    {
        var targets = SelectedEntries();
        if (targets.Count == 0)
        {
            Notify("请先选择要删除的项目。", NoticeKind.Info);
            return;
        }
        if (permanent)
        {
            OpenConfirm("永久删除", $"将永久删除 {targets.Count} 个项目，此操作无法撤销，也不会经过回收站。", "永久删除", true,
                async () => { CloseDialog(); await PerformDeleteAsync(targets, true).ConfigureAwait(true); });
        }
        else
        {
            _ = PerformDeleteAsync(targets, false);
        }
    }

    async Task PerformDeleteAsync(IReadOnlyList<FileEntry> targets, bool permanent)
    {
        var task = AddTask(permanent ? "正在永久删除" : "正在移到回收站", $"{targets.Count} 个项目", indeterminate: true);
        var progress = new Progress<FileOperationProgress>(p => UpdateTask(task, p));
        FileOperationResult result;
        try
        {
            result = permanent
                ? await _ops.DeletePermanentAsync(targets.Select(t => t.Path).ToArray(), progress, task.Cts.Token).ConfigureAwait(true)
                : await _ops.DeleteToRecycleBinAsync(targets.Select(t => t.Path).ToArray(), progress, task.Cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            RemoveTask(task);
            Notify("删除已取消。", NoticeKind.Info);
            return;
        }
        catch (Exception ex)
        {
            RemoveTask(task);
            Notify("删除失败：" + ex.Message, NoticeKind.Error);
            return;
        }
        RemoveTask(task);
        if (!IsHome) await RefreshSelectingAsync(null).ConfigureAwait(true);
        if (result.Errors.Count > 0)
            Notify($"已处理 {result.Items.Count} 项，{result.Errors.Count} 项失败：{result.Errors[0]}", NoticeKind.Warning);
        else if (result.Items.Count > 0)
            Notify(permanent ? $"已永久删除 {result.Items.Count} 项" : $"已把 {result.Items.Count} 项移到回收站", NoticeKind.Success);
    }

    public Task<bool> RefreshSelectingAsync(string? selectPath) =>
        IsHome ? Task.FromResult(true) : NavigateAsync(ActiveTabModel.Location, addToHistory: false, forceReload: true, selectPath: selectPath, notifyOnError: false);

    // ---- Undo ------------------------------------------------------------------------------------------

    void PushUndo(UndoEntry entry)
    {
        _undoStack.Add(entry);
        if (_undoStack.Count > 24) _undoStack.RemoveAt(0);
        UndoVersion.Value++;
    }

    public async Task UndoAsync()
    {
        if (_undoStack.Count == 0)
        {
            Notify("没有可撤销的操作。", NoticeKind.Info);
            return;
        }
        var entry = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        UndoVersion.Value++;
        try
        {
            await entry.Undo().ConfigureAwait(true);
            Notify("已撤销：" + entry.Label, NoticeKind.Success);
        }
        catch (Exception ex)
        {
            Notify("无法撤销：" + ex.Message, NoticeKind.Error);
        }
    }

    async Task UndoDeleteCreatedAsync(IReadOnlyList<string> paths)
    {
        string[] existing = paths.Where(PathUtil.Exists).ToArray();
        if (existing.Length == 0) throw new InvalidOperationException("要撤销的项目已经不存在。");
        var result = await _ops.DeletePermanentAsync(existing).ConfigureAwait(true);
        if (!IsHome) await RefreshSelectingAsync(null).ConfigureAwait(true);
        if (!result.Succeeded) throw new InvalidOperationException(result.Errors[0]);
    }

    async Task UndoRenameAsync(string currentPath, string oldName)
    {
        if (!PathUtil.Exists(currentPath)) throw new InvalidOperationException("要撤销的项目已经不存在。");
        var result = await _ops.RenameAsync(currentPath, oldName).ConfigureAwait(true);
        if (!result.Succeeded) throw new InvalidOperationException(result.Errors[0]);
        string restored = result.Items.Count > 0 ? result.Items[0].Destination : currentPath;
        if (!IsHome) await RefreshSelectingAsync(restored).ConfigureAwait(true);
    }

    async Task UndoMoveItemsAsync(IReadOnlyList<FileOperationItem> items)
    {
        var errors = new List<string>();
        string? lastRestored = null;
        foreach (var item in items)
        {
            if (!PathUtil.Exists(item.Destination)) { errors.Add($"找不到“{Path.GetFileName(item.Destination)}”。"); continue; }
            string? originalDir = Path.GetDirectoryName(item.Source);
            if (string.IsNullOrEmpty(originalDir)) { errors.Add("找不到原始位置。"); continue; }
            try { Directory.CreateDirectory(originalDir); } catch { }
            var result = await _ops.MoveAsync([item.Destination], originalDir).ConfigureAwait(true);
            if (result.Succeeded && result.Items.Count > 0) lastRestored = result.Items[0].Destination;
            else errors.Add(result.Errors.Count > 0 ? result.Errors[0] : "还原位置失败。");
        }
        if (lastRestored is not null && !IsHome) await RefreshSelectingAsync(lastRestored).ConfigureAwait(true);
        if (errors.Count > 0) throw new InvalidOperationException(errors[0]);
    }

    // ---- Properties ------------------------------------------------------------------------------------

    public void ShowProperties(FileEntry entry)
    {
        Dialog.Value = new DialogState(DialogKind.Properties, "属性", PropertyPath: entry.Path, IsFolder: entry.IsDirectory, PropertyName: entry.Name);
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
        var selected = SelectedEntries();
        if (selected.Count != 1)
        {
            Notify("请选择一个项目以查看属性。", NoticeKind.Info);
            return;
        }
        ShowProperties(selected[0]);
    }

    async Task ComputeHashAsync(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) { HashState.Value = new HashState(null, false, "文件不存在。"); return; }
            if (info.Length > 256L * 1024 * 1024)
            {
                HashState.Value = new HashState(null, false, "文件大于 256 MB，未计算 SHA-256。");
                return;
            }
            string hash = await Task.Run(() =>
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return Convert.ToHexString(SHA256.HashData(stream));
            }).ConfigureAwait(true);
            if (Dialog.Peek()?.PropertyPath == path && Dialog.Peek()?.Kind == DialogKind.Properties)
                HashState.Value = new HashState(hash, false);
        }
        catch (Exception ex)
        {
            if (Dialog.Peek()?.PropertyPath == path)
                HashState.Value = new HashState(null, false, "无法计算哈希：" + ex.Message);
        }
    }

    // ---- Context menu ----------------------------------------------------------------------------------

    public void OpenRowContextMenu(FileEntry entry, double x, double y)
    {
        if (!_selected.Contains(entry.Path))
        {
            int index = IndexOfRow(CurrentRows, entry.Path);
            SelectSingle(entry.Path, index);
        }
        var targets = SelectedEntries();
        if (targets.Count == 0) targets = [entry];
        ContextMenu.Value = new ContextMenuState(x, y, entry, targets, false);
    }

    public void OpenBackgroundContextMenu(double x, double y)
    {
        ContextMenu.Value = new ContextMenuState(x, y, null, [], true);
    }

    public void CloseContextMenu()
    {
        if (ContextMenu.Peek() is not null) ContextMenu.Value = null;
    }

    // ---- Task helpers ----------------------------------------------------------------------------------

    TaskState AddTask(string label, string detail, bool indeterminate)
    {
        var task = new TaskState { Id = ++_taskSeq, Label = label, Detail = detail, Indeterminate = indeterminate, Cts = new CancellationTokenSource() };
        _tasks.Add(task);
        TasksVersion.Value++;
        return task;
    }

    void UpdateTask(TaskState task, FileOperationProgress progress)
    {
        if (!_tasks.Contains(task)) return;
        task.Detail = string.IsNullOrEmpty(progress.CurrentName) ? $"{progress.Completed}/{progress.Total}" : progress.CurrentName;
        task.Indeterminate = false;
        task.Fraction = progress.BytesTotal > 0
            ? Math.Clamp((double)progress.BytesDone / progress.BytesTotal, 0, 1)
            : progress.Total > 0 ? Math.Clamp((double)progress.Completed / progress.Total, 0, 1) : 0;
        TasksVersion.Value++;
    }

    void RemoveTask(TaskState task)
    {
        _tasks.Remove(task);
        task.Cts.Dispose();
        TasksVersion.Value++;
    }

    public void CancelTask(int taskId)
    {
        foreach (var task in _tasks)
        {
            if (task.Id != taskId) continue;
            task.Cancelling = true;
            try { task.Cts.Cancel(); } catch { }
            TasksVersion.Value++;
            return;
        }
    }
}
