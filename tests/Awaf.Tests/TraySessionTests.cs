using System.Net.Http;
using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class TraySessionTests
{
    static AwafStore NewStore(bool persist = false, string? settingsPath = null, string? indexDirectory = null,
        HttpClient? updateHttp = null, string? updateDirectory = null)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: persist, settingsPath: settingsPath, restoreSession: false, autoLoad: false,
            updateHttp: updateHttp, updateDirectory: updateDirectory, indexDirectory: indexDirectory);
    }

    static TrayIconService NewHeadlessTray(AwafStore store) => new(store, native: false, uiDispatch: action => action());

    static void BringIntoView(HeadlessApp app, string id)
    {
        var target = app.RequireById(id);
        var scroll = app.Descendants().First(e => e.Classes.Contains("settings-scroll"));
        var controller = scroll.ScrollController!;
        double delta = target.BoundingRect.Center.Y - 450;
        controller.JumpTo(0, Math.Clamp(controller.OffsetY + delta, 0, controller.MaxOffset.Y));
        app.Pump(5);
    }

    // ---- Tray menu & notification classification -------------------------------------------------------

    [Fact]
    public void TrayMenu_Items_HaveExpectedLabelsCommandsAndSeparator()
    {
        var items = TrayMenu.Items;
        Assert.Equal(6, items.Count);
        Assert.Equal(["显示 Awaf", "快速搜索 (Ctrl+Shift+S)", "任务中心 (Ctrl+Shift+J)", "操作历史 (Ctrl+Shift+O)", "检查更新", "退出"],
            items.Select(i => i.Label).ToArray());
        Assert.Equal([TrayCommand.ShowWindow, TrayCommand.QuickSearch, TrayCommand.TaskCenter, TrayCommand.History, TrayCommand.CheckUpdates, TrayCommand.Exit],
            items.Select(i => i.Command).ToArray());
        Assert.True(items[^1].SeparatorBefore);
        Assert.All(items.Take(items.Count - 1), i => Assert.False(i.SeparatorBefore));
        Assert.Equal(TrayCommand.ShowWindow, TrayMenu.CommandForId(TrayMenu.IdShow));
        Assert.Equal(TrayCommand.Exit, TrayMenu.CommandForId(TrayMenu.IdExit));
        Assert.Null(TrayMenu.CommandForId(999));
        Assert.Equal(TrayIconService.Tooltip, "Awaf — Orbit through your files");
    }

    [Fact]
    public void TrayNotify_Classify_LeftShowsRightOpensMenu()
    {
        Assert.Equal(TrayNotifyAction.ShowWindow, TrayNotify.Classify(TrayNotify.NIN_SELECT));
        Assert.Equal(TrayNotifyAction.ShowWindow, TrayNotify.Classify(TrayNotify.NIN_KEYSELECT));
        Assert.Equal(TrayNotifyAction.ShowWindow, TrayNotify.Classify(TrayNotify.WM_LBUTTONUP));
        Assert.Equal(TrayNotifyAction.ShowWindow, TrayNotify.Classify(TrayNotify.WM_LBUTTONDBLCLK));
        Assert.Equal(TrayNotifyAction.ContextMenu, TrayNotify.Classify(TrayNotify.WM_CONTEXTMENU));
        Assert.Equal(TrayNotifyAction.ContextMenu, TrayNotify.Classify(TrayNotify.WM_RBUTTONUP));
        Assert.Equal(TrayNotifyAction.None, TrayNotify.Classify(0x0999));
    }

    [Fact]
    public void TrayService_NonNative_StartAndDispose_TracksVisibilityAndIsIdempotent()
    {
        using var store = NewStore();
        var service = NewHeadlessTray(store);
        Assert.True(service.IsNativeMode == false);
        service.Start();
        service.Start();
        Assert.True(service.IsIconVisible);
        service.Dispose();
        service.Dispose();
        Assert.False(service.IsIconVisible);
    }

    [Fact]
    public void TrayService_EnableSetting_AddsAndRemovesIcon()
    {
        using var store = NewStore();
        using var service = NewHeadlessTray(store);
        service.Start();
        Assert.True(service.IsIconVisible);

        store.SetEnableTrayIcon(false);
        Assert.False(store.EnableTrayIcon.Peek());
        Assert.False(service.IsIconVisible);

        store.SetEnableTrayIcon(true);
        Assert.True(service.IsIconVisible);
    }

    [Fact]
    public void TrayService_TaskbarCreated_RebuildsIconWhenEnabled()
    {
        using var store = NewStore();
        using var service = NewHeadlessTray(store);
        service.Start();
        service.HandleTaskbarCreated();
        Assert.Equal(1, service.TaskbarRebuildCount);
        Assert.True(service.IsIconVisible);

        store.SetEnableTrayIcon(false);
        service.HandleTaskbarCreated();
        Assert.Equal(2, service.TaskbarRebuildCount);
        Assert.False(service.IsIconVisible);
    }

    [Fact]
    public void TrayService_DispatchShowWindow_RestoresAndCounts()
    {
        using var store = NewStore();
        using var service = NewHeadlessTray(store);
        service.Start();
        store.HideWindowToTray();
        Assert.True(store.IsHiddenToTray);

        service.Dispatch(TrayCommand.ShowWindow);
        Assert.False(store.IsHiddenToTray);
        Assert.Equal(1, store.TrayShowCount);
    }

    [Fact]
    public void TrayService_QuickSearch_RestoresHiddenWindowBeforeOpeningOverlay()
    {
        using var store = NewStore();
        using var service = NewHeadlessTray(store);
        service.Start();
        store.HideWindowToTray();
        Assert.True(store.IsHiddenToTray);

        service.Dispatch(TrayCommand.QuickSearch);
        Assert.False(store.IsHiddenToTray);
        Assert.Equal(1, store.TrayShowCount);
        Assert.True(store.QuickSearchOpen.Peek());
    }

    [Fact]
    public void TrayService_TaskCenter_RestoresAndOpens()
    {
        using var store = NewStore();
        using var service = NewHeadlessTray(store);
        service.Start();

        service.Dispatch(TrayCommand.TaskCenter);
        Assert.Equal(1, store.TrayShowCount);
        Assert.True(store.TaskCenterOpen.Peek());
    }

    [Fact]
    public void TrayService_History_RestoresAndOpens()
    {
        using var store = NewStore();
        using var service = NewHeadlessTray(store);
        service.Start();

        service.Dispatch(TrayCommand.History);
        Assert.Equal(1, store.TrayShowCount);
        Assert.True(store.HistoryOpen.Peek());
    }

    [Fact]
    public void TrayService_CheckUpdates_RestoresAndOpensUpdateDialog()
    {
        using var ws = new TempWorkspace("tray-update");
        using var http = new HttpClient(new FakeHttpHandler(new()));
        using var store = NewStore(updateHttp: http, updateDirectory: ws.PathOf("updates"), indexDirectory: ws.Dir("index"));
        using var service = NewHeadlessTray(store);
        service.Start();

        service.Dispatch(TrayCommand.CheckUpdates);
        Assert.Equal(1, store.TrayShowCount);
        Assert.Equal(DialogKind.Update, store.Dialog.Peek()?.Kind);
    }

    [Fact]
    public void TrayService_Exit_SetsExitFlagAndRaisesEvent()
    {
        using var store = NewStore();
        int raised = 0;
        store.ExitRequestedByTray += () => raised++;
        using var service = NewHeadlessTray(store);
        service.Start();

        service.Dispatch(TrayCommand.Exit);
        Assert.True(store.ExitRequested);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void TrayService_AfterDispose_IgnoresFurtherCommands()
    {
        using var store = NewStore();
        var service = NewHeadlessTray(store);
        service.Start();
        service.Dispose();

        service.Dispatch(TrayCommand.QuickSearch);
        service.Dispatch(TrayCommand.Exit);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.Equal(0, store.TrayShowCount);
        Assert.False(store.ExitRequested);
    }

    // ---- Store tray / minimize / settings --------------------------------------------------------------

    [Fact]
    public void Store_MinimizeToTray_HidesOnlyWhenTrayEnabled()
    {
        using var store = NewStore();
        store.SetMinimizeToTray(true);
        store.MinimizeWindow();
        Assert.True(store.IsHiddenToTray);

        // Disabling the tray cannot leave the window unreachable: it is restored.
        store.SetEnableTrayIcon(false);
        Assert.False(store.IsHiddenToTray);
        Assert.True(store.TrayShowCount > 0);

        store.MinimizeWindow();
        Assert.False(store.IsHiddenToTray);

        store.SetEnableTrayIcon(true);
        store.SetMinimizeToTray(false);
        store.MinimizeWindow();
        Assert.False(store.IsHiddenToTray);
    }

    [Fact]
    public void Store_ShowWindowFromTray_ClearsHiddenAndIncrementsCounter()
    {
        using var store = NewStore();
        store.HideWindowToTray();
        Assert.True(store.IsHiddenToTray);
        store.ShowWindowFromTray();
        store.ShowWindowFromTray();
        Assert.False(store.IsHiddenToTray);
        Assert.Equal(2, store.TrayShowCount);
    }

    [Fact]
    public void Store_TraySettings_PersistAndReload()
    {
        using var ws = new TempWorkspace("tray-settings");
        string settingsPath = ws.PathOf("profile/settings.json");
        using (var store = NewStore(persist: true, settingsPath: settingsPath, indexDirectory: ws.Dir("index")))
        {
            Assert.True(store.EnableTrayIcon.Peek());
            Assert.False(store.MinimizeToTray.Peek());
            store.SetEnableTrayIcon(false);
            store.SetMinimizeToTray(true);
            store.Persist();
        }
        var loaded = SettingsStore.Load(settingsPath);
        Assert.False(loaded.EnableTrayIcon);
        Assert.True(loaded.MinimizeToTray);

        using var restored = NewStore(persist: true, settingsPath: settingsPath, indexDirectory: ws.Dir("index2"));
        Assert.False(restored.EnableTrayIcon.Peek());
        Assert.True(restored.MinimizeToTray.Peek());
    }

    [Fact]
    public void TraySettings_LegacyJsonDefaults_EnableTrayTrueMinimizeFalse()
    {
        using var ws = new TempWorkspace("tray-legacy");
        string path = ws.Write("settings.json", "{\"IsLight\":true,\"Accent\":\"azure\"}");
        var loaded = SettingsStore.Load(path);
        Assert.True(loaded.EnableTrayIcon);
        Assert.False(loaded.MinimizeToTray);
        Assert.Null(loaded.WindowPlacement);
    }

    // ---- Single instance -------------------------------------------------------------------------------

    [Fact]
    public void SingleInstanceProtocol_EncodeDecode_RoundTripsUnicodeAndSpaces()
    {
        foreach (string? path in new[] { null, "", @"C:\Users\张三\文档\a b.txt", @"D:\work\project (1)" })
        {
            string message = SingleInstanceProtocol.EncodeMessage(path);
            Assert.True(SingleInstanceProtocol.TryDecodeMessage(message, out string? decoded));
            string? expected = string.IsNullOrWhiteSpace(path) ? null : path.Trim();
            Assert.Equal(expected, decoded);
        }
        Assert.Equal("ACTIVATE", SingleInstanceProtocol.EncodeMessage(null));
    }

    [Fact]
    public void SingleInstanceProtocol_TryDecode_RejectsMalformedMessages()
    {
        Assert.False(SingleInstanceProtocol.TryDecodeMessage(null, out _));
        Assert.False(SingleInstanceProtocol.TryDecodeMessage("", out _));
        Assert.False(SingleInstanceProtocol.TryDecodeMessage("BOGUS", out _));
        Assert.False(SingleInstanceProtocol.TryDecodeMessage("ACTIVATE\nnot-base64!!!", out _));
    }

    [Fact]
    public void SingleInstanceProtocol_ExtractFirstPath_IgnoresFlagsAndDetectsEscape()
    {
        Assert.Equal(@"C:\work", SingleInstanceProtocol.ExtractFirstPath(["--dark", "--no-restore", @"C:\work"]));
        Assert.Null(SingleInstanceProtocol.ExtractFirstPath(["--light", "--new-instance"]));
        Assert.Null(SingleInstanceProtocol.ExtractFirstPath([]));
        Assert.True(SingleInstanceProtocol.HasFlag(["--DARK", "--New-Instance"], "--new-instance"));
        Assert.False(SingleInstanceProtocol.HasFlag(["--dark"], "--gpu"));
    }

    [Fact]
    public void SingleInstance_ScopeNames_ArePerUserSanitizedAndDistinct()
    {
        string defaultScope = SingleInstanceProtocol.DefaultScope();
        Assert.False(string.IsNullOrWhiteSpace(defaultScope));
        string mutex = SingleInstanceProtocol.MutexName(defaultScope);
        string pipe = SingleInstanceProtocol.PipeName(defaultScope);
        Assert.StartsWith(@"Local\Awaf.SingleInstance.", mutex);
        Assert.StartsWith("Awaf.SingleInstance.", pipe);
        Assert.DoesNotContain("\\", pipe);
        Assert.Equal(SingleInstanceProtocol.PipeName("a b/c"), SingleInstanceProtocol.PipeName("a_b_c"));
        Assert.NotEqual(SingleInstanceProtocol.PipeName("user1"), SingleInstanceProtocol.PipeName("user2"));
    }

    [Fact]
    public void SingleInstance_PipeRoundTrip_ForwardsPathExactly()
    {
        string scope = "test-" + Guid.NewGuid().ToString("N");
        string? received = null;
        using var signal = new ManualResetEventSlim(false);
        string expected = @"C:\资料\a b\file.txt";
        var server = SingleInstance.TryAcquire(path => { received = path; signal.Set(); }, scope);
        Assert.NotNull(server);
        try
        {
            Assert.True(SingleInstance.TrySend(expected, scope, timeoutMs: 12000));
            Assert.True(signal.Wait(10000));
            Assert.Equal(expected, received);
        }
        finally
        {
            server.Dispose();
        }
    }

    [Fact]
    public void SingleInstance_PipeRoundTrip_WithoutPathStillActivates()
    {
        string scope = "test-" + Guid.NewGuid().ToString("N");
        string? received = "sentinel";
        using var signal = new ManualResetEventSlim(false);
        var server = SingleInstance.TryAcquire(path => { received = path; signal.Set(); }, scope);
        Assert.NotNull(server);
        try
        {
            Assert.True(SingleInstance.TrySend(null, scope, timeoutMs: 12000));
            Assert.True(signal.Wait(10000));
            Assert.Null(received);
        }
        finally
        {
            server.Dispose();
        }
    }

    [Fact]
    public void SingleInstance_SecondAcquireFails_AndPipeIsUnavailableAfterDispose()
    {
        string scope = "test-" + Guid.NewGuid().ToString("N");
        var server = SingleInstance.TryAcquire(_ => { }, scope);
        Assert.NotNull(server);
        Assert.Null(SingleInstance.TryAcquire(_ => { }, scope));
        server.Dispose();
        server.Dispose();

        Assert.False(SingleInstance.TrySend(@"C:\work", scope, timeoutMs: 150));

        var again = SingleInstance.TryAcquire(_ => { }, scope);
        Assert.NotNull(again);
        again.Dispose();
    }

    [Fact]
    public void SingleInstance_InvalidMessage_GetsErrorAckAndServerStaysAlive()
    {
        string scope = "test-" + Guid.NewGuid().ToString("N");
        int calls = 0;
        using var signal = new ManualResetEventSlim(false);
        var server = SingleInstance.TryAcquire(_ => { Interlocked.Increment(ref calls); signal.Set(); }, scope);
        Assert.NotNull(server);
        try
        {
            Assert.False(SingleInstance.TrySendToPipe(SingleInstanceProtocol.PipeName(scope), "NOT-A-VERB", timeoutMs: 8000));
            Assert.Equal(0, Volatile.Read(ref calls));
            Assert.True(SingleInstance.TrySend(@"C:\ok", scope, timeoutMs: 12000));
            Assert.True(signal.Wait(10000));
            Assert.Equal(1, Volatile.Read(ref calls));
        }
        finally
        {
            server.Dispose();
        }
    }

    // ---- Window placement ------------------------------------------------------------------------------

    [Fact]
    public void WindowPlacementRules_Normalize_NullReturnsDefaultCentered()
    {
        var normalized = WindowPlacementRules.Normalize(null, new ScreenRect(0, 0, 1920, 1080));
        Assert.Equal(1440, normalized.Width);
        Assert.Equal(900, normalized.Height);
        Assert.Equal(240, normalized.X);
        Assert.Equal(90, normalized.Y);
        Assert.False(normalized.Maximized);
        Assert.Null(WindowPlacementRules.NormalizeForStorage(null));
    }

    [Fact]
    public void WindowPlacementRules_Normalize_ClampsSizesToSupportedRange()
    {
        var small = WindowPlacementRules.Normalize(new WindowPlacementSettings { X = 100, Y = 100, Width = 400, Height = 200 }, new ScreenRect(0, 0, 1920, 1080));
        Assert.Equal(1120, small.Width);
        Assert.Equal(700, small.Height);

        var huge = WindowPlacementRules.Normalize(new WindowPlacementSettings { X = 100, Y = 100, Width = 99999, Height = 99999, Maximized = true }, new ScreenRect(0, 0, 1920, 1080));
        Assert.Equal(4096, huge.Width);
        Assert.Equal(4096, huge.Height);
        Assert.True(huge.Maximized);

        var zero = WindowPlacementRules.Normalize(new WindowPlacementSettings { Width = 0, Height = -5 }, new ScreenRect(0, 0, 1920, 1080));
        Assert.Equal(1440, zero.Width);
        Assert.Equal(900, zero.Height);
    }

    [Fact]
    public void WindowPlacementRules_Normalize_AllowsMultiMonitorNegativeCoordinates()
    {
        var multi = new ScreenRect(-1920, 0, 3840, 1080);
        var kept = WindowPlacementRules.Normalize(new WindowPlacementSettings { X = -1800, Y = 120, Width = 1440, Height = 900 }, multi);
        Assert.Equal(-1800, kept.X);
        Assert.Equal(120, kept.Y);

        // Same negative coordinate on a primary-only screen must stay partially visible.
        var clamped = WindowPlacementRules.Normalize(new WindowPlacementSettings { X = -1800, Y = -500, Width = 1440, Height = 900 }, new ScreenRect(0, 0, 1920, 1080));
        Assert.Equal(-1280, clamped.X);
        Assert.Equal(0, clamped.Y);
    }

    [Fact]
    public void WindowPlacementRules_Normalize_ClampsInvalidOffscreenPlacement()
    {
        var screen = new ScreenRect(0, 0, 1920, 1080);
        var rightBottom = WindowPlacementRules.Normalize(new WindowPlacementSettings { X = 5000, Y = 5000, Width = 1440, Height = 900 }, screen);
        Assert.Equal(1760, rightBottom.X);
        Assert.Equal(1044, rightBottom.Y);

        var farNegative = WindowPlacementRules.Normalize(new WindowPlacementSettings { X = -99999, Y = -99999, Width = 1440, Height = 900 }, screen);
        Assert.Equal(-1280, farNegative.X);
        Assert.Equal(0, farNegative.Y);
    }

    [Fact]
    public void WindowPlacementRules_NormalizeForStorage_PreservesCoordinatesAndClampsSizes()
    {
        var normalized = WindowPlacementRules.NormalizeForStorage(new WindowPlacementSettings { X = -1800, Y = -200, Width = 50, Height = 9000, Maximized = true })!;
        Assert.Equal(-1800, normalized.X);
        Assert.Equal(-200, normalized.Y);
        Assert.Equal(1120, normalized.Width);
        Assert.Equal(4096, normalized.Height);
        Assert.True(normalized.Maximized);
    }

    [Fact]
    public void WindowPlacementSettings_RoundTripCloneAndLegacyDefaults()
    {
        using var ws = new TempWorkspace("placement-settings");
        string path = ws.PathOf("profile/settings.json");
        var settings = new AwafSettings
        {
            EnableTrayIcon = false,
            MinimizeToTray = true,
            WindowPlacement = new WindowPlacementSettings { X = -1700, Y = 80, Width = 1600, Height = 950, Maximized = true },
        };
        var clone = settings.Clone();
        Assert.NotSame(settings.WindowPlacement, clone.WindowPlacement);
        clone.WindowPlacement!.X = 10;
        Assert.Equal(-1700, settings.WindowPlacement.X);

        Assert.True(SettingsStore.Save(settings, path));
        var loaded = SettingsStore.Load(path);
        Assert.False(loaded.EnableTrayIcon);
        Assert.True(loaded.MinimizeToTray);
        Assert.NotNull(loaded.WindowPlacement);
        Assert.Equal(-1700, loaded.WindowPlacement!.X);
        Assert.Equal(80, loaded.WindowPlacement.Y);
        Assert.Equal(1600, loaded.WindowPlacement.Width);
        Assert.Equal(950, loaded.WindowPlacement.Height);
        Assert.True(loaded.WindowPlacement.Maximized);
    }

    [Fact]
    public void Store_SaveWindowPlacement_ClampsPersistsAndResolvesForStartup()
    {
        using var ws = new TempWorkspace("placement-store");
        string settingsPath = ws.PathOf("profile/settings.json");
        string index = ws.Dir("index");
        var multi = new ScreenRect(-1920, 0, 3840, 1080);
        using (var store = NewStore(persist: true, settingsPath: settingsPath, indexDirectory: index))
        {
            Assert.Null(store.ResolveStartupWindowPlacement(multi));
            store.SaveWindowPlacement(new WindowPlacementSettings { X = -1800, Y = 40, Width = 500, Height = 5000, Maximized = true }, multi);
            var saved = store.SavedWindowPlacement!;
            Assert.Equal(-1800, saved.X);
            Assert.Equal(40, saved.Y);
            Assert.Equal(1120, saved.Width);
            Assert.Equal(4096, saved.Height);
            Assert.True(saved.Maximized);
            var startup = store.ResolveStartupWindowPlacement(multi)!;
            Assert.Equal(-1800, startup.X);
            Assert.Equal(40, startup.Y);
        }

        using var restored = NewStore(persist: true, settingsPath: settingsPath, indexDirectory: ws.Dir("index2"));
        var placement = restored.ResolveStartupWindowPlacement(multi)!;
        Assert.Equal(-1800, placement.X);
        Assert.Equal(40, placement.Y);
        Assert.Equal(1120, placement.Width);
        Assert.Equal(4096, placement.Height);
        Assert.True(placement.Maximized);

        // Legacy profiles have no placement and therefore keep the default 1440x900 window.
        Assert.Null(new AwafStore(persist: false, restoreSession: false, autoLoad: false, indexDirectory: ws.Dir("index3")).ResolveStartupWindowPlacement(multi));
    }

    // ---- Recent cleanup & settings UI ------------------------------------------------------------------

    [Fact]
    public void Store_ClearRecentPlacesAndFiles_ClearsBumpsVersionsPersistsAndNotifies()
    {
        using var ws = new TempWorkspace("recent-clear");
        string settingsPath = ws.PathOf("profile/settings.json");
        string folder = ws.Dir("alpha");
        string file = ws.Write("beta.txt");
        using var store = NewStore(persist: true, settingsPath: settingsPath, indexDirectory: ws.Dir("index"));
        store.AddRecentLocation(folder);
        store.AddRecentFile(file);
        store.Persist();
        var loaded = SettingsStore.Load(settingsPath);
        Assert.NotEmpty(loaded.RecentLocations);
        Assert.NotEmpty(loaded.RecentFiles);

        int recentVersion = store.RecentVersion.Peek();
        int sidebarVersion = store.SidebarVersion.Peek();
        int tabsVersion = store.TabsVersion.Peek();
        store.ClearRecentPlacesAndFiles();
        Assert.Empty(store.RecentLocations);
        Assert.Empty(store.RecentFiles);
        Assert.True(store.RecentVersion.Peek() > recentVersion);
        Assert.True(store.SidebarVersion.Peek() > sidebarVersion);
        Assert.True(store.TabsVersion.Peek() > tabsVersion);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);

        loaded = SettingsStore.Load(settingsPath);
        Assert.Empty(loaded.RecentLocations);
        Assert.Empty(loaded.RecentFiles);

        store.ClearRecentPlacesAndFiles();
        Assert.Equal(NoticeKind.Info, store.Notice.Peek()?.Kind);
    }

    [Fact]
    public void Headless_SettingsWindowSection_ShowsTogglesAndClearsRecentViaButton()
    {
        using var ws = new TempWorkspace("settings-window-ui");
        using var store = NewStore(persist: false, indexDirectory: ws.Dir("index"));
        store.AddRecentLocation(ws.Dir("alpha"));
        store.AddRecentFile(ws.Write("beta.txt"));
        using var app = HeadlessApp.Start(store);
        store.OpenSettings();
        app.Pump(4);

        Assert.NotNull(app.RequireById("set-tray-icon"));
        Assert.NotNull(app.RequireById("set-minimize-to-tray"));
        BringIntoView(app, "clear-recent-btn");
        var clearButton = app.RequireById("clear-recent-btn");
        Assert.False(clearButton.IsDisabled);
        app.Click(clearButton);
        app.Pump(4);
        Assert.Empty(store.RecentLocations);
        Assert.Empty(store.RecentFiles);

        BringIntoView(app, "set-tray-icon");
        app.Click(app.RequireById("set-tray-icon"));
        app.Pump(3);
        Assert.False(store.EnableTrayIcon.Peek());

        BringIntoView(app, "set-minimize-to-tray");
        app.Click(app.RequireById("set-minimize-to-tray"));
        app.Pump(3);
        Assert.True(store.MinimizeToTray.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    // ---- Second-instance navigation / activation -------------------------------------------------------

    [Fact]
    public async Task Store_OpenExternalLocation_OpensFileInNewTabAndSelectsIt()
    {
        using var ws = new TempWorkspace("external-open");
        string sub = ws.Dir("data/sub");
        string file = ws.Write("data/sub/note.txt", "hello");
        using var store = NewStore(indexDirectory: ws.Dir("index"));
        using var app = HeadlessApp.Start(store);
        app.Pump(2);
        Assert.Single(store.Tabs);

        var task = store.OpenExternalLocationAsync(file);
        Assert.True(app.WaitUntil(() => task.IsCompleted && !store.Listing.Peek().Loading && store.Listing.Peek().Path == Path.TrimEndingDirectorySeparator(sub)));
        app.Pump(2);
        Assert.True(await task);
        Assert.Equal(2, store.Tabs.Count);
        Assert.Equal(1, store.ActiveTab.Peek());
        Assert.Equal(Path.TrimEndingDirectorySeparator(sub), store.Listing.Peek().Path);
        Assert.Equal(file, store.SelectedEntries().Single().Path);
    }

    [Fact]
    public async Task Store_OpenExternalLocation_MissingPath_ShowsNoticeAndKeepsTabs()
    {
        using var ws = new TempWorkspace("external-missing");
        using var store = NewStore(indexDirectory: ws.Dir("index"));
        using var app = HeadlessApp.Start(store);
        app.Pump(2);
        int tabsBefore = store.Tabs.Count;

        var task = store.OpenExternalLocationAsync(ws.PathOf("does-not-exist"));
        Assert.True(app.WaitUntil(() => task.IsCompleted));
        Assert.False(await task);
        app.Pump(2);
        Assert.Equal(tabsBefore, store.Tabs.Count);
        Assert.Equal(NoticeKind.Warning, store.Notice.Peek()?.Kind);
        Assert.Contains("找不到路径", store.Notice.Peek()?.Text ?? "");
    }

    [Fact]
    public void Store_HandleSecondInstanceActivation_RestoresWindowAndOpensForwardedPath()
    {
        using var ws = new TempWorkspace("second-activate");
        string folder = ws.Dir("target");
        ws.Write("target/file.txt", "content");
        using var store = NewStore(indexDirectory: ws.Dir("index"));
        using var app = HeadlessApp.Start(store);
        app.Pump(2);
        store.HideWindowToTray();
        Assert.True(store.IsHiddenToTray);

        store.HandleSecondInstanceActivation(folder);
        Assert.False(store.IsHiddenToTray);
        Assert.Equal(1, store.TrayShowCount);
        Assert.True(app.WaitUntil(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == Path.TrimEndingDirectorySeparator(folder)));
        app.Pump(2);
        Assert.Equal(2, store.Tabs.Count);
        Assert.Equal(Path.TrimEndingDirectorySeparator(folder), store.Listing.Peek().Path);
    }
}
