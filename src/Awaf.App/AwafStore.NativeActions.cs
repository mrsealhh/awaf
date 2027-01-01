using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Explorer-style native menu actions: right-clicking sidebar/home places and drives, "Open with", "Send to",
/// quoted copy-as-path and folder properties.
/// </summary>
public sealed partial class AwafStore
{
    public void OpenPlaceContextMenu(string path, double x, double y)
    {
        if (_disposed || string.IsNullOrWhiteSpace(path)) return;
        CloseContextMenu();
        if (TabMenu.Peek() is not null) TabMenu.Value = null;
        CommandOpen.Value = false;
        ContextMenu.Value = new ContextMenuState(x, y, null, [], false, path, ContextMenuScope.Place);
        ShowContextMenuPopup();
    }

    /// <summary>Test seam overriding the native "Open with" launcher; return an error message or null on success.</summary>
    internal Func<string, IntPtr, string?>? OpenWithDialogHandler { get; set; }

    /// <summary>Shows the Windows "Open with" picker for a real file.</summary>
    public void OpenWithDialog(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            Notify(Awaf.Core.Loc.T("找不到要打开的文件。"), NoticeKind.Warning);
            return;
        }
        IntPtr owner = IntPtr.Zero;
        try
        {
            var handle = _window?.TryGetPlatformHandle();
            if (handle is { } platform && platform.IsValid && platform.Handle != IntPtr.Zero) owner = platform.Handle;
        }
        catch (Exception ex)
        {
            AppPaths.Log("open-with-handle", ex);
        }
        if (OpenWithDialogHandler is { } handler)
        {
            string? failure;
            try { failure = handler(path, owner); }
            catch (Exception ex) { failure = ex.Message; }
            if (!string.IsNullOrEmpty(failure))
            {
                AppPaths.Log("open-with", failure);
                Notify(Awaf.Core.Loc.T("无法打开“打开方式”对话框，请稍后重试。"), NoticeKind.Error);
            }
            return;
        }
        NativeOpenWith.ShowAsync(path, owner, message =>
            PostToUi(() =>
            {
                if (!_disposed) Notify(message, NoticeKind.Error);
            }));
    }

    public void CopyQuotedPathToClipboard(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        _ = CopyTextAsync("\"" + path + "\"", Awaf.Core.Loc.T("路径已复制到剪贴板（带引号）"));
    }

    public void CopySelectedPathsToClipboard(bool quoted = false)
    {
        var selected = SelectedEntries();
        if (selected.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("请先选择要复制路径的项目。"), NoticeKind.Info);
            return;
        }
        string text = string.Join(Environment.NewLine, selected.Select(e => quoted ? "\"" + e.Path + "\"" : e.Path));
        _ = CopyTextAsync(text, selected.Count == 1 ? Awaf.Core.Loc.T("路径已复制到剪贴板") : Awaf.Core.Loc.T($"已复制 {selected.Count} 个项目的路径"));
    }

    public void ShowPathProperties(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !PathUtil.Exists(path))
        {
            Notify(Awaf.Core.Loc.T("项目不存在或已被移动。"), NoticeKind.Warning);
            return;
        }
        try
        {
            ShowProperties(DirectoryLister.FromPath(path));
        }
        catch (Exception ex)
        {
            Notify(Awaf.Core.Loc.T("无法读取属性：") + ex.Message, NoticeKind.Error);
        }
    }

    public void ShowCurrentFolderProperties()
    {
        string folder = CurrentFolder;
        if (IsHome || IsLibraryView || IsArchiveView || IsRecycleView || string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            Notify(Awaf.Core.Loc.T("当前视图是虚拟位置，没有可显示的真实文件夹属性。"), NoticeKind.Info);
            return;
        }
        ShowPathProperties(folder);
    }

    public Task SendSelectedToDesktopAsync() =>
        SendSelectedToFolderAsync(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));

    public Task SendSelectedToDocumentsAsync() =>
        SendSelectedToFolderAsync(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));

    public Task SendSelectedToDownloadsAsync() =>
        SendSelectedToFolderAsync(ShellPlaces.DownloadsPath);

    public async Task<bool> SendSelectedToFolderAsync(string folder)
    {
        if (IsArchiveView)
        {
            Notify(Awaf.Core.Loc.T("归档视图只读，无法发送项目；请退出归档后再操作。"), NoticeKind.Info);
            return false;
        }
        if (IsRecycleView)
        {
            Notify(Awaf.Core.Loc.T("回收站视图无法发送项目；请先还原到原位置。"), NoticeKind.Info);
            return false;
        }
        var targets = SelectedEntries();
        if (targets.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("请先选择要发送的项目。"), NoticeKind.Info);
            return false;
        }
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            Notify(Awaf.Core.Loc.T("目标文件夹不存在，无法发送。"), NoticeKind.Warning);
            return false;
        }
        return await DropEntriesOnFolderAsync(targets, folder, copy: true).ConfigureAwait(true);
    }
}
