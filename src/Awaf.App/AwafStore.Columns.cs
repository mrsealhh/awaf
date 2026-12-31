using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    /// <summary>Maximum number of visible columns, including the current folder column.</summary>
    public const int MaxColumns = 5;

    /// <summary>Maximum number of entries loaded into each child column.</summary>
    public const int MaxColumnItems = 200;

    CancellationTokenSource? _columnLoadCts;
    int _columnGeneration;
    Task? _columnLoadTask;

    /// <summary>Completes when the latest child-column load finishes or is cancelled.</summary>
    public Task PendingColumnLoad => _columnLoadTask ?? Task.CompletedTask;

    void CancelColumnLoad()
    {
        _columnGeneration++;
        _columnLoadTask = null;
        var cts = _columnLoadCts;
        _columnLoadCts = null;
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
        try { cts.Dispose(); } catch { }
    }

    void ResetColumnPanes()
    {
        CancelColumnLoad();
        var state = Columns.Peek();
        if (state.Panes.Count > 0 || state.AtCap) Columns.Value = ColumnsState.Empty;
    }

    /// <summary>
    /// Keeps the child columns in sync with the current selection: selecting a directory opens (or reloads)
    /// one column to the right, selecting a file or clearing selection closes columns beyond it.
    /// </summary>
    void SyncColumnsForSelection()
    {
        if (_disposed) return;
        if (ViewMode.Peek() != Awaf.App.ViewMode.Columns || IsHome || Search.Peek() is not null)
        {
            ResetColumnPanes();
            return;
        }

        FileEntry? selectedEntry = null;
        int columnIndex = -1;
        if (_selected.Count == 1)
        {
            string selectedPath = "";
            foreach (string path in _selected) { selectedPath = path; break; }
            var rows = CurrentRows;
            for (int i = 0; i < rows.Count; i++)
            {
                if (!string.Equals(rows[i].Path, selectedPath, StringComparison.OrdinalIgnoreCase)) continue;
                selectedEntry = rows[i];
                columnIndex = 0;
                break;
            }
            if (selectedEntry is null)
            {
                var currentPanes = Columns.Peek().Panes;
                for (int p = 0; p < currentPanes.Count && selectedEntry is null; p++)
                {
                    var entries = currentPanes[p].Entries;
                    for (int i = 0; i < entries.Count; i++)
                    {
                        if (!string.Equals(entries[i].Path, selectedPath, StringComparison.OrdinalIgnoreCase)) continue;
                        selectedEntry = entries[i];
                        columnIndex = p + 1;
                        break;
                    }
                }
            }
        }

        var state = Columns.Peek();
        if (selectedEntry is null)
        {
            ResetColumnPanes();
            return;
        }

        var panes = state.Panes.ToList();
        if (!selectedEntry.IsDirectory)
        {
            int keep = Math.Max(0, columnIndex);
            bool removedLoading = false;
            while (panes.Count > keep)
            {
                if (panes[^1].Loading) removedLoading = true;
                panes.RemoveAt(panes.Count - 1);
            }
            if (removedLoading) CancelColumnLoad();
            if (panes.Count != state.Panes.Count || state.AtCap)
                Columns.Value = new ColumnsState(panes, false);
            return;
        }

        int childColumnIndex = columnIndex + 1;
        if (childColumnIndex >= MaxColumns)
        {
            // Selecting a directory in the last visible column cannot open another one.
            if (!state.AtCap) Columns.Value = state with { AtCap = true };
            return;
        }

        int paneIndex = columnIndex;
        bool droppedLoading = false;
        while (panes.Count > paneIndex + 1)
        {
            if (panes[^1].Loading) droppedLoading = true;
            panes.RemoveAt(panes.Count - 1);
        }

        ColumnPane? existing = paneIndex < panes.Count ? panes[paneIndex] : null;
        bool samePath = existing is not null &&
            string.Equals(existing.Path, selectedEntry.Path, StringComparison.OrdinalIgnoreCase);
        if (samePath && existing!.Error is null)
        {
            if (droppedLoading) CancelColumnLoad();
            if (panes.Count != state.Panes.Count || state.AtCap)
                Columns.Value = new ColumnsState(panes, false);
            return;
        }

        if (existing is not null) panes.RemoveAt(paneIndex);
        CancelColumnLoad();
        int generation = _columnGeneration;
        var cts = new CancellationTokenSource();
        _columnLoadCts = cts;
        panes.Add(new ColumnPane(selectedEntry.Path, [], Loading: true, Error: null));
        Columns.Value = new ColumnsState(panes, false);
        _columnLoadTask = LoadColumnPaneAsync(generation, paneIndex, selectedEntry.Path, cts, cts.Token);
    }

    async Task LoadColumnPaneAsync(int generation, int paneIndex, string path, CancellationTokenSource cts, CancellationToken ct)
    {
        DirectoryListing? listing = null;
        string? error = null;
        try
        {
            var options = BuildListOptions("");
            listing = await RunOnUiAsync(() => DirectoryLister.List(path, options, ct), ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            error = DirectoryLister.FriendlyError(ex);
        }
        if (_disposed || generation != _columnGeneration) return;

        if (ReferenceEquals(_columnLoadCts, cts))
        {
            _columnLoadCts = null;
            try { cts.Dispose(); } catch { }
        }

        ColumnPane pane;
        if (error is null && listing is not null)
        {
            if (!listing.Success)
            {
                pane = new ColumnPane(path, [], Loading: false, Error: listing.Error ?? Awaf.Core.Loc.T("无法访问此文件夹。"));
            }
            else
            {
                int total = listing.Entries.Count;
                IReadOnlyList<FileEntry> entries = total > MaxColumnItems
                    ? listing.Entries.Take(MaxColumnItems).ToArray()
                    : listing.Entries;
                pane = new ColumnPane(path, entries, Loading: false, Error: null, total, total > MaxColumnItems);
            }
        }
        else
        {
            pane = new ColumnPane(path, [], Loading: false, Error: error ?? Awaf.Core.Loc.T("无法访问此文件夹。"));
        }

        var current = Columns.Peek();
        if (paneIndex < 0 || paneIndex >= current.Panes.Count) return;
        if (!string.Equals(current.Panes[paneIndex].Path, path, StringComparison.OrdinalIgnoreCase)) return;
        var panes = current.Panes.ToList();
        panes[paneIndex] = pane;
        Columns.Value = current with { Panes = panes };
    }

    /// <summary>
    /// Pointer click on a columns-view row. Column 0 shares the regular row behavior; child columns use
    /// the same double-click detection while keeping the entry in the global selection.
    /// </summary>
    public bool HandleColumnRowClick(FileEntry entry, int columnIndex, int rowIndex, KeyModifiers mods)
    {
        if (columnIndex <= 0) return HandleRowClick(entry, rowIndex, mods);
        bool ctrl = (mods & KeyModifiers.Control) != 0;
        long now = Environment.TickCount64;
        bool isDouble = !ctrl && (mods & KeyModifiers.Shift) == 0 && _lastRowClickPath.Length > 0 &&
            string.Equals(_lastRowClickPath, entry.Path, StringComparison.OrdinalIgnoreCase) &&
            now - _lastRowClickTick < 430;
        _lastRowClickTick = now;
        _lastRowClickPath = entry.Path;

        if (ctrl)
        {
            if (!_selected.Remove(entry.Path)) _selected.Add(entry.Path);
            _selectionAnchor = entry.Path;
            _selectionAnchorIndex = -1;
            _selectionCursorIndex = _selectionAnchorIndex;
            OnSelectionChanged();
        }
        else if (!isDouble)
        {
            SelectSingle(entry.Path, -1);
        }
        if (isDouble) return true;
        return SingleClickOpen.Peek() && !ctrl;
    }
}
