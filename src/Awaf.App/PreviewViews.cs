using System.Globalization;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public static partial class PreviewUi
{
    public static Node DataContent(AwafStore store, PreviewData data, bool large, int zoomPercent = 100)
    {
        var root = new Div { Class = (ClassValue)("preview-data" + (large ? " is-large" : "")) };
        root.Children.Add(Hero(store, data, large, zoomPercent));
        if (!large)
        {
            root.Children.Add(Identity(store, data));
            root.Children.Add(Meta(data));
        }
        return root;
    }

    static Node Hero(AwafStore store, PreviewData data, bool large, int zoomPercent)
    {
        switch (data.Kind)
        {
            case PreviewKind.Image:
            {
                var source = store.PreviewImage(data);
                if (source is null) return StateCard(UiIcons.ImageOff, Awaf.Core.Loc.T("无法解码这张图片"), Awaf.Core.Loc.T("文件可能已损坏，或使用了暂不支持的编码。"));
                int zoom = large ? Math.Clamp(zoomPercent, AwafStore.QuickLookZoomMin, AwafStore.QuickLookZoomMax) : AwafStore.QuickLookZoomDefault;
                var image = new Image
                {
                    Id = large ? "ql-image" : "preview-image",
                    Source = source,
                    Alt = data.Name,
                    Class = (ClassValue)"preview-image",
                };
                Node visual = image;
                if (large)
                {
                    // The stage scales the fitted image while the flexible container keeps the aspect ratio via object-fit.
                    // Zooming in turns the stage into a scrollable viewport so the enlarged image can be panned.
                    visual = new Div
                    {
                        Id = "ql-image-stage",
                        Class = (ClassValue)"preview-image-stage",
                        Style = zoom == AwafStore.QuickLookZoomDefault ? "" : $"width:{zoom}%;height:{zoom}%;",
                        Children = [image],
                    };
                }
                string containerClass = "preview-media"
                    + (large ? " is-large" : "")
                    + (large && zoom > AwafStore.QuickLookZoomDefault ? " is-zoomed-in" : "")
                    + (large && zoom < AwafStore.QuickLookZoomDefault ? " is-zoomed-out" : "");
                var mediaChildren = new NodeList { visual };
                if (data.PixelWidth > 0 && data.PixelHeight > 0)
                {
                    mediaChildren.Add(new Div
                    {
                        Class = (ClassValue)"preview-media-badge",
                        Children = [new Text($"{data.PixelWidth} × {data.PixelHeight}")],
                    });
                }
                return new Div { Class = (ClassValue)containerClass, Children = mediaChildren };
            }
            case PreviewKind.Text:
                return BuildTextHero(data, large, store);
            case PreviewKind.Folder:
            {
                var folder = new Div { Class = (ClassValue)"preview-folder-hero" };
                folder.Children.Add(new Div
                {
                    Class = (ClassValue)"preview-folder-tile",
                    Children = [Ui.Glyph(UiIcons.FolderOpen, "54px")],
                });
                folder.Children.Add(new Text(data.ChildCount == 0 ? Awaf.Core.Loc.T("空文件夹") : Awaf.Core.Loc.T($"{Formatting.Count(data.ChildCount)} 个直接子项")) { Class = (ClassValue)"preview-folder-sub" });
                return folder;
            }
            case PreviewKind.Archive:
                return ArchiveCard(data, large);
            case PreviewKind.Document:
                return DocumentCard(data, large);
            case PreviewKind.Media:
                return MediaCard(data, large);
            case PreviewKind.Error:
                return StateCard(UiIcons.Alert, Awaf.Core.Loc.T("无法生成预览"), string.IsNullOrEmpty(data.Message) ? Awaf.Core.Loc.T("读取文件时发生错误。") : data.Message);
            default:
                return StateCard(UiIcons.ImageOff, Awaf.Core.Loc.T("暂不支持内嵌预览"), string.IsNullOrEmpty(data.Message) ? Awaf.Core.Loc.T("双击可用默认应用打开。") : data.Message);
        }
    }

    static Node ArchiveCard(PreviewData data, bool large)
    {
        var entries = data.ArchiveEntries ?? [];
        int visibleLimit = large ? 24 : 6;
        var card = new Div { Class = (ClassValue)("preview-archive-card" + (large ? " is-large" : "")) };
        var headChildren = new NodeList
        {
            new Div { Class = (ClassValue)"preview-archive-icon tone-amber", Children = [Ui.Glyph(UiIcons.Package, "22px")] },
            new Div
            {
                Class = (ClassValue)"preview-archive-info",
                Children =
                [
                    new Text(Awaf.Core.Loc.T("ZIP 压缩包")) { Class = (ClassValue)"preview-archive-title" },
                    new Text(string.IsNullOrEmpty(data.Message) ? Awaf.Core.Loc.T("条目摘要") : data.Message) { Class = (ClassValue)"preview-archive-sub" },
                ],
            },
            new Div { Class = (ClassValue)"flex-spacer" },
        };
        card.Children.Add(new Div { Class = (ClassValue)"preview-archive-head", Children = headChildren });

        if (entries.Count == 0)
        {
            card.Children.Add(new Div
            {
                Class = (ClassValue)"preview-archive-empty",
                Children = [Ui.Glyph(UiIcons.Package, "22px"), new Text(Awaf.Core.Loc.T("压缩包内没有可列出的条目")) { Class = (ClassValue)"preview-archive-empty-text" }],
            });
            return card;
        }

        var list = new Div { Class = (ClassValue)"preview-archive-list" };
        int shown = 0;
        foreach (var entry in entries)
        {
            if (shown++ >= visibleLimit) break;
            var kind = FileClassifier.Classify(entry.Name, entry.IsDirectory);
            string displayName = entry.IsDirectory ? entry.Name.TrimEnd('/', '\\') + "/" : entry.Name;
            var row = new Div
            {
                Class = (ClassValue)"archive-row",
                Children =
                [
                    new Div { Class = (ClassValue)("archive-icon tone-" + FileVisuals.Tone(kind)), Children = [Ui.Glyph(entry.IsDirectory ? UiIcons.Folder : UiIcons.ForKind(kind), "12px")] },
                    new Text(displayName) { Class = (ClassValue)"archive-name" },
                    new Div { Class = (ClassValue)"flex-spacer" },
                    new Text(entry.IsDirectory ? Awaf.Core.Loc.T("文件夹") : Formatting.Size(entry.UncompressedSize)) { Class = (ClassValue)"archive-size" },
                ],
            };
            row.Attributes["title"] = entry.Name;
            list.Children.Add(row);
        }
        card.Children.Add(list);
        if (data.ArchiveTruncated || data.ArchiveEntryCount > shown)
        {
            int total = data.ArchiveEntryCount;
            string note = total > visibleLimit && large
                ? Awaf.Core.Loc.T($"仅列出前 {visibleLimit} 项，共 {Formatting.Count(total)} 项 · 双击用默认应用打开完整归档")
                : Awaf.Core.Loc.T($"仅列出前 {Math.Min(visibleLimit, data.ArchiveEntryCount)} 项，共 {Formatting.Count(total)} 项 · 按空格用 Quick Look 查看完整列表");
            card.Children.Add(new Div { Class = (ClassValue)"preview-archive-more", Children = [Ui.Glyph(UiIcons.Ellipsis, "12px"), new Text(note) { Class = (ClassValue)"preview-archive-more-text" }] });
        }
        return card;
    }

    static Node MediaCard(PreviewData data, bool large)
    {
        var media = data.Media;
        if (media is null)
            return StateCard(UiIcons.Alert, Awaf.Core.Loc.T("无法读取媒体信息"), Awaf.Core.Loc.T("文件头可能已损坏，或使用了暂不支持的编码。"));

        bool video = media.HasVideo || data.FileKind == FileKind.Video;
        string tone = video ? "rose" : "mint";
        var card = new Div { Class = (ClassValue)("preview-media-card" + (large ? " is-large" : "")) };

        var hero = new Div { Class = (ClassValue)"preview-media-hero" };
        hero.Children.Add(new Div
        {
            Class = (ClassValue)("preview-media-art tone-" + tone),
            Children = [Ui.Glyph(video ? UiIcons.Film : UiIcons.Music, large ? "30px" : "24px")],
        });
        var info = new Div { Class = (ClassValue)"preview-media-info" };
        var eyebrow = new Div { Class = (ClassValue)"preview-media-eyebrow" };
        eyebrow.Children.Add(new Div
        {
            Class = (ClassValue)"preview-media-container",
            Children = [new Text(string.IsNullOrWhiteSpace(media.Container) ? "MEDIA" : media.Container)],
        });
        eyebrow.Children.Add(new Text(video ? Awaf.Core.Loc.T("视频") : Awaf.Core.Loc.T("音频")) { Class = (ClassValue)"preview-media-kind" });
        info.Children.Add(eyebrow);
        info.Children.Add(new Text(MediaFormatting.FormatDuration(media.Duration)) { Class = (ClassValue)"preview-media-duration" });
        info.Children.Add(new Text(media.Duration is null ? Awaf.Core.Loc.T("时长未知") : Awaf.Core.Loc.T("时长")) { Class = (ClassValue)"preview-media-duration-label" });
        hero.Children.Add(info);
        card.Children.Add(hero);

        var chips = new Div { Class = (ClassValue)"preview-media-chips" };
        if (video && media.Width > 0 && media.Height > 0)
            chips.Children.Add(new Div { Class = (ClassValue)"preview-media-chip is-accent", Children = [new Text($"{media.Width} × {media.Height}")] });
        if (!string.IsNullOrWhiteSpace(media.VideoCodec))
            chips.Children.Add(new Div { Class = (ClassValue)"preview-media-chip", Children = [new Text(media.VideoCodec)] });
        if (!string.IsNullOrWhiteSpace(media.AudioCodec))
            chips.Children.Add(new Div { Class = (ClassValue)"preview-media-chip", Children = [new Text(media.AudioCodec)] });
        if (chips.Children.Count > 0) card.Children.Add(chips);

        var rows = new Div { Class = (ClassValue)"preview-media-rows" };
        if (!string.IsNullOrWhiteSpace(media.VideoCodec)) AddMediaRow(rows, Awaf.Core.Loc.T("视频编码"), media.VideoCodec);
        if (!string.IsNullOrWhiteSpace(media.AudioCodec)) AddMediaRow(rows, Awaf.Core.Loc.T("音频编码"), media.AudioCodec);
        if (media.BitrateKbps > 0) AddMediaRow(rows, Awaf.Core.Loc.T("码率"), MediaFormatting.FormatBitrate(media.BitrateKbps));
        if (media.SampleRate > 0) AddMediaRow(rows, Awaf.Core.Loc.T("采样率"), MediaFormatting.FormatSampleRate(media.SampleRate));
        if (media.Channels > 0) AddMediaRow(rows, Awaf.Core.Loc.T("声道"), MediaFormatting.FormatChannels(media.Channels));
        if (rows.Children.Count > 0) card.Children.Add(rows);

        var tags = new Div { Class = (ClassValue)"preview-media-tags" };
        if (!string.IsNullOrWhiteSpace(media.Title)) AddMediaRow(tags, Awaf.Core.Loc.T("标题"), media.Title!, "is-title");
        if (!string.IsNullOrWhiteSpace(media.Artist)) AddMediaRow(tags, Awaf.Core.Loc.T("艺术家"), media.Artist!);
        if (!string.IsNullOrWhiteSpace(media.Album)) AddMediaRow(tags, Awaf.Core.Loc.T("专辑"), media.Album!);
        if (media.Year is int year) AddMediaRow(tags, Awaf.Core.Loc.T("年份"), year.ToString(CultureInfo.InvariantCulture));
        if (tags.Children.Count > 0) card.Children.Add(tags);

        return card;
    }

    static void AddMediaRow(Div parent, string key, string value, string extraClass = "")
    {
        parent.Children.Add(new Div
        {
            Class = (ClassValue)("preview-media-row" + (extraClass.Length > 0 ? " " + extraClass : "")),
            Children =
            [
                new Text(key) { Class = (ClassValue)"preview-media-key" },
                new Text(value) { Class = (ClassValue)"preview-media-val" },
            ],
        });
    }

    static Node Identity(AwafStore store, PreviewData data)
    {
        bool folder = data.Kind == PreviewKind.Folder;
        string typeName = FileClassifier.TypeName(data.FileKind, Path.GetExtension(data.Path), folder);
        string displayName = Path.GetFileName(data.Path);
        if (string.IsNullOrEmpty(displayName)) displayName = data.Name;
        string tone = FileVisuals.Tone(data.FileKind);

        var identity = new Div
        {
            Class = (ClassValue)"preview-identity",
            Children =
            [
                new Div { Class = (ClassValue)("preview-file-tile tone-" + tone), Children = [Ui.Glyph(UiIcons.ForKind(data.FileKind), "20px")] },
                new Div
                {
                    Class = (ClassValue)"preview-identity-text",
                    Children =
                    [
                        new Text(displayName) { Class = (ClassValue)"preview-name" },
                        new Text(typeName) { Class = (ClassValue)"preview-type" },
                    ],
                },
            ],
        };
        identity.Attributes["title"] = data.Path;

        string openLabel = folder ? Awaf.Core.Loc.T("打开文件夹") : Awaf.Core.Loc.T("打开");
        Action open = folder
            ? () => { store.CloseQuickLook(); _ = store.NavigateAsync(data.Path); }
            : () => _ = store.OpenFileWithShellAsync(data.Path);
        var actions = new Div
        {
            Class = (ClassValue)"preview-actions",
            Children =
            [
                Ui.IconTextButton("preview-open", UiIcons.ExternalLink, openLabel, _ => open(), "btn primary preview-open-btn", iconSize: "14px"),
                Ui.IconTextButton("preview-quicklook", UiIcons.Eye, Awaf.Core.Loc.T("快速查看"), _ => store.OpenQuickLook(), "btn preview-quick-btn", tooltip: "Quick Look (Space)", iconSize: "14px"),
                Ui.IconButton("preview-copy-path", UiIcons.Copy, Awaf.Core.Loc.T("复制完整路径"), _ => store.CopyPathToClipboard(data.Path), "icon-btn preview-copy-btn", size: "14px"),
            ],
        };
        return new Div { Class = (ClassValue)"preview-identity-wrap", Children = [identity, actions] };
    }

    public static string CopyTextTooltip(PreviewData data)
    {
        string ext = Path.GetExtension(data.Path).ToLowerInvariant();
        bool markdown = data.FileKind == FileKind.Markdown || ext is ".md" or ".markdown" or ".mdx";
        string label = markdown ? Awaf.Core.Loc.T("复制文本（Markdown 源文本）") : Awaf.Core.Loc.T("复制文本（当前预览的原始文本）");
        return data.Truncated ? label + Awaf.Core.Loc.T(" · 文件较大，仅复制已加载的开头部分") : label;
    }

    static Node Meta(PreviewData data)
    {
        // Media codecs, duration, resolution and tags live in the hero card; Meta stays file-level to avoid duplication.
        bool folder = data.Kind == PreviewKind.Folder;
        string typeName = FileClassifier.TypeName(data.FileKind, Path.GetExtension(data.Path), folder);
        string sizeText = folder
            ? (data.ChildCount == 0 ? Awaf.Core.Loc.T("空文件夹") : Awaf.Core.Loc.T($"{Formatting.Count(data.ChildCount)} 个直接子项"))
            : Formatting.Size(data.Size);
        var meta = new Div { Class = (ClassValue)"preview-meta" };
        meta.Children.Add(new Text(Awaf.Core.Loc.T("信息")) { Class = (ClassValue)"preview-meta-title" });
        meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("类型"), typeName));
        meta.Children.Add(Ui.KV(folder ? Awaf.Core.Loc.T("内容") : Awaf.Core.Loc.T("大小"), sizeText));
        if (data.Kind == PreviewKind.Archive)
        {
            meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("条目"), Awaf.Core.Loc.T($"{Formatting.Count(data.ArchiveEntryCount)} 个")));
            meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("解压后"), Formatting.Size(data.ArchiveTotalBytes)));
            meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("压缩数据"), Formatting.Size(data.ArchiveCompressedBytes)));
        }
        if (data.Kind == PreviewKind.Document && data.Document is { Succeeded: true } document)
        {
            if (!string.IsNullOrWhiteSpace(document.PdfVersion)) meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("PDF 版本"), document.PdfVersion!));
            if (document.PageCount > 0) meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("页数"), Formatting.Count(document.PageCount)));
            if (document.WordCount > 0) meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("字数"), Formatting.Count(document.WordCount)));
            if (document.SlideCount > 0) meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("幻灯片"), Formatting.Count(document.SlideCount)));
            if (document.SheetNames.Count > 0) meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("工作表"), string.Join("、", document.SheetNames), "wrap"));
            if (document.Encrypted) meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("加密"), Awaf.Core.Loc.T("是")));
        }
        if (data.Modified != DateTime.MinValue) meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("修改时间"), Formatting.RelativeDate(data.Modified, DateTime.Now)));
        if (data.Created != DateTime.MinValue) meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("创建时间"), Formatting.FullDate(data.Created)));
        if (data.PixelWidth > 0 && data.PixelHeight > 0) meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("尺寸"), Awaf.Core.Loc.T($"{data.PixelWidth} × {data.PixelHeight} 像素")));
        if (!string.IsNullOrEmpty(data.Message) && data.Kind is PreviewKind.Text or PreviewKind.Unsupported or PreviewKind.Folder or PreviewKind.Archive or PreviewKind.Document)
            meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("说明"), data.Message));
        meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("位置"), Path.GetDirectoryName(data.Path) ?? data.Path, "wrap mono small"));
        if (!string.IsNullOrEmpty(data.LinkTarget))
            meta.Children.Add(Ui.KV(Awaf.Core.Loc.T("链接目标"), data.LinkTarget!, "wrap"));
        return meta;
    }

    public static Node StateCard(AwAUI.Svg.SvgDocument icon, string title, string message, bool loading = false, string? id = null)
    {
        return new Div
        {
            Id = id,
            Class = (ClassValue)"preview-state-card",
            Children =
            [
                new Div { Class = (ClassValue)("preview-state-icon" + (loading ? " is-loading" : "")), Children = [Ui.Glyph(icon, "26px")] },
                new Text(title) { Class = (ClassValue)"preview-state-title" },
                new Text(message) { Class = (ClassValue)"preview-state-text" },
            ],
        };
    }

    public static Node EmptyState(AwAUI.Svg.SvgDocument icon, string title, string message)
    {
        return new Div
        {
            Class = (ClassValue)"preview-empty",
            Children =
            [
                new Div { Class = (ClassValue)"preview-empty-orb", Children = [Ui.Glyph(icon, "28px")] },
                new Text(title) { Class = (ClassValue)"preview-empty-title" },
                new Text(message) { Class = (ClassValue)"preview-empty-text" },
            ],
        };
    }

    public static string TakeLines(string text, int maxLines, out bool clipped)
    {
        clipped = false;
        if (string.IsNullOrEmpty(text)) return text;
        int lines = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n') continue;
            lines++;
            if (lines >= maxLines)
            {
                clipped = i < text.Length - 1;
                return text[..i];
            }
        }
        return text;
    }
}

/// <summary>Right-hand preview pane for the current single selection.</summary>
public sealed class PreviewPaneView : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        _ = store.SelectionVersion.Value;
        _ = store.ActiveTab.Value;
        _ = store.TabsVersion.Value;
        _ = store.ShowPreview.Value;
        var target = store.Preview.Value;
        var selected = store.SelectedEntries();
        bool singleLoaded = selected.Count == 1 && !target.Loading && target.Data is not null &&
            string.Equals(target.Data.Path, selected[0].Path, StringComparison.OrdinalIgnoreCase);
        var loadedData = singleLoaded ? target.Data : null;

        var children = new NodeList
        {
            new Div
            {
                Class = (ClassValue)"preview-head",
                Children =
                [
                    Ui.Glyph(UiIcons.Eye, "14px"),
                    new Text(Awaf.Core.Loc.T("预览")) { Class = (ClassValue)"preview-head-title" },
                    new Text("PREVIEW") { Class = (ClassValue)"preview-head-tag" },
                    new Div { Class = (ClassValue)"flex-spacer" },
                    loadedData is { Kind: PreviewKind.Text } textData
                        ? Ui.IconTextButton("preview-copy-text", UiIcons.Copy, Awaf.Core.Loc.T("复制文本"), _ => store.CopyPreviewText(textData), "btn preview-copy-text-btn", disabled: string.IsNullOrEmpty(textData.Text), tooltip: PreviewUi.CopyTextTooltip(textData), iconSize: "12px")
                        : null,
                    Ui.IconButton("preview-close", UiIcons.Close, Awaf.Core.Loc.T("隐藏预览窗格"), _ => store.TogglePreview(), "icon-btn preview-close", size: "14px"),
                ],
            },
        };

        if (selected.Count == 0)
        {
            children.Add(PreviewUi.EmptyState(UiIcons.Eye, Awaf.Core.Loc.T("选择一个文件以预览"), Awaf.Core.Loc.T("单击文件即可预览图片、文本与元数据；按空格打开 Quick Look。")));
        }
        else if (selected.Count > 1)
        {
            var names = new Text(string.Join("、", selected.Take(4).Select(e => e.DisplayName(store.ShowExtensions.Value)))) { Class = (ClassValue)"preview-empty-text" };
            children.Add(new Div
            {
                Class = (ClassValue)"preview-empty",
                Children =
                [
                    new Div { Class = (ClassValue)"preview-empty-orb", Children = [Ui.Glyph(UiIcons.Layers, "28px")] },
                    new Text(Awaf.Core.Loc.T($"已选择 {selected.Count} 项")) { Class = (ClassValue)"preview-empty-title" },
                    names,
                    new Text(Awaf.Core.Loc.T("多选状态不显示单文件预览。")) { Class = (ClassValue)"preview-empty-text" },
                ],
            });
        }
        else if (target.Loading || target.Data is null || !string.Equals(target.Data.Path, selected[0].Path, StringComparison.OrdinalIgnoreCase))
        {
            children.Add(PreviewUi.StateCard(UiIcons.Sparkles, Awaf.Core.Loc.T("正在准备预览…"), selected[0].DisplayName(store.ShowExtensions.Value), loading: true, id: "preview-loading"));
        }
        else
        {
            children.Add(new Div
            {
                Class = (ClassValue)"preview-scroll",
                Children = [PreviewUi.DataContent(store, target.Data, large: false)],
            });
        }

        return new Div { Id = "preview-pane", Class = (ClassValue)"preview-pane", Children = children };
    }
}
