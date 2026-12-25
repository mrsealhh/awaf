using System.Net.Http;
using Awaf.App;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;
using AwAUI.Threading;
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
        Assert.Equal(8, items.Count);
        Assert.Equal(["显示/隐藏窗口", "快速搜索 (Ctrl+Shift+S)", "任务中心 (Ctrl+Shift+J)", "操作历史 (Ctrl+Shift+O)", "释放内存", "检查更新", "设置", "退出 Awaf"],
            items.Select(i => i.Label).ToArray());
        Assert.Equal([TrayCommand.ToggleWindow, TrayCommand.QuickSearch, TrayCommand.TaskCenter, TrayCommand.History,
            TrayCommand.ReleaseMemory, TrayCommand.CheckUpdates, TrayCommand.Settings, TrayCommand.Exit],
            items.Select(i => i.Command).ToArray());
        Assert.True(items[^1].SeparatorBefore);
        Assert.All(items.Take(items.Count - 1), i => Assert.False(i.SeparatorBefore));
        Assert.True(items[^1].Danger);
        Assert.Equal("power", items[^1].Icon);
        Assert.Equal(TrayCommand.ToggleWindow, TrayMenu.CommandForId(TrayMenu.IdShow));
        Assert.Equal(TrayCommand.ReleaseMemory, TrayMenu.CommandForId(TrayMenu.IdReleaseMemory));
        Assert.Equal(TrayCommand.Settings, TrayMenu.CommandForId(TrayMenu.IdSettings));
        Assert.Equal(TrayCommand.Exit, TrayMenu.CommandForId(TrayMenu.IdExit));
        Assert.Null(TrayMenu.CommandForId(999));
        Assert.Equal(TrayIconService.Tooltip, "Awaf — Orbit through your files");
        Assert.Equal(127, TrayIconService.MaxTooltipLength);
    }

    [Fact]
    public void TrayNotify_Classify_LeftClicksAndKeyboardSelectShowRightOpensMenu()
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

    [Fact]
    public void TrayService_MenuToggleWindow_StillTogglesExplicitly()
    {
        using var store = NewStore();
        using var service = NewHeadlessTray(store);
        service.Start();
        Assert.False(store.IsHiddenToTray);

        // The tray menu's explicit "hide/show" item keeps toggle semantics.
        service.Dispatch(TrayCommand.ToggleWindow);
        Assert.True(store.IsHiddenToTray);

        service.Dispatch(TrayCommand.ToggleWindow);
        Assert.False(store.IsHiddenToTray);
        Assert.Equal(1, store.TrayShowCount);
    }

    [Fact]
    public void TrayService_LeftClickNotificationBurst_ShowsNeverHidesAndIsIdempotent()
    {
        using var store = NewStore();
        using var service = NewHeadlessTray(store);
        service.Start();

        // Hidden -> version 4 single/double-click burst restores once and stays visible through duplicates.
        store.HideWindowToTray();
        Assert.True(store.IsHiddenToTray);
        service.HandleNotifyMessage(TrayNotify.NIN_SELECT);
        Assert.False(store.IsHiddenToTray);
        int shows = store.TrayShowCount;
        service.HandleNotifyMessage(TrayNotify.WM_LBUTTONUP);
        service.HandleNotifyMessage(TrayNotify.WM_LBUTTONDBLCLK);
        Assert.False(store.IsHiddenToTray);
        Assert.Equal(shows + 2, store.TrayShowCount);

        // Visible + single click / keyboard select never hides or flickers to tray.
        shows = store.TrayShowCount;
        service.HandleNotifyMessage(TrayNotify.NIN_SELECT);
        service.HandleNotifyMessage(TrayNotify.WM_LBUTTONUP);
        service.HandleNotifyMessage(TrayNotify.NIN_KEYSELECT);
        Assert.False(store.IsHiddenToTray);
        Assert.Equal(shows + 3, store.TrayShowCount);

        // Hidden + keyboard selection also restores.
        store.HideWindowToTray();
        service.HandleNotifyMessage(TrayNotify.NIN_KEYSELECT);
        Assert.False(store.IsHiddenToTray);
    }

    [Fact]
    public void TrayService_Settings_RestoresAndOpensSettings()
    {
        using var store = NewStore();
        using var service = NewHeadlessTray(store);
        service.Start();
        store.HideWindowToTray();
        Assert.True(store.IsHiddenToTray);

        service.Dispatch(TrayCommand.Settings);
        Assert.False(store.IsHiddenToTray);
        Assert.Equal(1, store.TrayShowCount);
        Assert.True(store.SettingsOpen.Peek());
    }

    [Fact]
    public void TrayService_ReleaseMemory_TrimsCachesAndNotifies()
    {
        using var store = NewStore();
        using var service = NewHeadlessTray(store);
        service.Start();
        store.HideWindowToTray();
        int before = RuntimeMemory.TrimCount;
        int showsBefore = store.TrayShowCount;

        service.Dispatch(TrayCommand.ReleaseMemory);
        Assert.True(RuntimeMemory.TrimCount > before);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        // Releasing memory must not pop the window back up.
        Assert.True(store.IsHiddenToTray);
        Assert.Equal(showsBefore, store.TrayShowCount);
    }

    [Fact]
    public void TrayService_Dispose_ClosesOpenTrayMenu()
    {
        using var store = NewStore();
        var service = NewHeadlessTray(store);
        var window = new FakeTrayMenuWindow();
        var host = new TrayMenuHost(store, (_, _) => window, (_, _) => new TrayMenuPlacementContext(1.0, new TrayWorkArea(0, 0, 1920, 1080)));
        store.AttachTrayMenuHost(host);
        store.ShowTrayMenuAt(50, 60);
        Assert.True(store.TrayMenuOpen.Peek());
        Assert.True(host.IsVisible);

        service.Start();
        service.Dispose();
        Assert.False(store.TrayMenuOpen.Peek());
        Assert.False(host.IsVisible);
        Assert.True(window.IsClosed);
        store.DetachTrayMenuHost(host);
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
            Assert.True(store.CloseToTray.Peek());
            store.SetEnableTrayIcon(false);
            store.SetMinimizeToTray(true);
            store.SetCloseToTray(false);
            store.Persist();
        }
        var loaded = SettingsStore.Load(settingsPath);
        Assert.False(loaded.EnableTrayIcon);
        Assert.True(loaded.MinimizeToTray);
        Assert.False(loaded.CloseToTray);

        using var restored = NewStore(persist: true, settingsPath: settingsPath, indexDirectory: ws.Dir("index2"));
        Assert.False(restored.EnableTrayIcon.Peek());
        Assert.True(restored.MinimizeToTray.Peek());
        Assert.False(restored.CloseToTray.Peek());
    }

    [Fact]
    public void TraySettings_LegacyJsonDefaults_EnableTrayTrueMinimizeFalseCloseToTrayTrue()
    {
        using var ws = new TempWorkspace("tray-legacy");
        string path = ws.Write("settings.json", "{\"IsLight\":true,\"Accent\":\"azure\"}");
        var loaded = SettingsStore.Load(path);
        Assert.True(loaded.EnableTrayIcon);
        Assert.False(loaded.MinimizeToTray);
        Assert.True(loaded.CloseToTray);
        Assert.Null(loaded.WindowPlacement);

        using var store = NewStore(persist: false, indexDirectory: ws.Dir("index"));
        Assert.True(store.CloseToTray.Peek());
        store.ToggleCloseToTray();
        Assert.False(store.CloseToTray.Peek());
        store.ToggleCloseToTray();
        Assert.True(store.CloseToTray.Peek());
    }

    // ---- Close-to-tray + custom tray menu model --------------------------------------------------------

    [Fact]
    public void Store_TryHideToTrayOnClose_RespectsSettingTrayAvailabilityAndExit()
    {
        using var store = NewStore();
        Assert.True(store.CloseToTray.Peek());

        Assert.True(store.TryHideToTrayOnClose());
        Assert.True(store.IsHiddenToTray);
        store.ShowWindowFromTray();
        Assert.False(store.IsHiddenToTray);

        store.SetCloseToTray(false);
        Assert.False(store.TryHideToTrayOnClose());
        Assert.False(store.IsHiddenToTray);

        store.SetCloseToTray(true);
        store.SetEnableTrayIcon(false);
        Assert.False(store.TryHideToTrayOnClose());
        Assert.False(store.IsHiddenToTray);
        store.SetEnableTrayIcon(true);

        // Deferred startup: no working tray icon yet, so closing must fall through to a real close.
        store.TrayHostDeferred = true;
        store.SetTrayAvailable(false);
        Assert.False(store.TryHideToTrayOnClose());
        Assert.False(store.IsHiddenToTray);
        store.SetTrayAvailable(true);
        Assert.True(store.TryHideToTrayOnClose());
        Assert.True(store.IsHiddenToTray);

        // Explicit tray exit bypasses close-to-tray even after the window was restored.
        store.ShowWindowFromTray();
        store.RequestExitFromTray();
        Assert.True(store.ExitRequested);
        Assert.False(store.TryHideToTrayOnClose());
    }

    [Fact]
    public void Store_RequestWindowClose_HidesWhenEnabledAndSecondInstanceRestores()
    {
        using var store = NewStore();
        store.RequestWindowClose();
        Assert.True(store.IsHiddenToTray);
        Assert.False(store.ExitRequested);

        // Second-instance activation (no path) restores a window hidden by close-to-tray.
        store.HandleSecondInstanceActivation(null);
        Assert.False(store.IsHiddenToTray);
        Assert.Equal(1, store.TrayShowCount);

        // With close-to-tray off the title-bar close falls through to CloseWindow (no hide).
        store.SetCloseToTray(false);
        store.RequestWindowClose();
        Assert.False(store.IsHiddenToTray);
        Assert.Equal(1, store.TrayShowCount);
    }

    [Fact]
    public void TrayMenu_ResolveItems_ChangesShowHideLabelWithWindowState()
    {
        var visible = TrayMenu.ResolveItems(windowHidden: false);
        var hidden = TrayMenu.ResolveItems(windowHidden: true);
        Assert.Equal(TrayMenu.Items.Count, visible.Count);
        Assert.Equal("隐藏到托盘", visible[0].Label);
        Assert.Equal("显示 Awaf", hidden[0].Label);
        Assert.Equal(TrayCommand.ToggleWindow, visible[0].Command);
        Assert.Equal(TrayCommand.ToggleWindow, hidden[0].Command);
        Assert.Contains("隐藏", visible[0].Hint);
        Assert.Contains("恢复", hidden[0].Hint);
        for (int i = 1; i < visible.Count; i++)
        {
            Assert.Equal(TrayMenu.Items[i].Label, visible[i].Label);
            Assert.Equal(TrayMenu.Items[i].Label, hidden[i].Label);
        }

        using var store = NewStore();
        store.HideWindowToTray();
        Assert.Equal("显示 Awaf", TrayMenu.ResolveItems(store.IsHiddenToTray)[0].Label);
        store.ShowWindowFromTray();
        Assert.Equal("隐藏到托盘", TrayMenu.ResolveItems(store.IsHiddenToTray)[0].Label);
    }

    [Fact]
    public void TrayMenuText_BuildTooltip_ContainsLiveStatusAndRespectsLengthBudget()
    {
        var status = new TrayMenuStatus("9.9.9", 3, @"C:\资料\项目", false, 128L * 1024 * 1024, 96L * 1024 * 1024, true);
        string tooltip = TrayMenuText.BuildTooltip(status);
        Assert.Contains("Awaf v9.9.9", tooltip);
        Assert.Contains("3 个标签页", tooltip);
        Assert.Contains(@"当前: C:\资料\项目", tooltip);
        Assert.Contains("内存", tooltip);
        Assert.DoesNotContain("已隐藏到托盘", tooltip);
        Assert.True(tooltip.Length <= TrayIconService.MaxTooltipLength);

        var hidden = status with { WindowHidden = true };
        Assert.Contains("已隐藏到托盘", TrayMenuText.BuildTooltip(hidden));

        var noMemory = status with { MemoryAvailable = false };
        Assert.DoesNotContain("内存", TrayMenuText.BuildTooltip(noMemory));
        Assert.Contains("不可用", TrayMenuText.MemoryValue(noMemory));

        string longFolder = @"C:\Users\someone\Documents\a-very-long-folder-name\" + new string('x', 220);
        string truncated = TrayMenuText.BuildTooltip(status with { Folder = longFolder, TabCount = 24 });
        Assert.True(truncated.Length <= TrayIconService.MaxTooltipLength);
        Assert.EndsWith("…", truncated);

        Assert.Equal("主页", TrayMenuText.FolderLabel(Locations.Home));
        Assert.Equal("主页", TrayMenuText.FolderLabel(""));
        Assert.Equal("回收站", TrayMenuText.FolderLabel(Locations.Recycle));
        Assert.Equal("系统托盘 · v9.9.9 · 3 个标签页", TrayMenuText.HeaderSub(status));
        Assert.Equal("运行中", TrayMenuText.StatusLabel(false));
        Assert.Equal("已隐藏到托盘", TrayMenuText.StatusLabel(true));
        Assert.Equal("工作集 96 MB · 专用 64 MB", TrayMenuText.MemoryValue(status with { WorkingSetBytes = 96L * 1024 * 1024, PrivateBytes = 64L * 1024 * 1024 }));
    }

    [Fact]
    public void TrayMenuLayout_MeasureAndKeyboardSelection_MatchTheCardGrid()
    {
        Assert.Equal(5, TrayMenuLayout.ActionRowCount(TrayMenu.Items));
        var size = TrayMenuLayout.Measure(TrayMenu.Items);
        Assert.Equal(340f, size.Width);
        Assert.Equal(484f, size.Height);
        // Narrowing to three normal items plus the wide exit keeps the exit on its own row.
        var fewer = new[]
        {
            TrayMenu.Items[0], TrayMenu.Items[1], TrayMenu.Items[2], TrayMenu.Items[7],
        };
        Assert.Equal(3, TrayMenuLayout.ActionRowCount(fewer));
        Assert.Equal(340f, TrayMenuLayout.Measure(fewer).Width);
        Assert.Equal(4, TrayMenuLayout.StepSelection(4, 0, 8));
        Assert.Equal(1, TrayMenuLayout.StepSelection(0, 1, 8));
        Assert.Equal(7, TrayMenuLayout.StepSelection(6, 1, 8));
        Assert.Equal(7, TrayMenuLayout.StepSelection(0, -1, 8));
        Assert.Equal(2, TrayMenuLayout.StepSelection(3, -1, 8));
        Assert.Equal(0, TrayMenuLayout.StepSelection(7, 1, 8));
        Assert.Equal(0, TrayMenuLayout.StepSelection(3, 1, 0));
    }

    [Fact]
    public void TrayMenuLayout_Place_OpensAtCursorFlipsAndClampsToWorkArea()
    {
        var full = new TrayWorkArea(0, 0, 1920, 1080);
        const double w = TrayMenuLayout.Width, h = 484;

        var near = TrayMenuLayout.Place(100, 100, 1.0, w, h, full);
        Assert.Equal(new TrayMenuPosition(102, 102), near);

        var nearCorner = TrayMenuLayout.Place(1800, 900, 1.0, w, h, full);
        Assert.Equal(new TrayMenuPosition(1458, 414), nearCorner);

        var overflow = TrayMenuLayout.Place(1900, 1060, 1.0, w, h, full);
        Assert.Equal(new TrayMenuPosition(1558, 574), overflow);

        var clamped = TrayMenuLayout.Place(1910, 1075, 1.0, w, h, full);
        Assert.Equal(new TrayMenuPosition(1568, 588), clamped);

        var topLeft = TrayMenuLayout.Place(5, 5, 1.0, w, h, full);
        Assert.Equal(new TrayMenuPosition(8, 8), topLeft);

        var scaled = TrayMenuLayout.Place(2850, 1600, 1.5, w, h, new TrayWorkArea(0, 0, 2880, 1620));
        Assert.Equal(new TrayMenuPosition(1558, 581), scaled);

        var tiny = TrayMenuLayout.Place(50, 50, 1.0, w, h, new TrayWorkArea(0, 0, 200, 100));
        Assert.Equal(new TrayMenuPosition(8, 8), tiny);
    }

    [Fact]
    public void TrayMenuHost_ShowAt_PlacesPopupAndClickOutsideClosesIt()
    {
        using var store = NewStore();
        var windows = new List<FakeTrayMenuWindow>();
        var size = TrayMenuLayout.Measure(TrayMenu.Items);
        var host = new TrayMenuHost(store, (s, p) =>
        {
            var fake = new FakeTrayMenuWindow();
            windows.Add(fake);
            fake.LastSize = s;
            fake.LastPosition = p;
            return fake;
        }, (_, _) => new TrayMenuPlacementContext(1.0, new TrayWorkArea(0, 0, 1920, 1080)));
        store.AttachTrayMenuHost(host);

        store.ShowTrayMenuAt(1900, 1070);
        Assert.True(store.TrayMenuOpen.Peek());
        Assert.True(host.IsVisible);
        Assert.Single(windows);
        var first = windows[0];
        Assert.Equal(1, first.ShowCount);
        Assert.Equal(1, first.ActivateCount);
        Assert.True(first.Topmost);
        Assert.Equal(size, first.LastSize);
        Assert.Equal(1558f, first.LastPosition.X);
        Assert.Equal(584f, first.LastPosition.Y);

        // Click outside = popup deactivation; the menu and its window close.
        first.RaiseDeactivated();
        Assert.False(store.TrayMenuOpen.Peek());
        Assert.False(host.IsVisible);
        Assert.True(first.IsClosed);

        // Hidden window: show again creates a fresh popup; Esc/CloseTrayMenu closes it.
        store.HideWindowToTray();
        store.ShowTrayMenuAt(200, 220);
        Assert.True(store.TrayMenuOpen.Peek());
        Assert.Equal(2, windows.Count);
        Assert.True(windows[1].IsVisible);
        store.CloseTrayMenu();
        Assert.False(store.TrayMenuOpen.Peek());
        Assert.True(windows[1].IsClosed);

        // Closed host ignores further show requests.
        host.CloseWindow();
        store.ShowTrayMenuAt(10, 10);
        Assert.Equal(2, windows.Count);
        store.DetachTrayMenuHost(host);
    }

    [Fact]
    public void TrayMenu_BackgroundThreadShow_AlwaysMarshalsToUiDispatcher_AndReopensAfterDeactivate()
    {
        using var store = NewStore();
        var dispatcher = new FakeUiDispatcher();
        store.DispatcherOverride = dispatcher;
        var windows = new List<FakeTrayMenuWindow>();
        var host = new TrayMenuHost(store, (s, p) =>
        {
            var fake = new FakeTrayMenuWindow();
            windows.Add(fake);
            return fake;
        }, (_, _) => new TrayMenuPlacementContext(1.0, new TrayWorkArea(0, 0, 1920, 1080)));
        store.AttachTrayMenuHost(host);

        for (int cycle = 0; cycle < 3; cycle++)
        {
            int postsBefore = dispatcher.PostCount;
            store.ShowTrayMenuAt(100 + cycle * 10, 120);
            // Never creates or opens a window on the calling (tray) thread.
            Assert.Equal(postsBefore + 1, dispatcher.PostCount);
            Assert.False(store.TrayMenuOpen.Peek());
            Assert.False(host.IsVisible);
            Assert.Equal(cycle, windows.Count);

            dispatcher.RunOnUiThread(() => { });
            Assert.True(store.TrayMenuOpen.Peek());
            Assert.True(host.IsVisible);
            Assert.Equal(cycle + 1, windows.Count);
            var current = windows[cycle];
            Assert.True(current.IsVisible);
            Assert.Equal(1, current.ShowCount);
            Assert.Equal(1, current.ActivateCount);

            // A stale deactivation from an older popup must not close the new popup.
            if (cycle > 0)
            {
                var stale = windows[cycle - 1];
                dispatcher.RunOnUiThread(stale.RaiseDeactivated);
                Assert.True(store.TrayMenuOpen.Peek());
                Assert.True(host.IsVisible);
                Assert.True(current.IsVisible);
            }

            // Click outside (deactivation on UI thread) closes the menu; next cycle reopens a fresh popup.
            dispatcher.RunOnUiThread(current.RaiseDeactivated);
            Assert.False(store.TrayMenuOpen.Peek());
            Assert.False(host.IsVisible);
            Assert.True(current.IsClosed);
            Assert.Equal(1, current.CloseCount);
        }

        // Calling the host directly from the background thread also marshals.
        int directPosts = dispatcher.PostCount;
        host.ShowAt(50, 60);
        Assert.Equal(directPosts + 1, dispatcher.PostCount);
        Assert.False(host.IsVisible);
        dispatcher.RunOnUiThread(() => { });
        Assert.True(host.IsVisible);
        Assert.Equal(4, windows.Count);

        store.DetachTrayMenuHost(host);
        host.CloseWindow();
        store.DispatcherOverride = null;
    }

    [Fact]
    public void Store_RegisterHost_IgnoresSecondaryPopupRoot_SoDispatcherSurvivesPopupClose()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        var primary = store.UiRoot;
        Assert.NotNull(primary);
        var primaryDispatcher = store.Dispatcher;
        Assert.NotNull(primaryDispatcher);

        // Popup windows run the same ConfigureHost hook; their root must not replace the store's primary root.
        var popupRoot = new UIRoot(primaryDispatcher);
        Assert.False(store.RegisterHost(popupRoot));
        Assert.Same(primary, store.UiRoot);
        Assert.Same(primaryDispatcher, store.Dispatcher);
        Assert.True(store.RegisterHost(primary!));
    }

    [Fact]
    public void TrayMenu_KeyboardNavigationAndActivation_DispatchesCommands()
    {
        using var store = NewStore();
        store.ShowTrayMenuAt(10, 10);
        Assert.True(store.TrayMenuOpen.Peek());
        Assert.Equal(0, store.TrayMenuIndex.Peek());

        store.MoveTrayMenuSelection(1);
        Assert.Equal(1, store.TrayMenuIndex.Peek());
        store.MoveTrayMenuSelection(-1);
        Assert.Equal(0, store.TrayMenuIndex.Peek());
        store.MoveTrayMenuSelection(-1);
        Assert.Equal(TrayMenu.Items.Count - 1, store.TrayMenuIndex.Peek());
        store.MoveTrayMenuSelection(1);
        Assert.Equal(0, store.TrayMenuIndex.Peek());

        // Enter on index 1 = Quick Search: closes the menu, restores the window and opens quick search.
        store.MoveTrayMenuSelection(1);
        store.ActivateTrayMenuSelection();
        Assert.False(store.TrayMenuOpen.Peek());
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.Equal(1, store.TrayShowCount);

        // Activating by item index 4 = Release Memory; menu closes, no window restore.
        store.ShowTrayMenuAt(10, 10);
        store.ActivateTrayMenuItem(4);
        Assert.False(store.TrayMenuOpen.Peek());
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Equal(1, store.TrayShowCount);

        // Moving selection while closed is ignored.
        store.MoveTrayMenuSelection(1);
        Assert.Equal(0, store.TrayMenuIndex.Peek());
        store.ActivateTrayMenuSelection();
        Assert.Equal(1, store.TrayShowCount);
    }

    [Fact]
    public void TrayService_AttachToStore_UpdatesDynamicTooltip()
    {
        using var ws = new TempWorkspace("tray-tooltip");
        using var store = NewStore(indexDirectory: ws.Dir("index"));
        using var service = NewHeadlessTray(store);
        store.AttachTrayService(service);
        service.Start();
        Assert.Contains("Awaf v", service.TooltipText);
        Assert.Contains("1 个标签页", service.TooltipText);
        Assert.Contains("当前: 主页", service.TooltipText);
        Assert.Contains("内存", service.TooltipText);
        Assert.True(service.TooltipText.Length <= TrayIconService.MaxTooltipLength);

        string folder = ws.Dir("alpha");
        store.ShowWindowFromTray();
        var task = store.OpenExternalLocationAsync(folder);
        Assert.True(SpinWait.SpinUntil(() => task.IsCompleted, 5000));
        store.RefreshTrayTooltip();
        Assert.Contains("2 个标签页", service.TooltipText);
        Assert.Contains(Path.GetFileName(folder), service.TooltipText);

        store.HideWindowToTray();
        Assert.Contains("已隐藏到托盘", service.TooltipText);
        store.ShowWindowFromTray();
        Assert.DoesNotContain("已隐藏到托盘", service.TooltipText);
        store.DetachTrayService(service);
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
        store.OpenSettings("window");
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

        BringIntoView(app, "set-close-to-tray");
        var closeToTray = app.RequireById("set-close-to-tray");
        Assert.Equal("true", closeToTray.GetAttribute("aria-checked"));
        app.Click(closeToTray);
        app.Pump(3);
        Assert.False(store.CloseToTray.Peek());
        app.Click(app.RequireById("set-close-to-tray"));
        app.Pump(3);
        Assert.True(store.CloseToTray.Peek());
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

    [Fact]
    public void TrayMenuWindowRoot_HeadlessRender_ShowsLiveHeaderInfoAndClickableActions()
    {
        using var store = NewStore();
        var root = new TrayMenuWindowRoot(store);
        using var app = HeadlessApp.StartWithApplication(new TrayMenuTestApplication(root), store, 340, 484, 3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        Assert.Equal("Awaf", app.RequireById("tray-menu-title").TextContent);
        string sub = app.RequireById("tray-menu-sub").TextContent;
        Assert.Contains("系统托盘", sub);
        Assert.Contains($"v{AwafStore.CurrentVersionText}", sub);
        Assert.Contains("1 个标签页", sub);
        Assert.Equal("运行中", app.RequireById("tray-menu-status").TextContent.Trim());
        Assert.Contains("主页", app.RequireById("tray-menu-info-folder").TextContent);
        Assert.Contains("内存", app.RequireById("tray-menu-info-memory").TextContent);

        for (int i = 0; i < TrayMenu.Items.Count; i++)
            Assert.NotNull(app.FindById("tray-menu-item-" + i));
        var first = app.RequireById("tray-menu-item-0");
        Assert.Contains("隐藏到托盘", first.TextContent);
        Assert.Contains("is-selected", first.Classes);
        Assert.Equal("ToggleWindow", first.GetAttribute("data-tray-menu-command"));
        Assert.Equal("menuitem", first.GetAttribute("role"));
        var exit = app.RequireById("tray-menu-item-7");
        Assert.Contains("退出 Awaf", exit.TextContent);
        Assert.Contains("danger", exit.Classes);
        Assert.Equal("Exit", exit.GetAttribute("data-tray-menu-command"));

        // Pointer click on item 1 (Quick Search) runs the action and restores the window.
        app.Click(app.RequireById("tray-menu-item-1"));
        app.Pump(2);
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.Equal(1, store.TrayShowCount);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void TrayMenuWindowRoot_KeyboardNavigation_UpDownEnterAndEscape()
    {
        using var store = NewStore();
        store.ShowTrayMenuAt(10, 10);
        Assert.True(store.TrayMenuOpen.Peek());
        var root = new TrayMenuWindowRoot(store);
        using var app = HeadlessApp.StartWithApplication(new TrayMenuTestApplication(root), store, 340, 484, 3);
        Assert.Equal(0, app.ErrorCount);

        app.PressKey(PhysicalKey.ArrowDown);
        Assert.Equal(1, store.TrayMenuIndex.Peek());
        Assert.Contains("is-selected", app.RequireById("tray-menu-item-1").Classes);
        app.PressKey(PhysicalKey.ArrowUp);
        Assert.Equal(0, store.TrayMenuIndex.Peek());
        app.PressKey(PhysicalKey.ArrowUp);
        Assert.Equal(TrayMenu.Items.Count - 1, store.TrayMenuIndex.Peek());
        Assert.Contains("is-selected", app.RequireById("tray-menu-item-7").Classes);

        // Enter on the last item (Exit) closes the menu and raises the real exit flag.
        app.PressKey(PhysicalKey.Enter);
        Assert.False(store.TrayMenuOpen.Peek());
        Assert.True(store.ExitRequested);

        store.ShowTrayMenuAt(10, 10);
        app.Pump(2);
        Assert.True(store.TrayMenuOpen.Peek());
        app.PressKey(PhysicalKey.Escape);
        Assert.False(store.TrayMenuOpen.Peek());
        Assert.Equal(0, app.ErrorCount);
    }
}

/// <summary>Headless single-view host that mounts an arbitrary component (used to render the tray card in tests).</summary>
internal sealed class TrayMenuTestApplication : Application
{
    readonly Component _root;

    public TrayMenuTestApplication(Component root) => _root = root;

    public override void OnFrameworkInitializationCompleted()
    {
        if (Lifetime is SingleViewApplicationLifetime single) single.MainView = _root;
    }
}

/// <summary>Test dispatcher that only treats code run inside <see cref="RunOnUiThread"/> as UI-thread work.</summary>
internal sealed class FakeUiDispatcher : IDispatcher
{
    readonly Queue<Action> _queue = new();
    bool _onUiThread;

    public int PostCount { get; private set; }

    public bool CheckAccess() => _onUiThread;

    public void Post(Action action)
    {
        PostCount++;
        _queue.Enqueue(action);
    }

    public void RunOnUiThread(Action action)
    {
        Assert.False(_onUiThread);
        _onUiThread = true;
        try
        {
            action();
            while (_queue.Count > 0) _queue.Dequeue()();
        }
        finally
        {
            _onUiThread = false;
        }
    }
}

/// <summary>Headless stand-in for the native tray-menu popup window used by TrayMenuHost tests.</summary>
internal sealed class FakeTrayMenuWindow : ITrayMenuWindow
{
    public bool IsVisible { get; private set; }
    public bool IsClosed { get; private set; }
    public bool Topmost { get; set; }
    public Size LastSize { get; set; }
    public Point LastPosition { get; set; }
    public int ShowCount { get; private set; }
    public int ActivateCount { get; private set; }
    public int CloseCount { get; private set; }
    public event Action? Closed;
    public event Action? Deactivated;

    public void MoveAndResize(Point position, Size size)
    {
        LastPosition = position;
        LastSize = size;
    }

    public void Show()
    {
        ShowCount++;
        IsVisible = true;
    }

    public void Hide() => IsVisible = false;

    public void Activate() => ActivateCount++;

    public void Close()
    {
        if (IsClosed) return;
        CloseCount++;
        IsVisible = false;
        IsClosed = true;
        Closed?.Invoke();
    }

    public void RaiseDeactivated() => Deactivated?.Invoke();
}
