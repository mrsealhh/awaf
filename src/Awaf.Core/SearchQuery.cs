using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Awaf.Core;

/// <summary>Comparison used by numeric/date search filters.</summary>
public enum SearchCompare
{
    Equal,
    LessThan,
    LessThanOrEqual,
    GreaterThan,
    GreaterThanOrEqual,
    Between,
}

/// <summary>
/// Size filter in bytes. For comparisons other than <see cref="SearchCompare.Between"/>, <see cref="Min"/> is the bound.
/// Size filters only apply to files (folders have no meaningful size for users).
/// </summary>
public sealed record SearchSizeFilter(SearchCompare Compare, long Min, long Max, string Label)
{
    public bool Matches(long size) => Compare switch
    {
        SearchCompare.Equal => size == Min,
        SearchCompare.LessThan => size < Min,
        SearchCompare.LessThanOrEqual => size <= Min,
        SearchCompare.GreaterThan => size > Min,
        SearchCompare.GreaterThanOrEqual => size >= Min,
        SearchCompare.Between => size >= Min && size <= Max,
        _ => false,
    };
}

/// <summary>Local-time modified range: <c>Start &lt;= modified &lt; End</c>.</summary>
public sealed record SearchModifiedFilter(DateTime Start, DateTime End, string Label)
{
    public bool Matches(DateTime modified) => modified >= Start && modified < End;
}

/// <summary>
/// Parsed advanced search query: plain name terms plus structured <c>type:</c>, <c>ext:</c>, <c>size:</c> and
/// <c>modified:</c> filters. Parsing never throws for user input; malformed known filters are kept as plain terms
/// so they behave like a literal name search instead of silently matching everything or nothing, and a friendly
/// warning is exposed for display. Unknown <c>key:value</c> tokens (for example <c>foo:bar</c> or paths) are plain
/// terms without a warning. Quoting a filter token searches it literally. Filter values cannot contain whitespace
/// (use <c>ext:png,jpg</c> rather than <c>ext:png, jpg</c>). When the same <c>size:</c> or <c>modified:</c> filter
/// appears more than once, the last one wins; <c>type:</c> and <c>ext:</c> filters accumulate.
/// </summary>
public sealed partial class SearchQuery
{
    static string UnclosedQuoteWarning => Awaf.Core.Loc.T("引号未闭合，其余内容已按普通关键字搜索。");
    static string EmptyQueryError => Awaf.Core.Loc.T("请输入搜索关键字或筛选条件。");

    static readonly Dictionary<string, FileKind[]> s_typeAliases = CreateTypeAliases();
    static readonly Dictionary<string, FilterKind> s_filterKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["type"] = FilterKind.Type, ["kind"] = FilterKind.Type, ["类型"] = FilterKind.Type, ["种类"] = FilterKind.Type,
        ["ext"] = FilterKind.Extension, ["extension"] = FilterKind.Extension, ["extensions"] = FilterKind.Extension,
        ["扩展名"] = FilterKind.Extension, ["后缀"] = FilterKind.Extension,
        ["size"] = FilterKind.Size, ["大小"] = FilterKind.Size,
        ["modified"] = FilterKind.Modified, ["mtime"] = FilterKind.Modified, ["date"] = FilterKind.Modified,
        ["修改"] = FilterKind.Modified, ["修改时间"] = FilterKind.Modified, ["日期"] = FilterKind.Modified, ["时间"] = FilterKind.Modified,
    };

    static readonly HashSet<FileKind> s_noKinds = [];
    static readonly HashSet<string> s_noExtensions = new(StringComparer.OrdinalIgnoreCase);

    readonly HashSet<FileKind> _kinds;
    readonly HashSet<string> _extensions;
    readonly string _joinedTerms;

    SearchQuery()
    {
        Raw = "";
        Terms = [];
        Kinds = [];
        Extensions = [];
        FilterLabels = [];
        Warnings = [];
        _kinds = s_noKinds;
        _extensions = s_noExtensions;
        _joinedTerms = "";
    }

    SearchQuery(string raw, string[] terms, FileKind[] kinds, string[] extensions, SearchSizeFilter? size,
        SearchModifiedFilter? modified, string[] labels, string[] warnings)
    {
        Raw = raw;
        Terms = terms;
        Kinds = kinds;
        Extensions = extensions;
        Size = size;
        Modified = modified;
        FilterLabels = labels;
        Warnings = warnings;
        _joinedTerms = string.Join(' ', terms);
        _kinds = kinds.Length == 0 ? s_noKinds : [.. kinds];
        _extensions = extensions.Length == 0 ? s_noExtensions : new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>An empty query with no criteria.</summary>
    public static SearchQuery Empty { get; } = new();

    /// <summary>The original text typed by the user.</summary>
    public string Raw { get; }

    /// <summary>Plain name terms. Every term must appear in the file/folder name (case-insensitive partial match).</summary>
    public IReadOnlyList<string> Terms { get; }

    /// <summary>Allowed file kinds; empty means any kind.</summary>
    public IReadOnlyList<FileKind> Kinds { get; }

    /// <summary>Allowed extensions in lower-case with a leading dot; empty means any extension.</summary>
    public IReadOnlyList<string> Extensions { get; }

    public SearchSizeFilter? Size { get; }
    public SearchModifiedFilter? Modified { get; }

    /// <summary>Friendly filter chips, for example <c>类型：image</c> or <c>大小：&gt;10mb</c>.</summary>
    public IReadOnlyList<string> FilterLabels { get; }

    /// <summary>Friendly warnings about malformed filters or unclosed quotes.</summary>
    public IReadOnlyList<string> Warnings { get; }

    public bool HasFilters => Kinds.Count > 0 || Extensions.Count > 0 || Size is not null || Modified is not null;

    public bool IsEmpty => Terms.Count == 0 && !HasFilters;

    /// <summary>One-line filter summary, or an empty string when the query only contains plain terms.</summary>
    public string FilterSummary => FilterLabels.Count == 0 ? "" : string.Join(" · ", FilterLabels);

    public static SearchQuery Parse(string input) => Parse(input, DateTime.Now);

    public static SearchQuery Parse(string input, DateTime now)
    {
        if (!TryParse(input, now, out SearchQuery query, out string error))
            throw new ArgumentException(error, nameof(input));
        return query;
    }

    public static bool TryParse(string? input, out SearchQuery query, out string error) =>
        TryParse(input, DateTime.Now, out query, out error);

    /// <summary>
    /// Parses <paramref name="input"/> resolving relative/today date filters against local time <paramref name="now"/>.
    /// Returns false with an error only when the input has no searchable criteria at all. Malformed filters never
    /// fail parsing: they become plain terms and add a warning.
    /// </summary>
    public static bool TryParse(string? input, DateTime now, out SearchQuery query, out string error)
    {
        query = Empty;
        error = "";
        string raw = input ?? "";
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = EmptyQueryError;
            return false;
        }

        var warnings = new List<string>();
        var terms = new List<string>();
        var kinds = new List<FileKind>();
        var extensions = new List<string>();
        var labels = new List<string>();
        SearchSizeFilter? size = null;
        SearchModifiedFilter? modified = null;

        foreach (var (text, quoted) in Tokenize(raw, warnings))
        {
            if (!quoted && TryExtractFilter(text, out string key, out string value) && s_filterKeys.TryGetValue(key, out FilterKind filterKind))
            {
                switch (filterKind)
                {
                    case FilterKind.Type:
                        if (TryParseTypes(value, out FileKind[] parsedKinds))
                        {
                            foreach (var kind in parsedKinds)
                                if (!kinds.Contains(kind)) kinds.Add(kind);
                            AddLabel(labels, Awaf.Core.Loc.T("类型：") + value);
                        }
                        else FallbackToTerm(text, Awaf.Core.Loc.T($"无法识别的类型筛选 “{text}”，已按普通文件名关键字搜索。"));
                        break;

                    case FilterKind.Extension:
                        if (TryParseExtensions(value, out string[] parsedExtensions))
                        {
                            foreach (var ext in parsedExtensions)
                                if (!extensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) extensions.Add(ext);
                            AddLabel(labels, Awaf.Core.Loc.T("扩展名：") + value);
                        }
                        else FallbackToTerm(text, Awaf.Core.Loc.T($"无法识别的扩展名筛选 “{text}”，已按普通文件名关键字搜索。"));
                        break;

                    case FilterKind.Size:
                        if (TryParseSize(value, out SearchSizeFilter parsedSize))
                        {
                            size = parsedSize;
                            AddLabel(labels, parsedSize.Label);
                        }
                        else FallbackToTerm(text, Awaf.Core.Loc.T($"无法识别的大小筛选 “{text}”，已按普通文件名关键字搜索。"));
                        break;

                    case FilterKind.Modified:
                        if (TryParseModified(value, now, out SearchModifiedFilter parsedModified))
                        {
                            modified = parsedModified;
                            AddLabel(labels, parsedModified.Label);
                        }
                        else FallbackToTerm(text, Awaf.Core.Loc.T($"无法识别的修改时间筛选 “{text}”，已按普通文件名关键字搜索。"));
                        break;
                }
            }
            else AddTerm(text);
        }

        if (terms.Count == 0 && kinds.Count == 0 && extensions.Count == 0 && size is null && modified is null)
        {
            error = EmptyQueryError;
            return false;
        }

        query = new SearchQuery(raw, [.. terms], [.. kinds], [.. extensions], size, modified, [.. labels], [.. warnings]);
        return true;

        void AddTerm(string term)
        {
            if (term.Length > 0 && !terms.Contains(term, StringComparer.OrdinalIgnoreCase)) terms.Add(term);
        }

        void FallbackToTerm(string term, string warning)
        {
            if (!warnings.Contains(warning, StringComparer.Ordinal)) warnings.Add(warning);
            AddTerm(term);
        }
    }

    /// <summary>Name match score: 0 exact phrase, 1 prefix of the first term, 2 contains all terms, -1 no match.</summary>
    public int ScoreName(string name)
    {
        if (Terms.Count == 0) return 0;
        for (int i = 0; i < Terms.Count; i++)
        {
            if (name.IndexOf(Terms[i], StringComparison.OrdinalIgnoreCase) < 0) return -1;
        }
        if (name.Equals(_joinedTerms, StringComparison.OrdinalIgnoreCase)) return 0;
        if (name.StartsWith(Terms[0], StringComparison.OrdinalIgnoreCase)) return 1;
        return 2;
    }

    public bool MatchesName(string name) => ScoreName(name) >= 0;

    /// <summary>True when the entry satisfies the structured filters (name terms are checked by <see cref="ScoreName"/>).</summary>
    public bool Matches(FileEntry entry) =>
        MatchesValues(entry.Kind, entry.Extension, entry.IsDirectory, entry.Size, entry.Modified);

    public bool MatchesValues(FileKind kind, string? extension, bool isDirectory, long size, DateTime modified)
    {
        if (Kinds.Count > 0 && !_kinds.Contains(kind)) return false;
        if (Extensions.Count > 0)
        {
            if (isDirectory || string.IsNullOrEmpty(extension) || !_extensions.Contains(extension)) return false;
        }
        if (Size is not null && (isDirectory || !Size.Matches(size))) return false;
        if (Modified is not null && !Modified.Matches(modified)) return false;
        return true;
    }

    // ---- Parsing helpers -----------------------------------------------------------------------------

    enum FilterKind
    {
        Type,
        Extension,
        Size,
        Modified,
    }

    static Dictionary<string, FileKind[]> CreateTypeAliases()
    {
        var map = new Dictionary<string, FileKind[]>(StringComparer.OrdinalIgnoreCase);
        foreach (FileKind kind in Enum.GetValues<FileKind>())
            map[kind.ToString()] = [kind];

        Add([FileKind.Image, FileKind.Vector], "image", "images", "pic", "pics", "photo", "photos", "img", "图片", "图像", "照片");
        Add([FileKind.Video], "video", "videos", "movie", "movies", "视频", "影片");
        Add([FileKind.Audio], "audio", "music", "sound", "音频", "音乐", "声音");
        Add([FileKind.Document], "document", "documents", "doc", "docs", "word", "文档");
        Add([FileKind.Markdown], "markdown", "md", "markdown文档");
        Add([FileKind.Text], "text", "txt", "文本", "纯文本", "文本文档");
        Add([FileKind.Pdf], "pdf");
        Add([FileKind.Spreadsheet], "spreadsheet", "sheet", "excel", "xls", "xlsx", "表格", "电子表格");
        Add([FileKind.Presentation], "presentation", "ppt", "slides", "slide", "演示", "演示文稿");
        Add([FileKind.Archive], "archive", "archives", "zip", "rar", "compressed", "压缩包", "压缩文件", "归档", "压缩");
        Add([FileKind.Code], "code", "source", "src", "代码", "源码", "源代码");
        Add([FileKind.Config], "config", "configs", "configuration", "settings", "配置", "配置文件");
        Add([FileKind.Folder], "folder", "folders", "dir", "directory", "文件夹", "目录", "资料夹");
        Add([FileKind.Executable], "executable", "exe", "app", "apps", "program", "programs", "程序", "应用程序");
        Add([FileKind.Shortcut], "shortcut", "shortcuts", "lnk", "快捷方式");
        Add([FileKind.Font], "font", "fonts", "字体");
        Add([FileKind.Database], "database", "databases", "db", "数据库");
        Add([FileKind.Design], "design", "设计", "设计文件");
        Add([FileKind.Ebook], "ebook", "ebooks", "book", "电子书");
        Add([FileKind.Vector], "vector", "svg", "矢量", "矢量图");
        return map;

        void Add(FileKind[] kinds, params string[] aliases)
        {
            foreach (string alias in aliases) map[alias] = kinds;
        }
    }

    static bool TryExtractFilter(string token, out string key, out string value)
    {
        int index = token.IndexOfAny([':', '：']);
        if (index <= 0)
        {
            key = "";
            value = "";
            return false;
        }
        key = token[..index].Trim();
        value = token[(index + 1)..].Trim();
        return key.Length > 0;
    }

    static void AddLabel(List<string> labels, string label)
    {
        if (!labels.Contains(label, StringComparer.Ordinal)) labels.Add(label);
    }

    static List<(string Text, bool Quoted)> Tokenize(string input, List<string> warnings)
    {
        var tokens = new List<(string, bool)>();
        int i = 0;
        int n = input.Length;
        while (i < n)
        {
            while (i < n && char.IsWhiteSpace(input[i])) i++;
            if (i >= n) break;

            var sb = new StringBuilder();
            bool quoted = false;
            bool closed = true;
            while (i < n && !char.IsWhiteSpace(input[i]))
            {
                char c = input[i];
                if (TryQuotePair(c, out char close))
                {
                    quoted = true;
                    i++;
                    int end = input.IndexOf(close, i);
                    if (end < 0)
                    {
                        closed = false;
                        sb.Append(input, i, n - i);
                        i = n;
                        break;
                    }
                    sb.Append(input, i, end - i);
                    i = end + 1;
                }
                else
                {
                    sb.Append(c);
                    i++;
                }
            }
            if (!closed && !warnings.Contains(UnclosedQuoteWarning, StringComparer.Ordinal)) warnings.Add(UnclosedQuoteWarning);
            if (sb.Length > 0) tokens.Add((sb.ToString(), quoted));
        }
        return tokens;
    }

    static bool TryQuotePair(char c, out char close)
    {
        switch (c)
        {
            case '"': close = '"'; return true;
            case '\'': close = '\''; return true;
            case '“': close = '”'; return true;
            case '‘': close = '’'; return true;
            case '「': close = '」'; return true;
            default: close = '\0'; return false;
        }
    }

    static bool TryParseTypes(string value, out FileKind[] kinds)
    {
        kinds = [];
        if (string.IsNullOrWhiteSpace(value)) return false;
        var parsed = new List<FileKind>();
        foreach (string rawPart in value.Split([',', '，', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!s_typeAliases.TryGetValue(rawPart, out FileKind[]? mapped)) return false;
            foreach (var kind in mapped)
                if (!parsed.Contains(kind)) parsed.Add(kind);
        }
        if (parsed.Count == 0) return false;
        kinds = [.. parsed];
        return true;
    }

    static bool TryParseExtensions(string value, out string[] extensions)
    {
        extensions = [];
        if (string.IsNullOrWhiteSpace(value)) return false;
        var parsed = new List<string>();
        foreach (string rawPart in value.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!TryNormalizeExtension(rawPart, out string normalized)) return false;
            if (!parsed.Contains(normalized, StringComparer.OrdinalIgnoreCase)) parsed.Add(normalized);
        }
        if (parsed.Count == 0) return false;
        extensions = [.. parsed];
        return true;
    }

    static bool TryNormalizeExtension(string raw, out string normalized)
    {
        normalized = "";
        string s = raw.Trim();
        if (s.StartsWith('.')) s = s[1..];
        if (s.Length is 0 or > 32) return false;
        foreach (char c in s)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '_')) return false;
        }
        normalized = "." + s.ToLowerInvariant();
        return true;
    }

    static bool TryParseSize(string value, out SearchSizeFilter filter)
    {
        filter = null!;
        string v = value.Trim();
        if (v.Length == 0) return false;

        int rangeIndex = v.IndexOf("..", StringComparison.Ordinal);
        if (rangeIndex >= 0)
        {
            string left = v[..rangeIndex].Trim();
            string right = v[(rangeIndex + 2)..].Trim();
            if (!TryParseBytes(left, out long min) || !TryParseBytes(right, out long max) || min > max) return false;
            filter = new SearchSizeFilter(SearchCompare.Between, min, max, "大小：" + v);
            return true;
        }

        SearchCompare compare = SearchCompare.Equal;
        string literal = v;
        if (v.StartsWith(">=", StringComparison.Ordinal)) { compare = SearchCompare.GreaterThanOrEqual; literal = v[2..]; }
        else if (v.StartsWith("<=", StringComparison.Ordinal)) { compare = SearchCompare.LessThanOrEqual; literal = v[2..]; }
        else if (v.StartsWith('>')) { compare = SearchCompare.GreaterThan; literal = v[1..]; }
        else if (v.StartsWith('<' )) { compare = SearchCompare.LessThan; literal = v[1..]; }
        else if (v.StartsWith('=')) { compare = SearchCompare.Equal; literal = v[1..]; }

        if (!TryParseBytes(literal, out long bytes)) return false;
        filter = new SearchSizeFilter(compare, bytes, bytes, "大小：" + v);
        return true;
    }

    static bool TryParseBytes(string text, out long bytes)
    {
        bytes = 0;
        string s = text.Trim();
        if (s.Length == 0) return false;
        Match match = SizeLiteralRegex().Match(s);
        if (!match.Success) return false;
        if (!double.TryParse(match.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number)) return false;
        string unit = match.Groups[2].Success ? match.Groups[2].Value.ToLowerInvariant() : "b";
        const double K = 1024d;
        double multiplier = unit switch
        {
            "b" or "byte" or "bytes" or "字节" => 1d,
            "kb" or "kib" or "k" or "千字节" => K,
            "mb" or "mib" or "m" or "兆字节" => K * K,
            "gb" or "gib" or "g" or "吉字节" => K * K * K,
            "tb" or "tib" or "t" => K * K * K * K,
            _ => 0d,
        };
        double value = number * multiplier;
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0 || value > long.MaxValue) return false;
        bytes = (long)Math.Round(value, MidpointRounding.AwayFromZero);
        return true;
    }

    static bool TryParseModified(string value, DateTime now, out SearchModifiedFilter filter)
    {
        filter = null!;
        string v = value.Trim();
        if (v.Length == 0) return false;

        int rangeIndex = v.IndexOf("..", StringComparison.Ordinal);
        if (rangeIndex >= 0)
        {
            string left = v[..rangeIndex].Trim();
            string right = v[(rangeIndex + 2)..].Trim();
            if (!TryParseDay(left, now, out DateTime startDay) || !TryParseDay(right, now, out DateTime endDay)) return false;
            if (startDay > endDay) return false;
            filter = new SearchModifiedFilter(startDay, NextDay(endDay), "修改时间：" + v);
            return true;
        }

        SearchCompare compare = SearchCompare.Equal;
        string rest = v;
        if (v.StartsWith(">=", StringComparison.Ordinal)) { compare = SearchCompare.GreaterThanOrEqual; rest = v[2..]; }
        else if (v.StartsWith("<=", StringComparison.Ordinal)) { compare = SearchCompare.LessThanOrEqual; rest = v[2..]; }
        else if (v.StartsWith('>')) { compare = SearchCompare.GreaterThan; rest = v[1..]; }
        else if (v.StartsWith('<' )) { compare = SearchCompare.LessThan; rest = v[1..]; }
        else if (v.StartsWith('=')) { compare = SearchCompare.Equal; rest = v[1..]; }
        rest = rest.Trim();
        if (rest.Length == 0) return false;

        Match relative = RelativeDateRegex().Match(rest);
        if (relative.Success)
        {
            if (!int.TryParse(relative.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int amount)) return false;
            string unit = relative.Groups[2].Value.ToLowerInvariant();
            DateTime cutoff = RelativeCutoff(now, amount, unit);
            DateTime min;
            DateTime max;
            switch (compare)
            {
                case SearchCompare.Equal:
                case SearchCompare.LessThanOrEqual:
                    min = cutoff;
                    max = DateTime.MaxValue;
                    break;
                case SearchCompare.LessThan:
                    min = cutoff < DateTime.MaxValue ? cutoff.AddTicks(1) : cutoff;
                    max = DateTime.MaxValue;
                    break;
                case SearchCompare.GreaterThan:
                    min = DateTime.MinValue;
                    max = cutoff;
                    break;
                case SearchCompare.GreaterThanOrEqual:
                    min = DateTime.MinValue;
                    max = cutoff < DateTime.MaxValue ? cutoff.AddTicks(1) : cutoff;
                    break;
                default:
                    return false;
            }
            filter = new SearchModifiedFilter(min, max, "修改时间：" + v);
            return true;
        }

        if (!TryParseDay(rest, now, out DateTime day)) return false;
        DateTime start;
        DateTime end;
        switch (compare)
        {
            case SearchCompare.Equal:
                start = day;
                end = NextDay(day);
                break;
            case SearchCompare.LessThan:
                start = DateTime.MinValue;
                end = day;
                break;
            case SearchCompare.LessThanOrEqual:
                start = DateTime.MinValue;
                end = NextDay(day);
                break;
            case SearchCompare.GreaterThan:
                start = NextDay(day);
                end = DateTime.MaxValue;
                break;
            case SearchCompare.GreaterThanOrEqual:
                start = day;
                end = DateTime.MaxValue;
                break;
            default:
                return false;
        }
        filter = new SearchModifiedFilter(start, end, "修改时间：" + v);
        return true;
    }

    static bool TryParseDay(string text, DateTime now, out DateTime day)
    {
        day = default;
        string s = text.Trim();
        if (s.Length == 0) return false;
        string lower = s.ToLowerInvariant();
        if (lower is "today" or "今天")
        {
            day = now.Date;
            return true;
        }
        if (lower is "yesterday" or "昨天")
        {
            day = now.Date.AddDays(-1);
            return true;
        }

        int year, month, date;
        Match match = DateRegex().Match(s);
        if (match.Success)
        {
            year = ParseInt(match.Groups[1].Value);
            month = ParseInt(match.Groups[2].Value);
            date = ParseInt(match.Groups[3].Value);
        }
        else
        {
            Match compact = CompactDateRegex().Match(s);
            if (!compact.Success) return false;
            year = ParseInt(compact.Groups[1].Value);
            month = ParseInt(compact.Groups[2].Value);
            date = ParseInt(compact.Groups[3].Value);
        }
        if (year < 1 || year > 9999 || month < 1 || month > 12 || date < 1 || date > DateTime.DaysInMonth(year, month)) return false;
        day = new DateTime(year, month, date, 0, 0, 0, DateTimeKind.Unspecified);
        return true;

        static int ParseInt(string value) => int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
    }

    static DateTime RelativeCutoff(DateTime now, int amount, string unit)
    {
        try
        {
            return unit switch
            {
                "d" or "day" or "days" or "天" or "日" => now.AddDays(-amount),
                "w" or "week" or "weeks" or "周" or "星期" => now.AddDays(-7d * amount),
                "m" or "month" or "months" or "月" => now.AddMonths(-amount),
                "y" or "year" or "years" or "年" => now.AddYears(-amount),
                _ => now,
            };
        }
        catch (ArgumentOutOfRangeException)
        {
            return DateTime.MinValue;
        }
    }

    static DateTime NextDay(DateTime day)
    {
        DateTime start = day.Date;
        return start >= DateTime.MaxValue.Date ? DateTime.MaxValue : start.AddDays(1);
    }

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)\s*(bytes?|b|kb|kib|k|mb|mib|m|gb|gib|g|tb|tib|t|字节|千字节|兆字节|吉字节)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SizeLiteralRegex();

    [GeneratedRegex(@"^(\d{4})[-/.](\d{1,2})[-/.](\d{1,2})$", RegexOptions.CultureInvariant)]
    private static partial Regex DateRegex();

    [GeneratedRegex(@"^(\d{4})(\d{2})(\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex CompactDateRegex();

    [GeneratedRegex(@"^(\d+)\s*(days?|d|weeks?|w|months?|m|years?|y|天|日|周|星期|月|年)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RelativeDateRegex();
}
