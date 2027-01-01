using System.Text;

namespace Awaf.Core;

public enum MarkdownInlineStyle { Plain, Bold, Italic, BoldItalic, Code, Strike, Link }

public sealed record MarkdownInline(string Text, MarkdownInlineStyle Style = MarkdownInlineStyle.Plain, string? Href = null);

public enum MarkdownBlockKind { Heading, Paragraph, Code, Quote, ListItem, Rule, TableHeader, TableRow }

public sealed record MarkdownBlock(
    MarkdownBlockKind Kind,
    IReadOnlyList<MarkdownInline> Inlines,
    int Level = 0,
    int Indent = 0,
    bool Ordered = false,
    int Number = 0,
    bool Task = false,
    bool Checked = false,
    string? Language = null,
    string? Code = null,
    IReadOnlyList<IReadOnlyList<MarkdownInline>>? Cells = null)
{
    public static readonly IReadOnlyList<MarkdownInline> NoInlines = [];
}

/// <summary>
/// Dependency-free, bounded Markdown parser for preview rendering. It covers headings, paragraphs, fenced code blocks
/// (with a language hint), blockquotes, ordered / unordered / task lists, tables, horizontal rules and common inline
/// styles (bold, italic, bold-italic, strikethrough, inline code, links and images). It never executes HTML; raw tags
/// are shown as plain text.
/// </summary>
public sealed class MarkdownDocument
{
    public IReadOnlyList<MarkdownBlock> Blocks { get; }
    public string Text { get; }

    MarkdownDocument(IReadOnlyList<MarkdownBlock> blocks, string text)
    {
        Blocks = blocks;
        Text = text;
    }

    public bool IsEmpty => Blocks.Count == 0;

    public static MarkdownDocument Parse(string? text)
    {
        string normalized = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        var blocks = new List<MarkdownBlock>();
        string[] lines = normalized.Split('\n');
        int i = 0;
        while (i < lines.Length)
        {
            string line = lines[i];

            // Fenced code block (``` or ~~~, 3+ characters).
            if (TryFence(line, out char fenceChar, out int fenceLength, out string fenceInfo))
            {
                var code = new List<string>();
                i++;
                while (i < lines.Length)
                {
                    if (IsClosingFence(lines[i], fenceChar, fenceLength)) { i++; break; }
                    code.Add(lines[i]);
                    i++;
                }
                string lang = fenceInfo.Trim();
                int cut = lang.IndexOfAny([' ', '\t', '{', ',']);
                if (cut > 0) lang = lang[..cut];
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Code, MarkdownBlock.NoInlines,
                    Language: lang, Code: string.Join("\n", code)));
                continue;
            }

            if (string.IsNullOrWhiteSpace(line)) { i++; continue; }

            int indent = LeadingSpaces(line);
            string trimmed = line.Trim();

            // ATX heading.
            if (indent <= 3 && trimmed.StartsWith('#'))
            {
                int level = 0;
                while (level < trimmed.Length && trimmed[level] == '#') level++;
                if (level is >= 1 and <= 6 && (level == trimmed.Length || trimmed[level] is ' ' or '\t'))
                {
                    string content = trimmed[level..].Trim().TrimEnd('#').TrimEnd();
                    blocks.Add(new MarkdownBlock(MarkdownBlockKind.Heading, ParseInline(content), Level: level));
                    i++;
                    continue;
                }
            }

            // Horizontal rule.
            if (indent <= 3 && IsRule(trimmed))
            {
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Rule, MarkdownBlock.NoInlines));
                i++;
                continue;
            }

            // Blockquote: consecutive ">" lines merge into one quote with soft line breaks.
            if (indent <= 3 && trimmed.StartsWith('>'))
            {
                var quote = new List<string>();
                while (i < lines.Length)
                {
                    string q = lines[i].TrimStart();
                    if (!q.StartsWith('>')) break;
                    q = q[1..];
                    if (q.StartsWith(' ')) q = q[1..];
                    quote.Add(q.TrimEnd());
                    i++;
                }
                string joined = string.Join("\n", quote).Trim();
                if (joined.Length > 0)
                    blocks.Add(new MarkdownBlock(MarkdownBlockKind.Quote, ParseInline(joined)));
                continue;
            }

            // Table: header row followed by a separator row.
            if (line.Contains('|') && i + 1 < lines.Length && IsTableSeparator(lines[i + 1]) && SplitTableRow(line).Count > 0)
            {
                var header = SplitTableRow(line);
                int columns = header.Count;
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.TableHeader, MarkdownBlock.NoInlines,
                    Cells: header.Select(c => ParseInline(c)).ToArray()));
                i += 2;
                while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]) && lines[i].Contains('|'))
                {
                    var cells = NormalizeCells(SplitTableRow(lines[i]), columns);
                    blocks.Add(new MarkdownBlock(MarkdownBlockKind.TableRow, MarkdownBlock.NoInlines,
                        Cells: cells.Select(c => ParseInline(c)).ToArray()));
                    i++;
                }
                continue;
            }

            // List item (-, *, +, 1. or 1)).
            if (TryListItem(line, out int listIndent, out bool ordered, out int number, out int markerLength))
            {
                string content = line[(indent + markerLength)..];
                var parts = new List<string> { content.TrimEnd() };
                int j = i + 1;
                while (j < lines.Length)
                {
                    string next = lines[j];
                    if (string.IsNullOrWhiteSpace(next)) break;
                    if (LeadingSpaces(next) < indent + 2) break;
                    if (TryListItem(next, out _, out _, out _, out _)) break;
                    parts.Add(next.Trim());
                    j++;
                }
                string itemText = string.Join("\n", parts).Trim();
                bool task = false, isChecked = false;
                if (itemText.Length >= 3 && itemText[0] == '[' && itemText[2] == ']' &&
                    itemText[1] is ' ' or 'x' or 'X')
                {
                    task = true;
                    isChecked = itemText[1] is 'x' or 'X';
                    itemText = itemText.Length > 3 ? itemText[3..].TrimStart() : "";
                }
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.ListItem, ParseInline(itemText),
                    Indent: Math.Clamp(listIndent, 0, 6), Ordered: ordered, Number: number,
                    Task: task, Checked: isChecked));
                i = j;
                continue;
            }

            // Paragraph: collect until a blank line or the start of another block.
            var paragraph = new List<string> { line.Trim() };
            i++;
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]) && !StartsBlock(lines, i))
            {
                paragraph.Add(lines[i].Trim());
                i++;
            }
            blocks.Add(new MarkdownBlock(MarkdownBlockKind.Paragraph, ParseInline(string.Join("\n", paragraph))));
        }
        return new MarkdownDocument(blocks, normalized);
    }

    static bool StartsBlock(string[] lines, int index)
    {
        string line = lines[index];
        string trimmed = line.TrimStart();
        int indent = LeadingSpaces(line);
        if (TryFence(line, out _, out _, out _)) return true;
        if (trimmed.StartsWith('>') && indent <= 3) return true;
        if (indent <= 3 && trimmed.StartsWith('#'))
        {
            int level = 0;
            while (level < trimmed.Length && trimmed[level] == '#') level++;
            if (level is >= 1 and <= 6 && (level == trimmed.Length || trimmed[level] is ' ' or '\t')) return true;
        }
        if (indent <= 3 && IsRule(trimmed)) return true;
        if (TryListItem(line, out _, out _, out _, out _)) return true;
        if (line.Contains('|') && index + 1 < lines.Length && IsTableSeparator(lines[index + 1])) return true;
        return false;
    }

    static int LeadingSpaces(string line)
    {
        int n = 0;
        while (n < line.Length && line[n] == ' ') n++;
        return n;
    }

    static bool TryFence(string line, out char fenceChar, out int fenceLength, out string info)
    {
        fenceChar = '\0'; fenceLength = 0; info = "";
        string trimmed = line.TrimStart();
        if (LeadingSpaces(line) > 3 || trimmed.Length < 3) return false;
        char c = trimmed[0];
        if (c is not ('`' or '~')) return false;
        int n = 0;
        while (n < trimmed.Length && trimmed[n] == c) n++;
        if (n < 3) return false;
        if (c == '`' && trimmed[n..].Contains('`')) return false;
        fenceChar = c;
        fenceLength = n;
        info = trimmed[n..].Trim();
        return true;
    }

    static bool IsClosingFence(string line, char fenceChar, int fenceLength)
    {
        string trimmed = line.Trim();
        if (trimmed.Length < fenceLength) return false;
        for (int i = 0; i < trimmed.Length; i++)
            if (trimmed[i] != fenceChar) return false;
        return true;
    }

    static bool IsRule(string trimmed)
    {
        if (trimmed.Length < 3) return false;
        char c = trimmed[0];
        if (c is not ('-' or '*' or '_')) return false;
        int count = 0;
        foreach (char ch in trimmed)
        {
            if (ch == c) count++;
            else if (ch is not (' ' or '\t')) return false;
        }
        return count >= 3;
    }

    static bool TryListItem(string line, out int listIndent, out bool ordered, out int number, out int markerLength)
    {
        listIndent = 0; ordered = false; number = 0; markerLength = 0;
        int indent = LeadingSpaces(line);
        if (indent > 16 || indent + 2 > line.Length) return false;
        char c = line[indent];
        if (c is '-' or '*' or '+')
        {
            if (indent + 1 >= line.Length || line[indent + 1] is not (' ' or '\t')) return false;
            listIndent = indent / 2;
            markerLength = 1;
            return true;
        }
        if (char.IsDigit(c))
        {
            int p = indent;
            while (p < line.Length && char.IsDigit(line[p]) && p - indent < 6) p++;
            if (p > indent && p + 1 < line.Length && line[p] is '.' or ')' && line[p + 1] is ' ' or '\t')
            {
                if (!int.TryParse(line.AsSpan(indent, p - indent), out number)) number = 1;
                listIndent = indent / 2;
                ordered = true;
                markerLength = p - indent + 1;
                return true;
            }
        }
        return false;
    }

    static bool IsTableSeparator(string line)
    {
        string trimmed = line.Trim();
        if (!trimmed.Contains('-')) return false;
        foreach (string cell in SplitTableRow(trimmed))
        {
            string c = cell.Trim();
            if (c.Length == 0) return false;
            if (c.StartsWith(':')) c = c[1..];
            if (c.EndsWith(':')) c = c[..^1];
            if (c.Length == 0) return false;
            foreach (char ch in c) if (ch != '-') return false;
        }
        return true;
    }

    static List<string> SplitTableRow(string line)
    {
        string s = line.Trim();
        if (s.StartsWith('|')) s = s[1..];
        if (s.EndsWith('|') && !s.EndsWith("\\|", StringComparison.Ordinal)) s = s[..^1];
        var cells = new List<string>();
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] == '|') { sb.Append('|'); i++; continue; }
            if (s[i] == '|') { cells.Add(sb.ToString().Trim()); sb.Clear(); continue; }
            sb.Append(s[i]);
        }
        cells.Add(sb.ToString().Trim());
        return cells;
    }

    static List<string> NormalizeCells(List<string> cells, int columns)
    {
        while (cells.Count < columns) cells.Add("");
        if (cells.Count > columns) cells.RemoveRange(columns, cells.Count - columns);
        return cells;
    }

    public static IReadOnlyList<MarkdownInline> ParseInline(string? text)
    {
        var result = new List<MarkdownInline>();
        string s = text ?? "";
        ParseInlineCore(s, result);
        return Merge(result);
    }

    static void ParseInlineCore(string s, List<MarkdownInline> output)
    {
        var plain = new StringBuilder();
        void Flush()
        {
            if (plain.Length == 0) return;
            Append(output, new MarkdownInline(plain.ToString()));
            plain.Clear();
        }

        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];

            // Backslash escapes.
            if (c == '\\' && i + 1 < s.Length && IsEscapable(s[i + 1]))
            {
                plain.Append(s[i + 1]);
                i += 2;
                continue;
            }

            // Inline code span.
            if (c == '`')
            {
                int run = 1;
                while (i + run < s.Length && s[i + run] == '`') run++;
                int close = FindBacktickClose(s, i + run, run);
                if (close >= 0)
                {
                    Flush();
                    string code = s[(i + run)..close].Replace('\n', ' ');
                    if (code.Length >= 2 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0)
                        code = code[1..^1];
                    Append(output, new MarkdownInline(code, MarkdownInlineStyle.Code));
                    i = close + run;
                    continue;
                }
                plain.Append(s, i, run);
                i += run;
                continue;
            }

            // Image: ![alt](url)
            if (c == '!' && i + 1 < s.Length && s[i + 1] == '[')
            {
                if (TryReadLink(s, i + 1, out string alt, out string url, out int end))
                {
                    Flush();
                    Append(output, new MarkdownInline(Awaf.Core.Loc.T("[图片：") + (alt.Length > 0 ? alt : url) + "]", MarkdownInlineStyle.Plain, null));
                    i = end;
                    continue;
                }
            }

            // Link: [label](url)
            if (c == '[' && TryReadLink(s, i, out string label, out string href, out int linkEnd))
            {
                Flush();
                var inner = new List<MarkdownInline>();
                ParseInlineCore(label, inner);
                foreach (var span in Merge(inner))
                {
                    var style = span.Style == MarkdownInlineStyle.Plain ? MarkdownInlineStyle.Link : span.Style;
                    Append(output, span with { Style = style, Href = href });
                }
                i = linkEnd;
                continue;
            }

            // Autolink: <https://example.com>
            if (c == '<')
            {
                int gt = s.IndexOf('>', i + 1);
                if (gt > i + 1)
                {
                    string inner = s[(i + 1)..gt];
                    if (inner.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                        inner.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        inner.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                    {
                        Flush();
                        Append(output, new MarkdownInline(inner, MarkdownInlineStyle.Link, inner));
                        i = gt + 1;
                        continue;
                    }
                }
            }

            // Bold (** or __), italic (* or _), strikethrough (~~), and bold-italic (*** / ___).
            if (c is '*' or '_' or '~')
            {
                int run = 1;
                while (i + run < s.Length && s[i + run] == c) run++;
                if (c == '~' && run < 2) { plain.Append(c); i++; continue; }
                if (c != '~' && run >= 3)
                {
                    string triple = new(c, 3);
                    int closeTriple = FindDelimiterClose(s, i + 3, triple, c == '_');
                    if (closeTriple >= 0)
                    {
                        string inner = s[(i + 3)..closeTriple];
                        if (inner.Length > 0 && !string.IsNullOrWhiteSpace(inner))
                        {
                            Flush();
                            var nested = new List<MarkdownInline>();
                            ParseInlineCore(inner, nested);
                            foreach (var span in Merge(nested))
                                Append(output, ApplyStyle(ApplyStyle(span, MarkdownInlineStyle.Bold), MarkdownInlineStyle.Italic));
                            i = closeTriple + 3;
                            continue;
                        }
                    }
                }
                int width = c == '~' ? 2 : (run >= 2 ? 2 : 1);
                string marker = new(c, width);
                int close = FindDelimiterClose(s, i + width, marker, c == '_');
                if (close >= 0)
                {
                    string inner = s[(i + width)..close];
                    if (inner.Length > 0 && !string.IsNullOrWhiteSpace(inner))
                    {
                        Flush();
                        var nested = new List<MarkdownInline>();
                        ParseInlineCore(inner, nested);
                        var style = c == '~' ? MarkdownInlineStyle.Strike
                            : width == 2 ? MarkdownInlineStyle.Bold
                            : MarkdownInlineStyle.Italic;
                        foreach (var span in Merge(nested))
                            Append(output, ApplyStyle(span, style));
                        i = close + width;
                        continue;
                    }
                }
                plain.Append(s, i, width);
                i += width;
                continue;
            }

            plain.Append(c);
            i++;
        }
        Flush();
    }

    static MarkdownInline ApplyStyle(MarkdownInline span, MarkdownInlineStyle style)
    {
        if (span.Style == MarkdownInlineStyle.Code) return span;
        if (style == MarkdownInlineStyle.Bold)
            return span.Style switch
            {
                MarkdownInlineStyle.Plain => span with { Style = MarkdownInlineStyle.Bold },
                MarkdownInlineStyle.Italic => span with { Style = MarkdownInlineStyle.BoldItalic },
                _ => span,
            };
        if (style == MarkdownInlineStyle.Italic)
            return span.Style switch
            {
                MarkdownInlineStyle.Plain => span with { Style = MarkdownInlineStyle.Italic },
                MarkdownInlineStyle.Bold => span with { Style = MarkdownInlineStyle.BoldItalic },
                _ => span,
            };
        if (style == MarkdownInlineStyle.Strike)
            return span.Style == MarkdownInlineStyle.Plain ? span with { Style = MarkdownInlineStyle.Strike } : span;
        return span;
    }

    static int FindBacktickClose(string s, int start, int run)
    {
        int i = start;
        while (i < s.Length)
        {
            if (s[i] != '`') { i++; continue; }
            int n = 1;
            while (i + n < s.Length && s[i + n] == '`') n++;
            if (n == run) return i;
            i += n;
        }
        return -1;
    }

    static int FindDelimiterClose(string s, int start, string marker, bool underscore)
    {
        int i = start;
        while (i + marker.Length <= s.Length)
        {
            if (string.CompareOrdinal(s, i, marker, 0, marker.Length) != 0) { i++; continue; }
            if (marker.Length == 1)
            {
                // Single * or _: closing delimiter must follow non-space content and not be doubled.
                if (i == start || char.IsWhiteSpace(s[i - 1])) { i++; continue; }
                if (i + 1 < s.Length && s[i + 1] == marker[0]) { i += 2; continue; }
                if (underscore)
                {
                    bool before = i > 0 && (char.IsLetterOrDigit(s[i - 1]) || s[i - 1] == '_');
                    bool after = i + 1 < s.Length && (char.IsLetterOrDigit(s[i + 1]) || s[i + 1] == '_');
                    // Underscore emphasis cannot end inside a word (e.g. snake_case_name).
                    if (before && after) { i++; continue; }
                }
                return i;
            }
            if (i + marker.Length < s.Length && s[i + marker.Length] == marker[0]) { i += marker.Length; continue; }
            // Do not close on an empty marker (e.g. ****).
            if (i == start) { i++; continue; }
            return i;
        }
        return -1;
    }

    static bool TryReadLink(string s, int start, out string label, out string url, out int end)
    {
        label = ""; url = ""; end = start;
        if (start >= s.Length || s[start] != '[') return false;
        int depth = 0;
        int close = -1;
        for (int i = start; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length) { i++; continue; }
            if (s[i] == '[') depth++;
            else if (s[i] == ']')
            {
                depth--;
                if (depth == 0) { close = i; break; }
            }
        }
        if (close < 0 || close + 1 >= s.Length || s[close + 1] != '(') return false;
        int paren = 0;
        int urlEnd = -1;
        for (int i = close + 1; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length) { i++; continue; }
            if (s[i] == '(') paren++;
            else if (s[i] == ')')
            {
                paren--;
                if (paren == 0) { urlEnd = i; break; }
            }
        }
        if (urlEnd < 0) return false;
        label = s[(start + 1)..close];
        string rawUrl = s[(close + 2)..urlEnd].Trim();
        int space = rawUrl.IndexOfAny([' ', '\t']);
        if (space > 0) rawUrl = rawUrl[..space];
        url = rawUrl.Trim('<', '>');
        end = urlEnd + 1;
        return true;
    }

    static bool IsEscapable(char c) =>
        c is '\\' or '`' or '*' or '_' or '[' or ']' or '(' or ')' or '#' or '+' or '-' or '.' or '!' or '~' or '|' or '>' or '<';

    static void Append(List<MarkdownInline> output, MarkdownInline span)
    {
        if (span.Text.Length == 0) return;
        if (output.Count > 0)
        {
            var last = output[^1];
            if (last.Style == span.Style && string.Equals(last.Href, span.Href, StringComparison.Ordinal))
            {
                output[^1] = last with { Text = last.Text + span.Text };
                return;
            }
        }
        output.Add(span);
    }

    static IReadOnlyList<MarkdownInline> Merge(List<MarkdownInline> spans)
    {
        var merged = new List<MarkdownInline>(spans.Count);
        foreach (var span in spans) Append(merged, span);
        return merged;
    }
}
