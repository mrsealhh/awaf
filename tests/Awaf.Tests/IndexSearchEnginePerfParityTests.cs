using Awaf.Core;

namespace Awaf.Tests;

public sealed class IndexSearchEnginePerfParityTests
{
    static readonly DateTime s_now = new(2025, 6, 10, 12, 0, 0, DateTimeKind.Local);
    static readonly DateTime s_base = new(2025, 3, 1, 0, 0, 0, DateTimeKind.Unspecified);

    static IndexEntry Item(
        string name,
        string? folder = null,
        bool directory = false,
        bool hidden = false,
        bool system = false,
        bool inHiddenFolder = false,
        long size = 100,
        DateTime? modified = null,
        FileKind? kind = null)
    {
        folder ??= "";
        string? extension = directory ? null : Path.GetExtension(name).ToLowerInvariant();
        if (extension is { Length: 0 }) extension = null;
        DateTime m = modified ?? s_base;
        return new IndexEntry(
            name, folder, extension, directory, hidden, system, false, inHiddenFolder,
            directory ? 0 : size, m.Ticks, m.AddDays(-3).Ticks,
            kind ?? (directory ? FileKind.Folder : FileClassifier.Classify(name, directory)));
    }

    static IndexEntry[] BuildDenseEntries()
    {
        var rng = new Random(20260731);
        string[] folders = ["", "docs", "docs\\2025", "客户资料", "src\\core", "a\\b\\c"];
        string[] names =
        [
            "report", "report sample", "report alpha", "report beta", "report-2025",
            "annual report", "budget report", "report.txt", "report.md", "report.pdf",
            "客户名单", "客户合同", "客户-报告", "README.md", "index.ts", "config.json",
        ];
        var entries = new List<IndexEntry>();
        for (int i = 0; i < 900; i++)
        {
            string name;
            int kind = i % 10;
            if (kind <= 2)
                name = $"report {names[i % 4]}-{i % 30:000}";
            else if (kind <= 4)
                name = $"annual report-{i % 25:000}";
            else if (kind <= 5)
                name = $"客户名单-{i % 12:000}";
            else if (kind <= 6)
                name = $"{names[(i / 3) % names.Length]}-{i % 7:00}";
            else
                name = $"budget report-{i:0000}";

            if (i % 7 == 0 && !name.EndsWith(".txt", StringComparison.Ordinal)) name += ".txt";
            if (i % 11 == 0 && !name.EndsWith(".md", StringComparison.Ordinal)) name += ".md";
            string folder = folders[rng.Next(folders.Length)];
            DateTime modified = s_base.AddDays(rng.Next(-120, 180)).AddMinutes(rng.Next(1440));
            entries.Add(Item(
                name, folder, i % 23 == 0,
                hidden: rng.Next(17) == 0,
                system: rng.Next(61) == 0,
                inHiddenFolder: rng.Next(29) == 0,
                size: rng.NextInt64(0, 3_000_000),
                modified: modified));
        }
        entries.Add(Item("report", "", size: 1, modified: s_base, kind: FileKind.Other));
        entries.Add(Item("report", "docs", size: 2, modified: s_base, kind: FileKind.Other));
        return [.. entries];
    }

    static void AssertOutcomesEqual(SearchOutcome expected, SearchOutcome actual, string context)
    {
        Assert.True(expected.Hits.Count == actual.Hits.Count,
            $"{context}: hit count expected {expected.Hits.Count} actual {actual.Hits.Count}");
        Assert.True(expected.Truncated == actual.Truncated, $"{context}: truncated");
        for (int i = 0; i < expected.Hits.Count; i++)
            Assert.True(expected.Hits[i].Equals(actual.Hits[i]), $"{context}: hit {i} differs");
    }

    [Fact]
    public void TwoPhaseAndParallelPaths_MatchSinglePassSequentialReference()
    {
        IndexEntry[] entries = BuildDenseEntries();
        using var index = FilenameIndex.FromEntries(@"C:\perf-parity", entries, truncated: false, directoriesScanned: 9);
        var delta = new FilenameIndexDelta();
        delta.AddOrUpdate(Item("report overlay.txt", "docs", size: 999, modified: s_base));
        delta.AddOrUpdate(Item("客户合同-overlay.txt", "", size: 998, modified: s_base));
        delta.Remove("docs", "report.txt");
        FilenameIndexOverlay overlay = FilenameIndexOverlay.Empty.Apply(delta);

        string[] rawQueries =
        [
            "report", "report sample", "annual report", "budget", "客户",
            "report ext:txt", "type:folder report", "size:>1kb report", "zzz-miss",
        ];
        int[] maxChoices = [1, 5, 20, 100, 1000, int.MaxValue];
        int savedName = SearchIndexEngine.ParallelNameThreshold;
        int savedEntry = SearchIndexEngine.ParallelEntryThreshold;
        bool savedTwoPhase = SearchIndexEngine.TwoPhaseCollection;
        try
        {
            foreach (string raw in rawQueries)
            {
                SearchQuery query = SearchQuery.Parse(raw, s_now);
                foreach (int maxResults in maxChoices)
                {
                    foreach (bool includeHidden in new[] { false, true })
                    {
                        foreach (FilenameIndexOverlay? activeOverlay in new FilenameIndexOverlay?[] { null, overlay })
                        {
                            SearchIndexEngine.ParallelNameThreshold = int.MaxValue;
                            SearchIndexEngine.ParallelEntryThreshold = int.MaxValue;
                            SearchIndexEngine.TwoPhaseCollection = false;
                            SearchOutcome reference = FileSearchService.SearchIndex(
                                index, query, includeHidden, maxResults, TimeSpan.Zero, activeOverlay, CancellationToken.None);

                            foreach (int threshold in new[] { int.MaxValue, 0 })
                            {
                                foreach (bool twoPhase in new[] { true, false })
                                {
                                    SearchIndexEngine.ParallelNameThreshold = threshold;
                                    SearchIndexEngine.ParallelEntryThreshold = threshold;
                                    SearchIndexEngine.TwoPhaseCollection = twoPhase;
                                    SearchOutcome actual = FileSearchService.SearchIndex(
                                        index, query, includeHidden, maxResults, TimeSpan.Zero, activeOverlay, CancellationToken.None);
                                    AssertOutcomesEqual(reference, actual,
                                        $"q=[{raw}] max={maxResults} hidden={includeHidden} overlay={activeOverlay is not null} threshold={threshold} twoPhase={twoPhase}");
                                }
                            }
                        }
                    }
                }
            }
        }
        finally
        {
            SearchIndexEngine.ParallelNameThreshold = savedName;
            SearchIndexEngine.ParallelEntryThreshold = savedEntry;
            SearchIndexEngine.TwoPhaseCollection = savedTwoPhase;
        }
    }

    [Fact]
    public void EngineRanking_MatchesNaturalStringComparerOrder()
    {
        string[] names =
        [
            "t-alpha.txt", "t-ALPHA.txt", "t-alpha2.txt", "t-alpha10.txt", "t-alpha02.txt",
            "t-alpha002.txt", "t-客户.txt", "t-客户2.txt", "t-客户10.txt", "t-客户合同.txt",
            "t-한글.txt", "t-かな.txt", "t-éclair.txt", "t-eclair.txt", "t-Σίσυφος.txt",
            "t-🚀.txt", "t-ﬁle.txt", "t-İstanbul.txt", "t-000.txt", "t-0.txt", "t-00.txt",
            "t-1.txt", "t-01.txt", "t-001.txt", "t-10.txt", "t-a b.txt", "t-a-b.txt",
            "t-a_b.txt", "t-a.b.txt", "t-A.txt", "t-" + new string('z', 1200) + ".txt",
            "t-目录-01.txt", "t-目录-1.txt", "t-目录-001.txt", "t-预算2.txt", "t-预算10.txt",
        ];
        var entries = new List<IndexEntry>();
        foreach (string name in names)
            entries.Add(Item(name, "docs", size: 42, modified: s_base, kind: FileKind.Text));
        for (int i = 0; i < names.Length; i += 3)
            entries.Add(Item(names[i], "docs", size: 42, modified: s_base, kind: FileKind.Text));
        using var index = FilenameIndex.FromEntries(@"C:\perf-order", entries, truncated: false, directoriesScanned: 1);
        SearchQuery query = SearchQuery.Parse("t", s_now);
        SearchOutcome outcome = FileSearchService.SearchIndex(index, query, includeHidden: false, maxResults: entries.Count);
        Assert.Equal(entries.Count, outcome.Hits.Count);
        var expected = entries
            .Select(e => e.Name)
            .OrderBy(n => n, NaturalStringComparer.Instance)
            .ThenBy(n => n, StringComparer.Ordinal)
            .ToArray();
        string[] actual = outcome.Hits.Select(h => h.Entry.Name).ToArray();
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void EngineRanking_MatchesNaturalOrder_ForRandomUnicodeNames()
    {
        var rng = new Random(99173);
        string[] pool =
        [
            "a", "A", "b", "B", "c", "Z", "0", "1", "2", "9", "-", "_", ".", " ",
            "客", "户", "名", "单", "目", "录", "预", "算", "한", "글", "か", "な",
            "é", "E", "Σ", "σ", "🚀", "ﬁ", "İ", "z",
        ];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<IndexEntry>();
        while (entries.Count < 400)
        {
            int length = rng.Next(1, 8);
            var sb = new System.Text.StringBuilder("x");
            for (int i = 0; i < length; i++) sb.Append(pool[rng.Next(pool.Length)]);
            string name = sb.ToString();
            if (!seen.Add(name)) continue;
            entries.Add(Item(name, "docs", size: 42, modified: s_base, kind: FileKind.Text));
        }
        using var index = FilenameIndex.FromEntries(@"C:\perf-order-random", entries, truncated: false, directoriesScanned: 1);
        SearchQuery query = SearchQuery.Parse("x", s_now);
        SearchOutcome outcome = FileSearchService.SearchIndex(index, query, includeHidden: false, maxResults: entries.Count);
        Assert.Equal(entries.Count, outcome.Hits.Count);
        var expected = entries
            .Select(e => e.Name)
            .OrderBy(n => n, NaturalStringComparer.Instance)
            .ThenBy(n => n, StringComparer.Ordinal)
            .ToArray();
        string[] actual = outcome.Hits.Select(h => h.Entry.Name).ToArray();
        Assert.Equal(expected, actual);
    }
}
