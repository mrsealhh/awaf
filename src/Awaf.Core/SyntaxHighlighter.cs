using System.Text;

namespace Awaf.Core;

public enum CodeLanguage { Plain, CSharp, JavaScript, TypeScript, Json, Xml, Html, Css, Python, PowerShell, Sql, Go, Rust, Java, Cpp, Shell, Yaml }

public enum CodeTokenKind { Plain, Keyword, Type, Str, Comment, Number, Property, Function, Operator }

public sealed record CodeToken(string Text, CodeTokenKind Kind);

public sealed record HighlightedLine(int Number, string Text, IReadOnlyList<CodeToken> Tokens);

/// <summary>
/// Lightweight, dependency-free syntax highlighter for bounded preview rendering. Tokenizers never throw and always
/// preserve the exact source text (concatenating a line's tokens yields the original line).
/// </summary>
public static class SyntaxHighlighter
{
    static readonly HashSet<string> s_csharp = Set("abstract as async await base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using var virtual void volatile while record init required file with get set yield nameof when where");
    static readonly HashSet<string> s_js = Set("break case catch class const continue debugger default delete do else export extends finally for function if import in instanceof let new return super switch this throw try typeof var void while with yield async await of static get set true false null undefined");
    static readonly HashSet<string> s_ts = Set("break case catch class const continue debugger default delete do else export extends finally for function if import in instanceof let new return super switch this throw try typeof var void while with yield async await of static get set true false null undefined interface type enum implements private public protected readonly declare namespace abstract as any boolean number string never unknown keyof infer is");
    static readonly HashSet<string> s_java = Set("abstract assert boolean break byte case catch char class const continue default do double else enum extends final finally float for goto if implements import instanceof int interface long native new package private protected public return short static strictfp super switch synchronized this throw throws transient try void volatile while var record sealed permits true false null");
    static readonly HashSet<string> s_go = Set("break default func interface select case defer go map struct chan else goto package switch const fallthrough if range continue for import return type var true false nil make new len cap append");
    static readonly HashSet<string> s_rust = Set("as async await break const continue crate dyn else enum extern false fn for if impl in let loop match mod move mut pub ref return self Self static struct super trait true type unsafe use where while Some None Ok Err");
    static readonly HashSet<string> s_cpp = Set("auto bool break case catch char class const constexpr continue default delete do double else enum explicit export extern false float for friend goto if inline int long mutable namespace new noexcept nullptr operator private protected public register return short signed sizeof static struct switch template this throw true try typedef typeid typename union unsigned using virtual void volatile while include define ifdef ifndef endif");
    static readonly HashSet<string> s_python = Set("and as assert async await break class continue def del elif else except finally for from global if import in is lambda nonlocal not or pass raise return try while with yield True False None match case");
    static readonly HashSet<string> s_powershell = Set("begin break catch class continue data do dynamicparam else elseif end exit filter finally for foreach from function if in param process return switch throw trap try until using var while where workflow", true);
    static readonly HashSet<string> s_sql = Set("select from where insert update delete into values set join inner left right outer full on as and or not null is in like between group by order having limit offset union all distinct create table alter drop index view primary key foreign references default check constraint case when then else end exists count sum avg min max asc desc true false", true);
    static readonly HashSet<string> s_shell = Set("if then else elif fi for while do done case esac function in return exit export local readonly source alias unset echo true false");
    static readonly HashSet<string> s_css = Set("@media @import @charset @keyframes @font-face @supports @layer @container important none auto inherit initial unset solid dashed dotted transparent currentcolor block inline flex grid none absolute relative fixed sticky hidden visible");

    static HashSet<string> Set(string words, bool ignoreCase = false)
    {
        var set = new HashSet<string>(ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (string w in words.Split(' ', StringSplitOptions.RemoveEmptyEntries)) set.Add(w);
        return set;
    }

    public static CodeLanguage DetectLanguage(string path, string? hint = null)
    {
        if (!string.IsNullOrWhiteSpace(hint))
        {
            var fromHint = FromHint(hint);
            if (fromHint != CodeLanguage.Plain) return fromHint;
            if (hint.Equals("text", StringComparison.OrdinalIgnoreCase) || hint.Equals("txt", StringComparison.OrdinalIgnoreCase) ||
                hint.Equals("plaintext", StringComparison.OrdinalIgnoreCase))
                return CodeLanguage.Plain;
            return CodeLanguage.Plain;
        }
        string ext = Path.GetExtension(path ?? "").ToLowerInvariant();
        return ext switch
        {
            ".cs" or ".csx" => CodeLanguage.CSharp,
            ".js" or ".mjs" or ".cjs" or ".jsx" => CodeLanguage.JavaScript,
            ".ts" or ".tsx" => CodeLanguage.TypeScript,
            ".json" or ".jsonc" => CodeLanguage.Json,
            ".xml" or ".xaml" or ".csproj" or ".fsproj" or ".vbproj" or ".props" or ".targets" or ".plist" or ".svg" => CodeLanguage.Xml,
            ".html" or ".htm" or ".vue" or ".svelte" => CodeLanguage.Html,
            ".css" or ".scss" or ".less" => CodeLanguage.Css,
            ".py" or ".pyw" => CodeLanguage.Python,
            ".ps1" or ".psm1" or ".psd1" => CodeLanguage.PowerShell,
            ".sql" => CodeLanguage.Sql,
            ".go" => CodeLanguage.Go,
            ".rs" => CodeLanguage.Rust,
            ".java" or ".kt" or ".kts" or ".swift" or ".dart" => CodeLanguage.Java,
            ".c" or ".h" or ".cc" or ".cpp" or ".cxx" or ".hpp" or ".cplusplus" => CodeLanguage.Cpp,
            ".sh" or ".bash" or ".zsh" or ".dockerfile" or ".cmake" => CodeLanguage.Shell,
            ".yml" or ".yaml" => CodeLanguage.Yaml,
            _ => CodeLanguage.Plain,
        };
    }

    static CodeLanguage FromHint(string hint) => hint.Trim().TrimStart('.').ToLowerInvariant() switch
    {
        "cs" or "csharp" or "c#" or "c-sharp" or "dotnet" => CodeLanguage.CSharp,
        "js" or "javascript" or "node" or "jsx" => CodeLanguage.JavaScript,
        "ts" or "typescript" or "tsx" => CodeLanguage.TypeScript,
        "json" or "jsonc" or "json5" => CodeLanguage.Json,
        "xml" or "xaml" or "svg" or "msbuild" or "csproj" => CodeLanguage.Xml,
        "html" or "htm" or "vue" or "svelte" => CodeLanguage.Html,
        "css" or "scss" or "less" => CodeLanguage.Css,
        "py" or "python" or "python3" => CodeLanguage.Python,
        "ps1" or "powershell" or "pwsh" or "psm1" => CodeLanguage.PowerShell,
        "sql" or "mysql" or "postgres" or "sqlite" => CodeLanguage.Sql,
        "go" or "golang" => CodeLanguage.Go,
        "rs" or "rust" => CodeLanguage.Rust,
        "java" or "kotlin" or "kt" or "swift" or "dart" => CodeLanguage.Java,
        "c" or "h" or "cpp" or "c++" or "cc" or "cxx" or "hpp" => CodeLanguage.Cpp,
        "sh" or "bash" or "shell" or "zsh" or "console" => CodeLanguage.Shell,
        "yaml" or "yml" => CodeLanguage.Yaml,
        _ => CodeLanguage.Plain,
    };

    public static string Label(CodeLanguage language) => language switch
    {
        CodeLanguage.CSharp => "C#",
        CodeLanguage.JavaScript => "JavaScript",
        CodeLanguage.TypeScript => "TypeScript",
        CodeLanguage.Json => "JSON",
        CodeLanguage.Xml => "XML",
        CodeLanguage.Html => "HTML",
        CodeLanguage.Css => "CSS",
        CodeLanguage.Python => "Python",
        CodeLanguage.PowerShell => "PowerShell",
        CodeLanguage.Sql => "SQL",
        CodeLanguage.Go => "Go",
        CodeLanguage.Rust => "Rust",
        CodeLanguage.Java => "Java / Kotlin",
        CodeLanguage.Cpp => "C / C++",
        CodeLanguage.Shell => "Shell",
        CodeLanguage.Yaml => "YAML",
        _ => Awaf.Core.Loc.T("文本"),
    };

    public static IReadOnlyList<HighlightedLine> Highlight(string text, string path, string? languageHint = null)
        => HighlightLanguage(text, DetectLanguage(path, languageHint));

    public static IReadOnlyList<HighlightedLine> HighlightLanguage(string? text, CodeLanguage language)
    {
        string normalized = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        string[] raw = normalized.Split('\n');
        int count = raw.Length;
        if (count > 1 && raw[^1].Length == 0) count--;
        var result = new List<HighlightedLine>(count);
        if (language == CodeLanguage.Plain)
        {
            for (int i = 0; i < count; i++)
                result.Add(new HighlightedLine(i + 1, raw[i], [new CodeToken(raw[i], CodeTokenKind.Plain)]));
            return result;
        }
        var lex = new LexState();
        for (int i = 0; i < count; i++)
        {
            var tokens = language is CodeLanguage.Xml or CodeLanguage.Html or CodeLanguage.Json or CodeLanguage.Css or CodeLanguage.Yaml
                ? TokenizeStructuredLine(raw[i], language, lex)
                : TokenizeCodeLine(raw[i], language, lex);
            result.Add(new HighlightedLine(i + 1, raw[i], tokens));
        }
        return result;
    }

    sealed class LexState
    {
        public string? BlockEnd;
        public char TripleQuote;
    }

    static List<CodeToken> TokenizeCodeLine(string line, CodeLanguage language, LexState state)
    {
        var outTokens = new List<CodeToken>();
        int pos = 0;
        var keywords = Keywords(language);
        string? lineComment = language switch
        {
            CodeLanguage.Python or CodeLanguage.PowerShell or CodeLanguage.Shell or CodeLanguage.Yaml => "#",
            CodeLanguage.Sql => "--",
            _ => "//",
        };
        bool cLike = language is CodeLanguage.CSharp or CodeLanguage.JavaScript or CodeLanguage.TypeScript or CodeLanguage.Java or CodeLanguage.Go or CodeLanguage.Rust or CodeLanguage.Cpp or CodeLanguage.Sql;

        while (pos < line.Length)
        {
            if (state.BlockEnd is { } blockEnd)
            {
                int end = line.IndexOf(blockEnd, pos, StringComparison.Ordinal);
                if (end < 0) { Add(outTokens, line[pos..], CodeTokenKind.Comment); pos = line.Length; break; }
                int stop = end + blockEnd.Length;
                Add(outTokens, line[pos..stop], CodeTokenKind.Comment);
                pos = stop;
                state.BlockEnd = null;
                continue;
            }
            if (state.TripleQuote != '\0')
            {
                string close = new(state.TripleQuote, 3);
                int end = line.IndexOf(close, pos, StringComparison.Ordinal);
                if (end < 0) { Add(outTokens, line[pos..], CodeTokenKind.Str); pos = line.Length; break; }
                Add(outTokens, line[pos..(end + 3)], CodeTokenKind.Str);
                pos = end + 3;
                state.TripleQuote = '\0';
                continue;
            }

            char c = line[pos];
            if (char.IsWhiteSpace(c))
            {
                int j = pos + 1;
                while (j < line.Length && char.IsWhiteSpace(line[j])) j++;
                Add(outTokens, line[pos..j], CodeTokenKind.Plain);
                pos = j;
                continue;
            }

            if (MatchesAt(line, pos, lineComment))
            {
                if (language == CodeLanguage.Sql || !(lineComment == "#" && pos > 0 && char.IsLetterOrDigit(line[pos - 1])))
                {
                    Add(outTokens, line[pos..], CodeTokenKind.Comment);
                    break;
                }
            }

            if (cLike && c == '/' && pos + 1 < line.Length && line[pos + 1] == '*')
            {
                int end = line.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    Add(outTokens, line[pos..], CodeTokenKind.Comment);
                    state.BlockEnd = "*/";
                    break;
                }
                Add(outTokens, line[pos..(end + 2)], CodeTokenKind.Comment);
                pos = end + 2;
                continue;
            }

            if (language == CodeLanguage.PowerShell && c == '<' && pos + 1 < line.Length && line[pos + 1] == '#')
            {
                Add(outTokens, line[pos..], CodeTokenKind.Comment);
                break;
            }

            if (language == CodeLanguage.PowerShell && c == '$')
            {
                int j = pos + 1;
                if (j < line.Length && line[j] == '{')
                {
                    int close = line.IndexOf('}', j + 1);
                    j = close > 0 ? close + 1 : line.Length;
                }
                else
                {
                    while (j < line.Length && (char.IsLetterOrDigit(line[j]) || line[j] is '_' or ':' or '?')) j++;
                }
                Add(outTokens, line[pos..j], CodeTokenKind.Property);
                pos = j;
                continue;
            }

            if (c == '"' || c == '\'' || (c == '`' && language == CodeLanguage.JavaScript) || (c == '`' && language == CodeLanguage.TypeScript))
            {
                if (language == CodeLanguage.Python && pos + 2 < line.Length && line[pos + 1] == c && line[pos + 2] == c)
                {
                    string close = new(c, 3);
                    int end = line.IndexOf(close, pos + 3, StringComparison.Ordinal);
                    if (end < 0)
                    {
                        Add(outTokens, line[pos..], CodeTokenKind.Str);
                        state.TripleQuote = c;
                        break;
                    }
                    Add(outTokens, line[pos..(end + 3)], CodeTokenKind.Str);
                    pos = end + 3;
                    continue;
                }
                int j = ScanString(line, pos, c, language);
                Add(outTokens, line[pos..j], CodeTokenKind.Str);
                pos = j;
                continue;
            }

            if (char.IsDigit(c) && (pos == 0 || !IsIdentPart(line[pos - 1])))
            {
                int j = pos + 1;
                bool hex = c == '0' && j < line.Length && line[j] is 'x' or 'X' or 'b' or 'B';
                while (j < line.Length)
                {
                    char d = line[j];
                    if (char.IsLetterOrDigit(d) || d == '_' || d == '\'') { j++; continue; }
                    if (d == '.' && j + 1 < line.Length && char.IsDigit(line[j + 1]) && !hex) { j++; continue; }
                    if (!hex && (d is '+' or '-') && j > pos && line[j - 1] is 'e' or 'E') { j++; continue; }
                    break;
                }
                Add(outTokens, line[pos..j], CodeTokenKind.Number);
                pos = j;
                continue;
            }

            if (IsIdentStart(c) || (c == '@' && language == CodeLanguage.CSharp && pos + 1 < line.Length && IsIdentStart(line[pos + 1])))
            {
                int start = pos;
                int j = pos + (c == '@' ? 1 : 0);
                while (j < line.Length && (IsIdentPart(line[j]) || (language == CodeLanguage.PowerShell && line[j] == '-' && j + 1 < line.Length && IsIdentStart(line[j + 1])))) j++;
                string word = line[start..j];
                int next = SkipSpaces(line, j);
                char nextChar = next < line.Length ? line[next] : '\0';
                bool keyword = keywords.Contains(word);
                CodeTokenKind kind;
                if (keyword) kind = CodeTokenKind.Keyword;
                else if (language == CodeLanguage.PowerShell && word.Contains('-') && !word.StartsWith('-') && !word.EndsWith('-')) kind = CodeTokenKind.Function;
                else if (nextChar == '(') kind = CodeTokenKind.Function;
                else if (language is CodeLanguage.CSharp or CodeLanguage.Java or CodeLanguage.Go or CodeLanguage.Rust or CodeLanguage.Cpp or CodeLanguage.TypeScript
                         && c != '@' && word.Length > 1 && char.IsUpper(word[0]) && word.Any(char.IsLower))
                    kind = CodeTokenKind.Type;
                else kind = CodeTokenKind.Plain;
                Add(outTokens, word, kind);
                pos = j;
                continue;
            }

            if ("+-*/%=<>!&|^~?".Contains(c))
            {
                int j = pos + 1;
                while (j < line.Length && "+-*/%=<>!&|^~?".Contains(line[j])) j++;
                Add(outTokens, line[pos..j], CodeTokenKind.Operator);
                pos = j;
                continue;
            }

            Add(outTokens, c.ToString(), CodeTokenKind.Plain);
            pos++;
        }
        EnsureToken(outTokens);
        return outTokens;
    }

    static int ScanString(string line, int start, char quote, CodeLanguage language)
    {
        int j = start + 1;
        while (j < line.Length)
        {
            char ch = line[j];
            if (ch == '\\' && language != CodeLanguage.Sql && j + 1 < line.Length) { j += 2; continue; }
            if (language == CodeLanguage.Sql && ch == '\'' && j + 1 < line.Length && line[j + 1] == '\'') { j += 2; continue; }
            if (ch == quote) return j + 1;
            j++;
        }
        return line.Length;
    }

    static List<CodeToken> TokenizeStructuredLine(string line, CodeLanguage language, LexState state)
    {
        var tokens = new List<CodeToken>();
        if (language == CodeLanguage.Json) return TokenizeJsonLine(line, tokens);
        if (language is CodeLanguage.Xml or CodeLanguage.Html) return TokenizeMarkupLine(line, tokens, state);
        if (language == CodeLanguage.Css) return TokenizeCssLine(line, tokens, state);
        return TokenizeYamlLine(line, tokens);
    }

    static List<CodeToken> TokenizeJsonLine(string line, List<CodeToken> tokens)
    {
        int pos = 0;
        while (pos < line.Length)
        {
            char c = line[pos];
            if (char.IsWhiteSpace(c))
            {
                int j = pos + 1;
                while (j < line.Length && char.IsWhiteSpace(line[j])) j++;
                Add(tokens, line[pos..j], CodeTokenKind.Plain);
                pos = j;
                continue;
            }
            if (c == '"')
            {
                int j = ScanString(line, pos, '"', CodeLanguage.JavaScript);
                int next = SkipSpaces(line, j);
                bool isKey = next < line.Length && line[next] == ':';
                Add(tokens, line[pos..j], isKey ? CodeTokenKind.Property : CodeTokenKind.Str);
                pos = j;
                continue;
            }
            if (char.IsDigit(c) || (c == '-' && pos + 1 < line.Length && char.IsDigit(line[pos + 1])))
            {
                int j = pos + 1;
                while (j < line.Length && (char.IsDigit(line[j]) || line[j] is '.' or 'e' or 'E' or '+' or '-')) j++;
                Add(tokens, line[pos..j], CodeTokenKind.Number);
                pos = j;
                continue;
            }
            if (char.IsLetter(c))
            {
                int j = pos + 1;
                while (j < line.Length && char.IsLetterOrDigit(line[j])) j++;
                string word = line[pos..j];
                Add(tokens, word, word is "true" or "false" or "null" ? CodeTokenKind.Keyword : CodeTokenKind.Plain);
                pos = j;
                continue;
            }
            Add(tokens, c.ToString(), c is ':' or ',' or '{' or '}' or '[' or ']' ? CodeTokenKind.Operator : CodeTokenKind.Plain);
            pos++;
        }
        EnsureToken(tokens);
        return tokens;
    }

    static List<CodeToken> TokenizeMarkupLine(string line, List<CodeToken> tokens, LexState state)
    {
        int pos = 0;
        bool inTag = false;
        while (pos < line.Length)
        {
            if (state.BlockEnd == "-->")
            {
                int end = line.IndexOf("-->", pos, StringComparison.Ordinal);
                if (end < 0) { Add(tokens, line[pos..], CodeTokenKind.Comment); break; }
                Add(tokens, line[pos..(end + 3)], CodeTokenKind.Comment);
                pos = end + 3;
                state.BlockEnd = null;
                continue;
            }
            if (pos + 4 <= line.Length && string.CompareOrdinal(line, pos, "<!--", 0, 4) == 0)
            {
                int end = line.IndexOf("-->", pos + 4, StringComparison.Ordinal);
                if (end < 0)
                {
                    Add(tokens, line[pos..], CodeTokenKind.Comment);
                    state.BlockEnd = "-->";
                    break;
                }
                Add(tokens, line[pos..(end + 3)], CodeTokenKind.Comment);
                pos = end + 3;
                continue;
            }
            char c = line[pos];
            if (c == '<')
            {
                inTag = true;
                int j = pos + 1;
                while (j < line.Length && line[j] is '/' or '!' or '?') j++;
                int nameStart = j;
                while (j < line.Length && (char.IsLetterOrDigit(line[j]) || line[j] is ':' or '-' or '_')) j++;
                Add(tokens, line[pos..nameStart], CodeTokenKind.Operator);
                if (j > nameStart) Add(tokens, line[nameStart..j], CodeTokenKind.Keyword);
                pos = j;
                continue;
            }
            if (inTag)
            {
                if (c == '>') { Add(tokens, ">", CodeTokenKind.Operator); inTag = false; pos++; continue; }
                if (c == '/' && pos + 1 < line.Length && line[pos + 1] == '>') { Add(tokens, "/>", CodeTokenKind.Operator); inTag = false; pos += 2; continue; }
                if (char.IsWhiteSpace(c))
                {
                    int j = pos + 1;
                    while (j < line.Length && char.IsWhiteSpace(line[j])) j++;
                    Add(tokens, line[pos..j], CodeTokenKind.Plain);
                    pos = j;
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    int j = ScanString(line, pos, c, CodeLanguage.JavaScript);
                    Add(tokens, line[pos..j], CodeTokenKind.Str);
                    pos = j;
                    continue;
                }
                if (c == '=')
                {
                    Add(tokens, "=", CodeTokenKind.Operator);
                    pos++;
                    continue;
                }
                if (char.IsLetter(c) || c is '_' or ':')
                {
                    int j = pos + 1;
                    while (j < line.Length && (char.IsLetterOrDigit(line[j]) || line[j] is ':' or '-' or '_' or '.')) j++;
                    Add(tokens, line[pos..j], CodeTokenKind.Property);
                    pos = j;
                    continue;
                }
                Add(tokens, c.ToString(), CodeTokenKind.Operator);
                pos++;
                continue;
            }
            if (c == '&')
            {
                int semi = line.IndexOf(';', pos + 1);
                if (semi > pos + 1 && semi - pos <= 10)
                {
                    Add(tokens, line[pos..(semi + 1)], CodeTokenKind.Number);
                    pos = semi + 1;
                    continue;
                }
            }
            int textEnd = pos + 1;
            while (textEnd < line.Length && line[textEnd] is not ('<' or '&')) textEnd++;
            Add(tokens, line[pos..textEnd], CodeTokenKind.Plain);
            pos = textEnd;
        }
        EnsureToken(tokens);
        return tokens;
    }

    static List<CodeToken> TokenizeCssLine(string line, List<CodeToken> tokens, LexState state)
    {
        int pos = 0;
        while (pos < line.Length)
        {
            if (state.BlockEnd == "*/")
            {
                int end = line.IndexOf("*/", pos, StringComparison.Ordinal);
                if (end < 0) { Add(tokens, line[pos..], CodeTokenKind.Comment); break; }
                Add(tokens, line[pos..(end + 2)], CodeTokenKind.Comment);
                pos = end + 2;
                state.BlockEnd = null;
                continue;
            }
            char c = line[pos];
            if (char.IsWhiteSpace(c))
            {
                int j = pos + 1;
                while (j < line.Length && char.IsWhiteSpace(line[j])) j++;
                Add(tokens, line[pos..j], CodeTokenKind.Plain);
                pos = j;
                continue;
            }
            if (c == '/' && pos + 1 < line.Length && line[pos + 1] == '*')
            {
                int end = line.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    Add(tokens, line[pos..], CodeTokenKind.Comment);
                    state.BlockEnd = "*/";
                    break;
                }
                Add(tokens, line[pos..(end + 2)], CodeTokenKind.Comment);
                pos = end + 2;
                continue;
            }
            if (c == '"' || c == '\'')
            {
                int j = ScanString(line, pos, c, CodeLanguage.JavaScript);
                Add(tokens, line[pos..j], CodeTokenKind.Str);
                pos = j;
                continue;
            }
            if (c == '#' && pos + 1 < line.Length && Uri.IsHexDigit(line[pos + 1]))
            {
                int j = pos + 1;
                while (j < line.Length && Uri.IsHexDigit(line[j])) j++;
                Add(tokens, line[pos..j], CodeTokenKind.Number);
                pos = j;
                continue;
            }
            if (c == '@')
            {
                int j = pos + 1;
                while (j < line.Length && (char.IsLetter(line[j]) || line[j] == '-')) j++;
                Add(tokens, line[pos..j], CodeTokenKind.Keyword);
                pos = j;
                continue;
            }
            if (c == '!' && line[pos..].StartsWith("!important", StringComparison.OrdinalIgnoreCase))
            {
                Add(tokens, "!important", CodeTokenKind.Keyword);
                pos += 10;
                continue;
            }
            if (char.IsDigit(c) || (c == '.' && pos + 1 < line.Length && char.IsDigit(line[pos + 1])))
            {
                int j = pos + 1;
                while (j < line.Length && (char.IsDigit(line[j]) || line[j] is '.' or '%' or 'e' or 'E' or '-' or '+' or 'p' or 'x')) j++;
                Add(tokens, line[pos..j], CodeTokenKind.Number);
                pos = j;
                continue;
            }
            if (char.IsLetter(c) || c is '-' or '_' or '$')
            {
                int j = pos + 1;
                while (j < line.Length && (char.IsLetterOrDigit(line[j]) || line[j] is '-' or '_')) j++;
                string word = line[pos..j];
                int next = SkipSpaces(line, j);
                char nc = next < line.Length ? line[next] : '\0';
                CodeTokenKind kind = s_css.Contains(word) ? CodeTokenKind.Keyword
                    : nc == ':' ? CodeTokenKind.Property
                    : nc == '(' ? CodeTokenKind.Function
                    : CodeTokenKind.Plain;
                Add(tokens, word, kind);
                pos = j;
                continue;
            }
            if ("{}():;,>+~=*".Contains(c) || c == '.')
            {
                Add(tokens, c.ToString(), CodeTokenKind.Operator);
                pos++;
                continue;
            }
            Add(tokens, c.ToString(), CodeTokenKind.Plain);
            pos++;
        }
        EnsureToken(tokens);
        return tokens;
    }

    static List<CodeToken> TokenizeYamlLine(string line, List<CodeToken> tokens)
    {
        int pos = 0;
        bool seenKey = false;
        while (pos < line.Length)
        {
            char c = line[pos];
            if (char.IsWhiteSpace(c))
            {
                int j = pos + 1;
                while (j < line.Length && char.IsWhiteSpace(line[j])) j++;
                Add(tokens, line[pos..j], CodeTokenKind.Plain);
                pos = j;
                continue;
            }
            if (c == '#' && (pos == 0 || char.IsWhiteSpace(line[pos - 1])))
            {
                Add(tokens, line[pos..], CodeTokenKind.Comment);
                break;
            }
            if (c == '"' || c == '\'')
            {
                int j = ScanString(line, pos, c, CodeLanguage.JavaScript);
                Add(tokens, line[pos..j], CodeTokenKind.Str);
                pos = j;
                continue;
            }
            if (c == '-' && (pos + 1 >= line.Length || char.IsWhiteSpace(line[pos + 1])) && !seenKey)
            {
                Add(tokens, "-", CodeTokenKind.Operator);
                pos++;
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                int j = pos + 1;
                while (j < line.Length && (char.IsLetterOrDigit(line[j]) || line[j] is '_' or '-' or '.')) j++;
                string word = line[pos..j];
                int next = SkipSpaces(line, j);
                if (!seenKey && next < line.Length && line[next] == ':')
                {
                    Add(tokens, word, CodeTokenKind.Property);
                    seenKey = true;
                }
                else
                {
                    Add(tokens, word, word is "true" or "false" or "null" or "yes" or "no" ? CodeTokenKind.Keyword : CodeTokenKind.Plain);
                }
                pos = j;
                continue;
            }
            if (char.IsDigit(c))
            {
                int j = pos + 1;
                while (j < line.Length && (char.IsDigit(line[j]) || line[j] is '.' or '-' or ':')) j++;
                Add(tokens, line[pos..j], CodeTokenKind.Number);
                pos = j;
                continue;
            }
            Add(tokens, c.ToString(), c is ':' or ',' or '[' or ']' or '{' or '}' or '|' or '>' ? CodeTokenKind.Operator : CodeTokenKind.Plain);
            pos++;
        }
        EnsureToken(tokens);
        return tokens;
    }

    static HashSet<string> Keywords(CodeLanguage lang) => lang switch
    {
        CodeLanguage.CSharp => s_csharp,
        CodeLanguage.JavaScript => s_js,
        CodeLanguage.TypeScript => s_ts,
        CodeLanguage.Java => s_java,
        CodeLanguage.Go => s_go,
        CodeLanguage.Rust => s_rust,
        CodeLanguage.Cpp => s_cpp,
        CodeLanguage.Python => s_python,
        CodeLanguage.PowerShell => s_powershell,
        CodeLanguage.Sql => s_sql,
        CodeLanguage.Shell => s_shell,
        _ => [],
    };

    static bool MatchesAt(string line, int pos, string? token) =>
        !string.IsNullOrEmpty(token) && pos + token.Length <= line.Length &&
        string.CompareOrdinal(line, pos, token, 0, token.Length) == 0;

    static bool IsIdentStart(char c) => char.IsLetter(c) || c == '_';
    static bool IsIdentPart(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';

    static int SkipSpaces(string line, int pos)
    {
        while (pos < line.Length && (line[pos] is ' ' or '\t')) pos++;
        return pos;
    }

    static void Add(List<CodeToken> tokens, string text, CodeTokenKind kind)
    {
        if (text.Length == 0) return;
        if (tokens.Count > 0 && tokens[^1].Kind == kind)
            tokens[^1] = tokens[^1] with { Text = tokens[^1].Text + text };
        else
            tokens.Add(new CodeToken(text, kind));
    }

    static void EnsureToken(List<CodeToken> tokens)
    {
        if (tokens.Count == 0) tokens.Add(new CodeToken("", CodeTokenKind.Plain));
    }
}
