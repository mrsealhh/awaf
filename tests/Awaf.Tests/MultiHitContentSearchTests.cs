using System.Text;
using Awaf.Core;
using Xunit.Abstractions;

namespace Awaf.Tests;

public sealed class MultiHitContentSearchTests
{
    readonly ITestOutputHelper _output;

    public MultiHitContentSearchTests(ITestOutputHelper output) => _output = output;

    static ContentSearchOptions Opt(
        int maxHitsPerFile = 1,
        int maxResults = 100,
        bool regex = false,
        bool fixedStrings = false,
        bool caseSensitive = false,
        IReadOnlyList<string>? globs = null,
        int contextLines = 0,
        string? rgPath = null) => new()
        {
            MaxHitsPerFile = maxHitsPerFile,
            MaxResults = maxResults,
            Regex = regex,
            FixedStrings = fixedStrings,
            CaseSensitive = caseSensitive,
            Globs = globs,
            ContextLines = contextLines,
            RipgrepPath = rgPath,
        };

    static bool RequireRg(ITestOutputHelper output, out string rgPath)
    {
        if (RipgrepSearchService.TryResolvePath(out rgPath)) return true;
        output.WriteLine("rg.exe not available; skipping real-rg multi-hit test (fallback tests still run).");
        return false;
    }

    static string Describe(ContentSearchHit hit) =>
        string.Join("|",
            hit.Name,
            hit.Root,
            hit.RelativeFolder,
            hit.LineNumber.ToString(),
            hit.Column.ToString(),
            hit.Snippet,
            hit.MatchStart.ToString(),
            hit.MatchLength.ToString(),
            hit.MatchedTerm,
            hit.Score.ToString(),
            string.Join("\u001e", hit.ContextBefore),
            string.Join("\u001e", hit.ContextAfter));

    [Fact]
    public void Scan_MultiHit_ReturnsUpToMaxPerFileOrderedByOccurrence_AndDefaultStaysSingle()
    {
        using var ws = new TempWorkspace("multihit-scan");
        ws.Write("a.txt", "needle first\nplain\nxx needle yy needle\nplain\nNEEDLE end\n");

        ContentSearchOutcome defaultOutcome = ContentSearchService.Search(ws.Root, "needle", Opt());
        ContentSearchHit defaultHit = Assert.Single(defaultOutcome.Hits);
        Assert.Equal(1, defaultHit.LineNumber);
        Assert.Equal(1, defaultHit.Column);
        Assert.False(defaultOutcome.Truncated);

        ContentSearchOutcome two = ContentSearchService.Search(ws.Root, "needle", Opt(maxHitsPerFile: 2));
        Assert.True(two.Succeeded, two.Error);
        Assert.Equal(2, two.Hits.Count);
        Assert.All(two.Hits, h => Assert.Equal("a.txt", h.Name));
        Assert.Equal(1, two.Hits[0].LineNumber);
        Assert.Equal(1, two.Hits[0].Column);
        Assert.Equal(1, two.Hits[0].Score);
        Assert.Equal(3, two.Hits[1].LineNumber);
        Assert.Equal(4, two.Hits[1].Column);
        Assert.Equal(2, two.Hits[1].Score);
        Assert.Equal("needle", two.Hits[1].Snippet.Substring(two.Hits[1].MatchStart, two.Hits[1].MatchLength));
        Assert.False(two.Truncated);

        ContentSearchOutcome all = ContentSearchService.Search(ws.Root, "needle", Opt(maxHitsPerFile: 10));
        Assert.Equal(4, all.Hits.Count);
        Assert.Equal([1, 3, 3, 5], all.Hits.Select(h => h.LineNumber).ToArray());
        Assert.Equal([1, 4, 14, 1], all.Hits.Select(h => h.Column).ToArray());
        Assert.Equal([1, 2, 2, 2], all.Hits.Select(h => h.Score).ToArray());
        Assert.False(all.Truncated);

        // Clamp below 1 behaves as 1.
        ContentSearchOutcome clampedLow = ContentSearchService.Search(ws.Root, "needle", Opt(maxHitsPerFile: 0));
        Assert.Single(clampedLow.Hits);
    }

    [Fact]
    public void Scan_MultiTermMultiHit_RequiresAllTerms_DedupesSamePosition_AndOrdersByOccurrence()
    {
        using var ws = new TempWorkspace("multihit-terms");
        ws.Write("a.txt", "abc x ab abc\n");

        ContentSearchOutcome outcome = ContentSearchService.Search(ws.Root, "ab abc", Opt(maxHitsPerFile: 10));
        Assert.True(outcome.Succeeded, outcome.Error);
        Assert.Equal(3, outcome.Hits.Count);
        Assert.Equal([1, 7, 10], outcome.Hits.Select(h => h.Column).ToArray());
        // At the same start offset the earlier query term wins, matching single-hit tie behavior.
        Assert.Equal(["ab", "ab", "ab"], outcome.Hits.Select(h => h.MatchedTerm).ToArray());

        ContentSearchOutcome missingTerm = ContentSearchService.Search(ws.Root, "ab missing", Opt(maxHitsPerFile: 10));
        Assert.Empty(missingTerm.Hits);

        ContentSearchOutcome firstTwo = ContentSearchService.Search(ws.Root, "ab abc", Opt(maxHitsPerFile: 2));
        Assert.Equal([1, 7], firstTwo.Hits.Select(h => h.Column).ToArray());
    }

    [Fact]
    public void Scan_MaxResults_CapsTotalHits_AndPerFileLimitDoesNotSetTruncated()
    {
        using var ws = new TempWorkspace("multihit-caps");
        ws.Write("a.txt", string.Concat(Enumerable.Repeat("needle\n", 5)));
        ws.Write("b.txt", string.Concat(Enumerable.Repeat("needle\n", 5)));

        ContentSearchOutcome cappedPerFile = ContentSearchService.Search(ws.Root, "needle", Opt(maxHitsPerFile: 3));
        Assert.True(cappedPerFile.Succeeded, cappedPerFile.Error);
        Assert.Equal(6, cappedPerFile.Hits.Count);
        Assert.Equal(3, cappedPerFile.Hits.Count(h => h.Name == "a.txt"));
        Assert.Equal(3, cappedPerFile.Hits.Count(h => h.Name == "b.txt"));
        Assert.False(cappedPerFile.Truncated);

        ContentSearchOutcome cappedTotal = ContentSearchService.Search(ws.Root, "needle", Opt(maxHitsPerFile: 3, maxResults: 4));
        Assert.True(cappedTotal.Succeeded, cappedTotal.Error);
        Assert.Equal(4, cappedTotal.Hits.Count);
        Assert.True(cappedTotal.Truncated);

        ContentSearchOutcome oneFileCap = ContentSearchService.Search(ws.Root, "needle", Opt(maxHitsPerFile: 3, maxResults: 2));
        Assert.True(oneFileCap.Truncated);
        Assert.Equal(2, oneFileCap.Hits.Count);
    }

    [Fact]
    public void Scan_MultiHit_ContextRegexFixedAndGlobs()
    {
        using var ws = new TempWorkspace("multihit-options");
        ws.Write("code.cs", "l1\nfoo1 here\nl3\nl4\nfoo22 here\nl6\nfoo333 here\n");
        ws.Write("skip.txt", "foo1 here\n");

        ContentSearchOutcome context = ContentSearchService.Search(ws.Root, "foo\\d+",
            Opt(regex: true, maxHitsPerFile: 3, contextLines: 1, globs: ["*.cs"]));
        Assert.True(context.Succeeded, context.Error);
        Assert.Equal(3, context.Hits.Count);
        Assert.Equal([2, 5, 7], context.Hits.Select(h => h.LineNumber).ToArray());
        Assert.Equal(["l1"], context.Hits[0].ContextBefore.ToArray());
        Assert.Equal(["l3"], context.Hits[0].ContextAfter.ToArray());
        Assert.Equal(["l4"], context.Hits[1].ContextBefore.ToArray());
        Assert.Equal(["l6"], context.Hits[1].ContextAfter.ToArray());
        Assert.Equal(["l6"], context.Hits[2].ContextBefore.ToArray());
        Assert.Empty(context.Hits[2].ContextAfter);
        Assert.All(context.Hits, h => Assert.Equal("foo\\d+", h.MatchedTerm));
        Assert.Equal("foo1", context.Hits[0].Snippet.Substring(context.Hits[0].MatchStart, context.Hits[0].MatchLength));
        Assert.Equal("foo22", context.Hits[1].Snippet.Substring(context.Hits[1].MatchStart, context.Hits[1].MatchLength));

        ContentSearchOutcome glob = ContentSearchService.Search(ws.Root, "foo\\d+",
            Opt(regex: true, maxHitsPerFile: 3, globs: ["*.cs"]));
        Assert.Equal(3, glob.Hits.Count);
        Assert.All(glob.Hits, h => Assert.Equal("code.cs", h.Name));

        ContentSearchOutcome caseSensitive = ContentSearchService.Search(ws.Root, "FOO\\d+",
            Opt(regex: true, caseSensitive: true, maxHitsPerFile: 3, globs: ["*.cs"]));
        Assert.Empty(caseSensitive.Hits);

        ContentSearchOutcome fixedOutcome = ContentSearchService.Search(ws.Root, "a+a",
            Opt(fixedStrings: true, maxHitsPerFile: 2));
        Assert.True(fixedOutcome.Succeeded, fixedOutcome.Error);

        using var ws2 = new TempWorkspace("multihit-fixed");
        ws2.Write("lit.txt", "a+a then a+a and a+a\n");
        ContentSearchOutcome fixedHits = ContentSearchService.Search(ws2.Root, "a+a", Opt(fixedStrings: true, maxHitsPerFile: 2));
        Assert.Equal(2, fixedHits.Hits.Count);
        Assert.Equal([1, 10], fixedHits.Hits.Select(h => h.Column).ToArray());
    }

    [Fact]
    public void Scan_MultiHit_CjkUtf16_AndSkipsBinaryMedia()
    {
        using var ws = new TempWorkspace("multihit-encoding");
        ws.Write("cjk.txt", "第一行\n中文关键词 关键词\n");
        ws.WriteBytes("utf16.txt", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("关键词 一\n关键词 二\n")]);
        ws.WriteBytes("zero.bin", [.. Encoding.UTF8.GetBytes("needle needle"), 0, 1, 2]);
        ws.Write("pic.png", "needle needle");

        ContentSearchOutcome cjk = ContentSearchService.Search(ws.Root, "关键词", Opt(maxHitsPerFile: 2));
        Assert.True(cjk.Succeeded, cjk.Error);
        Assert.Equal(2, cjk.Hits.Count(h => h.Name == "cjk.txt"));
        Assert.Equal([3, 7], cjk.Hits.Where(h => h.Name == "cjk.txt").Select(h => h.Column).ToArray());
        Assert.Equal(2, cjk.Hits.Count(h => h.Name == "utf16.txt"));
        Assert.Equal([1, 2], cjk.Hits.Where(h => h.Name == "utf16.txt").Select(h => h.LineNumber).ToArray());
        Assert.Equal([1, 1], cjk.Hits.Where(h => h.Name == "utf16.txt").Select(h => h.Column).ToArray());

        ContentSearchOutcome needles = ContentSearchService.Search(ws.Root, "needle", Opt(maxHitsPerFile: 5));
        Assert.True(needles.Succeeded, needles.Error);
        Assert.Empty(needles.Hits);
    }

    [Fact]
    public void RipgrepAndScan_MultiHit_ProduceEquivalentHits_WhenRgAvailable()
    {
        if (!RequireRg(_output, out string rgPath)) return;

        using var ws = new TempWorkspace("multihit-rg-equivalence");
        string missing = ws.PathOf("missing-rg.exe");
        ws.Write("docs/a.txt", "needle one\nplain\nneedle two needle three\n");
        ws.Write("docs/b.md", "first needle\nsecond Needle\n");
        ws.Write("src/c.cs", "// needle alpha\nint needle = 1; // needle beta\n");
        ws.Write("src/skip.txt", "needle in txt\n");
        ws.Write("cjk.txt", "中文 needle 一\nneedle 二\n");
        ws.WriteBytes("utf16.txt", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("needle u1\nneedle u2\n")]);
        ws.WriteBytes("zero.bin", [.. Encoding.UTF8.GetBytes("needle needle"), 0, 1, 2]);
        ws.Write("pic.png", "needle needle");

        void AssertEquivalent(ContentSearchOptions baseOptions, string[] terms, bool regex = false)
        {
            ContentSearchOptions rgOptions = new()
            {
                MaxResults = baseOptions.MaxResults,
                MaxHitsPerFile = baseOptions.MaxHitsPerFile,
                Regex = baseOptions.Regex,
                FixedStrings = baseOptions.FixedStrings,
                CaseSensitive = baseOptions.CaseSensitive,
                Globs = baseOptions.Globs,
                ContextLines = baseOptions.ContextLines,
                RipgrepPath = rgPath,
            };
            ContentSearchOptions scanOptions = new()
            {
                MaxResults = baseOptions.MaxResults,
                MaxHitsPerFile = baseOptions.MaxHitsPerFile,
                Regex = baseOptions.Regex,
                FixedStrings = baseOptions.FixedStrings,
                CaseSensitive = baseOptions.CaseSensitive,
                Globs = baseOptions.Globs,
                ContextLines = baseOptions.ContextLines,
                RipgrepPath = missing,
            };
            string query = string.Join(' ', terms);

            ContentSearchOutcome viaRg = RipgrepSearchService.Search(ws.Root, query, rgOptions);
            ContentSearchOutcome viaScan = ContentSearchService.Search(ws.Root, query, scanOptions);
            ContentSearchOutcome viaRgFallback = RipgrepSearchService.Search(ws.Root, query, scanOptions);
            Assert.True(viaRg.Succeeded, viaRg.Error);
            Assert.True(viaScan.Succeeded, viaScan.Error);
            Assert.Equal("rg", viaRg.Engine);
            Assert.Equal("scan", viaScan.Engine);
            Assert.Equal("scan", viaRgFallback.Engine);
            Assert.Equal(viaScan.Hits.Select(Describe).ToArray(), viaRg.Hits.Select(Describe).ToArray());
            Assert.Equal(viaScan.Hits.Select(Describe).ToArray(), viaRgFallback.Hits.Select(Describe).ToArray());
            Assert.Equal(viaScan.Truncated, viaRg.Truncated);
        }

        AssertEquivalent(Opt(maxHitsPerFile: 3), ["needle"]);
        AssertEquivalent(Opt(maxHitsPerFile: 2), ["needle"]);
        AssertEquivalent(Opt(maxHitsPerFile: 3, contextLines: 1), ["needle"]);
        AssertEquivalent(Opt(maxHitsPerFile: 3, regex: true), ["needle [a-z]+"]);
        AssertEquivalent(Opt(maxHitsPerFile: 3, caseSensitive: true), ["Needle"]);
        AssertEquivalent(Opt(maxHitsPerFile: 3, globs: ["*.cs", "*.txt"]), ["needle"]);
        AssertEquivalent(Opt(maxHitsPerFile: 3, fixedStrings: true), ["needle"]);

        // Default behavior through the ripgrep engine still returns one hit per file.
        ContentSearchOutcome defaultViaRg = RipgrepSearchService.Search(ws.Root, "needle", Opt(rgPath: rgPath));
        Assert.True(defaultViaRg.Succeeded, defaultViaRg.Error);
        Assert.Equal("rg", defaultViaRg.Engine);
        Assert.Equal(defaultViaRg.Hits.Count, defaultViaRg.Hits.Select(h => h.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains(defaultViaRg.Hits, h => h.Name == "a.txt" && h.LineNumber == 1);

        // Multi-hit through the ripgrep engine returns several hits for the same file.
        ContentSearchOutcome multiViaRg = RipgrepSearchService.Search(ws.Root, "needle", Opt(maxHitsPerFile: 3, rgPath: rgPath));
        Assert.True(multiViaRg.Succeeded, multiViaRg.Error);
        Assert.Equal(3, multiViaRg.Hits.Count(h => h.Name == "a.txt"));
        Assert.Equal([1, 3, 3], multiViaRg.Hits.Where(h => h.Name == "a.txt").Select(h => h.LineNumber).ToArray());
        Assert.Equal([1, 1, 12], multiViaRg.Hits.Where(h => h.Name == "a.txt").Select(h => h.Column).ToArray());

        using var single = new TempWorkspace("multihit-rg-cap");
        single.Write("only.txt", "needle\nneedle\nneedle\n");
        ContentSearchOutcome capped = RipgrepSearchService.Search(
            single.Root, "needle", Opt(maxHitsPerFile: 3, maxResults: 2, rgPath: rgPath));
        Assert.True(capped.Succeeded, capped.Error);
        Assert.Equal("rg", capped.Engine);
        Assert.Equal(2, capped.Hits.Count);
        Assert.True(capped.Truncated);
    }

    [Fact]
    public void LocalTools_MultiHit_CarriesOptionsThroughCloneAndJson()
    {
        using var ws = new TempWorkspace("multihit-local-tools");
        ws.Write("a.txt", "needle one\nneedle two\nneedle three\n");
        string missing = ws.PathOf("missing-rg.exe");

        LocalContentSearchResult result = LocalTools.SearchContent(
            "needle", [ws.Root], 50, false,
            new ContentSearchOptions { MaxHitsPerFile = 3, RipgrepPath = missing });
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("scan", result.Engine);
        Assert.Equal(3, result.MaxHitsPerFile);
        Assert.Equal(3, result.Hits.Count);
        Assert.All(result.Hits, h => Assert.Equal("a.txt", h.Name));
        Assert.Equal([1, 2, 3], result.Hits.Select(h => h.Line).ToArray());

        // Out-of-range options clamp to 1..20.
        LocalContentSearchResult clamped = LocalTools.SearchContent(
            "needle", [ws.Root], 50, false,
            new ContentSearchOptions { MaxHitsPerFile = 999, RipgrepPath = missing });
        Assert.Equal(20, clamped.MaxHitsPerFile);
        Assert.Equal(3, clamped.Hits.Count);

        string json = LocalJson.Serialize(result);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(3, doc.RootElement.GetProperty("maxHitsPerFile").GetInt32());
        Assert.Equal(3, doc.RootElement.GetProperty("hits").GetArrayLength());
        Assert.All(doc.RootElement.GetProperty("hits").EnumerateArray(), h =>
        {
            Assert.Equal("a.txt", h.GetProperty("name").GetString());
            Assert.True(h.GetProperty("line").GetInt32() >= 1);
        });
    }
}
