using AwAUI.UI;

namespace Awaf.App;

public sealed partial class SettingsOverlay
{
    static Node BuildWindowSection(AwafStore store)
    {
        _ = store.EnableTrayIcon.Value;
        _ = store.MinimizeToTray.Value;
        _ = store.CloseToTray.Value;
        _ = store.RecentVersion.Value;
        int locationCount = store.RecentLocations.Count;
        int fileCount = store.RecentFiles.Count;
        int recentCount = locationCount + fileCount;
        string recentDesc = recentCount == 0
            ? Awaf.Core.Loc.T("暂无最近位置或最近文件；打开文件夹或文件后会记录在这里，仅保存在本机。")
            : Awaf.Core.Loc.T($"当前记录了 {locationCount} 个最近位置和 {fileCount} 个最近文件；清除后主页与侧栏会立即刷新。");
        return Section(Awaf.Core.Loc.T("窗口与托盘"), "Window & Tray",
            ToggleRow("set-tray-icon", Awaf.Core.Loc.T("启用系统托盘图标"),
                Awaf.Core.Loc.T("在通知区域显示 Awaf 图标；左键单击显示或隐藏主窗口，双击恢复，右键打开卡片菜单（快速搜索、任务中心、操作历史、释放内存、检查更新、设置、退出）。"),
                store.EnableTrayIcon.Value, store.ToggleEnableTrayIcon),
            ToggleRow("set-minimize-to-tray", Awaf.Core.Loc.T("最小化到系统托盘"),
                Awaf.Core.Loc.T("开启后点击最小化会隐藏窗口到托盘而不是停留在任务栏；托盘菜单“退出 Awaf”会真正关闭 Awaf。"),
                store.MinimizeToTray.Value, store.ToggleMinimizeToTray),
            ToggleRow("set-close-to-tray", Awaf.Core.Loc.T("关闭主窗口时隐藏到托盘"),
                Awaf.Core.Loc.T("开启后点击关闭按钮（或 Alt+F4）会隐藏到托盘并继续在后台运行；托盘菜单“退出 Awaf”才会真正退出。关闭或禁用托盘图标时关闭按钮仍直接退出。"),
                store.CloseToTray.Value, store.ToggleCloseToTray),
            Row(Awaf.Core.Loc.T("最近记录"), recentDesc,
                Ui.Button("clear-recent-btn", Awaf.Core.Loc.T("清除最近位置与最近文件"), _ => store.ClearRecentPlacesAndFiles(), "btn sm", disabled: recentCount == 0)));
    }
}
