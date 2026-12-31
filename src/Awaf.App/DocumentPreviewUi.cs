using System.Globalization;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Structured preview / Quick Look card for PDF metadata and Office OOXML summaries.</summary>
public static partial class PreviewUi
{
    static Node DocumentCard(PreviewData data, bool large)
    {
        DocumentSummary? doc = data.Document;
        if (doc is null)
            return DocumentFailureCard(data, Awaf.Core.Loc.T("文档"), Awaf.Core.Loc.T("未获取到文档信息。双击用默认应用打开。"), large);
        if (!doc.Succeeded)
            return DocumentFailureCard(data, doc.FormatLabel, string.IsNullOrWhiteSpace(doc.Message) ? Awaf.Core.Loc.T("文件已损坏或格式无效。") : doc.Message, large);

        string title = string.IsNullOrWhiteSpace(doc.Title) ? data.Name : doc.Title!;
        string kicker = doc.Format switch
        {
            DocumentFormat.Pdf => string.IsNullOrWhiteSpace(doc.PdfVersion) ? Awaf.Core.Loc.T("PDF 文档") : Awaf.Core.Loc.T($"PDF 文档 · {doc.PdfVersion}"),
            DocumentFormat.Docx => Awaf.Core.Loc.T("Word 文档"),
            DocumentFormat.Xlsx => Awaf.Core.Loc.T("Excel 工作簿"),
            DocumentFormat.Pptx => Awaf.Core.Loc.T("PowerPoint 演示文稿"),
            _ => doc.FormatLabel + Awaf.Core.Loc.T(" 文档"),
        };
        var card = new Div
        {
            Id = "preview-document-card",
            Class = (ClassValue)("preview-archive-card document-card" + (large ? " is-large" : "")),
        };

        var info = new Div
        {
            Class = (ClassValue)"preview-archive-info",
            Children =
            [
                new Text(title) { Class = (ClassValue)"preview-archive-title" },
                new Text(DocumentSubtitle(doc, data)) { Class = (ClassValue)"preview-archive-sub" },
            ],
        };
        info.Attributes["title"] = kicker + " · " + title;
        card.Children.Add(new Div
        {
            Id = "preview-document-head",
            Class = (ClassValue)"preview-archive-head",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)("preview-archive-icon tone-" + FileVisuals.Tone(data.FileKind)),
                    Children = [Ui.Glyph(data.FileKind == FileKind.Pdf ? UiIcons.FilePdf : UiIcons.ForKind(data.FileKind), "22px")],
                },
                info,
                new Div { Class = (ClassValue)"flex-spacer" },
                new Div
                {
                    Class = (ClassValue)"preview-archive-ratio",
                    Children = [new Text(kicker)],
                },
            ],
        });

        var meta = new Div { Id = "preview-document-meta", Class = (ClassValue)"preview-archive-list" };
        switch (doc.Format)
        {
            case DocumentFormat.Pdf:
                if (!string.IsNullOrWhiteSpace(doc.PdfVersion)) AddDocumentRow(meta, Awaf.Core.Loc.T("版本"), doc.PdfVersion!);
                AddDocumentRow(meta, Awaf.Core.Loc.T("页数"), doc.PageCount > 0 ? doc.PageCount.ToString(CultureInfo.InvariantCulture) : Awaf.Core.Loc.T("未检测到页面"));
                AddDocumentRow(meta, Awaf.Core.Loc.T("加密"), doc.Encrypted ? Awaf.Core.Loc.T("是（仅显示可读取的头信息）") : Awaf.Core.Loc.T("否"));
                if (!string.IsNullOrWhiteSpace(doc.Title)) AddDocumentRow(meta, Awaf.Core.Loc.T("标题"), doc.Title!);
                if (!string.IsNullOrWhiteSpace(doc.Author)) AddDocumentRow(meta, Awaf.Core.Loc.T("作者"), doc.Author!);
                if (!string.IsNullOrWhiteSpace(doc.Subject)) AddDocumentRow(meta, Awaf.Core.Loc.T("主题"), doc.Subject!);
                if (!string.IsNullOrWhiteSpace(doc.Keywords)) AddDocumentRow(meta, Awaf.Core.Loc.T("关键词"), doc.Keywords!);
                if (!string.IsNullOrWhiteSpace(doc.Creator)) AddDocumentRow(meta, Awaf.Core.Loc.T("创建工具"), doc.Creator!);
                if (!string.IsNullOrWhiteSpace(doc.Producer)) AddDocumentRow(meta, Awaf.Core.Loc.T("生成器"), doc.Producer!);
                if (!string.IsNullOrWhiteSpace(doc.Created)) AddDocumentRow(meta, Awaf.Core.Loc.T("创建时间"), doc.Created!);
                if (!string.IsNullOrWhiteSpace(doc.Modified)) AddDocumentRow(meta, Awaf.Core.Loc.T("修改时间"), doc.Modified!);
                if (meta.Children.Count == 0)
                    AddDocumentRow(meta, Awaf.Core.Loc.T("信息"), Awaf.Core.Loc.T("未找到可读取的元数据，文件可能不完整。"));
                break;

            case DocumentFormat.Docx:
                AddDocumentRow(meta, Awaf.Core.Loc.T("作者"), string.IsNullOrWhiteSpace(doc.Author) ? Awaf.Core.Loc.T("未知") : doc.Author!);
                if (doc.PageCount > 0) AddDocumentRow(meta, Awaf.Core.Loc.T("页数"), doc.PageCount.ToString(CultureInfo.InvariantCulture));
                if (doc.WordCount > 0) AddDocumentRow(meta, Awaf.Core.Loc.T("字数"), doc.WordCount.ToString(CultureInfo.InvariantCulture));
                if (!string.IsNullOrWhiteSpace(doc.Application)) AddDocumentRow(meta, Awaf.Core.Loc.T("应用"), doc.Application!);
                if (!string.IsNullOrWhiteSpace(doc.Created)) AddDocumentRow(meta, Awaf.Core.Loc.T("创建时间"), doc.Created!);
                if (!string.IsNullOrWhiteSpace(doc.Modified)) AddDocumentRow(meta, Awaf.Core.Loc.T("修改时间"), doc.Modified!);
                break;

            case DocumentFormat.Xlsx:
                AddDocumentRow(meta, Awaf.Core.Loc.T("作者"), string.IsNullOrWhiteSpace(doc.Author) ? Awaf.Core.Loc.T("未知") : doc.Author!);
                AddDocumentRow(meta, Awaf.Core.Loc.T("工作表"), doc.SheetNames.Count == 0 ? Awaf.Core.Loc.T("无") : string.Join("、", doc.SheetNames));
                if (!string.IsNullOrWhiteSpace(doc.Application)) AddDocumentRow(meta, Awaf.Core.Loc.T("应用"), doc.Application!);
                if (!string.IsNullOrWhiteSpace(doc.Created)) AddDocumentRow(meta, Awaf.Core.Loc.T("创建时间"), doc.Created!);
                break;

            case DocumentFormat.Pptx:
                AddDocumentRow(meta, Awaf.Core.Loc.T("作者"), string.IsNullOrWhiteSpace(doc.Author) ? Awaf.Core.Loc.T("未知") : doc.Author!);
                AddDocumentRow(meta, Awaf.Core.Loc.T("幻灯片"), doc.SlideCount.ToString(CultureInfo.InvariantCulture) + Awaf.Core.Loc.T(" 张"));
                if (!string.IsNullOrWhiteSpace(doc.Application)) AddDocumentRow(meta, Awaf.Core.Loc.T("应用"), doc.Application!);
                if (!string.IsNullOrWhiteSpace(doc.Created)) AddDocumentRow(meta, Awaf.Core.Loc.T("创建时间"), doc.Created!);
                break;
        }
        if (meta.Children.Count > 0) card.Children.Add(meta);

        var lines = new Div { Id = "preview-document-lines", Class = (ClassValue)"preview-archive-list" };
        int visibleLines = large ? 24 : 8;
        int shown = 0;
        string? linesNote = null;
        if (doc.Format == DocumentFormat.Docx)
        {
            if (doc.Paragraphs.Count == 0)
            {
                AddDocumentLine(lines, Awaf.Core.Loc.T("未提取到可预览的正文文本。"));
            }
            else
            {
                foreach (string paragraph in doc.Paragraphs)
                {
                    if (shown >= visibleLines) { linesNote = Awaf.Core.Loc.T($"仅显示前 {shown} 段，共 {doc.Paragraphs.Count} 段 · 按空格用 Quick Look 查看前 {Math.Min(24, doc.Paragraphs.Count)} 段"); break; }
                    AddDocumentLine(lines, paragraph);
                    shown++;
                }
            }
        }
        else if (doc.Format == DocumentFormat.Xlsx && doc.Sheets.Count > 0)
        {
            var sheet = doc.Sheets[0];
            if (sheet.Rows.Count == 0)
            {
                AddDocumentLine(lines, Awaf.Core.Loc.T($"工作表“{sheet.Name}”没有可预览的行（可能为空或内容已超过上限）。"));
            }
            else
            {
                foreach (var row in sheet.Rows)
                {
                    if (shown >= visibleLines) break;
                    string text = string.Join("  |  ", row);
                    AddDocumentLine(lines, string.IsNullOrWhiteSpace(text) ? Awaf.Core.Loc.T("（空行）") : text);
                    shown++;
                }
                if (sheet.Rows.Count > shown) linesNote = Awaf.Core.Loc.T($"仅显示前 {shown} 行，共 {sheet.Rows.Count} 行预览");
            }
        }
        else if (doc.Format == DocumentFormat.Pptx && doc.SlideTitles.Count > 0)
        {
            for (int i = 0; i < doc.SlideTitles.Count; i++)
            {
                if (shown >= visibleLines) break;
                AddDocumentLine(lines, $"{i + 1}. {doc.SlideTitles[i]}");
                shown++;
            }
            if (doc.SlideCount > shown) linesNote = Awaf.Core.Loc.T($"仅列出前 {shown} 张幻灯片标题，共 {doc.SlideCount} 张");
        }
        if (lines.Children.Count > 0) card.Children.Add(lines);

        string? note = !string.IsNullOrWhiteSpace(doc.Message) ? doc.Message : linesNote;
        if (!string.IsNullOrWhiteSpace(note))
        {
            card.Children.Add(new Div
            {
                Id = "preview-document-message",
                Class = (ClassValue)"preview-archive-more",
                Children = [Ui.Glyph(UiIcons.Ellipsis, "12px"), new Text(note) { Class = (ClassValue)"preview-archive-more-text" }],
            });
        }
        return card;
    }

    static Node DocumentFailureCard(PreviewData data, string formatLabel, string message, bool large)
    {
        var card = new Div
        {
            Id = "preview-document-card",
            Class = (ClassValue)("preview-archive-card document-card" + (large ? " is-large" : "")),
        };
        card.Children.Add(new Div
        {
            Id = "preview-document-head",
            Class = (ClassValue)"preview-archive-head",
            Children =
            [
                new Div { Class = (ClassValue)("preview-archive-icon tone-" + FileVisuals.Tone(data.FileKind)), Children = [Ui.Glyph(data.FileKind == FileKind.Pdf ? UiIcons.FilePdf : UiIcons.FileText, "22px")] },
                new Div
                {
                    Class = (ClassValue)"preview-archive-info",
                    Children =
                    [
                        new Text(Awaf.Core.Loc.T($"无法读取 {formatLabel} 文档")) { Class = (ClassValue)"preview-archive-title" },
                        new Text(data.Name) { Class = (ClassValue)"preview-archive-sub" },
                    ],
                },
                new Div { Class = (ClassValue)"flex-spacer" },
            ],
        });
        card.Children.Add(new Div
        {
            Id = "preview-document-message",
            Class = (ClassValue)"preview-archive-empty",
            Children = [Ui.Glyph(UiIcons.Alert, "22px"), new Text(message) { Class = (ClassValue)"preview-archive-empty-text" }],
        });
        return card;
    }

    static string DocumentSubtitle(DocumentSummary doc, PreviewData data)
    {
        var pieces = new List<string>();
        switch (doc.Format)
        {
            case DocumentFormat.Pdf:
                if (doc.PageCount > 0) pieces.Add(Awaf.Core.Loc.T($"{doc.PageCount} 页"));
                if (doc.Encrypted) pieces.Add(Awaf.Core.Loc.T("已加密"));
                break;
            case DocumentFormat.Docx:
                if (doc.Paragraphs.Count > 0) pieces.Add(Awaf.Core.Loc.T($"{doc.Paragraphs.Count} 段预览"));
                if (doc.WordCount > 0) pieces.Add(Awaf.Core.Loc.T($"{doc.WordCount} 字"));
                break;
            case DocumentFormat.Xlsx:
                pieces.Add(Awaf.Core.Loc.T($"{doc.SheetNames.Count} 个工作表"));
                break;
            case DocumentFormat.Pptx:
                pieces.Add(Awaf.Core.Loc.T($"{doc.SlideCount} 张幻灯片"));
                break;
        }
        if (data.Size > 0) pieces.Add(Formatting.Size(data.Size));
        return pieces.Count == 0 ? doc.FormatLabel : string.Join(" · ", pieces);
    }

    static void AddDocumentRow(Div parent, string key, string value)
    {
        var row = new Div
        {
            Class = (ClassValue)"archive-row",
            Children =
            [
                new Text(key) { Class = (ClassValue)"archive-size" },
                new Div { Class = (ClassValue)"flex-spacer" },
                new Text(value)
                {
                    Class = (ClassValue)"archive-name",
                    Style = "flex:0 1 auto; max-width:72%; text-align:right;",
                },
            ],
        };
        row.Attributes["title"] = key + "：" + value;
        parent.Children.Add(row);
    }

    static void AddDocumentLine(Div parent, string text)
    {
        var row = new Div
        {
            Class = (ClassValue)"archive-row",
            Children =
            [
                new Text(text)
                {
                    Class = (ClassValue)"archive-name",
                    Style = "flex:1; min-width:0;",
                },
            ],
        };
        row.Attributes["title"] = text;
        parent.Children.Add(row);
    }
}
