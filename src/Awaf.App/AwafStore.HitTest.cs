using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Native hit-testing for the WindowChrome-like extended client-area window. Interactive title-bar clusters
/// (nav/search/palette, action buttons, caption buttons) stay client; caption buttons map to their native
/// non-client hit codes (pressing the maximize button also gets the Windows Snap Layouts flyout); the rest of
/// the custom title bar is reported as Caption so Windows provides native drag, double-click maximize, system
/// menu, Aero Snap, Aero Shake and the DWM window shadow/frame.
/// </summary>
public sealed partial class AwafStore
{
    static readonly string[] s_titleClientIds = ["title-center", "title-actions", "title-captions"];
    // Comfortable titlebar is 54 logical px; keep a generous early-out band above any DPI/titlebar height.
    const double TitleBarHitTestBand = 120;

    public WindowHitTestKind ResolveMainWindowHitTest(Point point)
    {
        if (point.Y < 0 || point.Y > TitleBarHitTestBand) return WindowHitTestKind.Client;
        var root = _uiRoot?.RootElement;
        if (root is null) return WindowHitTestKind.Default;
        // Overlay sheets/palettes/dialogs sit above the custom title bar. Without this check the hidden
        // title-bar elements behind them (especially the caption buttons) still win the native hit test,
        // so clicking an overlay header could drag or maximize the window instead of pressing the control.
        if (OverlayHitAt(point)) return WindowHitTestKind.Client;
        var titlebar = FindElementById(root, "titlebar");
        if (titlebar is null) return WindowHitTestKind.Client;
        if (!titlebar.BoundingRect.Contains(point)) return WindowHitTestKind.Client;

        if (ElementContains(root, "win-min", point)) return WindowHitTestKind.MinimizeButton;
        if (ElementContains(root, "win-max", point)) return WindowHitTestKind.MaximizeButton;
        if (ElementContains(root, "win-close", point)) return WindowHitTestKind.CloseButton;

        foreach (string id in s_titleClientIds)
            if (ElementContains(root, id, point)) return WindowHitTestKind.Client;
        return WindowHitTestKind.Caption;
    }

    bool OverlayHitAt(Point point)
    {
        var hit = _uiRoot?.Input?.HitTester?.HitTest(point);
        for (var node = hit; node is not null; node = node.Parent)
            if (node.Classes.Contains("overlay-layer")) return true;
        return false;
    }

    static bool ElementContains(Element root, string id, Point point)
    {
        var element = FindElementById(root, id);
        return element is not null && element.BoundingRect.Contains(point);
    }
}
