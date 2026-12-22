using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class SettingsOverlay
{
    static Node BuildShellIconRow(AwafStore store)
    {
        _ = store.UseShellIcons.Value;
        return ToggleRow(
            "setting-shell-icons",
            "使用 Windows Shell 原生图标",
            "在文件列表、侧边栏和主页使用系统文件类型图标；缓存上限 512 项 / 8 MB，不可用或非 Windows 环境自动回退到内置图标。",
            store.UseShellIcons.Value,
            () => store.ToggleShellIcons());
    }

    static Node BuildShellIntegrationSection(AwafStore store)
    {
        _ = store.ShellIntegrationVersion.Value;
        var status = store.ShellIntegrationStatus.Value;

        string menuStatus = !status.Available
            ? "状态：当前系统不支持 Windows 注册表集成。"
            : status.ContextMenuRegistered
                ? "状态：已注册，指向当前 Awaf 程序。"
                : status.ContextMenuEntryPresent
                    ? "状态：检测到旧条目或路径不匹配，重新注册即可覆盖。"
                    : "状态：未注册。";
        var menuActions = new Div { Class = (ClassValue)"settings-update-actions" };
        menuActions.Children.Add(Ui.Button("settings-shell-register-menu", "注册右键菜单", _ => store.RegisterShellContextMenu(), "btn sm", disabled: !status.Available));
        menuActions.Children.Add(Ui.Button("settings-shell-unregister-menu", "取消注册", _ => store.UnregisterShellContextMenu(), "btn sm", disabled: !status.Available || (!status.ContextMenuEntryPresent && !status.DefaultOverridePresent)));
        menuActions.Children.Add(Ui.IconTextButton("settings-shell-refresh", UiIcons.Refresh, "刷新状态", _ => store.RefreshShellIntegrationStatus(), "btn sm", iconSize: "13px"));

        string defaultStatus = !status.Available
            ? "状态：当前系统不支持。"
            : status.DefaultFileManagerEnabled
                ? "状态：已启用（实验性，仅当前用户）。"
                : status.DefaultOverridePresent
                    ? "状态：检测到残留覆盖或备份，建议点击恢复。"
                    : "状态：未启用。";
        var defaultActions = new Div { Class = (ClassValue)"settings-update-actions" };
        defaultActions.Children.Add(Ui.Button("settings-shell-enable-default", "设为默认文件管理器（实验性）", _ => store.EnableShellDefaultFileManager(), "btn sm", disabled: !status.Available));
        defaultActions.Children.Add(Ui.Button("settings-shell-restore-default", "恢复 Windows 默认", _ => store.RestoreShellDefaultFileManager(), "btn sm", disabled: !status.Available || !status.DefaultOverridePresent));

        return Section("Windows 集成", "Windows Integration",
            Row("回收站",
                "侧边栏“回收站”直接读取 Windows $Recycle.Bin 的 $I/$R 记录，可还原到原位置、永久删除或清空回收站；无需管理员权限，无法访问的用户目录会被跳过。",
                Ui.Button("settings-open-recycle", "打开回收站", __ => { store.CloseSettings(); store.CloseDialog(); _ = store.NavigateAsync(Locations.Recycle); }, "btn sm")),
            ShellIntegrationRow("右键菜单集成",
                "在文件夹、文件夹背景和文件的右键菜单中添加“在 Awaf 中打开”/“用 Awaf 打开”。仅写入当前用户 HKCU，无需管理员权限，不修改系统级注册表，可随时取消注册。",
                menuStatus, "settings-shell-menu-status", menuActions),
            ShellIntegrationRow("默认文件管理器（实验性）",
                $"将当前用户的文件夹与驱动器默认打开命令指向 {status.ExecutablePath}；不改动 explorer.exe、不写入文件类型关联或 HKLM。启用前会备份原有默认值，点击“恢复 Windows 默认”即可完整还原。",
                defaultStatus, "settings-shell-default-status", defaultActions));
    }

    static Node ShellIntegrationRow(string title, string desc, string status, string statusId, Node actions)
    {
        return new Div
        {
            Class = (ClassValue)"set-row vertical",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"set-text",
                    Children =
                    [
                        new Text(title) { Class = (ClassValue)"set-title" },
                        new Text(desc) { Class = (ClassValue)"set-desc" },
                        new Text(status) { Id = statusId, Class = (ClassValue)"set-desc" },
                    ],
                },
                actions,
            ],
        };
    }
}
