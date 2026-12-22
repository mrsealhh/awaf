using AwAUI.UI;

namespace Awaf.App;

public sealed partial class SettingsOverlay
{
    static Node BuildWindowSection(AwafStore store)
    {
        _ = store.EnableTrayIcon.Value;
        _ = store.MinimizeToTray.Value;
        _ = store.RecentVersion.Value;
        int locationCount = store.RecentLocations.Count;
        int fileCount = store.RecentFiles.Count;
        int recentCount = locationCount + fileCount;
        string recentDesc = recentCount == 0
            ? "暂无最近位置或最近文件；打开文件夹或文件后会记录在这里，仅保存在本机。"
            : $"当前记录了 {locationCount} 个最近位置和 {fileCount} 个最近文件；清除后主页与侧栏会立即刷新。";
        return Section("窗口与托盘", "Window & Tray",
            ToggleRow("set-tray-icon", "启用系统托盘图标",
                "在通知区域显示 Awaf 图标；左键单击恢复并激活窗口，右键打开快捷菜单（快捷搜索、任务中心、操作历史、检查更新、退出）。",
                store.EnableTrayIcon.Value, store.ToggleEnableTrayIcon),
            ToggleRow("set-minimize-to-tray", "最小化到系统托盘",
                "开启后点击最小化会隐藏窗口到托盘而不是停留在任务栏；关闭按钮行为保持不变，托盘菜单“退出”会真正关闭 Awaf。",
                store.MinimizeToTray.Value, store.ToggleMinimizeToTray),
            Row("最近记录", recentDesc,
                Ui.Button("clear-recent-btn", "清除最近位置与最近文件", _ => store.ClearRecentPlacesAndFiles(), "btn sm", disabled: recentCount == 0)));
    }
}
