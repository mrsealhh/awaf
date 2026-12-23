using System.Diagnostics;
using System.Text;
using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;
using Xunit.Abstractions;

namespace Awaf.Tests;

public sealed class ContentSearchTests
{
    readonly ITestOutputHelper _output;

    public ContentSearchTests(ITestOutputHelper output) => _output = output;

    static ContentSearchOptions Opt(
        int maxResults = 100,
        bool includeHidden = false,
        int maxFileBytes = 8 * 1024 * 1024,
        int maxScanBytesPerFile = 512 * 1024,
        long maxTotalScannedBytes = 128L * 1024 * 1024,
        int maxEntries = 50_000,
        int maxDepth = 32,
        int parallelism = 2,
        int snippetLength = 120,
        DateTime? now = null) => new()
        {
            MaxResults = maxResults,
            IncludeHidden = includeHidden,
            MaxFileBytes = maxFileBytes,
            MaxScanBytesPerFile = maxScanBytesPerFile,
            MaxTotalScannedBytes = maxTotalScannedBytes,
            MaxEntries = maxEntries,
            MaxDepth = maxDepth,
            Parallelism = parallelism,
            SnippetLength = snippetLength,
            Now = now,
        };

    static AwafStore NewStore(string indexDirectory)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false, indexDirectory: indexDirectory);
    }

    static bool WaitContentDone(HeadlessApp app, AwafStore store, string query, int minResults = 0, int timeoutMs = 15000) =>
        app.WaitUntil(() =>
            string.Equals(store.QuickSearchQuery.Peek(), query, StringComparison.Ordinal) &&
            !store.QuickSearchLoading.Peek() &&
            store.QuickSearchContentResults.Peek().Count >= minResults, timeoutMs);

    // ---- Core content search ------------------------------------------------------------------------

    [Fact]
    public void SingleTerm_MatchesCaseInsensitive_LineColumnSnippetAndOffsets()
    {
        using var ws = new TempWorkspace("content-single");
        ws.Write("a.txt", "first line\n  Hello NEEDLE world  \nlast");

        ContentSearchOutcome outcome = ContentSearchService.Search(ws.Root, "needle", Opt());

        Assert.True(outcome.Succeeded);
        Assert.Null(outcome.Error);
        Assert.Equal(["needle"], outcome.Terms.ToArray());
        ContentSearchHit hit = Assert.Single(outcome.Hits);
        Assert.Equal("a.txt", hit.Name);
        Assert.Equal(2, hit.LineNumber);
        Assert.Equal(9, hit.Column);
        Assert.Equal("Hello NEEDLE world", hit.Snippet);
        Assert.Equal(6, hit.MatchStart);
        Assert.Equal(6, hit.MatchLength);
        Assert.Equal("NEEDLE", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
        Assert.Equal("needle", hit.MatchedTerm);
        Assert.Equal(2, hit.Score);
        Assert.Equal(1, outcome.ScannedFiles);
        Assert.True(outcome.ScannedBytes > 0);
        Assert.Equal(1, outcome.DirectoriesScanned);
        Assert.False(outcome.Truncated);
        Assert.True(outcome.Elapsed >= TimeSpan.Zero);
        ContentSearchRootStatus status = Assert.Single(outcome.RootStatuses);
        Assert.Equal(PathUtil.NormalizeOrThrow(ws.Root), status.Root);
        Assert.True(status.Searched);
        Assert.Equal(1, status.Hits);
        Assert.Null(status.Error);
    }

    [Fact]
    public void MultiTerm_RequiresAllTerms_AndHighlightsEarliestOccurrence()
    {
        using var ws = new TempWorkspace("content-multi");
        ws.Write("both.txt", "alpha\nbeta");
        ws.Write("only-alpha.txt", "alpha only");
        ws.Write("order.txt", "beta then alpha");

        ContentSearchOutcome outcome = ContentSearchService.Search(ws.Root, "ALPHA beta", Opt());

        Assert.True(outcome.Succeeded);
        Assert.Equal(["ALPHA", "beta"], outcome.Terms.ToArray());
        Assert.Equal(["both.txt", "order.txt"], outcome.Hits.Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        ContentSearchHit order = outcome.Hits.Single(h => h.Name == "order.txt");
        Assert.Equal("beta", order.MatchedTerm);
        Assert.Equal(0, order.MatchStart);
        Assert.Equal("beta then alpha", order.Snippet);

        ContentSearchOutcome none = ContentSearchService.Search(ws.Root, "alpha missing-term", Opt());
        Assert.Empty(none.Hits);
        Assert.True(none.Succeeded);
    }

    [Fact]
    public void QuotedPhrase_MatchesSubstring_AndPartialWordsStillMatch()
    {
        using var ws = new TempWorkspace("content-phrase");
        ws.Write("p.txt", "say hello world today\nhello brave world");
        ws.Write("q.txt", "hello world");

        ContentSearchOutcome phrase = ContentSearchService.Search(ws.Root, "\"hello world\"", Opt());
        Assert.True(phrase.Succeeded);
        Assert.Equal(["hello world"], phrase.Terms.ToArray());
        Assert.Equal(2, phrase.Hits.Count);
        Assert.All(phrase.Hits, h =>
        {
            Assert.Equal("hello world", h.MatchedTerm);
            Assert.Contains("hello world", h.Snippet);
        });

        ContentSearchOutcome partial = ContentSearchService.Search(ws.Root, "ell", Opt());
        Assert.Equal(2, partial.Hits.Count);
        Assert.All(partial.Hits, h => Assert.Equal("ell", h.MatchedTerm));
    }

    [Fact]
    public void LineColumn_HandlesCrLfAndLoneCr()
    {
        using var ws = new TempWorkspace("content-lines");
        ws.WriteBytes("crlf.txt", Encoding.UTF8.GetBytes("a\r\nbb\r\ncc needle\r\ndd"));
        ws.WriteBytes("cr.txt", Encoding.UTF8.GetBytes("x\ry needle"));

        ContentSearchOutcome outcome = ContentSearchService.Search(ws.Root, "needle", Opt());

        Assert.True(outcome.Succeeded);
        Assert.Equal(2, outcome.Hits.Count);
        ContentSearchHit crlf = outcome.Hits.Single(h => h.Name == "crlf.txt");
        Assert.Equal(3, crlf.LineNumber);
        Assert.Equal(4, crlf.Column);
        Assert.Equal("cc needle", crlf.Snippet);
        Assert.Equal(3, crlf.MatchStart);
        ContentSearchHit cr = outcome.Hits.Single(h => h.Name == "cr.txt");
        Assert.Equal(2, cr.LineNumber);
        Assert.Equal(3, cr.Column);
        Assert.Equal("y needle", cr.Snippet);
        Assert.Equal(2, cr.MatchStart);
    }

    [Fact]
    public void Snippet_LongLine_IsClippedAroundMatchWithValidOffsets()
    {
        using var ws = new TempWorkspace("content-snippet");
        string line = new string('x', 300) + " NEEDLE " + new string('y', 300);
        ws.Write("long.txt", "head\n" + line + "\ntail");

        ContentSearchOutcome outcome = ContentSearchService.Search(ws.Root, "needle", Opt());
        ContentSearchHit hit = Assert.Single(outcome.Hits);

        Assert.Equal(2, hit.LineNumber);
        Assert.True(hit.Snippet.Length <= 120, $"snippet length {hit.Snippet.Length}");
        Assert.StartsWith("…", hit.Snippet);
        Assert.EndsWith("…", hit.Snippet);
        Assert.True(hit.MatchStart >= 0);
        Assert.True(hit.MatchLength > 0);
        Assert.True(hit.MatchStart + hit.MatchLength <= hit.Snippet.Length);
        Assert.Equal("NEEDLE", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
        Assert.Equal("NEEDLE", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
        Assert.Contains("x", hit.Snippet);
        Assert.Contains("y", hit.Snippet);
    }

    [Fact]
    public void Utf8Bom_AndUtf16LeAndBeBom_AreDecodedAndMatched()
    {
        using var ws = new TempWorkspace("content-encodings");
        ws.WriteBytes("utf8bom.txt", [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("中文 needle 内容\n")]);
        ws.WriteBytes("utf16le.txt", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("line1\nneedle utf16le")]);
        ws.WriteBytes("utf16be.txt", [.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes("needle utf16be")]);

        ContentSearchOutcome outcome = ContentSearchService.Search(ws.Root, "needle", Opt());

        Assert.True(outcome.Succeeded);
        Assert.Equal(3, outcome.ScannedFiles);
        Assert.Equal(3, outcome.Hits.Count);
        ContentSearchHit utf8 = outcome.Hits.Single(h => h.Name == "utf8bom.txt");
        Assert.Equal(1, utf8.LineNumber);
        Assert.Equal(4, utf8.Column);
        Assert.Contains("中文 needle 内容", utf8.Snippet);
        Assert.Equal("needle", utf8.Snippet.Substring(utf8.MatchStart, utf8.MatchLength));
        ContentSearchHit le = outcome.Hits.Single(h => h.Name == "utf16le.txt");
        Assert.Equal(2, le.LineNumber);
        Assert.Equal(1, le.Column);
        Assert.Contains("needle utf16le", le.Snippet);
        ContentSearchHit be = outcome.Hits.Single(h => h.Name == "utf16be.txt");
        Assert.Equal(1, be.LineNumber);
        Assert.Equal(1, be.Column);
        Assert.Contains("needle utf16be", be.Snippet);
    }

    [Fact]
    public void NonUtf8_FallbackOnlyForTextLikeOrTextSample()
    {
        using var ws = new TempWorkspace("content-fallback");
        ws.WriteBytes("ansi.txt", [0xE9, (byte)' ', (byte)'n', (byte)'e', (byte)'e', (byte)'d', (byte)'l', (byte)'e']);
        ws.WriteBytes("unknown.rst", Encoding.UTF8.GetBytes("rst needle text"));
        ws.WriteBytes("binary.xyz", [0x01, 0x02, 0xE9, (byte)' ', (byte)'n', (byte)'e', (byte)'e', (byte)'d', (byte)'l', (byte)'e']);

        ContentSearchOutcome outcome = ContentSearchService.Search(ws.Root, "needle", Opt());

        Assert.True(outcome.Succeeded);
        Assert.Equal(["ansi.txt", "unknown.rst"], outcome.Hits.Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal(2, outcome.ScannedFiles);
        Assert.Contains("needle", outcome.Hits.Single(h => h.Name == "ansi.txt").Snippet);
    }

    [Fact]
    public void BinaryNulAndBinaryExtensions_AreSkipped_TextLikeSpecialsScanned()
    {
        using var ws = new TempWorkspace("content-binary");
        ws.WriteBytes("nul.txt", [.. Encoding.UTF8.GetBytes("needle"), 0, 1, 2]);
        ws.Write("pic.png", "needle");
        ws.Write("archive.zip", "needle");
        ws.Write("app.exe", "needle");
        ws.Write("song.mp3", "needle");
        ws.Write("doc.pdf", "needle");
        ws.Write("data.bin", "needle");
        ws.Write("vector.svg", "<svg>needle</svg>");
        ws.Write("table.csv", "a,needle");

        ContentSearchOutcome outcome = ContentSearchService.Search(ws.Root, "needle", Opt());

        Assert.True(outcome.Succeeded);
        Assert.Equal(["table.csv", "vector.svg"], outcome.Hits.Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal(2, outcome.ScannedFiles);
    }

    [Fact]
    public void HiddenFilesAndFolders_AreSkippedUnlessIncludeHidden()
    {
        using var ws = new TempWorkspace("content-hidden");
        ws.Write("visible.txt", "needle visible");
        string hiddenFile = ws.Write("hidden.txt", "needle hidden");
        File.SetAttributes(hiddenFile, FileAttributes.Hidden);
        string hiddenDir = ws.Dir("hidden-dir");
        ws.Write("hidden-dir/inside.txt", "needle inside hidden dir");
        File.SetAttributes(hiddenDir, FileAttributes.Hidden);

        ContentSearchOutcome visibleOnly = ContentSearchService.Search(ws.Root, "needle", Opt());
        Assert.True(visibleOnly.Succeeded);
        Assert.Equal(["visible.txt"], visibleOnly.Hits.Select(h => h.Name).ToArray());
        Assert.Equal(1, visibleOnly.ScannedFiles);

        ContentSearchOutcome withHidden = ContentSearchService.Search(ws.Root, "needle", Opt(includeHidden: true));
        Assert.True(withHidden.Succeeded);
        Assert.Equal(["hidden.txt", "inside.txt", "visible.txt"], withHidden.Hits.Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void ReparsePoints_AreSkipped()
    {
        using var ws = new TempWorkspace("content-reparse");
        string realDir = ws.Dir("real");
        ws.Write("real/target.txt", "needle in real folder");
        string linkDir = ws.PathOf("link");
        try
        {
            Directory.CreateSymbolicLink(linkDir, realDir);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            return;
        }

        ContentSearchOutcome outcome = ContentSearchService.Search(ws.Root, "needle", Opt());

        Assert.True(outcome.Succeeded);
        ContentSearchHit hit = Assert.Single(outcome.Hits);
        Assert.Equal(Path.Combine(realDir, "target.txt"), hit.Path, ignoreCase: true);
        Assert.Equal(["target.txt"], outcome.Hits.Select(h => h.Name).ToArray());
    }

    [Fact]
    public void Filters_MixedWithContentTerms_RestrictByExtensionKindSizeAndModified()
    {
        using var ws = new TempWorkspace("content-filters");
        string code = ws.Write("a.cs", "needle code");
        ws.Write("b.txt", "needle text");
        ws.Write("c.md", "needle docs");
        ws.Write("big.txt", "needle " + new string('x', 20_000));
        DateTime now = new(2026, 6, 15, 12, 0, 0);
        File.SetLastWriteTime(code, now);
        File.SetLastWriteTime(ws.PathOf("b.txt"), now.AddDays(-10));
        File.SetLastWriteTime(ws.PathOf("c.md"), now);
        File.SetLastWriteTime(ws.PathOf("big.txt"), now);

        ContentSearchOutcome ext = ContentSearchService.Search(ws.Root, "needle ext:cs", Opt(now: now));
        Assert.True(ext.Succeeded);
        Assert.Equal(["a.cs"], ext.Hits.Select(h => h.Name).ToArray());
        Assert.Contains("扩展名", ext.FilterSummary);

        ContentSearchOutcome multiExt = ContentSearchService.Search(ws.Root, "needle ext:cs,md", Opt(now: now));
        Assert.Equal(["a.cs", "c.md"], multiExt.Hits.Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());

        ContentSearchOutcome type = ContentSearchService.Search(ws.Root, "needle type:code", Opt(now: now));
        Assert.Equal(["a.cs"], type.Hits.Select(h => h.Name).ToArray());

        ContentSearchOutcome size = ContentSearchService.Search(ws.Root, "needle size:>10kb", Opt(now: now));
        Assert.Equal(["big.txt"], size.Hits.Select(h => h.Name).ToArray());

        ContentSearchOutcome modified = ContentSearchService.Search(ws.Root, "needle modified:today", Opt(now: now));
        Assert.Equal(["a.cs", "big.txt", "c.md"], modified.Hits.Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());

        ContentSearchOutcome malformed = ContentSearchService.Search(ws.Root, "needle size:abc", Opt(now: now));
        Assert.True(malformed.Succeeded);
        Assert.Empty(malformed.Hits);
        Assert.Contains(malformed.Warnings, w => w.Contains("无法识别的大小筛选", StringComparison.Ordinal));
        Assert.Equal(["needle", "size:abc"], malformed.Terms.ToArray());
    }

    [Fact]
    public void EmptyOrFilterOnlyQueries_ReturnFriendlyErrors()
    {
        using var ws = new TempWorkspace("content-errors");
        ws.Write("a.cs", "needle");

        ContentSearchOutcome empty = ContentSearchService.Search(ws.Root, "", Opt());
        Assert.False(empty.Succeeded);
        Assert.Equal(ContentSearchService.EmptyQueryError, empty.Error);
        Assert.Empty(empty.Hits);

        ContentSearchOutcome whitespace = ContentSearchService.Search(ws.Root, "   ", Opt());
        Assert.False(whitespace.Succeeded);
        Assert.Equal(ContentSearchService.EmptyQueryError, whitespace.Error);

        ContentSearchOutcome filterOnly = ContentSearchService.Search(ws.Root, "ext:cs", Opt());
        Assert.False(filterOnly.Succeeded);
        Assert.Equal(ContentSearchService.NoContentTermsError, filterOnly.Error);
        Assert.Empty(filterOnly.Terms);
        Assert.Contains("扩展名：cs", filterOnly.FilterSummary);

        ContentSearchOutcome severalFilters = ContentSearchService.Search(ws.Root, "size:>1kb modified:today", Opt());
        Assert.False(severalFilters.Succeeded);
        Assert.Equal(ContentSearchService.NoContentTermsError, severalFilters.Error);

        ContentSearchOutcome bogusFilter = ContentSearchService.Search(ws.Root, "type:bogus", Opt());
        Assert.True(bogusFilter.Succeeded);
        Assert.Equal(["type:bogus"], bogusFilter.Terms.ToArray());
        Assert.Contains(bogusFilter.Warnings, w => w.Contains("无法识别的类型筛选", StringComparison.Ordinal));
        Assert.Empty(bogusFilter.Hits);
    }

    [Fact]
    public void PerFileScanCap_SearchesOnlyFilePrefix()
    {
        using var ws = new TempWorkspace("content-filecap");
        ws.Write("prefix.txt", "prefix-needle " + new string('x', 2000));
        ws.Write("suffix.txt", new string('x', 2000) + " suffix-needle");

        ContentSearchOutcome early = ContentSearchService.Search(ws.Root, "prefix-needle", Opt(maxScanBytesPerFile: 512));
        Assert.True(early.Succeeded);
        Assert.Equal(["prefix.txt"], early.Hits.Select(h => h.Name).ToArray());

        ContentSearchOutcome late = ContentSearchService.Search(ws.Root, "suffix-needle", Opt(maxScanBytesPerFile: 512));
        Assert.True(late.Succeeded);
        Assert.Empty(late.Hits);
        Assert.Equal(2, late.ScannedFiles);
    }

    [Fact]
    public void MaxFileBytes_SkipsOversizedFilesWithWarning()
    {
        using var ws = new TempWorkspace("content-maxfile");
        ws.Write("small.txt", "needle small");
        ws.Write("large.txt", "needle " + new string('x', 3000));

        ContentSearchOutcome outcome = ContentSearchService.Search(ws.Root, "needle", Opt(maxFileBytes: 1024));

        Assert.True(outcome.Succeeded);
        Assert.Equal(["small.txt"], outcome.Hits.Select(h => h.Name).ToArray());
        Assert.Equal(1, outcome.ScannedFiles);
        Assert.False(outcome.Truncated);
        Assert.Contains(outcome.Warnings, w => w.Contains("大小上限", StringComparison.Ordinal) && w.Contains('1'));
    }

    [Fact]
    public void MaxResults_TruncatesAndSetsTruncated()
    {
        using var ws = new TempWorkspace("content-maxresults");
        for (int i = 0; i < 5; i++) ws.Write($"f{i}.txt", "needle here");
        for (int i = 0; i < 5; i++) ws.Write($"line1-{i}.txt", "needle");

        ContentSearchOutcome outcome = ContentSearchService.Search(ws.Root, "needle", Opt(maxResults: 2, parallelism: 1));

        Assert.True(outcome.Succeeded);
        Assert.Equal(2, outcome.Hits.Count);
        Assert.True(outcome.Truncated);
        Assert.True(outcome.Hits.Count <= 2);

        ContentSearchOutcome none = ContentSearchService.Search(ws.Root, "needle", Opt(maxResults: 0));
        Assert.Single(none.Hits);
        Assert.True(none.Truncated);
    }

    [Fact]
    public void MaxEntries_LimitsTraversalWithWarning()
    {
        using var ws = new TempWorkspace("content-maxentries");
        for (int i = 0; i < 10; i++) ws.Write($"f{i}.txt", "needle");

        ContentSearchOutcome outcome = ContentSearchService.Search(ws.Root, "needle", Opt(maxEntries: 3, parallelism: 1));

        Assert.True(outcome.Succeeded);
        Assert.True(outcome.Truncated);
        Assert.True(outcome.ScannedFiles <= 3);
        Assert.True(outcome.Hits.Count <= outcome.ScannedFiles);
        Assert.Contains(outcome.Warnings, w => w.Contains("条目上限", StringComparison.Ordinal));
    }

    [Fact]
    public void MaxTotalScannedBytes_StopsScanningWithWarning()
    {
        using var ws = new TempWorkspace("content-maxtotal");
        for (int i = 0; i < 5; i++) ws.Write($"f{i}.txt", "needle " + new string('x', 1000));

        ContentSearchOutcome outcome = ContentSearchService.Search(
            ws.Root, "needle", Opt(maxScanBytesPerFile: 1000, maxTotalScannedBytes: 1500, parallelism: 1));

        Assert.True(outcome.Succeeded);
        Assert.True(outcome.Truncated);
        Assert.Equal(1, outcome.ScannedFiles);
        Assert.Single(outcome.Hits);
        Assert.True(outcome.ScannedBytes <= 1500);
        Assert.Contains(outcome.Warnings, w => w.Contains("扫描字节上限", StringComparison.Ordinal));
    }

    [Fact]
    public void MaxDepth_LimitsSubdirectoriesWithWarning()
    {
        using var ws = new TempWorkspace("content-maxdepth");
        ws.Write("top.txt", "needle top");
        ws.Write("sub/mid.txt", "needle mid");
        ws.Write("sub/deep/bottom.txt", "needle bottom");

        ContentSearchOutcome depth0 = ContentSearchService.Search(ws.Root, "needle", Opt(maxDepth: 0));
        Assert.True(depth0.Succeeded);
        Assert.Equal(["top.txt"], depth0.Hits.Select(h => h.Name).ToArray());
        Assert.True(depth0.Truncated);
        Assert.Contains(depth0.Warnings, w => w.Contains("深度上限", StringComparison.Ordinal));

        ContentSearchOutcome depth1 = ContentSearchService.Search(ws.Root, "needle", Opt(maxDepth: 1));
        Assert.Equal(["mid.txt", "top.txt"], depth1.Hits.Select(h => h.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.True(depth1.Truncated);
    }

    [Fact]
    public void InaccessibleLockedFile_ProducesWarningAndContinues()
    {
        using var ws = new TempWorkspace("content-locked");
        ws.Write("locked.txt", "needle locked");
        ws.Write("ok.txt", "needle ok");
        using (new FileStream(ws.PathOf("locked.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            ContentSearchOutcome outcome = ContentSearchService.Search(ws.Root, "needle", Opt());
            Assert.True(outcome.Succeeded);
            Assert.Equal(["ok.txt"], outcome.Hits.Select(h => h.Name).ToArray());
            Assert.Equal(1, outcome.ScannedFiles);
            Assert.Contains(outcome.Warnings, w => w.Contains("无法读取文件", StringComparison.Ordinal) && w.Contains("locked.txt", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void MultipleRoots_DeduplicatesAndReportsMissingRoots()
    {
        using var ws = new TempWorkspace("content-roots");
        string rootA = ws.Dir("rootA");
        string rootB = ws.Dir("rootB");
        string sub = ws.Dir("rootA/sub");
        ws.Write("rootA/sub/note.txt", "needle shared");
        string missing = ws.PathOf("missing-root");

        ContentSearchOutcome overlap = ContentSearchService.Search([rootA, sub], "needle", Opt());
        Assert.True(overlap.Succeeded);
        ContentSearchHit hit = Assert.Single(overlap.Hits);
        Assert.Equal(PathUtil.NormalizeOrThrow(rootA), hit.Root);
        Assert.Equal(2, overlap.RootStatuses.Count);
        Assert.All(overlap.RootStatuses, s => Assert.Null(s.Error));

        ContentSearchOutcome partial = ContentSearchService.Search([missing, rootA], "needle", Opt());
        Assert.True(partial.Succeeded);
        Assert.Null(partial.Error);
        Assert.Single(partial.Hits);
        Assert.Equal(2, partial.RootStatuses.Count);
        ContentSearchRootStatus bad = partial.RootStatuses.Single(s => s.Root == missing);
        Assert.False(bad.Searched);
        Assert.False(string.IsNullOrWhiteSpace(bad.Error));
        ContentSearchRootStatus good = partial.RootStatuses.Single(s => s.Root == PathUtil.NormalizeOrThrow(rootA));
        Assert.True(good.Searched);
        Assert.Equal(1, good.Hits);

        ContentSearchOutcome allMissing = ContentSearchService.Search([missing], "needle", Opt());
        Assert.False(allMissing.Succeeded);
        Assert.Equal(ContentSearchService.AllRootsUnavailableError, allMissing.Error);
        Assert.Empty(allMissing.Hits);

        ContentSearchOutcome noRoots = ContentSearchService.Search(Array.Empty<string>(), "needle", Opt());
        Assert.False(noRoots.Succeeded);
        Assert.Equal(ContentSearchService.NoRootsError, noRoots.Error);

        ContentSearchOutcome withRootB = ContentSearchService.Search([rootA, rootB], "needle", Opt());
        Assert.Single(withRootB.Hits);
        Assert.Equal(2, withRootB.RootStatuses.Count);
        Assert.True(withRootB.RootStatuses.Single(s => s.Root == PathUtil.NormalizeOrThrow(rootB)).Searched);
    }

    [Fact]
    public void Cancellation_ThrowsOperationCanceledException()
    {
        using var ws = new TempWorkspace("content-cancel");
        for (int i = 0; i < 5; i++) ws.Write($"f{i}.txt", "needle");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => ContentSearchService.Search(ws.Root, "needle", Opt(), null, cts.Token));
    }

    [Fact]
    public void Ordering_IsDeterministicByScoreDepthAndName()
    {
        using var ws = new TempWorkspace("content-order");
        ws.Write("zzz.txt", "needle");
        ws.Write("needle-file.txt", "xxx\nneedle");
        ws.Write("sub/aaa.txt", "needle");
        ws.Write("aaa.txt", "xxx\nneedle");

        ContentSearchOutcome first = ContentSearchService.Search(ws.Root, "needle", Opt(parallelism: 4));
        ContentSearchOutcome second = ContentSearchService.Search(ws.Root, "needle", Opt(parallelism: 1));

        string[] expected = ["needle-file.txt", "zzz.txt", "aaa.txt", "aaa.txt"];
        Assert.Equal(expected, first.Hits.Select(h => h.Name).ToArray());
        Assert.Equal(["sub", ""], new[] { first.Hits[2].RelativeFolder, first.Hits[3].RelativeFolder });
        Assert.Equal([0, 1, 1, 2], first.Hits.Select(h => h.Score).ToArray());
        Assert.Equal(first.Hits.Select(h => (h.Path, h.LineNumber, h.Score)), second.Hits.Select(h => (h.Path, h.LineNumber, h.Score)));
    }

    [Fact]
    public void Performance_300SmallFiles_CompletesUnderLooseThreshold()
    {
        using var ws = new TempWorkspace("content-perf");
        const int total = 300;
        for (int d = 0; d < 10; d++)
        {
            string dir = ws.Dir($"d{d:00}");
            for (int f = 0; f < 30; f++)
                ws.Write($"d{d:00}/file-{f:00}.txt", f % 10 == 0 ? $"header {d}/{f}\nneedle content line\nfooter\n" : $"filler {d}/{f}\njust some words\n");
        }

        var sw = Stopwatch.StartNew();
        ContentSearchOutcome outcome = ContentSearchService.Search(ws.Root, "needle", Opt());
        sw.Stop();

        _output.WriteLine($"300 small files scanned in {sw.Elapsed.TotalMilliseconds:0.0} ms (outcome {outcome.Elapsed.TotalMilliseconds:0.0} ms)");
        Assert.True(outcome.Succeeded);
        Assert.Equal(total, outcome.ScannedFiles);
        Assert.Equal(30, outcome.Hits.Count);
        Assert.False(outcome.Truncated);
        Assert.True(sw.ElapsedMilliseconds < 5000, $"content search took {sw.ElapsedMilliseconds} ms");
    }

    // ---- Saved search presets ------------------------------------------------------------------------

    [Fact]
    public void SavedSearches_Normalize_TrimsDeduplicatesClampsAndDropsBlanks()
    {
        var raw = new List<SavedSearch?>
        {
            null,
            new SavedSearch("", "   ", "   ", "content"),
            new SavedSearch(" id1 ", "  My Preset  ", "  needle ext:cs  ", " CONTENT "),
            new SavedSearch("id1", "duplicate id", "other", "name"),
            new SavedSearch("id2", "duplicate query", "NEEDLE EXT:CS", "content"),
            new SavedSearch("id3", "", new string('q', 250), "weird"),
            new SavedSearch("id4", new string('n', 60), "short", "name"),
        };

        List<SavedSearch> normalized = AwafSettings.NormalizeSavedSearches(raw);

        Assert.Equal(3, normalized.Count);
        Assert.Equal("id1", normalized[0].Id);
        Assert.Equal("My Preset", normalized[0].Name);
        Assert.Equal("needle ext:cs", normalized[0].Query);
        Assert.Equal("content", normalized[0].Mode);
        Assert.Equal("id3", normalized[1].Id);
        Assert.Equal(AwafSettings.MaxSavedSearchQueryLength, normalized[1].Query.Length);
        Assert.Equal(AwafSettings.MaxSavedSearchNameLength, normalized[1].Name.Length);
        Assert.Equal("name", normalized[1].Mode);
        Assert.Equal("id4", normalized[2].Id);
        Assert.Equal(AwafSettings.MaxSavedSearchNameLength, normalized[2].Name.Length);

        var autoRaw = new List<SavedSearch?>
        {
            new SavedSearch("", "", "auto query", "content"),
            new SavedSearch("   ", "Named", "other query", "name"),
        };
        List<SavedSearch> auto = AwafSettings.NormalizeSavedSearches(autoRaw);
        Assert.Equal(2, auto.Count);
        Assert.StartsWith("auto-", auto[0].Id);
        Assert.Equal("auto query", auto[0].Name);
        Assert.StartsWith("auto-", auto[1].Id);

        var many = new List<SavedSearch?>();
        for (int i = 0; i < 25; i++) many.Add(new SavedSearch("id-" + i, "name-" + i, "query-" + i, "name"));
        List<SavedSearch> capped = AwafSettings.NormalizeSavedSearches(many);
        Assert.Equal(AwafSettings.MaxSavedSearches, capped.Count);
        Assert.Equal("id-0", capped[0].Id);
        Assert.Equal("id-19", capped[^1].Id);
    }

    [Fact]
    public void SavedSearches_CloneIsDeep_AndSettingsRoundTripAndLegacyJson()
    {
        var settings = new AwafSettings
        {
            IsLight = true,
            SavedSearches = [new SavedSearch("id1", "Name", "needle ext:cs", "content")],
        };
        AwafSettings clone = settings.Clone();
        Assert.Single(clone.SavedSearches);
        Assert.NotSame(settings.SavedSearches[0], clone.SavedSearches[0]);
        clone.SavedSearches[0].Name = "Changed";
        clone.SavedSearches.Add(new SavedSearch("id2", "Second", "alpha", "name"));
        Assert.Equal("Name", settings.SavedSearches[0].Name);
        Assert.Single(settings.SavedSearches);

        using var ws = new TempWorkspace("saved-settings");
        string path = ws.PathOf("settings.json");
        Assert.True(SettingsStore.Save(settings, path));
        AwafSettings loaded = SettingsStore.Load(path);
        SavedSearch round = Assert.Single(loaded.SavedSearches);
        Assert.Equal("id1", round.Id);
        Assert.Equal("Name", round.Name);
        Assert.Equal("needle ext:cs", round.Query);
        Assert.Equal("content", round.Mode);

        string legacyPath = ws.PathOf("legacy.json");
        File.WriteAllText(legacyPath, "{\"SchemaVersion\":1,\"IsLight\":true}");
        AwafSettings legacy = SettingsStore.Load(legacyPath);
        Assert.NotNull(legacy.SavedSearches);
        Assert.Empty(legacy.SavedSearches);
        Assert.True(legacy.IsLight);

        string nullPath = ws.PathOf("null.json");
        File.WriteAllText(nullPath, "{\"SchemaVersion\":1,\"SavedSearches\":null}");
        AwafSettings nullLoaded = SettingsStore.Load(nullPath);
        Assert.NotNull(nullLoaded.SavedSearches);
        Assert.Empty(nullLoaded.SavedSearches);

        string partialPath = ws.PathOf("partial.json");
        File.WriteAllText(partialPath, "{\"SavedSearches\":[{\"Id\":\"x\",\"Name\":\"n\",\"Query\":\"q\",\"Mode\":\"content\"}]}");
        AwafSettings partial = SettingsStore.Load(partialPath);
        SavedSearch partialSaved = Assert.Single(partial.SavedSearches);
        Assert.Equal("content", partialSaved.Mode);
    }

    [Fact]
    public async Task Store_SaveQuickSearchPreset_PersistsReloadsAppliesAndDeletes()
    {
        using var ws = new TempWorkspace("saved-store");
        string settingsPath = ws.PathOf("settings.json");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        ws.Write("root/notes.txt", "needle in notes");

        int versionBefore;
        string savedId;
        using (var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false, indexDirectory: indexDir))
        {
            versionBefore = store.SavedSearchesVersion.Peek();
            Assert.Empty(store.SavedSearches.Peek());
            Assert.Null(store.SaveQuickSearchPreset("blank"));
            store.SetQuickSearchMode(QuickSearchMode.Content);
            store.SetQuickSearchQuery("needle");
            SavedSearch saved = store.SaveQuickSearchPreset("找 needle") ?? throw new InvalidOperationException("preset not saved");
            savedId = saved.Id;
            Assert.False(string.IsNullOrWhiteSpace(savedId));
            Assert.Equal("找 needle", saved.Name);
            Assert.Equal("needle", saved.Query);
            Assert.Equal("content", saved.Mode);
            Assert.True(store.SavedSearchesVersion.Peek() > versionBefore);
            SavedSearch stateSaved = Assert.Single(store.SavedSearches.Peek());
            Assert.Equal(savedId, stateSaved.Id);

            IReadOnlyList<SavedSearch> snapshot = store.SavedSearchSnapshot;
            Assert.Equal("找 needle", snapshot[0].Name);
            Assert.NotSame(store.SavedSearches.Peek()[0], snapshot[0]);

            AwafSettings persisted = SettingsStore.Load(settingsPath);
            SavedSearch disk = Assert.Single(persisted.SavedSearches);
            Assert.Equal(savedId, disk.Id);
            Assert.Equal("找 needle", disk.Name);
            Assert.Equal("needle", disk.Query);
            Assert.Equal("content", disk.Mode);
        }

        using (var store2 = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false, indexDirectory: indexDir))
        {
            SavedSearch loaded = Assert.Single(store2.SavedSearches.Peek());
            Assert.Equal(savedId, loaded.Id);
            store2.SetQuickSearchRoots(root);
            store2.OpenQuickSearch();
            Assert.True(store2.ApplySavedSearch(savedId));
            Assert.True(store2.QuickSearchOpen.Peek());
            Assert.Equal(QuickSearchMode.Content, store2.QuickSearchMode.Peek());
            Assert.Equal("needle", store2.QuickSearchQuery.Peek());
            Assert.True(await store2.RunQuickSearchNowAsync());
            Assert.True(store2.QuickSearchContentResults.Peek().Count == 1);
            Assert.Equal("notes.txt", store2.QuickSearchContentResults.Peek()[0].Name);
            Assert.Empty(store2.QuickSearchResults.Peek());
            Assert.True(store2.DeleteSavedSearch(savedId));
            Assert.Empty(store2.SavedSearches.Peek());
            Assert.False(store2.DeleteSavedSearch(savedId));
            Assert.False(store2.ApplySavedSearch("does-not-exist"));
            store2.CloseQuickSearch();
            Assert.Equal(QuickSearchMode.Content, store2.QuickSearchMode.Peek());
            Assert.Equal("needle", store2.QuickSearchQuery.Peek());
        }

        AwafSettings afterDelete = SettingsStore.Load(settingsPath);
        Assert.Empty(afterDelete.SavedSearches);
    }

    [Fact]
    public void Store_SavePreset_DefaultsNameUpdatesExistingAndCapsTwenty()
    {
        using var ws = new TempWorkspace("saved-store-limits");
        using var store = NewStore(ws.Dir("index"));
        Assert.Null(store.SaveQuickSearchPreset("nothing"));
        store.SetQuickSearchQuery("alpha");
        SavedSearch first = store.SaveQuickSearchPreset() ?? throw new InvalidOperationException();
        Assert.Equal("alpha", first.Name);
        Assert.Equal("name", first.Mode);
        Assert.Equal("alpha", first.Query);
        Assert.Single(store.SavedSearches.Peek());

        SavedSearch renamed = store.SaveQuickSearchPreset("  Alpha Renamed  ") ?? throw new InvalidOperationException();
        Assert.Equal(first.Id, renamed.Id);
        Assert.Equal("Alpha Renamed", renamed.Name);
        SavedSearch only = Assert.Single(store.SavedSearches.Peek());
        Assert.Equal("Alpha Renamed", only.Name);

        store.SetQuickSearchMode(QuickSearchMode.Content);
        SavedSearch content = store.SaveQuickSearchPreset("Content alpha") ?? throw new InvalidOperationException();
        Assert.NotEqual(first.Id, content.Id);
        Assert.Equal("content", content.Mode);
        Assert.Equal(2, store.SavedSearches.Peek().Count);

        for (int i = 0; i < 25; i++)
        {
            store.SetQuickSearchMode(QuickSearchMode.FileName);
            store.SetQuickSearchQuery("q" + i);
            Assert.NotNull(store.SaveQuickSearchPreset("n" + i));
        }
        var all = store.SavedSearches.Peek();
        Assert.Equal(AwafSettings.MaxSavedSearches, all.Count);
        Assert.DoesNotContain(all, s => s.Query == "alpha");
        Assert.Contains(all, s => s.Query == "q24");
        Assert.Equal(all.Select(s => s.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count(), all.Count);
        store.SetQuickSearchQuery("   ");
        Assert.Null(store.SaveQuickSearchPreset("blank"));
    }

    // ---- Quick Search content mode & presets UI ------------------------------------------------------

    [Fact]
    public void QuickSearchUi_ContentModeToggle_SearchesContentAndRendersSnippetRows()
    {
        using var ws = new TempWorkspace("qs-content-ui");
        string indexDir = ws.Dir("index");
        string rootA = ws.Dir("rootA");
        string background = ws.Dir("background");
        ws.Write("background/keep.txt", "keep");
        ws.Write("rootA/docs/notes.txt", "first line\nNeedle in a haystack\nlast line\n");
        ws.Write("rootA/src/app.cs", "class A { /* needle */ }");
        ws.Write("rootA/needle-name.txt", "xxx\nneedle");
        ws.Write("rootA/pic.png", "needle inside png");
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(rootA);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(3);
        Assert.Equal(QuickSearchMode.FileName, store.QuickSearchMode.Peek());
        Assert.NotNull(app.FindById("quick-search-mode-btn"));
        Assert.NotNull(app.FindById("quick-search-save"));
        Assert.Null(app.FindById("quick-search-saved"));
        Assert.Null(app.FindById("quick-search-save-bar"));

        app.Click(app.RequireById("quick-search-mode-btn"));
        app.Pump(2);
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.Contains("内容模式", store.QuickSearchStatusText);
        Assert.NotNull(app.FindById("quick-search-empty"));

        app.SendText("needle");
        Assert.Equal("needle", store.QuickSearchQuery.Peek());
        Assert.True(store.QuickSearchLoading.Peek());
        Assert.True(WaitContentDone(app, store, "needle", 3));
        app.Pump(3);

        var results = store.QuickSearchContentResults.Peek();
        Assert.Equal(3, results.Count);
        Assert.Equal(["needle-name.txt", "app.cs", "notes.txt"], results.Select(h => h.Name).ToArray());
        Assert.Equal([0, 1, 2], results.Select(h => h.Score).ToArray());
        Assert.Empty(store.QuickSearchResults.Peek());
        Assert.True(store.QuickSearchContentScannedFiles.Peek() >= 3);
        string status = store.QuickSearchStatusText;
        Assert.Contains("找到 3 项内容匹配", status);
        Assert.Contains("已扫描", status);
        Assert.Contains("用时 ", status);
        Assert.NotNull(app.FindById("quick-search-row-0"));
        Assert.NotNull(app.FindById("quick-search-row-2"));
        Assert.Null(app.FindById("quick-search-row-3"));
        Assert.NotNull(app.FindById("quick-search-snippet"));
        Assert.NotNull(app.FindById("quick-search-snippet-1"));
        Assert.Contains("quick-search-snippet", app.RequireById("quick-search-snippet").Classes);
        Assert.Contains("quick-search-content-row", app.RequireById("quick-search-row-0").Classes);
        Assert.Equal("needle-name.txt", store.SelectedQuickSearchHit?.Name);

        // Toggling back to filename mode with the same query re-runs filename search.
        app.Click(app.RequireById("quick-search-mode-btn"));
        app.Pump(2);
        Assert.Equal(QuickSearchMode.FileName, store.QuickSearchMode.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickSearchLoading.Peek()));
        app.Pump(2);
        Assert.NotEmpty(store.QuickSearchResults.Peek());
        Assert.Empty(store.QuickSearchContentResults.Peek());
        Assert.Equal("needle-name.txt", store.QuickSearchResults.Peek().Single().Name);

        // Ctrl+Tab toggles back to content mode while the overlay is open.
        app.PressKey(PhysicalKey.Tab, KeyModifiers.Control);
        app.Pump(2);
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.True(WaitContentDone(app, store, "needle", 3));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void QuickSearchUi_ContentMode_SelectionRevealTruncationAndCancelOnClose()
    {
        using var ws = new TempWorkspace("qs-content-keys");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        string background = ws.Dir("background");
        ws.Write("background/keep.txt", "keep");
        ws.Write("root/a.txt", "line one\nneedle alpha");
        ws.Write("root/b.txt", "needle beta");
        ws.Write("root/c.txt", "needle gamma");
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(root);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(2);
        store.SetQuickSearchMode(QuickSearchMode.Content);
        app.Pump(2);
        store.SetQuickSearchQuery("needle");
        Assert.True(WaitContentDone(app, store, "needle", 3));
        app.Pump(2);
        Assert.Equal(3, store.QuickSearchContentResults.Peek().Count);
        Assert.Equal(0, store.QuickSearchSelectedIndex.Peek());

        app.PressKey(PhysicalKey.ArrowDown);
        Assert.Equal(1, store.QuickSearchSelectedIndex.Peek());
        app.PressKey(PhysicalKey.End);
        Assert.Equal(2, store.QuickSearchSelectedIndex.Peek());
        app.PressKey(PhysicalKey.Home);
        Assert.Equal(0, store.QuickSearchSelectedIndex.Peek());
        app.PressKey(PhysicalKey.ArrowDown);
        string selectedName = store.SelectedQuickSearchHit!.Name;
        Assert.Equal("c.txt", selectedName);

        // Ctrl+Enter reveals the actual content-matched file in its parent folder.
        app.PressKey(PhysicalKey.Enter, KeyModifiers.Control);
        string rootNormalized = PathUtil.NormalizeOrThrow(root);
        Assert.True(app.WaitUntil(() => !store.Listing.Peek().Loading &&
                                        string.Equals(store.Listing.Peek().Path, rootNormalized, StringComparison.OrdinalIgnoreCase)));
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.Equal("c.txt", store.SelectedEntries().Single().Name);
        // Closing preserves the content query, mode and results for the next open.
        Assert.Equal("needle", store.QuickSearchQuery.Peek());
        Assert.Equal(3, store.QuickSearchContentResults.Peek().Count);
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());

        // Truncation is reported in content mode when the result limit is reached.
        store.QuickSearchResultLimit = 1;
        store.OpenQuickSearch();
        app.Pump(2);
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.Equal("needle", store.QuickSearchQuery.Peek());
        Assert.True(WaitContentDone(app, store, "needle", 1));
        app.Pump(2);
        Assert.Single(store.QuickSearchContentResults.Peek());
        Assert.True(store.QuickSearchTruncated.Peek());
        Assert.Contains("已截断", store.QuickSearchStatusText);
        Assert.Contains("内容", store.QuickSearchStatusText);

        // Closing while a content search is pending cancels it and preserves query/mode for refresh on reopen.
        store.QuickSearchResultLimit = AwafStore.DefaultQuickSearchLimit;
        store.SetQuickSearchQuery("");
        store.SetQuickSearchQuery("needle");
        Assert.True(store.QuickSearchLoading.Peek());
        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.False(store.QuickSearchLoading.Peek());
        Assert.Empty(store.QuickSearchContentResults.Peek());
        Assert.Equal("needle", store.QuickSearchQuery.Peek());
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Thread.Sleep(350);
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        Assert.False(store.QuickSearchLoading.Peek());
        Assert.Empty(store.QuickSearchContentResults.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void QuickSearchUi_SaveBarAndSavedPresetChips_ApplyAndDelete()
    {
        using var ws = new TempWorkspace("qs-content-saved-ui");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        string background = ws.Dir("background");
        ws.Write("background/keep.txt", "keep");
        ws.Write("root/notes.txt", "alpha\nneedle in notes");
        ws.Write("root/code.cs", "// needle code");
        using var store = NewStore(indexDir);
        store.SetQuickSearchRoots(root);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(background));
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(2);
        app.Click(app.RequireById("quick-search-mode-btn"));
        app.Pump(2);
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        store.SetQuickSearchQuery("needle");
        Assert.True(WaitContentDone(app, store, "needle", 2));
        app.Pump(2);

        // Save bar opens with the query as the default name; Escape only closes the bar.
        app.Click(app.RequireById("quick-search-save"));
        app.Pump(3);
        Assert.True(store.QuickSearchSaveBarOpen.Peek());
        Assert.NotNull(app.FindById("quick-search-save-bar"));
        Assert.NotNull(app.FindById("quick-search-save-name"));
        Assert.Equal("needle", store.QuickSearchSaveName.Peek());
        app.SendText("!");
        Assert.Equal("needle!", store.QuickSearchSaveName.Peek());
        app.PressKey(PhysicalKey.Escape);
        app.Pump(2);
        Assert.False(store.QuickSearchSaveBarOpen.Peek());
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.Null(app.FindById("quick-search-save-bar"));
        Assert.Equal(2, store.QuickSearchContentResults.Peek().Count);

        // Cancel button closes the bar too.
        app.Click(app.RequireById("quick-search-save"));
        app.Pump(2);
        app.Click(app.RequireById("quick-search-save-cancel"));
        app.Pump(2);
        Assert.False(store.QuickSearchSaveBarOpen.Peek());
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.Empty(store.SavedSearches.Peek());

        // Save with a custom name via the confirm button.
        app.Click(app.RequireById("quick-search-save"));
        app.Pump(2);
        store.SetQuickSearchSaveName("My Content Preset");
        app.Pump(2);
        app.Click(app.RequireById("quick-search-save-confirm"));
        app.Pump(3);
        Assert.False(store.QuickSearchSaveBarOpen.Peek());
        SavedSearch saved = Assert.Single(store.SavedSearches.Peek());
        Assert.Equal("My Content Preset", saved.Name);
        Assert.Equal("needle", saved.Query);
        Assert.Equal("content", saved.Mode);
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.NotNull(app.FindById("quick-search-saved"));
        Assert.NotNull(app.FindById("quick-search-saved-" + saved.Id));
        Assert.NotNull(app.FindById("quick-search-saved-delete-" + saved.Id));

        // Empty query still shows the saved preset chip; applying it restores mode+query and runs.
        store.SetQuickSearchQuery("");
        app.Pump(3);
        Assert.NotNull(app.FindById("quick-search-empty"));
        Assert.NotNull(app.FindById("quick-search-saved-" + saved.Id));
        app.Click(app.RequireById("quick-search-saved-" + saved.Id));
        Assert.True(WaitContentDone(app, store, "needle", 2));
        app.Pump(2);
        Assert.Equal(QuickSearchMode.Content, store.QuickSearchMode.Peek());
        Assert.Equal("needle", store.QuickSearchQuery.Peek());
        Assert.Equal(2, store.QuickSearchContentResults.Peek().Count);

        // Delete removes the preset chip but keeps the overlay open and the current query/results.
        app.Click(app.RequireById("quick-search-saved-delete-" + saved.Id));
        app.Pump(3);
        Assert.Empty(store.SavedSearches.Peek());
        Assert.Null(app.FindById("quick-search-saved"));
        Assert.Null(app.FindById("quick-search-saved-" + saved.Id));
        Assert.True(store.QuickSearchOpen.Peek());
        Assert.Equal(2, store.QuickSearchContentResults.Peek().Count);

        // Saving via keyboard Enter in the save bar uses the default name.
        app.Click(app.RequireById("quick-search-save"));
        app.Pump(2);
        app.PressKey(PhysicalKey.Enter);
        app.Pump(3);
        Assert.False(store.QuickSearchSaveBarOpen.Peek());
        Assert.True(store.QuickSearchOpen.Peek());
        SavedSearch defaultNamed = Assert.Single(store.SavedSearches.Peek());
        Assert.Equal("needle", defaultNamed.Name);
        Assert.Equal("content", defaultNamed.Mode);
        Assert.NotNull(app.FindById("quick-search-saved-" + defaultNamed.Id));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
