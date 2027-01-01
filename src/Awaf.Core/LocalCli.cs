using System.Globalization;

namespace Awaf.Core;

/// <summary>
/// Command-line front-end for the shared read-only local tools. Never opens a window or writes files.
/// </summary>
public static class LocalCli
{
    static string UsageText => Awaf.Core.Loc.T(
        """
        Awaf 只读本地工具命令行

        用法：
          Awaf.exe --cli [--json] list <path> [--limit N] [--hidden]
          Awaf.exe --cli [--json] search <root> <query...> [--max N] [--hidden]
          Awaf.exe --cli [--json] search-all <query...> [--root DIR]... [--max N] [--hidden] [--no-index]
          Awaf.exe --cli [--json] search-content <query...> [--root DIR]... [--max N] [--hidden]
                                    [--max-per-file N] [--regex | --fixed-strings] [--case-sensitive] [--glob PATTERN]...
                                    [--context N] [--timeout-ms N]
          Awaf.exe --cli [--json] info <path> [--hash]
          Awaf.exe --cli [--json] read <path> [--max-chars N]
          Awaf.exe --cli [--json] archive <path> [--limit N]
          Awaf.exe --mcp                        以 stdio 启动只读本地 MCP 服务器
          Awaf.exe --index-worker [options]     以 stdio 启动后台文件名索引工作进程（JSON，按行分隔）

        选项：
          --json          在标准输出打印单个 JSON 文档
          --hidden        包含隐藏和系统项（list / search / search-all / search-content）
          --limit N       条目数量上限（list 默认 200 最大 1000；archive 默认 100 最大 500）
          --max N         搜索命中数量上限（search/search-all 默认 100 最大 500；search-content 默认 50 最大 200）
          --max-per-file N 内容搜索每个文件最多返回的命中数量（1-20，默认 1）
          --root DIR      搜索根目录，可重复指定（最多 16 个；search-all/search-content 默认所有就绪的固定磁盘）
          --no-index      全局搜索不复用持久化索引（只直接扫描；默认只读复用新鲜索引，从不写入索引）
          --regex         内容搜索按正则表达式匹配（默认智能筛选 + 多词 AND 字面匹配）
          --fixed-strings 内容搜索按单个固定字符串匹配（不解析筛选/正则）
          --case-sensitive 内容搜索区分大小写
          --glob PATTERN  内容搜索 include/exclude glob（可重复，最多 32 条，例如 *.cs 或 !bin/**）
          --context N     内容搜索附带匹配行前后 N 行上下文（0-50，默认 0）
          --timeout-ms N  内容搜索整体超时毫秒数（0-600000，默认 0 不超时）
          --max-chars N   文本字符数量上限（默认 4000 最大 16000）
          --hash          计算 SHA-256（常规文件，最大 64 MB）
          -h, --help      显示此帮助
        """);

    public static string Usage => UsageText;

    public static int RunCli(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        bool json = false;
        var tokens = new List<string>(args.Length);
        foreach (string arg in args)
        {
            if (string.Equals(arg, "--json", StringComparison.Ordinal)) json = true;
            else tokens.Add(arg);
        }

        if (tokens.Count == 0)
        {
            stderr.WriteLine(UsageText);
            return 2;
        }
        if (tokens[0] is "--help" or "-h" or "help")
        {
            stdout.WriteLine(UsageText);
            return 2;
        }

        string command = tokens[0];
        string[] rest = [.. tokens.GetRange(1, tokens.Count - 1)];
        switch (command)
        {
            case "list": return RunList(rest, json, stdout, stderr);
            case "search": return RunSearch(rest, json, stdout, stderr);
            case "search-all": return RunSearchAll(rest, json, stdout, stderr);
            case "search-content": return RunSearchContent(rest, json, stdout, stderr);
            case "info": return RunInfo(rest, json, stdout, stderr);
            case "read": return RunRead(rest, json, stdout, stderr);
            case "archive": return RunArchive(rest, json, stdout, stderr);
            default:
                return UsageError(stdout, stderr, json, Awaf.Core.Loc.T($"未知命令：{command}"));
        }
    }

    static int RunList(string[] args, bool json, TextWriter stdout, TextWriter stderr)
    {
        if (!TryParseArguments(args, ["--hidden"], ["--limit"], out var positionals, out var flags, out var values, out string parseError))
            return UsageError(stdout, stderr, json, parseError);
        if (positionals.Count != 1)
            return UsageError(stdout, stderr, json, Awaf.Core.Loc.T("list 需要且仅需要一个文件夹路径参数。"));
        if (!TryGetPositiveInt(values, "--limit", out int limit, out string optionError))
            return UsageError(stdout, stderr, json, optionError);

        LocalListDirectoryResult result = LocalTools.ListDirectory(positionals[0], limit > 0 ? limit : LocalTools.DefaultListLimit, flags.Contains("--hidden"));
        if (!result.Succeeded)
            return ToolError(stdout, stderr, json, result.Error ?? Awaf.Core.Loc.T("列出文件夹失败。"));

        if (json)
        {
            stdout.WriteLine(LocalJson.Serialize(result));
            return 0;
        }

        stdout.WriteLine(Awaf.Core.Loc.T($"目录：{result.Path}"));
        string trunc = result.Truncated ? Awaf.Core.Loc.T("，已截断") : "";
        stdout.WriteLine(Awaf.Core.Loc.T($"共 {result.Total} 项，显示 {result.Shown} 项（隐藏项 {result.HiddenCount}）{trunc}"));
        if (result.Entries.Count == 0)
        {
            stdout.WriteLine(Awaf.Core.Loc.T("（没有可显示的项）"));
            return 0;
        }
        foreach (LocalDirectoryEntry entry in result.Entries)
        {
            string tag = entry.IsDirectory ? Awaf.Core.Loc.T("[目录]") : Awaf.Core.Loc.T("[文件]");
            string kind = entry.IsDirectory ? Awaf.Core.Loc.T("文件夹") : entry.Kind;
            string size = entry.IsDirectory ? "" : Formatting.Size(entry.Size);
            string modified = FormatModified(entry.Modified);
            stdout.WriteLine($"{tag} {entry.Name}  {kind}  {size}  {modified}");
        }
        return 0;
    }

    static int RunSearch(string[] args, bool json, TextWriter stdout, TextWriter stderr)
    {
        if (!TryParseArguments(args, ["--hidden"], ["--max"], out var positionals, out var flags, out var values, out string parseError))
            return UsageError(stdout, stderr, json, parseError);
        if (positionals.Count < 2)
            return UsageError(stdout, stderr, json, Awaf.Core.Loc.T("search 需要根目录和搜索关键字参数。"));
        if (!TryGetPositiveInt(values, "--max", out int max, out string optionError))
            return UsageError(stdout, stderr, json, optionError);

        string root = positionals[0];
        string query = string.Join(' ', positionals.Skip(1));
        LocalSearchResult result = LocalTools.SearchFiles(root, query, max > 0 ? max : LocalTools.DefaultSearchMaxResults, flags.Contains("--hidden"));
        if (!result.Succeeded)
            return ToolError(stdout, stderr, json, result.Error ?? Awaf.Core.Loc.T("搜索失败。"));

        if (json)
        {
            stdout.WriteLine(LocalJson.Serialize(result));
            return 0;
        }

        stdout.WriteLine(Awaf.Core.Loc.T($"搜索：{result.Root}  查询：{result.Query}"));
        string trunc = result.Truncated ? Awaf.Core.Loc.T("，已截断") : "";
        string elapsed = result.ElapsedMs.ToString("0.###", CultureInfo.InvariantCulture);
        stdout.WriteLine(Awaf.Core.Loc.T($"命中 {result.Hits.Count} 项，扫描 {result.DirectoriesScanned} 个文件夹，用时 {elapsed} ms{trunc}"));
        if (!string.IsNullOrEmpty(result.FilterSummary)) stdout.WriteLine(Awaf.Core.Loc.T($"筛选：{result.FilterSummary}"));
        foreach (string warning in result.Warnings) stdout.WriteLine(Awaf.Core.Loc.T($"警告：{warning}"));
        if (result.Hits.Count == 0)
        {
            stdout.WriteLine(Awaf.Core.Loc.T("（没有匹配项）"));
            return 0;
        }
        foreach (LocalSearchHit hit in result.Hits)
        {
            string tag = hit.IsDirectory ? Awaf.Core.Loc.T("[目录]") : Awaf.Core.Loc.T("[文件]");
            string folder = string.IsNullOrEmpty(hit.RelativeFolder) ? "." : hit.RelativeFolder;
            stdout.WriteLine($"{tag} {hit.Name}  ({folder})");
            stdout.WriteLine($"  {hit.Path}");
        }
        return 0;
    }

    static int RunSearchAll(string[] args, bool json, TextWriter stdout, TextWriter stderr)
    {
        var multi = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (!TryParseArguments(args, ["--hidden", "--no-index"], ["--root", "--max"], out var positionals, out var flags, out var values, out string parseError, multi))
            return UsageError(stdout, stderr, json, parseError);
        if (positionals.Count == 0)
            return UsageError(stdout, stderr, json, Awaf.Core.Loc.T("search-all 需要搜索关键字或筛选条件参数。"));
        if (!TryGetPositiveInt(values, "--max", out int max, out string optionError))
            return UsageError(stdout, stderr, json, optionError);

        multi.TryGetValue("--root", out List<string>? roots);
        string query = string.Join(' ', positionals);
        LocalGlobalSearchResult result = LocalTools.SearchGlobal(
            query,
            roots,
            max > 0 ? max : LocalTools.DefaultSearchMaxResults,
            flags.Contains("--hidden"),
            !flags.Contains("--no-index"));
        if (!result.Succeeded)
            return ToolError(stdout, stderr, json, result.Error ?? Awaf.Core.Loc.T("全局搜索失败。"));

        if (json)
        {
            stdout.WriteLine(LocalJson.Serialize(result));
            return 0;
        }

        stdout.WriteLine(Awaf.Core.Loc.T($"全局搜索  查询：{result.Query}"));
        stdout.WriteLine(Awaf.Core.Loc.T($"范围：{result.Roots.Count} 个根目录  {string.Join("  ", result.Roots)}"));
        string elapsed = result.ElapsedMs.ToString("0.###", CultureInfo.InvariantCulture);
        string indexed = result.IndexedRoots.Count == 0 ? Awaf.Core.Loc.T("无（直接扫描）") : Awaf.Core.Loc.T($"{result.IndexedRoots.Count} 个根目录");
        string trunc = result.Truncated ? Awaf.Core.Loc.T("，已截断") : "";
        stdout.WriteLine(Awaf.Core.Loc.T($"命中 {result.Hits.Count} 项（上限 {result.MaxResults}），索引复用：{indexed}，用时 {elapsed} ms{trunc}"));
        if (!string.IsNullOrEmpty(result.FilterSummary)) stdout.WriteLine(Awaf.Core.Loc.T($"筛选：{result.FilterSummary}"));
        foreach (string warning in result.Warnings) stdout.WriteLine(Awaf.Core.Loc.T($"警告：{warning}"));
        foreach (LocalGlobalSearchRoot status in result.RootStatuses)
            if (status.Error is not null) stdout.WriteLine(Awaf.Core.Loc.T($"根目录不可用：{status.Root}  {status.Error}"));
        if (result.Hits.Count == 0)
        {
            stdout.WriteLine(Awaf.Core.Loc.T("（没有匹配项）"));
            return 0;
        }
        foreach (LocalGlobalSearchHit hit in result.Hits)
        {
            string tag = hit.IsDirectory ? Awaf.Core.Loc.T("[目录]") : Awaf.Core.Loc.T("[文件]");
            string folder = string.IsNullOrEmpty(hit.RelativeFolder) ? "." : hit.RelativeFolder;
            string source = hit.Indexed ? Awaf.Core.Loc.T("  [索引]") : "";
            stdout.WriteLine($"{tag} {hit.Name}  ({folder}){source}");
            stdout.WriteLine($"  {hit.Path}");
        }
        return 0;
    }

    static int RunSearchContent(string[] args, bool json, TextWriter stdout, TextWriter stderr)
    {
        var multi = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (!TryParseArguments(args, ["--hidden", "--regex", "--fixed-strings", "--case-sensitive"],
            ["--root", "--max", "--max-per-file", "--glob", "--context", "--timeout-ms"],
            out var positionals, out var flags, out var values, out string parseError, multi))
            return UsageError(stdout, stderr, json, parseError);
        if (positionals.Count == 0)
            return UsageError(stdout, stderr, json, Awaf.Core.Loc.T("search-content 需要搜索内容关键字参数。"));
        if (!TryGetPositiveInt(values, "--max", out int max, out string optionError))
            return UsageError(stdout, stderr, json, optionError);
        if (!TryGetRangedInt(values, "--context", 0, 50, out int contextLines, out optionError))
            return UsageError(stdout, stderr, json, optionError);
        if (!TryGetRangedInt(values, "--timeout-ms", 0, 600000, out int timeoutMs, out optionError))
            return UsageError(stdout, stderr, json, optionError);
        if (!TryGetRangedInt(values, "--max-per-file",
            LocalTools.DefaultContentMaxHitsPerFile, LocalTools.MaxContentMaxHitsPerFile,
            out int maxPerFile, out optionError))
            return UsageError(stdout, stderr, json, optionError);

        multi.TryGetValue("--root", out List<string>? roots);
        var globs = new List<string>();
        if (multi.TryGetValue("--glob", out List<string>? rawGlobs))
        {
            foreach (string rawGlob in rawGlobs)
            {
                string trimmedGlob = rawGlob.Trim();
                if (trimmedGlob.Length == 0)
                    return UsageError(stdout, stderr, json, Awaf.Core.Loc.T("选项 --glob 的值不能为空。"));
                if (globs.Count >= 32)
                    return UsageError(stdout, stderr, json, Awaf.Core.Loc.T("选项 --glob 最多指定 32 条。"));
                globs.Add(trimmedGlob);
            }
        }
        bool regex = flags.Contains("--regex");
        bool fixedStrings = flags.Contains("--fixed-strings");
        bool caseSensitive = flags.Contains("--case-sensitive");
        ContentSearchOptions? contentOptions = null;
        if (regex || fixedStrings || caseSensitive || globs.Count > 0 || contextLines > 0 || timeoutMs > 0
            || maxPerFile > LocalTools.DefaultContentMaxHitsPerFile)
        {
            contentOptions = new ContentSearchOptions
            {
                Regex = regex,
                FixedStrings = fixedStrings,
                CaseSensitive = caseSensitive,
                Globs = globs.Count > 0 ? globs : null,
                ContextLines = contextLines,
                TimeoutMs = timeoutMs,
                MaxHitsPerFile = maxPerFile,
            };
        }
        string query = string.Join(' ', positionals);
        LocalContentSearchResult result = LocalTools.SearchContent(
            query,
            roots,
            max > 0 ? max : LocalTools.DefaultContentMaxResults,
            flags.Contains("--hidden"),
            contentOptions);
        if (!result.Succeeded)
            return ToolError(stdout, stderr, json, result.Error ?? Awaf.Core.Loc.T("内容搜索失败。"));

        if (json)
        {
            stdout.WriteLine(LocalJson.Serialize(result));
            return 0;
        }

        stdout.WriteLine(Awaf.Core.Loc.T($"内容搜索  查询：{result.Query}"));
        if (result.Roots.Count > 0)
            stdout.WriteLine(Awaf.Core.Loc.T($"范围：{result.Roots.Count} 个根目录  {string.Join("  ", result.Roots)}"));
        string elapsed = result.ElapsedMs.ToString("0.###", CultureInfo.InvariantCulture);
        string trunc = result.Truncated ? Awaf.Core.Loc.T("，已截断") : "";
        stdout.WriteLine(Awaf.Core.Loc.T($"命中 {result.Hits.Count} 项（上限 {result.MaxResults}），扫描 {result.ScannedFiles} 个文件（{result.ScannedBytes} 字节），用时 {elapsed} ms{trunc}"));
        if (!string.IsNullOrEmpty(result.FilterSummary)) stdout.WriteLine(Awaf.Core.Loc.T($"筛选：{result.FilterSummary}"));
        foreach (string warning in result.Warnings) stdout.WriteLine(Awaf.Core.Loc.T($"警告：{warning}"));
        foreach (LocalGlobalSearchRoot status in result.RootStatuses)
            if (status.Error is not null) stdout.WriteLine(Awaf.Core.Loc.T($"根目录不可用：{status.Root}  {status.Error}"));
        if (result.Hits.Count == 0)
        {
            stdout.WriteLine(Awaf.Core.Loc.T("（没有匹配项）"));
            return 0;
        }
        foreach (LocalContentSearchHit hit in result.Hits)
        {
            stdout.WriteLine($"{hit.Path}:{hit.Line}:{hit.Column}");
            foreach (string line in hit.ContextBefore) stdout.WriteLine($"  {line}");
            stdout.WriteLine($"  {hit.Snippet}");
            foreach (string line in hit.ContextAfter) stdout.WriteLine($"  {line}");
        }
        return 0;
    }

    static int RunInfo(string[] args, bool json, TextWriter stdout, TextWriter stderr)
    {
        if (!TryParseArguments(args, ["--hash"], [], out var positionals, out var flags, out _, out string parseError))
            return UsageError(stdout, stderr, json, parseError);
        if (positionals.Count != 1)
            return UsageError(stdout, stderr, json, Awaf.Core.Loc.T("info 需要且仅需要一个路径参数。"));

        LocalFileInfoResult result = LocalTools.FileInfo(positionals[0], flags.Contains("--hash"));
        if (!result.Succeeded)
            return ToolError(stdout, stderr, json, result.Error ?? Awaf.Core.Loc.T("读取文件信息失败。"));

        if (json)
        {
            stdout.WriteLine(LocalJson.Serialize(result));
            return 0;
        }

        stdout.WriteLine(Awaf.Core.Loc.T($"文件信息：{result.Path}"));
        stdout.WriteLine(Awaf.Core.Loc.T($"  类型：{result.Kind ?? Awaf.Core.Loc.T("未知")}{(string.IsNullOrEmpty(result.Extension) ? "" : " (" + result.Extension + ")")}"));
        stdout.WriteLine(Awaf.Core.Loc.T($"  大小：{result.Size} 字节（{Formatting.Size(result.Size)}）"));
        stdout.WriteLine(Awaf.Core.Loc.T($"  创建时间：{result.Created}"));
        stdout.WriteLine(Awaf.Core.Loc.T($"  修改时间：{result.Modified}"));
        stdout.WriteLine(Awaf.Core.Loc.T($"  属性：{(result.Attributes.Count == 0 ? Awaf.Core.Loc.T("常规") : string.Join(", ", result.Attributes))}"));
        if (result.Hash is not null)
            stdout.WriteLine($"  {result.HashAlgorithm ?? "SHA-256"}：{result.Hash}");
        return 0;
    }

    static int RunRead(string[] args, bool json, TextWriter stdout, TextWriter stderr)
    {
        if (!TryParseArguments(args, [], ["--max-chars"], out var positionals, out _, out var values, out string parseError))
            return UsageError(stdout, stderr, json, parseError);
        if (positionals.Count != 1)
            return UsageError(stdout, stderr, json, Awaf.Core.Loc.T("read 需要且仅需要一个文件路径参数。"));
        if (!TryGetPositiveInt(values, "--max-chars", out int maxChars, out string optionError))
            return UsageError(stdout, stderr, json, optionError);

        LocalReadTextResult result = LocalTools.ReadText(positionals[0], maxChars > 0 ? maxChars : LocalTools.DefaultReadTextChars);
        if (!result.Succeeded)
            return ToolError(stdout, stderr, json, result.Error ?? Awaf.Core.Loc.T("读取文本失败。"));

        if (json)
        {
            stdout.WriteLine(LocalJson.Serialize(result));
            return 0;
        }

        stdout.WriteLine(Awaf.Core.Loc.T($"文本内容：{result.Path}（{result.ByteCount} 字节，读取 {result.BytesRead} 字节，编码 {result.Encoding}{(result.Truncated ? Awaf.Core.Loc.T("，已截断") : "")}）"));
        stdout.Write(result.Text);
        if (!result.Text.EndsWith('\n')) stdout.WriteLine();
        return 0;
    }

    static int RunArchive(string[] args, bool json, TextWriter stdout, TextWriter stderr)
    {
        if (!TryParseArguments(args, [], ["--limit"], out var positionals, out _, out var values, out string parseError))
            return UsageError(stdout, stderr, json, parseError);
        if (positionals.Count != 1)
            return UsageError(stdout, stderr, json, Awaf.Core.Loc.T("archive 需要且仅需要一个压缩包路径参数。"));
        if (!TryGetPositiveInt(values, "--limit", out int limit, out string optionError))
            return UsageError(stdout, stderr, json, optionError);

        LocalArchiveResult result = LocalTools.ListArchive(positionals[0], limit > 0 ? limit : LocalTools.DefaultArchiveLimit);
        if (!result.Succeeded)
            return ToolError(stdout, stderr, json, result.Error ?? Awaf.Core.Loc.T("读取压缩包失败。"));

        if (json)
        {
            stdout.WriteLine(LocalJson.Serialize(result));
            return 0;
        }

        stdout.WriteLine(Awaf.Core.Loc.T($"压缩包：{result.Path}（格式 {result.Format ?? Awaf.Core.Loc.T("未知")}）"));
        string ratio = result.CompressionRatio.ToString("0.###", CultureInfo.InvariantCulture);
        string trunc = result.Truncated ? Awaf.Core.Loc.T("，已截断") : "";
        stdout.WriteLine(Awaf.Core.Loc.T($"共 {result.TotalEntries} 个条目（文件 {result.FileCount}，文件夹 {result.DirectoryCount}），解压后 {result.TotalUncompressedBytes} 字节，压缩后 {result.TotalCompressedBytes} 字节，压缩比 {ratio}{trunc}"));
        if (result.Entries.Count == 0)
        {
            stdout.WriteLine(Awaf.Core.Loc.T("（压缩包为空）"));
            return 0;
        }
        foreach (LocalArchiveEntry entry in result.Entries)
        {
            string tag = entry.IsDirectory ? Awaf.Core.Loc.T("[目录]") : Awaf.Core.Loc.T("[文件]");
            string extra = "";
            if (entry.Unsafe) extra += Awaf.Core.Loc.T("  [不安全路径]");
            if (entry.Special) extra += Awaf.Core.Loc.T("  [特殊条目]");
            string size = entry.IsDirectory ? "" : Awaf.Core.Loc.T($"  {entry.Size} 字节");
            stdout.WriteLine($"{tag} {entry.Name}{size}{extra}");
        }
        return 0;
    }

    static bool TryParseArguments(
        string[] args,
        string[] flagOptions,
        string[] valueOptions,
        out List<string> positionals,
        out HashSet<string> flags,
        out Dictionary<string, string> values,
        out string error,
        Dictionary<string, List<string>>? multiValues = null)
    {
        positionals = [];
        flags = new HashSet<string>(StringComparer.Ordinal);
        values = new Dictionary<string, string>(StringComparer.Ordinal);
        error = "";
        bool endOfOptions = false;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (endOfOptions)
            {
                positionals.Add(arg);
                continue;
            }
            if (arg == "--")
            {
                endOfOptions = true;
                continue;
            }
            if (Array.IndexOf(flagOptions, arg) >= 0)
            {
                flags.Add(arg);
                continue;
            }

            string optionName = arg;
            string? inlineValue = null;
            if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                int eq = arg.IndexOf('=');
                if (eq > 2)
                {
                    optionName = arg[..eq];
                    inlineValue = arg[(eq + 1)..];
                }
                if (Array.IndexOf(valueOptions, optionName) >= 0)
                {
                    string? value = inlineValue;
                    if (value is null)
                    {
                        if (i + 1 >= args.Length)
                        {
                            error = Awaf.Core.Loc.T($"选项 {optionName} 缺少参数值。");
                            return false;
                        }
                        value = args[++i];
                    }
                    values[optionName] = value;
                    if (multiValues is not null)
                    {
                        if (!multiValues.TryGetValue(optionName, out List<string>? list))
                        {
                            list = [];
                            multiValues[optionName] = list;
                        }
                        list.Add(value);
                    }
                    continue;
                }
                error = Awaf.Core.Loc.T($"未知选项：{arg}");
                return false;
            }
            positionals.Add(arg);
        }
        return true;
    }

    static bool TryGetPositiveInt(Dictionary<string, string> values, string option, out int result, out string error)
    {
        result = 0;
        error = "";
        if (!values.TryGetValue(option, out string? raw)) return true;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value <= 0)
        {
            error = Awaf.Core.Loc.T($"选项 {option} 的值必须是正整数：{raw}");
            return false;
        }
        result = value;
        return true;
    }

    static bool TryGetRangedInt(Dictionary<string, string> values, string option, int min, int max, out int result, out string error)
    {
        result = 0;
        error = "";
        if (!values.TryGetValue(option, out string? raw)) return true;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < min || value > max)
        {
            error = Awaf.Core.Loc.T($"选项 {option} 的值必须是 {min}-{max} 的整数：{raw}");
            return false;
        }
        result = value;
        return true;
    }

    static string FormatModified(string iso)
    {
        if (DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime value))
            return value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return iso;
    }

    static int UsageError(TextWriter stdout, TextWriter stderr, bool json, string message)
    {
        if (json) stdout.WriteLine(LocalJson.Error(message));
        stderr.WriteLine(Awaf.Core.Loc.T("错误：") + message);
        stderr.WriteLine(UsageText);
        return 2;
    }

    static int ToolError(TextWriter stdout, TextWriter stderr, bool json, string message)
    {
        if (json) stdout.WriteLine(LocalJson.Error(message));
        stderr.WriteLine(Awaf.Core.Loc.T("错误：") + message);
        return 1;
    }
}
