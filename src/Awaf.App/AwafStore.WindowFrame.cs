using Awaf.Core;

namespace Awaf.App;

public sealed partial class AwafStore
{
    const uint SWP_NOMOVE = 0x0002;
    const uint SWP_NOZORDER = 0x0004;
    const uint SWP_NOACTIVATE = 0x0010;
    const uint SWP_FRAMECHANGED = 0x0020;

    MainWindowFrameFix? _windowFrameFix;
    double _initialWindowOuterWidth;
    double _initialWindowOuterHeight;

    /// <summary>True once the full-client main-window frame fix is attached to the native window.</summary>
    public bool IsMainWindowFrameFixAttached => _windowFrameFix?.IsAttached == true;

    /// <summary>HWND observed by the frame fix, or zero.</summary>
    public IntPtr MainWindowFrameFixHandle => _windowFrameFix?.WindowHandle ?? IntPtr.Zero;

    /// <summary>Logical visible window size the first frame should present (saved placement or default).</summary>
    public void SetInitialWindowOuterSize(double width, double height)
    {
        if (width > 0 && height > 0)
        {
            _initialWindowOuterWidth = width;
            _initialWindowOuterHeight = height;
        }
    }

    /// <summary>
    /// Attaches the full-client WM_NCCALCSIZE fix so the custom chrome reaches all four window edges
    /// without the native resize-frame strip around it, and normalizes the first outer size to the
    /// requested logical size. Safe to call repeatedly; no-op without an attached native HWND.
    /// </summary>
    public bool EnsureMainWindowFrameFix()
    {
        if (_disposed) return false;
        if (!OperatingSystem.IsWindows()) return false;
        if (_windowFrameFix is { IsAttached: true }) return true;
        IntPtr hwnd = IntPtr.Zero;
        try
        {
            var handle = _window?.TryGetPlatformHandle();
            if (handle is { } platform && platform.IsValid && platform.Handle != IntPtr.Zero) hwnd = platform.Handle;
        }
        catch (Exception ex)
        {
            AppPaths.Log("window-frame-fix-handle", ex);
        }
        if (hwnd == IntPtr.Zero) return false;
        if (_windowFrameFix is not null)
        {
            try { _windowFrameFix.Dispose(); } catch { }
            _windowFrameFix = null;
        }
        var fix = new MainWindowFrameFix(hwnd);
        if (!fix.Attach())
        {
            fix.Dispose();
            return false;
        }
        _windowFrameFix = fix;
        ApplyInitialWindowOuterSize(hwnd);
        return true;
    }

    void ApplyInitialWindowOuterSize(IntPtr hwnd)
    {
        if (_initialWindowOuterWidth <= 0 || _initialWindowOuterHeight <= 0) return;
        try
        {
            uint dpi = MainWindowFrameFix.GetDpiForWindow(hwnd);
            double scale = dpi > 0 ? dpi / 96.0 : 1.0;
            int width = (int)Math.Round(_initialWindowOuterWidth * scale);
            int height = (int)Math.Round(_initialWindowOuterHeight * scale);
            if (width <= 0 || height <= 0) return;
            MainWindowFrameFix.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, width, height,
                SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }
        catch (Exception ex)
        {
            AppPaths.Log("window-frame-fix-size", ex);
        }
    }

    public void DisposeMainWindowFrameFix()
    {
        var fix = _windowFrameFix;
        _windowFrameFix = null;
        if (fix is null) return;
        try { fix.Dispose(); } catch (Exception ex) { AppPaths.Log("window-frame-fix-dispose", ex); }
    }
}
