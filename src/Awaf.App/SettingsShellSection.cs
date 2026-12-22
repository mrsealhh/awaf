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
        return Section("Windows 集成", "Windows Integration",
            Row("回收站",
                "侧边栏“回收站”直接读取 Windows $Recycle.Bin 的 $I/$R 记录，可还原到原位置、永久删除或清空回收站；无需管理员权限，无法访问的用户目录会被跳过。",
                Ui.Button("settings-open-recycle", "打开回收站", __ => { store.CloseSettings(); store.CloseDialog(); _ = store.NavigateAsync(Locations.Recycle); }, "btn sm")));
    }
}
