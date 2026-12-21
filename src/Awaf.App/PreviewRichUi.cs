using System.Globalization;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public static partial class PreviewUi
{
    const int MarkdownPaneBlocks = 24;
    const int MarkdownQuickBlocks = 360;
    const int CodePaneLines = 26;
    const int CodeQuickLines = 600;
    const int CodeFencePaneLines = 32;
    const int CodeFenceQuickLines = 160;

    static Node BuildTextHero(PreviewData data, bool large)
    {
        string ext = Path.GetExtension(data.Path).ToLowerInvariant();
        bool markdown = data.FileKind == FileKind.Markdown || ext is ".md" or ".markdown" or ".mdx";
        if (markdown) return BuildMarkdownCard(data, large);

        var language = SyntaxHighlighter.DetectLanguage(data.Path);
        if (language != CodeLanguage.Plain) return BuildCodeCard(data, large, language);

        return BuildPlainTextCard(data, large);
    }

    static Node BuildPlainTextCard(PreviewData data, bool large)
    {
        string kindLabel = data.FileKind switch
        {
            FileKind.Code => "源代码",
            FileKind.Config => "配置文本",
            _ => "文本",
        };
        var card = TextCardShell(kindLabel, data.LineCount, large, "preview-text-card");
        string text = (data.Text ?? "").Replace("\t", "  ");
        bool clipped = false;
        if (!large) text = TakeLines(text, 26, out clipped);
        card.Children.Add(new Div
        {
            Class = (ClassValue)"preview-code-wrap",
            Children = [new Text(text) { Class = (ClassValue)"preview-code" }],
        });
        if (clipped) card.Children.Add(ClipNote("内容较长 · 按空格打开 Quick Look"));
        return card;
    }

    static Div TextCardShell(string label, int lineCount, bool large, string rootClass, string? extraClass = null)
    {
        var card = new Div
        {
            Class = (ClassValue)(rootClass + (large ? " is-large" : "") + (string.IsNullOrEmpty(extraClass) ? "" : " " + extraClass)),
        };
        card.Children.Add(new Div
        {
            Class = (ClassValue)"preview-text-head",
            Children =
            [
                new Div { Class = (ClassValue)"preview-text-dot" },
                new Text(label) { Class = (ClassValue)"preview-text-label" },
                new Div { Class = (ClassValue)"flex-spacer" },
                new Text($"{Formatting.Count(lineCount)} 行") { Class = (ClassValue)"preview-text-lines" },
            ],
        });
        return card;
    }

    static Node ClipNote(string text) => new Div
    {
        Class = (ClassValue)"preview-text-fade",
        Children = [new Text(text) { Class = (ClassValue)"preview-text-more" }],
    };

    // ---- Syntax highlighted code ---------------------------------------------------------------------

    static Node BuildCodeCard(PreviewData data, bool large, CodeLanguage language)
    {
        var card = TextCardShell($"{SyntaxHighlighter.Label(language)} · 语法高亮", data.LineCount, large, "preview-text-card", "hl-card");
        var lines = SyntaxHighlighter.HighlightLanguage(data.Text ?? "", language);
        int limit = large ? CodeQuickLines : CodePaneLines;
        int shown = Math.Min(lines.Count, limit);
        var wrap = new Div { Class = (ClassValue)"preview-code-wrap hl-wrap" };
        var view = new Div { Class = (ClassValue)"code-view" };
        AppendCodeLines(view, lines, shown);
        wrap.Children.Add(view);
        card.Children.Add(wrap);
        if (lines.Count > shown)
            card.Children.Add(ClipNote(large
                ? $"内容较长，仅高亮前 {CodeQuickLines} 行 · 按 Enter 用默认应用打开完整文件"
                : $"内容较长 · 按空格打开 Quick Look 查看前 {CodeQuickLines} 行高亮"));
        else if (!large && data.Truncated)
            card.Children.Add(ClipNote("仅预览文件开头内容 · 按 Enter 用默认应用打开完整文件"));
        return card;
    }

    static void AppendCodeLines(Div view, IReadOnlyList<HighlightedLine> lines, int count)
    {
        if (count <= 0)
        {
            view.Children.Add(new Div
            {
                Class = (ClassValue)"code-line",
                Children =
                [
                    new Text("1") { Class = (ClassValue)"code-ln" },
                    new Div { Class = (ClassValue)"code-src", Children = [new Text(" ") { Class = (ClassValue)"tok" }] },
                ],
            });
            return;
        }
        for (int i = 0; i < count; i++)
        {
            var line = lines[i];
            var src = new Div { Class = (ClassValue)"code-src" };
            if (line.Tokens.Count == 0)
                src.Children.Add(new Span(" ") { Class = (ClassValue)"tok" });
            else
                foreach (var token in line.Tokens)
                    src.Children.Add(new Span(token.Text == "" ? " " : token.Text) { Class = (ClassValue)("tok " + TokenClass(token.Kind)) });
            view.Children.Add(new Div
            {
                Class = (ClassValue)"code-line",
                Children =
                [
                    new Text(line.Number.ToString(CultureInfo.InvariantCulture)) { Class = (ClassValue)"code-ln" },
                    src,
                ],
            });
        }
    }

    static string TokenClass(CodeTokenKind kind) => kind switch
    {
        CodeTokenKind.Keyword => "tok-keyword",
        CodeTokenKind.Type => "tok-type",
        CodeTokenKind.Str => "tok-string",
        CodeTokenKind.Comment => "tok-comment",
        CodeTokenKind.Number => "tok-number",
        CodeTokenKind.Property => "tok-property",
        CodeTokenKind.Function => "tok-function",
        CodeTokenKind.Operator => "tok-operator",
        _ => "tok-plain",
    };

    // ---- Rich Markdown --------------------------------------------------------------------------------

    static Node BuildMarkdownCard(PreviewData data, bool large)
    {
        var doc = MarkdownDocument.Parse(data.Text ?? "");
        var card = TextCardShell("Markdown 预览", data.LineCount, large, "preview-text-card", "md-card");
        var body = new Div { Class = (ClassValue)"preview-md" };
        int limit = large ? MarkdownQuickBlocks : MarkdownPaneBlocks;
        int shown = 0;
        if (doc.IsEmpty)
        {
            body.Children.Add(new Div
            {
                Class = (ClassValue)"preview-md-empty",
                Children = [new Text("（空 Markdown 文档）") { Class = (ClassValue)"preview-md-empty-text" }],
            });
        }
        else
        {
            foreach (var block in doc.Blocks)
            {
                if (shown++ >= limit) break;
                body.Children.Add(RenderMarkdownBlock(block, large));
            }
        }
        card.Children.Add(body);
        if (doc.Blocks.Count > limit || data.Truncated)
            card.Children.Add(ClipNote(large
                ? "内容较长，仅渲染开头部分 · 按 Enter 用默认应用打开完整文件"
                : "内容较长 · 按空格打开 Quick Look 查看完整排版"));
        return card;
    }

    static Node RenderMarkdownBlock(MarkdownBlock block, bool large)
    {
        switch (block.Kind)
        {
            case MarkdownBlockKind.Heading:
            {
                int level = Math.Clamp(block.Level, 1, 6);
                var head = new Div { Class = (ClassValue)($"preview-md-h md-h{level}") };
                AppendInline(head, block.Inlines);
                return head;
            }
            case MarkdownBlockKind.Paragraph:
            {
                var p = new Div { Class = (ClassValue)"preview-md-p" };
                AppendInline(p, block.Inlines);
                return p;
            }
            case MarkdownBlockKind.Quote:
            {
                var quote = new Div { Class = (ClassValue)"preview-md-quote" };
                AppendInline(quote, block.Inlines);
                return quote;
            }
            case MarkdownBlockKind.ListItem:
            {
                string marker = block.Task ? (block.Checked ? "☑" : "☐")
                    : block.Ordered ? block.Number.ToString(CultureInfo.InvariantCulture) + "."
                    : "•";
                var row = new Div
                {
                    Class = (ClassValue)("preview-md-li" + (block.Task ? " is-task" : "") + (block.Task && block.Checked ? " is-checked" : "")),
                    Style = block.Indent > 0 ? $"margin-left:{block.Indent * 14}px;" : "",
                };
                row.Children.Add(new Div { Class = (ClassValue)"preview-md-marker", Children = [new Text(marker) { Class = (ClassValue)"preview-md-marker-text" }] });
                var text = new Div { Class = (ClassValue)"preview-md-li-body" };
                AppendInline(text, block.Inlines);
                row.Children.Add(text);
                return row;
            }
            case MarkdownBlockKind.Rule:
                return new Div { Class = (ClassValue)"preview-md-rule" };
            case MarkdownBlockKind.Code:
            {
                string code = block.Code ?? "";
                string? lang = string.IsNullOrWhiteSpace(block.Language) ? null : block.Language!.Trim();
                var pre = new Div { Class = (ClassValue)("preview-md-pre" + (lang is null ? "" : " has-lang")) };
                if (lang is not null)
                {
                    var language = SyntaxHighlighter.DetectLanguage("", lang);
                    pre.Children.Add(new Div
                    {
                        Class = (ClassValue)"preview-md-code-head",
                        Children =
                        [
                            new Text(SyntaxHighlighter.Label(language)) { Class = (ClassValue)"preview-md-code-lang" },
                            new Div { Class = (ClassValue)"flex-spacer" },
                            new Text("代码块") { Class = (ClassValue)"preview-md-code-tag" },
                        ],
                    });
                }
                var lines = SyntaxHighlighter.Highlight(code, "", lang);
                int limit = large ? CodeFenceQuickLines : CodeFencePaneLines;
                int shown = Math.Min(lines.Count, limit);
                var view = new Div { Class = (ClassValue)"code-view is-fence" };
                AppendCodeLines(view, lines, shown);
                pre.Children.Add(view);
                if (lines.Count > shown)
                    pre.Children.Add(new Div
                    {
                        Class = (ClassValue)"preview-md-code-more",
                        Children = [new Text(large ? "代码块较长，仅高亮开头部分" : "代码块较长 · 按空格在 Quick Look 中查看更多") { Class = (ClassValue)"preview-md-code-more-text" }],
                    });
                return pre;
            }
            case MarkdownBlockKind.TableHeader:
            case MarkdownBlockKind.TableRow:
            {
                bool header = block.Kind == MarkdownBlockKind.TableHeader;
                var row = new Div { Class = (ClassValue)("preview-md-tr" + (header ? " is-head" : "")) };
                if (block.Cells is not null)
                {
                    foreach (var cell in block.Cells)
                    {
                        var td = new Div { Class = (ClassValue)"preview-md-td" };
                        AppendInline(td, cell);
                        row.Children.Add(td);
                    }
                }
                return row;
            }
            default:
                return new Div();
        }
    }

    static void AppendInline(Div container, IReadOnlyList<MarkdownInline> spans)
    {
        if (spans.Count == 0)
        {
            container.Children.Add(new Text(" ") { Class = (ClassValue)"md-run" });
            return;
        }
        foreach (var span in spans)
        {
            string cls = "md-run" + span.Style switch
            {
                MarkdownInlineStyle.Bold => " md-bold",
                MarkdownInlineStyle.Italic => " md-italic",
                MarkdownInlineStyle.BoldItalic => " md-bold md-italic",
                MarkdownInlineStyle.Code => " md-code",
                MarkdownInlineStyle.Strike => " md-strike",
                MarkdownInlineStyle.Link => " md-link",
                _ => "",
            };
            var node = new Span(span.Text) { Class = (ClassValue)cls };
            if (!string.IsNullOrEmpty(span.Href)) node.Attributes["title"] = span.Href;
            container.Children.Add(node);
        }
    }
}
