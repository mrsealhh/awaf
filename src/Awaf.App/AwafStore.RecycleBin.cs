using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Recycle Bin virtual location (awaf://recycle): direct $I/$R scanning, read-only listing, filter/sort,
/// restore/permanent-delete/empty actions and preview/properties support.
/// </summary>
public sealed partial class AwafStore
{
    readonly string? _recycleRootOverride;
    readonly Dictionary<string, RecycleEntry> _recycleByItemPath = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Snapshot of the currently open Recycle Bin view (null outside awaf://recycle).</summary>
    public State<RecycleListing?> RecycleListing { get; } = new((RecycleListing?)null);

    public bool IsRecycleView => Locations.IsRecycle(ActiveTabModel.Location);

    public int RecycleCount => RecycleListing.Peek()?.Entries.Count ?? 0;

    public IReadOnlyList<RecycleEntry> RecycleEntries => RecycleListing.Peek()?.Entries ?? [];

    public RecycleEntry? RecycleEntryForPath(string? itemPath)
    {
        if (string.IsNullOrEmpty(itemPath)) return null;
        return _recycleByItemPath.TryGetValue(itemPath, out var entry) ? entry : null;
    }

    public IReadOnlyList<RecycleEntry> SelectedRecycleEntries()
    {
        if (_selected.Count == 0 || _recycleByItemPath.Count == 0) return [];
        var result = new List<RecycleEntry>(_selected.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in CurrentRows)
        {
            if (!_selected.Contains(row.Path) || !seen.Add(row.Path)) continue;
            if (_recycleByItemPath.TryGetValue(row.Path, out var entry)) result.Add(entry);
        }
        return result;
    }

    void ResetRecycleState()
    {
        _recycleByItemPath.Clear();
        if (RecycleListing.Peek() is not null) RecycleListing.Value = null;
    }

    static FileEntry ToRecycleFileEntry(RecycleEntry entry, string itemPath)
    {
        string name = entry.Name;
        string? extension = entry.IsDirectory ? null : Path.GetExtension(name);
        if (string.IsNullOrEmpty(extension)) extension = null;
        FileKind kind = FileClassifier.Classify(name, entry.IsDirectory);
        return new FileEntry(
            itemPath,
            name,
            extension,
            entry.IsDirectory,
            false,
            false,
            false,
            entry.Size,
            entry.DeletedAt,
            DateTime.MinValue,
            kind);
    }

    static RecycleSortColumn RecycleSortFor(SortColumn column) => column switch
    {
        Awaf.Core.SortColumn.Modified => RecycleSortColumn.DeletedAt,
        Awaf.Core.SortColumn.Type => RecycleSortColumn.OriginalPath,
        Awaf.Core.SortColumn.Size => RecycleSortColumn.Size,
        _ => RecycleSortColumn.Name,
    };

    List<FileEntry> SortRecycleRows(IReadOnlyList<FileEntry> allRows, string? filter)
    {
        var rowsByItemPath = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<RecycleEntry>(allRows.Count);
        foreach (var row in allRows)
        {
            if (_recycleByItemPath.TryGetValue(row.Path, out var entry))
            {
                rowsByItemPath[row.Path] = row;
                entries.Add(entry);
            }
        }
        var sorted = RecycleBinService.FilterAndSort(entries, filter, RecycleSortFor(SortColumn.Peek()), SortDescending.Peek());
        var result = new List<FileEntry>(sorted.Count);
        foreach (var entry in sorted)
        {
            string itemPath = Locations.RecycleItemLocation(entry.PayloadPath);
            if (rowsByItemPath.TryGetValue(itemPath, out var row))
                result.Add(row);
        }
        return result;
    }

    void RecomputeRecycleListing()
    {
        if (!IsRecycleView) return;
        var listing = Listing.Peek();
        if (listing.Loading || listing.Error is not null) return;
        var entries = SortRecycleRows(listing.AllEntries, Filter.Peek());
        Listing.Value = listing with { Entries = entries };
        ResetFileScrollWindow();
        var visible = new HashSet<string>(entries.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
        if (_selected.RemoveWhere(p => !visible.Contains(p)) > 0)
            OnSelectionChanged();
    }

    async Task<bool> LoadRecycleAsync(string? selectPath = null)
    {
        if (_disposed) return false;
        int generation = ++_navGeneration;
        CancelLoad();
        UpdateWatcher(null);
        StopLibraryWatchers();
        CancelPreview();
        Preview.Value = new PreviewTargetState(null, false);
        LibraryListing.Value = null;
        _libraryOrigins.Clear();
        if (ArchiveListing.Peek() is not null) ArchiveListing.Value = null;
        AddressEditing.Value = false;
        _recycleByItemPath.Clear();
        if (ViewMode.Peek() == Awaf.App.ViewMode.Columns)
        {
            ViewMode.Value = Awaf.App.ViewMode.Details;
            ResetColumnPanes();
        }

        string location = Locations.Recycle;
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var ct = cts.Token;
        Listing.Value = new ListingState(location, [], [], 0, true, null, TimeSpan.Zero, DateTime.MinValue);
        RecycleListing.Value = Awaf.Core.RecycleListing.LoadingState();
        ResetFileScrollWindow();
        TabsVersion.Value++;

        RecycleListResult scanned;
        try
        {
            scanned = await RunOnUiAsync(() => RecycleBinService.Scan(_recycleRootOverride, ct), ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            if (generation != _navGeneration || _disposed) return false;
            if (!IsRecycleView) return false;
            string message = DirectoryLister.FriendlyError(ex);
            RecycleListing.Value = Awaf.Core.RecycleListing.ErrorState(message);
            Listing.Value = new ListingState(location, [], [], 0, false, message, TimeSpan.Zero, DateTime.Now);
            ResetFileScrollWindow();
            TabsVersion.Value++;
            Persist();
            return false;
        }
        if (generation != _navGeneration || _disposed) return false;
        if (!IsRecycleView) return false;

        var allEntries = new List<FileEntry>(scanned.Entries.Count);
        foreach (var entry in scanned.Entries)
        {
            string itemPath = Locations.RecycleItemLocation(entry.PayloadPath);
            _recycleByItemPath[itemPath] = entry;
            allEntries.Add(ToRecycleFileEntry(entry, itemPath));
        }
        DateTime loadedAt = DateTime.Now;
        RecycleListing.Value = new Awaf.Core.RecycleListing(scanned.Entries, scanned.Warnings, false, null, loadedAt);
        var filtered = SortRecycleRows(allEntries, Filter.Peek());
        Listing.Value = new ListingState(location, allEntries, filtered, 0, false, null, TimeSpan.Zero, loadedAt);

        _selected.Clear();
        string? selected = null;
        if (!string.IsNullOrEmpty(selectPath))
        {
            foreach (var row in filtered)
                if (string.Equals(row.Path, selectPath, StringComparison.OrdinalIgnoreCase)) { selected = row.Path; break; }
        }
        if (selected is null && filtered.Count > 0) selected = filtered[0].Path;
        if (selected is not null)
        {
            _selected.Add(selected);
            _selectionAnchor = selected;
            _selectionAnchorIndex = IndexOfRow(filtered, selected);
            _selectionCursorIndex = _selectionAnchorIndex;
        }
        else
        {
            _selectionAnchor = "";
            _selectionAnchorIndex = -1;
            _selectionCursorIndex = _selectionAnchorIndex;
        }
        ResetFileScrollWindow();
        TabsVersion.Value++;
        SelectionVersion.Value++;
        if (_selectionAnchorIndex >= 0) EnsureFileRowVisible(_selectionAnchorIndex, filtered.Count);
        RefreshPreviewForSelection();
        Persist();
        FocusListSoon();
        return true;
    }

    async Task<PreviewData> ResolveRecyclePreviewAsync(string virtualPath, RecycleEntry entry, CancellationToken ct)
    {
        FileKind kind = FileClassifier.Classify(entry.Name, entry.IsDirectory);
        if (entry.Status != RecycleEntryStatus.Ready)
            return new PreviewData(virtualPath, entry.Name, PreviewKind.Error, kind, entry.Size, entry.DeletedAt, DateTime.MinValue,
                Message: Awaf.Core.Loc.T("回收站中的文件已不存在，仅保留元数据。"));
        if (entry.IsDirectory)
            return new PreviewData(virtualPath, entry.Name, PreviewKind.Folder, FileKind.Folder, 0, entry.DeletedAt, DateTime.MinValue,
                Message: Awaf.Core.Loc.T("回收站中的文件夹 · 还原到原位置后可浏览"));
        PreviewData data;
        try
        {
            data = await RunOnUiAsync(() => PreviewService.Load(entry.PayloadPath, ct), ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return new PreviewData(virtualPath, entry.Name, PreviewKind.Error, kind, entry.Size, entry.DeletedAt, DateTime.MinValue,
                Message: Awaf.Core.Loc.T("无法预览回收站条目：") + ex.Message);
        }
        return data with
        {
            Path = virtualPath,
            Name = entry.Name,
            Size = entry.Size,
            Modified = entry.DeletedAt,
            Created = DateTime.MinValue,
        };
    }

    public void RestoreSelectedRecycle() => _ = RestoreSelectedRecycleAsync();

    public async Task<bool> RestoreSelectedRecycleAsync()
    {
        var selected = SelectedRecycleEntries();
        if (selected.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("请先选择要还原的项目。"), NoticeKind.Info);
            return false;
        }
        return await RestoreRecycleEntriesAsync(selected).ConfigureAwait(true);
    }

    public async Task<bool> RestoreRecycleEntriesAsync(IReadOnlyList<RecycleEntry> entries)
    {
        if (_disposed || entries is null || entries.Count == 0) return false;
        FileOperationResult result;
        try
        {
            result = await AwaitOnUiAsync(RecycleBinService.RestoreAsync(entries)).ConfigureAwait(true);
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            Notify(Awaf.Core.Loc.T("还原失败：") + ex.Message, NoticeKind.Error);
            return false;
        }
        if (IsRecycleView) await LoadRecycleAsync().ConfigureAwait(true);
        if (result.Items.Count > 0) SchedulePostUseMemoryTrim();
        if (result.Errors.Count > 0)
        {
            string prefix = result.Items.Count > 0 ? Awaf.Core.Loc.T($"已还原 {result.Items.Count} 项，") : "";
            Notify(Awaf.Core.Loc.T($"{prefix}{result.Errors.Count} 项还原失败：{result.Errors[0]}"), NoticeKind.Warning);
            return result.Items.Count > 0;
        }
        if (result.Items.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("没有可还原的项目。"), NoticeKind.Info);
            return false;
        }
        string message = result.Items.Count == 1
            ? Awaf.Core.Loc.T($"已还原“{Path.GetFileName(result.Items[0].Destination)}”到原位置。")
            : Awaf.Core.Loc.T($"已还原 {result.Items.Count} 个项目到原位置。");
        Notify(message, NoticeKind.Success);
        return true;
    }

    public void DeleteSelectedRecyclePermanently()
    {
        if (!IsRecycleView) return;
        var targets = SelectedRecycleEntries();
        if (targets.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("请先选择要永久删除的项目。"), NoticeKind.Info);
            return;
        }
        OpenConfirm(Awaf.Core.Loc.T("永久删除"), Awaf.Core.Loc.T($"将永久删除回收站中的 {targets.Count} 个项目，此操作无法撤销，也不会再经过回收站。"), Awaf.Core.Loc.T("永久删除"), true,
            async () =>
            {
                CloseDialog();
                await DeleteRecycleEntriesAsync(targets).ConfigureAwait(true);
            });
    }

    public async Task<bool> DeleteRecycleEntriesAsync(IReadOnlyList<RecycleEntry> entries)
    {
        if (_disposed || entries is null || entries.Count == 0) return false;
        FileOperationResult result;
        try
        {
            result = await AwaitOnUiAsync(RecycleBinService.DeletePermanentlyAsync(entries)).ConfigureAwait(true);
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            Notify(Awaf.Core.Loc.T("永久删除失败：") + ex.Message, NoticeKind.Error);
            return false;
        }
        if (IsRecycleView) await LoadRecycleAsync().ConfigureAwait(true);
        if (result.Items.Count > 0) SchedulePostUseMemoryTrim();
        if (result.Errors.Count > 0)
        {
            string prefix = result.Items.Count > 0 ? Awaf.Core.Loc.T($"已永久删除 {result.Items.Count} 项，") : "";
            Notify(Awaf.Core.Loc.T($"{prefix}{result.Errors.Count} 项删除失败：{result.Errors[0]}"), NoticeKind.Warning);
            return false;
        }
        if (result.Items.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("没有删除任何项目。"), NoticeKind.Info);
            return false;
        }
        Notify(Awaf.Core.Loc.T($"已永久删除 {result.Items.Count} 个项目。"), NoticeKind.Success);
        return true;
    }

    public void EmptyRecycleBin()
    {
        if (!IsRecycleView) return;
        var targets = RecycleListing.Peek()?.Entries ?? [];
        if (targets.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("回收站已是空的。"), NoticeKind.Info);
            return;
        }
        OpenConfirm(Awaf.Core.Loc.T("清空回收站"), Awaf.Core.Loc.T($"将永久删除回收站中的 {targets.Count} 个项目，此操作无法撤销，也不会再经过回收站。"), Awaf.Core.Loc.T("清空回收站"), true,
            async () =>
            {
                CloseDialog();
                await EmptyRecycleBinAsync(targets).ConfigureAwait(true);
            });
    }

    public async Task<bool> EmptyRecycleBinAsync(IReadOnlyList<RecycleEntry>? targets = null)
    {
        if (_disposed) return false;
        targets ??= RecycleListing.Peek()?.Entries ?? [];
        if (targets.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("回收站已是空的。"), NoticeKind.Info);
            return false;
        }
        FileOperationResult result;
        try
        {
            result = await AwaitOnUiAsync(RecycleBinService.DeletePermanentlyAsync(targets)).ConfigureAwait(true);
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            Notify(Awaf.Core.Loc.T("清空回收站失败：") + ex.Message, NoticeKind.Error);
            return false;
        }
        if (IsRecycleView) await LoadRecycleAsync().ConfigureAwait(true);
        if (result.Items.Count > 0) SchedulePostUseMemoryTrim();
        if (result.Errors.Count > 0)
        {
            Notify(Awaf.Core.Loc.T($"已清空 {result.Items.Count} 项，{result.Errors.Count} 项删除失败：{result.Errors[0]}"), NoticeKind.Warning);
            return false;
        }
        Notify(Awaf.Core.Loc.T($"已清空回收站（永久删除 {result.Items.Count} 项）。"), NoticeKind.Success);
        return true;
    }
}
