using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Banner / status helpers for the read-only aggregated library views.</summary>
public static class LibraryUi
{
    public static Node BuildBanner(AwafStore store)
    {
        string? id = store.ActiveLibraryId;
        if (id is null) return new Div();
        _ = store.LibraryVersion.Value;
        var listing = store.LibraryListing.Value;
        var collection = store.GetLibrary(id);
        string label = listing?.Label ?? collection?.Name ?? LibraryCatalog.LabelFor(id);
        var sources = listing?.Sources ?? collection?.Directories ?? [];
        bool loading = listing?.Loading ?? true;
        int count = listing?.TotalCount ?? 0;

        string sub = loading
            ? $"正在聚合 {sources.Count} 个来源文件夹…"
            : $"{sources.Count} 个来源 · {Formatting.Count(count)} 个文件 · 只读虚拟列表";

        var textColumn = new Div { Class = (ClassValue)"search-banner-text" };
        textColumn.Children.Add(new Div
        {
            Id = "library-banner-title",
            Class = (ClassValue)"search-banner-title",
            Children = [new Text($"聚合 · {label}")],
        });
        textColumn.Children.Add(new Div
        {
            Id = "library-banner-sub",
            Class = (ClassValue)"search-banner-sub",
            Children = [new Text(sub)],
        });

        if (listing is not null && !listing.Loading)
        {
            if (listing.Error is not null)
            {
                textColumn.Children.Add(new Text("聚合失败：" + listing.Error)
                {
                    Id = "library-banner-warning",
                    Class = (ClassValue)"search-banner-warning",
                });
            }
            else if (listing.Errors.Count > 0)
            {
                string detail = string.Join("；", listing.Errors.Take(2));
                if (listing.Errors.Count > 2) detail += $" 等 {listing.Errors.Count} 项";
                textColumn.Children.Add(new Text("部分来源不可用：" + detail)
                {
                    Id = "library-banner-warning",
                    Class = (ClassValue)"search-banner-warning",
                });
            }
            if (listing.Truncated)
            {
                var warn = new Text($"来源文件较多，仅聚合了前 {Formatting.Count(listing.TotalCount)} 个文件；请缩小来源范围或使用筛选。")
                {
                    Id = "library-banner-truncated",
                    Class = (ClassValue)"search-banner-warning",
                };
                textColumn.Children.Add(warn);
            }
        }

        var banner = new Div
        {
            Id = "library-banner",
            Class = (ClassValue)"search-banner library-banner",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"search-banner-icon",
                    Children = [Ui.Glyph(UiIcons.ForKey(LibraryCatalog.IconKey(id)), "16px")],
                },
                textColumn,
                new Div { Class = (ClassValue)"flex-spacer" },
                Ui.IconTextButton("library-manage-btn", UiIcons.Sliders, "管理来源", _ => store.OpenSettings("window"), "btn sm", tooltip: "打开设置 → 聚合目录", iconSize: "13px"),
                Ui.IconButton("library-refresh-btn", UiIcons.Refresh, "刷新聚合 (F5)", __ => { _ = store.RefreshAsync(); }, "icon-btn", size: "15px"),
            ],
        };
        banner.Attributes["title"] = "聚合目录：" + string.Join("；", sources);
        return banner;
    }
}
