using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    public ShellIntegrationService ShellIntegration => _shellIntegration;

    public State<ShellIntegrationStatus> ShellIntegrationStatus { get; } = new(
        new ShellIntegrationStatus(Available: false, ContextMenuRegistered: false, ContextMenuEntryPresent: false,
            DefaultFileManagerEnabled: false, DefaultOverridePresent: false, BackupPresent: false, ExecutablePath: ""));

    public State<int> ShellIntegrationVersion { get; } = new(0);

    public ShellIntegrationStatus RefreshShellIntegrationStatus()
    {
        var status = _shellIntegration.GetStatus();
        PublishShellIntegrationStatus(status);
        return status;
    }

    void PublishShellIntegrationStatus(ShellIntegrationStatus status)
    {
        ShellIntegrationStatus.Value = status;
        ShellIntegrationVersion.Value++;
    }

    bool RunShellIntegrationChange(Func<ShellIntegrationService, ShellIntegrationStatus> action, string successMessage, string failurePrefix)
    {
        if (_disposed) return false;
        try
        {
            var status = action(_shellIntegration);
            PublishShellIntegrationStatus(status);
            if (successMessage.Length > 0) Notify(successMessage, NoticeKind.Success);
            return true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("shell-integration", ex);
            RefreshShellIntegrationStatus();
            Notify(failurePrefix + "：" + ex.Message, NoticeKind.Warning);
            return false;
        }
    }

    public bool RegisterShellContextMenu() =>
        RunShellIntegrationChange(
            service => service.RegisterContextMenu(),
            Awaf.Core.Loc.T("已为当前用户注册 Awaf 右键菜单（文件夹、文件夹背景与文件）。"),
            Awaf.Core.Loc.T("注册右键菜单失败"));

    public bool UnregisterShellContextMenu() =>
        RunShellIntegrationChange(
            service => service.UnregisterContextMenu(),
            Awaf.Core.Loc.T("已移除 Awaf 右键菜单并恢复相关默认打开设置。"),
            Awaf.Core.Loc.T("移除右键菜单失败"));

    public bool EnableShellDefaultFileManager() =>
        RunShellIntegrationChange(
            service => service.EnableDefaultFileManager(),
            Awaf.Core.Loc.T("已启用实验性默认文件管理器（仅当前用户的文件夹与驱动器打开方式，可随时恢复）。"),
            Awaf.Core.Loc.T("启用默认文件管理器失败"));

    public bool RestoreShellDefaultFileManager() =>
        RunShellIntegrationChange(
            service => service.RestoreDefaultFileManager(),
            Awaf.Core.Loc.T("已恢复 Windows 默认文件夹打开方式并清理 Awaf 备份。"),
            Awaf.Core.Loc.T("恢复默认文件管理器失败"));
}
