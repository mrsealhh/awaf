using System.Globalization;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Banner and Properties dialog helpers for the Recycle Bin virtual view (awaf://recycle).</summary>
public static class RecycleUi
{
    public static Node BuildBanner(AwafStore store)
    {
        var listing = store.RecycleListing.Value;
        _ = store.SelectionVersion.Value;
        bool loading = listing?.Loading ?? true;
        int count = listing?.Entries.Count ?? 0;
        int selected = store.SelectedRecycleEntries().Count;
        string sub = loading
            ? Awaf.Core.Loc.T("正在读取回收站…")
            : Awaf.Core.Loc.T($"回收站 · {count} 项 · 可还原到原位置");

        var textColumn = new Div { Class = (ClassValue)"search-banner-text" };
        textColumn.Children.Add(new Div
        {
            Id = "recycle-banner-title",
            Class = (ClassValue)"search-banner-title",
            Children = [new Text(Awaf.Core.Loc.T("回收站"))],
        });
        textColumn.Children.Add(new Div
        {
            Id = "recycle-banner-sub",
            Class = (ClassValue)"search-banner-sub",
            Children = [new Text(sub)],
        });

        if (listing is not null && !listing.Loading)
        {
            if (!string.IsNullOrWhiteSpace(listing.Error))
            {
                textColumn.Children.Add(new Text(Awaf.Core.Loc.T("读取回收站失败：") + listing.Error)
                {
                    Id = "recycle-banner-warning",
                    Class = (ClassValue)"search-banner-warning",
                });
            }
            else if (listing.Warnings.Count > 0)
            {
                string detail = string.Join("；", listing.Warnings.Take(2));
                if (listing.Warnings.Count > 2) detail += Awaf.Core.Loc.T($" 等 {listing.Warnings.Count} 项");
                textColumn.Children.Add(new Text(Awaf.Core.Loc.T("部分回收站位置不可用：") + detail)
                {
                    Id = "recycle-banner-warning",
                    Class = (ClassValue)"search-banner-warning",
                });
            }
        }

        var banner = new Div
        {
            Id = "recycle-banner",
            Class = (ClassValue)"search-banner library-banner recycle-banner",
            Children =
            [
                new Div { Class = (ClassValue)"search-banner-icon", Children = [Ui.Glyph(UiIcons.Trash, "16px")] },
                textColumn,
                new Div { Class = (ClassValue)"flex-spacer" },
                Ui.IconTextButton("recycle-restore-btn", UiIcons.RotateCcw, selected > 0 ? Awaf.Core.Loc.T($"还原所选 ({selected})") : Awaf.Core.Loc.T("还原所选"), _ => store.RestoreSelectedRecycle(),
                    "btn sm recycle-restore-btn", disabled: loading || selected == 0, tooltip: Awaf.Core.Loc.T("把所选项目还原到原位置"), iconSize: "13px"),
                Ui.IconTextButton("recycle-delete-btn", UiIcons.Alert, selected > 0 ? Awaf.Core.Loc.T($"永久删除 ({selected})") : Awaf.Core.Loc.T("永久删除"), _ => store.DeleteSelectedRecyclePermanently(),
                    "btn sm recycle-delete-btn", disabled: loading || selected == 0, tooltip: Awaf.Core.Loc.T("永久删除所选项目（不可撤销）"), iconSize: "13px"),
                Ui.IconTextButton("recycle-empty-btn", UiIcons.Trash, Awaf.Core.Loc.T("清空回收站"), _ => store.EmptyRecycleBin(),
                    "btn sm recycle-empty-btn", disabled: loading || count == 0, tooltip: Awaf.Core.Loc.T("永久删除回收站中的所有项目（不可撤销）"), iconSize: "13px"),
                Ui.IconButton("recycle-refresh-btn", UiIcons.Refresh, Awaf.Core.Loc.T("刷新回收站 (F5)"), __ => { _ = store.RefreshAsync(); }, "icon-btn", size: "15px"),
            ],
        };
        banner.Attributes["title"] = Awaf.Core.Loc.T("回收站：直接读取 Windows $Recycle.Bin 的 $I/$R 记录；可还原到原位置或永久删除。");
        return banner;
    }

    public static Node BuildProperties(AwafStore store, RecycleEntry entry)
    {
        var children = new NodeList();
        string displayName = entry.Name;
        FileKind kind = FileClassifier.Classify(displayName, entry.IsDirectory);
        string? extension = entry.IsDirectory ? null : Path.GetExtension(displayName);
        string typeName = FileClassifier.TypeName(kind, extension, entry.IsDirectory);

        var meta = new Div { Class = (ClassValue)"prop-grid" };
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("类型"), typeName));
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("大小"), entry.IsDirectory ? Awaf.Core.Loc.T("—（文件夹）") : Awaf.Core.Loc.T($"{Formatting.Size(entry.Size)}（{entry.Size.ToString("N0", CultureInfo.InvariantCulture)} 字节）")));
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("删除时间"), entry.DeletedAt == DateTime.MinValue ? Awaf.Core.Loc.T("未知") : Formatting.FullDate(entry.DeletedAt)));
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("状态"), entry.StatusLabel));
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("原位置"), entry.OriginalPath, "wrap mono"));
        if (entry.Drive.Length > 0) meta.Children.Add(PropRow(Awaf.Core.Loc.T("所在驱动器"), entry.Drive));
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("回收站负载"), entry.PayloadPath, "wrap mono"));
        if (entry.InfoPath.Length > 0) meta.Children.Add(PropRow(Awaf.Core.Loc.T("回收站记录"), entry.InfoPath, "wrap mono"));

        var headActions = new NodeList();
        if (entry.OriginalPath.Length > 0)
            headActions.Add(Ui.IconButton("prop-recycle-copy-path", UiIcons.Copy, Awaf.Core.Loc.T("复制原位置路径"), _ => store.CopyPathToClipboard(entry.OriginalPath), "icon-btn", size: "15px"));
        children.Add(new Div
        {
            Class = (ClassValue)"modal-head",
            Children =
            [
                new Div { Class = (ClassValue)("modal-icon big tone-" + FileVisuals.Tone(kind)), Children = [Ui.Glyph(UiIcons.ForKind(kind), "24px")] },
                new Div
                {
                    Class = (ClassValue)"modal-head-text",
                    Children =
                    [
                        new Text(displayName) { Class = (ClassValue)"modal-title prop-name" },
                        new Text(Awaf.Core.Loc.T($"回收站条目 · {entry.StatusLabel}")) { Class = (ClassValue)"modal-message" },
                    ],
                },
                new Div { Class = (ClassValue)"flex-spacer" },
                .. headActions,
            ],
        });
        children.Add(meta);

        var notice = new Div { Class = (ClassValue)"prop-hash" };
        notice.Children.Add(new Text(Awaf.Core.Loc.T("还原说明")) { Class = (ClassValue)"prop-hash-label" });
        notice.Children.Add(new Text(entry.Status == RecycleEntryStatus.Ready
            ? Awaf.Core.Loc.T("还原会把项目移回原位置；如果原位置已存在同名项目，将保留回收站记录并提示冲突。")
            : Awaf.Core.Loc.T("回收站中已找不到对应的 $R 负载文件，仅保留 $I 元数据；可永久删除该记录。"))
            { Class = (ClassValue)"prop-hash-value muted" });
        children.Add(notice);

        var actions = new NodeList();
        if (entry.Status == RecycleEntryStatus.Ready)
        {
            actions.Add(Ui.Button("prop-recycle-restore", Awaf.Core.Loc.T("还原到原位置"), __ =>
            {
                store.CloseDialog();
                _ = store.RestoreRecycleEntriesAsync([entry]);
            }, "btn primary"));
        }
        actions.Add(Ui.Button("dialog-close", Awaf.Core.Loc.T("关闭"), _ => { store.CloseDialog(); store.FocusListSoon(); }, entry.Status == RecycleEntryStatus.Ready ? "btn" : "btn primary"));
        children.Add(new Div { Class = (ClassValue)"modal-actions", Children = actions });
        return new Div { Class = (ClassValue)"modal-inner", Children = children };
    }

    static Node PropRow(string key, string value, string valueClass = "")
    {
        return new Div
        {
            Class = (ClassValue)"prop-row",
            Children =
            [
                new Text(key) { Class = (ClassValue)"prop-key" },
                new Text(value) { Class = (ClassValue)("prop-val" + (valueClass.Length > 0 ? " " + valueClass : "")) },
            ],
        };
    }
}
