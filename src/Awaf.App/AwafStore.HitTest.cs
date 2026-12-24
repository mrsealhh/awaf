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

    static bool ElementContains(Element root, string id, Point point)
    {
        var element = FindElementById(root, id);
        return element is not null && element.BoundingRect.Contains(point);
    }
}
