using System.Runtime.InteropServices;
using Awaf.Core;

namespace Awaf.App;

/// <summary>
/// Real Windows system clipboard backend (classic DllImport only; NativeAOT safe, no COM/reflection):
/// writes CF_HDROP (DROPFILES + UTF-16 double-NUL path list) + "Preferred DropEffect" (DROPEFFECT_COPY/MOVE) +
/// CF_UNICODETEXT; reads CF_HDROP via DragQueryFileW (never DragFinish on the clipboard handle), falls back to
/// CF_UNICODETEXT path lines, retries OpenClipboard briefly and always closes it. No-op/false on non-Windows.
/// </summary>
public sealed class WindowsClipboardBackend : ISystemClipboardBackend
{
    const uint CF_UNICODETEXT = 13;
    const uint CF_HDROP = 15;
    const uint GMEM_MOVEABLE = 0x0002;
    const uint GMEM_ZEROINIT = 0x0040;
    const uint DragQueryCountSentinel = 0xFFFFFFFF;

    static readonly object s_gate = new();
    static readonly uint s_preferredDropEffectFormat = RegisterFormat("Preferred DropEffect");
    static readonly uint s_legacyDropEffectFormat = RegisterFormat("DropEffect");

    static uint RegisterFormat(string name)
    {
        if (!OperatingSystem.IsWindows()) return 0;
        try { return RegisterClipboardFormatW(name); }
        catch (Exception ex)
        {
            AppPaths.Log("system-clipboard-format", ex);
            return 0;
        }
    }

    public bool IsSupported => OperatingSystem.IsWindows();

    public long SequenceNumber
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return 0;
            try { return GetClipboardSequenceNumber(); }
            catch { return 0; }
        }
    }

    public ClipboardReadResult Read(int maxPaths = SystemClipboardData.MaxPaths)
    {
        if (!OperatingSystem.IsWindows()) return ClipboardReadResult.Failed();
        long sequenceBefore = SequenceNumber;
        lock (s_gate)
        {
            if (!TryOpenClipboard(out _)) return ClipboardReadResult.Failed(sequenceBefore);
            try
            {
                return ReadOpenClipboard(maxPaths);
            }
            catch (Exception ex)
            {
                AppPaths.Log("system-clipboard-read", ex);
                return ClipboardReadResult.Failed(sequenceBefore);
            }
            finally
            {
                CloseClipboard();
            }
        }
    }

    public bool TryWrite(IReadOnlyList<string> paths, bool cut, out long sequence, out string message)
    {
        sequence = 0;
        message = "";
        if (!OperatingSystem.IsWindows())
        {
            message = Awaf.Core.Loc.T("当前平台不支持系统剪贴板。");
            return false;
        }
        string[] normalized = DragOutData.SelectPaths(paths);
        if (normalized.Length == 0)
        {
            message = Awaf.Core.Loc.T("没有可写入系统剪贴板的本地文件路径。");
            return false;
        }
        byte[] dropBytes = SystemClipboardData.BuildDropFilesBytes(normalized);
        if (dropBytes.Length == 0)
        {
            message = Awaf.Core.Loc.T("生成 CF_HDROP 数据失败。");
            return false;
        }
        byte[] effectBytes = SystemClipboardData.BuildPreferredDropEffectBytes(cut);
        byte[] textBytes = SystemClipboardData.BuildTextBytes(normalized);

        lock (s_gate)
        {
            if (!TryOpenClipboard(out message)) return false;
            bool written = false;
            try
            {
                if (!EmptyClipboard())
                {
                    message = Awaf.Core.Loc.T($"清空系统剪贴板失败（Win32 错误 {Marshal.GetLastWin32Error()}）。");
                    return false;
                }
                if (!SetClipboardBytes(CF_HDROP, dropBytes))
                {
                    message = Awaf.Core.Loc.T($"写入 CF_HDROP 失败（Win32 错误 {Marshal.GetLastWin32Error()}）。");
                    EmptyClipboard();
                    return false;
                }
                uint effectFormat = s_preferredDropEffectFormat;
                if (effectFormat != 0 && !SetClipboardBytes(effectFormat, effectBytes))
                {
                    message = Awaf.Core.Loc.T($"写入 Preferred DropEffect 失败（Win32 错误 {Marshal.GetLastWin32Error()}）。");
                    EmptyClipboard();
                    return false;
                }
                if (textBytes.Length > 0 && !SetClipboardBytes(CF_UNICODETEXT, textBytes))
                {
                    message = Awaf.Core.Loc.T($"写入 CF_UNICODETEXT 失败（Win32 错误 {Marshal.GetLastWin32Error()}）。");
                    EmptyClipboard();
                    return false;
                }
                written = true;
                return true;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                AppPaths.Log("system-clipboard-write", ex);
                return false;
            }
            finally
            {
                CloseClipboard();
                if (written) sequence = SequenceNumber;
            }
        }
    }

    public bool TryClearIf(Func<ClipboardReadResult, bool> shouldClear, out long sequenceAfter, out string message)
    {
        sequenceAfter = 0;
        message = "";
        if (!OperatingSystem.IsWindows())
        {
            message = Awaf.Core.Loc.T("当前平台不支持系统剪贴板。");
            return false;
        }
        if (shouldClear is null) return false;
        lock (s_gate)
        {
            if (!TryOpenClipboard(out message))
            {
                sequenceAfter = SequenceNumber;
                return false;
            }
            bool cleared = false;
            try
            {
                ClipboardReadResult current = ReadOpenClipboard(SystemClipboardData.MaxPaths);
                if (!shouldClear(current))
                {
                    sequenceAfter = current.Sequence;
                    return false;
                }
                if (!EmptyClipboard())
                {
                    message = Awaf.Core.Loc.T($"清空系统剪贴板失败（Win32 错误 {Marshal.GetLastWin32Error()}）。");
                    sequenceAfter = current.Sequence;
                    return false;
                }
                cleared = true;
                return true;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                AppPaths.Log("system-clipboard-clear", ex);
                return false;
            }
            finally
            {
                CloseClipboard();
                if (cleared) sequenceAfter = SequenceNumber;
            }
        }
    }

    // ---- Clipboard format readers (clipboard must already be open) -------------------------------------

    static ClipboardReadResult ReadOpenClipboard(int maxPaths)
    {
        long sequence = 0;
        try { sequence = GetClipboardSequenceNumber(); } catch { }
        int cap = Math.Clamp(maxPaths, 0, SystemClipboardData.MaxPaths);
        bool hasContent = EnumClipboardFormats(0) != 0;
        if (!hasContent) return new ClipboardReadResult(true, [], false, false, sequence);

        string[] paths = [];
        IntPtr hDrop = GetClipboardData(CF_HDROP);
        if (hDrop != IntPtr.Zero)
        {
            string[] raw = ReadDropFiles(hDrop, cap);
            paths = SystemClipboardData.NormalizeClipboardListPaths(raw, cap);
        }
        if (paths.Length == 0)
        {
            IntPtr hText = GetClipboardData(CF_UNICODETEXT);
            if (hText != IntPtr.Zero)
            {
                IntPtr ptr = GlobalLock(hText);
                if (ptr != IntPtr.Zero)
                {
                    try
                    {
                        string text = Marshal.PtrToStringUni(ptr) ?? "";
                        paths = SystemClipboardData.ParseTextPaths(text, cap);
                    }
                    finally
                    {
                        GlobalUnlock(hText);
                    }
                }
            }
        }

        bool cut = false;
        if (paths.Length > 0)
        {
            uint preferredFormat = s_preferredDropEffectFormat;
            IntPtr hEffect = preferredFormat != 0 ? GetClipboardData(preferredFormat) : IntPtr.Zero;
            if (hEffect == IntPtr.Zero && s_legacyDropEffectFormat != 0 && s_legacyDropEffectFormat != preferredFormat)
                hEffect = GetClipboardData(s_legacyDropEffectFormat);
            if (hEffect != IntPtr.Zero)
            {
                IntPtr ptr = GlobalLock(hEffect);
                if (ptr != IntPtr.Zero)
                {
                    try
                    {
                        byte[] buffer = new byte[4];
                        Marshal.Copy(ptr, buffer, 0, 4);
                        if (SystemClipboardData.TryParsePreferredDropEffect(buffer, out bool parsedCut)) cut = parsedCut;
                    }
                    catch (Exception ex)
                    {
                        AppPaths.Log("system-clipboard-effect", ex);
                    }
                    finally
                    {
                        GlobalUnlock(hEffect);
                    }
                }
            }
        }
        return new ClipboardReadResult(true, paths, cut && paths.Length > 0, true, sequence);
    }

    /// <summary>Reads Unicode names from an HDROP without taking ownership (never DragFinish on clipboard data).</summary>
    static string[] ReadDropFiles(IntPtr hDrop, int maxPaths)
    {
        if (hDrop == IntPtr.Zero || maxPaths <= 0) return [];
        uint count = DragQueryFileW(hDrop, DragQueryCountSentinel, IntPtr.Zero, 0);
        if (count == 0) return [];
        int take = (int)Math.Min(count, (uint)maxPaths);
        var result = new List<string>(take);
        IntPtr buffer = IntPtr.Zero;
        int capacityChars = 0;
        try
        {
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
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
        }
        return result.ToArray();
    }

    static bool TryOpenClipboard(out string error)
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            if (OpenClipboard(IntPtr.Zero))
            {
                error = "";
                return true;
            }
            Thread.Sleep(attempt < 4 ? 5 : 15);
        }
        error = Awaf.Core.Loc.T($"无法打开系统剪贴板（Win32 错误 {Marshal.GetLastWin32Error()}）。");
        return false;
    }

    /// <summary>
    /// Allocates an HGLOBAL, copies the payload and hands it to SetClipboardData. Ownership transfers only when
    /// SetClipboardData succeeds; otherwise the HGLOBAL is freed here.
    /// </summary>
    static bool SetClipboardBytes(uint format, byte[] bytes)
    {
        if (bytes.Length == 0) return false;
        IntPtr hGlobal = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, (UIntPtr)(uint)bytes.Length);
        if (hGlobal == IntPtr.Zero) return false;
        IntPtr ptr = GlobalLock(hGlobal);
        if (ptr == IntPtr.Zero)
        {
            GlobalFree(hGlobal);
            return false;
        }
        try
        {
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
        }
        catch
        {
            GlobalUnlock(hGlobal);
            GlobalFree(hGlobal);
            return false;
        }
        GlobalUnlock(hGlobal);
        if (SetClipboardData(format, hGlobal) == IntPtr.Zero)
        {
            GlobalFree(hGlobal);
            return false;
        }
        return true;
    }

    // ---- Win32 interop -----------------------------------------------------------------------------------

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll")]
    static extern uint EnumClipboardFormats(uint format);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    static extern uint RegisterClipboardFormatW(string lpszFormat);

    [DllImport("user32.dll", ExactSpelling = true)]
    static extern uint GetClipboardSequenceNumber();

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint DragQueryFileW(IntPtr hDrop, uint iFile, IntPtr lpszFile, uint cch);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GlobalFree(IntPtr hMem);
}
