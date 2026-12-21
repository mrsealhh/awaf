using System.Globalization;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public static class PreviewUi
{
    public static Node DataContent(AwafStore store, PreviewData data, bool large)
    {
        var root = new Div { Class = (ClassValue)("preview-data" + (large ? " is-large" : "")) };
        root.Children.Add(Hero(store, data, large));
        if (!large)
        {
            root.Children.Add(Identity(store, data));
            root.Children.Add(Meta(data));
        }
        return root;
    }

    static Node Hero(AwafStore store, PreviewData data, bool large)
    {
        switch (data.Kind)
        {
            case PreviewKind.Image:
            {
                var source = store.PreviewImage(data);
                if (source is null) return StateCard(UiIcons.ImageOff, "无法解码这张图片", "文件可能已损坏，或使用了暂不支持的编码。");
                var mediaChildren = new NodeList
                {
                    new Image { Source = source, Alt = data.Name, Class = (ClassValue)"preview-image" },
                };
                if (data.PixelWidth > 0 && data.PixelHeight > 0)
                {
                    mediaChildren.Add(new Div
                    {
                        Class = (ClassValue)"preview-media-badge",
                        Children = [new Text($"{data.PixelWidth} × {data.PixelHeight}")],
                    });
                }
                return new Div { Class = (ClassValue)"preview-media", Children = mediaChildren };
            }
            case PreviewKind.Text:
            {
                string kindLabel = data.FileKind switch
                {
                    FileKind.Markdown => "Markdown 文本",
                    FileKind.Code => "源代码",
                    FileKind.Config => "配置文本",
                    _ => "文本",
                };
                int lineCount = data.LineCount;
                var card = new Div { Class = (ClassValue)("preview-text-card" + (large ? " is-large" : "")) };
                card.Children.Add(new Div
                {
                    Class = (ClassValue)"preview-text-head",
                    Children =
                    [
                        new Div { Class = (ClassValue)"preview-text-dot" },
                        new Text(kindLabel) { Class = (ClassValue)"preview-text-label" },
                        new Div { Class = (ClassValue)"flex-spacer" },
                        new Text($"{Formatting.Count(lineCount)} 行") { Class = (ClassValue)"preview-text-lines" },
                    ],
                });
                string text = (data.Text ?? "").Replace("\t", "  ");
                bool clipped = false;
                if (!large)
                {
                    text = TakeLines(text, 26, out clipped);
                }
                card.Children.Add(new Div
                {
                    Class = (ClassValue)"preview-code-wrap",
                    Children = [new Text(text) { Class = (ClassValue)"preview-code" }],
                });
                if (clipped)
                {
                    card.Children.Add(new Div
                    {
                        Class = (ClassValue)"preview-text-fade",
                        Children = [new Text("内容较长 · 按空格打开 Quick Look") { Class = (ClassValue)"preview-text-more" }],
                    });
                }
                return card;
            }
            case PreviewKind.Folder:
            {
                var folder = new Div { Class = (ClassValue)"preview-folder-hero" };
                folder.Children.Add(new Div
                {
                    Class = (ClassValue)"preview-folder-tile",
                    Children = [Ui.Glyph(UiIcons.FolderOpen, "54px")],
                });
                folder.Children.Add(new Text(data.ChildCount == 0 ? "空文件夹" : $"{Formatting.Count(data.ChildCount)} 个直接子项") { Class = (ClassValue)"preview-folder-sub" });
                return folder;
            }
            case PreviewKind.Archive:
                return ArchiveCard(data, large);
            case PreviewKind.Error:
                return StateCard(UiIcons.Alert, "无法生成预览", string.IsNullOrEmpty(data.Message) ? "读取文件时发生错误。" : data.Message);
            default:
                return StateCard(UiIcons.ImageOff, "暂不支持内嵌预览", string.IsNullOrEmpty(data.Message) ? "双击可用默认应用打开。" : data.Message);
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
                    new Text("ZIP 压缩包") { Class = (ClassValue)"preview-archive-title" },
                    new Text(string.IsNullOrEmpty(data.Message) ? "条目摘要" : data.Message) { Class = (ClassValue)"preview-archive-sub" },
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
                Children = [Ui.Glyph(UiIcons.Package, "22px"), new Text("压缩包内没有可列出的条目") { Class = (ClassValue)"preview-archive-empty-text" }],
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
                    new Text(entry.IsDirectory ? "文件夹" : Formatting.Size(entry.UncompressedSize)) { Class = (ClassValue)"archive-size" },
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
                ? $"仅列出前 {visibleLimit} 项，共 {Formatting.Count(total)} 项 · 双击用默认应用打开完整归档"
                : $"仅列出前 {Math.Min(visibleLimit, data.ArchiveEntryCount)} 项，共 {Formatting.Count(total)} 项 · 按空格用 Quick Look 查看完整列表";
            card.Children.Add(new Div { Class = (ClassValue)"preview-archive-more", Children = [Ui.Glyph(UiIcons.Ellipsis, "12px"), new Text(note) { Class = (ClassValue)"preview-archive-more-text" }] });
        }
        return card;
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

        string openLabel = folder ? "打开文件夹" : "打开";
        Action open = folder
            ? () => { store.CloseQuickLook(); _ = store.NavigateAsync(data.Path); }
            : () => _ = store.OpenFileWithShellAsync(data.Path);
        var actions = new Div
        {
            Class = (ClassValue)"preview-actions",
            Children =
            [
                Ui.IconTextButton("preview-open", UiIcons.ExternalLink, openLabel, _ => open(), "btn primary preview-open-btn", iconSize: "14px"),
                Ui.IconTextButton("preview-quicklook", UiIcons.Eye, "快速查看", _ => store.OpenQuickLook(), "btn preview-quick-btn", tooltip: "Quick Look (Space)", iconSize: "14px"),
                Ui.IconButton("preview-copy-path", UiIcons.Copy, "复制完整路径", _ => store.CopyPathToClipboard(data.Path), "icon-btn preview-copy-btn", size: "14px"),
            ],
        };
        return new Div { Class = (ClassValue)"preview-identity-wrap", Children = [identity, actions] };
    }

    static Node Meta(PreviewData data)
    {
        bool folder = data.Kind == PreviewKind.Folder;
        string typeName = FileClassifier.TypeName(data.FileKind, Path.GetExtension(data.Path), folder);
        string sizeText = folder
            ? (data.ChildCount == 0 ? "空文件夹" : $"{Formatting.Count(data.ChildCount)} 个直接子项")
            : Formatting.Size(data.Size);
        var meta = new Div { Class = (ClassValue)"preview-meta" };
        meta.Children.Add(new Text("信息") { Class = (ClassValue)"preview-meta-title" });
        meta.Children.Add(Ui.KV("类型", typeName));
        meta.Children.Add(Ui.KV(folder ? "内容" : "大小", sizeText));
        if (data.Kind == PreviewKind.Archive)
        {
            meta.Children.Add(Ui.KV("条目", $"{Formatting.Count(data.ArchiveEntryCount)} 个"));
            meta.Children.Add(Ui.KV("解压后", Formatting.Size(data.ArchiveTotalBytes)));
            meta.Children.Add(Ui.KV("压缩数据", Formatting.Size(data.ArchiveCompressedBytes)));
        }
        if (data.Modified != DateTime.MinValue) meta.Children.Add(Ui.KV("修改时间", Formatting.RelativeDate(data.Modified, DateTime.Now)));
        if (data.Created != DateTime.MinValue) meta.Children.Add(Ui.KV("创建时间", Formatting.FullDate(data.Created)));
        if (data.PixelWidth > 0 && data.PixelHeight > 0) meta.Children.Add(Ui.KV("尺寸", $"{data.PixelWidth} × {data.PixelHeight} 像素"));
        if (!string.IsNullOrEmpty(data.Message) && data.Kind is PreviewKind.Text or PreviewKind.Unsupported or PreviewKind.Folder or PreviewKind.Archive)
            meta.Children.Add(Ui.KV("说明", data.Message));
        meta.Children.Add(Ui.KV("位置", Path.GetDirectoryName(data.Path) ?? data.Path, "wrap mono small"));
        if (!string.IsNullOrEmpty(data.LinkTarget))
            meta.Children.Add(Ui.KV("链接目标", data.LinkTarget!, "wrap"));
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

        var children = new NodeList
        {
            new Div
            {
                Class = (ClassValue)"preview-head",
                Children =
                [
                    Ui.Glyph(UiIcons.Eye, "14px"),
                    new Text("预览") { Class = (ClassValue)"preview-head-title" },
                    new Text("PREVIEW") { Class = (ClassValue)"preview-head-tag" },
                    new Div { Class = (ClassValue)"flex-spacer" },
                    Ui.IconButton("preview-close", UiIcons.Close, "隐藏预览窗格", _ => store.TogglePreview(), "icon-btn preview-close", size: "14px"),
                ],
            },
        };

        if (selected.Count == 0)
        {
            children.Add(PreviewUi.EmptyState(UiIcons.Eye, "选择一个文件以预览", "单击文件即可预览图片、文本与元数据；按空格打开 Quick Look。"));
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
                    new Text($"已选择 {selected.Count} 项") { Class = (ClassValue)"preview-empty-title" },
                    names,
                    new Text("多选状态不显示单文件预览。") { Class = (ClassValue)"preview-empty-text" },
                ],
            });
        }
        else if (target.Loading || target.Data is null || !string.Equals(target.Data.Path, selected[0].Path, StringComparison.OrdinalIgnoreCase))
        {
            children.Add(PreviewUi.StateCard(UiIcons.Sparkles, "正在准备预览…", selected[0].DisplayName(store.ShowExtensions.Value), loading: true, id: "preview-loading"));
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
