using Awaf.App;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class DualPaneTests
{
    static AwafStore NewStore(string? settingsPath = null, bool persist = false, bool restoreSession = false, string? indexDirectory = null)
    {
        // Clear xUnit/thread-local dispatchers so stale headless hosts never capture state writes.
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: persist, settingsPath: settingsPath, restoreSession: restoreSession, autoLoad: false, indexDirectory: indexDirectory);
    }

    static async Task AwaitUi(HeadlessApp app, Task task, int timeoutMs = 10000)
    {
        app.WaitUntil(() => task.IsCompleted, timeoutMs);
        Assert.True(task.IsCompleted, "UI-thread operation did not complete");
        await task;
    }

    static void Send(HeadlessApp app, RawPointerEventType type, Point p, PointerButtons changed, PointerButtons buttons, KeyModifiers mods = KeyModifiers.None)
    {
        app.Window.SendPointer(new RawPointerEvent(type, PointerType.Mouse, 1, p, changed, buttons, mods, TimeSpan.Zero, 0.5f, 0, 0));
    }

    static Point P(double x, double y) => new((float)x, (float)y);
    static Point Center(HeadlessApp app, string id) => app.RequireById(id).BoundingRect.Center;

    static void DragBetween(HeadlessApp app, Point from, Point to)
    {
        Send(app, RawPointerEventType.Move, from, PointerButtons.None, PointerButtons.None);
        Send(app, RawPointerEventType.Down, from, PointerButtons.Left, PointerButtons.Left);
        app.Pump(1);
        for (int i = 1; i <= 4; i++)
        {
            double t = i / 4.0;
            var p = P(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);
            Send(app, RawPointerEventType.Move, p, PointerButtons.None, PointerButtons.Left);
            app.Pump(1);
        }
        Send(app, RawPointerEventType.Up, to, PointerButtons.Left, PointerButtons.None);
        app.Pump(2);
    }

    // ---- Store-level split state --------------------------------------------------------------------------

    [Fact]
    public async Task DualPane_DefaultOff_PersistsToggleAndSecondaryFolder()
    {
        using var ws = new TempWorkspace("dual-persist");
        string left = ws.Dir("root/left");
        ws.Write("root/left/a.txt", "a");
        string right = ws.Dir("root/right");
        ws.Write("root/right/b.txt", "b");
        string settings = ws.PathOf("profile/settings.json");
        ws.Dir("profile/index");

        using (var store = NewStore(settingsPath: settings, persist: true, restoreSession: true, indexDirectory: ws.PathOf("profile/index")))
        {
            Assert.False(store.DualPaneEnabled.Peek());
            Assert.Equal(PaneSide.Primary, store.ActivePane.Peek());
            Assert.True(await store.NavigateAsync(left));
            store.ToggleDualPane();
            Assert.True(store.DualPaneEnabled.Peek());
            Assert.Equal(PaneSide.Primary, store.ActivePane.Peek());
            Assert.True(await store.NavigateSecondaryAsync(right));
            Assert.Equal(right, store.SecondaryListing.Peek().Path);
            store.Persist();

            var saved = SettingsStore.Load(settings);
            Assert.True(saved.DualPane);
            Assert.Equal(right, saved.DualPaneSecondaryPath);
        }

        using (var restored = NewStore(settingsPath: settings, persist: true, restoreSession: true, indexDirectory: ws.PathOf("profile/index")))
        {
            Assert.True(restored.DualPaneEnabled.Peek());
            Assert.Equal(right, restored.SecondaryLocation);
            Assert.True(await restored.NavigateSecondaryAsync(right, addToHistory: false, forceReload: true));
            Assert.Equal(right, restored.SecondaryListing.Peek().Path);
            restored.SetDualPaneEnabled(false);
            Assert.False(restored.DualPaneEnabled.Peek());
            Assert.Equal(PaneSide.Primary, restored.ActivePane.Peek());
        }
    }

    [Fact]
    public async Task SecondaryPane_NavigatesIndependently_WithHistorySelectionPreviewAndActiveRouting()
    {
        using var ws = new TempWorkspace("dual-nav");
        string left = ws.Dir("root/left");
        ws.Write("root/left/alpha.txt", "alpha body");
        string right = ws.Dir("root/right");
        ws.Dir("root/right/Sub");
        ws.Write("root/right/beta.txt", "beta body");
        ws.Write("root/right/Sub/inner.txt", "inner");
        string sub = ws.PathOf("root/right/Sub");

        using var store = NewStore();
        Assert.True(await store.NavigateAsync(left));
        Assert.Equal(left, store.Listing.Peek().Path);
        Assert.Equal("alpha.txt", store.SelectedEntries().Single().Name);

        store.SetDualPaneEnabled(true);
        Assert.True(await store.NavigateSecondaryAsync(right));
        Assert.Equal(left, store.Listing.Peek().Path);
        Assert.Equal(right, store.SecondaryListing.Peek().Path);

        // Secondary selection and preview are independent from the primary pane.
        string beta = ws.PathOf("root/right/beta.txt");
        Assert.True(store.SelectSecondaryPath(beta));
        Assert.Equal("beta.txt", store.SecondarySelectedEntries().Single().Name);
        Assert.Equal("alpha.txt", store.SelectedEntries().Single().Name);
        await TempWorkspace.WaitAsync(() => !store.SecondaryPreview.Peek().Loading && store.SecondaryPreview.Peek().Data?.Name == "beta.txt");
        Assert.Contains("beta body", store.SecondaryPreview.Peek().Data!.Text);

        store.ActivatePane(PaneSide.Secondary);
        Assert.True(store.IsSecondaryActive);
        Assert.Contains("is-active", store.SplitPaneClass(PaneSide.Secondary));
        Assert.DoesNotContain("is-active", store.SplitPaneClass(PaneSide.Primary));

        // Opening a folder in the secondary pane leaves the primary listing untouched.
        var subRow = store.SecondaryRows.First(e => string.Equals(e.Name, "Sub", StringComparison.OrdinalIgnoreCase));
        await store.OpenSecondaryEntryAsync(subRow);
        Assert.Equal(sub, store.SecondaryListing.Peek().Path);
        Assert.Equal(left, store.Listing.Peek().Path);

        // Back / forward / up use the active pane.
        await store.GoBackAsync();
        Assert.Equal(right, store.SecondaryListing.Peek().Path);
        Assert.True(store.SecondaryCanGoForward);
        await store.GoForwardAsync();
        Assert.Equal(sub, store.SecondaryListing.Peek().Path);
        await store.NavigateUpAsync();
        Assert.Equal(right, store.SecondaryListing.Peek().Path);
        Assert.Equal(left, store.Listing.Peek().Path);

        // Closing split mode returns safely to the primary pane.
        store.SetDualPaneEnabled(false);
        Assert.False(store.DualPaneEnabled.Peek());
        Assert.Equal(PaneSide.Primary, store.ActivePane.Peek());
        Assert.True(await store.NavigateAsync(right));
        Assert.Equal(right, store.Listing.Peek().Path);
    }

    [Fact]
    public async Task DualPane_ShortcutPaletteAndSecondaryContextMenus()
    {
        using var ws = new TempWorkspace("dual-palette");
        string left = ws.Dir("root/left");
        ws.Write("root/left/a.txt", "a");
        string right = ws.Dir("root/right");
        ws.Write("root/right/b.txt", "b");

        Assert.Equal("Ctrl+\\", ShortcutCatalog.Find("dual-pane")?.DefaultGesture);
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(left));
        var palette = store.BuildPaletteItems("dual");
        Assert.Contains(palette, i => i.Id == "cmd-dual-pane");
        Assert.Contains(palette, i => i.Id == "cmd-dual-pane-switch");
        Assert.Contains(palette, i => i.Id == "cmd-dual-pane-mirror");

        store.ToggleDualPane();
        Assert.True(await store.NavigateSecondaryAsync(right));
        store.ToggleActivePane();
        Assert.Equal(PaneSide.Secondary, store.ActivePane.Peek());
        store.ToggleActivePane();
        Assert.Equal(PaneSide.Primary, store.ActivePane.Peek());

        var entry = store.SecondaryRows.First(e => e.Name == "b.txt");
        store.OpenSecondaryRowContextMenu(entry, 40, 60);
        var menu = store.ContextMenu.Peek();
        Assert.NotNull(menu);
        Assert.Equal(PaneSide.Secondary, menu!.Pane);
        Assert.Equal(entry.Path, menu.Entry?.Path);
        Assert.False(menu.OnEmpty);
        Assert.Equal(PaneSide.Secondary, store.ActivePane.Peek());
        store.CloseContextMenu();

        store.OpenSecondaryBackgroundContextMenu(10, 20);
        var background = store.ContextMenu.Peek();
        Assert.NotNull(background);
        Assert.Equal(PaneSide.Secondary, background!.Pane);
        Assert.True(background.OnEmpty);
        store.CloseContextMenu();

        // Secondary-targeted commands route to the secondary pane.
        store.ActivatePane(PaneSide.Secondary);
        store.PromptNewFolder();
        Assert.Equal("新建文件夹（右侧窗格）", store.Dialog.Peek()?.Title);
        store.DialogInput.Value = "RightNew";
        await store.SubmitDialogAsync("RightNew");
        await TempWorkspace.WaitAsync(() => Directory.Exists(ws.PathOf("root/right/RightNew")));
        Assert.True(Directory.Exists(ws.PathOf("root/right/RightNew")));
        Assert.False(Directory.Exists(ws.PathOf("root/left/RightNew")));
        Assert.Contains(store.SecondaryListing.Peek().Entries, e => e.Name == "RightNew");
    }

    [Fact]
    public async Task CrossPaneDrop_MovesFileThroughSecondaryBackgroundAndBackToPrimaryFolder()
    {
        using var ws = new TempWorkspace("dual-drop");
        string left = ws.Dir("root/left");
        string target = ws.Dir("root/left/Target");
        ws.Write("root/left/Alpha.txt", "alpha");
        string right = ws.Dir("root/right");
        ws.Write("root/right/b.txt", "beta");

        using var store = NewStore();
        Assert.True(await store.NavigateAsync(left));
        store.SetDualPaneEnabled(true);
        Assert.True(await store.NavigateSecondaryAsync(right));

        var alpha = store.Listing.Peek().Entries.First(e => e.Name == "Alpha.txt");
        Assert.True(store.SelectPath(alpha.Path));
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        Assert.True(store.UpdateEntryDragSecondaryBackground());
        Assert.Equal(right, store.DragTargetPath);
        Assert.Contains("is-drop-target", store.BackgroundDropClassFor(PaneSide.Secondary));
        Assert.Equal("", store.BackgroundDropClassFor(PaneSide.Primary));
        Assert.True(await store.CompleteDropAsync());
        Assert.True(File.Exists(ws.PathOf("root/right/Alpha.txt")));
        Assert.False(File.Exists(ws.PathOf("root/left/Alpha.txt")));
        await TempWorkspace.WaitAsync(() => store.SecondaryListing.Peek().Entries.Any(e => e.Name == "Alpha.txt") && !store.SecondaryListing.Peek().Loading);
        Assert.Contains(store.SecondaryListing.Peek().Entries, e => e.Name == "Alpha.txt");

        // Drag the moved file from the secondary pane onto a primary folder row.
        store.ActivatePane(PaneSide.Secondary);
        var moved = store.SecondaryListing.Peek().Entries.First(e => e.Name == "Alpha.txt");
        Assert.True(store.SelectSecondaryPath(moved.Path));
        Assert.True(store.BeginSecondaryEntryDrag(moved, P(20, 20)));
        Assert.True(store.UpdateEntryDragTarget(target, hoverIsFolder: true));
        Assert.Equal(target, store.DragTargetPath);
        Assert.True(await store.CompleteDropAsync());
        Assert.True(File.Exists(ws.PathOf("root/left/Target/Alpha.txt")));
        Assert.False(File.Exists(ws.PathOf("root/right/Alpha.txt")));
    }

    // ---- Headless UI flows -------------------------------------------------------------------------------

    [Fact]
    public async Task HeadlessDualPane_RendersTwoPanes_HandlesSecondaryInteractionAndClosesSafely()
    {
        using var ws = new TempWorkspace("dual-ui");
        string left = ws.Dir("root/left");
        ws.Dir("root/left/Projects");
        ws.Write("root/left/alpha.txt", "alpha");
        string right = ws.Dir("root/right");
        string deep = ws.Dir("root/right/Deep");
        ws.Write("root/right/Deep/leaf.txt", "leaf");
        ws.Write("root/right/beta.txt", "beta body");
        using var store = NewStore(indexDirectory: ws.Dir("profile/index"));
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(left));
        app.Pump(3);
        Assert.Null(app.FindById("dual-pane"));
        Assert.NotNull(app.FindById("tb-dual-pane"));

        // Ctrl+\ toggles split mode on with the secondary pane loaded.
        app.PressKey(PhysicalKey.Backslash, KeyModifiers.Control);
        Assert.True(store.DualPaneEnabled.Peek());
        Assert.True(app.WaitUntil(() =>
        {
            var l = store.SecondaryListing.Peek();
            return !l.Loading && l.LoadedAt != DateTime.MinValue && l.Path.Length > 0;
        }));
        await AwaitUi(app, store.NavigateSecondaryAsync(right));
        app.Pump(4);
        Assert.NotNull(app.FindById("dual-pane"));
        Assert.NotNull(app.FindById("pane-left"));
        Assert.NotNull(app.FindById("pane-right"));
        Assert.NotNull(app.FindById("pane-right-header"));
        Assert.NotNull(app.FindById("pane-right-title"));
        Assert.NotNull(app.FindById("pane-left-crumbs"));
        Assert.NotNull(app.FindById("pane-right-crumbs"));
        Assert.NotNull(app.FindById("secondary-row-0"));
        Assert.True(app.RequireById("pane-left").HasClass("is-active"));
        Assert.False(app.RequireById("pane-right").HasClass("is-active"));

        int betaIndex = store.SecondaryRows.Select((e, i) => (e, i)).First(x => x.e.Name == "beta.txt").i;
        string betaRowId = "secondary-row-" + betaIndex;
        app.Click(app.RequireById(betaRowId));
        app.Pump(3);
        Assert.True(store.IsSecondaryActive);
        Assert.Equal("beta.txt", store.SecondarySelectedEntries().Single().Name);
        Assert.Equal("Projects", store.SelectedEntries().Single().Name);
        Assert.True(app.RequireById("pane-right").HasClass("is-active"));
        Assert.False(app.RequireById("pane-left").HasClass("is-active"));
        Assert.True(app.WaitUntil(() => !store.SecondaryPreview.Peek().Loading && store.SecondaryPreview.Peek().Data?.Name == "beta.txt"));
        app.Pump(3);
        Assert.NotNull(app.FindById("secondary-preview-pane"));
        Assert.Equal(left, store.Listing.Peek().Path);

        // Secondary context menu opens for the secondary pane.
        app.RightClick(app.RequireById(betaRowId));
        app.Pump(3);
        Assert.NotNull(store.ContextMenu.Peek());
        Assert.Equal(PaneSide.Secondary, store.ContextMenu.Peek()!.Pane);
        Assert.NotNull(app.FindById("ctx-open"));
        Assert.NotNull(app.FindById("ctx-properties"));
        app.PressKey(PhysicalKey.Escape);
        app.Pump(2);
        Assert.Null(store.ContextMenu.Peek());

        // Double-clicking a folder navigates only the secondary pane.
        int deepIndex = store.SecondaryRows.Select((e, i) => (e, i)).First(x => x.e.Name == "Deep").i;
        string deepRowId = "secondary-row-" + deepIndex;
        app.Click(app.RequireById(deepRowId));
        app.Click(app.RequireById(deepRowId));
        Assert.True(app.WaitUntil(() =>
        {
            var l = store.SecondaryListing.Peek();
            return !l.Loading && string.Equals(l.Path, deep, StringComparison.OrdinalIgnoreCase);
        }));
        app.Pump(3);
        Assert.Equal(left, store.Listing.Peek().Path);
        Assert.True(store.SecondaryCanGoBack);

        // Active-pane back button returns the secondary pane to right.
        app.Click(app.RequireById("pane-right-back"));
        Assert.True(app.WaitUntil(() =>
        {
            var l = store.SecondaryListing.Peek();
            return !l.Loading && string.Equals(l.Path, right, StringComparison.OrdinalIgnoreCase);
        }));
        app.Pump(3);
        Assert.Equal(right, store.SecondaryListing.Peek().Path);
        Assert.Equal(left, store.Listing.Peek().Path);

        // Toolbar toggle in split mode returns to the single-pane workspace safely.
        app.Click(app.RequireById("tb-dual-pane"));
        Assert.False(store.DualPaneEnabled.Peek());
        app.Pump(4);
        Assert.Null(app.FindById("dual-pane"));
        Assert.NotNull(app.FindById("row-0"));
        Assert.NotNull(app.FindById("tb-new-folder"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public async Task HeadlessDualPane_DragPrimaryRowOntoSecondaryFolderRow_MovesFile()
    {
        using var ws = new TempWorkspace("dual-ui-drag");
        string left = ws.Dir("root/left");
        ws.Write("root/left/Alpha.txt", "alpha");
        string right = ws.Dir("root/right");
        string dropFolder = ws.Dir("root/right/Drop");
        ws.Write("root/right/readme.txt", "readme");
        using var store = NewStore(indexDirectory: ws.Dir("profile/index"));
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(left));
        app.Pump(3);
        app.PressKey(PhysicalKey.Backslash, KeyModifiers.Control);
        Assert.True(store.DualPaneEnabled.Peek());
        Assert.True(app.WaitUntil(() =>
        {
            var l = store.SecondaryListing.Peek();
            return !l.Loading && l.LoadedAt != DateTime.MinValue;
        }));
        await AwaitUi(app, store.NavigateSecondaryAsync(right));
        app.Pump(4);

        int alphaIndex = store.Listing.Peek().Entries.Select((e, i) => (e, i)).First(x => x.e.Name == "Alpha.txt").i;
        string alphaRowId = "row-" + alphaIndex;
        app.Click(app.RequireById(alphaRowId));
        app.Pump(2);
        Assert.Equal("Alpha.txt", store.SelectedEntries().Single().Name);

        int dropIndex = store.SecondaryRows.Select((e, i) => (e, i)).First(x => x.e.Name == "Drop").i;
        string dropRowId = "secondary-row-" + dropIndex;
        var from = Center(app, alphaRowId);
        var to = Center(app, dropRowId);
        DragBetween(app, from, to);
        Assert.True(app.WaitUntil(() => File.Exists(Path.Combine(dropFolder, "Alpha.txt")) && !File.Exists(ws.PathOf("root/left/Alpha.txt")) && !store.IsDraggingEntries && store.HistoryEntries.Count > 0, 10000));
        app.Pump(4);
        Assert.False(File.Exists(ws.PathOf("root/left/Alpha.txt")));
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(dropFolder, "Alpha.txt")));
        Assert.True(store.CanUndo);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
