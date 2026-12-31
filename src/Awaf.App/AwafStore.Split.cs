using System.Globalization;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Identifies one of the two workspace panes in split view.</summary>
public enum PaneSide
{
    Primary,
    Secondary,
}

/// <summary>
/// Productized dual-pane / split view state: the secondary pane owns its own location, navigation history,
/// folder listing, selection and preview, while the primary tab keeps its full existing feature surface.
/// All split-specific fields and methods live here so AwafStore.cs stays focused on the primary workspace.
/// </summary>
public sealed partial class AwafStore
{
    WorkspaceTab? _secondaryTab;
    string _secondarySavedPath = "";
    readonly HashSet<string> _secondarySelected = new(StringComparer.OrdinalIgnoreCase);
    string _secondarySelectionAnchor = "";
    int _secondarySelectionAnchorIndex = -1;
    int _secondarySelectionCursorIndex = -1;
    string _secondaryLastClickPath = "";
    long _secondaryLastClickTick;
    CancellationTokenSource? _secondaryLoadCts;
    CancellationTokenSource? _secondaryPreviewCts;
    int _secondaryNavGeneration;
    int _secondaryPreviewGeneration;

    /// <summary>Whether the dual-pane split view is enabled (persisted in settings, default off).</summary>
    public State<bool> DualPaneEnabled { get; } = new(false);
    /// <summary>Which pane currently receives navigation/selection keyboard input and the shared preview pane.</summary>
    public State<PaneSide> ActivePane { get; } = new(PaneSide.Primary);
    /// <summary>Bumped when split state, active pane or secondary navigation/listing structure changes.</summary>
    public State<int> SplitVersion { get; } = new(0);
    /// <summary>Bumped when the secondary pane selection changes.</summary>
    public State<int> SecondarySelectionVersion { get; } = new(0);
    /// <summary>Independent folder listing for the secondary pane.</summary>
    public State<ListingState> SecondaryListing { get; } = new(ListingState.Empty(""));
    /// <summary>Independent preview target for the secondary pane selection.</summary>
    public State<PreviewTargetState> SecondaryPreview { get; } = new(new PreviewTargetState(null, false));

    public bool IsSplitEnabled => DualPaneEnabled.Peek();
    public bool IsSecondaryActive => DualPaneEnabled.Peek() && ActivePane.Peek() == PaneSide.Secondary;
    public WorkspaceTab SecondaryTabModel => SecondaryTab;
    public string SecondaryLocation => SecondaryTabModel.Location;
    public string SecondaryTitle
    {
        get
        {
            string location = SecondaryLocation;
            string name = PathUtil.GetDisplayName(location);
            return string.IsNullOrWhiteSpace(name) ? Awaf.Core.Loc.T("右侧窗格") : name;
        }
    }
    public bool SecondaryCanGoBack => SecondaryTabModel.History.CanGoBack;
    public bool SecondaryCanGoForward => SecondaryTabModel.History.CanGoForward;
    public bool SecondaryCanUp => SecondaryCanGoUp;
    public bool SecondaryCanGoUp
    {
        get
        {
            string location = SecondaryTabModel.Location;
            return Directory.Exists(location) && !PathUtil.IsDriveRoot(location);
        }
    }
    public IReadOnlyList<FileEntry> SecondaryRows => SecondaryListing.Peek().Entries;
    public int SecondarySelectionCount => _secondarySelected.Count;
    public bool IsSecondarySelected(string path) => _secondarySelected.Contains(path);
    public int ActivePaneSelectionCount => IsSecondaryActive ? _secondarySelected.Count : _selected.Count;
    public IReadOnlyList<FileEntry> ActivePaneRows => IsSecondaryActive ? SecondaryRows : CurrentRows;

    WorkspaceTab SecondaryTab => _secondaryTab ??= new WorkspaceTab(ResolveInitialSecondaryLocation());

    // ---- Settings snapshot hooks (called from AwafStore.ApplySettings / Persist) --------------------------

    void ApplyDualPaneSettings(AwafSettings s)
    {
        DualPaneEnabled.Value = s.DualPane;
        _secondarySavedPath = string.IsNullOrWhiteSpace(s.DualPaneSecondaryPath) ? "" : s.DualPaneSecondaryPath.Trim();
        ActivePane.Value = PaneSide.Primary;
    }

    void WriteDualPaneSettings(AwafSettings s)
    {
        s.DualPane = DualPaneEnabled.Peek();
        s.DualPaneSecondaryPath = _secondaryTab is { } tab && Directory.Exists(tab.Location) ? tab.Location : _secondarySavedPath;
    }

    string ResolveInitialSecondaryLocation()
    {
        if (!string.IsNullOrWhiteSpace(_secondarySavedPath))
        {
            try
            {
                string saved = PathUtil.NormalizeOrThrow(_secondarySavedPath);
                if (Directory.Exists(saved)) return saved;
            }
            catch { }
        }
        string current = CurrentFolder;
        if (!string.IsNullOrWhiteSpace(current) && Directory.Exists(current))
        {
            string? parent = Path.GetDirectoryName(current);
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
            {
                try { return PathUtil.NormalizeOrThrow(parent); } catch { }
            }
            try { return PathUtil.NormalizeOrThrow(current); } catch { }
        }
        string home = PathUtil.HomeDirectory;
        if (!string.IsNullOrWhiteSpace(home) && Directory.Exists(home))
        {
            try { return PathUtil.NormalizeOrThrow(home); } catch { }
        }
        string? root = Path.GetPathRoot(Environment.SystemDirectory);
        return string.IsNullOrEmpty(root) ? "C:\\" : root;
    }

    // ---- Toggle / active pane ------------------------------------------------------------------------------

    public void ToggleDualPane() => SetDualPaneEnabled(!DualPaneEnabled.Peek());

    public void SetDualPaneEnabled(bool enabled)
    {
        if (_disposed) return;
        if (DualPaneEnabled.Peek() == enabled)
        {
            if (enabled) _ = EnsureSecondaryLoadedAsync();
            return;
        }
        CancelDragInternal(suppressClick: false);
        CloseContextMenu();
        DualPaneEnabled.Value = enabled;
        ActivePane.Value = PaneSide.Primary;
        if (enabled)
        {
            _ = EnableSecondaryPaneAsync();
            Notify(Awaf.Core.Loc.T("已开启双窗格：右侧窗格可独立浏览文件夹，拖放文件可跨窗格移动。"), NoticeKind.Info);
        }
        else
        {
            CancelSecondaryPreview();
            SecondaryPreview.Value = new PreviewTargetState(null, false);
            Notify(Awaf.Core.Loc.T("已退出双窗格，返回单窗格视图。"), NoticeKind.Info);
        }
        SplitVersion.Value++;
        Persist();
        FocusListSoon();
    }

    public void ActivatePane(PaneSide side)
    {
        if (_disposed) return;
        if (side == PaneSide.Secondary && !DualPaneEnabled.Peek()) return;
        if (ActivePane.Peek() == side)
        {
            if (side == PaneSide.Secondary) EnsureSecondaryLoaded();
            return;
        }
        ActivePane.Value = side;
        SplitVersion.Value++;
        if (side == PaneSide.Secondary)
        {
            if (SecondaryListing.Peek().LoadedAt == DateTime.MinValue && !SecondaryListing.Peek().Loading)
                _ = EnsureSecondaryLoadedAsync();
            RefreshSecondaryPreviewForSelection();
        }
        else
        {
            RefreshPreviewForSelection();
        }
    }

    public void ToggleActivePane()
    {
        if (!DualPaneEnabled.Peek())
        {
            Notify(Awaf.Core.Loc.T("请先开启双窗格（Ctrl + \\ 或命令面板）。"), NoticeKind.Info);
            return;
        }
        ActivatePane(ActivePane.Peek() == PaneSide.Primary ? PaneSide.Secondary : PaneSide.Primary);
        FocusListSoon();
    }

    public string SplitPaneClass(PaneSide side)
    {
        string cls = side == PaneSide.Primary ? "split-pane pane-left" : "split-pane pane-right";
        if (DualPaneEnabled.Peek() && ActivePane.Peek() == side) cls += " is-active";
        return cls;
    }

    // ---- Secondary loading / navigation ----------------------------------------------------------------------

    public void EnsureSecondaryLoaded() => _ = EnsureSecondaryLoadedAsync();

    Task<bool> EnableSecondaryPaneAsync()
    {
        if (_secondaryTab is not null && SecondaryListing.Peek().LoadedAt != DateTime.MinValue)
            return SecondaryRefreshAsync();
        return EnsureSecondaryLoadedAsync();
    }

    Task<bool> EnsureSecondaryLoadedAsync()
    {
        if (_disposed) return Task.FromResult(false);
        var tab = SecondaryTab;
        var listing = SecondaryListing.Peek();
        if (listing.Loading) return Task.FromResult(false);
        if (listing.LoadedAt != DateTime.MinValue &&
            string.Equals(listing.Path, tab.Location, StringComparison.OrdinalIgnoreCase) &&
            listing.Success)
            return Task.FromResult(true);
        return NavigateSecondaryAsync(tab.Location, addToHistory: false, forceReload: true, notifyOnError: false);
    }

    public async Task<bool> NavigateSecondaryAsync(
        string location,
        bool addToHistory = true,
        bool forceReload = false,
        string? selectPath = null,
        bool notifyOnError = true)
    {
        if (_disposed) return false;
        if (string.IsNullOrWhiteSpace(location) || IsVirtualLocation(location))
        {
            if (notifyOnError) Notify(Awaf.Core.Loc.T("右侧窗格仅支持浏览真实文件夹。"), NoticeKind.Info);
            return false;
        }
        string loc;
        if (File.Exists(location) && !Directory.Exists(location))
        {
            selectPath ??= PathUtil.NormalizeOrThrow(location);
            location = Path.GetDirectoryName(selectPath) ?? "";
        }
        if (!PathUtil.TryNormalize(location, null, out loc, out string error))
        {
            if (notifyOnError) Notify(error, NoticeKind.Error);
            return false;
        }
        if (!Directory.Exists(loc) && !UncPath.IsServerRoot(loc))
        {
            if (notifyOnError) Notify(Awaf.Core.Loc.T($"找不到文件夹“{Path.GetFileName(loc)}”。"), NoticeKind.Error);
            return false;
        }
        var listing = SecondaryListing.Peek();
        if (_secondaryTab is { } existing)
        {
            if (addToHistory)
            {
                if (!forceReload && SameLocation(existing.Location, loc) && !listing.Loading &&
                    listing.LoadedAt != DateTime.MinValue && listing.Success)
                    return true;
                existing.History.Navigate(loc);
            }
            else if (!SameLocation(existing.History.Current, loc))
            {
                existing.History.Reset(loc);
            }
        }
        else
        {
            _secondaryTab = new WorkspaceTab(loc);
        }
        return await LoadSecondaryLocationAsync(loc, selectPath, forceReload).ConfigureAwait(true);
    }

    async Task<bool> LoadSecondaryLocationAsync(string location, string? selectPath, bool forceReload = false)
    {
        if (_disposed) return false;
        int generation = ++_secondaryNavGeneration;
        CancelSecondaryLoad();
        CancelDragInternal(suppressClick: false);
        CloseContextMenu();
        ShellIconService.ResetEvictionSuppression();
        string path = location;
        var options = new FileListOptions(ShowHidden.Peek(), Awaf.Core.SortColumn.Name, false, FoldersFirst.Peek(), "");
        if (forceReload) _listingCache.Invalidate(path);

        if (!forceReload && _listingCache.TryGet(path, options.ShowHidden, out ListingCacheEntry? cached, out bool fresh) && cached is not null)
        {
            DirectoryListing cachedListing = cached.Listing;
            var cachedEntries = FileSorter.Apply(cachedListing.AllEntries, options);
            _secondarySavedPath = cachedListing.Path;
            SecondaryListing.Value = new ListingState(cachedListing.Path, cachedListing.AllEntries, cachedEntries, cachedListing.HiddenCount, false, null, cachedListing.Elapsed, cached.LoadedAt);
            string? cachedSelected = null;
            if (!string.IsNullOrEmpty(selectPath))
            {
                foreach (var entry in cachedEntries)
                    if (string.Equals(entry.Path, selectPath, StringComparison.OrdinalIgnoreCase)) { cachedSelected = entry.Path; break; }
            }
            if (cachedSelected is null && cachedEntries.Count > 0) cachedSelected = cachedEntries[0].Path;
            _secondarySelected.Clear();
            if (cachedSelected is not null)
            {
                _secondarySelected.Add(cachedSelected);
                _secondarySelectionAnchor = cachedSelected;
                _secondarySelectionAnchorIndex = IndexOfRow(cachedEntries, cachedSelected);
                _secondarySelectionCursorIndex = _secondarySelectionAnchorIndex;
            }
            else
            {
                _secondarySelectionAnchor = "";
                _secondarySelectionAnchorIndex = -1;
                _secondarySelectionCursorIndex = _secondarySelectionAnchorIndex;
            }
            SecondarySelectionVersion.Value++;
            SplitVersion.Value++;
            RefreshSecondaryPreviewForSelection();
            Persist();
            if (!fresh)
            {
                var revalidateCts = new CancellationTokenSource();
                _secondaryLoadCts = revalidateCts;
                _ = RevalidateSecondaryCachedListingAsync(cachedListing.Path, generation, options, revalidateCts);
            }
            return true;
        }

        var cts = new CancellationTokenSource();
        _secondaryLoadCts = cts;
        var ct = cts.Token;
        SecondaryListing.Value = new ListingState(path, [], [], 0, true, null, TimeSpan.Zero, DateTime.MinValue);
        _secondarySelected.Clear();
        _secondarySelectionAnchor = "";
        _secondarySelectionAnchorIndex = -1;
        _secondarySelectionCursorIndex = _secondarySelectionAnchorIndex;
        CancelSecondaryPreview();
        SecondaryPreview.Value = new PreviewTargetState(null, false);
        SecondarySelectionVersion.Value++;
        SplitVersion.Value++;
        CancelFolderSizeRequests();

        DirectoryListing result;
        try
        {
            result = await RunOnUiAsync(() => DirectoryLister.List(path, options, ct), ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            if (generation != _secondaryNavGeneration || _disposed) return false;
            SecondaryListing.Value = new ListingState(path, [], [], 0, false, DirectoryLister.FriendlyError(ex), TimeSpan.Zero, DateTime.Now);
            SplitVersion.Value++;
            return false;
        }
        if (generation != _secondaryNavGeneration || _disposed) return false;
        if (!result.Success)
        {
            SecondaryListing.Value = new ListingState(result.Path, [], [], result.HiddenCount, false, result.Error, result.Elapsed, DateTime.Now);
            SplitVersion.Value++;
            return false;
        }

        _secondarySavedPath = result.Path;
        _listingCache.Put(result.Path, result, options.ShowHidden, DateTime.Now);
        SecondaryListing.Value = new ListingState(result.Path, result.AllEntries, result.Entries, result.HiddenCount, false, null, result.Elapsed, DateTime.Now);
        string? selected = null;
        if (!string.IsNullOrEmpty(selectPath))
        {
            foreach (var entry in result.Entries)
                if (string.Equals(entry.Path, selectPath, StringComparison.OrdinalIgnoreCase)) { selected = entry.Path; break; }
        }
        if (selected is null && result.Entries.Count > 0) selected = result.Entries[0].Path;
        _secondarySelected.Clear();
        if (selected is not null)
        {
            _secondarySelected.Add(selected);
            _secondarySelectionAnchor = selected;
            _secondarySelectionAnchorIndex = IndexOfRow(result.Entries, selected);
            _secondarySelectionCursorIndex = _secondarySelectionAnchorIndex;
        }
        else
        {
            _secondarySelectionAnchor = "";
            _secondarySelectionAnchorIndex = -1;
            _secondarySelectionCursorIndex = _secondarySelectionAnchorIndex;
        }
        SecondarySelectionVersion.Value++;
        SplitVersion.Value++;
        RefreshSecondaryPreviewForSelection();
        Persist();
        return true;
    }

    public async Task SecondaryGoBackAsync()
    {
        var tab = SecondaryTab;
        if (!tab.History.GoBack(out string location)) return;
        await LoadSecondaryLocationAsync(location, null).ConfigureAwait(true);
    }

    public async Task SecondaryGoForwardAsync()
    {
        var tab = SecondaryTab;
        if (!tab.History.GoForward(out string location)) return;
        await LoadSecondaryLocationAsync(location, null).ConfigureAwait(true);
    }

    public async Task SecondaryNavigateUpAsync()
    {
        var tab = SecondaryTab;
        string current = tab.Location;
        if (string.IsNullOrWhiteSpace(current) || !Directory.Exists(current) || PathUtil.IsDriveRoot(current)) return;
        string parent = PathUtil.GetParent(current);
        if (!string.IsNullOrEmpty(parent) && !SameLocation(parent, current))
            await NavigateSecondaryAsync(parent, addToHistory: true).ConfigureAwait(true);
    }

    public Task<bool> SecondaryRefreshAsync()
    {
        InvalidateFolderSizes();
        var selected = SecondarySelectedEntries();
        string? select = selected.Count == 1 ? selected[0].Path : null;
        return NavigateSecondaryAsync(SecondaryTab.Location, addToHistory: false, forceReload: true, selectPath: select, notifyOnError: false);
    }

    public async Task<bool> RefreshSecondarySelectingAsync(string? selectPath)
    {
        InvalidateFolderSizes();
        return await NavigateSecondaryAsync(SecondaryTab.Location, addToHistory: false, forceReload: true, selectPath: selectPath, notifyOnError: false).ConfigureAwait(true);
    }

    /// <summary>Refreshes the secondary pane after primary-driven mutations (rename/delete/paste/undo) when it is loaded.</summary>
    async Task RefreshSecondaryIfLoadedAsync(string? selectPath = null)
    {
        if (_disposed || _secondaryTab is null) return;
        var listing = SecondaryListing.Peek();
        if (listing.LoadedAt == DateTime.MinValue || listing.Loading) return;
        if (!Directory.Exists(_secondaryTab.Location)) return;
        await NavigateSecondaryAsync(_secondaryTab.Location, addToHistory: false, forceReload: true, selectPath: selectPath, notifyOnError: false).ConfigureAwait(true);
    }

    /// <summary>Refreshes the secondary pane when a cross-pane drop moved/copied entries into or out of its folder.</summary>
    async Task RefreshSecondaryAfterDropAsync(string? select, string targetDir, bool copy, string[] sources)
    {
        if (_disposed || _secondaryTab is null) return;
        var listing = SecondaryListing.Peek();
        if (listing.LoadedAt == DateTime.MinValue) return;
        string current = _secondaryTab.Location;
        bool targetIsSecondary = SameNormalizedPath(current, targetDir);
        bool sourceInSecondary = false;
        if (!targetIsSecondary && !copy)
        {
            foreach (string source in sources)
            {
                if (SameNormalizedPath(Path.GetDirectoryName(source) ?? "", current)) { sourceInSecondary = true; break; }
            }
        }
        if (targetIsSecondary || sourceInSecondary)
            await NavigateSecondaryAsync(current, addToHistory: false, forceReload: true, selectPath: targetIsSecondary ? select : null, notifyOnError: false).ConfigureAwait(true);
    }

    void CancelSecondaryLoad()
    {
        var cts = _secondaryLoadCts;
        _secondaryLoadCts = null;
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
        cts.Dispose();
    }

    void DisposeSplit()
    {
        _secondaryNavGeneration++;
        _secondaryPreviewGeneration++;
        CancelSecondaryLoad();
        CancelSecondaryPreview();
        _secondarySelected.Clear();
        SecondaryListing.Value = ListingState.Empty("");
        SecondaryPreview.Value = new PreviewTargetState(null, false);
        DualPaneEnabled.Value = false;
        ActivePane.Value = PaneSide.Primary;
    }

    public async Task OpenSecondaryEntryAsync(FileEntry entry)
    {
        if (_disposed) return;
        if (Locations.TryParseRecycleItemLocation(entry.Path, out _)) return;
        if (entry.IsDirectory)
        {
            await NavigateSecondaryAsync(entry.Path).ConfigureAwait(true);
            return;
        }
        await OpenFileWithShellAsync(entry.Path).ConfigureAwait(true);
    }

    // ---- Secondary selection ----------------------------------------------------------------------------------

    public IReadOnlyList<FileEntry> SecondarySelectedEntries()
    {
        if (_secondarySelected.Count == 0) return [];
        var rows = SecondaryRows;
        var result = new List<FileEntry>(_secondarySelected.Count);
        foreach (var entry in rows)
            if (_secondarySelected.Contains(entry.Path)) result.Add(entry);
        return result;
    }

    public bool SelectSecondaryPath(string path)
    {
        var rows = SecondaryRows;
        int index = IndexOfRow(rows, path);
        if (index < 0) return false;
        SelectSecondarySingle(rows[index].Path, index);
        return true;
    }

    public bool HandleSecondaryRowClick(FileEntry entry, int index, KeyModifiers mods)
    {
        if (ConsumeDragClickSuppression()) return false;
        ActivatePane(PaneSide.Secondary);
        bool ctrl = (mods & KeyModifiers.Control) != 0;
        bool shift = (mods & KeyModifiers.Shift) != 0;
        long now = Environment.TickCount64;
        bool isDouble = !ctrl && !shift && _secondaryLastClickPath.Length > 0 &&
            string.Equals(_secondaryLastClickPath, entry.Path, StringComparison.OrdinalIgnoreCase) &&
            now - _secondaryLastClickTick < 430;
        _secondaryLastClickTick = now;
        _secondaryLastClickPath = entry.Path;

        if (ctrl) ToggleSecondarySelection(entry.Path, index);
        else if (shift) SelectSecondaryRange(index);
        else if (!isDouble) SelectSecondarySingle(entry.Path, index);

        if (isDouble) return true;
        return SingleClickOpen.Peek() && !ctrl && !shift;
    }

    public void SelectSecondarySingle(string path, int index = -1)
    {
        _secondarySelected.Clear();
        _secondarySelected.Add(path);
        _secondarySelectionAnchor = path;
        _secondarySelectionAnchorIndex = index >= 0 ? index : IndexOfRow(SecondaryRows, path);
        _secondarySelectionCursorIndex = _secondarySelectionAnchorIndex;
        OnSecondarySelectionChanged();
    }

    void ToggleSecondarySelection(string path, int index)
    {
        if (!_secondarySelected.Remove(path)) _secondarySelected.Add(path);
        _secondarySelectionAnchor = path;
        _secondarySelectionAnchorIndex = index;
        _secondarySelectionCursorIndex = index;
        OnSecondarySelectionChanged();
    }

    void SelectSecondaryRange(int index)
    {
        var rows = SecondaryRows;
        if (rows.Count == 0 || index < 0 || index >= rows.Count) return;
        int anchor = _secondarySelectionAnchorIndex;
        if (anchor < 0 || anchor >= rows.Count) anchor = index;
        _secondarySelected.Clear();
        int from = Math.Min(anchor, index);
        int to = Math.Max(anchor, index);
        for (int i = from; i <= to; i++) _secondarySelected.Add(rows[i].Path);
        _secondarySelectionCursorIndex = index;
        OnSecondarySelectionChanged();
    }

    public void SelectSecondaryAll()
    {
        var rows = SecondaryRows;
        _secondarySelected.Clear();
        foreach (var entry in rows) _secondarySelected.Add(entry.Path);
        if (rows.Count > 0)
        {
            _secondarySelectionAnchor = rows[0].Path;
            _secondarySelectionAnchorIndex = 0;
            _secondarySelectionCursorIndex = rows.Count - 1;
        }
        OnSecondarySelectionChanged();
    }

    public void ClearSecondarySelection()
    {
        if (_secondarySelected.Count == 0) return;
        ClearSecondarySelectionInternal();
    }

    void ClearSecondarySelectionInternal()
    {
        _secondarySelected.Clear();
        _secondarySelectionAnchor = "";
        _secondarySelectionAnchorIndex = -1;
        _secondarySelectionCursorIndex = -1;
        SecondarySelectionVersion.Value++;
        SplitVersion.Value++;
        CancelSecondaryPreview();
        SecondaryPreview.Value = new PreviewTargetState(null, false);
    }

    void OnSecondarySelectionChanged()
    {
        SecondarySelectionVersion.Value++;
        SplitVersion.Value++;
        RefreshSecondaryPreviewForSelection();
    }

    void MoveSecondarySelectionBy(int delta, bool extendRange)
    {
        var rows = SecondaryRows;
        if (rows.Count == 0) return;
        ActivatePane(PaneSide.Secondary);
        int current = _secondarySelectionCursorIndex >= 0 && _secondarySelectionCursorIndex < rows.Count
            ? _secondarySelectionCursorIndex
            : _secondarySelectionAnchorIndex;
        if (current < 0 || current >= rows.Count || _secondarySelected.Count == 0)
            current = delta >= 0 ? 0 : rows.Count - 1;
        else
            current = Math.Clamp(current + delta, 0, rows.Count - 1);
        ApplySecondarySelectionAt(rows, current, extendRange);
    }

    void MoveSecondarySelectionTo(int index, bool extendRange)
    {
        var rows = SecondaryRows;
        if (rows.Count == 0) return;
        ActivatePane(PaneSide.Secondary);
        int target = Math.Clamp(index, 0, rows.Count - 1);
        ApplySecondarySelectionAt(rows, target, extendRange);
    }

    void ApplySecondarySelectionAt(IReadOnlyList<FileEntry> rows, int index, bool extendRange)
    {
        if (!extendRange)
        {
            SelectSecondarySingle(rows[index].Path, index);
            return;
        }
        if (_secondarySelectionAnchorIndex < 0 || _secondarySelectionAnchorIndex >= rows.Count)
        {
            _secondarySelectionAnchorIndex = index;
            _secondarySelectionCursorIndex = _secondarySelectionAnchorIndex;
            _secondarySelectionAnchor = rows[index].Path;
        }
        int anchor = _secondarySelectionAnchorIndex;
        _secondarySelected.Clear();
        int from = Math.Min(anchor, index), to = Math.Max(anchor, index);
        for (int i = from; i <= to; i++) _secondarySelected.Add(rows[i].Path);
        _secondarySelectionCursorIndex = index;
        OnSecondarySelectionChanged();
    }

    // ---- Secondary preview ------------------------------------------------------------------------------------

    void RefreshSecondaryPreviewForSelection()
    {
        if (!DualPaneEnabled.Peek())
        {
            CancelSecondaryPreview();
            SecondaryPreview.Value = new PreviewTargetState(null, false);
            return;
        }
        if (_secondarySelected.Count != 1 || !ShowPreview.Peek())
        {
            CancelSecondaryPreview();
            SecondaryPreview.Value = new PreviewTargetState(null, false);
            return;
        }
        var selected = SecondarySelectedEntries();
        if (selected.Count != 1)
        {
            CancelSecondaryPreview();
            SecondaryPreview.Value = new PreviewTargetState(null, false);
            return;
        }
        _ = LoadSecondaryPreviewAsync(selected[0].Path);
    }

    void SyncSecondaryPreviewVisibility()
    {
        if (ShowPreview.Peek()) RefreshSecondaryPreviewForSelection();
        else
        {
            CancelSecondaryPreview();
            SecondaryPreview.Value = new PreviewTargetState(null, false);
        }
    }

    void CancelSecondaryPreview()
    {
        _secondaryPreviewGeneration++;
        var cts = _secondaryPreviewCts;
        _secondaryPreviewCts = null;
        if (cts is not null) { try { cts.Cancel(); } catch { } cts.Dispose(); }
    }

    async Task LoadSecondaryPreviewAsync(string path)
    {
        CancelSecondaryPreview();
        int generation = _secondaryPreviewGeneration;
        var cts = new CancellationTokenSource();
        _secondaryPreviewCts = cts;
        SecondaryPreview.Value = new PreviewTargetState(null, true, path);
        PreviewData? data = null;
        try
        {
            data = await ResolvePreviewDataAsync(path, null, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            data = new PreviewData(path, Path.GetFileName(path), PreviewKind.Error, FileKind.Other, 0, DateTime.MinValue, DateTime.MinValue, Message: ex.Message);
        }
        if (generation != _secondaryPreviewGeneration || _disposed) return;
        SecondaryPreview.Value = new PreviewTargetState(data, false, path);
    }

    // ---- Context menus ----------------------------------------------------------------------------------------

    public void OpenSecondaryRowContextMenu(FileEntry entry, double x, double y)
    {
        if (_disposed) return;
        ActivatePane(PaneSide.Secondary);
        if (!_secondarySelected.Contains(entry.Path))
        {
            int index = IndexOfRow(SecondaryRows, entry.Path);
            SelectSecondarySingle(entry.Path, index);
        }
        var targets = SecondarySelectedEntries();
        if (targets.Count == 0) targets = [entry];
        if (TabMenu.Peek() is not null) TabMenu.Value = null;
        ContextMenu.Value = new ContextMenuState(x, y, entry, targets, false, Pane: PaneSide.Secondary);
        ShowContextMenuPopup();
    }

    public void OpenSecondaryBackgroundContextMenu(double x, double y)
    {
        if (_disposed) return;
        ActivatePane(PaneSide.Secondary);
        if (TabMenu.Peek() is not null) TabMenu.Value = null;
        ContextMenu.Value = new ContextMenuState(x, y, null, [], true, Pane: PaneSide.Secondary);
        ShowContextMenuPopup();
    }

    // ---- Secondary-pane command routing -----------------------------------------------------------------------

    public void CopySecondarySelection(bool cut)
    {
        var selected = SecondarySelectedEntries();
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

    public void DeleteSecondarySelection(bool permanent)
    {
        var targets = SecondarySelectedEntries();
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

    public void PromptRenameSecondary()
    {
        var selected = SecondarySelectedEntries();
        if (selected.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("请选择要重命名的项目。"), NoticeKind.Info);
            return;
        }
        if (selected.Count > 1)
        {
            Notify(Awaf.Core.Loc.T("右侧窗格暂支持单个项目重命名；请只选择一个项目。"), NoticeKind.Info);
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
        OpenPrompt(Awaf.Core.Loc.T("重命名（右侧窗格）"), Awaf.Core.Loc.T("输入新的名称"), oldName, Awaf.Core.Loc.T("重命名"), async value =>
        {
            string newName = (value ?? "").Trim();
            if (string.Equals(newName, oldName, StringComparison.Ordinal)) { CloseDialog(); return; }
            if (!FileNameValidator.TryValidate(newName, out string error)) { Notify(error, NoticeKind.Error); return; }
            var result = await AwaitOnUiAsync(_ops.RenameAsync(oldPath, newName)).ConfigureAwait(true);
            if (!result.Succeeded) { Notify(result.Errors[0], NoticeKind.Error); return; }
            string newPath = result.Items.Count > 0 ? result.Items[0].Destination : Path.Combine(parent, newName);
            CloseDialog();
            await RefreshPrimarySelectingAsync(newPath).ConfigureAwait(true);
            await RefreshSecondarySelectingAsync(newPath).ConfigureAwait(true);
            PushUndo(new UndoEntry(Awaf.Core.Loc.T("重命名 ") + oldName, () => UndoRenameAsync(newPath, oldName, oldPath))
            {
                Kind = OperationKind.Rename,
                Detail = oldName + " → " + newName,
                Redo = () => RedoRenameAsync(oldPath, newName, newPath),
            });
            Notify(Awaf.Core.Loc.T("已重命名"), NoticeKind.Success, Awaf.Core.Loc.T("撤销"), () => _ = UndoAsync());
        }, Awaf.Core.Loc.T("输入新名称"));
    }

    public void PromptNewFolderSecondary()
    {
        if (!TryGetSecondaryMutationFolder(out string parent)) return;
        string initial = UniqueName(parent, Awaf.Core.Loc.T("新建文件夹"), "");
        OpenPrompt(Awaf.Core.Loc.T("新建文件夹（右侧窗格）"), Awaf.Core.Loc.T("输入文件夹名称"), initial, Awaf.Core.Loc.T("创建"), async value =>
        {
            string name = (value ?? "").Trim();
            if (!FileNameValidator.TryValidateFolderName(name, out string error)) { Notify(error, NoticeKind.Error); return; }
            var result = await AwaitOnUiAsync(_ops.CreateFolderAsync(parent, name)).ConfigureAwait(true);
            if (!result.Succeeded) { Notify(result.Errors[0], NoticeKind.Error); return; }
            string created = result.Items[0].Destination;
            CloseDialog();
            await RefreshPrimarySelectingAsync(null).ConfigureAwait(true);
            await RefreshSecondarySelectingAsync(created).ConfigureAwait(true);
            PushUndo(new UndoEntry(Awaf.Core.Loc.T("新建文件夹"), () => UndoDeleteCreatedAsync([created]))
            {
                Kind = OperationKind.NewFolder,
                Detail = created,
                Redo = () => RedoCreateAsync(parent, name, isDirectory: true, created),
            });
            Notify(Awaf.Core.Loc.T("已创建文件夹"), NoticeKind.Success, Awaf.Core.Loc.T("撤销"), () => _ = UndoAsync());
        }, Awaf.Core.Loc.T("例如：项目资料"));
    }

    public void PromptNewFileSecondary()
    {
        if (!TryGetSecondaryMutationFolder(out string parent)) return;
        string initial = UniqueName(parent, Awaf.Core.Loc.T("新建文本文档"), ".txt");
        OpenPrompt(Awaf.Core.Loc.T("新建文件（右侧窗格）"), Awaf.Core.Loc.T("输入文件名（含扩展名）"), initial, Awaf.Core.Loc.T("创建"), async value =>
        {
            string name = (value ?? "").Trim();
            if (!FileNameValidator.TryValidate(name, out string error)) { Notify(error, NoticeKind.Error); return; }
            var result = await AwaitOnUiAsync(_ops.CreateFileAsync(parent, name)).ConfigureAwait(true);
            if (!result.Succeeded) { Notify(result.Errors[0], NoticeKind.Error); return; }
            string created = result.Items[0].Destination;
            CloseDialog();
            await RefreshPrimarySelectingAsync(null).ConfigureAwait(true);
            await RefreshSecondarySelectingAsync(created).ConfigureAwait(true);
            PushUndo(new UndoEntry(Awaf.Core.Loc.T("新建文件"), () => UndoDeleteCreatedAsync([created]))
            {
                Kind = OperationKind.NewFile,
                Detail = created,
                Redo = () => RedoCreateAsync(parent, name, isDirectory: false, created),
            });
            Notify(Awaf.Core.Loc.T("已创建文件"), NoticeKind.Success, Awaf.Core.Loc.T("撤销"), () => _ = UndoAsync());
        }, Awaf.Core.Loc.T("例如：笔记.md"));
    }

    bool TryGetSecondaryMutationFolder(out string folder)
    {
        folder = SecondaryTab.Location;
        if (!DualPaneEnabled.Peek() || string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            Notify(Awaf.Core.Loc.T("右侧窗格当前没有可用的真实文件夹。"), NoticeKind.Info);
            return false;
        }
        return true;
    }

    public void MirrorActivePaneToOther()
    {
        if (!DualPaneEnabled.Peek())
        {
            Notify(Awaf.Core.Loc.T("请先开启双窗格（Ctrl + \\ 或命令面板）。"), NoticeKind.Info);
            return;
        }
        if (ActivePane.Peek() == PaneSide.Primary)
        {
            if (string.IsNullOrEmpty(CurrentFolder) || IsVirtualLocation(CurrentFolder))
            {
                Notify(Awaf.Core.Loc.T("当前窗格不是真实文件夹，无法在右侧窗格打开。"), NoticeKind.Info);
                return;
            }
            _ = NavigateSecondaryAsync(CurrentFolder).ConfigureAwait(true);
        }
        else
        {
            if (!Directory.Exists(SecondaryLocation)) return;
            ActivatePane(PaneSide.Primary);
            _ = NavigateAsync(SecondaryLocation).ConfigureAwait(true);
        }
    }

    // ---- Active-pane helpers shared by primary command/keymap paths ------------------------------------------

    IReadOnlyList<FileEntry> ActivePaneSelectedEntries() => IsSecondaryActive ? SecondarySelectedEntries() : SelectedEntries();

    void SelectActivePaneSingle(string path, int index = -1)
    {
        if (IsSecondaryActive) SelectSecondarySingle(path, index);
        else SelectSingle(path, index);
    }

    void ClearActivePaneSelection()
    {
        if (IsSecondaryActive) ClearSecondarySelection();
        else ClearSelection();
    }

    async Task OpenActivePaneEntryAsync(FileEntry entry)
    {
        if (IsSecondaryActive) await OpenSecondaryEntryAsync(entry).ConfigureAwait(true);
        else await OpenEntryAsync(entry).ConfigureAwait(true);
    }

    public string BackgroundDropClassFor(PaneSide side)
    {
        var drag = _entryDrag;
        if (drag is null || drag.HoverKind != EntryDragHover.Background || drag.HoverBackgroundPane != side) return "";
        return drag.TargetKind == DragTargetKind.Background ? " is-drop-target" : " is-drop-invalid";
    }
}
