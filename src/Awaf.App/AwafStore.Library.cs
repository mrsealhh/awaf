using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Customizable aggregated library views (下载 / 文档 / 图片 / 音乐 / 视频): settings mutations,
/// virtual-location loading, live reload, watchers and origin hints for the aggregated rows.
/// </summary>
public sealed partial class AwafStore
{
    readonly List<LibraryCollection> _libraries = [];
    readonly Dictionary<string, string> _libraryDrafts = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> _libraryOrigins = new(StringComparer.OrdinalIgnoreCase);
    FileSystemWatcher[] _libraryWatchers = [];
    CancellationTokenSource? _libraryWatchDebounce;
    int _libraryWatchPending;

    /// <summary>Bumps whenever the persisted library definitions change (enabled/sources/reset).</summary>
    public State<int> LibraryVersion { get; } = new(0);
    /// <summary>Bumps when the "add source folder" text drafts change.</summary>
    public State<int> LibraryDraftVersion { get; } = new(0);
    /// <summary>Snapshot of the currently open aggregated library (null outside a library view or while leaving).</summary>
    public State<Awaf.Core.LibraryListing?> LibraryListing { get; } = new((Awaf.Core.LibraryListing?)null);

    internal bool HasActiveLibraryWatchers => _libraryWatchers.Length > 0;
    internal int LibraryOriginEntryCount => _libraryOrigins.Count;
    internal int LibraryWatchPendingVersion => Volatile.Read(ref _libraryWatchPending);

    /// <summary>Stable id of the active aggregated library (downloads, documents, ...), or null outside library views.</summary>
    public string? ActiveLibraryId =>
        Locations.TryGetLibraryId(ActiveTabModel.Location, out string id) ? LibraryCatalog.NormalizeId(id) : null;

    public bool IsLibraryView => ActiveLibraryId is not null;

    /// <summary>Deep-copied snapshot of all library definitions in user order (always the five built-in categories).</summary>
    public IReadOnlyList<LibraryCollection> LibraryCollections =>
        _libraries.Select(c => c.Clone()).ToArray();

    /// <summary>Returns a copy of one library definition, or null for an unknown id.</summary>
    public LibraryCollection? GetLibrary(string id)
    {
        var existing = FindLibrary(id);
        return existing?.Clone();
    }

    LibraryCollection? FindLibrary(string? id)
    {
        string normalized = LibraryCatalog.NormalizeId(id);
        for (int i = 0; i < _libraries.Count; i++)
            if (string.Equals(_libraries[i].Id, normalized, StringComparison.OrdinalIgnoreCase)) return _libraries[i];
        return null;
    }

    void ApplyLibrarySettings(AwafSettings settings)
    {
        // AwafSettings from SettingsStore.Load (Normalize) and new AwafSettings() defaults are already normalized and
        // validated; clone once so store mutations never alias the caller's lists.
        _libraries.Clear();
        _libraries.AddRange(LibraryCatalog.CloneCollections(settings.Libraries));
        _libraryDrafts.Clear();
    }

    List<LibraryCollection> SnapshotLibraries() => LibraryCatalog.CloneCollections(_libraries);

    void BumpLibraries()
    {
        LibraryVersion.Value++;
        SidebarVersion.Value++;
        LibraryDraftVersion.Value++;
    }

    public string LibraryInput(string id) =>
        _libraryDrafts.TryGetValue(LibraryCatalog.NormalizeId(id), out string? value) ? value : "";

    public void SetLibraryDraft(string id, string value)
    {
        string normalized = LibraryCatalog.NormalizeId(id);
        if (!LibraryCatalog.IsKnown(normalized)) return;
        _libraryDrafts[normalized] = value ?? "";
        LibraryDraftVersion.Value++;
    }

    // ---- Settings mutations -----------------------------------------------------------------------------

    /// <summary>Enables or disables a library category. Disabling the currently open category returns to Home.</summary>
    public bool SetLibraryEnabled(string id, bool enabled)
    {
        var collection = FindLibrary(id);
        if (collection is null || collection.Enabled == enabled) return false;
        collection.Enabled = enabled;
        BumpLibraries();
        Persist();
        string libraryName = Awaf.Core.LibraryCatalog.DisplayName(collection);
        Notify(enabled ? Awaf.Core.Loc.T($"已启用「{libraryName}」聚合分类。") : Awaf.Core.Loc.T($"已关闭「{libraryName}」聚合分类。"), NoticeKind.Info);
        if (string.Equals(ActiveLibraryId, collection.Id, StringComparison.OrdinalIgnoreCase))
        {
            if (!enabled)
            {
                ActiveTabModel.History.Reset(Locations.Home);
                _ = NavigateAsync(Locations.Home, addToHistory: false);
            }
            else _ = ReloadLibraryAsync();
        }
        return true;
    }

    public bool AddLibraryDirectory(string id, string path) => AddLibraryDirectory(id, path, out _);

    /// <summary>Validates and adds an existing folder to a library's source list, persisting and live-refreshing.</summary>
    public bool AddLibraryDirectory(string id, string path, out string error)
    {
        error = "";
        var collection = FindLibrary(id);
        if (collection is null)
        {
            error = Awaf.Core.Loc.T("未知的聚合分类。");
            Notify(error, NoticeKind.Warning);
            return false;
        }
        if (!LibraryCatalog.TryNormalizeSource(path, out string normalized, out string formatError))
        {
            error = formatError;
            Notify(error, NoticeKind.Warning);
            return false;
        }
        if (!Directory.Exists(normalized))
        {
            error = Awaf.Core.Loc.T($"文件夹不存在：{normalized}");
            Notify(error, NoticeKind.Error);
            return false;
        }
        if (collection.Directories.Any(d => string.Equals(d, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            error = Awaf.Core.Loc.T("该文件夹已在来源列表中。");
            Notify(error, NoticeKind.Warning);
            return false;
        }
        if (collection.Directories.Count >= LibraryCatalog.MaxSourcesPerLibrary)
        {
            error = Awaf.Core.Loc.T($"每个聚合分类最多添加 {LibraryCatalog.MaxSourcesPerLibrary} 个来源文件夹。");
            Notify(error, NoticeKind.Warning);
            return false;
        }
        collection.Directories.Add(normalized);
        _libraryDrafts[collection.Id] = "";
        BumpLibraries();
        Persist();
        Notify(Awaf.Core.Loc.T($"已为「{collection.Name}」添加来源文件夹。"), NoticeKind.Success);
        if (string.Equals(ActiveLibraryId, collection.Id, StringComparison.OrdinalIgnoreCase)) _ = ReloadLibraryAsync();
        return true;
    }

    public bool RemoveLibraryDirectory(string id, string path)
    {
        var collection = FindLibrary(id);
        if (collection is null) return false;
        string normalized = path ?? "";
        if (PathUtil.TryNormalize(path, null, out string full, out _)) normalized = full;
        int index = collection.Directories.FindIndex(d =>
            string.Equals(d, normalized, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(d, path, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            Notify(Awaf.Core.Loc.T("来源列表中没有找到该文件夹。"), NoticeKind.Warning);
            return false;
        }
        return RemoveLibraryDirectoryAt(id, index);
    }

    public bool RemoveLibraryDirectoryAt(string id, int index)
    {
        var collection = FindLibrary(id);
        if (collection is null || index < 0 || index >= collection.Directories.Count) return false;
        string removed = collection.Directories[index];
        collection.Directories.RemoveAt(index);
        BumpLibraries();
        Persist();
        Notify(Awaf.Core.Loc.T($"已从「{collection.Name}」移除来源文件夹：{PathUtil.GetDisplayName(removed)}"), NoticeKind.Info);
        if (string.Equals(ActiveLibraryId, collection.Id, StringComparison.OrdinalIgnoreCase)) _ = ReloadLibraryAsync();
        return true;
    }

    /// <summary>Restores one category (name, enabled state and default known-folder sources) to its defaults.</summary>
    public bool ResetLibrary(string id)
    {
        string normalized = LibraryCatalog.NormalizeId(id);
        int index = _libraries.FindIndex(c => string.Equals(c.Id, normalized, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        _libraries[index] = LibraryCatalog.CreateDefault(normalized);
        _libraryDrafts[normalized] = "";
        BumpLibraries();
        Persist();
        Notify(Awaf.Core.Loc.T($"已恢复「{_libraries[index].Name}」的默认聚合来源。"), NoticeKind.Success);
        if (string.Equals(ActiveLibraryId, normalized, StringComparison.OrdinalIgnoreCase)) _ = ReloadLibraryAsync();
        return true;
    }

    /// <summary>Restores all five categories to their default Windows known-folder sources and enabled state.</summary>
    public void ResetAllLibraries()
    {
        _libraries.Clear();
        _libraries.AddRange(LibraryCatalog.CreateDefaults());
        _libraryDrafts.Clear();
        BumpLibraries();
        Persist();
        Notify(Awaf.Core.Loc.T("已恢复全部聚合分类的默认来源。"), NoticeKind.Success);
        if (ActiveLibraryId is not null) _ = ReloadLibraryAsync();
    }

    // ---- Opening & loading ------------------------------------------------------------------------------

    /// <summary>Opens an aggregated library view in the current tab (records navigation history).</summary>
    public async Task<bool> OpenLibrary(string id)
    {
        string normalized = LibraryCatalog.NormalizeId(id);
        var collection = FindLibrary(normalized);
        if (collection is null)
        {
            Notify(Awaf.Core.Loc.T("未知的聚合分类。"), NoticeKind.Warning);
            return false;
        }
        if (!collection.Enabled)
        {
            Notify(Awaf.Core.Loc.T($"聚合分类「{Awaf.Core.LibraryCatalog.DisplayName(collection)}」已关闭，可在 设置 → 聚合目录 中重新启用。"), NoticeKind.Info);
            return false;
        }
        return await NavigateAsync(Locations.LibraryLocation(normalized)).ConfigureAwait(true);
    }

    async Task<bool> LoadLibraryAsync(string id, string? selectPath = null)
    {
        if (_disposed) return false;
        string normalized = LibraryCatalog.NormalizeId(id);
        var collection = FindLibrary(normalized);
        if (collection is null || !collection.Enabled)
        {
            // A restored/history tab may point at a category that was disabled or removed since: fall back to Home.
            Notify(collection is null
                ? Awaf.Core.Loc.T("未知的聚合分类。")
                : Awaf.Core.Loc.T($"聚合分类「{collection.Name}」已关闭，可在 设置 → 聚合目录 中重新启用。"), NoticeKind.Info);
            var tab = ActiveTabModel;
            tab.History.Reset(Locations.Home);
            _navGeneration++;
            CancelLoad();
            UpdateWatcher(null);
            StopLibraryWatchers();
            CancelPreview();
            Preview.Value = new PreviewTargetState(null, false);
            LibraryListing.Value = null;
            _libraryOrigins.Clear();
            AddressEditing.Value = false;
            Listing.Value = ListingState.Empty(Locations.Home);
            ResetFileScrollWindow();
            TabsVersion.Value++;
            SidebarVersion.Value++;
            Persist();
            return false;
        }

        int generation = ++_navGeneration;
        CancelLoad();
        UpdateWatcher(null);
        StopLibraryWatchers();
        CancelPreview();
        Preview.Value = new PreviewTargetState(null, false);
        AddressEditing.Value = false;
        if (ViewMode.Peek() == Awaf.App.ViewMode.Columns)
        {
            ViewMode.Value = Awaf.App.ViewMode.Details;
            ResetColumnPanes();
        }

        string location = Locations.LibraryLocation(normalized);
        var snapshot = collection.Clone();
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var ct = cts.Token;
        Listing.Value = new ListingState(location, [], [], 0, true, null, TimeSpan.Zero, DateTime.MinValue);
        ResetFileScrollWindow();
        LibraryListing.Value = Awaf.Core.LibraryListing.LoadingState(normalized, location, snapshot.Name, snapshot.Directories.ToArray());
        LibraryVersion.Value++;
        TabsVersion.Value++;

        LibraryAggregateResult result;
        try
        {
            bool includeHidden = ShowHidden.Peek();
            result = await RunOnUiAsync(() => LibraryAggregator.Aggregate(snapshot, includeHidden, ct), ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            if (generation != _navGeneration || _disposed) return false;
            string message = DirectoryLister.FriendlyError(ex);
            Listing.Value = new ListingState(location, [], [], 0, false, message, TimeSpan.Zero, DateTime.Now);
            ResetFileScrollWindow();
            LibraryListing.Value = Awaf.Core.LibraryListing.ErrorState(normalized, location, snapshot.Name, snapshot.Directories.ToArray(), message);
            LibraryVersion.Value++;
            TabsVersion.Value++;
            return false;
        }
        if (generation != _navGeneration || _disposed) return false;
        if (!string.Equals(ActiveLibraryId, normalized, StringComparison.OrdinalIgnoreCase)) return false;

        ApplyLibraryAggregate(snapshot, location, result, selectPath, firstLoad: true);
        Persist();
        FocusListSoon();
        return true;
    }

    /// <summary>Reloads the open aggregated library while preserving sort, filter and (where possible) selection/preview.</summary>
    Task ReloadLibraryAsync()
    {
        if (_disposed) return Task.CompletedTask;
        string? id = ActiveLibraryId;
        if (id is null) return Task.CompletedTask;
        return ReloadLibraryCoreAsync(id);
    }

    async Task ReloadLibraryCoreAsync(string id)
    {
        var collection = FindLibrary(id);
        if (collection is null || !collection.Enabled) return;
        var snapshot = collection.Clone();
        var previous = LibraryListing.Peek();
        int generation = ++_navGeneration;
        CancelLoad();
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var ct = cts.Token;
        if (previous is not null)
        {
            LibraryListing.Value = previous with { Loading = true };
            LibraryVersion.Value++;
        }

        LibraryAggregateResult result;
        try
        {
            bool includeHidden = ShowHidden.Peek();
            result = await RunOnUiAsync(() => LibraryAggregator.Aggregate(snapshot, includeHidden, ct), ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (generation != _navGeneration || _disposed) return;
            if (!string.Equals(ActiveLibraryId, id, StringComparison.OrdinalIgnoreCase)) return;
            string message = DirectoryLister.FriendlyError(ex);
            string location = Locations.LibraryLocation(id);
            Listing.Value = new ListingState(location, [], [], 0, false, message, TimeSpan.Zero, DateTime.Now);
            ResetFileScrollWindow();
            LibraryListing.Value = Awaf.Core.LibraryListing.ErrorState(id, location, snapshot.Name, snapshot.Directories.ToArray(), message);
            LibraryVersion.Value++;
            TabsVersion.Value++;
            return;
        }
        if (generation != _navGeneration || _disposed) return;
        if (!string.Equals(ActiveLibraryId, id, StringComparison.OrdinalIgnoreCase)) return;

        // Preserve an existing multi-selection across live refreshes; a single selection drives preview refresh.
        var selectedBefore = _selected.ToArray();
        ApplyLibraryAggregate(snapshot, Locations.LibraryLocation(id), result, null, firstLoad: false, preserveSelection: selectedBefore);
        LibraryVersion.Value++;
    }

    void ApplyLibraryAggregate(
        LibraryCollection collection,
        string location,
        LibraryAggregateResult result,
        string? selectPath,
        bool firstLoad,
        string[]? preserveSelection = null)
    {
        string normalized = collection.Id;
        var options = BuildListOptions(Filter.Peek());
        var filtered = FileSorter.Apply(result.Entries, options);

        _libraryOrigins.Clear();
        string[] sources = collection.Directories.ToArray();
        foreach (var entry in result.Entries)
            _libraryOrigins[entry.Path] = LibraryCatalog.RelativeFolder(entry.Path, sources);

        // Visible selection rules: first load / refresh (F5) picks selectPath or the first row; a live refresh
        // keeps existing selected paths that still exist, and falls back to the first row when nothing remains.
        var visible = new HashSet<string>(filtered.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
        if (firstLoad)
        {
            _selected.Clear();
            string? pick = !string.IsNullOrEmpty(selectPath) && visible.Contains(selectPath) ? selectPath : null;
            if (pick is null && filtered.Count > 0) pick = filtered[0].Path;
            if (pick is not null) _selected.Add(pick);
        }
        else
        {
            if (preserveSelection is { Length: > 0 })
            {
                _selected.Clear();
                foreach (string path in preserveSelection)
                    if (visible.Contains(path)) _selected.Add(path);
            }
            else
            {
                _selected.RemoveWhere(p => !visible.Contains(p));
            }
            if (!string.IsNullOrEmpty(selectPath) && visible.Contains(selectPath))
            {
                _selected.Clear();
                _selected.Add(selectPath);
            }
            if (_selected.Count == 0 && filtered.Count > 0) _selected.Add(filtered[0].Path);
        }
        _selectionAnchor = "";
        _selectionAnchorIndex = -1;
        _selectionCursorIndex = _selectionAnchorIndex;
        for (int i = 0; i < filtered.Count; i++)
        {
            if (!_selected.Contains(filtered[i].Path)) continue;
            _selectionAnchor = filtered[i].Path;
            _selectionAnchorIndex = i;
            _selectionCursorIndex = _selectionAnchorIndex;
            break;
        }
        if (_selectionAnchor.Length == 0 && _selected.Count > 0)
        {
            foreach (string path in _selected) { _selectionAnchor = path; break; }
        }

        DateTime loadedAt = DateTime.Now;
        Listing.Value = new ListingState(location, result.Entries, filtered, result.HiddenSkipped, false, null, result.Elapsed, loadedAt);
        if (firstLoad)
        {
            ResetFileScrollWindow();
            if (_selectionAnchorIndex >= 0) EnsureFileRowVisible(_selectionAnchorIndex, filtered.Count);
        }
        else
        {
            RefreshFileScrollWindow(_fileScrollController.OffsetY);
        }
        LibraryListing.Value = new Awaf.Core.LibraryListing(
            normalized,
            location,
            collection.Name,
            sources,
            result.Entries,
            result.Sources,
            result.Errors,
            result.Truncated,
            false,
            result.Elapsed,
            loadedAt);
        UpdateLibraryWatchers(sources);
        TabsVersion.Value++;
        OnSelectionChanged();
    }

    /// <summary>Location hint (source root name + relative folder) for a row in the open aggregated library.</summary>
    public string LibraryOriginHint(string path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        if (_libraryOrigins.TryGetValue(path, out string? hint)) return hint;
        if (ActiveLibraryId is { } id && FindLibrary(id) is { } collection)
            return LibraryCatalog.RelativeFolder(path, collection.Directories);
        return "";
    }

    // ---- Source watchers --------------------------------------------------------------------------------

    void UpdateLibraryWatchers(IReadOnlyList<string> sources)
    {
        StopLibraryWatchers();
        if (_disposed || _uiRoot is null) return;
        var list = new List<FileSystemWatcher>();
        foreach (string source in sources.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(source)) continue;
            try
            {
                var watcher = new FileSystemWatcher(source)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite |
                                   NotifyFilters.Size | NotifyFilters.CreationTime,
                    InternalBufferSize = 16 * 1024,
                };
                FileSystemEventHandler handler = (_, _) => ScheduleLibraryWatchRefresh();
                watcher.Created += handler;
                watcher.Deleted += handler;
                watcher.Changed += handler;
                watcher.Renamed += (_, _) => ScheduleLibraryWatchRefresh();
                watcher.Error += (_, _) => ScheduleLibraryWatchRefresh();
                watcher.EnableRaisingEvents = true;
                list.Add(watcher);
            }
            catch
            {
                // Network shares or restricted folders may refuse watching; F5 and settings changes still reload.
            }
        }
        _libraryWatchers = [.. list];
    }

    void StopLibraryWatchers()
    {
        Interlocked.Increment(ref _libraryWatchPending);
        CancelLibraryWatchDebounce();
        var watchers = _libraryWatchers;
        if (watchers.Length == 0) return;
        _libraryWatchers = [];
        foreach (var watcher in watchers)
        {
            try { watcher.EnableRaisingEvents = false; watcher.Dispose(); } catch { }
        }
    }

    void DisposeLibraryWatchers() => StopLibraryWatchers();

    void CancelLibraryWatchDebounce()
    {
        var cts = _libraryWatchDebounce;
        _libraryWatchDebounce = null;
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
        cts.Dispose();
    }

    void ScheduleLibraryWatchRefresh()
    {
        if (_disposed) return;
        int pending = Interlocked.Increment(ref _libraryWatchPending);
        CancelLibraryWatchDebounce();
        var cts = new CancellationTokenSource();
        _libraryWatchDebounce = cts;
        _ = DebounceLibraryWatchAsync(pending, cts.Token);
    }

    async Task DebounceLibraryWatchAsync(int pending, CancellationToken ct)
    {
        try
        {
            await Task.Delay(420, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (_disposed || ct.IsCancellationRequested || pending != _libraryWatchPending) return;
        var dispatcher = _uiRoot?.Host?.Dispatcher ?? Reactive.CurrentThreadDispatcher ?? Reactive.DefaultDispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
            dispatcher.Post(() => { if (!_disposed && pending == _libraryWatchPending && ActiveLibraryId is not null) _ = ReloadLibraryAsync(); });
        else if (ActiveLibraryId is not null)
            _ = ReloadLibraryAsync();
    }
}
