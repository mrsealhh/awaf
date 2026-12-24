using System.Runtime.InteropServices;
using Awaf.Core;

namespace Awaf.App;

/// <summary>
/// Listens for external system clipboard changes (WM_CLIPBOARDUPDATE via AddClipboardFormatListener) on the
/// desktop window handle. Uses ComCtl32 SetWindowSubclass with a unique subclass id and a SetWindowLongPtrW
/// fallback; removes the listener/subclass on dispose and handles WM_NCDESTROY. Safe when no HWND/headless.
/// </summary>
public sealed class SystemClipboardMonitor : IDisposable
{
    public const uint WmClipboardUpdate = 0x031D;
    const uint WM_NCDESTROY = 0x0082;
    const int GWLP_WNDPROC = -4;
    const uint SubclassIdValue = 0x4143; // 'AC'

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate IntPtr SubclassProcDelegate(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate IntPtr WindowProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    static readonly object s_gate = new();
    static readonly Dictionary<IntPtr, SystemClipboardMonitor> s_windows = new();
    static readonly SubclassProcDelegate s_subclassProc = SubclassProcImpl;
    static readonly WindowProcDelegate s_fallbackProc = FallbackProcImpl;
    static readonly IntPtr s_subclassProcPtr = Marshal.GetFunctionPointerForDelegate(s_subclassProc);
    static readonly IntPtr s_fallbackProcPtr = Marshal.GetFunctionPointerForDelegate(s_fallbackProc);
    static readonly UIntPtr s_subclassId = new(SubclassIdValue);

    readonly Action _onChanged;
    IntPtr _hwnd;
    IntPtr _oldWndProc;
    bool _usesSubclass;
    bool _attached;
    bool _disposed;

    public SystemClipboardMonitor(IntPtr hwnd, Action onChanged)
    {
        _hwnd = hwnd;
        _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));
    }

    public IntPtr WindowHandle => _hwnd;
    public bool IsAttached => _attached && _hwnd != IntPtr.Zero;
    /// <summary>Diagnostic Win32 error text from the last failed Attach attempt, if any.</summary>
    public string? AttachError { get; private set; }
    /// <summary>True when the ComCtl32 subclass API was used; false when the GWLP_WNDPROC fallback is active.</summary>
    public bool UsesComCtlSubclass => _usesSubclass;

    public bool Attach()
    {
        if (_disposed) return false;
        if (_attached) return true;
        if (_hwnd == IntPtr.Zero || !OperatingSystem.IsWindows()) return false;
        lock (s_gate)
        {
            if (_attached) return true;
            if (s_windows.ContainsKey(_hwnd)) return false;
            try
            {
                bool ok = false;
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
                    AppPaths.Log("clipboard-monitor-attach", "SetWindowSubclass and SetWindowLongPtrW both failed: " + (AttachError ?? ""));
                    return false;
                }
                if (!AddClipboardFormatListener(_hwnd))
                {
                    int listenError = Marshal.GetLastWin32Error();
                    DetachSubclass(_hwnd, _usesSubclass, _oldWndProc);
                    _usesSubclass = false;
                    _oldWndProc = IntPtr.Zero;
                    AttachError = $"AddClipboardFormatListener failed ({listenError})";
                    AppPaths.Log("clipboard-monitor-attach", AttachError);
                    return false;
                }
                s_windows[_hwnd] = this;
                _attached = true;
                return true;
            }
            catch (Exception ex)
            {
                AttachError = ex.Message;
                AppPaths.Log("clipboard-monitor-attach", ex);
                DetachSubclass(_hwnd, _usesSubclass, _oldWndProc);
                _usesSubclass = false;
                _oldWndProc = IntPtr.Zero;
                s_windows.Remove(_hwnd);
                _attached = false;
                return false;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IntPtr hwnd;
        bool wasAttached;
        bool usesSubclass;
        IntPtr oldProc;
        lock (s_gate)
        {
            hwnd = _hwnd;
            wasAttached = _attached;
            usesSubclass = _usesSubclass;
            oldProc = _oldWndProc;
            if (hwnd != IntPtr.Zero) s_windows.Remove(hwnd);
            _attached = false;
            _hwnd = IntPtr.Zero;
            _oldWndProc = IntPtr.Zero;
        }
        if (!wasAttached || hwnd == IntPtr.Zero || !OperatingSystem.IsWindows()) return;
        try
        {
            RemoveClipboardFormatListener(hwnd);
            DetachSubclass(hwnd, usesSubclass, oldProc);
        }
        catch (Exception ex)
        {
            AppPaths.Log("clipboard-monitor-dispose", ex);
        }
    }

    static void DetachSubclass(IntPtr hwnd, bool usesSubclass, IntPtr oldProc)
    {
        try
        {
            if (usesSubclass) RemoveWindowSubclass(hwnd, s_subclassProcPtr, s_subclassId);
            else if (oldProc != IntPtr.Zero) SetWindowLongPtrCompat(hwnd, GWLP_WNDPROC, oldProc);
        }
        catch (Exception ex)
        {
            AppPaths.Log("clipboard-monitor-detach", ex);
        }
    }

    void OnWindowDestroyed()
    {
        lock (s_gate)
        {
            if (_hwnd != IntPtr.Zero) s_windows.Remove(_hwnd);
            _attached = false;
            _hwnd = IntPtr.Zero;
            _oldWndProc = IntPtr.Zero;
        }
    }

    void NotifyChanged()
    {
        try { _onChanged(); }
        catch (Exception ex) { AppPaths.Log("clipboard-monitor-callback", ex); }
    }

    // ---- Native callbacks (static so function pointers stay rooted and NativeAOT-safe) -------------------

    static IntPtr SubclassProcImpl(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData)
    {
        try
        {
            SystemClipboardMonitor? target;
            lock (s_gate) s_windows.TryGetValue(hWnd, out target);
            if (target is not null)
            {
                if (msg == WmClipboardUpdate)
                {
                    target.NotifyChanged();
                    return IntPtr.Zero;
                }
                if (msg == WM_NCDESTROY) target.OnWindowDestroyed();
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("clipboard-monitor-subclass", ex);
        }
        return DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    static IntPtr FallbackProcImpl(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        SystemClipboardMonitor? target = null;
        lock (s_gate) s_windows.TryGetValue(hWnd, out target);
        if (target is not null)
        {
            if (msg == WmClipboardUpdate)
            {
                target.NotifyChanged();
                return IntPtr.Zero;
            }
            if (msg == WM_NCDESTROY)
            {
                IntPtr old = target._oldWndProc;
                target.OnWindowDestroyed();
                if (old != IntPtr.Zero) return CallWindowProcW(old, hWnd, msg, wParam, lParam);
                return IntPtr.Zero;
            }
            IntPtr proc = target._oldWndProc;
            if (proc != IntPtr.Zero) return CallWindowProcW(proc, hWnd, msg, wParam, lParam);
        }
        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    // ---- Win32 interop -----------------------------------------------------------------------------------

    static IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr value) =>
        IntPtr.Size == 8 ? SetWindowLongPtrW(hWnd, nIndex, value) : (IntPtr)SetWindowLongW(hWnd, nIndex, value.ToInt32());

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CallWindowProcW(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
