using Awaf.Core;

namespace Awaf.Tests;

public sealed class MarkdownHighlightTests
{
    [Fact]
    public void Markdown_ParsesHeadingsParagraphsAndInlineStyles()
    {
        var doc = MarkdownDocument.Parse("# 标题\n\n这是 **粗体**、*斜体*、`code` 与 [链接](https://example.com) 和 ~~删除~~。\r\n第二行");
        Assert.Equal(2, doc.Blocks.Count);
        Assert.Equal(MarkdownBlockKind.Heading, doc.Blocks[0].Kind);
        Assert.Equal(1, doc.Blocks[0].Level);
        Assert.Equal("标题", doc.Blocks[0].Inlines[0].Text);

        var paragraph = doc.Blocks[1];
        Assert.Equal(MarkdownBlockKind.Paragraph, paragraph.Kind);
        Assert.Contains(paragraph.Inlines, s => s.Text == "粗体" && s.Style == MarkdownInlineStyle.Bold);
        Assert.Contains(paragraph.Inlines, s => s.Text == "斜体" && s.Style == MarkdownInlineStyle.Italic);
        Assert.Contains(paragraph.Inlines, s => s.Text == "code" && s.Style == MarkdownInlineStyle.Code);
        Assert.Contains(paragraph.Inlines, s => s.Text == "链接" && s.Style == MarkdownInlineStyle.Link && s.Href == "https://example.com");
        Assert.Contains(paragraph.Inlines, s => s.Text == "删除" && s.Style == MarkdownInlineStyle.Strike);
        Assert.Contains(paragraph.Inlines, s => s.Text.Contains("第二行", StringComparison.Ordinal));

        var h3 = MarkdownDocument.Parse("### Title ###");
        Assert.Equal(3, h3.Blocks[0].Level);
        Assert.Equal("Title", h3.Blocks[0].Inlines[0].Text);

        var mixed = MarkdownDocument.Parse("***both*** and **bold _inside_** and __under__");
        Assert.Contains(mixed.Blocks[0].Inlines, s => s.Text == "both" && s.Style == MarkdownInlineStyle.BoldItalic);
        Assert.Contains(mixed.Blocks[0].Inlines, s => s.Text == "bold " && s.Style == MarkdownInlineStyle.Bold);
        Assert.Contains(mixed.Blocks[0].Inlines, s => s.Text == "inside" && s.Style == MarkdownInlineStyle.BoldItalic);
        Assert.Contains(mixed.Blocks[0].Inlines, s => s.Text == "under" && s.Style == MarkdownInlineStyle.Bold);
    }

    [Fact]
    public void Markdown_ParsesListsTasksNestingAndQuotes()
    {
        var doc = MarkdownDocument.Parse("- one\n- [x] done\n- [ ] todo\n  - nested\n\n1. first\n2. second\n\n> quoted line\n> second line");
        var items = doc.Blocks.Where(b => b.Kind == MarkdownBlockKind.ListItem).ToArray();
        Assert.Equal(6, items.Length);
        Assert.False(items[0].Task);
        Assert.Equal("one", items[0].Inlines[0].Text);
        Assert.True(items[1].Task);
        Assert.True(items[1].Checked);
        Assert.Equal("done", items[1].Inlines[0].Text);
        Assert.True(items[2].Task);
        Assert.False(items[2].Checked);
        Assert.Equal(1, items[3].Indent);
        Assert.Equal("nested", items[3].Inlines[0].Text);
        Assert.True(items[4].Ordered);
        Assert.Equal(1, items[4].Number);
        Assert.True(items[5].Ordered);
        Assert.Equal(2, items[5].Number);

        var quote = doc.Blocks.Single(b => b.Kind == MarkdownBlockKind.Quote);
        Assert.Contains("quoted line", string.Concat(quote.Inlines.Select(s => s.Text)), StringComparison.Ordinal);
        Assert.Contains("second line", string.Concat(quote.Inlines.Select(s => s.Text)), StringComparison.Ordinal);
    }

    [Fact]
    public void Markdown_ParsesTablesRulesFencesAndEscapes()
    {
        string text = """
            | 模块 | 目标 |
            | :--- | ---: |
            | 浏览 | **列表** 先出现 |
            | 预览 | 见 `code` |

            ---

            ```csharp
            var x = 1; // comment
            Console.WriteLine("hi");
            ```

            ~~~
            no fence language
            ~~~

            \*literal\* <b>raw</b> [label](https://example.com/a_(b))

            ```js
            const unclosed = 1;
            """;
        var doc = MarkdownDocument.Parse(text);
        Assert.Equal(1, doc.Blocks.Count(b => b.Kind == MarkdownBlockKind.TableHeader));
        Assert.Equal(2, doc.Blocks.Count(b => b.Kind == MarkdownBlockKind.TableRow));
        var header = doc.Blocks.First(b => b.Kind == MarkdownBlockKind.TableHeader);
        Assert.Equal(2, header.Cells!.Count);
        Assert.Equal("模块", header.Cells[0][0].Text);
        var firstRow = doc.Blocks.First(b => b.Kind == MarkdownBlockKind.TableRow);
        Assert.Contains(firstRow.Cells![0], s => s.Text == "浏览");
        Assert.Contains(firstRow.Cells[1], s => s.Text == "列表" && s.Style == MarkdownInlineStyle.Bold);
        Assert.Contains(doc.Blocks, b => b.Kind == MarkdownBlockKind.Rule);

        var fences = doc.Blocks.Where(b => b.Kind == MarkdownBlockKind.Code).ToArray();
        Assert.Equal(3, fences.Length);
        Assert.Equal("csharp", fences[0].Language);
        Assert.Contains("Console.WriteLine", fences[0].Code!, StringComparison.Ordinal);
        Assert.Equal("", fences[1].Language);
        Assert.Equal("no fence language", fences[1].Code);
        Assert.Equal("js", fences[2].Language);
        Assert.Contains("const unclosed = 1;", fences[2].Code!, StringComparison.Ordinal);

        var rawParagraph = MarkdownDocument.Parse("\\*literal\\* <b>raw</b> [label](https://example.com)");
        string joined = string.Concat(rawParagraph.Blocks[0].Inlines.Select(s => s.Text));
        Assert.Contains("*literal* <b>raw</b>", joined, StringComparison.Ordinal);
        Assert.Contains(rawParagraph.Blocks[0].Inlines, s => s.Text == "label" && s.Href == "https://example.com");
        Assert.Contains(MarkdownDocument.Parse("<https://example.com/plain>").Blocks[0].Inlines, s => s.Text == "https://example.com/plain" && s.Style == MarkdownInlineStyle.Link);
        Assert.Contains(MarkdownDocument.Parse("![cover](cover.png)").Blocks[0].Inlines, s => s.Text == "[图片：cover]");
    }

    [Fact]
    public void Markdown_EmptyAndMalformedInputs_DoNotThrow()
    {
        Assert.True(MarkdownDocument.Parse("").IsEmpty);
        Assert.True(MarkdownDocument.Parse(null).IsEmpty);
        Assert.True(MarkdownDocument.Parse("   \n\n\t").IsEmpty);
        var malformed = MarkdownDocument.Parse("**unclosed `code [link(no end\n#not heading\n####### seven\n| a |\n| not separator |");
        Assert.NotEmpty(malformed.Blocks);
        Assert.All(malformed.Blocks, b => Assert.NotNull(b.Inlines));
    }

    [Theory]
    [InlineData("Program.cs", CodeLanguage.CSharp)]
    [InlineData("app.ts", CodeLanguage.TypeScript)]
    [InlineData("site.config.json", CodeLanguage.Json)]
    [InlineData("page.html", CodeLanguage.Html)]
    [InlineData("theme.css", CodeLanguage.Css)]
    [InlineData("script.py", CodeLanguage.Python)]
    [InlineData("deploy.ps1", CodeLanguage.PowerShell)]
    [InlineData("query.sql", CodeLanguage.Sql)]
    [InlineData("main.go", CodeLanguage.Go)]
    [InlineData("lib.rs", CodeLanguage.Rust)]
    [InlineData("Main.java", CodeLanguage.Java)]
    [InlineData("native.cpp", CodeLanguage.Cpp)]
    [InlineData("run.sh", CodeLanguage.Shell)]
    [InlineData("docker-compose.yml", CodeLanguage.Yaml)]
    [InlineData("notes.txt", CodeLanguage.Plain)]
    [InlineData("README.md", CodeLanguage.Plain)]
    public void SyntaxHighlighter_DetectsLanguageByExtension(string path, CodeLanguage expected)
    {
        Assert.Equal(expected, SyntaxHighlighter.DetectLanguage(path));
    }

    [Theory]
    [InlineData("cs", CodeLanguage.CSharp)]
    [InlineData("JSON", CodeLanguage.Json)]
    [InlineData("powershell", CodeLanguage.PowerShell)]
    [InlineData("cpp", CodeLanguage.Cpp)]
    [InlineData("bash", CodeLanguage.Shell)]
    [InlineData("mermaid", CodeLanguage.Plain)]
    public void SyntaxHighlighter_DetectsLanguageByHint(string hint, CodeLanguage expected)
    {
        Assert.Equal(expected, SyntaxHighlighter.DetectLanguage("", hint));
    }

    [Fact]
    public void SyntaxHighlighter_CSharp_TokenizesKeywordsStringsCommentsAndFunctions()
    {
        string source = "public static class Demo\n{\n    // note\n    var x = 42; /* block */\n    Console.WriteLine(\"hi\");\n}";
        var lines = SyntaxHighlighter.HighlightLanguage(source, CodeLanguage.CSharp);
        Assert.Equal(6, lines.Count);
        Assert.Equal("public static class Demo", lines[0].Text);
        Assert.Equal(source.Split('\n')[0], string.Concat(lines[0].Tokens.Select(t => t.Text)));
        Assert.Contains(lines[0].Tokens, t => t.Text == "public" && t.Kind == CodeTokenKind.Keyword);
        Assert.Contains(lines[0].Tokens, t => t.Text == "Demo" && t.Kind == CodeTokenKind.Type);
        Assert.Contains(lines[2].Tokens, t => t.Kind == CodeTokenKind.Comment && t.Text.Contains("note", StringComparison.Ordinal));
        Assert.Contains(lines[3].Tokens, t => t.Text == "42" && t.Kind == CodeTokenKind.Number);
        Assert.Contains(lines[3].Tokens, t => t.Text == "/* block */" && t.Kind == CodeTokenKind.Comment);
        Assert.Contains(lines[4].Tokens, t => t.Text == "WriteLine" && t.Kind == CodeTokenKind.Function);
        Assert.Contains(lines[4].Tokens, t => t.Text == "\"hi\"" && t.Kind == CodeTokenKind.Str);
        foreach (var line in lines)
            Assert.Equal(line.Text, string.Concat(line.Tokens.Select(t => t.Text)));
    }

    [Fact]
    public void SyntaxHighlighter_Json_Xml_Css_Python_AndSql_ClassifyTokens()
    {
        var json = SyntaxHighlighter.HighlightLanguage("{\n  \"name\": \"awaf\",\n  \"ok\": true,\n  \"count\": 3\n}", CodeLanguage.Json);
        Assert.Contains(json[1].Tokens, t => t.Text == "\"name\"" && t.Kind == CodeTokenKind.Property);
        Assert.Contains(json[1].Tokens, t => t.Text == "\"awaf\"" && t.Kind == CodeTokenKind.Str);
        Assert.Contains(json[2].Tokens, t => t.Text == "true" && t.Kind == CodeTokenKind.Keyword);
        Assert.Contains(json[3].Tokens, t => t.Text == "3" && t.Kind == CodeTokenKind.Number);

        var xml = SyntaxHighlighter.HighlightLanguage("<!-- note -->\n<div class=\"card\" data-x='1'>text &amp; more</div>", CodeLanguage.Xml);
        Assert.Contains(xml[0].Tokens, t => t.Kind == CodeTokenKind.Comment && t.Text == "<!-- note -->");
        Assert.Contains(xml[1].Tokens, t => t.Text == "div" && t.Kind == CodeTokenKind.Keyword);
        Assert.Contains(xml[1].Tokens, t => t.Text == "class" && t.Kind == CodeTokenKind.Property);
        Assert.Contains(xml[1].Tokens, t => t.Text == "\"card\"" && t.Kind == CodeTokenKind.Str);
        Assert.Contains(xml[1].Tokens, t => t.Text == "&amp;" && t.Kind == CodeTokenKind.Number);
        Assert.Equal(xml[1].Text, string.Concat(xml[1].Tokens.Select(t => t.Text)));

        var css = SyntaxHighlighter.HighlightLanguage(".orbit-card {\n  border-radius: 18px; /* round */\n  color: #5ff2e0;\n}", CodeLanguage.Css);
        Assert.Contains(css[0].Tokens, t => t.Text.Contains("orbit-card", StringComparison.Ordinal));
        Assert.Contains(css[1].Tokens, t => t.Text == "border-radius" && t.Kind == CodeTokenKind.Property);
        Assert.Contains(css[1].Tokens, t => t.Text == "18px" && t.Kind == CodeTokenKind.Number);
        Assert.Contains(css[1].Tokens, t => t.Text == "/* round */" && t.Kind == CodeTokenKind.Comment);
        Assert.Contains(css[2].Tokens, t => t.Text == "#5ff2e0" && t.Kind == CodeTokenKind.Number);

        var python = SyntaxHighlighter.HighlightLanguage("def greet(name):\n    \"\"\"Hello\n    world\"\"\"\n    return f\"hi {name}\"  # done\n    x = 3.14", CodeLanguage.Python);
        Assert.Contains(python[0].Tokens, t => t.Text == "def" && t.Kind == CodeTokenKind.Keyword);
        Assert.Contains(python[0].Tokens, t => t.Text == "greet" && t.Kind == CodeTokenKind.Function);
        Assert.Contains(python[1].Tokens, t => t.Kind == CodeTokenKind.Str && t.Text.Contains("Hello", StringComparison.Ordinal));
        Assert.Contains(python[2].Tokens, t => t.Kind == CodeTokenKind.Str && t.Text.Contains("world", StringComparison.Ordinal));
        Assert.Contains(python[3].Tokens, t => t.Text == "return" && t.Kind == CodeTokenKind.Keyword);
        Assert.Contains(python[3].Tokens, t => t.Kind == CodeTokenKind.Comment && t.Text.Contains("done", StringComparison.Ordinal));
        Assert.Contains(python[4].Tokens, t => t.Text == "3.14" && t.Kind == CodeTokenKind.Number);

        var sql = SyntaxHighlighter.HighlightLanguage("SELECT name FROM users -- all\nWHERE id = 7 AND active = TRUE", CodeLanguage.Sql);
        Assert.Contains(sql[0].Tokens, t => t.Text == "SELECT" && t.Kind == CodeTokenKind.Keyword);
        Assert.Contains(sql[0].Tokens, t => t.Kind == CodeTokenKind.Comment && t.Text.Contains("all", StringComparison.Ordinal));
        Assert.Contains(sql[1].Tokens, t => t.Text == "TRUE" && t.Kind == CodeTokenKind.Keyword);
        Assert.Contains(sql[1].Tokens, t => t.Text == "7" && t.Kind == CodeTokenKind.Number);
    }

    [Fact]
    public void SyntaxHighlighter_PowerShell_And_MultilineComments_KeepSourceExact()
    {
        string ps = "function Get-Orbit {\n    $name = 'Awaf'  # name\n    Get-ChildItem -Path $name | Select-Object\n}";
        var psLines = SyntaxHighlighter.HighlightLanguage(ps, CodeLanguage.PowerShell);
        Assert.Contains(psLines[0].Tokens, t => t.Text == "function" && t.Kind == CodeTokenKind.Keyword);
        Assert.Contains(psLines[1].Tokens, t => t.Text == "$name" && t.Kind == CodeTokenKind.Property);
        Assert.Contains(psLines[1].Tokens, t => t.Text == "=" && t.Kind == CodeTokenKind.Operator);
        Assert.Contains(psLines[1].Tokens, t => t.Text == "'Awaf'" && t.Kind == CodeTokenKind.Str);
        Assert.Contains(psLines[2].Tokens, t => t.Text == "Get-ChildItem" && t.Kind == CodeTokenKind.Function);
        foreach (var line in psLines) Assert.Equal(line.Text, string.Concat(line.Tokens.Select(t => t.Text)));

        string comment = "int a = 1; /* start\nmiddle\n end */ int b = 2;";
        var cLines = SyntaxHighlighter.HighlightLanguage(comment, CodeLanguage.Cpp);
        Assert.Contains(cLines[0].Tokens, t => t.Kind == CodeTokenKind.Comment && t.Text.EndsWith("/* start", StringComparison.Ordinal));
        Assert.All(cLines[1].Tokens, t => Assert.Equal(CodeTokenKind.Comment, t.Kind));
        Assert.Contains(cLines[2].Tokens, t => t.Kind == CodeTokenKind.Comment && t.Text.EndsWith("*/", StringComparison.Ordinal));
        Assert.Contains(cLines[2].Tokens, t => t.Kind == CodeTokenKind.Number && t.Text == "2");
        Assert.Equal("middle", cLines[1].Text);
        foreach (var line in cLines) Assert.Equal(line.Text, string.Concat(line.Tokens.Select(t => t.Text)));
    }

    [Fact]
    public void SyntaxHighlighter_PlainTextAndTrailingNewline_BehavePredictably()
    {
        var plain = SyntaxHighlighter.HighlightLanguage("hello\nworld\n", CodeLanguage.Plain);
        Assert.Equal(2, plain.Count);
        Assert.Equal(1, plain[0].Number);
        Assert.Equal("hello", plain[0].Text);
        Assert.Equal("world", plain[1].Text);
        Assert.Single(plain[0].Tokens);

        var empty = SyntaxHighlighter.HighlightLanguage("", CodeLanguage.CSharp);
        Assert.Single(empty);
        Assert.Equal("", empty[0].Text);

        var code = SyntaxHighlighter.HighlightLanguage("using System;\nvar x = \"a\\\"b\";\n", CodeLanguage.CSharp);
        Assert.Equal(2, code.Count);
        Assert.Equal("var x = \"a\\\"b\";", code[1].Text);
        Assert.Equal(code[1].Text, string.Concat(code[1].Tokens.Select(t => t.Text)));
        Assert.Contains(code[1].Tokens, t => t.Kind == CodeTokenKind.Str && t.Text == "\"a\\\"b\"");
    }
}
