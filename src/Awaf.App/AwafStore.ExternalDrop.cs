using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// External Explorer drop-in (v0.10): receives real file-system paths from the desktop window's WM_DROPFILES
/// sink and copies them into a real folder. External items are always copied (never moved or deleted), current
/// folder wins when it is a real directory, otherwise the last real folder (or an existing real tab) is used.
/// </summary>
public sealed partial class AwafStore
{
    string _lastRealFolder = "";
    WindowDropTarget? _windowDropTarget;

    /// <summary>Test seam for the destination writability probe (null uses a real temp-file probe).</summary>
    internal Func<string, bool>? ExternalDropWritableCheck { get; set; }

    /// <summary>True when the native WM_DROPFILES sink is attached to the desktop window.</summary>
    public bool IsExternalDropBridgeAttached => _windowDropTarget?.IsAttached == true;

    /// <summary>HWND currently observed by the native drop sink, or zero.</summary>
    public IntPtr ExternalDropWindowHandle => _windowDropTarget?.WindowHandle ?? IntPtr.Zero;

    /// <summary>
    /// Attaches <see cref="WindowDropTarget"/> once a native window handle is available (desktop lifetime only:
    /// headless/preview hosts have no attached window or no HWND and silently stay unattached). Safe to call repeatedly.
    /// </summary>
    public bool EnsureExternalDropBridge()
    {
        if (_disposed) return false;
        if (_windowDropTarget is { IsAttached: true }) return true;
        if (!OperatingSystem.IsWindows()) return false;
        IntPtr hwnd = IntPtr.Zero;
        try
        {
            var handle = _window?.TryGetPlatformHandle();
            if (handle is { } platform && platform.IsValid && platform.Handle != IntPtr.Zero) hwnd = platform.Handle;
        }
        catch (Exception ex)
        {
            AppPaths.Log("drop-bridge-handle", ex);
        }
        if (hwnd == IntPtr.Zero) return false;
        if (_windowDropTarget is not null)
        {
            // Stale bridge (window recreated or disposed handle): replace it.
            try { _windowDropTarget.Dispose(); } catch { }
            _windowDropTarget = null;
        }
        var bridge = new WindowDropTarget(hwnd, OnNativeDropFiles);
        if (!bridge.Attach())
        {
            bridge.Dispose();
            return false;
        }
        _windowDropTarget = bridge;
        return true;
    }

    void OnNativeDropFiles(IReadOnlyList<string> paths)
    {
        // WM_DROPFILES is delivered on the window's UI thread; PostToUi keeps this safe for any host.
        PostToUi(() =>
        {
            if (_disposed) return;
            _ = RunExternalDropSafeAsync(paths);
        });
    }

    async Task RunExternalDropSafeAsync(IReadOnlyList<string?> paths)
    {
        try
        {
            await HandleExternalDropPathsAsync(paths).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppPaths.Log("drop-bridge-import", ex);
        }
    }

    /// <summary>Unhooks the native drop sink (window close / app exit); safe when never attached or already disposed.</summary>
    public void DisposeExternalDropBridge()
    {
        var bridge = _windowDropTarget;
        _windowDropTarget = null;
        if (bridge is null) return;
        try { bridge.Dispose(); }
        catch (Exception ex) { AppPaths.Log("drop-bridge-dispose", ex); }
    }

    /// <summary>Resolves the real folder used by external drops (current real folder, else last real folder, else an existing real tab).</summary>
    public bool TryResolveExternalDropTarget(out string targetFolder) => TryResolveExternalDropTarget(out targetFolder, out _);

    /// <summary>Resolves the real destination folder for external drops; returns false with a user-facing reason when none exists.</summary>
    public bool TryResolveExternalDropTarget(out string targetFolder, out string error)
    {
        targetFolder = "";
        error = "";
        if (_disposed)
        {
            error = Awaf.Core.Loc.T("应用正在关闭。");
            return false;
        }
        string current = CurrentFolder;
        if (current.Length > 0 && !IsVirtualLocation(current) &&
            PathUtil.TryNormalize(current, null, out string normalizedCurrent, out _) && Directory.Exists(normalizedCurrent))
        {
            targetFolder = normalizedCurrent;
            return true;
        }
        if (_lastRealFolder.Length > 0 && !IsVirtualLocation(_lastRealFolder) && Directory.Exists(_lastRealFolder))
        {
            targetFolder = _lastRealFolder;
            return true;
        }
        int count = _tabs.Count;
        int active = ActiveTab.Peek();
        for (int offset = 1; offset <= count; offset++)
        {
            int idx = ((active - offset) % count + count) % count;
            if (idx == active) continue;
            var tab = _tabs[idx];
            if (IsVirtualLocation(tab.Location)) continue;
            if (PathUtil.TryNormalize(tab.Location, null, out string candidate, out _) && Directory.Exists(candidate))
            {
                targetFolder = candidate;
                return true;
            }
        }
        error = current.Length > 0
            ? Awaf.Core.Loc.T("目标文件夹不存在或不可用，无法导入拖入的项目。")
            : Awaf.Core.Loc.T("当前位置是虚拟视图，没有可用的真实文件夹作为导入目标；请先打开一个真实文件夹。");
        return false;
    }

    /// <summary>
    /// Headless test seam for the native drop callback: resolves a safe real target folder and copies the dropped
    /// paths into it. Returns true when at least one item was queued and copied successfully.
    /// </summary>
    public async Task<bool> HandleExternalDropPathsAsync(IReadOnlyList<string?>? paths)
    {
        if (_disposed) return false;
        if (!TryResolveExternalDropTarget(out string target, out string error))
        {
            Notify(error, NoticeKind.Info);
            return false;
        }
        return await ImportExternalDropAsync(paths ?? [], target).ConfigureAwait(true);
    }

    /// <summary>
    /// Copies external file-system files/folders (always copy, never move/delete) into <paramref name="targetFolder"/>.
    /// Conflicts get the " - Copy" suffix through the queued copy operation; Toast undo deletes the created copies
    /// and Redo recreates them. Rejects virtual/missing/unwritable targets and source folders that contain the target.
    /// Non-existent or non-file-system entries are skipped; an empty valid set is rejected with a notice.
    /// </summary>
    public async Task<bool> ImportExternalDropAsync(IReadOnlyList<string?>? paths, string targetFolder)
    {
        if (_disposed) return false;
        if (string.IsNullOrWhiteSpace(targetFolder) || IsVirtualLocation(targetFolder))
        {
            Notify(Awaf.Core.Loc.T("目标文件夹无效，无法导入拖入的项目。"), NoticeKind.Info);
            return false;
        }
        if (!PathUtil.TryNormalize(targetFolder, null, out string target, out _) || !Directory.Exists(target))
        {
            Notify(Awaf.Core.Loc.T("目标文件夹不存在，无法导入拖入的项目。"), NoticeKind.Warning);
            return false;
        }
        bool writable = ExternalDropWritableCheck is { } writableCheck ? writableCheck(target) : ProbeFolderWritable(target);
        if (!writable)
        {
            string name = Path.GetFileName(target);
            Notify(Awaf.Core.Loc.T($"目标文件夹不可写：{(name.Length > 0 ? name : target)}"), NoticeKind.Error);
            return false;
        }

        string[] parsed = ExternalDropPaths.Normalize(paths, ExternalDropPaths.MaxPaths);
        var entries = new List<FileEntry>(parsed.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in parsed)
        {
            if (IsVirtualLocation(path) || PathUtil.IsDriveRoot(path)) continue;
            if (!File.Exists(path) && !Directory.Exists(path)) continue;
            if (!seen.Add(path)) continue;
            try { entries.Add(DirectoryLister.FromPath(path)); }
            catch { }
        }
        if (entries.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("没有可复制的项目。"), NoticeKind.Info);
            return false;
        }
        var check = ValidateDropTarget(entries, target, copy: true);
        if (!check.Allowed)
        {
            Notify(check.Message, NoticeKindForBlock(check.Block));
            return false;
        }
        int targetTab = TabIndexForFolder(target);
        return await ExecuteEntryDropAsync(entries, check, copy: true, targetTab).ConfigureAwait(true);
    }

    int TabIndexForFolder(string folder)
    {
        int active = ActiveTab.Peek();
        if (active >= 0 && active < _tabs.Count && !IsVirtualLocation(_tabs[active].Location) &&
            SameNormalizedPath(_tabs[active].Location, folder))
            return active;
        for (int i = 0; i < _tabs.Count; i++)
        {
            if (i == active) continue;
            if (!IsVirtualLocation(_tabs[i].Location) && SameNormalizedPath(_tabs[i].Location, folder)) return i;
        }
        return -1;
    }

    static bool ProbeFolderWritable(string folder)
    {
        try
        {
            string probe = Path.Combine(folder, ".awaf-drop-probe-" + Guid.NewGuid().ToString("N"));
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
