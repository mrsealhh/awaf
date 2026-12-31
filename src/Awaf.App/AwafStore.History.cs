using Awaf.Core;

namespace Awaf.App;

public sealed partial class AwafStore
{
    public const int UndoStackLimit = 24;
    public const int RedoStackLimit = 24;
    public const int HistoryEntryLimit = 60;

    readonly List<UndoEntry> _redoStack = [];
    bool _historyBusy;
    int _historySeq;

    // ---- History state ---------------------------------------------------------------------------------

    public bool CanUndo => _undoStack.Count > 0;
    public string? UndoLabel => _undoStack.Count > 0 ? _undoStack[^1].Label : null;
    public bool CanRedo => _redoStack.Count > 0;
    public string? RedoLabel => _redoStack.Count > 0 ? _redoStack[^1].Label : null;

    /// <summary>True while an undo or redo operation is running; concurrent requests are ignored.</summary>
    public bool IsHistoryBusy => _historyBusy;

    /// <summary>
    /// Unified, bounded timeline of live undo/redo operations, newest first. Each row exposes its
    /// current state (applied and undoable vs. undone and redoable).
    /// </summary>
    public IReadOnlyList<OperationHistoryEntry> HistoryEntries
    {
        get
        {
            var list = new List<OperationHistoryEntry>(_undoStack.Count + _redoStack.Count);
            foreach (var entry in _undoStack) list.Add(ToHistoryEntry(entry));
            foreach (var entry in _redoStack) list.Add(ToHistoryEntry(entry));
            list.Sort((a, b) =>
            {
                int byTime = b.Timestamp.CompareTo(a.Timestamp);
                return byTime != 0 ? byTime : b.Id.CompareTo(a.Id);
            });
            if (list.Count > HistoryEntryLimit) list.RemoveRange(HistoryEntryLimit, list.Count - HistoryEntryLimit);
            return list.ToArray();
        }
    }

    static OperationHistoryEntry ToHistoryEntry(UndoEntry entry) =>
        new(entry.Id, entry.Label, entry.Detail, entry.Kind, entry.Timestamp, entry.State, entry.Redo is not null);

    void BumpHistory()
    {
        UndoVersion.Value++;
        RedoVersion.Value++;
        HistoryVersion.Value++;
    }

    // ---- Overlay ---------------------------------------------------------------------------------------

    public void OpenHistory()
    {
        if (_disposed) return;
        if (AgentActivityOpen.Peek()) CloseAgentActivity();
        CloseContextMenu();
        CloseTabMenu();
        CommandOpen.Value = false;
        QuickLookOpen.Value = false;
        TaskCenterOpen.Value = false;
        HistoryOpen.Value = true;
        HistoryVersion.Value++;
    }

    public void CloseHistory()
    {
        if (!HistoryOpen.Peek()) return;
        HistoryOpen.Value = false;
        FocusListSoon();
        SchedulePostUseMemoryTrim();
    }

    public void ToggleHistory()
    {
        if (HistoryOpen.Peek()) CloseHistory();
        else OpenHistory();
    }

    // ---- Undo / redo stacks ----------------------------------------------------------------------------

    internal void PushUndo(UndoEntry entry)
    {
        if (_historyBusy || _disposed) return;
        if (entry.Id == 0) entry.Id = ++_historySeq;
        entry.State = HistoryEntryState.Undoable;
        _undoStack.Add(entry);
        while (_undoStack.Count > UndoStackLimit)
        {
            var evicted = _undoStack[0];
            _undoStack.RemoveAt(0);
            evicted.State = HistoryEntryState.Applied;
        }
        ClearRedoCore();
        BumpHistory();
    }

    /// <summary>Drops the redo stack after a non-undoable mutation (permanent delete, extract here, ...).</summary>
    internal void ClearRedoHistory()
    {
        if (_historyBusy || _redoStack.Count == 0) return;
        ClearRedoCore();
        BumpHistory();
    }

    void ClearRedoCore()
    {
        if (_redoStack.Count == 0) return;
        foreach (var entry in _redoStack) entry.State = HistoryEntryState.Undone;
        _redoStack.Clear();
    }

    public async Task UndoAsync()
    {
        if (_disposed || _historyBusy) return;
        if (_undoStack.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("没有可撤销的操作。"), NoticeKind.Info);
            return;
        }

        _historyBusy = true;
        var entry = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        entry.State = HistoryEntryState.Undone;
        BumpHistory();
        try
        {
            await AwaitOnUiAsync(entry.Undo());
            if (entry.Redo is not null)
            {
                entry.State = HistoryEntryState.Redoable;
                _redoStack.Add(entry);
                while (_redoStack.Count > RedoStackLimit)
                {
                    var evicted = _redoStack[0];
                    _redoStack.RemoveAt(0);
                    evicted.State = HistoryEntryState.Undone;
                }
                BumpHistory();
                Notify(Awaf.Core.Loc.T("已撤销：") + entry.Label, NoticeKind.Success, Awaf.Core.Loc.T("重做"), () => _ = RedoAsync());
            }
            else
            {
                // Without a redo delegate the operation can only be undone once and is dropped.
                entry.State = HistoryEntryState.Undone;
                BumpHistory();
                Notify(Awaf.Core.Loc.T("已撤销：") + entry.Label, NoticeKind.Success);
            }
        }
        catch (Exception ex)
        {
            entry.State = HistoryEntryState.Undoable;
            _undoStack.Add(entry);
            BumpHistory();
            Notify(Awaf.Core.Loc.T("无法撤销：") + ex.Message, NoticeKind.Error);
        }
        finally
        {
            _historyBusy = false;
        }
    }

    public async Task<bool> RedoAsync()
    {
        if (_disposed || _historyBusy) return false;
        if (_redoStack.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("没有可重做的操作。"), NoticeKind.Info);
            return false;
        }

        _historyBusy = true;
        var entry = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        BumpHistory();
        try
        {
            if (entry.Redo is null) throw new InvalidOperationException(Awaf.Core.Loc.T("该操作不支持重做。"));
            await AwaitOnUiAsync(entry.Redo());
            entry.State = HistoryEntryState.Undoable;
            _undoStack.Add(entry);
            while (_undoStack.Count > UndoStackLimit)
            {
                var evicted = _undoStack[0];
                _undoStack.RemoveAt(0);
                evicted.State = HistoryEntryState.Applied;
            }
            BumpHistory();
            Notify(Awaf.Core.Loc.T("已重做：") + entry.Label, NoticeKind.Success, Awaf.Core.Loc.T("撤销"), () => _ = UndoAsync());
            return true;
        }
        catch (Exception ex)
        {
            entry.State = HistoryEntryState.Redoable;
            _redoStack.Add(entry);
            BumpHistory();
            Notify(Awaf.Core.Loc.T("无法重做：") + ex.Message, NoticeKind.Error);
            return false;
        }
        finally
        {
            _historyBusy = false;
        }
    }

    // ---- Undo helpers ----------------------------------------------------------------------------------

    async Task UndoDeleteCreatedAsync(IReadOnlyList<string> paths)
    {
        string[] existing = paths.Where(PathUtil.Exists).ToArray();
        if (existing.Length == 0) throw new InvalidOperationException(Awaf.Core.Loc.T("要撤销的项目已经不存在。"));
        var result = await AwaitOnUiAsync(_ops.DeletePermanentAsync(existing));
        InvalidateListingCacheForItems(existing);
        if (!IsHome) await RefreshSelectingAsync(null);
        if (!result.Succeeded) throw new InvalidOperationException(result.Errors[0]);
    }

    async Task RenameItemAsync(string currentPath, string newName, string expectedPath, string missingMessage)
    {
        if (!PathUtil.Exists(currentPath)) throw new InvalidOperationException(missingMessage);
        bool samePath = string.Equals(currentPath, expectedPath, StringComparison.OrdinalIgnoreCase);
        if (!samePath && PathUtil.Exists(expectedPath))
            throw new InvalidOperationException(Awaf.Core.Loc.T($"已存在名为“{newName}”的项目。"));
        var result = await AwaitOnUiAsync(_ops.RenameAsync(currentPath, newName));
        if (!result.Succeeded)
            throw new InvalidOperationException(result.Errors.Count > 0 ? result.Errors[0] : Awaf.Core.Loc.T("重命名失败。"));
        string restored = result.Items.Count > 0 ? result.Items[0].Destination : expectedPath;
        InvalidateListingCacheForItem(currentPath);
        InvalidateListingCacheForItem(restored);
        if (!IsHome) await RefreshSelectingAsync(restored);
    }

    Task UndoRenameAsync(string currentPath, string oldName, string oldPath) =>
        RenameItemAsync(currentPath, oldName, oldPath, Awaf.Core.Loc.T("要撤销的项目已经不存在。"));

    Task RedoRenameAsync(string currentPath, string newName, string renamedPath) =>
        RenameItemAsync(currentPath, newName, renamedPath, Awaf.Core.Loc.T("要重做的项目已经不存在。"));

    async Task RenameBatchItemsAsync(IReadOnlyList<FileOperationItem> items, bool restoring)
    {
        var errors = new List<string>();
        string? firstRestored = null;
        foreach (var item in items)
        {
            string current = restoring ? item.Destination : item.Source;
            string targetPath = restoring ? item.Source : item.Destination;
            string targetName = Path.GetFileName(targetPath);
            if (!PathUtil.Exists(current)) { errors.Add(Awaf.Core.Loc.T($"找不到“{Path.GetFileName(current)}”。")); continue; }
            if (!string.Equals(current, targetPath, StringComparison.OrdinalIgnoreCase) && PathUtil.Exists(targetPath))
            {
                errors.Add(Awaf.Core.Loc.T($"已存在名为“{targetName}”的项目。"));
                continue;
            }
            var result = await AwaitOnUiAsync(_ops.RenameAsync(current, targetName));
            if (result.Succeeded)
            {
                string? destination = result.Items.Count > 0 ? result.Items[0].Destination : targetPath;
                firstRestored ??= destination;
            }
            else
            {
                errors.Add(result.Errors.Count > 0 ? result.Errors[0] : Awaf.Core.Loc.T("重命名失败。"));
            }
        }
        foreach (var item in items)
        {
            InvalidateListingCacheForItem(item.Source);
            InvalidateListingCacheForItem(item.Destination);
        }
        if (firstRestored is not null && !IsHome) await RefreshSelectingAsync(firstRestored);
        if (errors.Count > 0) throw new InvalidOperationException(errors[0]);
    }

    Task UndoBatchRenameAsync(IReadOnlyList<FileOperationItem> items) => RenameBatchItemsAsync(items, restoring: true);

    Task RedoBatchRenameAsync(IReadOnlyList<FileOperationItem> items) => RenameBatchItemsAsync(items, restoring: false);

    async Task UndoMoveItemsAsync(IReadOnlyList<FileOperationItem> items)
    {
        var errors = new List<string>();
        string? lastRestored = null;
        foreach (var item in items)
        {
            if (!PathUtil.Exists(item.Destination)) { errors.Add(Awaf.Core.Loc.T($"找不到“{Path.GetFileName(item.Destination)}”。")); continue; }
            string? originalDir = Path.GetDirectoryName(item.Source);
            if (string.IsNullOrEmpty(originalDir)) { errors.Add(Awaf.Core.Loc.T("找不到原始位置。")); continue; }
            try { Directory.CreateDirectory(originalDir); } catch { }
            var result = await AwaitOnUiAsync(_ops.MoveAsync([item.Destination], originalDir));
            if (result.Succeeded && result.Items.Count > 0) lastRestored = result.Items[0].Destination;
            else errors.Add(result.Errors.Count > 0 ? result.Errors[0] : Awaf.Core.Loc.T("还原位置失败。"));
            InvalidateListingCacheForFolder(originalDir);
            InvalidateListingCacheForItem(item.Destination);
        }
        if (lastRestored is not null && !IsHome) await RefreshSelectingAsync(lastRestored);
        if (errors.Count > 0) throw new InvalidOperationException(errors[0]);
    }

    async Task UndoRecycleAsync(IReadOnlyList<string> paths, DateTime startedUtc)
    {
        // Allow a small clock margin between capturing the start time and the recycle metadata timestamp.
        var result = await AwaitOnUiAsync(RecycleBinRestore.RestoreAsync(paths, deletedAfterUtc: startedUtc.AddSeconds(-2)));
        if (!result.Succeeded || result.Items.Count == 0)
            throw new InvalidOperationException(result.Errors.Count > 0 ? result.Errors[0] : Awaf.Core.Loc.T("无法从回收站还原项目。"));
        InvalidateListingCacheForItems(paths);
        if (!IsHome) await RefreshSelectingAsync(paths[^1]);
    }

    // ---- Redo helpers ----------------------------------------------------------------------------------

    async Task RedoCreateAsync(string parent, string name, bool isDirectory, string createdPath)
    {
        if (PathUtil.Exists(createdPath)) throw new InvalidOperationException(Awaf.Core.Loc.T($"已存在同名文件或文件夹“{name}”。"));
        if (!Directory.Exists(parent)) throw new InvalidOperationException(Awaf.Core.Loc.T("目标文件夹不存在。"));
        var result = await AwaitOnUiAsync(isDirectory ? _ops.CreateFolderAsync(parent, name) : _ops.CreateFileAsync(parent, name));
        if (!result.Succeeded)
            throw new InvalidOperationException(result.Errors.Count > 0 ? result.Errors[0] : Awaf.Core.Loc.T("创建失败。"));
        string created = result.Items.Count > 0 ? result.Items[0].Destination : createdPath;
        InvalidateListingCacheForFolder(parent);
        if (!IsHome) await RefreshSelectingAsync(created);
    }

    async Task RedoCopyItemsAsync(IReadOnlyList<FileOperationItem> items)
    {
        if (items.Count == 0) return;
        // Validate everything first so a conflict never produces stray partial copies.
        foreach (var item in items)
        {
            if (!PathUtil.Exists(item.Source))
                throw new InvalidOperationException(Awaf.Core.Loc.T($"找不到原始项目“{Path.GetFileName(item.Source)}”。"));
            if (PathUtil.Exists(item.Destination))
                throw new InvalidOperationException(Awaf.Core.Loc.T($"目标已存在“{Path.GetFileName(item.Destination)}”。"));
            string? destinationDir = Path.GetDirectoryName(item.Destination);
            if (string.IsNullOrEmpty(destinationDir) || !Directory.Exists(destinationDir))
                throw new InvalidOperationException(Awaf.Core.Loc.T("目标文件夹不存在。"));
        }

        var created = new List<string>();
        string? first = null;
        try
        {
            foreach (var item in items)
            {
                string destinationDir = Path.GetDirectoryName(item.Destination)!;
                var result = await AwaitOnUiAsync(_ops.CopyAsync([item.Source], destinationDir));
                if (!result.Succeeded || result.Items.Count == 0)
                    throw new InvalidOperationException(result.Errors.Count > 0 ? result.Errors[0] : Awaf.Core.Loc.T($"无法复制“{Path.GetFileName(item.Source)}”。"));
                string actual = result.Items[0].Destination;
                created.Add(actual);
                string finalPath = actual;
                if (!string.Equals(actual, item.Destination, StringComparison.OrdinalIgnoreCase))
                {
                    string targetName = Path.GetFileName(item.Destination);
                    var renamed = await AwaitOnUiAsync(_ops.RenameAsync(actual, targetName));
                    if (!renamed.Succeeded)
                        throw new InvalidOperationException(renamed.Errors.Count > 0 ? renamed.Errors[0] : Awaf.Core.Loc.T("无法写入目标名称。"));
                    finalPath = renamed.Items.Count > 0 ? renamed.Items[0].Destination : item.Destination;
                    created[^1] = finalPath;
                }
                first ??= finalPath;
            }
            if (created.Count > 0) InvalidateListingCacheForItems(created);
            if (first is not null && !IsHome) await RefreshSelectingAsync(first);
        }
        catch
        {
            if (created.Count > 0)
            {
                try { await AwaitOnUiAsync(_ops.DeletePermanentAsync(created.ToArray())); } catch { }
                InvalidateListingCacheForItems(created);
            }
            throw;
        }
    }

    async Task RedoMoveItemsAsync(IReadOnlyList<FileOperationItem> items)
    {
        if (items.Count == 0) return;
        foreach (var item in items)
        {
            if (!PathUtil.Exists(item.Source))
                throw new InvalidOperationException(Awaf.Core.Loc.T($"找不到原始项目“{Path.GetFileName(item.Source)}”。"));
            if (PathUtil.Exists(item.Destination))
                throw new InvalidOperationException(Awaf.Core.Loc.T($"目标已存在“{Path.GetFileName(item.Destination)}”。"));
            string? destinationDir = Path.GetDirectoryName(item.Destination);
            if (string.IsNullOrEmpty(destinationDir) || !Directory.Exists(destinationDir))
                throw new InvalidOperationException(Awaf.Core.Loc.T("目标文件夹不存在。"));
        }

        var moved = new List<FileOperationItem>();
        string? first = null;
        try
        {
            foreach (var item in items)
            {
                string destinationDir = Path.GetDirectoryName(item.Destination)!;
                var result = await AwaitOnUiAsync(_ops.MoveAsync([item.Source], destinationDir));
                if (!result.Succeeded || result.Items.Count == 0)
                    throw new InvalidOperationException(result.Errors.Count > 0 ? result.Errors[0] : Awaf.Core.Loc.T($"无法移动“{Path.GetFileName(item.Source)}”。"));
                string actual = result.Items[0].Destination;
                string finalPath = actual;
                if (!string.Equals(actual, item.Destination, StringComparison.OrdinalIgnoreCase))
                {
                    string targetName = Path.GetFileName(item.Destination);
                    var renamed = await AwaitOnUiAsync(_ops.RenameAsync(actual, targetName));
                    if (!renamed.Succeeded)
                        throw new InvalidOperationException(renamed.Errors.Count > 0 ? renamed.Errors[0] : Awaf.Core.Loc.T("无法写入目标名称。"));
                    finalPath = renamed.Items.Count > 0 ? renamed.Items[0].Destination : item.Destination;
                }
                moved.Add(item with { Destination = finalPath });
                first ??= finalPath;
            }
            foreach (var item in moved)
            {
                InvalidateListingCacheForItem(item.Source);
                InvalidateListingCacheForItem(item.Destination);
            }
            if (first is not null && !IsHome) await RefreshSelectingAsync(first);
        }
        catch
        {
            for (int i = moved.Count - 1; i >= 0; i--)
            {
                var done = moved[i];
                try
                {
                    string? originalDir = Path.GetDirectoryName(done.Source);
                    if (!string.IsNullOrEmpty(originalDir) && PathUtil.Exists(done.Destination))
                    {
                        Directory.CreateDirectory(originalDir);
                        await AwaitOnUiAsync(_ops.MoveAsync([done.Destination], originalDir));
                        InvalidateListingCacheForFolder(originalDir);
                        InvalidateListingCacheForItem(done.Destination);
                    }
                }
                catch { }
            }
            throw;
        }
    }

    async Task RedoRecycleAsync(IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
        {
            if (!PathUtil.Exists(path))
                throw new InvalidOperationException(Awaf.Core.Loc.T($"找不到要删除的“{Path.GetFileName(path)}”。"));
        }
        var result = await AwaitOnUiAsync(_ops.DeleteToRecycleBinAsync(paths));
        InvalidateListingCacheForItems(paths);
        if (!IsHome) await RefreshSelectingAsync(null);
        if (!result.Succeeded || result.Items.Count != paths.Count)
            throw new InvalidOperationException(result.Errors.Count > 0 ? result.Errors[0] : Awaf.Core.Loc.T("移到回收站失败。"));
    }

    async Task RedoExtractAsync(string archivePath, string destination)
    {
        if (!File.Exists(archivePath)) throw new InvalidOperationException(Awaf.Core.Loc.T($"找不到压缩包“{Path.GetFileName(archivePath)}”。"));
        if (PathUtil.Exists(destination)) throw new InvalidOperationException(Awaf.Core.Loc.T($"目标文件夹“{Path.GetFileName(destination)}”已存在。"));
        string? parent = Path.GetDirectoryName(destination);
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) throw new InvalidOperationException(Awaf.Core.Loc.T("目标文件夹不存在。"));
        var result = await AwaitOnUiAsync(ArchiveService.ExtractAsync(archivePath, destination, new ArchiveExtractOptions(Conflicts: ArchiveConflictPolicy.Rename)));
        if (!result.Succeeded) throw new InvalidOperationException(FirstError(result));
        InvalidateListingCacheForFolder(destination);
        InvalidateListingCacheForFolder(parent);
        if (!IsHome) await RefreshSelectingAsync(destination);
    }

    async Task RedoCompressAsync(IReadOnlyList<string> sources, string zipPath, ArchiveFormat format)
    {
        if (PathUtil.Exists(zipPath)) throw new InvalidOperationException(Awaf.Core.Loc.T($"目标“{Path.GetFileName(zipPath)}”已存在。"));
        var normalized = new List<string>(sources.Count);
        foreach (string raw in sources)
        {
            if (!PathUtil.TryNormalize(raw, null, out string path, out string error))
                throw new InvalidOperationException(Awaf.Core.Loc.T($"源项目路径无效：{error}"));
            if (!PathUtil.Exists(path)) throw new InvalidOperationException(Awaf.Core.Loc.T($"找不到源项目“{Path.GetFileName(path)}”。"));
            normalized.Add(path);
        }
        string? parent = Path.GetDirectoryName(zipPath);
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) throw new InvalidOperationException(Awaf.Core.Loc.T("压缩包保存文件夹不存在。"));
        var result = await AwaitOnUiAsync(ArchiveService.CreateArchiveAsync(normalized, zipPath, format));
        if (!result.Succeeded) throw new InvalidOperationException(FirstError(result));
        InvalidateListingCacheForItem(zipPath);
        if (!IsHome) await RefreshSelectingAsync(zipPath);
    }
}
