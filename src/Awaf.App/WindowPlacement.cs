using System.Runtime.InteropServices;
using Awaf.Core;

namespace Awaf.App;

/// <summary>Win32 virtual-screen metrics for clamping restored window placement.</summary>
public static class WindowPlacementNative
{
    const int SM_XVIRTUALSCREEN = 76;
    const int SM_YVIRTUALSCREEN = 77;
    const int SM_CXVIRTUALSCREEN = 78;
    const int SM_CYVIRTUALSCREEN = 79;

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int nIndex);

    /// <summary>Returns the union of all monitors in physical pixels (multi-monitor negative coordinates allowed).</summary>
    public static ScreenRect GetVirtualScreenRect()
    {
        if (!OperatingSystem.IsWindows()) return WindowPlacementRules.DefaultScreen;
        try
        {
            int x = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int y = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int width = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            int height = GetSystemMetrics(SM_CYVIRTUALSCREEN);
            if (width > 0 && height > 0) return new ScreenRect(x, y, width, height);
        }
        catch (Exception ex)
        {
            AppPaths.Log("window-placement-metrics", ex);
        }
        return WindowPlacementRules.DefaultScreen;
    }

    /// <summary>Maps a saved placement to Win32-style virtual-screen coordinates, clamping to visible title strips.</summary>
    public static WindowPlacementSettings NormalizeForCurrentScreen(WindowPlacementSettings? placement) =>
        WindowPlacementRules.Normalize(placement, GetVirtualScreenRect());
}
