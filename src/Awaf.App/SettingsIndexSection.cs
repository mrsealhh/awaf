using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class SettingsOverlay
{
    static Node BuildIndexDiagnosticsSection(AwafStore store)
    {
        store.EnsureIndexDiagnosticsLoaded();
        _ = store.IndexDiagnosticsVersion.Value;
        _ = store.IndexDiagnosticsRefreshing.Value;
        IndexDiagnosticsSnapshot snapshot = store.CurrentIndexDiagnostics;
        bool refreshing = store.IndexDiagnosticsRefreshing.Value;

        var section = new Div
        {
            Id = "settings-index-section",
            Class = (ClassValue)"set-section index-diag-section",
        };
        section.Attributes["aria-label"] = Awaf.Core.Loc.T("索引与搜索诊断");

        var refresh = Ui.IconTextButton(
            "settings-index-refresh-diagnostics",
            UiIcons.Refresh,
            refreshing ? Awaf.Core.Loc.T("刷新中…") : Awaf.Core.Loc.T("刷新诊断"),
            _ => store.RefreshIndexDiagnostics(),
            "btn sm index-diag-refresh",
            disabled: refreshing,
            tooltip: Awaf.Core.Loc.T("重新读取索引工作进程状态与各根目录诊断（不会重建索引）"),
            iconSize: "13px");
        var head = new Div
        {
            Class = (ClassValue)"set-section-head index-diag-head",
            Children =
            [
                new Text(Awaf.Core.Loc.T("索引与搜索诊断")) { Class = (ClassValue)"set-section-title" },
                new Text("INDEX DIAGNOSTICS") { Class = (ClassValue)"set-section-tag" },
                new Div { Class = (ClassValue)"flex-spacer" },
                refresh,
            ],
        };
        section.Children.Add(head);
        section.Children.Add(new Text(Awaf.Core.Loc.T("快速搜索的文件名索引由独立工作进程持有；NTFS USN/MFT 快速索引需要管理员权限，未提权、非 NTFS 或工作进程不可用时会自动回退到目录扫描（较慢但结果一致）。"))
        {
            Class = (ClassValue)"set-desc index-diag-desc",
        });
        section.Children.Add(ToggleRow(
            "set-use-index-service",
            Awaf.Core.Loc.T("优先使用后台索引服务（AwafIndexService）"),
            Awaf.Core.Loc.T("安装并启动 AwafIndexService 后，索引与 USN 监控由高权限后台服务常驻持有，主程序通过命名管道 \\\\.\\pipe\\awaf-index-v1 查询，跨重启保留内存索引并解决普通用户 USN 权限问题；服务未安装/未启动时自动回退内置 worker。"),
            store.UseIndexService.Value,
            store.ToggleUseIndexService));
        bool everythingResolved = store.UseEverythingEngine.Value &&
            EverythingSearchProvider.TryResolveDll(store.EverythingDllPath.Value, out _);
        section.Children.Add(ToggleRow(
            "set-use-everything",
            Awaf.Core.Loc.T("优先使用 Everything 引擎（需要本机安装 Everything + Everything64.dll）"),
            everythingResolved
                ? Awaf.Core.Loc.T("已检测到 Everything64.dll：全局文件名搜索将交给 Everything 服务，Awaf 进程不加载索引；高级筛选自动回退内置索引。")
                : Awaf.Core.Loc.T("开启后全局文件名搜索优先调用 Everything SDK；需安装 Everything 并放置 Everything64.dll（应用目录、Program Files\\Everything 或环境变量 AWAF_EVERYTHING_DLL）。未检测到时自动使用内置紧凑索引。"),
            store.UseEverythingEngine.Value,
            store.ToggleUseEverythingEngine));
        section.Children.Add(ToggleRow(
            "set-keep-index-resident",
            Awaf.Core.Loc.T("保持搜索索引常驻（极速搜索）"),
            Awaf.Core.Loc.T("开启后索引工作进程在首次搜索预热后常驻内存，之后全局搜索与文件搜索直接命中内存索引，通常约 30–100 ms 返回，不再每次重建索引；代价是额外占用约 1.5–2 GB 内存（4 个固定磁盘全部常驻时，磁盘文件越多越高）。关闭后在关闭 Quick Search、常规内存回收或空闲 10 秒后释放工作进程，下次搜索需重新加载索引；显式“释放内存”始终会结束工作进程。"),
            store.KeepIndexResident.Value,
            store.ToggleKeepIndexResident));

        string transportText = IndexDiagnosticsFormatter.FormatTransport(snapshot);
        var meta = new List<string>();
        if (snapshot.Status is { } status)
        {
            meta.Add(status.UsnEnabled ? Awaf.Core.Loc.T("USN：已启用") : Awaf.Core.Loc.T("USN：已禁用"));
            meta.Add(Awaf.Core.Loc.T("缓存根：") + snapshot.Roots.Count(r => r.Loaded).ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (status.CachedBytes > 0) meta.Add(Awaf.Core.Loc.T("索引估算：") + IndexDiagnosticsFormatter.FormatBytes(status.CachedBytes));
            if (status.WorkingSetBytes > 0) meta.Add(Awaf.Core.Loc.T("工作集：") + IndexDiagnosticsFormatter.FormatBytes(status.WorkingSetBytes));
            if (status.MaxCachedBytes > 0) meta.Add(Awaf.Core.Loc.T("缓存预算：") + IndexDiagnosticsFormatter.FormatBytes(status.MaxCachedBytes));
            if (!string.IsNullOrWhiteSpace(status.IndexDirectory)) meta.Add(Awaf.Core.Loc.T("目录：") + status.IndexDirectory);
        }
        else
        {
            meta.Add(Awaf.Core.Loc.T("尚未启用独立工作进程；诊断随搜索更新"));
            meta.Add(Awaf.Core.Loc.T("目录：") + store.SearchIndexDirectory);
        }
        meta.Add(snapshot.RefreshedAtUtc is { } refreshed
            ? Awaf.Core.Loc.T("上次刷新：") + refreshed.ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
            : Awaf.Core.Loc.T("尚未刷新"));
        if (!string.IsNullOrWhiteSpace(snapshot.Error)) meta.Add(Awaf.Core.Loc.T("刷新失败：") + snapshot.Error!.Trim());

        var workerCard = new Div
        {
            Id = "settings-index-worker-status",
            Class = (ClassValue)"index-diag-card index-diag-worker",
        };
        workerCard.Attributes["role"] = "group";
        workerCard.Attributes["aria-label"] = Awaf.Core.Loc.T("索引工作进程状态");
        workerCard.Attributes["title"] = transportText + " · " + string.Join(" · ", meta);
        workerCard.Children.Add(new Div
        {
            Class = (ClassValue)"index-diag-worker-head",
            Children =
            [
                new Text(Awaf.Core.Loc.T("工作进程状态")) { Class = (ClassValue)"index-diag-worker-title" },
                new Text(transportText) { Id = "settings-index-worker-mode", Class = (ClassValue)"index-diag-worker-mode" },
            ],
        });
        workerCard.Children.Add(new Text(string.Join(" · ", meta))
        {
            Id = "settings-index-worker-meta",
            Class = (ClassValue)"index-diag-worker-meta",
        });
        if (!string.IsNullOrWhiteSpace(snapshot.Error))
        {
            var errorText = new Text(Awaf.Core.Loc.T("刷新诊断失败：") + snapshot.Error!.Trim())
            {
                Id = "settings-index-error",
                Class = (ClassValue)"index-diag-error",
            };
            errorText.Attributes["role"] = "alert";
            workerCard.Children.Add(errorText);
        }
        section.Children.Add(workerCard);

        var roots = snapshot.Roots;
        if (roots.Count == 0)
        {
            section.Children.Add(new Div
            {
                Id = "settings-index-root-empty",
                Class = (ClassValue)"index-diag-empty",
                Children =
                [
                    new Text(Awaf.Core.Loc.T("尚无已加载的索引根。执行一次快速搜索后，这里会显示各磁盘的引擎（USN/扫描回退）、条目与目录覆盖、截断和错误；也可点击“刷新诊断”读取工作进程当前缓存的根状态。")),
                ],
            });
        }
        else
        {
            var list = new Div
            {
                Id = "settings-index-roots",
                Class = (ClassValue)"index-diag-roots",
            };
            list.Attributes["role"] = "list";
            list.Attributes["aria-label"] = Awaf.Core.Loc.T("已缓存索引根诊断");
            for (int i = 0; i < roots.Count; i++)
            {
                IndexRootState root = roots[i];
                string summary = IndexDiagnosticsFormatter.FormatRootSummary(root);
                string detail = IndexDiagnosticsFormatter.FormatRootDetail(root);
                bool usn = string.Equals(root.EngineMode, "usn", StringComparison.OrdinalIgnoreCase);
                string index = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var row = new Div
                {
                    Id = "settings-index-root-" + index,
                    Class = (ClassValue)"index-diag-root",
                    Children =
                    [
                        new Div
                        {
                            Class = (ClassValue)"index-diag-root-head",
                            Children =
                            [
                                new Text(root.Root) { Id = "settings-index-root-path-" + index, Class = (ClassValue)"index-diag-root-path" },
                                new Text(usn ? "USN" : Awaf.Core.Loc.T("扫描"))
                                {
                                    Id = "settings-index-root-engine-" + index,
                                    Class = (ClassValue)("index-diag-badge" + (usn ? " is-usn" : " is-scan")),
                                },
                            ],
                        },
                        new Text(summary) { Id = "settings-index-root-summary-" + index, Class = (ClassValue)"index-diag-root-summary" },
                        new Text(detail) { Id = "settings-index-root-detail-" + index, Class = (ClassValue)"set-desc index-diag-root-detail" },
                    ],
                };
                row.Attributes["role"] = "listitem";
                row.Attributes["aria-label"] = root.Root + "：" + summary;
                row.Attributes["title"] = root.Root + "：" + summary + "\n" + detail;
                list.Children.Add(row);
            }
            section.Children.Add(list);
        }

        section.Children.Add(new Text(Awaf.Core.Loc.T("提示：USN 需要管理员权限，未能使用时会自动回退到目录扫描；开启“保持搜索索引常驻”时工作进程在关闭搜索、常规内存回收与托盘空闲后继续保留以保证极速搜索，关闭该开关或显式释放内存后退出，下次搜索按需从持久化索引恢复。"))
        {
            Id = "settings-index-note",
            Class = (ClassValue)"set-desc index-diag-note",
        });
        return section;
    }
}
