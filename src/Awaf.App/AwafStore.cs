using System.Diagnostics;
using System.Globalization;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Reactive application state and navigation for Awaf. File-system I/O always runs off the UI thread;
/// results return through <see cref="State{T}"/> so stale generations are discarded safely.
/// </summary>
public sealed partial class AwafStore : IDisposable
{
    readonly FileOperationService _ops;
    readonly bool _persist;
    readonly bool _autoLoadRequested;
    readonly bool _checkUpdatesOnStart;
    readonly string _settingsPath;
    readonly HttpClient? _injectedUpdateHttp;
    readonly HttpClient? _injectedDirectUpdateHttp;
    readonly string _updateDirectory;
    readonly string _searchIndexDirectory;
    readonly ShellIntegrationService _shellIntegration;
    bool _started;
    HttpClient? _updateHttp;

    readonly List<WorkspaceTab> _tabs = [];
    readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    readonly List<UndoEntry> _undoStack = [];
    readonly List<TaskState> _tasks = [];
    readonly List<string> _pinnedFavorites = [];
    readonly HashSet<string> _collapsedSidebarSections = new(StringComparer.OrdinalIgnoreCase);
    readonly List<string> _recentLocations = [];
    readonly List<string> _recentFiles = [];
    readonly Dictionary<string, FolderViewPreference> _folderViews = new(StringComparer.OrdinalIgnoreCase);

    ClipboardState? _clipboard;
    CancellationTokenSource? _loadCts;
    CancellationTokenSource? _previewCts;
    CancellationTokenSource? _quickCts;
    CancellationTokenSource? _searchCts;
    int _navGeneration;
    int _previewGeneration;
    int _quickGeneration;
    int _searchGeneration;
    int _taskSeq;
    int _noticeSeq;
    string _selectionAnchor = "";
    int _selectionAnchorIndex = -1;
    int _selectionCursorIndex = -1;
    string? _startupSelectPath;
    string _lastRowClickPath = "";
    long _lastRowClickTick;
    UIRoot? _uiRoot;
    Window? _window;
    bool _disposed;

    // ---- Reactive state --------------------------------------------------------------------------------

    public State<AppLanguage> Language { get; } = new(AppLanguage.ZhHans);
    public State<string> UiLanguageSetting { get; } = new("auto");
    public State<bool> IsLight { get; } = new(false);
    public State<string> Accent { get; } = new("aurora");
    public State<string> ThemePreset { get; } = new("classic");
    public State<bool> SolidMode { get; } = new(ThemeSettingValues.DefaultSolidMode);
    public State<string> AccentCustom { get; } = new("");
    public State<double> GlassOpacity { get; } = new(ThemeRuntime.DefaultGlassOpacity);
    public State<string> Density { get; } = new("comfortable");
    public State<string> ThemeAccentDraft { get; } = new("");
    public State<string> ThemeBackdropDraft { get; } = new("");
    public State<string> BackdropImagePath { get; } = new("");
    public State<double> BackdropOpacity { get; } = new(ThemeRuntime.DefaultBackdropOpacity);
    public State<int> BackdropVersion { get; } = new(0);
    public State<string> BackdropError { get; } = new("");
    public State<bool> ShowHidden { get; } = new(false);
    public State<bool> ShowExtensions { get; } = new(true);
    public State<bool> FoldersFirst { get; } = new(true);
    public State<bool> UseShellIcons { get; } = new(true);
    public State<bool> ShowPreview { get; } = new(true);
    public State<double> PreviewPaneWidth { get; } = new(ThemeSettingValues.DefaultPreviewPaneWidth);
    public State<bool> ReduceMotion { get; } = new(false);
    public State<bool> SingleClickOpen { get; } = new(false);
    public State<bool> ComputeFolderSizes { get; } = new(true);
    public State<bool> KeepIndexResident { get; } = new(true);
    public State<bool> UseEverythingEngine { get; } = new(false);
    public State<string> EverythingDllPath { get; } = new("");
    public State<bool> UseIndexService { get; } = new(true);
    public State<string> SettingsQuery { get; } = new("");
    public State<string> SettingsCategory { get; } = new("appearance");
    public static readonly string[] SettingsCategoryIds = ["appearance", "browsing", "window", "ai", "index", "shortcuts"];
    public State<string?> SkippedUpdateVersion { get; } = new((string?)null);
    public State<ViewMode> ViewMode { get; } = new(Awaf.App.ViewMode.Details);
    public State<ColumnsState> Columns { get; } = new(ColumnsState.Empty);
    public State<SortColumn> SortColumn { get; } = new(Awaf.Core.SortColumn.Name);
    public State<bool> SortDescending { get; } = new(false);
    public State<string> Filter { get; } = new("");
    public State<int> VisibleLimit { get; } = new(400);
    public State<int> TabsVersion { get; } = new(0);
    public State<int> ActiveTab { get; } = new(0);
    public State<ListingState> Listing { get; } = new(ListingState.Empty(Locations.Home));
    public State<int> SelectionVersion { get; } = new(0);
    public State<PreviewTargetState> Preview { get; } = new(new PreviewTargetState(null, false));
    public State<bool> QuickLookOpen { get; } = new(false);
    public State<PreviewTargetState> QuickLook { get; } = new(new PreviewTargetState(null, false));
    public State<SearchState?> Search { get; } = new((SearchState?)null);
    public State<int> UndoVersion { get; } = new(0);
    public State<int> RedoVersion { get; } = new(0);
    public State<int> HistoryVersion { get; } = new(0);
    public State<bool> HistoryOpen { get; } = new(false);
    public State<NoticeState?> Notice { get; } = new((NoticeState?)null);
    public State<DialogState?> Dialog { get; } = new((DialogState?)null);
    public State<ContextMenuState?> ContextMenu { get; } = new((ContextMenuState?)null);
    public State<TabMenuState?> TabMenu { get; } = new((TabMenuState?)null);
    public State<bool> SettingsOpen { get; } = new(false);
    public State<bool> CommandOpen { get; } = new(false);
    public State<string> CommandQuery { get; } = new("");
    public State<int> CommandIndex { get; } = new(0);
    public State<int> CommandVersion { get; } = new(0);
    public State<int> TasksVersion { get; } = new(0);
    public State<int> SidebarVersion { get; } = new(0);
    public State<int> FolderViewsVersion { get; } = new(0);
    public State<int> ThumbnailVersion { get; } = new(0);
    public State<int> ClipboardVersion { get; } = new(0);
    public State<bool> AddressEditing { get; } = new(false);
    public State<string> AddressDraft { get; } = new("");
    public State<HashState?> HashState { get; } = new((HashState?)null);
    public State<string> DialogInput { get; } = new("");
    public State<bool> ConflictApplyAll { get; } = new(false);
    public State<bool> IsMaximized { get; } = new(false);

    public Ref<Element> AppRootRef { get; } = new();
    public Ref<Element> SearchInputRef { get; } = new();
    public Ref<Element> AddressInputRef { get; } = new();
    public Ref<Element> CommandInputRef { get; } = new();
    public Ref<Element> DialogInputRef { get; } = new();

    // ---- Construction ----------------------------------------------------------------------------------

    public AwafStore(
        bool persist = true,
        string? settingsPath = null,
        bool restoreSession = true,
        string? initialLocation = null,
        bool autoLoad = true,
        bool checkUpdatesOnStart = false,
        HttpClient? updateHttp = null,
        string? updateDirectory = null,
        string? indexDirectory = null,
        string? recycleBinRootOverride = null,
        string? recoveryPath = null,
        ShellIntegrationService? shellIntegration = null,
        string? operationsDirectory = null,
        FileIndexWorkerClientOptions? indexWorkerOptions = null,
        ISystemClipboardBackend? clipboardBackend = null,
        AgentIntegrationService? agentIntegration = null,
        string? agentApprovalPath = null,
        string? agentLedgerPath = null,
        HttpClient? updateDirectHttp = null)
    {
        _persist = persist;
        AppLoc.Initialize();
        _indexWorkerOptions = indexWorkerOptions;
        _operationJournals = CreateOperationJournalService(persist, settingsPath, operationsDirectory);
        _ops = new FileOperationService(_operationJournals);
        // Production wires the real Windows clipboard backend from Program.Main; tests, headless UI and preview
        // default to an in-memory backend so they never touch the real OS clipboard.
        _systemClipboard = new SystemClipboard(clipboardBackend ?? new MemoryClipboardBackend());
        // Production wires the real HKCU store from Program.Main; tests, headless UI and preview default to an
        // in-memory registry so they never touch the real registry.
        _shellIntegration = shellIntegration ?? ShellIntegrationService.CreateInMemory();
        ShellIntegrationStatus.Value = _shellIntegration.GetStatus();
        _agentIntegration = agentIntegration ?? ((persist && settingsPath is null)
            ? AgentIntegrationService.CreateDefault()
            : CreateIsolatedAgentIntegrationService());
        _autoLoadRequested = autoLoad;
        _checkUpdatesOnStart = checkUpdatesOnStart;
        _injectedUpdateHttp = updateHttp;
        _injectedDirectUpdateHttp = updateDirectHttp;
        _updateDirectory = updateDirectory ?? UpdateInstaller.UpdateDirectory;
        _searchIndexDirectory = string.IsNullOrWhiteSpace(indexDirectory) ? FilenameIndex.DefaultDirectory : indexDirectory!;
        _settingsPath = settingsPath ?? AppPaths.SettingsFile;
        ConfigureAgentApprovals(agentApprovalPath, agentLedgerPath, isolated: !persist || settingsPath is not null);
        _recycleRootOverride = recycleBinRootOverride;
        _recoveryPath = string.IsNullOrWhiteSpace(recoveryPath)
            ? SessionRecoveryStore.DefaultPathFor(_settingsPath)
            : recoveryPath!;
        _recoveryEnabled = persist || !string.IsNullOrWhiteSpace(recoveryPath);
        StartupTrace.Mark("store-ctor-enter");
        AwafSettings settings = persist ? SettingsStore.Load(_settingsPath) : new AwafSettings();
        StartupTrace.Mark("store-settings-loaded");
        ApplySettings(settings);
        LoadAgentApprovals();
        ApplyMemoryBudget();
        StartupTrace.Mark("store-settings-applied");

        SessionRecoverySnapshot? recovery = null;
        if (restoreSession && _recoveryEnabled && SessionRecoveryStore.Exists(_recoveryPath))
        {
            recovery = SessionRecoveryStore.Load(_recoveryPath);
            if (recovery is null || recovery.Tabs.Count == 0) recovery = null;
            // Consume the snapshot once, whether it was valid or corrupt, so it cannot replay on a later start.
            SessionRecoveryStore.Delete(_recoveryPath);
        }
        if (restoreSession)
            RestoreSavedTabs(recovery?.Tabs ?? settings.Tabs);
        if (_tabs.Count == 0) _tabs.Add(new WorkspaceTab(Locations.Home));

        if (recovery is not null)
        {
            _recoveredSession = true;
            _recoveredTabCount = _tabs.Count;
            _recentLocations.Clear();
            _recentLocations.AddRange(recovery.RecentLocations);
            _recentFiles.Clear();
            _recentFiles.AddRange(recovery.RecentFiles);
        }

        LoadPendingOperationJournals();

        int active = Math.Clamp(recovery?.ActiveTab ?? settings.ActiveTab, 0, _tabs.Count - 1);
        if (!string.IsNullOrWhiteSpace(initialLocation))
        {
            string? location = initialLocation;
            if (!Locations.IsHome(location) && File.Exists(location) && !Directory.Exists(location))
            {
                _startupSelectPath = PathUtil.NormalizeOrThrow(location);
                location = Path.GetDirectoryName(_startupSelectPath);
            }
            else if (!Locations.IsHome(location) && Directory.Exists(location))
            {
                location = PathUtil.NormalizeOrThrow(location);
            }
            if (!string.IsNullOrWhiteSpace(location))
            {
                _tabs.Add(new WorkspaceTab(location!));
                active = _tabs.Count - 1;
            }
        }
        ActiveTab.Value = active;
        StartupTrace.Mark("store-ctor-done");
    }

    /// <summary>Directory holding persistent search index files (tests inject a temp directory).</summary>
    public string SearchIndexDirectory => _searchIndexDirectory;

    /// <summary>
    /// Begins the initial load. Called by the mounted app (and only after the host dispatcher is registered) so
    /// background state writes always marshal through the UI thread instead of racing the first render.
    /// </summary>
    public void Start()
    {
        if (_started || _disposed) return;
        AnnounceRecoveredSessionIfNeeded();
        AnnouncePendingOperationJournalsIfNeeded();
        if (!_autoLoadRequested) return;
        _started = true;
        StartupTrace.Mark("store-start");
        _ = LoadActiveTabAsync(_startupSelectPath);
        if (DualPaneEnabled.Peek()) _ = EnsureSecondaryLoadedAsync();
        if (_indexWorkerOptions is not null && KeepIndexResident.Peek()) PrewarmIndexWorker();
        if (_checkUpdatesOnStart && AutoCheckUpdates.Peek()) ScheduleStartupUpdateCheck();
    }

    void ApplySettings(AwafSettings s)
    {
        string uiLanguage = Awaf.Core.Loc.NormalizeLanguageSetting(s.UiLanguage);
        UiLanguageSetting.Value = uiLanguage;
        AppLanguage resolvedLanguage = Awaf.Core.Loc.ResolveLanguage(uiLanguage);
        AppLoc.Set(resolvedLanguage);
        Language.Value = resolvedLanguage;
        IsLight.Value = s.IsLight;
        Accent.Value = ThemeRuntime.NormalizeAccent(s.Accent);
        ThemePreset.Value = ThemeRuntime.NormalizePreset(s.ThemePreset);
        SolidMode.Value = ThemeSettingValues.NormalizeSolidMode(s.SolidMode);
        AccentCustom.Value = ThemeRuntime.NormalizeAccentCustom(s.AccentCustom);
        ThemeAccentDraft.Value = AccentCustom.Value;
        GlassOpacity.Value = ThemeRuntime.NormalizeGlassOpacity(s.GlassOpacity);
        Density.Value = ThemeRuntime.NormalizeDensity(s.Density);
        BackdropOpacity.Value = ThemeRuntime.NormalizeBackdropOpacity(s.BackdropOpacity);
        ApplyBackdropFromSettings(ThemeRuntime.NormalizeBackdropPath(s.BackdropImagePath));
        ThemeRuntime.ApplyDynamicTheme(this);
        ShowHidden.Value = s.ShowHidden;
        ShowExtensions.Value = s.ShowExtensions;
        FoldersFirst.Value = s.FoldersFirst;
        UseShellIcons.Value = s.UseShellIcons;
        ShowPreview.Value = s.ShowPreview;
        PreviewPaneWidth.Value = ThemeSettingValues.NormalizePreviewPaneWidth(s.PreviewPaneWidth);
        ReduceMotion.Value = s.ReduceMotion;
        SingleClickOpen.Value = s.SingleClickOpen;
        ComputeFolderSizes.Value = s.ComputeFolderSizes;
        KeepIndexResident.Value = s.KeepIndexResident;
        UseEverythingEngine.Value = s.UseEverythingEngine;
        EverythingDllPath.Value = s.EverythingDllPath ?? "";
        UseIndexService.Value = s.UseIndexService;
        ApplyIndexResidentPolicy();
        AutoCheckUpdates.Value = s.AutoCheckUpdates;
        SkippedUpdateVersion.Value = string.IsNullOrWhiteSpace(s.SkippedUpdateVersion) ? null : s.SkippedUpdateVersion.Trim();
        ViewMode.Value = ParseViewMode(s.DefaultView);
        SortColumn.Value = Enum.TryParse<SortColumn>(s.SortColumn, true, out var sort) ? sort : Awaf.Core.SortColumn.Name;
        SortDescending.Value = s.SortDescending;
        _pinnedFavorites.Clear();
        foreach (string path in s.PinnedFavorites)
            if (!string.IsNullOrWhiteSpace(path)) _pinnedFavorites.Add(path);
        _collapsedSidebarSections.Clear();
        foreach (string sectionId in AwafSettings.NormalizeCollapsedSidebarSections(s.CollapsedSidebarSections))
            _collapsedSidebarSections.Add(sectionId);
        _recentLocations.Clear();
        _recentLocations.AddRange(s.RecentLocations);
        _recentFiles.Clear();
        _recentFiles.AddRange(s.RecentFiles);
        _savedSearches.Clear();
        if (s.SavedSearches is not null)
        {
            foreach (SavedSearch saved in s.SavedSearches)
                if (saved is not null) _savedSearches.Add(saved.Copy());
        }
        PublishSavedSearches();
        _folderViews.Clear();
        foreach (var pair in s.FolderViews)
            _folderViews[pair.Key] = pair.Value.Copy();
        ApplyLibrarySettings(s);
        ApplyMcpSettings(s);
        ApplyTraySettings(s);
        ApplyShortcutSettings(s);
        ApplyDualPaneSettings(s);
    }

    /// <summary>Resolved solid/styled memory profile for the current appearance mode.</summary>
    public MemoryBudgetProfile CurrentMemoryBudget => MemoryBudget.For(SolidMode.Peek());

    /// <summary>Applies the active memory profile to thumbnail/preview caches, Shell icons and the attached host.</summary>
    void ApplyMemoryBudget()
    {
        var profile = CurrentMemoryBudget;
        ApplyThumbnailMemoryBudget(profile);
        try { ShellIconService.ConfigureBudget(profile.ShellIconMaxEntries, profile.ShellIconMaxBytes); } catch { }
        if (_uiRoot is not null) RuntimeMemory.TryApplyHostCacheBudgets(_uiRoot, profile);
    }

    void OnSolidModeChanged(bool solidMode)
    {
        ApplyMemoryBudget();
        RuntimeMemory.ApplyMemoryProfile(this, solidMode);
        SyncBackdropForSolidMode(solidMode);
        // Details row stride differs between solid (35px) and styled (40px), so recompute the virtual window.
        ResetFileScrollWindow(resetScroll: false);
    }

    public void Persist()
    {
        RefreshTrayTooltip();
        if (!_persist || _disposed) return;
        var s = new AwafSettings
        {
            UiLanguage = UiLanguageSetting.Peek(),
            IsLight = IsLight.Peek(),
            Accent = Accent.Peek(),
            ThemePreset = ThemePreset.Peek(),
            SolidMode = SolidMode.Peek(),
            AccentCustom = AccentCustom.Peek(),
            GlassOpacity = GlassOpacity.Peek(),
            Density = Density.Peek(),
            BackdropImagePath = BackdropImagePath.Peek(),
            BackdropOpacity = BackdropOpacity.Peek(),
            ShowHidden = ShowHidden.Peek(),
            ShowExtensions = ShowExtensions.Peek(),
            FoldersFirst = FoldersFirst.Peek(),
            UseShellIcons = UseShellIcons.Peek(),
            ShowPreview = ShowPreview.Peek(),
            PreviewPaneWidth = PreviewPaneWidth.Peek(),
            ReduceMotion = ReduceMotion.Peek(),
            SingleClickOpen = SingleClickOpen.Peek(),
            ComputeFolderSizes = ComputeFolderSizes.Peek(),
            KeepIndexResident = KeepIndexResident.Peek(),
            UseEverythingEngine = UseEverythingEngine.Peek(),
            EverythingDllPath = EverythingDllPath.Peek(),
            UseIndexService = UseIndexService.Peek(),
            AutoCheckUpdates = AutoCheckUpdates.Peek(),
            SkippedUpdateVersion = SkippedUpdateVersion.Peek(),
            RestoreSession = true,
            DefaultView = ViewModeKey(ViewMode.Peek()),
            SortColumn = SortColumn.Peek().ToString(),
            SortDescending = SortDescending.Peek(),
            PinnedFavorites = [.. _pinnedFavorites],
            CollapsedSidebarSections = [.. AwafSettings.SidebarSectionIds.Where(_collapsedSidebarSections.Contains)],
            RecentLocations = [.. _recentLocations],
            RecentFiles = [.. _recentFiles],
            SavedSearches = [.. _savedSearches.Select(saved => saved.Copy())],
            Tabs = [.. _tabs.Select(t => new SavedTab(t.Location, t.Pinned, t.CustomTitle))],
            Libraries = SnapshotLibraries(),
            FolderViews = _folderViews.ToDictionary(kv => kv.Key, kv => kv.Value.Copy(), StringComparer.OrdinalIgnoreCase),
            ActiveTab = Math.Clamp(ActiveTab.Peek(), 0, Math.Max(0, _tabs.Count - 1)),
            LastFolder = IsHome || IsLibraryView || IsRecycleView
                ? _recentLocations.FirstOrDefault()
                : ActiveArchivePath is { } persistedArchive
                    ? (Path.GetDirectoryName(persistedArchive) ?? _recentLocations.FirstOrDefault())
                    : ActiveTabModel.Location,
        };
        WriteTraySettings(s);
        WriteShortcutSettings(s);
        WriteDualPaneSettings(s);
        WriteMcpSettings(s);
        SettingsStore.Save(s, _settingsPath);
        ScheduleRecoverySnapshot();
    }

    public void Dispose()
    {
        if (_disposed) return;
        DisposeShellIconLoader();
        CancelDragInternal(suppressClick: false);
        _suppressClickAfterDrag = false;
        UnhookRootLayout();
        DisposeWatcher();
        DisposeUpdates();
        StopRecoverySchedulerForExit();
        _listingCache.Clear();
        Persist();
        try { CloseTrayMenu(); } catch { }
        _trayService = null;
        _trayMenuHost = null;
        _disposed = true;
        DeleteRecoveryOnCleanExit();
        CancelLoad();
        CancelPreview();
        CancelQuick();
        DisposeQuickSearch();
        DisposeIndexWorker();
        CancelSearchCts();
        CancelColumnLoad();
        DisposeArchiveBrowse();
        DisposeQueue();
        DisposeFolderSizes();
        ReleaseOperationJournalSnapshots();
        DisposeThumbnailMemory();
        DisposeBackdrop();
        DisposeExternalDropBridge();
        DisposeClipboardMonitor();
        DisposeMainWindowFrameFix();
        DisposeSplit();
        _pendingTabSelect.Clear();
        RuntimeMemory.DetachStore(this);
        GC.SuppressFinalize(this);
    }

    // ---- Host wiring -----------------------------------------------------------------------------------

    /// <summary>
    /// Registers the primary (main window) UI root. Popup windows created later by AwAUI go through the same host
    /// configuration hook, so their short-lived roots must never replace the store's primary root: otherwise closing a
    /// popup clears its Root.Host and leaves <see cref="Dispatcher"/> null, forcing tray/menu work onto the caller thread.
    /// Returns true when <paramref name="root"/> is the primary root.
    /// </summary>
    public bool RegisterHost(UIRoot root)
    {
        if (_disposed || root is null) return false;
        if (_uiRoot is not null && !ReferenceEquals(_uiRoot, root)) return false;
        HookRootLayout(root);
        _uiRoot = root;
        RuntimeMemory.TryApplyHostCacheBudgets(root, CurrentMemoryBudget);
        ApplyMemoryBudget();
        RuntimeMemory.AttachStore(this);
        if (root.Host?.Dispatcher is { } dispatcher)
        {
            // State<T> fields created before host attachment fall back to Reactive.DefaultDispatcher on every write.
            // Pinning it to this host's dispatcher makes background continuations marshal safely to the UI thread.
            Reactive.CurrentThreadDispatcher = dispatcher;
            Reactive.DefaultDispatcher = dispatcher;
        }
        FlushPendingUiActions();
        AnnounceRecoveredSessionIfNeeded();
        AnnouncePendingOperationJournalsIfNeeded();
        return true;
    }

    public void AttachWindow(Window window)
    {
        _window = window;
        IsMaximized.Value = window.WindowState == WindowState.Maximized;
        window.Deactivated += _ => SchedulePostUseMemoryTrim();
        window.StateChanged += w =>
        {
            IsMaximized.Value = w.WindowState == WindowState.Maximized;
            if (w.WindowState == WindowState.Minimized)
            {
                TrimMemory(trimSearchIndex: true);
                SuspendBackdropForMinimize();
                RuntimeMemory.RequestTrim(trimSearchIndex: false, delayMs: 150, coalesce: false);
            }
            else
            {
                RestoreBackdropAfterMinimize();
            }
        };
        // v0.10: external file drop bridge is desktop-window scoped; release the subclass when the window closes.
        window.Closed += _ =>
        {
            DisposeExternalDropBridge();
            DisposeClipboardMonitor();
        };
        // v0.16: pick up external clipboard changes whenever the window regains activation (and via WM_CLIPBOARDUPDATE).
        window.Activated += _ => SyncClipboardFromSystem();
        HookWindowPlacement(window);
    }

    public Window? HostWindow => _window;
    public UIRoot? UiRoot => _uiRoot;

    public void FocusLater(Ref<Element> reference)
    {
        _uiRoot?.RequestAfterLayout(() => reference.Current?.Focus());
    }

    public void BeginDragMove() { if (_window is not null) _window.BeginDragMove(); }
    public void MinimizeWindow()
    {
        if (MinimizeToTray.Peek() && EnableTrayIcon.Peek() && CanHideToTray) { HideWindowToTray(); return; }
        _window?.Minimize();
    }
    public void ToggleMaximizeWindow() { _window?.ToggleMaximize(); }
    public void CloseWindow()
    {
        // Real close path (update install, tray Exit, CloseToTray disabled): bypass the user-close hide hook.
        bool previous = _forceClose;
        _forceClose = true;
        try { _window?.Close(); }
        finally { _forceClose = previous; }
    }
    public void BeginResize(WindowResizeEdge edge) { _window?.BeginDragResize(edge); }

    // ---- Tabs & navigation -----------------------------------------------------------------------------

    public IReadOnlyList<WorkspaceTab> Tabs => _tabs;
    public IReadOnlyList<string> PinnedFavorites => _pinnedFavorites;
    public IReadOnlyList<string> RecentLocations => _recentLocations;
    public IReadOnlyList<string> RecentFiles => _recentFiles;
    public ClipboardState? Clipboard => _clipboard;
    public WorkspaceTab ActiveTabModel => _tabs[Math.Clamp(ActiveTab.Peek(), 0, Math.Max(0, _tabs.Count - 1))];
    public bool IsHome => Locations.IsHome(ActiveTabModel.Location);
    public string CurrentFolder => IsHome || IsLibraryView || IsArchiveView || IsRecycleView ? "" : ActiveTabModel.Location;
    public bool CanGoBack => ActiveTabModel.History.CanGoBack;
    public bool CanGoForward => ActiveTabModel.History.CanGoForward;
    public bool CanGoUp => !IsHome;
    // CanUndo / UndoLabel / CanRedo / RedoLabel live in AwafStore.History.cs.
    public int SelectionCount => _selected.Count;
    public bool QuickLookVisible => QuickLookOpen.Peek();

    FileListOptions BuildListOptions(string? filter) => new(
        ShowHidden.Peek(), SortColumn.Peek(), SortDescending.Peek(), FoldersFirst.Peek(), filter ?? Filter.Peek());

    public IReadOnlyList<FileEntry> CurrentRows
    {
        get
        {
            var search = Search.Peek();
            if (search?.Outcome is { } outcome) return outcome.Hits.Select(h => h.Entry).ToArray();
            return Listing.Peek().Entries;
        }
    }

    public IReadOnlyList<FileEntry> SelectedEntries()
    {
        if (_selected.Count == 0) return [];
        var rows = CurrentRows;
        var result = new List<FileEntry>(_selected.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in rows)
        {
            if (!_selected.Contains(entry.Path)) continue;
            result.Add(entry);
            seen.Add(entry.Path);
        }
        if (result.Count < _selected.Count)
        {
            foreach (var pane in Columns.Peek().Panes)
            {
                foreach (var entry in pane.Entries)
                {
                    if (!_selected.Contains(entry.Path) || !seen.Add(entry.Path)) continue;
                    result.Add(entry);
                }
            }
        }
        return result;
    }

    public bool IsSelected(string path) => _selected.Contains(path);

    public bool IsCut(string path)
    {
        var clip = _clipboard;
        if (clip is null || !clip.Cut) return false;
        for (int i = 0; i < clip.Paths.Count; i++)
            if (string.Equals(clip.Paths[i], path, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public string SearchFolderHint(string path)
    {
        var outcome = Search.Peek()?.Outcome;
        if (outcome is null) return "";
        foreach (var hit in outcome.Hits)
            if (string.Equals(hit.Entry.Path, path, StringComparison.OrdinalIgnoreCase))
                return string.IsNullOrEmpty(hit.RelativeFolder) ? Awaf.Core.Loc.T("当前文件夹") : hit.RelativeFolder;
        return "";
    }

    public async Task<bool> NavigateAsync(
        string location,
        bool addToHistory = true,
        bool forceReload = false,
        string? selectPath = null,
        bool notifyOnError = true)
    {
        if (_disposed) return false;
        string loc;
        if (Locations.IsHome(location))
        {
            loc = Locations.Home;
        }
        else if (Locations.IsRecycle(location))
        {
            loc = Locations.Recycle;
        }
        else if (Locations.TryGetLibraryId(location, out string libraryId))
        {
            var library = FindLibrary(libraryId);
            if (library is null || !library.Enabled)
            {
                if (notifyOnError)
                    Notify(library is null ? Awaf.Core.Loc.T("未知的聚合分类。") : Awaf.Core.Loc.T($"聚合分类「{Awaf.Core.LibraryCatalog.DisplayName(library)}」已关闭，可在 设置 → 聚合目录 中重新启用。"), NoticeKind.Info);
                return false;
            }
            loc = Locations.LibraryLocation(libraryId);
        }
        else if (Locations.TryParseArchiveChain(location, out ArchiveLocationChain archiveChain))
        {
            loc = Locations.ArchiveLocation(archiveChain);
        }
        else
        {
            if (File.Exists(location) && !Directory.Exists(location))
            {
                selectPath ??= PathUtil.NormalizeOrThrow(location);
                location = Path.GetDirectoryName(selectPath!) ?? "";
            }
            if (!PathUtil.TryNormalize(location, null, out loc, out string error))
            {
                if (notifyOnError) Notify(error, NoticeKind.Error);
                return false;
            }
            if (!Directory.Exists(loc) && !UncPath.IsServerRoot(loc))
            {
                loc = Path.GetDirectoryName(loc) ?? "";
                if (loc.Length == 0 || !Directory.Exists(loc))
                {
                    if (notifyOnError) Notify(Awaf.Core.Loc.T($"找不到文件夹“{Path.GetFileName(location)}”。"), NoticeKind.Error);
                    return false;
                }
                selectPath = null;
            }
        }

        var tab = ActiveTabModel;
        if (!forceReload && addToHistory && SameLocation(tab.Location, loc) && !Listing.Peek().Loading && (Listing.Peek().LoadedAt != DateTime.MinValue || Locations.IsHome(loc)))
        {
            // Same destination: keep the current listing and selection.
            return true;
        }
        if (addToHistory) tab.History.Navigate(loc);
        tab.CustomTitle = null;
        ResetTransientForNavigation();
        return await LoadLocationAsync(loc, selectPath, forceReload).ConfigureAwait(true);
    }

    static bool SameLocation(string a, string b) =>
        Locations.IsHome(a) && Locations.IsHome(b) || string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    void ResetTransientForNavigation()
    {
        ClearPendingTabDrop(ActiveTabModel);
        CancelDragInternal(suppressClick: false);
        StopLibraryWatchers();
        LibraryListing.Value = null;
        _libraryOrigins.Clear();
        ResetRecycleState();
        CancelSearchInternal(clearState: true);
        Filter.Value = "";
        VisibleLimit.Value = 400;
        ResetFileScrollWindow();
        AddressEditing.Value = false;
        AddressDraft.Value = "";
        CloseContextMenu();
        CloseQuickLook();
        ClearSelectionInternal(updatePreview: false);
        ShellIconService.ResetEvictionSuppression();
        ResetColumnPanes();
        ClearThumbnails();
        ReleaseTransientImageCachesForNavigation();
        CancelFolderSizeRequests();
    }

    Task<bool> LoadActiveTabAsync(string? selectPath = null)
    {
        if (_disposed) return Task.FromResult(false);
        ResetTransientForNavigation();
        TabsVersion.Value++;
        ScheduleRecoverySnapshot();
        return LoadLocationAsync(ActiveTabModel.Location, selectPath);
    }

    async Task<bool> LoadLocationAsync(string location, string? selectPath = null, bool forceReload = false)
    {
        if (Locations.IsRecycle(location))
            return await LoadRecycleAsync(selectPath).ConfigureAwait(true);
        if (RecycleListing.Peek() is not null) ResetRecycleState();
        if (Locations.TryParseArchiveChain(location, out ArchiveLocationChain archiveChain))
            return await LoadArchiveAsync(archiveChain, selectPath).ConfigureAwait(true);
        if (ArchiveListing.Peek() is not null) ArchiveListing.Value = null;
        if (Locations.TryGetLibraryId(location, out string libraryId))
            return await LoadLibraryAsync(libraryId, selectPath).ConfigureAwait(true);
        if (LibraryListing.Peek() is not null)
        {
            LibraryListing.Value = null;
            // Library origin hints can hold one path string per aggregated file (up to 20k); drop them when leaving.
            _libraryOrigins.Clear();
        }
        if (Locations.IsHome(location))
        {
            _navGeneration++;
            CancelLoad();
            CancelPreview();
            UpdateWatcher(null);
            var homeTab = ActiveTabModel;
            if (homeTab.IsHome)
            {
                Listing.Value = ListingState.Empty(Locations.Home);
                ResetFileScrollWindow();
                Preview.Value = new PreviewTargetState(null, false);
                TabsVersion.Value++;
                ScheduleRecoverySnapshot();
                SchedulePostUseMemoryTrim();
                return true;
            }
            return false;
        }

        int generation = ++_navGeneration;
        ApplyFolderViewPreference(location);
        CancelLoad();
        UpdateWatcher(null);
        string path = location;
        var options = BuildListOptions("");
        if (forceReload) _listingCache.Invalidate(path);

        if (!forceReload && _listingCache.TryGet(path, options.ShowHidden, out ListingCacheEntry? cached, out bool fresh) && cached is not null)
        {
            // Instant cached switch: show the recent listing immediately instead of an empty loading frame.
            DirectoryListing cachedListing = cached.Listing;
            var cachedEntries = FileSorter.Apply(cachedListing.AllEntries, options);
            _lastRealFolder = cachedListing.Path;
            Preview.Value = new PreviewTargetState(null, false);
            Listing.Value = new ListingState(cachedListing.Path, cachedListing.AllEntries, cachedEntries, cachedListing.HiddenCount, false, null, cachedListing.Elapsed, cached.LoadedAt);
            ResetFileScrollWindow();
            UpdateWatcher(cachedListing.Path);
            AddRecentLocation(cachedListing.Path);
            SelectAfterListing(cachedEntries, selectPath);
            TabsVersion.Value++;
            SelectionVersion.Value++;
            if (_selectionAnchorIndex >= 0) EnsureFileRowVisible(_selectionAnchorIndex, cachedEntries.Count);
            RefreshPreviewForSelection();
            Persist();
            FocusListSoon();
            StartupTrace.MarkOnce("listing-loaded");
            SchedulePostUseMemoryTrim();
            if (!fresh)
            {
                // Stale/dirty entry: keep the cached rows visible and revalidate silently in the background.
                var revalidateCts = new CancellationTokenSource();
                _loadCts = revalidateCts;
                _ = RevalidateCachedListingAsync(cachedListing.Path, generation, options, revalidateCts);
            }
            return true;
        }

        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var ct = cts.Token;
        Listing.Value = new ListingState(path, [], [], 0, true, null, TimeSpan.Zero, DateTime.MinValue);
        ResetFileScrollWindow();
        Preview.Value = new PreviewTargetState(null, false);
        TabsVersion.Value++;

        DirectoryListing result;
        try
        {
            var listOptions = BuildListOptions("");
            result = await RunOnUiAsync(() => DirectoryLister.List(path, listOptions, ct), ct);
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            if (generation != _navGeneration || _disposed) return false;
            Listing.Value = new ListingState(path, [], [], 0, false, DirectoryLister.FriendlyError(ex), TimeSpan.Zero, DateTime.Now);
            ResetFileScrollWindow();
            TabsVersion.Value++;
            return false;
        }
        if (generation != _navGeneration || _disposed) return false;

        if (!result.Success)
        {
            Listing.Value = new ListingState(result.Path, [], [], result.HiddenCount, false, result.Error, result.Elapsed, DateTime.Now);
            ResetFileScrollWindow();
            TabsVersion.Value++;
            return false;
        }

        _lastRealFolder = result.Path;
        _listingCache.Put(result.Path, result, options.ShowHidden, DateTime.Now);
        Listing.Value = new ListingState(result.Path, result.AllEntries, result.Entries, result.HiddenCount, false, null, result.Elapsed, DateTime.Now);
        StartupTrace.MarkOnce("listing-loaded");
        ResetFileScrollWindow();
        UpdateWatcher(result.Path);
        AddRecentLocation(result.Path);
        SelectAfterListing(result.Entries, selectPath);
        TabsVersion.Value++;
        SelectionVersion.Value++;
        if (_selectionAnchorIndex >= 0) EnsureFileRowVisible(_selectionAnchorIndex, result.Entries.Count);
        RefreshPreviewForSelection();
        Persist();
        FocusListSoon();
        SchedulePostUseMemoryTrim();
        return true;
    }

    static int IndexOfRow(IReadOnlyList<FileEntry> rows, string path)
    {
        for (int i = 0; i < rows.Count; i++)
            if (string.Equals(rows[i].Path, path, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    public void FocusListSoon()
    {
        // Root focus keeps global shortcuts alive after rows or toolbar buttons were clicked.
        _uiRoot?.RequestAfterLayout(() => AppRootRef.Current?.Focus());
    }

    void CancelLoad()
    {
        var cts = _loadCts;
        _loadCts = null;
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
        cts.Dispose();
    }

    public async Task GoBackAsync()
    {
        if (IsSecondaryActive) { await SecondaryGoBackAsync().ConfigureAwait(true); return; }
        var tab = ActiveTabModel;
        if (!tab.History.GoBack(out string location)) return;
        ResetTransientForNavigation();
        await LoadLocationAsync(location).ConfigureAwait(true);
    }

    public async Task GoForwardAsync()
    {
        if (IsSecondaryActive) { await SecondaryGoForwardAsync().ConfigureAwait(true); return; }
        var tab = ActiveTabModel;
        if (!tab.History.GoForward(out string location)) return;
        ResetTransientForNavigation();
        await LoadLocationAsync(location).ConfigureAwait(true);
    }

    public async Task NavigateUpAsync()
    {
        if (IsSecondaryActive) { await SecondaryNavigateUpAsync().ConfigureAwait(true); return; }
        if (IsHome) return;
        if (IsLibraryView)
        {
            await NavigateAsync(Locations.Home).ConfigureAwait(true);
            return;
        }
        if (IsRecycleView)
        {
            await NavigateAsync(Locations.Home).ConfigureAwait(true);
            return;
        }
        string current = ActiveTabModel.Location;
        if (PathUtil.IsDriveRoot(current))
        {
            await NavigateAsync(Locations.Home).ConfigureAwait(true);
            return;
        }
        string parent = PathUtil.GetParent(current);
        if (!string.IsNullOrEmpty(parent) && !SameLocation(parent, current))
            await NavigateAsync(parent).ConfigureAwait(true);
    }

    public Task RefreshAsync()
    {
        if (IsSecondaryActive) return SecondaryRefreshAsync();
        InvalidateFolderSizes();
        if (IsHome)
        {
            SidebarVersion.Value++;
            TabsVersion.Value++;
            return Task.CompletedTask;
        }
        var selectedNow = SelectedEntries();
        string? selected = selectedNow.Count == 1 ? selectedNow[0].Path : null;
        return NavigateAsync(ActiveTabModel.Location, addToHistory: false, forceReload: true, selectPath: selected);
    }

    public async Task SwitchTabAsync(int index)
    {
        if (index < 0 || index >= _tabs.Count) return;
        if (index == ActiveTab.Peek() && !Listing.Peek().Loading) return;
        CancelDragInternal(suppressClick: false);
        ActiveTab.Value = index;
        // Pending post-drop selection recorded for an inactive target tab is consumed by this switch.
        await LoadActiveTabAsync(ConsumePendingTabSelection(_tabs[index])).ConfigureAwait(true);
    }

    public async Task NewTabAsync(string? location = null)
    {
        CancelDragInternal(suppressClick: false);
        _tabs.Add(new WorkspaceTab(location ?? Locations.Home));
        ActiveTab.Value = _tabs.Count - 1;
        ResetTransientForNavigation();
        TabsVersion.Value++;
        ScheduleRecoverySnapshot();
        if (Locations.IsHome(ActiveTabModel.Location))
        {
            _navGeneration++;
            CancelLoad();
            CancelPreview();
            Listing.Value = ListingState.Empty(Locations.Home);
            ResetFileScrollWindow();
            Preview.Value = new PreviewTargetState(null, false);
        }
        else await LoadLocationAsync(ActiveTabModel.Location).ConfigureAwait(true);
    }

    public async Task CloseTabAsync(int index)
    {
        if (index < 0 || index >= _tabs.Count) return;
        CancelDragInternal(suppressClick: false);
        ClearPendingTabDrop(_tabs[index]);
        int active = ActiveTab.Peek();
        if (_tabs.Count == 1)
        {
            _tabs[0].History.Reset(Locations.Home);
            _tabs[0].Pinned = false;
            _tabs[0].CustomTitle = null;
            ActiveTab.Value = 0;
            await LoadActiveTabAsync().ConfigureAwait(true);
            Persist();
            return;
        }
        bool wasActive = index == active;
        _tabs.RemoveAt(index);
        if (wasActive)
        {
            active = Math.Clamp(index, 0, _tabs.Count - 1);
            ActiveTab.Value = active;
            await LoadActiveTabAsync(ConsumePendingTabSelection(_tabs[active])).ConfigureAwait(true);
        }
        else
        {
            if (index < active) active--;
            ActiveTab.Value = Math.Clamp(active, 0, _tabs.Count - 1);
            TabsVersion.Value++;
            Persist();
        }
    }

    public void TogglePinTab(int index)
    {
        if (index < 0 || index >= _tabs.Count) return;
        _tabs[index].Pinned = !_tabs[index].Pinned;
        TabsVersion.Value++;
        Persist();
    }

    public string TogglePinTabLabel() => ActiveTabModel.Pinned ? Awaf.Core.Loc.T("取消固定当前标签页") : Awaf.Core.Loc.T("固定当前标签页");

    public void OpenTabMenu(int index, double x, double y)
    {
        if (_disposed || index < 0 || index >= _tabs.Count) return;
        CloseContextMenu();
        CommandOpen.Value = false;
        if (index < 0 || index >= _tabs.Count) return;
        TabMenu.Value = new TabMenuState(index, x, y);
        ShowContextMenuPopup();
        if (!HasContextMenuPopupHost) AppRootRef.Current?.Focus();
    }

    public void CloseTabMenu()
    {
        if (TabMenu.Peek() is null) return;
        TabMenu.Value = null;
        if (ContextMenu.Peek() is null) HideContextMenuPopup();
        FocusListSoon();
    }

    /// <summary>Opens the rename prompt for a tab; empty or the automatic name restores the default title.</summary>
    public void PromptRenameTab(int index)
    {
        if (_disposed || index < 0 || index >= _tabs.Count) return;
        CloseTabMenu();
        var tab = _tabs[index];
        string current = tab.Title;
        OpenPrompt(Awaf.Core.Loc.T("重命名标签页"), Awaf.Core.Loc.T("设置自定义名称；留空或使用默认名称可恢复自动标题。"), current, Awaf.Core.Loc.T("保存"), async value =>
        {
            if (index >= _tabs.Count) { CloseDialog(); return; }
            var target = _tabs[index];
            string name = (value ?? "").Trim();
            if (name.Length > 48) name = name[..48].TrimEnd();
            string autoTitle = target.IsHome ? Awaf.Core.Loc.T("主页") : PathUtil.GetDisplayName(target.Location);
            string? custom = name.Length == 0 || string.Equals(name, autoTitle, StringComparison.Ordinal) ? null : name;
            if (target.CustomTitle is null && custom is null) { CloseDialog(); return; }
            target.CustomTitle = custom;
            TabsVersion.Value++;
            SidebarVersion.Value++;
            Persist();
            CloseDialog();
            Notify(custom is null ? Awaf.Core.Loc.T("已恢复自动标签页名称") : Awaf.Core.Loc.T($"标签页已重命名为“{custom}”"), NoticeKind.Success);
            await Task.CompletedTask;
        }, Awaf.Core.Loc.T("例如：项目资料"));
    }

    public async Task DuplicateTabAsync(int index)
    {
        CloseTabMenu();
        if (_disposed || index < 0 || index >= _tabs.Count) return;
        CancelDragInternal(suppressClick: false);
        var source = _tabs[index];
        var copy = new WorkspaceTab(source.Location, source.Pinned, source.CustomTitle);
        _tabs.Insert(index + 1, copy);
        ActiveTab.Value = index + 1;
        TabsVersion.Value++;
        await LoadActiveTabAsync().ConfigureAwait(true);
        Persist();
        Notify(Awaf.Core.Loc.T($"已复制标签页“{copy.Title}”"), NoticeKind.Info);
    }

    public async Task CloseOtherTabsAsync(int keepIndex)
    {
        CloseTabMenu();
        if (_disposed || keepIndex < 0 || keepIndex >= _tabs.Count) return;
        if (_tabs.Count <= 1) return;
        CancelDragInternal(suppressClick: false);
        var keep = _tabs[keepIndex];
        _tabs.Clear();
        _tabs.Add(keep);
        ActiveTab.Value = 0;
        TabsVersion.Value++;
        await LoadActiveTabAsync().ConfigureAwait(true);
        Persist();
        Notify(Awaf.Core.Loc.T("已关闭其他标签页"), NoticeKind.Info);
    }

    public async Task CycleTabAsync(int delta)
    {
        if (_tabs.Count <= 1) return;
        int next = (ActiveTab.Peek() + delta + _tabs.Count) % _tabs.Count;
        await SwitchTabAsync(next).ConfigureAwait(true);
    }

    public async Task SubmitAddressAsync()
    {
        if (IsRecycleView)
        {
            AddressEditing.Value = false;
            Notify(Awaf.Core.Loc.T("回收站是虚拟位置，不能直接跳转；可用“还原所选”把项目移回原位置。"), NoticeKind.Info);
            return;
        }
        if (IsArchiveView)
        {
            AddressEditing.Value = false;
            Notify(Awaf.Core.Loc.T("归档视图的位置是虚拟路径，不能直接跳转；请退出归档后在真实文件夹中输入路径。"), NoticeKind.Info);
            return;
        }
        if (IsLibraryView)
        {
            AddressEditing.Value = false;
            Notify(Awaf.Core.Loc.T("聚合视图的位置是虚拟路径，不能直接跳转；请输入来源文件夹路径或先切换到真实文件夹。"), NoticeKind.Info);
            return;
        }
        string input = AddressDraft.Peek().Trim();
        if (input.Length == 0 || input.Equals("home", StringComparison.OrdinalIgnoreCase) || input == Awaf.Core.Loc.T("主页"))
        {
            AddressEditing.Value = false;
            await NavigateAsync(Locations.Home).ConfigureAwait(true);
            return;
        }
        string? baseDir = IsHome ? PathUtil.HomeDirectory : ActiveTabModel.Location;
        if (!PathUtil.TryNormalize(input, baseDir, out string path, out string error))
        {
            Notify(error, NoticeKind.Error);
            return;
        }
        if (Directory.Exists(path) || UncPath.IsServerRoot(path))
        {
            AddressEditing.Value = false;
            await NavigateAsync(path).ConfigureAwait(true);
        }
        else if (File.Exists(path))
        {
            AddressEditing.Value = false;
            await NavigateAsync(Path.GetDirectoryName(path) ?? "", addToHistory: true, forceReload: false, selectPath: path).ConfigureAwait(true);
        }
        else
        {
            Notify(Awaf.Core.Loc.T($"找不到“{input}”。请检查名称后重试。"), NoticeKind.Error);
        }
    }

    public void BeginEditAddress()
    {
        if (IsRecycleView)
        {
            Notify(Awaf.Core.Loc.T("回收站是虚拟位置，不能直接编辑；可用“还原所选”把项目移回原位置。"), NoticeKind.Info);
            return;
        }
        if (IsArchiveView)
        {
            Notify(Awaf.Core.Loc.T("归档视图的位置是虚拟路径，不能直接编辑；请先退出归档。"), NoticeKind.Info);
            return;
        }
        if (IsLibraryView)
        {
            Notify(Awaf.Core.Loc.T("聚合视图的位置是虚拟路径，不能直接编辑；请使用“管理来源”调整聚合目录。"), NoticeKind.Info);
            return;
        }
        AddressDraft.Value = IsHome ? "" : ActiveTabModel.Location;
        AddressEditing.Value = true;
        TabsVersion.Value++;
        FocusLater(AddressInputRef);
    }

    public void CancelEditAddress()
    {
        if (!AddressEditing.Peek() && !IsHome) return;
        AddressEditing.Value = false;
        AddressDraft.Value = "";
        TabsVersion.Value++;
    }

    // ---- Favorites & recent ----------------------------------------------------------------------------

    public void AddRecentLocation(string path)
    {
        _recentLocations.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        _recentLocations.Insert(0, path);
        if (_recentLocations.Count > 12) _recentLocations.RemoveRange(12, _recentLocations.Count - 12);
        RecentVersion.Value++;
        SidebarVersion.Value++;
        ScheduleRecoverySnapshot();
    }

    public void AddRecentFile(string path)
    {
        _recentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        _recentFiles.Insert(0, path);
        if (_recentFiles.Count > 10) _recentFiles.RemoveRange(10, _recentFiles.Count - 10);
        RecentVersion.Value++;
        SidebarVersion.Value++;
        ScheduleRecoverySnapshot();
    }

    public bool IsPinnedFavorite(string path) =>
        _pinnedFavorites.Any(p => string.Equals(Path.TrimEndingDirectorySeparator(p), Path.TrimEndingDirectorySeparator(path), StringComparison.OrdinalIgnoreCase));

    public void PinFavorite(string path)
    {
        if (IsHome || Locations.IsLibrary(path) || Locations.IsArchive(path) || string.IsNullOrWhiteSpace(path)) return;
        if (!IsPinnedFavorite(path))
        {
            _pinnedFavorites.Add(path);
            SidebarVersion.Value++;
            TabsVersion.Value++;
            Notify(Awaf.Core.Loc.T("已固定到收藏"), NoticeKind.Success);
            Persist();
        }
    }

    public void UnpinFavorite(string path)
    {
        int removed = _pinnedFavorites.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            SidebarVersion.Value++;
            TabsVersion.Value++;
            Notify(Awaf.Core.Loc.T("已从收藏移除"), NoticeKind.Info);
            Persist();
        }
    }

    public void TogglePinCurrentFolder()
    {
        if (IsRecycleView) { Notify(Awaf.Core.Loc.T("回收站是虚拟位置，不能固定到收藏；请还原项目后固定其所在文件夹。"), NoticeKind.Info); return; }
        if (IsArchiveView) { Notify(Awaf.Core.Loc.T("归档视图为虚拟位置，不能固定到收藏；请退出归档后再固定真实文件夹。"), NoticeKind.Info); return; }
        if (IsLibraryView) { Notify(Awaf.Core.Loc.T("聚合视图为虚拟位置，不能固定到收藏；请打开来源文件夹后再固定。"), NoticeKind.Info); return; }
        if (IsHome) { Notify(Awaf.Core.Loc.T("主页不需要固定。"), NoticeKind.Info); return; }
        string path = ActiveTabModel.Location;
        if (IsPinnedFavorite(path)) UnpinFavorite(path); else PinFavorite(path);
    }

    // ---- Opening entries -------------------------------------------------------------------------------

    public async Task OpenEntryAsync(FileEntry entry)
    {
        if (Locations.TryParseRecycleItemLocation(entry.Path, out _))
        {
            if (RecycleEntryForPath(entry.Path) is { } recycle)
                await RestoreRecycleEntriesAsync([recycle]).ConfigureAwait(true);
            return;
        }
        if (await TryOpenVirtualArchiveEntryAsync(entry, newTab: false).ConfigureAwait(true)) return;
        if (entry.IsDirectory)
        {
            await NavigateAsync(entry.Path).ConfigureAwait(true);
            return;
        }
        if (Locations.IsArchive(entry.Path))
        {
            await OpenFileWithShellAsync(entry.Path).ConfigureAwait(true);
            return;
        }
        if (CanBrowseArchive(entry))
        {
            await OpenArchiveAsync(entry.Path).ConfigureAwait(true);
            return;
        }
        await OpenFileWithShellAsync(entry.Path).ConfigureAwait(true);
    }

    public async Task OpenFileWithShellAsync(string path)
    {
        if (Locations.IsArchive(path))
        {
            await OpenArchiveEntryInShellAsync(path).ConfigureAwait(true);
            return;
        }
        try
        {
            var psi = new ProcessStartInfo(path) { UseShellExecute = true };
            Process.Start(psi);
            AddRecentFile(path);
            SidebarVersion.Value++;
            Persist();
        }
        catch (Exception ex)
        {
            Notify(Awaf.Core.Loc.T("无法打开此文件：") + ex.Message, NoticeKind.Error);
        }
        await Task.CompletedTask;
    }

    public async Task OpenEntryInNewTabAsync(FileEntry entry)
    {
        if (Locations.TryParseRecycleItemLocation(entry.Path, out _))
        {
            await OpenEntryAsync(entry).ConfigureAwait(true);
            return;
        }
        if (await TryOpenVirtualArchiveEntryAsync(entry, newTab: true).ConfigureAwait(true)) return;
        if (entry.IsDirectory)
        {
            await NewTabAsync(entry.Path).ConfigureAwait(true);
            return;
        }
        if (Locations.IsArchive(entry.Path))
        {
            await OpenFileWithShellAsync(entry.Path).ConfigureAwait(true);
            return;
        }
        if (CanBrowseArchive(entry))
        {
            await NewTabAsync(Locations.ArchiveLocation(entry.Path)).ConfigureAwait(true);
            return;
        }
        await OpenFileWithShellAsync(entry.Path).ConfigureAwait(true);
    }

    public void OpenLocationInNewTab(string location) => _ = NewTabAsync(location);

    public void RevealInExplorer(string path)
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return;
            var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
            if (Directory.Exists(path)) psi.Arguments = $"\"{path}\"";
            else psi.Arguments = $"/select,\"{path}\"";
            Process.Start(psi);
        }
        catch (Exception ex) { Notify(Awaf.Core.Loc.T("无法打开文件资源管理器：") + ex.Message, NoticeKind.Error); }
    }

    public void OpenInTerminal(string? folder = null)
    {
        if ((IsLibraryView || IsArchiveView || IsRecycleView) && folder is null)
        {
            Notify(IsRecycleView
                ? Awaf.Core.Loc.T("回收站是虚拟位置，无法直接打开终端；请先还原项目到原位置。")
                : IsArchiveView
                    ? Awaf.Core.Loc.T("归档视图是只读虚拟位置，无法直接打开终端；请退出归档后在真实文件夹中操作。")
                    : Awaf.Core.Loc.T("聚合视图是只读虚拟位置，无法直接打开终端；请打开来源文件夹后再操作。"), NoticeKind.Info);
            return;
        }
        folder = folder ?? CurrentFolder;
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            Notify(Awaf.Core.Loc.T("当前没有可用的文件夹。请先打开一个文件夹。"), NoticeKind.Info);
            return;
        }
        try
        {
            string escaped = folder.Replace("'", "''");
            var psi = new ProcessStartInfo("powershell.exe", $"-NoExit -Command \"Set-Location -LiteralPath '{escaped}'\"")
            {
                UseShellExecute = true,
                WorkingDirectory = folder,
            };
            Process.Start(psi);
        }
        catch (Exception ex) { Notify(Awaf.Core.Loc.T("无法打开终端：") + ex.Message, NoticeKind.Error); }
    }

    public void CopyPathToClipboard(string path) => _ = CopyTextAsync(path, Awaf.Core.Loc.T("路径已复制到剪贴板"));

    public async Task CopyTextAsync(string text, string? successMessage = null)
    {
        try
        {
            var clipboard = _uiRoot?.Input.Clipboard;
            if (clipboard is not null)
            {
                bool ok = await clipboard.SetTextAsync(text).ConfigureAwait(true);
                if (ok) { if (successMessage is not null) Notify(successMessage, NoticeKind.Success); return; }
            }
            var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -Command \"Set-Clipboard -Value '{text.Replace("'", "''")}'\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            Process.Start(psi);
            if (successMessage is not null) Notify(successMessage, NoticeKind.Success);
        }
        catch (Exception ex) { Notify(Awaf.Core.Loc.T("复制失败：") + ex.Message, NoticeKind.Error); }
    }

    // ---- Selection -------------------------------------------------------------------------------------

    public bool HandleRowClick(FileEntry entry, int index, KeyModifiers mods)
    {
        if (DualPaneEnabled.Peek() && ActivePane.Peek() != PaneSide.Primary) ActivatePane(PaneSide.Primary);
        if (ConsumeDragClickSuppression()) return false;
        bool ctrl = (mods & KeyModifiers.Control) != 0;
        bool shift = (mods & KeyModifiers.Shift) != 0;
        long now = Environment.TickCount64;
        bool isDouble = !ctrl && !shift && _lastRowClickPath.Length > 0 &&
            string.Equals(_lastRowClickPath, entry.Path, StringComparison.OrdinalIgnoreCase) &&
            now - _lastRowClickTick < 430;
        _lastRowClickTick = now;
        _lastRowClickPath = entry.Path;

        if (ctrl) ToggleSelection(entry.Path, index);
        else if (shift) SelectRange(index);
        else if (!isDouble) SelectSingle(entry.Path, index);

        if (isDouble) return true;
        return SingleClickOpen.Peek() && !ctrl && !shift;
    }

    public void SelectSingle(string path, int index = -1)
    {
        _selected.Clear();
        _selected.Add(path);
        _selectionAnchor = path;
        _selectionAnchorIndex = index >= 0 ? index : IndexOfRow(CurrentRows, path);
        _selectionCursorIndex = _selectionAnchorIndex;
        OnSelectionChanged();
        if (_selectionAnchorIndex >= 0) EnsureFileRowVisible(_selectionAnchorIndex);
    }

    public bool SelectPath(string path)
    {
        var rows = CurrentRows;
        int index = IndexOfRow(rows, path);
        if (index < 0) return false;
        SelectSingle(rows[index].Path, index);
        return true;
    }

    void ToggleSelection(string path, int index)
    {
        if (!_selected.Remove(path)) _selected.Add(path);
        _selectionAnchor = path;
        _selectionAnchorIndex = index;
        _selectionCursorIndex = index;
        OnSelectionChanged();
    }

    void SelectRange(int index)
    {
        var rows = CurrentRows;
        if (rows.Count == 0 || index < 0 || index >= rows.Count) return;
        int anchor = _selectionAnchorIndex;
        if (anchor < 0 || anchor >= rows.Count) anchor = index;
        _selected.Clear();
        int from = Math.Min(anchor, index);
        int to = Math.Max(anchor, index);
        for (int i = from; i <= to; i++) _selected.Add(rows[i].Path);
        _selectionCursorIndex = index;
        OnSelectionChanged();
    }

    public void SelectAll()
    {
        var rows = CurrentRows;
        _selected.Clear();
        foreach (var entry in rows) _selected.Add(entry.Path);
        if (rows.Count > 0)
        {
            _selectionAnchor = rows[0].Path;
            _selectionAnchorIndex = 0;
            _selectionCursorIndex = rows.Count - 1;
        }
        OnSelectionChanged();
    }

    public void ClearSelection()
    {
        if (_selected.Count == 0) return;
        ClearSelectionInternal(updatePreview: true);
    }

    void ClearSelectionInternal(bool updatePreview)
    {
        _selected.Clear();
        _selectionAnchor = "";
        _selectionAnchorIndex = -1;
        _selectionCursorIndex = -1;
        SelectionVersion.Value++;
        if (updatePreview)
        {
            CancelPreview();
            Preview.Value = new PreviewTargetState(null, false);
            if (QuickLookOpen.Peek()) CloseQuickLook();
        }
        SyncColumnsForSelection();
    }

    void OnSelectionChanged()
    {
        SelectionVersion.Value++;
        RefreshPreviewForSelection();
        if (QuickLookOpen.Peek())
        {
            var selected = SelectedEntries();
            if (selected.Count == 1) _ = LoadQuickAsync(selected[0].Path); else CloseQuickLook();
        }
        SyncColumnsForSelection();
    }

    // ---- Preview pane & Quick Look ---------------------------------------------------------------------

    void RefreshPreviewForSelection()
    {
        if (_selected.Count != 1)
        {
            CancelPreview();
            Preview.Value = new PreviewTargetState(null, false);
            return;
        }
        var selected = SelectedEntries();
        if (selected.Count != 1)
        {
            CancelPreview();
            Preview.Value = new PreviewTargetState(null, false);
            return;
        }
        if (!ShowPreview.Peek())
        {
            CancelPreview();
            Preview.Value = new PreviewTargetState(null, false);
            return;
        }
        _ = LoadPreviewAsync(selected[0].Path);
    }

    void CancelPreview()
    {
        _previewGeneration++;
        var cts = _previewCts;
        _previewCts = null;
        if (cts is not null) { try { cts.Cancel(); } catch { } cts.Dispose(); }
    }

    async Task LoadPreviewAsync(string path)
    {
        CancelPreview();
        int generation = _previewGeneration;
        var cts = new CancellationTokenSource();
        _previewCts = cts;
        Preview.Value = new PreviewTargetState(null, true, path);
        PreviewData? data = null;
        try
        {
            var knownEntry = FindArchiveEntryForPreview(path);
            data = await ResolvePreviewDataAsync(path, knownEntry, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { data = new PreviewData(path, Path.GetFileName(path), PreviewKind.Error, FileKind.Other, 0, DateTime.MinValue, DateTime.MinValue, Message: ex.Message); }
        if (generation != _previewGeneration || _disposed) return;
        Preview.Value = new PreviewTargetState(data, false, path);
        SchedulePostUseMemoryTrim();
    }

    public void TogglePreview()
    {
        bool wasPreview = ShowPreview.Peek();
        ShowPreview.Value = !wasPreview;
        if (ShowPreview.Peek()) RefreshPreviewForSelection();
        else
        {
            CancelPreview();
            Preview.Value = new PreviewTargetState(null, false);
            SchedulePostUseMemoryTrim();
        }
        SyncSecondaryPreviewVisibility();
        Persist();
    }

    public void OpenQuickLook()
    {
        if (QuickLookOpen.Peek()) return;
        ResetQuickLookFindForContentChange();
        var selected = ActivePaneSelectedEntries();
        if (selected.Count == 0)
        {
            var rows = ActivePaneRows;
            if (rows.Count == 0) return;
            SelectActivePaneSingle(rows[0].Path, 0);
            selected = ActivePaneSelectedEntries();
        }
        if (selected.Count != 1)
        {
            Notify(Awaf.Core.Loc.T("请选择一个项目进行快速预览。"), NoticeKind.Info);
            return;
        }
        QuickLookOpen.Value = true;
        ResetQuickLookZoom();
        _ = LoadQuickAsync(selected[0].Path);
    }

    public void CloseQuickLook()
    {
        ResetQuickLookZoom();
        ResetQuickLookFindForContentChange();
        bool wasOpen = QuickLookOpen.Peek();
        if (!wasOpen && _quickCts is null && QuickLook.Value.Data is null) return;
        QuickLookOpen.Value = false;
        CancelQuick();
        QuickLook.Value = new PreviewTargetState(null, false);
        if (wasOpen) RestoreAppFocusSoon();
        SchedulePostUseMemoryTrim();
    }

    void CancelQuick()
    {
        _quickGeneration++;
        var cts = _quickCts;
        _quickCts = null;
        if (cts is not null) { try { cts.Cancel(); } catch { } cts.Dispose(); }
    }

    async Task LoadQuickAsync(string path)
    {
        CancelQuick();
        ResetQuickLookZoom();
        ResetQuickLookFindForContentChange();
        int generation = _quickGeneration;
        var cts = new CancellationTokenSource();
        _quickCts = cts;
        QuickLook.Value = new PreviewTargetState(null, true, path);
        PreviewData? data = null;
        try
        {
            var knownEntry = FindArchiveEntryForPreview(path);
            data = await ResolvePreviewDataAsync(path, knownEntry, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { data = new PreviewData(path, Path.GetFileName(path), PreviewKind.Error, FileKind.Other, 0, DateTime.MinValue, DateTime.MinValue, Message: ex.Message); }
        if (generation != _quickGeneration || _disposed) return;
        QuickLook.Value = new PreviewTargetState(data, false, path);
        SchedulePostUseMemoryTrim();
    }

    public void QuickLookStep(int delta)
    {
        var rows = ActivePaneRows;
        if (rows.Count == 0) return;
        var selectedNow = ActivePaneSelectedEntries();
        string? currentPath = QuickLook.Value.Data?.Path ?? (selectedNow.Count > 0 ? selectedNow[0].Path : null);
        int index = currentPath is null ? -1 : IndexOfRow(rows, currentPath);
        if (index < 0) index = 0;
        int next = (index + delta + rows.Count) % rows.Count;
        SelectActivePaneSingle(rows[next].Path, next);
        var selected = ActivePaneSelectedEntries();
        if (selected.Count == 1) _ = LoadQuickAsync(selected[0].Path);
    }

    public async Task ActivateQuickLookAsync()
    {
        var selected = ActivePaneSelectedEntries();
        if (selected.Count != 1) return;
        var entry = selected[0];
        CloseQuickLook();
        await OpenActivePaneEntryAsync(entry).ConfigureAwait(true);
    }

    // ---- Sorting, filter & view ------------------------------------------------------------------------

    void RememberCurrentFolderView()
    {
        if (IsHome) return;
        string key = AwafSettings.NormalizeFolderKey(ActiveTabModel.Location);
        if (key.Length == 0) return;
        if (!_folderViews.ContainsKey(key) && _folderViews.Count >= AwafSettings.MaxFolderViews)
        {
            string? oldest = _folderViews.Keys.FirstOrDefault();
            if (oldest is not null) _folderViews.Remove(oldest);
        }
        _folderViews[key] = new FolderViewPreference
        {
            View = ViewModeKey(ViewMode.Peek()),
            SortColumn = SortColumn.Peek().ToString(),
            SortDescending = SortDescending.Peek(),
        };
        FolderViewsVersion.Value++;
    }

    string? FindSavedFolderViewKey(string location)
    {
        string? key = AwafSettings.NormalizeFolderKey(location);
        if (key.Length == 0) return null;
        for (int depth = 0; depth < 48; depth++)
        {
            if (_folderViews.ContainsKey(key)) return key;
            string? parent = Path.GetDirectoryName(key);
            if (string.IsNullOrEmpty(parent)) break;
            string parentKey = AwafSettings.NormalizeFolderKey(parent);
            if (parentKey.Length == 0 || string.Equals(parentKey, key, StringComparison.OrdinalIgnoreCase)) break;
            key = parentKey;
        }
        return null;
    }

    /// <summary>Restores the remembered view and sort for a folder, inheriting from the nearest saved ancestor.</summary>
    void ApplyFolderViewPreference(string location)
    {
        if (Locations.IsHome(location)) return;
        string? key = FindSavedFolderViewKey(location);
        if (key is null || !_folderViews.TryGetValue(key, out var pref)) return;
        ViewMode.Value = ParseViewMode(pref.View);
        SortColumn.Value = Enum.TryParse<SortColumn>(pref.SortColumn, true, out var sort) ? sort : Awaf.Core.SortColumn.Name;
        SortDescending.Value = pref.SortDescending;
    }

    static string ViewModeKey(Awaf.App.ViewMode mode) => mode switch
    {
        Awaf.App.ViewMode.Icons => "icons",
        Awaf.App.ViewMode.List => "list",
        Awaf.App.ViewMode.Photos => "photos",
        Awaf.App.ViewMode.Columns => "columns",
        _ => "details",
    };

    static Awaf.App.ViewMode ParseViewMode(string? value) => (value ?? "").Trim().ToLowerInvariant() switch
    {
        "icons" => Awaf.App.ViewMode.Icons,
        "list" => Awaf.App.ViewMode.List,
        "photos" => Awaf.App.ViewMode.Photos,
        "columns" => Awaf.App.ViewMode.Columns,
        _ => Awaf.App.ViewMode.Details,
    };

    public int FolderViewCount => _folderViews.Count;

    public void ClearFolderViews()
    {
        if (_folderViews.Count == 0) return;
        _folderViews.Clear();
        FolderViewsVersion.Value++;
        Persist();
        Notify(Awaf.Core.Loc.T("已清除文件夹视图记忆；当前视图保持不变。"), NoticeKind.Info);
    }

    public void SetSort(SortColumn column, bool? descending = null)
    {
        if (SortColumn.Peek() == column)
            SortDescending.Value = descending ?? !SortDescending.Peek();
        else
        {
            SortColumn.Value = column;
            SortDescending.Value = descending ?? false;
        }
        RecomputeListingEntries();
        RememberCurrentFolderView();
        Persist();
    }

    public void SetViewMode(ViewMode mode)
    {
        if ((IsLibraryView || IsArchiveView || IsRecycleView) && mode == Awaf.App.ViewMode.Columns)
        {
            Notify(IsRecycleView
                ? Awaf.Core.Loc.T("回收站视图不支持分栏（Columns）视图，已改用详细信息视图。")
                : IsArchiveView
                    ? Awaf.Core.Loc.T("归档视图不支持分栏（Columns）视图，已改用详细信息视图。")
                    : Awaf.Core.Loc.T("聚合视图不支持分栏（Columns）视图，已改用详细信息视图。"), NoticeKind.Info);
            mode = Awaf.App.ViewMode.Details;
        }
        if (ViewMode.Peek() == mode) return;
        CancelDragInternal(suppressClick: false);
        bool wasThumbnailView = ViewMode.Peek() is Awaf.App.ViewMode.Icons or Awaf.App.ViewMode.Photos;
        ViewMode.Value = mode;
        ResetFileScrollWindow();
        if (wasThumbnailView && mode is Awaf.App.ViewMode.Details or Awaf.App.ViewMode.List or Awaf.App.ViewMode.Columns)
            ClearThumbnails();
        if (mode == Awaf.App.ViewMode.Columns) SyncColumnsForSelection();
        else ResetColumnPanes();
        RememberCurrentFolderView();
        Persist();
    }

    public void SetFilter(string value)
    {
        value ??= "";
        if (string.Equals(Filter.Peek(), value, StringComparison.Ordinal)) return;
        if (Search.Peek() is not null) CancelSearchInternal(clearState: true);
        Filter.Value = value;
        RecomputeListingEntries();
    }

    public void ClearFilter()
    {
        if (Search.Peek() is not null) CancelSearchInternal(clearState: true);
        if (Filter.Peek().Length == 0) return;
        Filter.Value = "";
        RecomputeListingEntries();
    }

    void RecomputeListingEntries()
    {
        if (IsRecycleView) { RecomputeRecycleListing(); return; }
        var listing = Listing.Peek();
        if (listing.Loading || listing.Error is not null || Locations.IsHome(listing.Path)) return;
        var entries = FileSorter.Apply(listing.AllEntries, BuildListOptions(Filter.Peek()));
        Listing.Value = listing with { Entries = entries };
        ResetFileScrollWindow();
        // Drop hidden selections that no longer match the filter.
        var visible = new HashSet<string>(entries.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
        if (_selected.RemoveWhere(p => !visible.Contains(p)) > 0)
        {
            OnSelectionChanged();
        }
        else if (_selected.Count == 0 && entries.Count > 0)
        {
            // keep free selection after filtering; the user can pick a result.
        }
        if (ViewMode.Peek() == Awaf.App.ViewMode.Columns) SyncColumnsForSelection();
    }

    public void ToggleHidden()
    {
        ShowHidden.Value = !ShowHidden.Peek();
        Persist();
        _ = RefreshAfterViewOptionChangeAsync();
    }

    public void ToggleShowExtensions()
    {
        ShowExtensions.Value = !ShowExtensions.Peek();
        TabsVersion.Value++;
        Persist();
    }

    public void ToggleFoldersFirst()
    {
        FoldersFirst.Value = !FoldersFirst.Peek();
        RecomputeListingEntries();
        Persist();
    }

    public void ToggleReduceMotion()
    {
        ReduceMotion.Value = !ReduceMotion.Peek();
        Persist();
    }

    public void ToggleSingleClickOpen()
    {
        SingleClickOpen.Value = !SingleClickOpen.Peek();
        Persist();
    }

    /// <summary>
    /// Toggles background recursive folder-size calculation (size column / tooltip / properties dialog).
    /// Turning it off cancels in-flight calculations and clears cached totals so large trees cannot peg the CPU;
    /// turning it back on bumps the size version so visible folder rows request sizes again.
    /// </summary>
    public void ToggleComputeFolderSizes()
    {
        ComputeFolderSizes.Value = !ComputeFolderSizes.Peek();
        if (!ComputeFolderSizes.Peek())
        {
            InvalidateFolderSizes();
        }
        else
        {
            FolderSizeVersion.Value++;
        }
        Persist();
    }

    public void SetSettingsQuery(string value)
    {
        string next = value ?? "";
        if (string.Equals(SettingsQuery.Peek(), next, StringComparison.Ordinal)) return;
        SettingsQuery.Value = next;
    }

    public static string NormalizeSettingsCategory(string? category)
    {
        string key = (category ?? "").Trim().ToLowerInvariant();
        return Array.IndexOf(SettingsCategoryIds, key) >= 0 ? key : "appearance";
    }

    public void SetUiLanguage(string? setting)
    {
        string normalized = Awaf.Core.Loc.NormalizeLanguageSetting(setting);
        UiLanguageSetting.Value = normalized;
        AppLanguage resolved = Awaf.Core.Loc.ResolveLanguage(normalized);
        AppLoc.Set(resolved);
        Language.Value = resolved;
        Persist();
        RefreshTrayTooltip();
    }

    public void SetSettingsCategory(string? category)
    {
        string next = NormalizeSettingsCategory(category);
        if (string.Equals(SettingsCategory.Peek(), next, StringComparison.Ordinal)) return;
        SettingsCategory.Value = next;
    }

    async Task RefreshAfterViewOptionChangeAsync()
    {
        if (IsHome) return;
        await RefreshAsync().ConfigureAwait(true);
    }

    public void ToggleTheme()
    {
        IsLight.Value = !IsLight.Peek();
        Persist();
    }

    public void SetLight(bool light)
    {
        if (IsLight.Peek() == light) return;
        IsLight.Value = light;
        Persist();
    }

    public void SetAccent(string accent)
    {
        accent = ThemeRuntime.NormalizeAccent(accent);
        bool accentChanged = !string.Equals(Accent.Peek(), accent, StringComparison.Ordinal);
        bool customActive = AccentCustom.Peek().Length > 0;
        if (!accentChanged && !customActive) return;
        Accent.Value = accent;
        if (customActive)
        {
            AccentCustom.Value = "";
            ThemeAccentDraft.Value = "";
            ThemeRuntime.ApplyDynamicTheme(this);
        }
        Persist();
    }

    public void SetThemePreset(string preset)
    {
        preset = ThemeRuntime.NormalizePreset(preset);
        if (string.Equals(ThemePreset.Peek(), preset, StringComparison.Ordinal)) return;
        ThemePreset.Value = preset;
        ThemeRuntime.ApplyDynamicTheme(this);
        Persist();
    }

    /// <summary>Toggles the flat, classic-Explorer Solid color mode. Works with any preset/accent/density and persists immediately.</summary>
    public void SetSolidMode(bool solid)
    {
        solid = ThemeSettingValues.NormalizeSolidMode(solid);
        if (SolidMode.Peek() == solid) return;
        SolidMode.Value = solid;
        OnSolidModeChanged(solid);
        Persist();
    }

    public void ToggleSolidMode() => SetSolidMode(!SolidMode.Peek());

    public bool SetAccentCustom(string? hex)
    {
        if (!ThemeRuntime.TryNormalizeAccentCustom(hex, out string normalized)) return false;
        ThemeAccentDraft.Value = normalized;
        bool changed = !string.Equals(AccentCustom.Peek(), normalized, StringComparison.Ordinal);
        AccentCustom.Value = normalized;
        ThemeRuntime.ApplyDynamicTheme(this);
        if (changed) Persist();
        return true;
    }

    public void ClearAccentCustom()
    {
        ThemeAccentDraft.Value = "";
        if (AccentCustom.Peek().Length == 0) return;
        AccentCustom.Value = "";
        ThemeRuntime.ApplyDynamicTheme(this);
        Persist();
    }

    public void SetGlassOpacity(double opacity)
    {
        opacity = ThemeRuntime.NormalizeGlassOpacity(opacity);
        if (Math.Abs(GlassOpacity.Peek() - opacity) < 0.0001) return;
        GlassOpacity.Value = opacity;
        ThemeRuntime.ApplyDynamicTheme(this);
        Persist();
    }

    public void SetDensity(string density)
    {
        density = ThemeRuntime.NormalizeDensity(density);
        if (string.Equals(Density.Peek(), density, StringComparison.Ordinal)) return;
        Density.Value = density;
        ResetFileScrollWindow();
        Persist();
    }

    /// <summary>Resets Theme Studio appearance (preset, solid mode, custom accent, glass, density, backdrop image and opacity) while preserving theme mode, accent choice and unrelated settings.</summary>
    public void ResetAppearance()
    {
        bool changed = false;
        bool solidChanged = false;
        bool defaultSolid = ThemeSettingValues.DefaultSolidMode;
        if (!string.Equals(ThemePreset.Peek(), "classic", StringComparison.Ordinal)) { ThemePreset.Value = "classic"; changed = true; }
        if (SolidMode.Peek() != defaultSolid) { SolidMode.Value = defaultSolid; solidChanged = true; changed = true; }
        if (AccentCustom.Peek().Length > 0) { AccentCustom.Value = ""; changed = true; }
        if (ThemeAccentDraft.Peek().Length > 0) ThemeAccentDraft.Value = "";
        if (Math.Abs(GlassOpacity.Peek() - ThemeRuntime.DefaultGlassOpacity) > 0.0001) { GlassOpacity.Value = ThemeRuntime.DefaultGlassOpacity; changed = true; }
        if (!string.Equals(Density.Peek(), "comfortable", StringComparison.Ordinal)) { Density.Value = "comfortable"; changed = true; }
        if (ResetBackdropForAppearance()) changed = true;
        if (solidChanged) OnSolidModeChanged(defaultSolid);
        ThemeRuntime.ApplyDynamicTheme(this);
        ResetFileScrollWindow();
        if (changed) Persist();
    }

    // ---- Search ----------------------------------------------------------------------------------------

    public void CommitSearch()
    {
        if (IsArchiveView)
        {
            Notify(Awaf.Core.Loc.T("归档视图支持实时筛选，但不支持递归搜索；请直接输入关键词筛选，或解压/退出归档后搜索。"), NoticeKind.Info);
            return;
        }
        if (IsLibraryView)
        {
            Notify(Awaf.Core.Loc.T("聚合视图支持实时筛选，但不支持递归搜索；请直接输入关键词筛选，或打开来源文件夹后搜索。"), NoticeKind.Info);
            return;
        }
        string query = Filter.Peek().Trim();
        if (query.Length == 0)
        {
            if (Search.Peek() is not null) ClearSearch();
            return;
        }
        if (Search.Peek() is not null) CancelSearchInternal(clearState: true);
        string root = IsHome ? PathUtil.HomeDirectory : ActiveTabModel.Location;
        if (!Directory.Exists(root))
        {
            Notify(Awaf.Core.Loc.T("当前位置不存在，无法搜索。"), NoticeKind.Error);
            return;
        }
        CancelSearchCts();
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        int generation = ++_searchGeneration;
        var state = new SearchState { Root = root, Query = query, Running = true, Cts = cts };
        Search.Value = state;
        ResetFileScrollWindow();
        _selected.Clear();
        SelectionVersion.Value++;
        CancelPreview();
        Preview.Value = new PreviewTargetState(null, false);
        ClearThumbnails();
        ResetColumnPanes();
        _ = RunSearchAsync(state, generation, cts.Token);
    }

    async Task RunSearchAsync(SearchState state, int generation, CancellationToken ct)
    {
        SearchOutcome outcome;
        try
        {
            bool hidden = ShowHidden.Peek();
            var progress = new SearchIndexProgress(p => OnSearchIndexProgress(state, generation, p));
            if (_indexWorkerOptions is not null && GetIndexWorkerClient() is { } workerClient)
            {
                // Route current-folder search through the same resident worker as Quick Search so opening Ctrl+F
                // repeatedly reuses the in-memory index (with watcher updates) instead of rebuilding it per query.
                IndexWorkerSearchResult detailed = await workerClient.SearchDetailedAsync(
                    state.Root, state.Query, hidden, maxResults: 1000, progress, ct).ConfigureAwait(false);
                outcome = detailed.Outcome;
            }
            else
            {
                outcome = await FileIndexService.SearchUsingIndexAsync(
                    state.Root, state.Query, hidden, maxResults: 1000, progress: progress, ct: ct, indexDirectory: _searchIndexDirectory).ConfigureAwait(false);
            }
            await SwitchToUiThread();
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            outcome = new SearchOutcome(state.Root, state.Query, [], 0, false, TimeSpan.Zero, ex.Message);
        }
        if (generation != _searchGeneration || _disposed) return;
        state.Running = false;
        state.BuildingIndex = false;
        state.Outcome = outcome;
        Search.Value = null; // force State change notification
        Search.Value = state;
        ResetFileScrollWindow();
        if (outcome.Error is not null) Notify(Awaf.Core.Loc.T("搜索未完成：") + outcome.Error, NoticeKind.Error);
        SchedulePostUseMemoryTrim();
    }

    void OnSearchIndexProgress(SearchState state, int generation, IndexBuildProgress progress)
    {
        void Apply()
        {
            if (_disposed || generation != _searchGeneration || !state.Running || Search.Peek() != state) return;
            state.BuildingIndex = true;
            state.IndexedEntries = progress.EntriesFound;
            state.IndexedDirectories = progress.DirectoriesScanned;
            state.ProgressFolder = progress.CurrentFolder;
            Search.Value = null; // force State change notification
            Search.Value = state;
        }

        var dispatcher = _uiRoot?.Host?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess()) dispatcher.Post(Apply);
        else Apply();
    }

    sealed class SearchIndexProgress(Action<IndexBuildProgress> onProgress) : IProgress<IndexBuildProgress>
    {
        public void Report(IndexBuildProgress value) => onProgress(value);
    }

    public void ClearSearch()
    {
        CancelSearchInternal(clearState: true);
        if (Filter.Peek().Length > 0) Filter.Value = "";
        RecomputeListingEntries();
        ResetFileScrollWindow();
        SelectionVersion.Value++;
        RefreshPreviewForSelection();
        SyncColumnsForSelection();
    }

    void CancelSearchInternal(bool clearState)
    {
        bool hadSearch = _searchCts is not null || Search.Peek() is not null;
        CancelSearchCts();
        _searchGeneration++;
        if (clearState) Search.Value = null;
        if (hadSearch) SchedulePostUseMemoryTrim();
    }

    void CancelSearchCts()
    {
        var cts = _searchCts;
        _searchCts = null;
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
        // Do not dispose immediately: a background search may still be unwinding.
    }
}
