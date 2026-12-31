using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class SearchEngineTests
{
    static readonly DateTime s_now = new(2025, 6, 10, 12, 0, 0, DateTimeKind.Local);
    static readonly DateTime s_base = new(2025, 3, 1, 0, 0, 0, DateTimeKind.Unspecified);

    static IndexEntry Item(
        string name,
        string folder = "",
        string? extension = null,
        bool directory = false,
        bool hidden = false,
        bool system = false,
        bool reparse = false,
        bool inHiddenFolder = false,
        long size = 100,
        DateTime? modified = null,
        FileKind? kind = null)
    {
        string? ext = extension;
        if (ext is null && !directory)
        {
            string derived = Path.GetExtension(name);
            if (derived.Length > 0) ext = derived.ToLowerInvariant();
        }
        DateTime m = modified ?? s_base;
        return new IndexEntry(
            name,
            folder,
            directory ? null : ext,
            directory,
            hidden,
            system,
            reparse,
            inHiddenFolder,
            directory ? 0 : size,
            m.Ticks,
            m.AddDays(-3).Ticks,
            kind ?? (directory ? FileKind.Folder : FileKind.Text));
    }

    /// <summary>Brute-force reference: same matching/scoring, then keep the globally best maxResults matches.</summary>
    static SearchOutcome Reference(FilenameIndex index, SearchQuery query, bool includeHidden, int maxResults)
    {
        if (query.IsEmpty)
            return new SearchOutcome(index.Root, query.Raw, [], index.DirectoriesScanned, false, TimeSpan.Zero, null, FromIndex: true);

        var all = new List<SearchHit>();
        foreach (IndexEntry item in index.Entries)
        {
            if (!includeHidden && item.IsEffectivelyHidden) continue;
            int score = query.ScoreName(item.Name);
            if (score < 0) continue;
            if (!query.MatchesValues(item.Kind, item.Extension, item.IsDirectory, item.Size, item.Modified)) continue;
            all.Add(new SearchHit(item.ToFileEntry(index.Root), item.RelativeFolder, score));
            if (maxResults <= 0) break; // legacy zero-limit quirk: first match only
        }
        FileSearchService.SortHits(all);
        bool truncated = index.Truncated || (maxResults <= 0 ? all.Count > 0 : all.Count >= maxResults);
        int keep = maxResults <= 0 ? Math.Min(1, all.Count) : Math.Min(all.Count, maxResults);
        var hits = keep == all.Count ? all : all.GetRange(0, keep);
        return new SearchOutcome(
            index.Root,
            query.Raw,
            hits,
            index.DirectoriesScanned,
            truncated,
            TimeSpan.Zero,
            null,
            FromIndex: true,
            FilterSummary: query.HasFilters ? query.FilterSummary : null,
            FilterLabels: query.HasFilters ? query.FilterLabels : null,
            Warnings: query.Warnings.Count > 0 ? query.Warnings : null);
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

    static void AssertEquivalent(FilenameIndex index, SearchQuery query, bool includeHidden = false, int maxResults = 1000)
    {
        SearchOutcome expected = Reference(index, query, includeHidden, maxResults);
        SearchOutcome actual = FileSearchService.SearchIndex(index, query, includeHidden, maxResults);
        AssertOutcomesEqual(expected, actual);
    }

    static IndexEntry[] BuildRandomEntries(int count, int seed)
    {
        var rng = new Random(seed);
        string[] folders = ["", "docs", "photos", "docs\\2025", "财务\\报告", "a\\b\\c"];
        string[] words =
        [
            "annual", "report", "budget", "photo", "design", "notes", "报告", "预算", "客户",
            "2026", "v1.2", "a", "x", "file", "DATA", "Straße", "İstanbul", "ﬁle", "Σίσυφος", "🚀",
        ];
        string[] separators = [" ", "-", "_", ".", "，", ""];
        string[] extensions = [".txt", ".PDF", ".png", ".jpg", ".cs", ".md", ".zip", ".xlsx", ".bin", ""];
        FileKind[] fileKinds = [FileKind.Text, FileKind.Pdf, FileKind.Image, FileKind.Code, FileKind.Markdown, FileKind.Archive, FileKind.Spreadsheet, FileKind.Other, FileKind.Video, FileKind.Vector];
        string[] folderChoices = folders;
        var entries = new IndexEntry[count];
        for (int i = 0; i < count; i++)
        {
            bool isDir = rng.Next(12) == 0;
            int parts = 1 + rng.Next(4);
            var sb = new StringBuilder();
            for (int p = 0; p < parts; p++)
            {
                if (p > 0) sb.Append(separators[rng.Next(separators.Length)]);
                sb.Append(words[rng.Next(words.Length)]);
            }
            string extension = isDir ? "" : extensions[rng.Next(extensions.Length)];
            string name = sb + extension;
            if (rng.Next(5) == 0) name = name.ToUpperInvariant();

            string? storedExtension = null;
            if (!isDir && extension.Length > 0)
                storedExtension = rng.Next(2) == 0 ? extension.ToLowerInvariant() : extension;

            string folder = folderChoices[rng.Next(folderChoices.Length)];
            long size = isDir ? 0 : rng.NextInt64(0, 3_000_000);
            DateTime modified = s_base.AddDays(rng.Next(-400, 400)).AddMinutes(rng.Next(1440));
            FileKind kind = isDir ? FileKind.Folder : fileKinds[rng.Next(fileKinds.Length)];
            entries[i] = new IndexEntry(
                name,
                folder,
                storedExtension,
                isDir,
                IsHidden: rng.Next(15) == 0,
                IsSystem: rng.Next(50) == 0,
                IsReparsePoint: rng.Next(40) == 0,
                InHiddenFolder: rng.Next(25) == 0,
                size,
                modified.Ticks,
                modified.AddDays(-rng.Next(30)).Ticks,
                kind);
        }
        return entries;
    }

    static readonly string[] s_randomFilterParts =
    [
        "ext:txt,png", "ext:PDF", "ext:.CS", "ext:md,zip,png", "type:image", "type:code,video",
        "type:text", "type:pdf", "type:folder", "type:archive", "size:>1kb", "size:<=500kb",
        "size:1kb..1mb", "size:>0", "modified:>=2025-01-01", "modified:<2025-06-01",
        "modified:2025-01-01..2025-12-31", "modified:<30d", "modified:>2024-06-01",
    ];

    static readonly string[] s_randomWords =
    [
        "annual", "report", "budget", "photo", "design", "notes", "报告", "预算", "客户",
        "2026", "a", "x", "file", "DATA", "pdf", ".txt", "-", "Straße", "🚀",
    ];

    static string BuildRandomQuery(Random rng, IndexEntry[] entries)
    {
        var parts = new List<string>();
        int termMode = rng.Next(7);
        if (termMode == 0)
        {
            // Filter-only.
        }
        else if (termMode == 1)
        {
            string name = entries[rng.Next(entries.Length)].Name;
            if (name.Length > 0)
            {
                string clean = name.Replace("\"", "").Replace("“", "").Replace("”", "");
                if (clean.Length > 0)
                {
                    int start = rng.Next(clean.Length);
                    int length = 1 + rng.Next(Math.Min(8, clean.Length - start));
                    parts.Add("\"" + clean.AsSpan(start, length).ToString() + "\"");
                }
            }
        }
        else if (termMode == 2)
        {
            string word = s_randomWords[rng.Next(s_randomWords.Length)];
            parts.Add(word);
        }
        else if (termMode == 3)
        {
            parts.Add(s_randomWords[rng.Next(s_randomWords.Length)]);
            parts.Add(s_randomWords[rng.Next(s_randomWords.Length)]);
        }
        else if (termMode == 4)
        {
            parts.Add(s_randomWords[rng.Next(s_randomWords.Length)][0].ToString());
        }
        else if (termMode == 5)
        {
            string name = entries[rng.Next(entries.Length)].Name;
            if (name.Length > 0 && !name.Contains('"'))
            {
                string term = rng.Next(4) == 0 ? name : name[..Math.Min(name.Length, 5)];
                parts.Add(term.Contains(' ') ? "\"" + term + "\"" : term);
            }
        }
        else
        {
            parts.Add("fi");
        }

        int filterCount = rng.Next(4);
        for (int i = 0; i < filterCount; i++)
            parts.Add(s_randomFilterParts[rng.Next(s_randomFilterParts.Length)]);
        if (parts.Count == 0) parts.Add("report");
        return string.Join(' ', parts);
    }

    // ---- Equivalence and correctness ----------------------------------------------------------------

    [Fact]
    public void Engine_MatchesBruteForce_ForRandomEntriesAndQueries()
    {
        int[] maxChoices = [1, 2, 3, 5, 11, 50, 1000, int.MaxValue];
        for (int seed = 1; seed <= 4; seed++)
        {
            IndexEntry[] entries = BuildRandomEntries(420, seed);
            var index = FilenameIndex.FromEntries($@"C:\synthetic-{seed}", entries, new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc), truncated: seed % 2 == 0, directoriesScanned: seed * 7);
            var rng = new Random(seed * 1009 + 17);
            int checkedQueries = 0;
            for (int attempt = 0; attempt < 180; attempt++)
            {
                string raw = BuildRandomQuery(rng, entries);
                if (!SearchQuery.TryParse(raw, s_now, out SearchQuery query, out _)) continue;
                bool includeHidden = rng.Next(3) == 0;
                int maxResults = maxChoices[rng.Next(maxChoices.Length)];
                AssertEquivalent(index, query, includeHidden, maxResults);
                checkedQueries++;
            }
            Assert.True(checkedQueries >= 150, $"Only {checkedQueries} valid random queries were checked.");
        }
    }

    [Fact]
    public void Engine_UnicodeOrdinalCaseFoldingMatchesReference()
    {
        string[] names =
        [
            "İstanbul.txt", "istanbul.txt", "Istanbul.TXT", "ıstanbul.txt", "Straße.txt", "STRASSE.txt",
            "ẞeta.txt", "ßeta.txt", "Σίσυφος.txt", "σισυφοσ.txt", "ς.txt", "σ.txt", "Σ.txt",
            "ﬁle.txt", "file.txt", "ＦＩＬＥ.txt", "🚀Rocket.txt", "rocket.txt", "Μάιος.txt", "ﬃx.txt",
        ];
        IndexEntry[] entries = [.. names.Select((n, i) => Item(n, i % 2 == 0 ? "" : "目录", size: 100 + i))];
        var index = FilenameIndex.FromEntries(@"C:\unicode", entries);
        string[] queries =
        [
            "istanbul", "İSTANBUL", "Istanbul", "ıstanbul", "straße", "STRASSE", "ß", "ẞ", "ßeta",
            "σίσυφος", "ΣΊΣΥΦΟΣ", "ς", "σ", "Σ", "ﬁle", "file", "ＦＩＬＥ", "🚀", "rocket", "μάιος",
            "ﬃ", "ﬃx", "ρκετ",
        ];
        foreach (string raw in queries)
        {
            SearchQuery query = SearchQuery.Parse(raw);
            AssertEquivalent(index, query);
            AssertEquivalent(index, query, includeHidden: true, maxResults: 3);
        }
    }

    [Fact]
    public void Engine_BoundaryQueries_MatchReferenceAndExpectedHits()
    {
        string longName = new string('a', 600) + ".txt";
        IndexEntry[] entries =
        [
            Item("a.txt"), Item("A.TXT"), Item("a"),
            Item("long-" + longName), Item("report REPORT report.txt"),
            Item("report.txt"), Item("report-extra.txt"), Item("my-report.txt"),
            Item("annual report 2026.pdf", kind: FileKind.Pdf),
            Item("a*b.txt"), Item("[2026] v1.2 + notes.md", kind: FileKind.Markdown),
            Item("exact", kind: FileKind.Other),
        ];
        var index = FilenameIndex.FromEntries(@"C:\boundary", entries);
        string[] queries =
        [
            "a", "A", "*", "[2026]", "v1.2", "+", "report REPORT report", "\"annual report\"",
            "annual report 2026", "exact", "zzz-no-such-name", longName, "long-" + longName,
            "aaaaaaaaaaaaaaaaaaaa", new string('b', 900), "a*b.txt", "report.txt",
        ];
        foreach (string raw in queries)
        {
            SearchQuery query = SearchQuery.Parse(raw);
            AssertEquivalent(index, query);
            AssertEquivalent(index, query, includeHidden: true, maxResults: 2);
        }

        SearchOutcome single = FileSearchService.SearchIndex(index, SearchQuery.Parse("a"));
        Assert.Contains(single.Hits, h => h.Entry.Name == "a" && h.Score == 0);
        Assert.Contains(single.Hits, h => h.Entry.Name == "A.TXT" && h.Score == 1);
        Assert.Contains(single.Hits, h => h.Entry.Name == "a.txt" && h.Score == 1);
        Assert.All(single.Hits, h => Assert.True(h.Score >= 0));

        SearchQuery repeated = SearchQuery.Parse("report REPORT report");
        Assert.Single(repeated.Terms);
        AssertEquivalent(index, repeated);
        Assert.NotEmpty(FileSearchService.SearchIndex(index, repeated).Hits);

        SearchQuery longExact = SearchQuery.Parse(longName);
        AssertEquivalent(index, longExact);
        Assert.Contains(FileSearchService.SearchIndex(index, longExact).Hits, h => h.Entry.Name == "long-" + longName && h.Score == 2);
        Assert.Contains(FileSearchService.SearchIndex(index, SearchQuery.Parse("long-" + longName)).Hits, h => h.Entry.Name == "long-" + longName && h.Score == 0);
        Assert.Empty(FileSearchService.SearchIndex(index, SearchQuery.Parse(new string('b', 900))).Hits);
    }

    [Fact]
    public void Engine_EmptyQueryAndBlankInputOutcomes()
    {
        IndexEntry[] entries = [Item("report.txt"), Item("sub/notes.md", "sub")];
        var index = FilenameIndex.FromEntries(@"C:\empty", entries, truncated: true, directoriesScanned: 4);

        SearchOutcome empty = FileSearchService.SearchIndex(index, SearchQuery.Empty);
        Assert.True(empty.FromIndex);
        Assert.Empty(empty.Hits);
        Assert.False(empty.Truncated);
        Assert.Equal(4, empty.DirectoriesScanned);
        Assert.Equal(index.Root, empty.Root);
        Assert.Equal("", empty.Query);
        Assert.Null(empty.Error);
        Assert.Null(empty.FilterSummary);
        Assert.Null(empty.FilterLabels);
        Assert.Null(empty.Warnings);
        AssertOutcomesEqual(Reference(index, SearchQuery.Empty, false, 1000), empty);

        foreach (string blank in new[] { "", "   ", "\t" })
        {
            SearchOutcome outcome = FileSearchService.SearchIndex(index, blank);
            Assert.True(outcome.FromIndex);
            Assert.Empty(outcome.Hits);
            Assert.Equal(4, outcome.DirectoriesScanned);
            Assert.Equal(blank, outcome.Query);
            Assert.Null(outcome.Error);
        }

        SearchOutcome noMatch = FileSearchService.SearchIndex(index, SearchQuery.Parse("does-not-exist"));
        Assert.Empty(noMatch.Hits);
        Assert.True(noMatch.Truncated); // preserves the index snapshot's truncated flag
        Assert.Null(noMatch.Error);
    }

    [Fact]
    public void Engine_MaxResultsTruncationAndLegacyZeroLimit()
    {
        IndexEntry[] entries = [.. Enumerable.Range(0, 6).Select(i => Item($"match-{i}.txt", i % 2 == 0 ? "" : "sub"))];
        var index = FilenameIndex.FromEntries(@"C:\max", entries);
        SearchQuery query = SearchQuery.Parse("match");
        foreach (int max in new[] { 0, 1, 2, 3, 5, 6, 7, 1000 })
        {
            SearchOutcome expected = Reference(index, query, false, max);
            SearchOutcome actual = FileSearchService.SearchIndex(index, query, maxResults: max);
            AssertOutcomesEqual(expected, actual);
        }

        SearchOutcome capped = FileSearchService.SearchIndex(index, query, maxResults: 3);
        Assert.Equal(3, capped.Hits.Count);
        Assert.True(capped.Truncated);

        SearchOutcome full = FileSearchService.SearchIndex(index, query, maxResults: 10);
        Assert.Equal(6, full.Hits.Count);
        Assert.False(full.Truncated);

        // Existing behavior counts the first added hit even when maxResults is zero.
        SearchOutcome zero = FileSearchService.SearchIndex(index, query, maxResults: 0);
        Assert.Single(zero.Hits);
        Assert.True(zero.Truncated);
        AssertOutcomesEqual(Reference(index, query, false, 0), zero);
    }

    [Fact]
    public void Engine_Filters_TypeAndExtensionMatchReference()
    {
        DateTime t1 = new(2025, 1, 10);
        DateTime t2 = new(2025, 5, 20);
        IndexEntry[] entries =
        [
            Item("photo.png", "", ".png", kind: FileKind.Image, size: 2048, modified: t1),
            Item("PHOTO-BIG.JPG", "sub", ".jpg", kind: FileKind.Image, size: 20000, modified: t2),
            Item("photo-upper.PNG", "sub", ".png", kind: FileKind.Image, size: 512, modified: t2),
            Item("icon.svg", "icons", ".SVG", kind: FileKind.Vector, size: 300, modified: t1),
            Item("code.cs", "src", ".cs", kind: FileKind.Code, size: 5000, modified: t2),
            Item("notes.txt", "", ".txt", kind: FileKind.Text, size: 100, modified: t1),
            Item("report.pdf", "", ".pdf", kind: FileKind.Pdf, size: 3000, modified: t2),
            Item("bundle.zip", "archive", ".zip", kind: FileKind.Archive, size: 12000, modified: t1),
            Item("sheet.xlsx", "docs", ".xlsx", kind: FileKind.Spreadsheet, size: 700, modified: t2),
            Item("folder.png", "", null, directory: true, modified: t2),
            Item("typed", "", null, kind: FileKind.Image, size: 4000, modified: t1),
        ];
        var index = FilenameIndex.FromEntries(@"C:\filters", entries);
        string[] queries =
        [
            "type:image", "type:image,code", "type:folder", "type:pdf", "type:text",
            "ext:png", "ext:PNG", "ext:png,jpg", "ext:.CS", "ext:svg", "ext:zip,txt",
            "photo type:image", "photo type:image ext:png", "type:image ext:png", "ext:png photo",
        ];
        foreach (string raw in queries)
        {
            SearchQuery query = SearchQuery.Parse(raw, s_now);
            AssertEquivalent(index, query);
            AssertEquivalent(index, query, includeHidden: true, maxResults: 2);
        }

        SearchOutcome images = FileSearchService.SearchIndex(index, "type:image");
        Assert.Equal(["PHOTO-BIG.JPG", "icon.svg", "photo-upper.PNG", "photo.png", "typed"], images.Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Contains(images.Hits, h => h.Entry.Name == "icon.svg"); // vector is part of type:image
        Assert.DoesNotContain(images.Hits, h => h.Entry.IsDirectory);

        SearchOutcome png = FileSearchService.SearchIndex(index, "ext:png,jpg");
        Assert.Equal(["PHOTO-BIG.JPG", "photo-upper.PNG", "photo.png"], png.Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.DoesNotContain(png.Hits, h => h.Entry.IsDirectory);
    }

    [Fact]
    public void Engine_Filters_SizeAndModifiedMatchReference()
    {
        DateTime old = new(2020, 5, 1, 12, 0, 0);
        DateTime mid = new(2025, 2, 10, 8, 30, 0);
        DateTime recent = new(2025, 6, 10, 9, 0, 0);
        IndexEntry[] entries =
        [
            Item("small.txt", size: 100, modified: recent),
            Item("medium.txt", "docs", size: 1500, modified: mid),
            Item("large.pdf", "docs", size: 25000, modified: recent, kind: FileKind.Pdf),
            Item("huge.zip", "archive", size: 2_000_000, modified: old, kind: FileKind.Archive),
            Item("dir-small", "docs", directory: true, modified: recent),
            Item("dir-big", "docs", directory: true, modified: old),
        ];
        var index = FilenameIndex.FromEntries(@"C:\filters2", entries);
        string[] queries =
        [
            "size:>1kb", "size:>=1kb", "size:<1kb", "size:<=1kb", "size:1kb..25kb", "size:100b", "size:>0",
            "modified:>=2025-01-01", "modified:<2025-01-01", "modified:2025-01-01..2025-12-31",
            "modified:today", "modified:<30d", "modified:>30d",
            "txt size:<=1kb", "type:pdf size:>10kb modified:>=2025-01-01",
        ];
        foreach (string raw in queries)
        {
            SearchQuery query = SearchQuery.Parse(raw, s_now);
            AssertEquivalent(index, query);
        }

        Assert.DoesNotContain(FileSearchService.SearchIndex(index, "size:>0").Hits, h => h.Entry.IsDirectory);
        Assert.DoesNotContain(FileSearchService.SearchIndex(index, "size:<=1kb").Hits, h => h.Entry.IsDirectory);
        Assert.Equal(["small.txt"], FileSearchService.SearchIndex(index, "size:<=1kb").Hits.Select(h => h.Entry.Name));
        Assert.Equal(["large.pdf", "medium.txt"], FileSearchService.SearchIndex(index, "size:1kb..25kb").Hits.Select(h => h.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Contains(FileSearchService.SearchIndex(index, SearchQuery.Parse("modified:<30d", s_now)).Hits, h => h.Entry.Name == "small.txt");
        Assert.DoesNotContain(FileSearchService.SearchIndex(index, SearchQuery.Parse("modified:<30d", s_now)).Hits, h => h.Entry.Name == "huge.zip");
        Assert.Contains(FileSearchService.SearchIndex(index, SearchQuery.Parse("modified:today", s_now)).Hits, h => h.Entry.IsDirectory && h.Entry.Name == "dir-small");
    }

    [Fact]
    public void Engine_FilterOnlyQueriesAndCombinedFiltersPreserveLabelsWarnings()
    {
        IndexEntry[] entries =
        [
            Item("photo.png", "", ".png", kind: FileKind.Image, size: 2048),
            Item("photo-copy.png", "sub", ".png", kind: FileKind.Image, size: 100),
            Item("report.pdf", "", ".pdf", kind: FileKind.Pdf, size: 3000),
            Item("notes.txt", "", ".txt", kind: FileKind.Text, size: 50),
        ];
        var index = FilenameIndex.FromEntries(@"C:\labels", entries, directoriesScanned: 3);
        SearchQuery combined = SearchQuery.Parse("photo type:image ext:png size:>1kb", s_now);
        foreach (string raw in new[] { "photo type:image ext:png size:>1kb", "type:image", "type:pdf", "size:<1kb", "notes type:text" })
        {
            SearchQuery query = SearchQuery.Parse(raw, s_now);
            AssertEquivalent(index, query);
            SearchOutcome outcome = FileSearchService.SearchIndex(index, query);
            Assert.True(outcome.FromIndex);
            Assert.Equal(combined.HasFilters, query.HasFilters);
            Assert.Equal(query.FilterSummary, outcome.FilterSummary);
            Assert.Equal(query.FilterLabels, outcome.FilterLabels);
        }

        SearchOutcome filtered = FileSearchService.SearchIndex(index, combined);
        Assert.Single(filtered.Hits);
        Assert.Equal("photo.png", filtered.Hits[0].Entry.Name);
        Assert.Equal("类型：image · 扩展名：png · 大小：>1kb", filtered.FilterSummary);
        Assert.Equal(3, filtered.FilterLabels!.Count);

        SearchQuery malformed = SearchQuery.Parse("photo type:unicorn size:abc", s_now);
        Assert.NotEmpty(malformed.Warnings);
        AssertEquivalent(index, malformed);
        SearchOutcome malformedOutcome = FileSearchService.SearchIndex(index, malformed);
        Assert.Equal(malformed.Warnings, malformedOutcome.Warnings);
        Assert.False(malformedOutcome.HasFilters);
        Assert.Null(malformedOutcome.FilterSummary);
        Assert.Empty(malformedOutcome.Hits);
    }

    [Fact]
    public void Engine_HiddenEntriesAreExcludedUnlessRequested()
    {
        IndexEntry[] entries =
        [
            Item("visible.txt"),
            Item("hidden.txt", hidden: true),
            Item("system.txt", system: true),
            Item("inside.txt", "hiddenDir", inHiddenFolder: true),
            Item("reparse-dir", "", directory: true, reparse: true),
            Item("photo.png", "hiddenDir\\sub", ".png", kind: FileKind.Image, inHiddenFolder: true),
            Item("photo-visible.png", "", ".png", kind: FileKind.Image),
        ];
        var index = FilenameIndex.FromEntries(@"C:\hidden", entries);
        foreach (string raw in new[] { "txt", "photo", "photo type:image", "type:folder", "type:image size:>0", "ext:png" })
        {
            SearchQuery query = SearchQuery.Parse(raw, s_now);
            AssertEquivalent(index, query, includeHidden: false);
            AssertEquivalent(index, query, includeHidden: true);
        }

        SearchOutcome defaultText = FileSearchService.SearchIndex(index, "txt");
        Assert.Equal(["visible.txt"], defaultText.Hits.Select(h => h.Entry.Name));
        SearchOutcome hiddenText = FileSearchService.SearchIndex(index, "txt", includeHidden: true);
        Assert.Equal(4, hiddenText.Hits.Count);
        Assert.Contains(hiddenText.Hits, h => h.Entry.Name == "hidden.txt");
        Assert.Contains(hiddenText.Hits, h => h.Entry.Name == "system.txt");
        Assert.Contains(hiddenText.Hits, h => h.Entry.Name == "inside.txt");
        Assert.Equal(["photo-visible.png"], FileSearchService.SearchIndex(index, "photo").Hits.Select(h => h.Entry.Name));
        Assert.Equal(2, FileSearchService.SearchIndex(index, "photo", includeHidden: true).Hits.Count);
    }

    [Fact]
    public void Engine_Ordering_ScoreDepthAndNaturalName()
    {
        IndexEntry[] entries =
        [
            Item("my-report.txt"),
            Item("report10.txt"),
            Item("report2.txt"),
            Item("report.txt"),
            Item("report-extra.txt"),
            Item("report", "sub"),
            Item("report", "", kind: FileKind.Other),
            Item("report", "a\\b", kind: FileKind.Other),
        ];
        var index = FilenameIndex.FromEntries(@"C:\order", entries);
        SearchQuery query = SearchQuery.Parse("report");
        AssertEquivalent(index, query);

        SearchOutcome outcome = FileSearchService.SearchIndex(index, query);
        Assert.Equal(
            [
                ("report", ""), ("report", "sub"), ("report", "a\\b"),
                ("report-extra.txt", ""), ("report.txt", ""), ("report2.txt", ""), ("report10.txt", ""),
                ("my-report.txt", ""),
            ],
            outcome.Hits.Select(h => (h.Entry.Name, h.RelativeFolder)).ToArray());
        Assert.Equal([0, 0, 0, 1, 1, 1, 1, 2], outcome.Hits.Select(h => h.Score).ToArray());

        // Equal scores in the same folder use natural name order and deterministic folder tie-breaking.
        SearchOutcome again = FileSearchService.SearchIndex(index, query);
        Assert.Equal(outcome.Hits.Select(h => h.Entry.Path), again.Hits.Select(h => h.Entry.Path));
    }

    [Fact]
    public void Engine_DeterministicTieBreakingWhenNamesAndFoldersCollide()
    {
        IndexEntry[] entries =
        [
            Item("same.txt", "b"), Item("same.txt", "a"), Item("a", "", kind: FileKind.Other),
            Item("A", "", kind: FileKind.Other), Item("same2.txt", "b"), Item("same10.txt", "a"),
        ];
        var index = FilenameIndex.FromEntries(@"C:\ties", entries);
        SearchQuery query = SearchQuery.Parse("same");
        AssertEquivalent(index, query);
        var first = FileSearchService.SearchIndex(index, query, maxResults: 20);
        for (int i = 0; i < 10; i++)
        {
            var next = FileSearchService.SearchIndex(index, query, maxResults: 20);
            Assert.Equal(first.Hits, next.Hits);
            Assert.Equal(first.Truncated, next.Truncated);
        }
    }

    [Fact]
    public void Engine_ConcurrentQueriesAreThreadSafeAndDeterministic()
    {
        IndexEntry[] entries = BuildRandomEntries(500, 99);
        var index = FilenameIndex.FromEntries(@"C:\concurrent", entries, truncated: false, directoriesScanned: 12);
        string[] rawQueries = ["report", "photo type:image", "ext:png,jpg", "size:>1kb", "预算 报告", "type:folder", "annual report", "a"];
        var queries = rawQueries.Select(q => SearchQuery.Parse(q, s_now)).ToArray();
        var expected = new SearchOutcome[queries.Length * 2];
        for (int i = 0; i < queries.Length; i++)
        {
            expected[i * 2] = Reference(index, queries[i], false, 50);
            expected[i * 2 + 1] = Reference(index, queries[i], true, 50);
        }

        var results = new SearchOutcome[queries.Length * 2 * 24];
        Parallel.For(0, results.Length, i =>
        {
            int queryIndex = (i / 2) % queries.Length;
            bool includeHidden = (i & 1) == 0;
            results[i] = FileSearchService.SearchIndex(index, queries[queryIndex], includeHidden, 50);
        });
        for (int i = 0; i < results.Length; i++)
        {
            int queryIndex = (i / 2) % queries.Length;
            bool includeHidden = (i & 1) == 0;
            AssertOutcomesEqual(expected[queryIndex * 2 + (includeHidden ? 1 : 0)], results[i]);
        }

        // String overload (parsing on each call) is also safe to run concurrently.
        var parallelStrings = new ConcurrentBag<string>();
        Parallel.For(0, 32, i =>
        {
            SearchOutcome outcome = FileSearchService.SearchIndex(index, "report", false, 25);
            parallelStrings.Add(string.Join('|', outcome.Hits.Select(h => h.Entry.Path)));
        });
        Assert.Single(parallelStrings.Distinct());
    }

    [Fact]
    public void Engine_CancellationThrows()
    {
        IndexEntry[] entries = BuildRandomEntries(200, 5);
        var index = FilenameIndex.FromEntries(@"C:\cancel", entries);
        SearchQuery query = SearchQuery.Parse("report");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => FileSearchService.SearchIndex(index, query, ct: cts.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => FileSearchService.SearchIndex(index, SearchQuery.Empty, ct: cts.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => FileSearchService.SearchIndex(index, "report", ct: cts.Token));

        // A non-cancelled token still works.
        using var live = new CancellationTokenSource();
        Assert.NotEmpty(FileSearchService.SearchIndex(index, query, ct: live.Token).Hits);
    }

    // ---- Snapshot API, memory, save/load and hit materialization ---------------------------------------

    [Fact]
    public void Index_FromEntriesCopiesInputAndBuildsBoundedSearchCache()
    {
        IndexEntry[] entries =
        [
            Item("alpha.txt"), Item("beta.png", "sub", ".png", kind: FileKind.Image),
            Item("报告.docx", "财务", ".docx", kind: FileKind.Document), Item("", ""),
        ];
        long chars = entries.Sum(e => (long)e.Name.Length);
        var index = FilenameIndex.FromEntries(@"C:\snapshot", entries, builtAtUtc: new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc), directoriesScanned: 2);
        Assert.Equal(chars * sizeof(char) + (entries.Length + 1) * sizeof(int), index.SearchCacheBytes);
        Assert.True(index.SearchCacheBytes < chars * sizeof(char) * 2 + (entries.Length + 1) * sizeof(int) + 1);

        entries[0] = Item("changed.txt");
        entries[1] = Item("changed2.png");
        Assert.Equal("alpha.txt", index.Entries[0].Name);
        Assert.Empty(FileSearchService.SearchIndex(index, "changed").Hits);
        Assert.Single(FileSearchService.SearchIndex(index, "alpha").Hits);

        var empty = FilenameIndex.FromEntries(@"C:\empty-index", []);
        Assert.Equal(0, empty.EntryCount);
        Assert.Equal(sizeof(int), empty.SearchCacheBytes);
        Assert.Empty(FileSearchService.SearchIndex(empty, "anything").Hits);
        Assert.Empty(FileSearchService.SearchIndex(empty, "type:text").Hits);
    }

    [Fact]
    public void Index_FromEntriesValidatesArguments()
    {
        Assert.Throws<ArgumentNullException>(() => FilenameIndex.FromEntries(null!, []));
        Assert.Throws<ArgumentNullException>(() => FilenameIndex.FromEntries("root", null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => FilenameIndex.FromEntries("root", [], directoriesScanned: -1));
        var nullName = new IndexEntry(null!, "", null, false, false, false, false, false, 0, 0, 0, FileKind.Other);
        Assert.Throws<ArgumentException>(() => FilenameIndex.FromEntries("root", [nullName]));
    }

    [Fact]
    public void Index_RoundTripPreservesFormatAndRebuildsEquivalentSearchCache()
    {
        using var ws = new TempWorkspace("engine-roundtrip");
        string root = ws.Dir("data");
        ws.Write("data/Photo.PNG", new string('p', 2048));
        ws.Write("data/sub/报告 2026.txt", new string('r', 300));
        ws.Write("data/sub/code.cs", new string('c', 500));
        ws.Write("data/notes.txt", new string('n', 50));
        ws.Dir("data/empty-folder");
        string indexDir = ws.Dir("index");

        var built = FilenameIndex.Build(root);
        Assert.Equal(3, FilenameIndex.FormatVersion); // memory-mapped columnar v3 on-disk payload
        int expectedCache = built.EntryCount; // sanity for branch below
        Assert.True(expectedCache > 0);
        long nameChars = built.Entries.Sum(e => (long)e.Name.Length);
        Assert.Equal(nameChars * sizeof(char) + (built.EntryCount + 1) * sizeof(int), built.SearchCacheBytes);

        built.Save(indexDir);
        byte[] bytes = File.ReadAllBytes(FilenameIndex.FilePathForRoot(root, indexDir));
        Assert.Equal(FilenameIndex.FormatVersion, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8, 4)));

        var loaded = FilenameIndex.TryLoad(root, indexDir, out string error);
        Assert.NotNull(loaded);
        Assert.Equal("", error);
        Assert.Equal(built.SearchCacheBytes, loaded!.SearchCacheBytes);

        string[] queries = ["photo", "报告", "code size:>0", "type:image", "ext:cs,txt", "modified:today", "no-such-file"];
        foreach (string raw in queries)
        {
            SearchQuery query = SearchQuery.Parse(raw, s_now);
            SearchOutcome before = FileSearchService.SearchIndex(built, query);
            SearchOutcome after = FileSearchService.SearchIndex(loaded, query);
            AssertOutcomesEqual(before, after);
            AssertOutcomesEqual(Reference(loaded, query, false, 1000), after);
        }

        // A newer format version is still ignored cleanly, while the rebuilt/live index remains usable.
        // Replace atomically: Windows refuses in-place writes while a snapshot directly maps the index file.
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8, 4), FilenameIndex.FormatVersion + 1);
        IndexFileTestHelper.ReplaceFile(FilenameIndex.FilePathForRoot(root, indexDir), bytes);
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string versionError));
        Assert.Contains("版本", versionError);
        Assert.NotEmpty(FileSearchService.SearchIndex(built, "photo").Hits);
    }

    [Fact]
    public void Index_SearchCacheGrowsLinearlyWithNames()
    {
        var small = FilenameIndex.FromEntries("small", Enumerable.Range(0, 20).Select(i => Item($"file-{i}.txt")).ToArray());
        var large = FilenameIndex.FromEntries("large", Enumerable.Range(0, 2000).Select(i => Item($"file-{i}.txt")).ToArray());
        Assert.True(small.SearchCacheBytes > 0);
        Assert.True(large.SearchCacheBytes > small.SearchCacheBytes * 50);
        Assert.True(large.SearchCacheBytes < 2000 * (20 * sizeof(char) + sizeof(int)) + 64);
        Assert.NotEmpty(FileSearchService.SearchIndex(large, "file-1999").Hits);
        Assert.Equal(1000, FileSearchService.SearchIndex(large, "file-", maxResults: 1000).Hits.Count);
    }

    [Fact]
    public void Engine_ToFileEntryMatchesReferenceForPathsFoldersAndExtensionCasing()
    {
        IndexEntry[] entries =
        [
            Item("PHOTO.PNG", "", ".png", kind: FileKind.Image),
            Item("archive.tar.GZ", "sub", ".gz", kind: FileKind.Archive),
            Item("noext", "sub"),
            Item("lower.txt", "sub", ".txt"),
            Item("report.txt", "a\\b"),
            Item("folder", "a\\b", directory: true, reparse: true),
            Item("upper.TXT", "", ".TXT"),
        ];
        var index = FilenameIndex.FromEntries(@"C:\root", entries);
        foreach (string raw in new[] { "e", "photo", "report", "folder", "txt", "a" })
        {
            SearchQuery query = SearchQuery.Parse(raw);
            SearchOutcome expected = Reference(index, query, true, 100);
            SearchOutcome actual = FileSearchService.SearchIndex(index, query, true, 100);
            AssertOutcomesEqual(expected, actual);
            foreach (SearchHit hit in actual.Hits)
            {
                Assert.Equal(hit.Entry.IsDirectory ? null : Path.GetExtension(hit.Entry.Name), hit.Entry.Extension);
                string folder = hit.RelativeFolder.Length == 0 ? index.Root : Path.Combine(index.Root, hit.RelativeFolder);
                Assert.Equal(Path.Combine(folder, hit.Entry.Name), hit.Entry.Path);
            }
        }

        SearchOutcome photos = FileSearchService.SearchIndex(index, "photo");
        Assert.Equal(".PNG", photos.Hits.Single().Entry.Extension);
        SearchOutcome archive = FileSearchService.SearchIndex(index, "archive");
        Assert.Equal(".GZ", archive.Hits.Single().Entry.Extension);
        Assert.Equal(Path.Combine(index.Root, "sub", "archive.tar.GZ"), archive.Hits.Single().Entry.Path);
        Assert.True(FileSearchService.SearchIndex(index, "folder").Hits.Single().Entry.IsReparsePoint);
        Assert.Null(FileSearchService.SearchIndex(index, "folder").Hits.Single().Entry.Extension);
    }

    [Fact]
    public void Engine_OutcomeMetadataElapsedAndQueryFieldsArePreserved()
    {
        IndexEntry[] entries =
        [
            Item("photo.png", "sub", ".png", kind: FileKind.Image, size: 2048),
            Item("notes.txt", "", ".txt", size: 100),
        ];
        var index = FilenameIndex.FromEntries(@"C:\meta", entries, directoriesScanned: 9, truncated: false);
        SearchQuery query = SearchQuery.Parse("photo type:image size:abc", s_now);
        TimeSpan elapsed = TimeSpan.FromMilliseconds(7.5);
        SearchOutcome outcome = FileSearchService.SearchIndex(index, query, includeHidden: false, maxResults: 10, elapsed: elapsed);
        Assert.True(outcome.FromIndex);
        Assert.Null(outcome.Error);
        Assert.Equal(index.Root, outcome.Root);
        Assert.Equal(query.Raw, outcome.Query);
        Assert.Equal(9, outcome.DirectoriesScanned);
        Assert.Equal(elapsed, outcome.Elapsed);
        Assert.Equal(query.FilterSummary, outcome.FilterSummary);
        Assert.Equal(query.FilterLabels, outcome.FilterLabels);
        Assert.Equal(query.Warnings, outcome.Warnings);
        Assert.Equal(query.HasFilters, outcome.HasFilters);
        Assert.Equal(query.Warnings.Count > 0, outcome.HasWarnings);
        AssertOutcomesEqual(Reference(index, query, false, 10), FileSearchService.SearchIndex(index, query, false, 10));
    }
}
