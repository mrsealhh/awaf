using Awaf.Core;

namespace Awaf.Tests;

public sealed class IndexSearchEngineParallelTests
{
    static readonly DateTime s_now = new(2025, 6, 10, 12, 0, 0, DateTimeKind.Local);
    static readonly DateTime s_base = new(2025, 3, 1, 0, 0, 0, DateTimeKind.Unspecified);

    static IndexEntry Item(
        string name,
        string folder = "",
        bool directory = false,
        bool hidden = false,
        bool system = false,
        bool inHiddenFolder = false,
        long size = 100,
        DateTime? modified = null,
        FileKind? kind = null)
    {
        string? extension = directory ? null : Path.GetExtension(name).ToLowerInvariant();
        if (extension is { Length: 0 }) extension = null;
        DateTime m = modified ?? s_base;
        return new IndexEntry(
            name, folder, extension, directory, hidden, system, false, inHiddenFolder,
            directory ? 0 : size, m.Ticks, m.AddDays(-3).Ticks,
            kind ?? (directory ? FileKind.Folder : FileClassifier.Classify(name, directory)));
    }

    static IndexEntry[] BuildEntries()
    {
        var rng = new Random(2026);
        string[] words =
        [
            "report", "annual", "budget", "客户", "预算", "photo", "notes", "2026", "v1.2",
            "Straße", "ﬁle", "Σίσυφος", "🚀", "alpha", "beta",
        ];
        string[] folders = ["", "docs", "docs\\2025", "客户资料", "src\\core", "a\\b\\c"];
        string[] extensions = [".txt", ".md", ".png", ".cs", ".pdf", ""];
        var entries = new List<IndexEntry>();
        for (int i = 0; i < 320; i++)
        {
            bool dir = i % 17 == 0;
            int parts = 1 + rng.Next(3);
            string name = "";
            for (int p = 0; p < parts; p++)
            {
                if (p > 0) name += p % 2 == 0 ? " " : "-";
                name += words[rng.Next(words.Length)];
            }
            if (!dir) name += extensions[rng.Next(extensions.Length)];
            string folder = folders[rng.Next(folders.Length)];
            DateTime modified = s_base.AddDays(rng.Next(-300, 300)).AddMinutes(rng.Next(1440));
            entries.Add(Item(
                name, folder, dir,
                hidden: rng.Next(19) == 0,
                system: rng.Next(53) == 0,
                inHiddenFolder: rng.Next(23) == 0,
                size: rng.NextInt64(0, 2_000_000),
                modified: modified));
        }
        entries.Add(Item("report.txt", "docs", size: 42, modified: s_base));
        entries.Add(Item("report.txt", "docs\\2025", size: 43, modified: s_base));
        entries.Add(Item("report", "", size: 0, modified: s_base, kind: FileKind.Other));
        entries.Add(Item(new string('r', 1200) + ".txt", "long", size: 1, modified: s_base));
        return [.. entries];
    }

    static void AssertOutcomesEqual(SearchOutcome expected, SearchOutcome actual)
    {
        Assert.Equal(expected.Root, actual.Root);
        Assert.Equal(expected.Query, actual.Query);
        Assert.Equal(expected.DirectoriesScanned, actual.DirectoriesScanned);
        Assert.Equal(expected.Truncated, actual.Truncated);
        Assert.Equal(expected.Error, actual.Error);
        Assert.Equal(expected.FromIndex, actual.FromIndex);
        Assert.Equal(expected.FilterSummary, actual.FilterSummary);
        Assert.Equal(expected.FilterLabels ?? [], actual.FilterLabels ?? []);
        Assert.Equal(expected.Warnings ?? [], actual.Warnings ?? []);
        Assert.Equal(expected.Hits.Count, actual.Hits.Count);
        for (int i = 0; i < expected.Hits.Count; i++)
            Assert.Equal(expected.Hits[i], actual.Hits[i]);
    }

    [Fact]
    public void ParallelAndSequentialPaths_ProduceIdenticalOutcomes()
    {
        IndexEntry[] entries = BuildEntries();
        using var index = FilenameIndex.FromEntries(@"C:\parallel-parity", entries, truncated: false, directoriesScanned: 11);
        var upsert = Item("report-overlay.txt", "docs", size: 999, modified: s_base);
        var delta = new FilenameIndexDelta();
        delta.AddOrUpdate(upsert);
        delta.Remove("docs", "report.txt");
        FilenameIndexOverlay overlay = FilenameIndexOverlay.Empty.Apply(delta);

        string[] rawQueries =
        [
            "report", "report 2026", "REPORT annual", "客户", "客户 预算", "ext:txt", "type:folder",
            "report ext:md", "size:>1kb", "modified:>=2025-01-01", "Straße", "ﬁle", "Σίσυφος",
            "🚀", "a", "zzz-no-match", "report type:text ext:txt size:<100kb",
        ];
        int[] maxChoices = [0, 1, 3, 50, 1000, int.MaxValue];
        int savedEntryThreshold = SearchIndexEngine.ParallelEntryThreshold;
        int savedNameThreshold = SearchIndexEngine.ParallelNameThreshold;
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
                            SearchIndexEngine.ParallelEntryThreshold = int.MaxValue;
                            SearchIndexEngine.ParallelNameThreshold = int.MaxValue;
                            SearchOutcome sequential = FileSearchService.SearchIndex(
                                index, query, includeHidden, maxResults, TimeSpan.Zero, activeOverlay, CancellationToken.None);

                            SearchIndexEngine.ParallelEntryThreshold = 0;
                            SearchIndexEngine.ParallelNameThreshold = 0;
                            SearchOutcome parallel = FileSearchService.SearchIndex(
                                index, query, includeHidden, maxResults, TimeSpan.Zero, activeOverlay, CancellationToken.None);

                            AssertOutcomesEqual(sequential, parallel);
                        }
                    }
                }
            }
        }
        finally
        {
            SearchIndexEngine.ParallelEntryThreshold = savedEntryThreshold;
            SearchIndexEngine.ParallelNameThreshold = savedNameThreshold;
        }
    }
}
