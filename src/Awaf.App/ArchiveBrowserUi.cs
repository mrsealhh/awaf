using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Banner helpers for the read-only virtual archive browser view.</summary>
public static class ArchiveUi
{
    public static Node BuildBanner(AwafStore store)
    {
        if (!store.IsArchiveView) return new Div();
        _ = store.ArchiveListing.Value;
        var listing = store.ArchiveListing.Value;
        string archiveName = listing?.ArchiveName ?? "";
        if (archiveName.Length == 0 && store.ActiveArchivePath is { } activeArchivePath)
            archiveName = ArchiveBrowserService.ArchiveNameFor(activeArchivePath);
        if (archiveName.Length == 0) archiveName = Awaf.Core.Loc.T("归档");
        string chainLabel = listing?.ArchiveChainLabel ?? archiveName;
        string inner = listing?.InnerDirectory ?? store.ActiveArchiveInnerDirectory ?? "";
        bool loading = listing?.Loading ?? true;
        string format = listing?.FormatLabel ?? ArchiveBrowserService.FormatLabel(null);
        string locationText = inner.Length == 0 ? Awaf.Core.Loc.T("根目录") : inner;
        bool nested = listing?.IsNested ?? store.IsNestedArchiveView;
        bool systemArchive = listing?.Format is ArchiveFormat.SevenZip or ArchiveFormat.Rar;

        string sub;
        if (listing is { Loading: false, Succeeded: true })
            sub = Awaf.Core.Loc.T($"{format} · {(nested ? Awaf.Core.Loc.T("嵌套 · ") : "")}{locationText} · 当前目录 {Formatting.Count(listing.CurrentEntryCount)} 项 · 归档共 {Formatting.Count(listing.TotalEntries)} 个条目");
        else if (loading)
            sub = Awaf.Core.Loc.T($"正在读取归档… · {format} · {locationText}");
        else
            sub = Awaf.Core.Loc.T($"{format} · {locationText} · 只读虚拟列表");

        var textColumn = new Div { Class = (ClassValue)"search-banner-text" };
        textColumn.Children.Add(new Div
        {
            Id = "archive-banner-title",
            Class = (ClassValue)"search-banner-title",
            Children = [new Text(Awaf.Core.Loc.T($"归档 · {chainLabel}"))],
        });
        textColumn.Children.Add(new Div
        {
            Id = "archive-banner-sub",
            Class = (ClassValue)"search-banner-sub",
            Children = [new Text(sub)],
        });

        if (listing is not null && !listing.Loading)
        {
            string? warning = null;
            if (!string.IsNullOrWhiteSpace(listing.Error))
                warning = Awaf.Core.Loc.T("无法读取归档：") + listing.Error;
            else if (listing.Truncated)
                warning = Awaf.Core.Loc.T($"归档条目较多，仅列出前 {Formatting.Count(ArchiveBrowserService.ListLimit)} 个条目；可解压后查看全部。");
            else if (listing.SkippedEntries > 0)
                warning = Awaf.Core.Loc.T($"已跳过 {Formatting.Count(listing.SkippedEntries)} 个不安全或特殊条目。");
            if (warning is not null)
            {
                textColumn.Children.Add(new Text(warning)
                {
                    Id = "archive-banner-warning",
                    Class = (ClassValue)"search-banner-warning",
                });
            }
        }

        bool extractDisabled = loading || nested || systemArchive;
        string extractTooltip = loading
            ? Awaf.Core.Loc.T("将整个归档解压到压缩包所在文件夹的新子文件夹")
            : nested
                ? Awaf.Core.Loc.T("嵌套归档不支持整包解压")
                : systemArchive
                    ? Awaf.Core.Loc.T("7Z/RAR 归档仅支持只读浏览，暂不支持整包解压")
                    : Awaf.Core.Loc.T("将整个归档解压到压缩包所在文件夹的新子文件夹");
        var banner = new Div
        {
            Id = "archive-banner",
            Class = (ClassValue)"search-banner library-banner archive-banner",
            Children =
            [
                new Div { Class = (ClassValue)"search-banner-icon", Children = [Ui.Glyph(UiIcons.Package, "16px")] },
                textColumn,
                new Div { Class = (ClassValue)"flex-spacer" },
                Ui.IconTextButton("archive-extract-btn", UiIcons.FolderPlus, Awaf.Core.Loc.T("解压到子文件夹"), __ => { _ = store.ExtractBrowsedArchiveToSubfolderAsync(); },
                    "btn sm", disabled: extractDisabled, tooltip: extractTooltip, iconSize: "13px"),
                Ui.IconButton("archive-refresh-btn", UiIcons.Refresh, Awaf.Core.Loc.T("刷新归档 (F5)"), __ => { _ = store.RefreshAsync(); }, "icon-btn", size: "15px"),
                Ui.IconTextButton("archive-exit-btn", UiIcons.CornerDownLeft, Awaf.Core.Loc.T("退出归档"), __ => { _ = store.ExitArchiveAsync(); }, "btn sm", tooltip: Awaf.Core.Loc.T("返回压缩包所在的真实文件夹"), iconSize: "13px"),
            ],
        };
        string? activeArchive = store.ActiveArchivePath;
        banner.Attributes["title"] = Awaf.Core.Loc.T("归档（只读虚拟视图）：") + (activeArchive ?? chainLabel) + (inner.Length > 0 ? " ‹ " + inner : "");
        return banner;
    }
}
