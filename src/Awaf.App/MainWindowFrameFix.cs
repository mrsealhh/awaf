using System.Runtime.InteropServices;
using Awaf.Core;

namespace Awaf.App;

/// <summary>
/// Removes the visible native resize-frame margin around the main window while keeping the native
/// WS_OVERLAPPEDWINDOW style (DWM shadow, rounded corners, native resize loop, Aero Snap/Shake and
/// Snap Layouts hit codes). AwAUI's ExtendClientArea keeps the standard left/right/bottom resize
/// frame in the client calculation, which looks like an outer second window frame around the
/// custom-drawn chrome. For normal (non-maximized) windows we intercept WM_NCCALCSIZE and let the
/// client cover the full window rectangle; maximized windows stay on AwAUI's own calculation so the
/// taskbar/work-area inset is preserved.
/// </summary>
public sealed class MainWindowFrameFix : IDisposable
{
    const uint WM_NCCALCSIZE = 0x0083;
    const uint WM_NCDESTROY = 0x0082;
    const int GWLP_WNDPROC = -4;
    const uint SubclassIdValue = 0x4146; // 'AF'

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate IntPtr SubclassProcDelegate(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate IntPtr WindowProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    static readonly object s_gate = new();
    static readonly Dictionary<IntPtr, MainWindowFrameFix> s_windows = new();
    static readonly SubclassProcDelegate s_subclassProc = SubclassProcImpl;
    static readonly WindowProcDelegate s_fallbackProc = FallbackProcImpl;
    static readonly IntPtr s_subclassProcPtr = Marshal.GetFunctionPointerForDelegate(s_subclassProc);
    static readonly IntPtr s_fallbackProcPtr = Marshal.GetFunctionPointerForDelegate(s_fallbackProc);
    static readonly UIntPtr s_subclassId = new(SubclassIdValue);

    IntPtr _hwnd;
    IntPtr _oldWndProc;
    bool _usesSubclass;
    bool _attached;
    bool _disposed;

    public MainWindowFrameFix(IntPtr hwnd)
    {
        _hwnd = hwnd;
    }

    public IntPtr WindowHandle => _hwnd;
    public bool IsAttached => _attached && _hwnd != IntPtr.Zero;
    public bool UsesComCtlSubclass => _usesSubclass;
    public string? AttachError { get; private set; }

    public bool Attach()
    {
        if (_disposed) return false;
        if (_attached) return true;
        if (_hwnd == IntPtr.Zero || !OperatingSystem.IsWindows()) return false;
        lock (s_gate)
        {
            if (_attached) return true;
            if (s_windows.ContainsKey(_hwnd)) return false;
            bool ok = false;
            try
            {
                if (SetWindowSubclass(_hwnd, s_subclassProcPtr, s_subclassId, IntPtr.Zero))
                {
                    _usesSubclass = true;
                    ok = true;
                }
                else
                {
                    int subclassError = Marshal.GetLastWin32Error();
                    IntPtr old = SetWindowLongPtrCompat(_hwnd, GWLP_WNDPROC, s_fallbackProcPtr);
                    if (old != IntPtr.Zero)
                    {
                        _oldWndProc = old;
                        _usesSubclass = false;
                        ok = true;
                    }
                    else
                    {
                        int longError = Marshal.GetLastWin32Error();
                        AttachError = $"SetWindowSubclass failed ({subclassError}); SetWindowLongPtrW failed ({longError})";
                    }
                }
                if (!ok)
                {
                    AppPaths.Log("window-frame-fix", "attach failed: " + (AttachError ?? ""));
                    return false;
                }
                s_windows[_hwnd] = this;
                _attached = true;
                ApplyRoundCorners(_hwnd);
                return true;
            }
            catch (Exception ex)
            {
                AttachError = ex.Message;
                AppPaths.Log("window-frame-fix", ex);
                return false;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_attached) return;
        _attached = false;
        lock (s_gate)
        {
            if (_hwnd != IntPtr.Zero && s_windows.TryGetValue(_hwnd, out var current) && ReferenceEquals(current, this))
                s_windows.Remove(_hwnd);
            if (_hwnd != IntPtr.Zero)
            {
                try
                {
                    if (_usesSubclass) RemoveWindowSubclass(_hwnd, s_subclassProcPtr, s_subclassId);
                    else if (_oldWndProc != IntPtr.Zero) SetWindowLongPtrCompat(_hwnd, GWLP_WNDPROC, _oldWndProc);
                }
                catch (Exception ex) { AppPaths.Log("window-frame-fix-dispose", ex); }
            }
        }
        _hwnd = IntPtr.Zero;
        _oldWndProc = IntPtr.Zero;
    }

    /// <summary>
    /// Windows 11 only: ask DWM for standard rounded top-level corners explicitly, because a window whose
    /// client rect covers the full frame no longer inherits the default rounded frame automatically.
    /// DWM keeps maximized windows square when the explicit preference is ROUND.
    /// </summary>
    static void ApplyRoundCorners(IntPtr hwnd)
    {
        if (Environment.OSVersion.Version.Build < 22000) return;
        try
        {
            int preference = 2; // DWMWCP_ROUND
            _ = DwmSetWindowAttribute(hwnd, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref preference, sizeof(int));
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    static IntPtr SubclassProcImpl(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData)
    {
        if (uMsg == WM_NCCALCSIZE && wParam != IntPtr.Zero && !IsZoomed(hWnd) && !IsIconic(hWnd))
        {
            // Leave rgrc[0] untouched: Windows uses the proposed window rectangle as the client
            // rectangle when a WM_NCCALCSIZE handler returns 0, so the custom chrome fills the entire
            // window and no desktop/wallpaper strip shows around the outside.
            return IntPtr.Zero;
        }
        if (uMsg == WM_NCDESTROY)
        {
            lock (s_gate)
            {
                if (s_windows.TryGetValue(hWnd, out var fix)) fix._attached = false;
                s_windows.Remove(hWnd);
            }
        }
        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    static IntPtr FallbackProcImpl(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam)
    {
        if (uMsg == WM_NCCALCSIZE && wParam != IntPtr.Zero && !IsZoomed(hWnd) && !IsIconic(hWnd))
            return IntPtr.Zero;
        MainWindowFrameFix? fix;
        lock (s_gate) s_windows.TryGetValue(hWnd, out fix);
        if (uMsg == WM_NCDESTROY && fix is not null)
        {
            fix._attached = false;
            lock (s_gate)
            {
                if (s_windows.TryGetValue(hWnd, out var current) && ReferenceEquals(current, fix))
                    s_windows.Remove(hWnd);
            }
        }
        if (fix is { _oldWndProc: var old } && old != IntPtr.Zero)
            return CallWindowProcW(old, hWnd, uMsg, wParam, lParam);
        return DefWindowProcW(hWnd, uMsg, wParam, lParam);
    }

    static IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr value) =>
        IntPtr.Size == 8 ? SetWindowLongPtrW(hWnd, nIndex, value) : new IntPtr(SetWindowLongW(hWnd, nIndex, value.ToInt32()));

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("comctl32.dll", SetLastError = true)]
    static extern bool SetWindowSubclass(IntPtr hWnd, IntPtr pfnSubclass, UIntPtr uIdSubclass, IntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    static extern bool RemoveWindowSubclass(IntPtr hWnd, IntPtr pfnSubclass, UIntPtr uIdSubclass);

    [DllImport("comctl32.dll")]
    static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    static extern int SetWindowLongW(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    static extern IntPtr CallWindowProcW(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    internal static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    internal static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT { public int Left, Top, Right, Bottom; }
}
