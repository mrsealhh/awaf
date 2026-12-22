using System.Runtime.InteropServices;
using System.Text;
using Awaf.Core;

namespace Awaf.App;

/// <summary>
/// Pure path list normalization shared by the native WM_DROPFILES bridge and the headless external-drop seam.
/// Accepts only fully-qualified file-system paths, trims surrounding whitespace, drops empty/unsupported
/// entries (for example shell virtual items that are not real paths), de-duplicates case-insensitively and
/// caps the batch at <see cref="MaxPaths"/>.
/// </summary>
public static class ExternalDropPaths
{
    public const int MaxPaths = 256;

    public static string[] Normalize(IEnumerable<string?>? rawPaths, int maxPaths = MaxPaths)
    {
        if (rawPaths is null) return [];
        int cap = Math.Clamp(maxPaths, 0, MaxPaths);
        if (cap == 0) return [];
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? raw in rawPaths)
        {
            if (result.Count >= cap) break;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string text = raw.Trim();
            if (text.Length == 0 || text.IndexOf('\0') >= 0) continue;
            if (OperatingSystem.IsWindows())
            {
                if (text.StartsWith("::", StringComparison.Ordinal)) continue;
                if (text.StartsWith(@"\\?\", StringComparison.Ordinal)) text = text[4..];
            }
            if (!Path.IsPathFullyQualified(text)) continue;
            if (!PathUtil.TryNormalize(text, null, out string normalized, out _)) continue;
            if (!Path.IsPathFullyQualified(normalized)) continue;
            if (seen.Add(normalized)) result.Add(normalized);
        }
        return result.ToArray();
    }
}

/// <summary>
/// Windows shell file-drop sink (OLE-free WM_DROPFILES) attached to the desktop window handle.
/// Enables <c>DragAcceptFiles</c> and subclasses the window procedure through ComCtl32
/// <c>SetWindowSubclass</c> (falling back to <c>SetWindowLongPtrW(GWLP_WNDPROC)</c>) so Explorer files and
/// folders dropped on the window are read with <c>DragQueryFileW</c> and passed to the store as paths.
/// NativeAOT-safe (classic DllImport + rooted static delegates); no-op when no HWND is available.
/// WM_DROPFILES is drained with DragFinish even when parsing or the callback fails.
/// </summary>
public sealed class WindowDropTarget : IDisposable
{
    public const int MaxPaths = ExternalDropPaths.MaxPaths;
    public const uint WmDropFiles = 0x0233;
    const uint WM_NCDESTROY = 0x0082;
    const int GWLP_WNDPROC = -4;
    const uint GMEM_MOVEABLE = 0x0002;
    const uint SubclassIdValue = 0x4157; // 'AW'
    const uint DragQueryCountSentinel = 0xFFFFFFFF;
    const int DropFilesHeaderBytes = 20;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate IntPtr SubclassProcDelegate(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate IntPtr WindowProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    static readonly object s_gate = new();
    static readonly Dictionary<IntPtr, WindowDropTarget> s_windows = new();
    static readonly SubclassProcDelegate s_subclassProc = SubclassProcImpl;
    static readonly WindowProcDelegate s_fallbackProc = FallbackProcImpl;
    static readonly IntPtr s_subclassProcPtr = Marshal.GetFunctionPointerForDelegate(s_subclassProc);
    static readonly IntPtr s_fallbackProcPtr = Marshal.GetFunctionPointerForDelegate(s_fallbackProc);
    static readonly UIntPtr s_subclassId = new(SubclassIdValue);

    readonly Action<IReadOnlyList<string>> _onPaths;
    IntPtr _hwnd;
    IntPtr _oldWndProc;
    bool _usesSubclass;
    bool _attached;
    bool _disposed;

    public WindowDropTarget(IntPtr hwnd, Action<IReadOnlyList<string>> onPaths)
    {
        _hwnd = hwnd;
        _onPaths = onPaths ?? throw new ArgumentNullException(nameof(onPaths));
    }

    public IntPtr WindowHandle => _hwnd;
    public bool IsAttached => _attached && _hwnd != IntPtr.Zero;
    /// <summary>Diagnostic Win32 error text from the last failed Attach attempt, if any.</summary>
    public string? AttachError { get; private set; }
    /// <summary>True when the ComCtl32 subclass API was used; false when the GWLP_WNDPROC fallback is active.</summary>
    public bool UsesComCtlSubclass => _usesSubclass;
    public static bool IsDropMessage(uint msg) => msg == WmDropFiles;

    /// <summary>Registers the drop sink on the window. Returns false (without throwing) when the HWND is missing or rejected.</summary>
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
                    AppPaths.Log("drop-bridge-attach", "SetWindowSubclass and SetWindowLongPtrW both failed: " + (AttachError ?? ""));
                    return false;
                }
                s_windows[_hwnd] = this;
                _attached = true;
                DragAcceptFiles(_hwnd, true);
                return true;
            }
            catch (Exception ex)
            {
                AppPaths.Log("drop-bridge-attach", ex);
                _attached = false;
                s_windows.Remove(_hwnd);
                return false;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IntPtr hwnd;
        bool wasAttached = _attached;
        bool usesSubclass = _usesSubclass;
        IntPtr oldProc = _oldWndProc;
        lock (s_gate)
        {
            hwnd = _hwnd;
            if (hwnd != IntPtr.Zero) s_windows.Remove(hwnd);
            _attached = false;
            _hwnd = IntPtr.Zero;
            _oldWndProc = IntPtr.Zero;
        }
        if (!wasAttached || hwnd == IntPtr.Zero || !OperatingSystem.IsWindows()) return;
        try
        {
            if (usesSubclass)
                RemoveWindowSubclass(hwnd, s_subclassProcPtr, s_subclassId);
            else if (oldProc != IntPtr.Zero)
                SetWindowLongPtrCompat(hwnd, GWLP_WNDPROC, oldProc);
            DragAcceptFiles(hwnd, false);
        }
        catch (Exception ex)
        {
            AppPaths.Log("drop-bridge-dispose", ex);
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

    void OnDropFiles(IntPtr hDrop)
    {
        string[] paths;
        try
        {
            paths = ReadDropFiles(hDrop, MaxPaths);
        }
        catch (Exception ex)
        {
            AppPaths.Log("drop-bridge-query", ex);
            return;
        }
        if (paths.Length == 0) return;
        try
        {
            _onPaths(paths);
        }
        catch (Exception ex)
        {
            AppPaths.Log("drop-bridge-callback", ex);
        }
    }

    // ---- Native callbacks (static so the function pointers stay rooted and NativeAOT-safe) ----------------

    static IntPtr SubclassProcImpl(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, IntPtr dwRefData)
    {
        try
        {
            WindowDropTarget? target;
            lock (s_gate) s_windows.TryGetValue(hWnd, out target);
            if (target is not null)
            {
                if (msg == WmDropFiles)
                {
                    target.OnDropFiles(wParam);
                    return IntPtr.Zero;
                }
                if (msg == WM_NCDESTROY) target.OnWindowDestroyed();
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("drop-bridge-subclass", ex);
        }
        return DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    static IntPtr FallbackProcImpl(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        WindowDropTarget? target = null;
        lock (s_gate) s_windows.TryGetValue(hWnd, out target);
        if (target is not null)
        {
            if (msg == WmDropFiles)
            {
                try { target.OnDropFiles(wParam); }
                catch (Exception ex) { AppPaths.Log("drop-bridge-wndproc", ex); }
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

    // ---- WM_DROPFILES parsing ----------------------------------------------------------------------------

    /// <summary>
    /// Reads up to <paramref name="maxPaths"/> Unicode file names from an HDROP and always calls DragFinish.
    /// Returns an empty array for a zero handle or an empty drop.
    /// </summary>
    public static string[] ReadDropFiles(IntPtr hDrop, int maxPaths = MaxPaths)
    {
        if (hDrop == IntPtr.Zero) return [];
        int cap = Math.Clamp(maxPaths, 0, MaxPaths);
        IntPtr buffer = IntPtr.Zero;
        int capacityChars = 0;
        try
        {
            uint count = DragQueryFileW(hDrop, DragQueryCountSentinel, IntPtr.Zero, 0);
            if (count == 0 || cap == 0) return [];
            int take = (int)Math.Min(count, (uint)cap);
            var result = new List<string>(take);
            for (uint i = 0; i < (uint)take; i++)
            {
                uint length = DragQueryFileW(hDrop, i, IntPtr.Zero, 0);
                if (length == 0 || length > 32767) continue;
                int needed = (int)length + 2;
                if (needed > capacityChars)
                {
                    if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                    buffer = Marshal.AllocHGlobal(needed * sizeof(char));
                    capacityChars = needed;
                }
                uint copied = DragQueryFileW(hDrop, i, buffer, (uint)capacityChars);
                if (copied == 0) continue;
                string value = Marshal.PtrToStringUni(buffer, (int)copied) ?? "";
                if (value.Length > 0) result.Add(value);
            }
            return result.ToArray();
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            DragFinish(hDrop);
        }
    }

    /// <summary>
    /// Builds a real HDROP (DROPFILES + double-null-terminated UTF-16 list) in global memory so tests can
    /// exercise the DragQueryFileW parser without Explorer. Ownership transfers to <see cref="ReadDropFiles"/>.
    /// </summary>
    public static IntPtr CreateDropHandle(IReadOnlyList<string> paths)
    {
        var names = new List<string>();
        if (paths is not null)
        {
            foreach (string? name in paths)
                if (!string.IsNullOrEmpty(name)) names.Add(name);
        }
        var payload = new MemoryStream();
        var header = new byte[DropFilesHeaderBytes];
        BitConverter.GetBytes((uint)DropFilesHeaderBytes).CopyTo(header, 0);
        BitConverter.GetBytes(1).CopyTo(header, 16); // fWide = TRUE
        payload.Write(header, 0, header.Length);
        foreach (string name in names)
        {
            byte[] bytes = Encoding.Unicode.GetBytes(name);
            payload.Write(bytes, 0, bytes.Length);
            payload.WriteByte(0);
            payload.WriteByte(0);
        }
        payload.WriteByte(0);
        payload.WriteByte(0);
        byte[] all = payload.ToArray();
        IntPtr hGlobal = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)all.Length);
        if (hGlobal == IntPtr.Zero) return IntPtr.Zero;
        IntPtr ptr = GlobalLock(hGlobal);
        if (ptr == IntPtr.Zero)
        {
            GlobalFree(hGlobal);
            return IntPtr.Zero;
        }
        try { Marshal.Copy(all, 0, ptr, all.Length); }
        finally { GlobalUnlock(hGlobal); }
        return hGlobal;
    }

    // ---- Win32 interop -----------------------------------------------------------------------------------

    static IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr value) =>
        IntPtr.Size == 8 ? SetWindowLongPtrW(hWnd, nIndex, value) : (IntPtr)SetWindowLongW(hWnd, nIndex, value.ToInt32());

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool DragAcceptFiles(IntPtr hWnd, bool fAccept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern uint DragQueryFileW(IntPtr hDrop, uint iFile, IntPtr lpszFile, uint cch);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern void DragFinish(IntPtr hDrop);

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

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GlobalFree(IntPtr hMem);
}
