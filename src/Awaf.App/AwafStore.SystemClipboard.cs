using Awaf.Core;
using AwAUI.Platform;

namespace Awaf.App;

/// <summary>
/// System clipboard integration (v0.16): mirrors Awaf copy/cut payloads to the real Windows clipboard
/// (CF_HDROP + Preferred DropEffect + CF_UNICODETEXT), resolves external file clips on paste, conditionally
/// clears the clipboard after cut/move paste or ClearClipboard, and listens for external clipboard changes
/// (WM_CLIPBOARDUPDATE) to keep the internal clipboard state, paste buttons and cut ghost visuals in sync.
/// </summary>
public sealed partial class AwafStore
{
    readonly SystemClipboard _systemClipboard;
    long _clipboardKnownSequence;
    SystemClipboardMonitor? _clipboardMonitor;

    public ISystemClipboardBackend ClipboardBackend => _systemClipboard.Backend;
    public SystemClipboard SystemClipboard => _systemClipboard;
    public bool IsClipboardMonitorAttached => _clipboardMonitor?.IsAttached == true;

    /// <summary>
    /// Attaches the WM_CLIPBOARDUPDATE listener to the desktop window handle. Desktop lifetime only:
    /// headless/preview hosts have no native HWND and silently stay unattached. Safe to call repeatedly.
    /// </summary>
    public bool EnsureClipboardMonitor()
    {
        if (_disposed) return false;
        if (_clipboardMonitor is { IsAttached: true }) return true;
        if (!OperatingSystem.IsWindows()) return false;
        IntPtr hwnd = IntPtr.Zero;
        try
        {
            var handle = _window?.TryGetPlatformHandle();
            if (handle is { } platform && platform.IsValid && platform.Handle != IntPtr.Zero) hwnd = platform.Handle;
        }
        catch (Exception ex)
        {
            AppPaths.Log("clipboard-monitor-handle", ex);
        }
        if (hwnd == IntPtr.Zero) return false;
        if (_clipboardMonitor is not null)
        {
            try { _clipboardMonitor.Dispose(); } catch { }
            _clipboardMonitor = null;
        }
        var monitor = new SystemClipboardMonitor(hwnd, OnSystemClipboardUpdate);
        if (!monitor.Attach())
        {
            monitor.Dispose();
            return false;
        }
        _clipboardMonitor = monitor;
        return true;
    }

    /// <summary>Unhooks the WM_CLIPBOARDUPDATE listener (window close / app exit); safe when never attached.</summary>
    public void DisposeClipboardMonitor()
    {
        var monitor = _clipboardMonitor;
        _clipboardMonitor = null;
        if (monitor is null) return;
        try { monitor.Dispose(); }
        catch (Exception ex) { AppPaths.Log("clipboard-monitor-dispose", ex); }
    }

    void OnSystemClipboardUpdate()
    {
        PostToUi(() =>
        {
            if (_disposed) return;
            SyncClipboardFromSystem();
        });
    }

    /// <summary>
    /// Re-reads the system clipboard and mirrors its file paths / cut state into the internal clipboard
    /// (non-file or empty clipboard clears the internal file clipboard). Bumps ClipboardVersion on change.
    /// </summary>
    public void SyncClipboardFromSystem()
    {
        if (_disposed) return;
        ClipboardReadResult reading = _systemClipboard.Read();
        if (!reading.Success) return;
        ApplySystemClipboardReading(reading);
    }

    void ApplySystemClipboardReading(ClipboardReadResult reading)
    {
        if (!reading.Success) return;
        ClipboardState? next = reading.HasFiles ? new ClipboardState(reading.Paths, reading.Cut) : null;
        _clipboardKnownSequence = reading.Sequence;
        if (SystemClipboard.SameState(_clipboard, next)) return;
        _clipboard = next;
        ClipboardVersion.Value++;
    }

    bool TrySyncToSystemClipboard(ClipboardState state, out string error)
    {
        if (_systemClipboard.TryWrite(state.Paths, state.Cut, out long sequence, out error))
        {
            _clipboardKnownSequence = sequence;
            return true;
        }
        return false;
    }

    void CopyPathsToClipboard(string[] paths, bool cut)
    {
        var state = new ClipboardState(paths, cut);
        _clipboard = state;
        ClipboardVersion.Value++;
        if (TrySyncToSystemClipboard(state, out string error))
        {
            Notify(cut
                ? Awaf.Core.Loc.T($"已剪切 {paths.Length} 项到系统剪贴板，按 Ctrl+V 粘贴到目标文件夹")
                : Awaf.Core.Loc.T($"已复制 {paths.Length} 项到系统剪贴板，按 Ctrl+V 粘贴到目标文件夹"), NoticeKind.Info);
        }
        else
        {
            Notify((cut ? Awaf.Core.Loc.T($"已剪切 {paths.Length} 项到内部剪贴板") : Awaf.Core.Loc.T($"已复制 {paths.Length} 项到内部剪贴板"))
                + Awaf.Core.Loc.T($"（写入系统剪贴板失败：{error}），仍可在 Awaf 内粘贴"), NoticeKind.Warning);
        }
    }

    ClipboardState? ResolveClipboardForPaste(out long sequence)
    {
        ClipboardReadResult reading = _systemClipboard.Read();
        if (!reading.Success)
        {
            // System clipboard unavailable (locked/unsupported): fall back to the internal clipboard.
            sequence = _clipboardKnownSequence;
            return _clipboard;
        }
        if (reading.HasFiles)
        {
            var state = new ClipboardState(reading.Paths, reading.Cut);
            sequence = reading.Sequence;
            _clipboardKnownSequence = reading.Sequence;
            if (!SystemClipboard.SameState(_clipboard, state))
            {
                _clipboard = state;
                ClipboardVersion.Value++;
            }
            return state;
        }
        if (reading.HasContent)
        {
            // The system clipboard holds non-file content (text/image/etc.): never paste stale internal paths.
            sequence = reading.Sequence;
            if (_clipboard is not null || _clipboardKnownSequence != reading.Sequence)
            {
                _clipboard = null;
                _clipboardKnownSequence = reading.Sequence;
                ClipboardVersion.Value++;
            }
            return null;
        }
        // Truly empty system clipboard: use the internal clipboard (e.g. system write failed earlier).
        sequence = reading.Sequence;
        return _clipboard;
    }

    void ClearClipboardInternal()
    {
        ClipboardState? clip = _clipboard;
        if (clip is null) return;
        long expectedSequence = _clipboardKnownSequence;
        _clipboard = null;
        ClipboardVersion.Value++;
        if (_systemClipboard.TryClearIfMatches(expectedSequence, clip.Paths, clip.Cut, out long sequenceAfter, out string error))
            _clipboardKnownSequence = sequenceAfter;
        else if (error.Length > 0)
            AppPaths.Log("clipboard-clear", error);
    }

    void ClearInternalClipboardIfMatches(ClipboardState clip)
    {
        if (_clipboard is null) return;
        if (!SystemClipboard.SameState(_clipboard, clip)) return;
        _clipboard = null;
        ClipboardVersion.Value++;
    }

    /// <summary>
    /// After a successful cut/move paste: clear the system clipboard ONLY when it still represents the same
    /// cut snapshot (sequence match or content match), and clear the internal clipboard only when it still
    /// matches too, so a newer external copy is never wiped.
    /// </summary>
    void CompleteCutPasteClipboardClear(ClipboardState clip, long clipSequence)
    {
        bool clearedSystem = _systemClipboard.TryClearIfMatches(clipSequence, clip.Paths, clip.Cut, out long sequenceAfter, out string error);
        if (clearedSystem)
        {
            _clipboardKnownSequence = sequenceAfter;
            ClearInternalClipboardIfMatches(clip);
            return;
        }
        if (error.Length > 0) AppPaths.Log("clipboard-cut-clear", error);
        ClearInternalClipboardIfMatches(clip);
        // If the clipboard no longer represents our cut snapshot, reflect whatever the user has now.
        ClipboardReadResult current = _systemClipboard.Read();
        if (current.Success && (current.HasFiles || current.HasContent) &&
            !SystemClipboard.Matches(current, clipSequence, clip.Paths, clip.Cut))
        {
            ApplySystemClipboardReading(current);
        }
    }
}
