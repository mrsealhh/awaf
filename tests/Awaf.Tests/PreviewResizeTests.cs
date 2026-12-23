using Awaf.App;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class PreviewResizeTests
{
    static AwafStore NewStore(string? settingsPath = null, bool persist = false)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: persist, settingsPath: settingsPath, restoreSession: false, autoLoad: false);
    }

    static void Send(HeadlessApp app, RawPointerEventType type, Point p, PointerButtons changed, PointerButtons buttons)
    {
        app.Window.SendPointer(new RawPointerEvent(type, PointerType.Mouse, 1, p, changed, buttons, KeyModifiers.None, TimeSpan.Zero, 0.5f, 0, 0));
    }

    [Fact]
    public void Settings_PreviewPaneWidth_DefaultsNormalizesAndRoundTrips()
    {
        var settings = new AwafSettings();
        Assert.Equal(ThemeSettingValues.DefaultPreviewPaneWidth, settings.PreviewPaneWidth);
        settings.PreviewPaneWidth = 10;
        settings.Normalize();
        Assert.Equal(ThemeSettingValues.MinPreviewPaneWidth, settings.PreviewPaneWidth);
        settings.PreviewPaneWidth = 9999;
        settings.Normalize();
        Assert.Equal(ThemeSettingValues.MaxPreviewPaneWidth, settings.PreviewPaneWidth);
        settings.PreviewPaneWidth = 420.4;
        settings.Normalize();
        Assert.Equal(420, settings.PreviewPaneWidth);

        using var ws = new TempWorkspace("preview-width-settings");
        string path = ws.PathOf("settings.json");
        Assert.True(SettingsStore.Save(new AwafSettings { PreviewPaneWidth = 460 }, path));
        Assert.Equal(460, SettingsStore.Load(path).PreviewPaneWidth);
    }

    [Fact]
    public void Store_PreviewResize_ClampsPersistsAndCancels()
    {
        using var ws = new TempWorkspace("preview-width-store");
        ws.Dir("profile");
        string settings = ws.PathOf("profile/settings.json");
        using var store = NewStore(settings, persist: true);
        Assert.Equal(318, store.PreviewPaneWidth.Peek());

        store.BeginPreviewResize(500);
        Assert.True(store.IsResizingPreview);
        store.UpdatePreviewResize(400); // drag left 100px -> wider
        Assert.Equal(418, store.PreviewPaneWidth.Peek());
        store.EndPreviewResize();
        Assert.False(store.IsResizingPreview);
        Assert.Equal(418, SettingsStore.Load(settings).PreviewPaneWidth);

        store.BeginPreviewResize(500);
        store.UpdatePreviewResize(100000); // drag far right -> min clamp
        Assert.Equal(ThemeSettingValues.MinPreviewPaneWidth, store.PreviewPaneWidth.Peek());
        Assert.True(store.CancelPreviewResize());
        Assert.Equal(418, store.PreviewPaneWidth.Peek());

        store.BeginPreviewResize(500);
        store.UpdatePreviewResize(-100000); // drag far left -> max clamp
        Assert.Equal(ThemeSettingValues.MaxPreviewPaneWidth, store.PreviewPaneWidth.Peek());
        store.EndPreviewResize();

        store.ResetPreviewPaneWidth();
        Assert.Equal(ThemeSettingValues.DefaultPreviewPaneWidth, store.PreviewPaneWidth.Peek());
    }

    [Fact]
    public void Headless_DragPreviewHandle_ResizesPaneAndPersists()
    {
        using var ws = new TempWorkspace("preview-width-ui");
        string data = ws.Dir("data");
        ws.Write("data/Alpha.txt", "alpha");
        ws.Dir("profile");
        string settings = ws.PathOf("profile/settings.json");
        using var store = NewStore(settings, persist: true);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);

        var handle = app.RequireById("preview-resize-handle");
        var paneBefore = app.RequireById("preview-pane");
        double beforeWidth = paneBefore.BoundingRect.Width;
        double beforeSetting = store.PreviewPaneWidth.Peek();
        var start = handle.BoundingRect.Center;
        var target = new Point(start.X - 70, start.Y);

        Send(app, RawPointerEventType.Move, start, PointerButtons.None, PointerButtons.None);
        Send(app, RawPointerEventType.Down, start, PointerButtons.Left, PointerButtons.Left);
        app.Pump(1);
        Send(app, RawPointerEventType.Move, target, PointerButtons.None, PointerButtons.Left);
        app.Pump(1);
        Assert.True(store.IsResizingPreview);
        Send(app, RawPointerEventType.Up, target, PointerButtons.Left, PointerButtons.None);
        app.Pump(3);

        Assert.False(store.IsResizingPreview);
        Assert.True(store.PreviewPaneWidth.Peek() > beforeSetting + 40);
        Assert.True(app.RequireById("preview-pane").BoundingRect.Width > beforeWidth + 30);
        Assert.Equal(store.PreviewPaneWidth.Peek(), SettingsStore.Load(settings).PreviewPaneWidth);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Headless_EscapeCancelsPreviewResize()
    {
        using var ws = new TempWorkspace("preview-width-esc");
        string data = ws.Dir("data");
        ws.Write("data/Alpha.txt", "alpha");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);
        double startWidth = store.PreviewPaneWidth.Peek();
        var handle = app.RequireById("preview-resize-handle");
        var p = handle.BoundingRect.Center;
        Send(app, RawPointerEventType.Move, p, PointerButtons.None, PointerButtons.None);
        Send(app, RawPointerEventType.Down, p, PointerButtons.Left, PointerButtons.Left);
        app.Pump(1);
        Send(app, RawPointerEventType.Move, new Point(p.X - 90, p.Y), PointerButtons.None, PointerButtons.Left);
        app.Pump(1);
        Assert.NotEqual(startWidth, store.PreviewPaneWidth.Peek());
        app.PressKey(PhysicalKey.Escape);
        app.Pump(2);
        Assert.False(store.IsResizingPreview);
        Assert.Equal(startWidth, store.PreviewPaneWidth.Peek());
        Assert.Equal(0, app.ErrorCount);
    }
}
