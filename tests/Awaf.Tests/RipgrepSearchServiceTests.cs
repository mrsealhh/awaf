using System.Text;
using Awaf.Core;
using Xunit.Abstractions;

namespace Awaf.Tests;

public sealed class RipgrepSearchServiceTests
{
    readonly ITestOutputHelper _output;

    public RipgrepSearchServiceTests(ITestOutputHelper output) => _output = output;

    static ContentSearchOptions Opt(
        string? rgPath = null,
        int maxResults = 100,
        bool includeHidden = false,
        bool regex = false,
        bool fixedStrings = false,
        bool caseSensitive = false,
        IReadOnlyList<string>? globs = null,
        int contextLines = 0,
        int timeoutMs = 0,
        long? maxFileSizeBytes = null,
        int maxFileBytes = 8 * 1024 * 1024,
        int maxScanBytesPerFile = 512 * 1024,
        DateTime? now = null) => new()
        {
            RipgrepPath = rgPath,
            MaxResults = maxResults,
            IncludeHidden = includeHidden,
            Regex = regex,
            FixedStrings = fixedStrings,
            CaseSensitive = caseSensitive,
            Globs = globs,
            ContextLines = contextLines,
            TimeoutMs = timeoutMs,
            MaxFileSizeBytes = maxFileSizeBytes,
            MaxFileBytes = maxFileBytes,
            MaxScanBytesPerFile = maxScanBytesPerFile,
            Now = now,
        };

    static bool RequireRg(ITestOutputHelper output, out string rgPath)
    {
        if (RipgrepSearchService.TryResolvePath(out rgPath)) return true;
        output.WriteLine("rg.exe not available; skipping real-rg test (fallback tests still run).");
        return false;
    }

    [Fact]
    public void ResolvePath_ExplicitOverride_IsAuthoritative_AndMissingFallsBackToScan()
    {
        using var ws = new TempWorkspace("rg-resolve");
        ws.Write("a.txt", "needle here");
        string missing = ws.PathOf("no-such-rg.exe");

        Assert.False(RipgrepSearchService.TryResolvePath(out string missingPath, missing));
        Assert.Equal("", missingPath);
        RipgrepResolution unresolved = RipgrepSearchService.ResolvePath(missing);
        Assert.False(unresolved.Found);
        Assert.Equal("explicit", unresolved.Source);
        Assert.Contains(unresolved.Diagnostics, d => d.Contains("找不到可执行文件", StringComparison.Ordinal));

        if (RipgrepSearchService.TryResolvePath(out string realPath))
        {
            Assert.True(RipgrepSearchService.TryResolvePath(out string resolved, realPath));
            Assert.Equal(Path.GetFullPath(realPath), resolved, ignoreCase: true);
        }

        ContentSearchOutcome fallback = RipgrepSearchService.Search(ws.Root, "needle", Opt(rgPath: missing));
        Assert.True(fallback.Succeeded, fallback.Error);
        Assert.Equal("scan", fallback.Engine);
        ContentSearchHit hit = Assert.Single(fallback.Hits);
        Assert.Equal("a.txt", hit.Name);
        Assert.Equal(1, hit.LineNumber);
        Assert.Equal(1, hit.Column);

        if (RipgrepSearchService.TryResolvePath(out _))
        {
            ContentSearchOutcome viaRg = RipgrepSearchService.Search(ws.Root, "needle", Opt(rgPath: realPathOrNull()));
            Assert.True(viaRg.Succeeded, viaRg.Error);
            Assert.Equal("rg", viaRg.Engine);
            Assert.Single(viaRg.Hits);
        }

        static string? realPathOrNull() => RipgrepSearchService.TryResolvePath(out string p) ? p : null;
    }

    [Fact]
    public void InvalidRegex_ReturnsError_NotFallback()
    {
        using var ws = new TempWorkspace("rg-bad-regex");
        ws.Write("a.txt", "abc");

        foreach (string? rgPath in new[] { ws.PathOf("missing-rg.exe"), (string?)null })
        {
            ContentSearchOutcome outcome = RipgrepSearchService.Search(
                ws.Root, "[", Opt(rgPath: rgPath, regex: true));
            Assert.False(outcome.Succeeded);
            Assert.NotNull(outcome.Error);
            Assert.Contains("正则表达式无效", outcome.Error);
            Assert.Empty(outcome.Hits);
        }

        // LocalTools must surface the error too instead of scanning for a literal '['.
        LocalContentSearchResult local = LocalTools.SearchContent(
            "[", [ws.Root], 50, false,
            new ContentSearchOptions { Regex = true, RipgrepPath = ws.PathOf("missing-rg.exe") });
        Assert.False(local.Succeeded);
        Assert.Contains("正则表达式无效", local.Error);
    }

    [Fact]
    public void RealRg_LiteralMultiTermPhraseUnicodeFiltersHiddenAndSnippets()
    {
        if (!RequireRg(_output, out string rgPath)) return;

        using var ws = new TempWorkspace("rg-corpus");
        ws.Write("docs/notes.txt", "alpha\nbeta needle final\n");
        ws.Write("src/app.cs", "class A { // needle gamma }\n");
        ws.Write("a.cs", "needle code");
        ws.Write("big.txt", "needle " + new string('x', 20_000));
        ws.Write("phrase.txt", "say hello world today\nHello World\n");
        ws.Write("pic.png", "needle inside png");
        ws.Write(".dot.txt", "needle dot hidden");
        ws.Write("ignored.txt", "needle ignored file");
        ws.Write(".gitignore", "ignored.txt\n");
        ws.Write("secret.txt", "needle attribute hidden");
        File.SetAttributes(ws.PathOf("secret.txt"), FileAttributes.Hidden);
        ws.Write("sub/中文 文件.md", "第一行\n中文 needle 内容\n");
        ws.Write("sub/长路径 文件夹/name with spaces 中文.txt", "needle 路径 with spaces");
        ws.WriteBytes("sub/utf16.txt", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("needle utf16")]);
        ws.Write("sub/lines.txt", "a\r\nbb\r\ncc needle\r\ndd");
        DateTime now = new(2026, 6, 15, 12, 0, 0);
        File.SetLastWriteTime(ws.PathOf("a.cs"), now);
        File.SetLastWriteTime(ws.PathOf("docs/notes.txt"), now.AddDays(-10));

        ContentSearchOutcome single = RipgrepSearchService.Search(ws.Root, "needle", Opt(rgPath: rgPath));
        Assert.True(single.Succeeded, single.Error);
        Assert.Equal("rg", single.Engine);
        Assert.False(single.Truncated);
        string[] names = single.Hits.Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(
            ["a.cs", "app.cs", "big.txt", "ignored.txt", "lines.txt", "name with spaces 中文.txt", "notes.txt", "utf16.txt", "中文 文件.md"],
            names);
        Assert.DoesNotContain(single.Hits, h => h.Name == "pic.png");
        Assert.DoesNotContain(single.Hits, h => h.Name == "secret.txt");
        Assert.DoesNotContain(single.Hits, h => h.Name == ".dot.txt");

        ContentSearchHit notes = single.Hits.Single(h => h.Name == "notes.txt");
        Assert.Equal(2, notes.LineNumber);
        Assert.Equal(6, notes.Column);
        Assert.Equal("beta needle final", notes.Snippet);
        Assert.Equal(5, notes.MatchStart);
        Assert.Equal(6, notes.MatchLength);
        Assert.Equal("needle", notes.MatchedTerm);
        Assert.Equal(2, notes.Score);
        Assert.Equal("docs", notes.RelativeFolder);
        Assert.Equal("Text", notes.Kind.ToString());

        ContentSearchHit app = single.Hits.Single(h => h.Name == "app.cs");
        Assert.Equal(1, app.LineNumber);
        Assert.Equal(14, app.Column);
        Assert.Equal(1, app.Score);
        Assert.Equal(13, app.MatchStart);

        ContentSearchHit chinese = single.Hits.Single(h => h.Name == "中文 文件.md");
        Assert.Equal(2, chinese.LineNumber);
        Assert.Equal(4, chinese.Column);
        Assert.Contains("中文 needle 内容", chinese.Snippet);
        Assert.Equal("needle", chinese.Snippet.Substring(chinese.MatchStart, chinese.MatchLength));
        Assert.Equal("sub", chinese.RelativeFolder);

        ContentSearchHit crlf = single.Hits.Single(h => h.Name == "lines.txt");
        Assert.Equal(3, crlf.LineNumber);
        Assert.Equal(4, crlf.Column);
        Assert.Equal("cc needle", crlf.Snippet);

        ContentSearchHit utf16 = single.Hits.Single(h => h.Name == "utf16.txt");
        Assert.Equal(1, utf16.LineNumber);
        Assert.Equal(1, utf16.Column);
        Assert.Contains("needle utf16", utf16.Snippet);

        ContentSearchHit longPath = single.Hits.Single(h => h.Name == "name with spaces 中文.txt");
        Assert.Equal("sub/长路径 文件夹".Replace('/', Path.DirectorySeparatorChar), longPath.RelativeFolder);
        Assert.Contains("needle 路径 with spaces", longPath.Snippet);

        ContentSearchOutcome multi = RipgrepSearchService.Search(ws.Root, "needle gamma", Opt(rgPath: rgPath));
        Assert.True(multi.Succeeded, multi.Error);
        Assert.Equal(["app.cs"], multi.Hits.Select(h => h.Name).ToArray());

        ContentSearchOutcome none = RipgrepSearchService.Search(ws.Root, "alpha missing-term", Opt(rgPath: rgPath));
        Assert.True(none.Succeeded, none.Error);
        Assert.Empty(none.Hits);

        ContentSearchOutcome phrase = RipgrepSearchService.Search(ws.Root, "\"hello world\"", Opt(rgPath: rgPath));
        Assert.True(phrase.Succeeded, phrase.Error);
        ContentSearchHit phraseHit = Assert.Single(phrase.Hits);
        Assert.Equal("phrase.txt", phraseHit.Name);
        Assert.Equal(1, phraseHit.LineNumber);
        Assert.Equal("hello world", phraseHit.MatchedTerm);
        Assert.Contains("hello world", phraseHit.Snippet);

        ContentSearchOutcome ext = RipgrepSearchService.Search(ws.Root, "needle ext:cs", Opt(rgPath: rgPath));
        Assert.True(ext.Succeeded, ext.Error);
        Assert.Equal(["a.cs", "app.cs"], ext.Hits.Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Contains("扩展名", ext.FilterSummary);

        ContentSearchOutcome type = RipgrepSearchService.Search(ws.Root, "needle type:code", Opt(rgPath: rgPath));
        Assert.True(type.Succeeded, type.Error);
        Assert.Equal(["a.cs", "app.cs"], type.Hits.Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());

        ContentSearchOutcome size = RipgrepSearchService.Search(ws.Root, "needle size:>10kb", Opt(rgPath: rgPath));
        Assert.True(size.Succeeded, size.Error);
        Assert.Equal(["big.txt"], size.Hits.Select(h => h.Name).ToArray());

        ContentSearchOutcome modified = RipgrepSearchService.Search(ws.Root, "needle modified:today", Opt(rgPath: rgPath, now: now));
        Assert.True(modified.Succeeded, modified.Error);
        Assert.Contains(modified.Hits, h => h.Name == "a.cs");
        Assert.DoesNotContain(modified.Hits, h => h.Name == "notes.txt");

        ContentSearchOutcome withHidden = RipgrepSearchService.Search(ws.Root, "needle", Opt(rgPath: rgPath, includeHidden: true));
        Assert.True(withHidden.Succeeded, withHidden.Error);
        Assert.Contains(withHidden.Hits, h => h.Name == "secret.txt");
        Assert.Contains(withHidden.Hits, h => h.Name == ".dot.txt");
        Assert.Contains(withHidden.Hits, h => h.Name == "ignored.txt");
    }

    [Fact]
    public void RealRg_RegexCaseGlobsMaxResultsContextAndMaxFileSize()
    {
        if (!RequireRg(_output, out string rgPath)) return;

        using var ws = new TempWorkspace("rg-options");
        ws.Write("a.cs", "Alpha needle 123\nfirst\n");
        ws.Write("b.txt", "alpha needle 456\n");
        ws.Write("literal.txt", "value a+b here\n");
        ws.Write("reversed.txt", "world hello\n");
        ws.Write("small.txt", "needle small");
        ws.Write("large.txt", "needle " + new string('x', 3000));

        ContentSearchOutcome regex = RipgrepSearchService.Search(
            ws.Root, @"needle\s+\d+", Opt(rgPath: rgPath, regex: true));
        Assert.True(regex.Succeeded, regex.Error);
        Assert.Equal(["a.cs", "b.txt"], regex.Hits.Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        ContentSearchHit regexHit = regex.Hits.Single(h => h.Name == "a.cs");
        Assert.Equal(1, regexHit.LineNumber);
        Assert.Equal(7, regexHit.Column);
        Assert.Equal("needle 123", regexHit.Snippet.Substring(regexHit.MatchStart, regexHit.MatchLength));
        Assert.Equal(@"needle\s+\d+", regexHit.MatchedTerm);

        ContentSearchOutcome caseSensitive = RipgrepSearchService.Search(
            ws.Root, "Alpha", Opt(rgPath: rgPath, caseSensitive: true));
        Assert.True(caseSensitive.Succeeded, caseSensitive.Error);
        Assert.Equal(["a.cs"], caseSensitive.Hits.Select(h => h.Name).ToArray());

        ContentSearchOutcome caseInsensitive = RipgrepSearchService.Search(
            ws.Root, "Alpha", Opt(rgPath: rgPath, caseSensitive: false));
        Assert.True(caseInsensitive.Succeeded, caseInsensitive.Error);
        Assert.Equal(["a.cs", "b.txt"], caseInsensitive.Hits.Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());

        ContentSearchOutcome globs = RipgrepSearchService.Search(
            ws.Root, "needle", Opt(rgPath: rgPath, globs: ["*.cs"]));
        Assert.True(globs.Succeeded, globs.Error);
        Assert.Equal(["a.cs"], globs.Hits.Select(h => h.Name).ToArray());

        ContentSearchOutcome literal = RipgrepSearchService.Search(
            ws.Root, "a+b", Opt(rgPath: rgPath, regex: true, fixedStrings: true));
        Assert.True(literal.Succeeded, literal.Error);
        Assert.Equal(["literal.txt"], literal.Hits.Select(h => h.Name).ToArray());

        ContentSearchOutcome fixedPhrase = RipgrepSearchService.Search(
            ws.Root, "hello world", Opt(rgPath: rgPath, fixedStrings: true));
        Assert.True(fixedPhrase.Succeeded, fixedPhrase.Error);
        Assert.Empty(fixedPhrase.Hits);

        ContentSearchOutcome optionsOnly = RipgrepSearchService.Search(new ContentSearchOptions
        {
            Query = "needle",
            Roots = [ws.Root],
            RipgrepPath = rgPath,
            MaxResults = 50,
        });
        Assert.True(optionsOnly.Succeeded, optionsOnly.Error);
        Assert.Contains(optionsOnly.Hits, h => h.Name == "a.cs");

        ContentSearchOutcome limited = RipgrepSearchService.Search(
            ws.Root, "needle", Opt(rgPath: rgPath, maxResults: 1));
        Assert.True(limited.Succeeded, limited.Error);
        Assert.Single(limited.Hits);
        Assert.True(limited.Truncated);

        ContentSearchOutcome context = RipgrepSearchService.Search(
            ws.Root, "needle", Opt(rgPath: rgPath, contextLines: 2));
        Assert.True(context.Succeeded, context.Error);
        ContentSearchHit contextHit = context.Hits.Single(h => h.Name == "a.cs");
        Assert.Equal(1, contextHit.LineNumber);
        Assert.Equal(7, contextHit.Column);
        Assert.Contains("needle", contextHit.Snippet);
        Assert.Empty(contextHit.ContextBefore);
        Assert.Equal(["first"], contextHit.ContextAfter);
        ContentSearchOutcome contextFallback = RipgrepSearchService.Search(
            ws.Root, "needle", Opt(rgPath: ws.PathOf("missing-rg.exe"), contextLines: 2));
        Assert.True(contextFallback.Succeeded, contextFallback.Error);
        Assert.Equal("scan", contextFallback.Engine);
        ContentSearchHit fallbackHit = contextFallback.Hits.Single(h => h.Name == "a.cs");
        Assert.Empty(fallbackHit.ContextBefore);
        Assert.Equal(["first"], fallbackHit.ContextAfter);

        ContentSearchOutcome sized = RipgrepSearchService.Search(
            ws.Root, "needle", Opt(rgPath: rgPath, maxFileSizeBytes: 1000));
        Assert.True(sized.Succeeded, sized.Error);
        Assert.Contains(sized.Hits, h => h.Name == "small.txt");
        Assert.DoesNotContain(sized.Hits, h => h.Name == "large.txt");
    }

    [Fact]
    public void RealRg_MultipleRoots_DeduplicatesAndReportsMissingRoots()
    {
        if (!RequireRg(_output, out string rgPath)) return;

        using var ws = new TempWorkspace("rg-roots");
        string rootA = ws.Dir("rootA");
        string rootB = ws.Dir("rootB");
        string sub = ws.Dir("rootA/sub");
        string missing = ws.PathOf("missing-root");
        ws.Write("rootA/sub/note.txt", "needle shared");
        ws.Write("rootB/other.txt", "needle other");

        ContentSearchOutcome overlap = RipgrepSearchService.Search([rootA, sub], "needle", Opt(rgPath: rgPath));
        Assert.True(overlap.Succeeded, overlap.Error);
        ContentSearchHit hit = Assert.Single(overlap.Hits);
        Assert.Equal(PathUtil.NormalizeOrThrow(rootA), hit.Root);
        Assert.Equal(2, overlap.RootStatuses.Count);
        Assert.All(overlap.RootStatuses, s => Assert.Null(s.Error));

        ContentSearchOutcome partial = RipgrepSearchService.Search([missing, rootA, rootB], "needle", Opt(rgPath: rgPath));
        Assert.True(partial.Succeeded, partial.Error);
        Assert.Equal(2, partial.Hits.Count);
        Assert.Equal(3, partial.RootStatuses.Count);
        ContentSearchRootStatus bad = partial.RootStatuses.Single(s => s.Root == missing);
        Assert.False(bad.Searched);
        Assert.False(string.IsNullOrWhiteSpace(bad.Error));
        ContentSearchRootStatus good = partial.RootStatuses.Single(s => s.Root == PathUtil.NormalizeOrThrow(rootB));
        Assert.True(good.Searched);
        Assert.Equal(1, good.Hits);

        ContentSearchOutcome allMissing = RipgrepSearchService.Search([missing], "needle", Opt(rgPath: rgPath));
        Assert.False(allMissing.Succeeded);
        Assert.Equal(ContentSearchService.AllRootsUnavailableError, allMissing.Error);
        Assert.Empty(allMissing.Hits);
    }

    [Fact]
    public void RealRg_CancellationAndTimeout_ReturnPromptly()
    {
        if (!RequireRg(_output, out string rgPath)) return;

        using var ws = new TempWorkspace("rg-cancel");
        ws.Write("many.txt", string.Concat(Enumerable.Repeat("needle line\n", 60_000)));

        using (var pre = new CancellationTokenSource())
        {
            pre.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() =>
                RipgrepSearchService.Search(ws.Root, "needle", Opt(rgPath: rgPath), progress: null, pre.Token));
        }

        using (var mid = new CancellationTokenSource())
        {
            mid.CancelAfter(1);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.ThrowsAny<OperationCanceledException>(() =>
                RipgrepSearchService.Search(ws.Root, "needle", Opt(rgPath: rgPath), progress: null, mid.Token));
            sw.Stop();
            Assert.True(sw.ElapsedMilliseconds < 5000, $"cancellation took {sw.ElapsedMilliseconds} ms");
        }

        var timeoutWatch = System.Diagnostics.Stopwatch.StartNew();
        ContentSearchOutcome timedOut = RipgrepSearchService.Search(
            ws.Root, "needle", Opt(rgPath: rgPath, timeoutMs: 1));
        timeoutWatch.Stop();
        Assert.False(timedOut.Succeeded);
        Assert.NotNull(timedOut.Error);
        Assert.Contains("超时", timedOut.Error);
        Assert.True(timeoutWatch.ElapsedMilliseconds < 5000, $"timeout took {timeoutWatch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void LocalToolsSearchContent_RoutesThroughRg_AndFallsBackWithSameSmartFilterResults()
    {
        using var ws = new TempWorkspace("rg-local-tools");
        string root = ws.Dir("root");
        ws.Write("root/docs/notes.txt", "first line\nNeedle in a haystack\n");
        ws.Write("root/src/app.cs", "// needle here\nclass A {}\n");
        ws.Write("root/pic.png", "needle inside png");
        ws.Write("root/other.md", "# no match");

        bool hasRg = RequireRg(_output, out string rgPath);
        string missing = ws.PathOf("missing-rg.exe");

        LocalContentSearchResult viaDefault = LocalTools.SearchContent("needle", [root]);
        Assert.True(viaDefault.Succeeded, viaDefault.Error);
        Assert.Equal(hasRg ? "rg" : "scan", viaDefault.Engine);
        Assert.Equal(["app.cs", "notes.txt"], viaDefault.Hits.Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        LocalContentSearchHit notes = viaDefault.Hits.Single(h => h.Name == "notes.txt");
        Assert.Equal(2, notes.Line);
        Assert.Equal(1, notes.Column);
        Assert.Contains("Needle", notes.Snippet);
        Assert.Equal("needle", notes.MatchedTerm);

        LocalContentSearchResult filteredRg = LocalTools.SearchContent(
            "needle ext:cs", [root], 50, false, new ContentSearchOptions { RipgrepPath = hasRg ? rgPath : missing });
        LocalContentSearchResult filteredScan = LocalTools.SearchContent(
            "needle ext:cs", [root], 50, false, new ContentSearchOptions { RipgrepPath = missing });
        Assert.True(filteredRg.Succeeded, filteredRg.Error);
        Assert.True(filteredScan.Succeeded, filteredScan.Error);
        Assert.Equal(hasRg ? "rg" : "scan", filteredRg.Engine);
        Assert.Equal("scan", filteredScan.Engine);
        Assert.Equal(["app.cs"], filteredRg.Hits.Select(h => h.Name).ToArray());
        Assert.Equal(["app.cs"], filteredScan.Hits.Select(h => h.Name).ToArray());
        Assert.Contains("扩展名", filteredRg.FilterSummary);
        Assert.Contains("扩展名", filteredScan.FilterSummary);

        string optionsRoot = ws.Dir("options-root");
        ws.Write("options-root/a.cs", "Alpha needle\n");
        ws.Write("options-root/b.txt", "alpha needle\n");
        LocalContentSearchResult regexRg = LocalTools.SearchContent(
            "Alpha\\s+needle", [optionsRoot], 50, false,
            new ContentSearchOptions { Regex = true, CaseSensitive = true, RipgrepPath = hasRg ? rgPath : missing });
        LocalContentSearchResult regexScan = LocalTools.SearchContent(
            "Alpha\\s+needle", [optionsRoot], 50, false,
            new ContentSearchOptions { Regex = true, CaseSensitive = true, RipgrepPath = missing });
        Assert.True(regexRg.Succeeded, regexRg.Error);
        Assert.True(regexScan.Succeeded, regexScan.Error);
        Assert.Equal(["a.cs"], regexRg.Hits.Select(h => h.Name).ToArray());
        Assert.Equal(["a.cs"], regexScan.Hits.Select(h => h.Name).ToArray());

        LocalContentSearchResult globRg = LocalTools.SearchContent(
            "needle", [optionsRoot], 50, false,
            new ContentSearchOptions { Globs = ["*.txt"], RipgrepPath = hasRg ? rgPath : missing });
        LocalContentSearchResult globScan = LocalTools.SearchContent(
            "needle", [optionsRoot], 50, false,
            new ContentSearchOptions { Globs = ["*.txt"], RipgrepPath = missing });
        Assert.True(globRg.Succeeded, globRg.Error);
        Assert.True(globScan.Succeeded, globScan.Error);
        Assert.Equal(["b.txt"], globRg.Hits.Select(h => h.Name).ToArray());
        Assert.Equal(["b.txt"], globScan.Hits.Select(h => h.Name).ToArray());

        string contextRoot = ws.Dir("context-root");
        ws.Write("context-root/note.txt", "before line\nneedle here\nafter line\n");
        LocalContentSearchResult contextRg = LocalTools.SearchContent(
            "needle", [contextRoot], 50, false,
            new ContentSearchOptions { ContextLines = 1, RipgrepPath = hasRg ? rgPath : missing });
        LocalContentSearchResult contextScan = LocalTools.SearchContent(
            "needle", [contextRoot], 50, false,
            new ContentSearchOptions { ContextLines = 1, RipgrepPath = missing });
        Assert.True(contextRg.Succeeded, contextRg.Error);
        Assert.True(contextScan.Succeeded, contextScan.Error);
        Assert.Equal(["before line"], contextRg.Hits[0].ContextBefore);
        Assert.Equal(["after line"], contextRg.Hits[0].ContextAfter);
        Assert.Equal(["before line"], contextScan.Hits[0].ContextBefore);
        Assert.Equal(["after line"], contextScan.Hits[0].ContextAfter);
    }
}
