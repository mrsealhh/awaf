using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    FileSystemWatcher? _watcher;
    string? _watchedPath;
    CancellationTokenSource? _watchDebounce;
    int _watchPending;

    /// <summary>True while the active folder is being watched for external changes.</summary>
    public State<bool> Watching { get; } = new(false);

    internal bool HasActiveWatcher => _watcher is not null;
    internal int WatchPendingVersion => Volatile.Read(ref _watchPending);

    void UpdateWatcher(string? folder)
    {
        folder = string.IsNullOrWhiteSpace(folder) ? null : folder;
        if (string.Equals(_watchedPath, folder, StringComparison.OrdinalIgnoreCase) && (_watcher is not null || folder is null)) return;
        StopWatching();
        _watchedPath = folder;
        // Only watch while a UI host is attached; headless core/store tests drive state without a dispatcher.
        if (folder is null || _disposed || _uiRoot is null || !Directory.Exists(folder)) return;
        try
        {
            var watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite |
                               NotifyFilters.Size | NotifyFilters.CreationTime | NotifyFilters.Attributes,
                InternalBufferSize = 16 * 1024,
            };
            watcher.Created += OnWatchedEntryChanged;
            watcher.Deleted += OnWatchedEntryChanged;
            watcher.Changed += OnWatchedEntryChanged;
            watcher.Renamed += (_, _) => { MarkWatchedFolderDirty(); ScheduleWatchRefresh(); };
            watcher.Error += (_, _) => { MarkWatchedFolderDirty(); ScheduleWatchRefresh(); };
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
            Watching.Value = true;
        }
        catch
        {
            // Network shares or restricted folders may refuse watching; manual refresh (F5) still works.
            _watcher = null;
            Watching.Value = false;
        }
    }

    void OnWatchedEntryChanged(object sender, FileSystemEventArgs e)
    {
        if (_disposed) return;
        if (!ShowHidden.Peek() && IsHiddenOrSystem(e.FullPath)) return;
        MarkWatchedFolderDirty();
        ScheduleWatchRefresh();
    }

    void MarkWatchedFolderDirty()
    {
        if (_watchedPath is { Length: > 0 } watched) _listingCache.MarkDirty(watched);
    }

    static bool IsHiddenOrSystem(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            return (attrs & (FileAttributes.Hidden | FileAttributes.System)) != 0;
        }
        catch
        {
            // Deleted entries no longer have attributes; a refresh is still the safest response.
            return false;
        }
    }

    void StopWatching()
    {
        Interlocked.Increment(ref _watchPending);
        CancelWatchDebounce();
        var watcher = _watcher;
        _watcher = null;
        _watchedPath = null;
        if (watcher is not null)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
            catch { }
        }
        if (Watching.Peek()) Watching.Value = false;
    }

    void DisposeWatcher()
    {
        DisposeLibraryWatchers();
        Interlocked.Increment(ref _watchPending);
        CancelWatchDebounce();
        var watcher = _watcher;
        _watcher = null;
        _watchedPath = null;
        if (watcher is not null)
        {
            try { watcher.EnableRaisingEvents = false; watcher.Dispose(); } catch { }
        }
        Watching.Value = false;
    }

    void CancelWatchDebounce()
    {
        var cts = _watchDebounce;
        _watchDebounce = null;
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
        cts.Dispose();
    }

    void ScheduleWatchRefresh()
    {
        if (_disposed) return;
        int pending = Interlocked.Increment(ref _watchPending);
        CancelWatchDebounce();
        var cts = new CancellationTokenSource();
        _watchDebounce = cts;
        _ = DebounceWatchAsync(pending, cts.Token);
    }

    async Task DebounceWatchAsync(int pending, CancellationToken ct)
    {
        try
        {
            await Task.Delay(320, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (_disposed || ct.IsCancellationRequested || pending != _watchPending) return;
        var dispatcher = _uiRoot?.Host?.Dispatcher ?? Reactive.CurrentThreadDispatcher ?? Reactive.DefaultDispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
            dispatcher.Post(() => { if (!_disposed && pending == _watchPending) _ = RefreshFromWatcherAsync(); });
        else
            _ = RefreshFromWatcherAsync();
    }

    /// <summary>
    /// Reloads the active folder after external changes without resetting filter, search, selection, preview
    /// overlays or dialogs. Called on the UI thread after a short debounce.
    /// </summary>
    async Task RefreshFromWatcherAsync()
    {
        if (_disposed || IsHome) return;
        if (_tasks.Count > 0 || Listing.Peek().Loading)
        {
            ScheduleWatchRefresh();
            return;
        }
        // CloseDialog schedules one more check so external edits made while a modal was open are not lost.
        if (Dialog.Peek() is not null) return;
        string path = ActiveTabModel.Location;
        if (Locations.IsHome(path) || !Directory.Exists(path)) return;
        if (!string.Equals(_watchedPath, path, StringComparison.OrdinalIgnoreCase)) return;

        int generation = ++_navGeneration;
        CancelLoad();
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var ct = cts.Token;
        DirectoryListing result;
        try
        {
            var options = BuildListOptions("");
            result = await RunOnUiAsync(() => DirectoryLister.List(path, options, ct), ct);
        }
        catch (OperationCanceledException) { return; }
        catch { return; }

        if (generation != _navGeneration || _disposed || IsHome) return;
        if (!string.Equals(ActiveTabModel.Location, path, StringComparison.OrdinalIgnoreCase)) return;
        if (!result.Success)
        {
            _listingCache.Invalidate(path);
            return;
        }

        _listingCache.Put(result.Path, result, BuildListOptions("").ShowHidden, DateTime.Now);
        bool searching = Search.Peek() is not null;
        var entries = searching ? result.AllEntries : FileSorter.Apply(result.AllEntries, BuildListOptions(Filter.Peek()));
        Listing.Value = new ListingState(result.Path, result.AllEntries, entries, result.HiddenCount, false, null, result.Elapsed, DateTime.Now);
        if (!searching) RefreshFileScrollWindow(_fileScrollController.OffsetY);

        if (!searching)
        {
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
        TabsVersion.Value++;
        SchedulePostUseMemoryTrim();
    }
}
