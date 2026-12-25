using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class IndexDiagnosticsUiTests
{
    static AwafStore NewStore(string indexDir, FileIndexWorkerClientOptions? workerOptions = null)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(
            persist: false,
            restoreSession: false,
            autoLoad: false,
            indexDirectory: indexDir,
            indexWorkerOptions: workerOptions);
    }

    static bool WaitDone(HeadlessApp app, AwafStore store, int minResults = 1, int timeoutMs = 15000) =>
        app.WaitUntil(() => !store.QuickSearchLoading.Peek() && store.QuickSearchResults.Peek().Count >= minResults, timeoutMs);

    static void ScrollTo(HeadlessApp app, string id)
    {
        var target = app.RequireById(id);
        var scroll = app.Descendants().FirstOrDefault(e => e.Classes.Contains("settings-scroll"));
        var controller = scroll?.ScrollController ?? scroll?.GetScrollContainer();
        if (scroll is null || controller is null) return;
        double desired = target.BoundingRect.Y + controller.OffsetY - scroll.BoundingRect.Y - 180;
        desired = Math.Clamp(desired, 0, Math.Max(0, controller.MaxOffset.Y));
        _ = controller.ScrollTo(controller.OffsetX, desired, AwAUI.UI.ScrollAnimation.Instant);
        app.Pump(3);
    }

    static void ClickSetting(HeadlessApp app, string id)
    {
        ScrollTo(app, id);
        app.Click(app.RequireById(id));
        app.Pump(3);
    }

    static IndexRootState UsnRoot(string root, int entries, int directories, bool truncated = false, string? lastError = null) => new(
        Root: root,
        State: "fresh",
        Fresh: true,
        Refreshing: false,
        Loaded: true,
        BuiltAtUtcTicks: new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).Ticks,
        EntryCount: entries,
        DirectoriesScanned: directories,
        Truncated: truncated,
        Persisted: true,
        WatcherActive: true,
        DirtyFolderCount: 0,
        LastError: lastError,
        EngineMode: "usn",
        UsnAvailable: true,
        UsnUnavailableReason: null,
        LastUsn: 123456,
        JournalId: 7,
        LastSyncUtcTicks: new DateTime(2026, 1, 2, 3, 4, 6, DateTimeKind.Utc).Ticks);

    static IndexRootState ScanFallbackRoot(string root, int entries, int directories, string reason, bool truncated = false, string? lastError = null) => new(
        Root: root,
        State: "fresh",
        Fresh: true,
        Refreshing: false,
        Loaded: true,
        BuiltAtUtcTicks: new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).Ticks,
        EntryCount: entries,
        DirectoriesScanned: directories,
        Truncated: truncated,
        Persisted: true,
        WatcherActive: false,
        DirtyFolderCount: 0,
        LastError: lastError,
        EngineMode: "scan",
        UsnAvailable: false,
        UsnUnavailableReason: reason,
        LastUsn: 0,
        JournalId: 0,
        LastSyncUtcTicks: 0);

    // ---- Formatting helpers --------------------------------------------------------------------------

    [Fact]
    public void Formatter_CompactCountsTransportAndRootSummaries()
    {
        Assert.Equal("0", IndexDiagnosticsFormatter.FormatCompactCount(0));
        Assert.Equal("999", IndexDiagnosticsFormatter.FormatCompactCount(999));
        Assert.Equal("1.5k", IndexDiagnosticsFormatter.FormatCompactCount(1500));
        Assert.Equal("368k", IndexDiagnosticsFormatter.FormatCompactCount(367_900));
        Assert.Equal("1.44M", IndexDiagnosticsFormatter.FormatCompactCount(1_444_398));
        Assert.Equal("1.83M", IndexDiagnosticsFormatter.FormatCompactCount(1_833_468));
        Assert.Equal("1M", IndexDiagnosticsFormatter.FormatCompactCount(999_999));
        Assert.Equal("1 GiB", IndexDiagnosticsFormatter.FormatBytes(1L << 30));
        Assert.Equal("640 MiB", IndexDiagnosticsFormatter.FormatBytes(640L * 1024 * 1024));

        IndexRootState usn = UsnRoot(@"C:\", 1_444_398, 367_900);
        Assert.Equal("索引：USN · 1.44M 条 / 368k 目录", IndexDiagnosticsFormatter.FormatRootSummary(usn));
        Assert.Contains("索引已截断", IndexDiagnosticsFormatter.FormatRootSummary(usn with { Truncated = true }));
        Assert.Contains("引擎 USN", IndexDiagnosticsFormatter.FormatRootDetail(usn));

        IndexRootState fallback = ScanFallbackRoot(@"C:\", 1_444_398, 367_900, "需要管理员权限。");
        Assert.Equal("扫描回退：需要管理员权限。 · 1.44M 条 / 368k 目录", IndexDiagnosticsFormatter.FormatRootSummary(fallback));

        var missing = new IndexRootState(@"Z:\", "missing", false, false, false, 0, 0, 0, false, false, false, 0, "位置不存在。");
        Assert.Equal("扫描回退：位置不存在。", IndexDiagnosticsFormatter.FormatRootSummary(missing));

        var status = new IndexWorkerStatus(
            4321, @"C:\index", 600, 2_500_000, 500_000, 64, 4, 1L << 30, 2,
            640L * 1024 * 1024, 900L * 1024 * 1024, [usn, fallback], true, DateTime.UtcNow.Ticks);
        var workerSnapshot = new IndexDiagnosticsSnapshot(
            IndexDiagnosticsTransport.WorkerProcess, true, true, 4321, false, false, status, [usn, fallback], null, DateTime.UtcNow);
        Assert.Contains("独立索引工作进程", IndexDiagnosticsFormatter.FormatTransport(workerSnapshot));
        Assert.Contains("PID 4321", IndexDiagnosticsFormatter.FormatTransport(workerSnapshot));
        var fallbackSnapshot = workerSnapshot with
        {
            Transport = IndexDiagnosticsTransport.InProcessFallback,
            WorkerProcessRunning = false,
            WorkerProcessId = null,
            InProcessFallback = true,
        };
        Assert.Contains("进程内回退", IndexDiagnosticsFormatter.FormatTransport(fallbackSnapshot));
        Assert.Contains("未启用独立索引工作进程", IndexDiagnosticsFormatter.FormatTransport(IndexDiagnosticsSnapshot.Empty));

        var statusUsn = new QuickSearchRootStatus(@"C:\", true, true, 1, 367_900, false, null);
        Assert.Equal(
            "索引：USN · 1.44M 条 / 368k 目录",
            IndexDiagnosticsFormatter.FormatQuickSearchSummary([statusUsn], [usn], false, false, 0, 0, null));
        Assert.Contains(
            "索引已截断",
            IndexDiagnosticsFormatter.FormatQuickSearchSummary([statusUsn], [usn with { Truncated = true }], false, false, 0, 0, null));

        var statusFallback = new QuickSearchRootStatus(@"F:\", true, true, 1, 123, false, null);
        var usnStatus = new QuickSearchRootStatus(@"C:\", true, true, 1, 367_900, false, null);
        string mixed = IndexDiagnosticsFormatter.FormatQuickSearchSummary(
            [usnStatus, statusFallback],
            [usn, fallback with { Root = @"F:\" }],
            false, false, 0, 0, null);
        Assert.Contains("索引：USN + 扫描", mixed);
        Assert.Contains("需要管理员权限。", mixed);
        Assert.Contains("2/2 根", mixed);

        var directStatus = new QuickSearchRootStatus(@"Z:\", true, false, 0, 10, false, "位置不存在。");
        Assert.Equal(
            "扫描回退：位置不存在。",
            IndexDiagnosticsFormatter.FormatQuickSearchSummary([directStatus], [], false, false, 0, 0, null));

        string detail = IndexDiagnosticsFormatter.FormatQuickSearchDetail(
            workerSnapshot with { Roots = [usn, fallback with { Root = @"F:\" }] },
            [usnStatus, statusFallback]);
        Assert.Contains("当前引擎：独立索引工作进程", detail);
        Assert.Contains(@"C:\：索引：USN", detail);
        Assert.Contains(@"F:\：扫描回退：需要管理员权限。", detail);
        Assert.Equal("USN+扫描", IndexDiagnosticsFormatter.EngineBadge([usnStatus, statusFallback], [usn, fallback with { Root = @"F:\" }], false, false));
        Assert.Equal("直接扫描", IndexDiagnosticsFormatter.EngineBadge([directStatus], [], false, false));
    }

    // ---- Quick Search diagnostics --------------------------------------------------------------------

    [Fact]
    public void QuickSearch_DiagnosticLine_ShowsFallbackUsnCoverageTruncationAndZeroDiagnostics()
    {
        using var ws = new TempWorkspace("index-diag-qs");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        ws.Write("root/report.txt", "report");
        ws.Write("root/sub/report-two.md", "report two");
        var workerOptions = new FileIndexWorkerClientOptions
        {
            InProcess = true,
            Worker = new IndexWorkerOptions
            {
                IndexDirectory = indexDir,
                EnableWatchers = false,
                EnableUsn = true,
                IdleTrim = TimeSpan.Zero,
            },
        };
        using var store = NewStore(indexDir, workerOptions);
        store.SetQuickSearchRoots(root);
        using var app = HeadlessApp.Start(store);
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(3);
        store.SetQuickSearchQuery("report");
        Assert.True(WaitDone(app, store, 2));
        app.Pump(3);

        Assert.NotNull(app.FindById("quick-search-index-detail"));
        Assert.NotNull(app.FindById("quick-search-index-badge"));
        Assert.NotNull(app.FindById("quick-search-status"));
        Assert.Equal("索引就绪", store.QuickSearchIndexIndicator);
        string fallbackText = store.QuickSearchIndexDiagnosticText;
        Assert.Contains("扫描回退", fallbackText);
        Assert.Contains("条", fallbackText);
        Assert.Contains("目录", fallbackText);
        string detailContent = app.RequireById("quick-search-index-detail").TextContent;
        Assert.Contains(fallbackText, detailContent);
        Assert.Equal("扫描", app.RequireById("quick-search-index-badge").TextContent);
        string tooltip = app.RequireById("quick-search-index-detail").GetAttribute("title") ?? "";
        Assert.Contains("当前引擎", tooltip);
        Assert.Contains(root, tooltip);
        Assert.Equal("note", app.RequireById("quick-search-index-detail").GetAttribute("role"));

        // Wait for the one-time auto status refresh to settle before injecting the mocked snapshot.
        Assert.True(app.WaitUntil(() => store.CurrentIndexDiagnostics.RefreshedAtUtc is not null, 5000));

        // Inject a mocked worker snapshot (as if the worker had built a USN-backed full-drive index).
        string normalizedRoot = PathUtil.NormalizeOrThrow(root);
        IndexRootState usnState = UsnRoot(normalizedRoot, 1_444_398, 367_900, truncated: true);
        var status = new IndexWorkerStatus(
            4321, indexDir, 600, 2_500_000, 500_000, 64, 4, 1L << 30, 1,
            300L * 1024 * 1024, 400L * 1024 * 1024, [usnState], true, DateTime.UtcNow.Ticks);
        store.SeedIndexDiagnosticsForTests(status, IndexDiagnosticsTransport.WorkerProcess, workerProcessId: 4321);
        app.Pump(4);

        string usnText = store.QuickSearchIndexDiagnosticText;
        Assert.Contains("索引：USN", usnText);
        Assert.Contains("1.44M 条 / 368k 目录", usnText);
        Assert.Contains("索引已截断", usnText);
        Assert.Contains(usnText, app.RequireById("quick-search-index-detail").TextContent);
        Assert.Equal("USN", app.RequireById("quick-search-index-badge").TextContent);
        string usnTooltip = app.RequireById("quick-search-index-detail").GetAttribute("title") ?? "";
        Assert.Contains("独立索引工作进程", usnTooltip);
        Assert.Contains("PID 4321", usnTooltip);

        // Content mode shows direct scanning clearly (does not read the filename index).
        store.ClearQuickSearchState();
        store.SetQuickSearchMode(QuickSearchMode.Content);
        app.Pump(4);
        Assert.Equal("内容搜索：直接扫描（不读取文件名索引）", store.QuickSearchIndexDiagnosticText);
        Assert.Contains("内容搜索：直接扫描", app.RequireById("quick-search-index-detail").TextContent);
        Assert.Equal("内容扫描", app.RequireById("quick-search-index-badge").TextContent);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        // Dark / light / solid render diagnostics without UI warnings or errors.
        store.SetQuickSearchMode(QuickSearchMode.FileName);
        app.Pump(3);
        store.SetLight(true);
        app.Pump(4);
        Assert.NotNull(app.FindById("quick-search-index-detail"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetLight(false);
        app.Pump(3);
        store.SetSolidMode(true);
        app.Pump(4);
        Assert.NotNull(app.FindById("quick-search-index-detail"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetSolidMode(false);
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    // ---- Settings diagnostics section ----------------------------------------------------------------

    [Fact]
    public void Settings_IndexSection_ShowsSeededRootsWorkerStatusAndZeroDiagnostics()
    {
        using var ws = new TempWorkspace("index-diag-settings-seeded");
        string indexDir = ws.Dir("index");
        string background = ws.Dir("background");
        ws.Write("background/keep.txt", "keep");
        using var store = NewStore(indexDir);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        IndexRootState usn = UsnRoot(@"C:\", 1_444_398, 367_900);
        IndexRootState fallback = ScanFallbackRoot(
            @"F:\", 1_833_468, 467_000, "需要管理员权限（未提权）。", truncated: true, lastError: "部分目录无法访问。");
        var status = new IndexWorkerStatus(
            4321, @"C:\temp\awaf-index", 600, 2_500_000, 500_000, 64, 4, 1L << 30, 2,
            640L * 1024 * 1024, 900L * 1024 * 1024, [fallback, usn], true,
            new DateTime(2026, 1, 2, 3, 4, 6, DateTimeKind.Utc).Ticks);
        store.SeedIndexDiagnosticsForTests(
            status,
            IndexDiagnosticsTransport.WorkerProcess,
            workerProcessId: 4321,
            refreshedAtUtc: new DateTime(2026, 1, 2, 3, 4, 7, DateTimeKind.Utc));
        store.OpenSettings("index");
        app.Pump(4);

        Assert.NotNull(app.FindById("settings-index-section"));
        Assert.NotNull(app.FindById("settings-index-refresh-diagnostics"));
        Assert.DoesNotContain("disabled", app.RequireById("settings-index-refresh-diagnostics").Classes);
        Assert.Contains("独立索引工作进程", app.RequireById("settings-index-worker-mode").TextContent);
        Assert.Contains("PID 4321", app.RequireById("settings-index-worker-mode").TextContent);
        string meta = app.RequireById("settings-index-worker-meta").TextContent;
        Assert.Contains("USN：已启用", meta);
        Assert.Contains("缓存根：2", meta);
        Assert.Contains("640 MiB", meta);
        Assert.Contains("900 MiB", meta);
        Assert.Contains("1 GiB", meta);

        // Roots are listed in deterministic path order (C then F) with badges, coverage, truncation and errors.
        Assert.Equal(@"C:\", app.RequireById("settings-index-root-path-0").TextContent);
        Assert.Equal("USN", app.RequireById("settings-index-root-engine-0").TextContent);
        Assert.Contains("is-usn", app.RequireById("settings-index-root-engine-0").Classes);
        Assert.Equal("索引：USN · 1.44M 条 / 368k 目录", app.RequireById("settings-index-root-summary-0").TextContent);
        Assert.Contains("引擎 USN", app.RequireById("settings-index-root-detail-0").TextContent);
        Assert.Equal(@"F:\", app.RequireById("settings-index-root-path-1").TextContent);
        Assert.Equal("扫描", app.RequireById("settings-index-root-engine-1").TextContent);
        string fallbackSummary = app.RequireById("settings-index-root-summary-1").TextContent;
        Assert.Contains("扫描回退：需要管理员权限（未提权）。", fallbackSummary);
        Assert.Contains("1.83M 条 / 467k 目录", fallbackSummary);
        Assert.Contains("索引已截断", fallbackSummary);
        Assert.Contains("部分目录无法访问。", fallbackSummary);
        Assert.Contains("listitem", app.RequireById("settings-index-root-1").GetAttribute("role") ?? "");
        Assert.Contains("管理员", app.RequireById("settings-index-note").TextContent);
        Assert.Contains("自动回退到目录扫描", app.RequireById("settings-index-note").TextContent);
        Assert.Empty(Directory.EnumerateFiles(indexDir));

        // Zero render diagnostics in dark / light / solid modes.
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetLight(true);
        app.Pump(4);
        Assert.NotNull(app.FindById("settings-index-section"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetLight(false);
        app.Pump(3);
        store.SetSolidMode(true);
        app.Pump(4);
        Assert.NotNull(app.FindById("settings-index-section"));
        Assert.NotNull(app.FindById("settings-index-root-0"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetSolidMode(false);
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Settings_IndexSection_EmptyHeadlessStore_ShowsDirectModeAndWritesNoFiles()
    {
        using var ws = new TempWorkspace("index-diag-settings-empty");
        string indexDir = ws.Dir("index");
        using var store = NewStore(indexDir);
        using var app = HeadlessApp.Start(store);
        store.OpenSettings("index");
        app.Pump(4);

        Assert.NotNull(app.FindById("settings-index-section"));
        Assert.NotNull(app.FindById("settings-index-root-empty"));
        Assert.Null(app.FindById("settings-index-root-0"));
        Assert.Contains("进程内直接索引", app.RequireById("settings-index-worker-mode").TextContent);
        Assert.Contains("未启用独立索引工作进程", app.RequireById("settings-index-worker-mode").TextContent);
        Assert.Contains("尚未启用独立工作进程", app.RequireById("settings-index-worker-meta").TextContent);
        Assert.Empty(Directory.EnumerateFiles(indexDir));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public async Task Settings_IndexRefreshButton_ReadsInProcessWorkerStatusWithoutDiskWrites()
    {
        using var ws = new TempWorkspace("index-diag-settings-refresh");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        ws.Write("root/report.txt", "report");
        ws.Write("root/sub/report-two.md", "report two");
        var workerOptions = new FileIndexWorkerClientOptions
        {
            InProcess = true,
            Worker = new IndexWorkerOptions
            {
                IndexDirectory = indexDir,
                EnableWatchers = false,
                EnableUsn = false,
                IdleTrim = TimeSpan.Zero,
            },
        };
        using var store = NewStore(indexDir, workerOptions);
        store.SetQuickSearchRoots(root);
        using var app = HeadlessApp.Start(store);
        app.Pump(3);
        store.OpenQuickSearch();
        app.Pump(2);
        store.SetQuickSearchQuery("report");
        Assert.True(WaitDone(app, store, 2));
        app.Pump(2);
        store.CloseQuickSearch();
        app.Pump(2);

        await store.RefreshIndexDiagnosticsAsync();
        app.Pump(3);
        IndexDiagnosticsSnapshot snapshot = store.CurrentIndexDiagnostics;
        Assert.Equal(IndexDiagnosticsTransport.InProcessWorker, snapshot.Transport);
        Assert.NotNull(snapshot.Status);
        Assert.Equal(indexDir, snapshot.Status!.IndexDirectory);
        Assert.False(snapshot.Status.UsnEnabled);
        Assert.Single(snapshot.Roots);

        store.OpenSettings("index");
        app.Pump(4);
        Assert.NotNull(app.FindById("settings-index-section"));
        Assert.Contains("进程内索引引擎（InProcess）", app.RequireById("settings-index-worker-mode").TextContent);
        string meta = app.RequireById("settings-index-worker-meta").TextContent;
        Assert.Contains("USN：已禁用", meta);
        Assert.Contains("缓存根：1", meta);
        string summary = app.RequireById("settings-index-root-summary-0").TextContent;
        Assert.Contains("扫描回退", summary);
        Assert.Contains("条", summary);
        Assert.Contains("目录", summary);
        Assert.Equal("扫描", app.RequireById("settings-index-root-engine-0").TextContent);

        int versionBefore = store.IndexDiagnosticsVersion.Peek();
        ClickSetting(app, "settings-index-refresh-diagnostics");
        Assert.True(app.WaitUntil(() => store.IndexDiagnosticsVersion.Peek() > versionBefore && !store.IndexDiagnosticsRefreshing.Peek(), 5000));
        app.Pump(3);
        Assert.NotNull(app.FindById("settings-index-root-0"));
        Assert.Contains("扫描回退", app.RequireById("settings-index-root-summary-0").TextContent);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        // Only the injected temp index directory was used; no temp files are left behind.
        Assert.All(Directory.EnumerateFiles(indexDir), file => Assert.DoesNotContain(".tmp", Path.GetFileName(file)));
    }
}
