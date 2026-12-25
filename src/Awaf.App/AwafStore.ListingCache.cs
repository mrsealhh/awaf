using Awaf.Core;

namespace Awaf.App;

/// <summary>
/// Bounded listing cache integration: instant cached listing swaps for tab/back-forward switches and silent
/// stale-while-revalidate when the entry expired or was marked dirty by the watcher/mutations.
/// Only real folders are cached; home/library/archive/recycle virtual views bypass the cache.
/// </summary>
public sealed partial class AwafStore
{
    readonly ListingCache _listingCache = new();

    internal ListingCache ListingCache => _listingCache;

    /// <summary>Number of real folders currently held in the bounded listing cache.</summary>
    public int ListingCacheCount => _listingCache.Count;

    /// <summary>Estimated retained bytes of cached listings.</summary>
    public long ListingCacheEstimatedBytes => _listingCache.EstimatedBytes;

    internal void MarkListingCacheDirty(string path) => _listingCache.MarkDirty(path);

    void InvalidateListingCacheForFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || IsVirtualLocation(folder)) return;
        _listingCache.Invalidate(folder);
    }

    void InvalidateListingCacheForItem(string? itemPath)
    {
        if (string.IsNullOrWhiteSpace(itemPath))
        {
            _listingCache.Clear();
            return;
        }
        try
        {
            if (Directory.Exists(itemPath))
            {
                _listingCache.Invalidate(itemPath);
                _listingCache.InvalidateSubtree(itemPath);
            }
            string? parent = Path.GetDirectoryName(itemPath);
            if (!string.IsNullOrWhiteSpace(parent)) _listingCache.Invalidate(parent);
        }
        catch
        {
            _listingCache.Clear();
        }
    }

    void InvalidateListingCacheForItems(IEnumerable<string> paths)
    {
        foreach (string path in paths) InvalidateListingCacheForItem(path);
    }

    void SelectAfterListing(IReadOnlyList<FileEntry> entries, string? selectPath)
    {
        string? selected = null;
        if (!string.IsNullOrEmpty(selectPath))
        {
            foreach (var entry in entries)
                if (string.Equals(entry.Path, selectPath, StringComparison.OrdinalIgnoreCase)) { selected = entry.Path; break; }
        }
        if (selected is null && entries.Count > 0) selected = entries[0].Path;
        _selected.Clear();
        if (selected is not null)
        {
            _selected.Add(selected);
            _selectionAnchor = selected;
            _selectionAnchorIndex = IndexOfRow(entries, selected);
            _selectionCursorIndex = _selectionAnchorIndex;
        }
        else
        {
            _selectionAnchor = "";
            _selectionAnchorIndex = -1;
            _selectionCursorIndex = _selectionAnchorIndex;
        }
    }

    void ReconcileSelectionAfterSilentRefresh(IReadOnlyList<FileEntry> entries, bool searching)
    {
        if (searching) return;
        var visible = new HashSet<string>(entries.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
        // Columns view selections may point inside a child pane; keep them while that pane still lists the entry.
        foreach (var pane in Columns.Peek().Panes)
        {
            if (pane.Loading || pane.Error is not null) continue;
            foreach (var entry in pane.Entries)
                if (!entry.IsDirectory || Directory.Exists(entry.Path)) visible.Add(entry.Path);
        }
        int removed = _selected.RemoveWhere(p => !visible.Contains(p));
        if (removed > 0)
        {
            if (_selected.Count == 0 && entries.Count > 0) _selected.Add(entries[0].Path);
            var stillSelected = SelectedEntries();
            _selectionAnchor = stillSelected.Count > 0 ? stillSelected[0].Path : "";
            _selectionAnchorIndex = stillSelected.Count > 0 ? IndexOfRow(entries, stillSelected[0].Path) : -1;
            _selectionCursorIndex = _selectionAnchorIndex;
            OnSelectionChanged();
        }
        else if (_selected.Count == 1 && ShowPreview.Peek())
        {
            // The selected file may have been rewritten in place; refresh its preview pane.
            RefreshPreviewForSelection();
        }
    }

    async Task RevalidateCachedListingAsync(string path, int generation, FileListOptions options, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        DirectoryListing result;
        try
        {
            result = await RunOnUiAsync(() => DirectoryLister.List(path, options, ct), ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            CleanupRevalidationCts(cts);
            return;
        }
        catch
        {
            if (generation == _navGeneration && !_disposed) _listingCache.Invalidate(path);
            CleanupRevalidationCts(cts);
            return;
        }
        CleanupRevalidationCts(cts);
        if (generation != _navGeneration || _disposed) return;
        if (!string.Equals(ActiveTabModel.Location, path, StringComparison.OrdinalIgnoreCase)) return;
        if (!result.Success)
        {
            _listingCache.Invalidate(path);
            return;
        }

        bool searching = Search.Peek() is not null;
        var currentOptions = BuildListOptions(searching ? "" : Filter.Peek());
        var entries = searching ? result.AllEntries : FileSorter.Apply(result.AllEntries, currentOptions);
        _listingCache.Put(result.Path, result, options.ShowHidden, DateTime.Now);
        _lastRealFolder = result.Path;
        Listing.Value = new ListingState(result.Path, result.AllEntries, entries, result.HiddenCount, false, null, result.Elapsed, DateTime.Now);
        if (!searching) RefreshFileScrollWindow(_fileScrollController.OffsetY);
        ReconcileSelectionAfterSilentRefresh(entries, searching);
        TabsVersion.Value++;
        SchedulePostUseMemoryTrim();
    }

    void CleanupRevalidationCts(CancellationTokenSource cts)
    {
        if (ReferenceEquals(_loadCts, cts)) _loadCts = null;
        try { cts.Dispose(); } catch { }
    }

    async Task RevalidateSecondaryCachedListingAsync(string path, int generation, FileListOptions options, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        DirectoryListing result;
        try
        {
            result = await RunOnUiAsync(() => DirectoryLister.List(path, options, ct), ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            CleanupSecondaryRevalidationCts(cts);
            return;
        }
        catch
        {
            if (generation == _secondaryNavGeneration && !_disposed) _listingCache.Invalidate(path);
            CleanupSecondaryRevalidationCts(cts);
            return;
        }
        CleanupSecondaryRevalidationCts(cts);
        if (generation != _secondaryNavGeneration || _disposed) return;
        if (_secondaryTab is null || !string.Equals(_secondaryTab.Location, path, StringComparison.OrdinalIgnoreCase)) return;
        if (!result.Success)
        {
            _listingCache.Invalidate(path);
            return;
        }

        var entries = FileSorter.Apply(result.AllEntries, options);
        _listingCache.Put(result.Path, result, options.ShowHidden, DateTime.Now);
        _secondarySavedPath = result.Path;
        SecondaryListing.Value = new ListingState(result.Path, result.AllEntries, entries, result.HiddenCount, false, null, result.Elapsed, DateTime.Now);
        var visible = new HashSet<string>(entries.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
        int removed = _secondarySelected.RemoveWhere(p => !visible.Contains(p));
        if (removed > 0)
        {
            if (_secondarySelected.Count == 0 && entries.Count > 0) _secondarySelected.Add(entries[0].Path);
            var stillSelected = SecondarySelectedEntries();
            _secondarySelectionAnchor = stillSelected.Count > 0 ? stillSelected[0].Path : "";
            _secondarySelectionAnchorIndex = stillSelected.Count > 0 ? IndexOfRow(entries, stillSelected[0].Path) : -1;
            _secondarySelectionCursorIndex = _secondarySelectionAnchorIndex;
            SecondarySelectionVersion.Value++;
            RefreshSecondaryPreviewForSelection();
        }
        else if (_secondarySelected.Count == 1 && ShowPreview.Peek())
        {
            RefreshSecondaryPreviewForSelection();
        }
        SplitVersion.Value++;
        SchedulePostUseMemoryTrim();
    }

    void CleanupSecondaryRevalidationCts(CancellationTokenSource cts)
    {
        if (ReferenceEquals(_secondaryLoadCts, cts)) _secondaryLoadCts = null;
        try { cts.Dispose(); } catch { }
    }
}
