using System.Runtime.InteropServices;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;

namespace Awaf.App;

/// <summary>Request captured when an internal entry drag is released outside the Awaf window and handed to OLE drag-out.</summary>
public sealed record ExternalDragOutRequest(
    string[] Paths,
    bool Copy,
    uint PreferredEffect,
    IntPtr WindowHandle,
    Point ReleasePoint,
    bool Shortcut = false);

/// <summary>Test/verification seam replacing the modal native DoDragDrop call for both regular and staged shortcut drags.</summary>
internal delegate bool ExternalDragOutNativeRunner(string[] paths, uint preferredEffect, out uint resultEffect, out string? error);

/// <summary>
/// External Explorer drag-out: when an internal entry drag leaves the Awaf window while the left button is
/// still down, the internal drag session is ended and a native OLE drag exposing the selected real file-system
/// paths through CF_HDROP + Preferred DropEffect is started. Starting OLE before button release is required
/// for cross-process targets such as Explorer/desktop; starting after release only works for in-process targets
/// and stalls cross-process drop targets.
/// Alt (shortcut) drags stage real temporary .lnk files in a unique temp folder and drag those as normal copy
/// items, because Explorer/Desktop reject DROPEFFECT_LINK for raw external CF_HDROP sources. Drops copy the
/// staged shortcut into the destination while the original item stays untouched; the temp folder is cleaned
/// after a delay and stale folders are swept automatically. Virtual archive/recycle/library locations and
/// non-existent entries are skipped; headless/no-HWND hosts do nothing.
/// </summary>
public sealed partial class AwafStore
{
    /// <summary>Number of external drag-outs started (diagnostic + tests).</summary>
    public int ExternalDragOutCount { get; private set; }
    /// <summary>Request of the last successfully started external drag-out, or null.</summary>
    public ExternalDragOutRequest? LastExternalDragOutRequest { get; private set; }
    /// <summary>Drop effect returned by OLE (or the preferred effect for the test seam) of the last drag-out.</summary>
    public uint LastExternalDragOutResultEffect { get; private set; }

    /// <summary>Test seam: overrides the outside-window release check (headless tests have no pointer/OS window).</summary>
    internal Func<Point, bool>? ExternalDragOutOutsideCheck { get; set; }
    /// <summary>Test seam: supplies the window handle used by drag-out (zero disables it, as in headless hosts).</summary>
    internal Func<IntPtr>? ExternalDragOutWindowHandleProvider { get; set; }
    /// <summary>Test seam: intercepts the native drag-out request; return true to simulate a started OLE drag.</summary>
    internal Func<ExternalDragOutRequest, bool>? ExternalDragOutStarter { get; set; }
    /// <summary>Test seam: intercepts the actual paths/effect handed to OLE after any shortcut staging.</summary>
    internal ExternalDragOutNativeRunner? ExternalDragOutNativeOverride { get; set; }
    /// <summary>Delay before deleting staged temporary .lnk files (0 cleans synchronously in tests).</summary>
    internal int ExternalDragOutCleanupDelayMs { get; set; } = DragOutShortcutStaging.DefaultCleanupDelayMs;

    internal bool TryStartExternalDragOut(IReadOnlyList<FileEntry> entries, bool copy, Point releasePoint, bool shortcut = false)
    {
        try
        {
            if (_disposed || !OperatingSystem.IsWindows()) return false;
            if (!IsExternalDragReleaseOutside(releasePoint)) return false;
            IntPtr hwnd = ResolveExternalDragOutWindowHandle();
            if (hwnd == IntPtr.Zero) return false;
            string[] paths = DragOutData.SelectPaths(entries);
            if (paths.Length == 0) return false;
            uint preferred = DragOutData.PreferredEffectFor(copy, shortcut);
            var request = new ExternalDragOutRequest(paths, shortcut ? false : copy, preferred, hwnd, releasePoint, shortcut);
            var starter = ExternalDragOutStarter;
            if (starter is not null)
            {
                bool started;
                try
                {
                    started = starter(request);
                }
                catch (Exception ex)
                {
                    ReportExternalDragOutFailure(ex.Message, ex);
                    return false;
                }
                if (!started) return false;
                RecordExternalDragOut(request, preferred);
                return true;
            }
            if (shortcut)
            {
                // Explorer/Desktop reject DROPEFFECT_LINK for raw external CF_HDROP data. Drag real
                // temporary .lnk files instead (offered as normal copy/move): the shell copies the
                // shortcut into the destination while the source item stays untouched.
                if (!DragOutShortcutStaging.TryStage(paths, out StagedShortcutSet staged, out string? stageError))
                {
                    ReportExternalDragOutFailure(stageError ?? Awaf.Core.Loc.T("无法创建临时快捷方式"), null);
                    return false;
                }
                try
                {
                    if (!RunExternalDragOutNative(staged.Paths, DragOutData.DropEffectCopy, out uint stagedEffect, out string? stagedError))
                    {
                        ReportExternalDragOutFailure(stagedError ?? Awaf.Core.Loc.T("系统拖放初始化失败。"), null);
                        return false;
                    }
                    RecordExternalDragOut(request, stagedEffect);
                    return true;
                }
                finally
                {
                    DragOutShortcutStaging.ScheduleCleanup(staged, ExternalDragOutCleanupDelayMs);
                }
            }
            if (!RunExternalDragOutNative(paths, preferred, out uint resultEffect, out string? error))
            {
                ReportExternalDragOutFailure(error ?? Awaf.Core.Loc.T("系统拖放初始化失败。"), null);
                return false;
            }
            RecordExternalDragOut(request, resultEffect);
            return true;
        }
        catch (Exception ex)
        {
            ReportExternalDragOutFailure(ex.Message, ex);
            return false;
        }
    }

    /// <summary>
    /// Ends the active internal entry drag and hands real file paths to OLE as soon as the pointer leaves the
    /// Awaf window while the left button is held. Called from the pointer-move path (before release) so
    /// Explorer/desktop receive a valid OLE drag; returns true when an external drag was started.
    /// </summary>
    bool TryStartExternalDragOutFromMove(Point position)
    {
        var drag = _entryDrag;
        if (drag is null || _disposed) return false;
        if (!IsExternalDragReleaseOutside(position)) return false;
        var entries = drag.Entries;
        bool copy = drag.Copy;
        bool shortcut = drag.Shortcut;
        EndEntryDragSession(suppressClick: true);
        return TryStartExternalDragOut(entries, copy, position, shortcut);
    }

    void RecordExternalDragOut(ExternalDragOutRequest request, uint resultEffect)
    {
        LastExternalDragOutRequest = request;
        LastExternalDragOutResultEffect = resultEffect;
        ExternalDragOutCount++;
    }

    bool RunExternalDragOutNative(string[] paths, uint preferredEffect, out uint resultEffect, out string? error)
    {
        var native = ExternalDragOutNativeOverride;
        if (native is not null) return native(paths, preferredEffect, out resultEffect, out error);
        return DragOutNative.TryDoDragDrop(paths, preferredEffect, out resultEffect, out error);
    }

    void ReportExternalDragOutFailure(string? message, Exception? ex)
    {
        string detail = string.IsNullOrWhiteSpace(message) ? Awaf.Core.Loc.T("系统拖放初始化失败。") : message!.Trim();
        if (ex is not null) AppPaths.Log("drag-out", ex);
        else AppPaths.Log("drag-out", detail);
        try { Notify(Awaf.Core.Loc.T("无法拖出到资源管理器：") + detail, NoticeKind.Error); }
        catch (Exception notifyEx) { AppPaths.Log("drag-out-notify", notifyEx); }
    }

    bool IsExternalDragReleaseOutside(Point releasePoint)
    {
        var check = ExternalDragOutOutsideCheck;
        if (check is not null)
        {
            try { return check(releasePoint); }
            catch (Exception ex)
            {
                AppPaths.Log("drag-out-outside", ex);
                return false;
            }
        }
        var window = _window;
        if (window is null) return false;
        IntPtr hwnd = ResolveExternalDragOutWindowHandle();
        if (hwnd != IntPtr.Zero)
        {
            try
            {
                if (GetCursorPos(out NativePoint cursor))
                {
                    IntPtr under = WindowFromPoint(cursor);
                    if (under != IntPtr.Zero)
                    {
                        IntPtr rootUnder = GetAncestor(under, GA_ROOT);
                        IntPtr rootSelf = GetAncestor(hwnd, GA_ROOT);
                        if (rootUnder != IntPtr.Zero && rootSelf != IntPtr.Zero)
                            return rootUnder != rootSelf;
                    }
                }
            }
            catch (Exception ex)
            {
                AppPaths.Log("drag-out-outside", ex);
            }
        }
        try
        {
            var size = window.ClientSize;
            if (size.Width > 0.5 && size.Height > 0.5)
                return releasePoint.X < 0 || releasePoint.Y < 0 || releasePoint.X >= size.Width || releasePoint.Y >= size.Height;
        }
        catch (Exception ex)
        {
            AppPaths.Log("drag-out-outside-size", ex);
        }
        return false;
    }

    IntPtr ResolveExternalDragOutWindowHandle()
    {
        var provider = ExternalDragOutWindowHandleProvider;
        if (provider is not null)
        {
            try { return provider(); }
            catch (Exception ex)
            {
                AppPaths.Log("drag-out-hwnd", ex);
                return IntPtr.Zero;
            }
        }
        try
        {
            var handle = _window?.TryGetPlatformHandle();
            if (handle is { } platform && platform.IsValid && platform.Handle != IntPtr.Zero)
                return platform.Handle;
        }
        catch (Exception ex)
        {
            AppPaths.Log("drag-out-hwnd", ex);
        }
        return IntPtr.Zero;
    }

    const uint GA_ROOT = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool GetCursorPos(out NativePoint lpPoint);

    [DllImport("user32.dll")]
    static extern IntPtr WindowFromPoint(NativePoint point);

    [DllImport("user32.dll")]
    static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);
}
