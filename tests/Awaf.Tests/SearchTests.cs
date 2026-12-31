using System.Diagnostics;
using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class SearchTests
{
    // ---- Query parser ---------------------------------------------------------------------------------

    [Fact]
    public void Query_ParsesPlainTerms_QuotesAndChineseKeywords()
    {
        var query = SearchQuery.Parse("annual report \"quarterly plan\" 预算");

        Assert.Equal(["annual", "report", "quarterly plan", "预算"], query.Terms);
        Assert.Empty(query.Kinds);
        Assert.Empty(query.Extensions);
        Assert.Null(query.Size);
        Assert.Null(query.Modified);
        Assert.False(query.HasFilters);
        Assert.False(query.IsEmpty);
        Assert.Empty(query.Warnings);
        Assert.Equal("", query.FilterSummary);
        Assert.Equal(1, query.ScoreName("annual report quarterly plan 预算.txt"));
        Assert.Equal(2, query.ScoreName("draft-annual-report-quarterly plan-预算.txt"));
        Assert.Equal(-1, query.ScoreName("annual report.txt"));
    }

    [Theory]
    [InlineData("type:image", FileKind.Image)]
    [InlineData("type:图片", FileKind.Image)]
    [InlineData("TYPE:IMAGE", FileKind.Image)]
    [InlineData("type:video", FileKind.Video)]
    [InlineData("type:视频", FileKind.Video)]
    [InlineData("type:audio", FileKind.Audio)]
    [InlineData("type:音频", FileKind.Audio)]
    [InlineData("type:document", FileKind.Document)]
    [InlineData("type:doc", FileKind.Document)]
    [InlineData("type:文档", FileKind.Document)]
    [InlineData("type:pdf", FileKind.Pdf)]
    [InlineData("type:text", FileKind.Text)]
    [InlineData("type:spreadsheet", FileKind.Spreadsheet)]
    [InlineData("type:code", FileKind.Code)]
    [InlineData("type:代码", FileKind.Code)]
    [InlineData("type:archive", FileKind.Archive)]
    [InlineData("type:压缩包", FileKind.Archive)]
    [InlineData("type:folder", FileKind.Folder)]
    [InlineData("type:文件夹", FileKind.Folder)]
    [InlineData("类型：图片", FileKind.Image)]
    public void Query_ParsesTypeFiltersAndAliases(string input, FileKind expected)
    {
        var query = SearchQuery.Parse(input);

        Assert.Contains(expected, query.Kinds);
        Assert.True(query.HasFilters);
        Assert.Empty(query.Terms);
        Assert.Empty(query.Warnings);
        Assert.Contains(query.FilterLabels, label => label.StartsWith("类型：", StringComparison.Ordinal));
    }

    [Fact]
    public void Query_TypeImageIncludesVectorAndSupportsLists()
    {
        var image = SearchQuery.Parse("type:image");
        Assert.Contains(FileKind.Image, image.Kinds);
        Assert.Contains(FileKind.Vector, image.Kinds);

        var combined = SearchQuery.Parse("type:image,code");
        Assert.Equal([FileKind.Image, FileKind.Vector, FileKind.Code], combined.Kinds);
    }

    [Fact]
    public void Query_ParsesExtensionFilters()
    {
        var multi = SearchQuery.Parse("ext:png,jpg");
        Assert.Equal([".png", ".jpg"], multi.Extensions);
        Assert.True(multi.HasFilters);
        Assert.Empty(multi.Warnings);

        var dotted = SearchQuery.Parse("ext:.CS");
        Assert.Equal([".cs"], dotted.Extensions);

        var chinese = SearchQuery.Parse("扩展名：PDF,.TXT");
        Assert.Equal([".pdf", ".txt"], chinese.Extensions);
        Assert.Equal([".png", ".jpg"], SearchQuery.Parse("ext:PNG，jpg").Extensions);
        Assert.True(dotted.MatchesValues(FileKind.Code, ".cs", false, 10, DateTime.Now));
        Assert.False(dotted.MatchesValues(FileKind.Code, ".cs", true, 10, DateTime.Now));
        Assert.False(dotted.MatchesValues(FileKind.Code, ".txt", false, 10, DateTime.Now));
    }

    [Fact]
    public void Query_ParsesSizeFiltersUnitsRangesAndComparisons()
    {
        var greater = SearchQuery.Parse("size:>10mb").Size!;
        Assert.Equal(SearchCompare.GreaterThan, greater.Compare);
        Assert.Equal(10L * 1024 * 1024, greater.Min);
        Assert.True(greater.Matches(10L * 1024 * 1024 + 1));
        Assert.False(greater.Matches(10L * 1024 * 1024));

        var less = SearchQuery.Parse("size:<500kb").Size!;
        Assert.Equal(SearchCompare.LessThan, less.Compare);
        Assert.Equal(500L * 1024, less.Min);
        Assert.True(less.Matches(500L * 1024 - 1));
        Assert.False(less.Matches(500L * 1024));

        var range = SearchQuery.Parse("size:1mb..50mb").Size!;
        Assert.Equal(SearchCompare.Between, range.Compare);
        Assert.Equal(1024L * 1024, range.Min);
        Assert.Equal(50L * 1024 * 1024, range.Max);
        Assert.True(range.Matches(1024L * 1024));
        Assert.True(range.Matches(50L * 1024 * 1024));
        Assert.False(range.Matches(1024L * 1024 - 1));
        Assert.False(range.Matches(50L * 1024 * 1024 + 1));

        Assert.Equal(10, SearchQuery.Parse("size:>10b").Size!.Min);
        Assert.Equal(1024, SearchQuery.Parse("size:>1k").Size!.Min);
        Assert.Equal(10240, SearchQuery.Parse("size:>=10KB").Size!.Min);
        Assert.Equal(1024L * 1024 * 1024, SearchQuery.Parse("size:<1G").Size!.Min);
        Assert.Equal(1572864, SearchQuery.Parse("大小：1.5MB").Size!.Min);
        Assert.Equal(SearchCompare.LessThanOrEqual, SearchQuery.Parse("size:<=5kb").Size!.Compare);
        Assert.Equal(SearchCompare.GreaterThanOrEqual, SearchQuery.Parse("size:>=5kb").Size!.Compare);
        var chineseUnit = SearchQuery.Parse("size:>2兆字节").Size!;
        Assert.Equal(SearchCompare.GreaterThan, chineseUnit.Compare);
        Assert.Equal(2L * 1024 * 1024, chineseUnit.Min);

        // Size filters do not match folders.
        var fileOnly = SearchQuery.Parse("size:>0");
        Assert.True(fileOnly.MatchesValues(FileKind.Text, ".txt", false, 1, DateTime.Now));
        Assert.False(fileOnly.MatchesValues(FileKind.Folder, null, true, 0, DateTime.Now));
    }

    [Theory]
    [InlineData("size:abc")]
    [InlineData("size:>")]
    [InlineData("size:<-1kb")]
    [InlineData("size:-5kb")]
    [InlineData("size:50mb..1mb")]
    [InlineData("size:10mb..")]
    [InlineData("size:>10xb")]
    [InlineData("size:")]
    public void Query_MalformedSizeFallsBackToPlainTermWithWarning(string input)
    {
        var query = SearchQuery.Parse(input);

        Assert.Equal([input], query.Terms);
        Assert.Null(query.Size);
        Assert.False(query.HasFilters);
        Assert.Single(query.Warnings);
        Assert.Contains(input, query.Warnings[0]);
    }

    [Fact]
    public void Query_ParsesModifiedDatesRelativeWindowsAndKeywords()
    {
        var now = new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Local);

        var recent = SearchQuery.Parse("modified:<7d", now).Modified!;
        Assert.Equal(now.AddDays(-7).AddTicks(1), recent.Start);
        Assert.Equal(DateTime.MaxValue, recent.End);
        Assert.True(recent.Matches(now.AddDays(-1)));
        Assert.False(recent.Matches(now.AddDays(-8)));
        var recentQuery = SearchQuery.Parse("modified:<7d", now);
        Assert.True(recentQuery.MatchesValues(FileKind.Text, ".txt", false, 1, now.AddDays(-1)));
        Assert.False(recentQuery.MatchesValues(FileKind.Text, ".txt", false, 1, now.AddDays(-8)));

        var bareRecent = SearchQuery.Parse("modified:7d", now).Modified!;
        Assert.Equal(now.AddDays(-7), bareRecent.Start);
        Assert.True(bareRecent.Matches(now.AddDays(-7)));

        var older = SearchQuery.Parse("modified:>30d", now).Modified!;
        Assert.Equal(DateTime.MinValue, older.Start);
        Assert.Equal(now.AddDays(-30), older.End);
        Assert.True(older.Matches(now.AddDays(-31)));
        Assert.False(older.Matches(now.AddDays(-29)));

        var today = SearchQuery.Parse("modified:today", now).Modified!;
        Assert.Equal(now.Date, today.Start);
        Assert.Equal(now.Date.AddDays(1), today.End);
        Assert.True(today.Matches(now.Date.AddHours(0.5)));
        Assert.False(today.Matches(now.Date.AddDays(-1).AddHours(23)));

        var yesterday = SearchQuery.Parse("modified:昨天", now).Modified!;
        Assert.Equal(now.Date.AddDays(-1), yesterday.Start);
        Assert.Equal(now.Date, yesterday.End);

        var range = SearchQuery.Parse("modified:2026-01-01..2026-12-31", now).Modified!;
        Assert.Equal(new DateTime(2026, 1, 1), range.Start);
        Assert.Equal(new DateTime(2027, 1, 1), range.End);
        Assert.True(range.Matches(new DateTime(2026, 1, 1)));
        Assert.True(range.Matches(new DateTime(2026, 12, 31, 23, 59, 59)));
        Assert.False(range.Matches(new DateTime(2027, 1, 1)));

        var before = SearchQuery.Parse("modified:<2026-06-01", now).Modified!;
        Assert.Equal(DateTime.MinValue, before.Start);
        Assert.Equal(new DateTime(2026, 6, 1), before.End);

        var through = SearchQuery.Parse("modified:<=2026-06-01", now).Modified!;
        Assert.Equal(DateTime.MinValue, through.Start);
        Assert.Equal(new DateTime(2026, 6, 2), through.End);

        var after = SearchQuery.Parse("modified:>2026-06-01", now).Modified!;
        Assert.Equal(new DateTime(2026, 6, 2), after.Start);
        Assert.Equal(DateTime.MaxValue, after.End);

        var onDay = SearchQuery.Parse("modified:2026-06-01", now).Modified!;
        Assert.Equal(new DateTime(2026, 6, 1), onDay.Start);
        Assert.Equal(new DateTime(2026, 6, 2), onDay.End);

        Assert.Equal(now.AddDays(-14).AddTicks(1), SearchQuery.Parse("modified:<2w", now).Modified!.Start);
        Assert.Equal(now.AddMonths(-6).AddTicks(1), SearchQuery.Parse("modified:<6m", now).Modified!.Start);
        Assert.Equal(now.AddYears(-1).AddTicks(1), SearchQuery.Parse("modified:<1y", now).Modified!.Start);
        Assert.Equal(now.AddDays(-3).AddTicks(1), SearchQuery.Parse("modified:<3天", now).Modified!.Start);
        Assert.Equal(new DateTime(2026, 6, 1), SearchQuery.Parse("modified:2026/6/1..2026-06-30", now).Modified!.Start);
    }

    [Theory]
    [InlineData("modified:notadate")]
    [InlineData("modified:2026-02-30")]
    [InlineData("modified:2026-13-01")]
    [InlineData("modified:")]
    [InlineData("modified:2026-06-01..2026-01-01")]
    [InlineData("modified:7d..30d")]
    public void Query_MalformedModifiedFallsBackToPlainTermWithWarning(string input)
    {
        var now = new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Local);
        Assert.True(SearchQuery.TryParse(input, now, out var query, out string error));

        Assert.Equal("", error);
        Assert.Equal([input], query.Terms);
        Assert.Null(query.Modified);
        Assert.False(query.HasFilters);
        Assert.Single(query.Warnings);
        Assert.Contains(input, query.Warnings[0]);
    }

    [Fact]
    public void Query_UnknownKeysQuotedFiltersAndUnclosedQuotes()
    {
        var unknown = SearchQuery.Parse("foo:bar report");
        Assert.Equal(["foo:bar", "report"], unknown.Terms);
        Assert.False(unknown.HasFilters);
        Assert.Empty(unknown.Warnings);

        var literal = SearchQuery.Parse("\"type:image\"");
        Assert.Equal(["type:image"], literal.Terms);
        Assert.Empty(literal.Kinds);
        Assert.False(literal.HasFilters);
        Assert.Empty(literal.Warnings);

        var mixed = SearchQuery.Parse("budget \"size:>1mb\"");
        Assert.Equal(["budget", "size:>1mb"], mixed.Terms);
        Assert.Null(mixed.Size);

        var unclosed = SearchQuery.Parse("report \"annual");
        Assert.Equal(["report", "annual"], unclosed.Terms);
        Assert.Single(unclosed.Warnings);
        Assert.Contains("引号", unclosed.Warnings[0]);
    }

    [Fact]
    public void Query_CombinesAllFiltersAndExposesLabels()
    {
        var now = new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Local);
        var query = SearchQuery.Parse("photo type:image ext:jpg,png size:1kb..1mb modified:<7d", now);

        Assert.Equal(["photo"], query.Terms);
        Assert.Contains(FileKind.Image, query.Kinds);
        Assert.Equal([".jpg", ".png"], query.Extensions);
        Assert.Equal(SearchCompare.Between, query.Size!.Compare);
        Assert.NotNull(query.Modified);
        Assert.True(query.HasFilters);
        Assert.Equal(4, query.FilterLabels.Count);
        Assert.Contains("类型：", query.FilterSummary);
        Assert.Contains("扩展名：", query.FilterSummary);
        Assert.Contains("大小：", query.FilterSummary);
        Assert.Contains("修改时间：", query.FilterSummary);
        Assert.Empty(query.Warnings);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"\"")]
    [InlineData("''")]
    public void Query_EmptyInputFailsTryParseAndThrowsFromParse(string input)
    {
        Assert.False(SearchQuery.TryParse(input, out _, out string error));
        Assert.NotEmpty(error);
        Assert.Throws<ArgumentException>(() => SearchQuery.Parse(input));
    }

    // ---- Direct search with filters ----------------------------------------------------------------

    static string DataTree(TempWorkspace ws)
    {
        string data = ws.Dir("data");
        ws.Write("data/photo.png", new string('p', 2048));
        ws.Write("data/sub/photo-big.jpg", new string('j', 20000));
        ws.Write("data/sub/code.cs", new string('c', 5000));
        ws.Write("data/notes.txt", new string('n', 100));
        ws.Write("data/report.pdf", new string('r', 3000));
        ws.Write("data/logo.svg", new string('s', 500));
        ws.Write("data/archive.zip", new string('z', 12000));
        ws.Write("data/old.txt", new string('o', 100));
        ws.Write("data/sub/deep/photo-deep.png", new string('d', 1500));
        ws.Write("data/sub/预算报告.txt", new string('b', 300));
        ws.Write("data/sub/财务报告-2026.pdf", new string('f', 400));
        ws.Dir("data/empty-folder");

        DateTime now = DateTime.Now;
        File.SetLastWriteTime(ws.PathOf("data/old.txt"), new DateTime(2020, 5, 1, 12, 0, 0, DateTimeKind.Local));
        File.SetLastWriteTime(ws.PathOf("data/photo.png"), now.AddMinutes(-10));
        File.SetLastWriteTime(ws.PathOf("data/sub/photo-big.jpg"), now.AddHours(-2));
        return data;
    }

    [Fact]
    public void Search_TypeFilterMatchesKinds()
    {
        using var ws = new TempWorkspace("search-type");
        string root = DataTree(ws);

        var images = FileSearchService.Search(root, "type:image");
        Assert.False(images.FromIndex);
        Assert.Null(images.Error);
        Assert.Equal(
            ["logo.svg", "photo-big.jpg", "photo-deep.png", "photo.png"],
            images.Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal("类型：image", images.FilterSummary);
        Assert.Equal(["类型：image"], images.FilterLabels);
        Assert.Null(images.Warnings);

        Assert.Equal(["code.cs"], FileSearchService.Search(root, "type:code").Hits.Select(h => h.Entry.Name));
        Assert.Equal(["report.pdf", "财务报告-2026.pdf"], FileSearchService.Search(root, "type:pdf").Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal(new[] { "old.txt", "notes.txt", "预算报告.txt" }.OrderBy(n => n, StringComparer.Ordinal).ToArray(),
            FileSearchService.Search(root, "type:text").Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal(["archive.zip"], FileSearchService.Search(root, "type:archive").Hits.Select(h => h.Entry.Name));

        var folders = FileSearchService.Search(root, "type:文件夹");
        Assert.Contains(folders.Hits, h => h.Entry.Name == "sub" && h.RelativeFolder == "" && h.Entry.IsDirectory);
        Assert.Contains(folders.Hits, h => h.Entry.Name == "deep" && h.Entry.IsDirectory);
        Assert.Contains(folders.Hits, h => h.Entry.Name == "empty-folder" && h.Entry.IsDirectory);
        Assert.All(folders.Hits, h => Assert.True(h.Entry.IsDirectory));

        // "document" is the literal Document kind; PDF/text/spreadsheet have their own type filters.
        Assert.Empty(FileSearchService.Search(root, "type:document").Hits);
    }

    [Fact]
    public void Search_ExtensionFilterSupportsListsAndCase()
    {
        using var ws = new TempWorkspace("search-ext");
        string root = DataTree(ws);

        Assert.Equal(["photo-big.jpg", "photo-deep.png", "photo.png"],
            FileSearchService.Search(root, "ext:png,jpg").Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal(["code.cs"], FileSearchService.Search(root, "ext:.CS").Hits.Select(h => h.Entry.Name));
        Assert.Equal(["photo-deep.png", "photo.png"],
            FileSearchService.Search(root, "ext:PNG").Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal(["notes.txt", "old.txt", "预算报告.txt"],
            FileSearchService.Search(root, "ext:txt size:<1kb").Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Search_SizeFilterUsesUnitsRangesAndSkipsFolders()
    {
        using var ws = new TempWorkspace("search-size");
        string root = DataTree(ws);

        Assert.Equal(["archive.zip", "photo-big.jpg"],
            FileSearchService.Search(root, "size:>10kb").Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal(["logo.svg", "notes.txt", "old.txt", "财务报告-2026.pdf", "预算报告.txt"],
            FileSearchService.Search(root, "size:<1kb").Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["code.cs", "photo-deep.png", "photo.png", "report.pdf"],
            FileSearchService.Search(root, "size:1kb..10kb").Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal(["archive.zip", "photo-big.jpg"],
            FileSearchService.Search(root, "size:>=10kb").Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal(["logo.svg", "notes.txt", "old.txt", "财务报告-2026.pdf", "预算报告.txt"],
            FileSearchService.Search(root, "size:<=1kb").Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.All(FileSearchService.Search(root, "size:>0").Hits, h => Assert.False(h.Entry.IsDirectory));
    }

    [Fact]
    public void Search_ModifiedFilterUsesLocalDatesAndRelativeUnits()
    {
        using var ws = new TempWorkspace("search-modified");
        string root = DataTree(ws);

        var oldRange = FileSearchService.Search(root, "modified:2020-01-01..2020-12-31");
        Assert.Equal(["old.txt"], oldRange.Hits.Select(h => h.Entry.Name));
        Assert.Equal("修改时间：2020-01-01..2020-12-31", oldRange.FilterSummary);

        Assert.Equal(["old.txt"], FileSearchService.Search(root, "modified:<2020-06-01").Hits.Select(h => h.Entry.Name));

        var recentText = FileSearchService.Search(root, "type:text modified:<1d");
        Assert.Contains(recentText.Hits, h => h.Entry.Name == "notes.txt");
        Assert.DoesNotContain(recentText.Hits, h => h.Entry.Name == "old.txt");

        var olderText = FileSearchService.Search(root, "type:text modified:>30d");
        Assert.Equal(["old.txt"], olderText.Hits.Select(h => h.Entry.Name));

        var today = FileSearchService.Search(root, "type:text modified:today");
        Assert.Contains(today.Hits, h => h.Entry.Name == "notes.txt");
        Assert.DoesNotContain(today.Hits, h => h.Entry.Name == "old.txt");
    }

    [Fact]
    public void Search_CombinesNameTermsWithFiltersAndChineseKeywords()
    {
        using var ws = new TempWorkspace("search-combined");
        string root = DataTree(ws);

        var photos = FileSearchService.Search(root, "photo type:image ext:png size:>1kb");
        Assert.Equal(["photo.png", "photo-deep.png"], photos.Hits.Select(h => h.Entry.Name));
        Assert.Equal([1, 1], photos.Hits.Select(h => h.Score));
        Assert.Equal(3, photos.FilterLabels!.Count);
        Assert.True(photos.HasFilters);

        var chinese = FileSearchService.Search(root, "报告 type:pdf");
        Assert.Equal(["财务报告-2026.pdf"], chinese.Hits.Select(h => h.Entry.Name));

        var twoTerms = FileSearchService.Search(root, "预算 报告 type:text");
        Assert.Equal(["预算报告.txt"], twoTerms.Hits.Select(h => h.Entry.Name));

        var filteredOut = FileSearchService.Search(root, "photo type:pdf");
        Assert.Empty(filteredOut.Hits);
    }

    [Fact]
    public void Search_PreservesScoreSortOrder()
    {
        using var ws = new TempWorkspace("search-score");
        string root = ws.Dir("root");
        ws.Write("root/report.txt");
        ws.Write("root/report-extra.txt");
        ws.Write("root/my-report.txt");
        ws.Write("root/sub/report.md");

        var outcome = FileSearchService.Search(root, "report");

        Assert.Equal(["report-extra.txt", "report.txt", "report.md", "my-report.txt"], outcome.Hits.Select(h => h.Entry.Name));
        Assert.Equal([1, 1, 1, 2], outcome.Hits.Select(h => h.Score));

        // Exact phrase hits score 0 even when it is not the first file in natural order.
        ws.Write("root/report", "exact");
        var exact = FileSearchService.Search(root, "report");
        Assert.Equal("report", exact.Hits[0].Entry.Name);
        Assert.Equal(0, exact.Hits[0].Score);
    }

    [Fact]
    public void Search_MaxResultsTruncatesAndReportsIt()
    {
        using var ws = new TempWorkspace("search-max");
        string root = ws.Dir("root");
        for (int i = 0; i < 6; i++) ws.Write($"root/match-{i}.txt", "x");

        var capped = FileSearchService.Search(root, "match", maxResults: 3);
        Assert.Equal(3, capped.Hits.Count);
        Assert.True(capped.Truncated);

        var full = FileSearchService.Search(root, "match", maxResults: 10);
        Assert.Equal(6, full.Hits.Count);
        Assert.False(full.Truncated);

        var filterOnly = FileSearchService.Search(root, "type:text", maxResults: 2);
        Assert.Equal(2, filterOnly.Hits.Count);
        Assert.True(filterOnly.Truncated);
    }

    [Fact]
    public void Search_HiddenEntriesAreExcludedUnlessRequested()
    {
        using var ws = new TempWorkspace("search-hidden");
        string root = ws.Dir("root");
        ws.Write("root/visible.txt", "v");
        ws.Write("root/visibleDir/child.txt", "c");
        ws.Write("root/visibleDir/deeper/grandchild.txt", "g");
        ws.Write("root/hidden.txt", "h");
        string hiddenDir = ws.Dir("root/hiddenDir");
        ws.Write("root/hiddenDir/inside.txt", "i");
        File.SetAttributes(ws.PathOf("root/hidden.txt"), File.GetAttributes(ws.PathOf("root/hidden.txt")) | FileAttributes.Hidden);
        File.SetAttributes(hiddenDir, File.GetAttributes(hiddenDir) | FileAttributes.Hidden);

        var defaultText = FileSearchService.Search(root, "txt");
        Assert.Equal(["visible.txt", "child.txt", "grandchild.txt"], defaultText.Hits.Select(h => h.Entry.Name));
        Assert.DoesNotContain(defaultText.Hits, h => h.Entry.Name is "hidden.txt" or "inside.txt");

        var withHidden = FileSearchService.Search(root, "txt", includeHidden: true);
        Assert.Contains(withHidden.Hits, h => h.Entry.Name == "hidden.txt");
        Assert.Contains(withHidden.Hits, h => h.Entry.Name == "inside.txt");
        Assert.Contains(withHidden.Hits, h => h.Entry.Name == "grandchild.txt");

        var foldersHidden = FileSearchService.Search(root, "type:folder");
        Assert.DoesNotContain(foldersHidden.Hits, h => h.Entry.Name == "hiddenDir");
        var foldersWithHidden = FileSearchService.Search(root, "type:folder", includeHidden: true);
        Assert.Contains(foldersWithHidden.Hits, h => h.Entry.Name == "hiddenDir");
    }

    [Fact]
    public void Search_ExposesWarningsForMalformedFiltersWithoutFailing()
    {
        using var ws = new TempWorkspace("search-warning");
        string root = DataTree(ws);

        var malformed = FileSearchService.Search(root, "notes type:unicorn");
        Assert.Null(malformed.Error);
        Assert.True(malformed.HasWarnings);
        Assert.Single(malformed.Warnings!);
        Assert.Contains("type:unicorn", malformed.Warnings![0]);
        Assert.Empty(malformed.Hits);

        // Unterminated quote keeps the remaining text as a plain term and warns.
        var unclosed = FileSearchService.Search(root, "report \"2026");
        Assert.Contains(unclosed.Warnings!, w => w.Contains("引号", StringComparison.Ordinal));
        Assert.Empty(unclosed.Hits); // no file name contains both "report" and "2026"

        var empty = FileSearchService.Search(root, "   ");
        Assert.Empty(empty.Hits);
        Assert.Null(empty.Error);
        Assert.False(empty.FromIndex);

        var missing = FileSearchService.Search(ws.PathOf("missing-root"), "notes");
        Assert.Empty(missing.Hits);
        Assert.NotNull(missing.Error);
    }

    // ---- Persistent filename index -----------------------------------------------------------------

    [Fact]
    public void Index_BuildSaveReload_QueriesMatchDirectSearch()
    {
        using var ws = new TempWorkspace("idx-basic");
        string root = DataTree(ws);
        string indexDir = ws.Dir("index");
        string path = FilenameIndex.FilePathForRoot(root, indexDir);

        Assert.Equal(indexDir, Path.GetDirectoryName(path));
        Assert.Equal(Path.Combine(indexDir, FilenameIndex.FileNameForRoot(root)), path);
        Assert.StartsWith("idx-", Path.GetFileName(path), StringComparison.Ordinal);
        Assert.EndsWith(".awafidx", path, StringComparison.Ordinal);
        Assert.EndsWith(Path.Combine("Awaf", "index"), FilenameIndex.DefaultDirectory, StringComparison.OrdinalIgnoreCase);

        var built = FilenameIndex.Build(root);
        Assert.False(built.Truncated);
        Assert.Equal(root, built.Root);
        Assert.True(built.EntryCount > 0);
        Assert.False(File.Exists(path));

        built.Save(indexDir);
        Assert.True(File.Exists(path));
        Assert.Empty(Directory.EnumerateFiles(indexDir, "*.tmp"));

        var loaded = FilenameIndex.TryLoad(root, indexDir, out string error);
        Assert.NotNull(loaded);
        Assert.Equal("", error);
        Assert.Equal(built.Root, loaded!.Root);
        Assert.Equal(built.EntryCount, loaded.EntryCount);
        Assert.Equal(built.DirectoriesScanned, loaded.DirectoriesScanned);
        Assert.Equal(built.BuiltAtUtc, loaded.BuiltAtUtc);
        Assert.False(loaded.Truncated);
        Assert.Equal(built.Entries.ToArray(), loaded.Entries.ToArray());

        string[] queries =
        [
            "photo",
            "type:image",
            "type:image size:>1kb",
            "ext:png,jpg",
            "notes type:text",
            "photo type:image ext:png size:>1kb",
            "type:folder",
            "modified:2020-01-01..2020-12-31",
            "size:1kb..10kb type:pdf",
            "报告 type:pdf",
            "type:image size:>99gb",
        ];
        foreach (string query in queries)
        {
            var direct = FileSearchService.Search(root, query);
            var indexed = FileSearchService.SearchIndex(loaded, query, elapsed: TimeSpan.FromMilliseconds(1));

            Assert.False(direct.FromIndex);
            Assert.True(indexed.FromIndex);
            Assert.Equal(direct.Error, indexed.Error);
            Assert.Equal(direct.Truncated, indexed.Truncated);
            Assert.Equal(direct.FilterSummary, indexed.FilterSummary);
            Assert.Equal(direct.Warnings ?? [], indexed.Warnings ?? []);
            Assert.Equal(
                direct.Hits.Select(h => (h.Entry.Path, h.RelativeFolder, h.Score, h.Entry.Kind, h.Entry.Size, h.Entry.IsDirectory)),
                indexed.Hits.Select(h => (h.Entry.Path, h.RelativeFolder, h.Score, h.Entry.Kind, h.Entry.Size, h.Entry.IsDirectory)));
        }

        var indexedFilters = FileSearchService.SearchIndex(loaded, "size:abc photo type:image");
        Assert.Single(indexedFilters.Warnings!);
        Assert.Contains("size:abc", indexedFilters.Warnings![0]);
        Assert.Empty(indexedFilters.Hits);
        Assert.Equal(["类型：image"], indexedFilters.FilterLabels);
    }

    [Fact]
    public async Task Index_ServiceBuildsPersistsThenReusesFreshIndex()
    {
        using var ws = new TempWorkspace("idx-service");
        string root = DataTree(ws);
        string indexDir = ws.Dir("index");
        string indexFile = FilenameIndex.FilePathForRoot(root, indexDir);

        var progress1 = new RecordingProgress();
        var first = await FileIndexService.SearchUsingIndexAsync(root, "type:image size:>1kb", progress: progress1, indexDirectory: indexDir);

        Assert.True(first.FromIndex);
        Assert.Null(first.Error);
        Assert.NotEmpty(progress1.Items);
        Assert.All(progress1.Items, p => Assert.True(p.DirectoriesScanned >= 1 && p.EntriesFound >= 0));
        Assert.True(File.Exists(indexFile));
        Assert.Empty(Directory.EnumerateFiles(indexDir, "*.tmp"));
        Assert.Equal(["photo-big.jpg", "photo-deep.png", "photo.png"], first.Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal(["类型：image", "大小：>1kb"], first.FilterLabels);
        Assert.Equal("类型：image · 大小：>1kb", first.FilterSummary);

        var loaded = FilenameIndex.TryLoad(root, indexDir, out string error);
        Assert.NotNull(loaded);
        Assert.Equal("", error);
        Assert.True(loaded!.IsFresh(DateTime.UtcNow));
        Assert.False(loaded.IsFresh(DateTime.UtcNow.AddMinutes(11)));
        DateTime builtAt = loaded.BuiltAtUtc;

        // A fresh index answers the second search without rebuilding or reporting progress.
        var progress2 = new RecordingProgress();
        var second = await FileIndexService.SearchUsingIndexAsync(root, "type:image size:>1kb", progress: progress2, indexDirectory: indexDir);
        Assert.True(second.FromIndex);
        Assert.Empty(progress2.Items);
        Assert.Equal(first.Hits.Select(h => h.Entry.Path), second.Hits.Select(h => h.Entry.Path));
        Assert.Equal(builtAt, FilenameIndex.TryLoad(root, indexDir, out _)!.BuiltAtUtc);

        // A direct FileSearchService call never writes an index.
        string otherRoot = ws.Dir("other");
        ws.Write("other/plain.txt", "p");
        var direct = FileSearchService.Search(otherRoot, "plain");
        Assert.False(direct.FromIndex);
        Assert.False(File.Exists(FilenameIndex.FilePathForRoot(otherRoot, indexDir)));
    }

    [Fact]
    public async Task Index_StaleRefreshPicksUpAddedAndDeletedFiles()
    {
        using var ws = new TempWorkspace("idx-refresh");
        string root = ws.Dir("data");
        ws.Write("data/keep.txt", "k");
        ws.Write("data/remove.txt", "r");
        string indexDir = ws.Dir("index");

        var first = await FileIndexService.SearchUsingIndexAsync(root, "type:text", indexDirectory: indexDir);
        Assert.True(first.FromIndex);
        Assert.Equal(["keep.txt", "remove.txt"], first.Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());

        File.Delete(ws.PathOf("data/remove.txt"));
        ws.Write("data/added.txt", "new");
        await Task.Delay(15);

        var progress = new RecordingProgress();
        var refreshed = await FileIndexService.SearchUsingIndexAsync(root, "type:text", progress: progress, indexDirectory: indexDir, ttl: TimeSpan.Zero);
        Assert.True(refreshed.FromIndex);
        Assert.NotEmpty(progress.Items); // stale index was actually rebuilt
        Assert.Equal(["added.txt", "keep.txt"], refreshed.Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());

        // Until the TTL elapses the persisted snapshot is served as-is (no fresh disk enumeration).
        File.Delete(ws.PathOf("data/added.txt"));
        var cached = await FileIndexService.SearchUsingIndexAsync(root, "type:text", indexDirectory: indexDir);
        Assert.True(cached.FromIndex);
        Assert.Contains(cached.Hits, h => h.Entry.Name == "added.txt");

        await Task.Delay(15);
        var refreshedAgain = await FileIndexService.SearchUsingIndexAsync(root, "type:text", indexDirectory: indexDir, ttl: TimeSpan.Zero);
        Assert.Equal(["keep.txt"], refreshedAgain.Hits.Select(h => h.Entry.Name));
    }

    [Fact]
    public async Task Index_CorruptTruncatedOrIncompatibleFileRecoversCleanly()
    {
        using var ws = new TempWorkspace("idx-corrupt");
        string root = DataTree(ws);
        string indexDir = ws.Dir("index");
        string path = FilenameIndex.FilePathForRoot(root, indexDir);

        // Missing file: TryLoad reports an error but never throws.
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string missingError));
        Assert.NotEmpty(missingError);

        var seeded = await FileIndexService.SearchUsingIndexAsync(root, "type:image", indexDirectory: indexDir);
        Assert.True(seeded.FromIndex);
        Assert.True(File.Exists(path));

        // Garbage bytes.
        IndexFileTestHelper.ReplaceFile(path, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string garbageError));
        Assert.NotEmpty(garbageError);
        var afterGarbage = await FileIndexService.SearchUsingIndexAsync(root, "type:image", indexDirectory: indexDir);
        Assert.True(afterGarbage.FromIndex);
        Assert.Equal(seeded.Hits.Select(h => h.Entry.Path), afterGarbage.Hits.Select(h => h.Entry.Path));
        Assert.NotNull(FilenameIndex.TryLoad(root, indexDir, out _)); // rebuilt and persisted

        // Empty file.
        IndexFileTestHelper.ReplaceFile(path, []);
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string emptyError));
        Assert.NotEmpty(emptyError);

        // Truncated valid index.
        byte[] valid = File.ReadAllBytes(path);
        IndexFileTestHelper.ReplaceFile(path, valid[..(valid.Length / 2)]);
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string truncatedError));
        Assert.NotEmpty(truncatedError);
        var afterTruncate = await FileIndexService.SearchUsingIndexAsync(root, "notes type:text", indexDirectory: indexDir);
        Assert.True(afterTruncate.FromIndex);
        Assert.Contains(afterTruncate.Hits, h => h.Entry.Name == "notes.txt");

        // Single flipped payload byte fails the checksum.
        byte[] validAgain = File.ReadAllBytes(path);
        validAgain[20] ^= 0xFF;
        IndexFileTestHelper.ReplaceFile(path, validAgain);
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string checksumError));
        Assert.NotEmpty(checksumError);
        await FileIndexService.SearchUsingIndexAsync(root, "notes", indexDirectory: indexDir);

        // Older/newer format version is rejected without throwing.
        byte[] versioned = File.ReadAllBytes(path);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(versioned.AsSpan(8, 4), FilenameIndex.FormatVersion + 1);
        IndexFileTestHelper.ReplaceFile(path, versioned);
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string versionError));
        Assert.Contains("版本", versionError);

        var afterVersion = await FileIndexService.SearchUsingIndexAsync(root, "notes", indexDirectory: indexDir);
        Assert.True(afterVersion.FromIndex);
        Assert.Contains(afterVersion.Hits, h => h.Entry.Name == "notes.txt");
        Assert.NotNull(FilenameIndex.TryLoad(root, indexDir, out _));
    }

    [Fact]
    public async Task Index_IndexDirectoryFailureFallsBackOrUsesMemory()
    {
        using var ws = new TempWorkspace("idx-fallback");
        string root = DataTree(ws);
        string indexDir = ws.Dir("index");

        // Root missing: direct search reports the friendly error.
        var missingRoot = await FileIndexService.SearchUsingIndexAsync(ws.PathOf("gone"), "notes", indexDirectory: indexDir);
        Assert.False(missingRoot.FromIndex);
        Assert.NotNull(missingRoot.Error);
        Assert.Empty(missingRoot.Hits);

        // Invalid query input keeps the direct-search empty outcome.
        var empty = await FileIndexService.SearchUsingIndexAsync(root, "   ", indexDirectory: indexDir);
        Assert.Empty(empty.Hits);
        Assert.Null(empty.Error);
        Assert.False(File.Exists(FilenameIndex.FilePathForRoot(root, indexDir)));

        // Index directory path is blocked by a file: persistence fails, in-memory index still answers.
        string blocked = ws.PathOf("blocked-index");
        File.WriteAllText(blocked, "not a directory");
        var blockedOutcome = await FileIndexService.SearchUsingIndexAsync(root, "notes type:text", indexDirectory: blocked);
        Assert.True(blockedOutcome.FromIndex);
        Assert.Contains(blockedOutcome.Hits, h => h.Entry.Name == "notes.txt");
        Assert.Null(blockedOutcome.Error);

        // Direct fallback still works when the index cannot even be loaded (corrupt) and building is bounded.
        var bounded = await FileIndexService.SearchUsingIndexAsync(root, "photo", indexDirectory: indexDir, maxEntries: 1);
        Assert.True(bounded.FromIndex);
        Assert.True(bounded.Truncated);
    }

    [Fact]
    public async Task Index_CancellationThrowsAndLeavesNoTempFiles()
    {
        using var ws = new TempWorkspace("idx-cancel");
        string root = ws.Dir("data");
        ws.Write("data/a.txt", "a");
        ws.Write("data/sub/b.txt", "b");
        ws.Write("data/sub/deep/c.txt", "c");
        string indexDir = ws.Dir("index");
        string indexFile = FilenameIndex.FilePathForRoot(root, indexDir);

        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => FilenameIndex.Build(root, ct: preCancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FileIndexService.SearchUsingIndexAsync(root, "txt", indexDirectory: indexDir, ct: preCancelled.Token));
        Assert.False(File.Exists(indexFile));
        Assert.Empty(Directory.EnumerateFiles(indexDir));

        using var duringBuild = new CancellationTokenSource();
        var progress = new InlineProgress<IndexBuildProgress>(p =>
        {
            if (p.DirectoriesScanned >= 1) duringBuild.Cancel();
        });
        Assert.ThrowsAny<OperationCanceledException>(() => FilenameIndex.Build(root, progress: progress, ct: duringBuild.Token));
        Assert.Empty(Directory.EnumerateFiles(indexDir));

        using var duringService = new CancellationTokenSource();
        var serviceProgress = new InlineProgress<IndexBuildProgress>(p =>
        {
            if (p.DirectoriesScanned >= 1) duringService.Cancel();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FileIndexService.SearchUsingIndexAsync(root, "txt", progress: serviceProgress, indexDirectory: indexDir, ct: duringService.Token));
        Assert.False(File.Exists(indexFile));
        Assert.Empty(Directory.EnumerateFiles(indexDir, "*.tmp"));
        Assert.Empty(Directory.EnumerateFiles(indexDir, "*.awafidx"));

        // Progress observers that throw must not break indexing.
        var throwing = new InlineProgress<IndexBuildProgress>(_ => throw new InvalidOperationException("observer failed"));
        var built = FilenameIndex.Build(root, progress: throwing);
        Assert.Equal(5, built.EntryCount);
    }

    [Fact]
    public void Index_BoundsEntriesDepthAndDirectories()
    {
        using var ws = new TempWorkspace("idx-bounds");
        string root = DataTree(ws);

        var capped = FilenameIndex.Build(root, maxEntries: 2);
        Assert.True(capped.Truncated);
        Assert.Equal(2, capped.EntryCount);

        var shallow = FilenameIndex.Build(root, maxDepth: 0);
        Assert.False(shallow.Truncated);
        Assert.All(shallow.Entries, e => Assert.Equal("", e.RelativeFolder));
        Assert.Contains(shallow.Entries, e => e.Name == "photo.png");
        Assert.Contains(shallow.Entries, e => e.Name == "sub" && e.IsDirectory);
        Assert.DoesNotContain(shallow.Entries, e => e.Name == "photo-big.jpg");

        var dirsOnly = FilenameIndex.Build(root, maxDirectories: 1);
        Assert.True(dirsOnly.Truncated);
        Assert.Equal(1, dirsOnly.DirectoriesScanned);
        Assert.All(dirsOnly.Entries, e => Assert.Equal("", e.RelativeFolder));
        Assert.DoesNotContain(dirsOnly.Entries, e => e.Name == "photo-big.jpg");

        // Truncation is persisted through save/load.
        string indexDir = ws.Dir("index");
        capped.Save(indexDir);
        var loaded = FilenameIndex.TryLoad(root, indexDir, out string error);
        Assert.NotNull(loaded);
        Assert.Equal("", error);
        Assert.True(loaded!.Truncated);
        Assert.Equal(2, loaded.EntryCount);
    }

    [Fact]
    public async Task Index_MultipleRootsUseDistinctFiles()
    {
        using var ws = new TempWorkspace("idx-roots");
        string rootA = ws.Dir("a");
        string rootB = ws.Dir("b");
        ws.Write("a/alpha.txt", "a");
        ws.Write("b/beta.txt", "b");
        string indexDir = ws.Dir("index");

        string pathA = FilenameIndex.FilePathForRoot(rootA, indexDir);
        string pathB = FilenameIndex.FilePathForRoot(rootB, indexDir);
        Assert.NotEqual(pathA, pathB);
        Assert.Equal(FilenameIndex.FileNameForRoot(rootA), FilenameIndex.FileNameForRoot(rootA.ToUpperInvariant() + Path.DirectorySeparatorChar));

        var a = await FileIndexService.SearchUsingIndexAsync(rootA, "type:text", indexDirectory: indexDir);
        var b = await FileIndexService.SearchUsingIndexAsync(rootB, "type:text", indexDirectory: indexDir);
        Assert.True(a.FromIndex);
        Assert.True(b.FromIndex);
        Assert.Equal(["alpha.txt"], a.Hits.Select(h => h.Entry.Name));
        Assert.Equal(["beta.txt"], b.Hits.Select(h => h.Entry.Name));
        Assert.All(a.Hits, h => Assert.Equal(rootA, Path.GetDirectoryName(h.Entry.Path)));
        Assert.All(b.Hits, h => Assert.Equal(rootB, Path.GetDirectoryName(h.Entry.Path)));

        Assert.Equal(2, Directory.EnumerateFiles(indexDir, "*.awafidx").Count());
        var loadedA = FilenameIndex.TryLoad(rootA, indexDir, out string errorA);
        var loadedB = FilenameIndex.TryLoad(rootB, indexDir, out string errorB);
        Assert.Equal("", errorA);
        Assert.Equal("", errorB);
        Assert.Equal(rootA, loadedA!.Root);
        Assert.Equal(rootB, loadedB!.Root);

        // Pointing root A's file at root B is rejected as a root mismatch.
        IndexFileTestHelper.ReplaceFile(pathB, File.ReadAllBytes(pathA));
        Assert.Null(FilenameIndex.TryLoad(rootB, indexDir, out string mismatchError));
        Assert.NotEmpty(mismatchError);
    }

    [Fact]
    public void Index_HiddenFilteringMatchesDirectSearchAndSurvivesReload()
    {
        using var ws = new TempWorkspace("idx-hidden");
        string root = ws.Dir("root");
        ws.Write("root/visible.txt", "v");
        ws.Write("root/visibleDir/child.txt", "c");
        ws.Write("root/hidden.txt", "h");
        string hiddenDir = ws.Dir("root/hiddenDir");
        ws.Write("root/hiddenDir/inside.txt", "i");
        File.SetAttributes(ws.PathOf("root/hidden.txt"), File.GetAttributes(ws.PathOf("root/hidden.txt")) | FileAttributes.Hidden);
        File.SetAttributes(hiddenDir, File.GetAttributes(hiddenDir) | FileAttributes.Hidden);

        var built = FilenameIndex.Build(root);
        var inside = built.Entries.Single(e => e.Name == "inside.txt");
        Assert.True(inside.InHiddenFolder);
        Assert.True(inside.IsEffectivelyHidden);
        Assert.False(inside.IsHidden);
        Assert.True(built.Entries.Single(e => e.Name == "hidden.txt").IsHidden);
        Assert.True(built.Entries.Single(e => e.Name == "hiddenDir").IsHidden);

        string indexDir = ws.Dir("index");
        built.Save(indexDir);
        var loaded = FilenameIndex.TryLoad(root, indexDir, out string error);
        Assert.NotNull(loaded);
        Assert.Equal("", error);

        foreach (bool includeHidden in new[] { false, true })
        {
            foreach (string query in new[] { "txt", "type:folder", "type:text" })
            {
                var direct = FileSearchService.Search(root, query, includeHidden);
                var indexed = FileSearchService.SearchIndex(loaded!, query, includeHidden);
                Assert.Equal(
                    direct.Hits.Select(h => (h.Entry.Path, h.RelativeFolder, h.Score)),
                    indexed.Hits.Select(h => (h.Entry.Path, h.RelativeFolder, h.Score)));
            }
        }

        var defaultText = FileSearchService.SearchIndex(loaded!, "txt");
        Assert.Equal(["visible.txt", "child.txt"], defaultText.Hits.Select(h => h.Entry.Name));
        Assert.DoesNotContain(defaultText.Hits, h => h.Entry.Name is "hidden.txt" or "inside.txt");
        Assert.DoesNotContain(FileSearchService.SearchIndex(loaded!, "type:folder").Hits, h => h.Entry.Name == "hiddenDir");

        var hiddenText = FileSearchService.SearchIndex(loaded!, "txt", includeHidden: true);
        Assert.Contains(hiddenText.Hits, h => h.Entry.Name == "hidden.txt");
        Assert.Contains(hiddenText.Hits, h => h.Entry.Name == "inside.txt");
        Assert.Contains(FileSearchService.SearchIndex(loaded!, "type:folder", includeHidden: true).Hits, h => h.Entry.Name == "hiddenDir");
    }

    [Fact]
    public void Index_DoesNotFollowReparsePoints()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ws = new TempWorkspace("idx-reparse");
        using var outside = new TempWorkspace("idx-outside");
        string secret = outside.Dir("secret");
        outside.Write("secret/leak.txt", "secret");
        string root = ws.Dir("root");
        ws.Write("root/real.txt", "real");
        string link = Path.Combine(root, "junction");
        if (!TryCreateJunction(link, secret)) return; // environment cannot create junctions

        try
        {
            var index = FilenameIndex.Build(root);
            var node = index.Entries.Single(e => e.Name == "junction");
            Assert.True(node.IsDirectory);
            Assert.True(node.IsReparsePoint);
            Assert.DoesNotContain(index.Entries, e => e.Name == "leak.txt");
            Assert.DoesNotContain(index.Entries, e => e.RelativeFolder.Contains("junction", StringComparison.OrdinalIgnoreCase));

            Assert.Empty(FileSearchService.Search(root, "leak").Hits);
            Assert.Empty(FileSearchService.SearchIndex(index, "leak").Hits);
            Assert.Single(FileSearchService.SearchIndex(index, "real").Hits);

            string indexDir = ws.Dir("index");
            index.Save(indexDir);
            var loaded = FilenameIndex.TryLoad(root, indexDir, out string error);
            Assert.NotNull(loaded);
            Assert.Equal("", error);
            Assert.True(loaded!.Entries.Single(e => e.Name == "junction").IsReparsePoint);
        }
        finally
        {
            try { Directory.Delete(link, recursive: false); } catch { }
        }
    }

    [Fact]
    public async Task Index_ConcurrentSearchesAreSafe()
    {
        using var ws = new TempWorkspace("idx-concurrent");
        string root = DataTree(ws);
        string indexDir = ws.Dir("index");

        Task<SearchOutcome>[] tasks =
        [
            FileIndexService.SearchUsingIndexAsync(root, "type:image", indexDirectory: indexDir),
            FileIndexService.SearchUsingIndexAsync(root, "notes", indexDirectory: indexDir),
            FileIndexService.SearchUsingIndexAsync(root, "type:image", indexDirectory: indexDir),
            FileIndexService.SearchUsingIndexAsync(root, "notes", indexDirectory: indexDir),
        ];
        var results = await Task.WhenAll(tasks);

        for (int i = 0; i < results.Length; i++)
        {
            Assert.True(results[i].FromIndex);
            if (i % 2 == 0)
                Assert.Equal(["logo.svg", "photo-big.jpg", "photo-deep.png", "photo.png"],
                    results[i].Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
            else
                Assert.Equal(["notes.txt"], results[i].Hits.Select(h => h.Entry.Name));
        }

        var loaded = FilenameIndex.TryLoad(root, indexDir, out string error);
        Assert.NotNull(loaded);
        Assert.Equal("", error);
        Assert.Equal(FilenameIndex.Build(root).EntryCount, loaded!.EntryCount);
        Assert.Empty(Directory.EnumerateFiles(indexDir, "*.tmp"));
        Assert.Single(Directory.EnumerateFiles(indexDir, "*.awafidx"));
    }

    // ---- Store / UI integration --------------------------------------------------------------------

    static AwafStore NewIsolatedStore(string indexDirectory)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false, indexDirectory: indexDirectory);
    }

    [Fact]
    public void Store_SearchWithFilters_UsesInjectedIndexAndShowsChips()
    {
        using var ws = new TempWorkspace("store-search");
        string root = DataTree(ws);
        string indexDir = ws.Dir("store-index");
        using var store = NewIsolatedStore(indexDir);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(root));
        app.Pump(3);

        Assert.Equal(indexDir, store.SearchIndexDirectory);
        store.SetFilter("photo type:image ext:png size:>1kb");
        store.CommitSearch();
        Assert.True(app.WaitUntil(() => store.Search.Peek() is { Running: false, Outcome: not null }));
        app.Pump(3);

        var state = store.Search.Peek()!;
        var outcome = state.Outcome!;
        Assert.False(state.Running);
        Assert.False(state.BuildingIndex);
        Assert.True(outcome.FromIndex);
        Assert.Equal(3, outcome.FilterLabels!.Count);
        Assert.Equal(["photo.png", "photo-deep.png"], outcome.Hits.Select(h => h.Entry.Name));
        Assert.Equal(2, store.CurrentRows.Count);
        Assert.True(File.Exists(FilenameIndex.FilePathForRoot(root, indexDir)));

        Assert.NotNull(app.FindById("search-banner"));
        Assert.NotNull(app.FindById("search-clear-btn"));
        var chips = app.RequireById("search-filter-chips");
        Assert.Equal(outcome.FilterLabels.Count, chips.Children.Count);
        Assert.Null(app.FindById("search-warning"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        // Clearing the search restores the folder listing and removes the banner.
        store.ClearSearch();
        app.Pump(3);
        Assert.Null(store.Search.Peek());
        Assert.Null(app.FindById("search-banner"));
        Assert.Equal("", store.Filter.Peek());
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "notes.txt");

        // A second search reuses the fresh persisted index.
        store.SetFilter("notes type:text");
        store.CommitSearch();
        Assert.True(app.WaitUntil(() => store.Search.Peek() is { Running: false, Outcome: not null }));
        app.Pump(3);
        var second = store.Search.Peek()!.Outcome!;
        Assert.True(second.FromIndex);
        Assert.Equal(["notes.txt"], second.Hits.Select(h => h.Entry.Name));
        int secondChipCount = app.RequireById("search-filter-chips").Children.Count;
        Assert.Equal(1, secondChipCount);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Store_SearchShowsWarningForMalformedFilter()
    {
        using var ws = new TempWorkspace("store-warning");
        string root = DataTree(ws);
        using var store = NewIsolatedStore(ws.Dir("store-index"));
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(root));
        app.Pump(3);

        store.SetFilter("notes type:unicorn");
        store.CommitSearch();
        Assert.True(app.WaitUntil(() => store.Search.Peek() is { Running: false, Outcome: not null }));
        app.Pump(3);

        var outcome = store.Search.Peek()!.Outcome!;
        Assert.True(outcome.FromIndex);
        Assert.True(outcome.HasWarnings);
        Assert.Empty(outcome.Hits);
        Assert.NotNull(app.FindById("search-banner"));
        Assert.NotNull(app.FindById("search-warning"));
        Assert.Null(app.FindById("search-filter-chips"));
        Assert.NotNull(app.FindById("search-clear-btn"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        store.ClearSearch();
        app.Pump(3);
        Assert.Null(app.FindById("search-banner"));
    }

    [Fact]
    public void Store_SearchBannerRendersIndexingProgress()
    {
        using var ws = new TempWorkspace("store-progress");
        string root = DataTree(ws);
        using var store = NewIsolatedStore(ws.Dir("store-index"));
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(root));
        app.Pump(3);

        store.Search.Value = new SearchState
        {
            Root = root,
            Query = "photo",
            Running = true,
            BuildingIndex = true,
            IndexedEntries = 123,
            IndexedDirectories = 4,
        };
        app.Pump(3);
        Assert.NotNull(app.FindById("search-banner"));
        Assert.Null(app.FindById("search-filter-chips"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        store.Search.Value = null;
        app.Pump(3);
        Assert.Null(app.FindById("search-banner"));
    }

    // ---- Helpers -----------------------------------------------------------------------------------

    sealed class RecordingProgress : IProgress<IndexBuildProgress>
    {
        readonly object _gate = new();
        readonly List<IndexBuildProgress> _items = [];

        public IReadOnlyList<IndexBuildProgress> Items
        {
            get { lock (_gate) return [.. _items]; }
        }

        public void Report(IndexBuildProgress value)
        {
            lock (_gate) _items.Add(value);
        }
    }

    sealed class InlineProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    static bool TryCreateJunction(string link, string target)
    {
        try
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var process = Process.Start(psi);
            if (process is null) return false;
            if (!process.WaitForExit(5000))
            {
                try { process.Kill(); } catch { }
                return false;
            }
            return process.ExitCode == 0 && Directory.Exists(link);
        }
        catch
        {
            return false;
        }
    }
}
