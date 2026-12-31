using System.Diagnostics;
using System.Text.Json;
using Awaf.Core;

namespace Awaf.Bench;

/// <summary>
/// Lightweight deterministic Core benchmark harness for comparing changes in directory enumeration, sorting/filtering
/// and recursive search. Uses a synthetic tree under artifacts/bench-data by default (never user data).
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--index-bench")
            return IndexBench.Run(args[1..]);
        string root = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.GetFullPath("artifacts/bench-data");
        string output = args.Length > 1 ? Path.GetFullPath(args[1]) : Path.GetFullPath("artifacts/bench-core.json");
        int files = args.Length > 2 && int.TryParse(args[2], out int f) ? f : 12000;
        // Run in-memory synthetic benchmarks before creating the 12k disk tree so background file scanning/IO cannot skew them.
        var synthetic = RunSyntheticBenchmarks();
        EnsureTree(root, files);

        // Warmup (JIT/caches).
        _ = DirectoryLister.List(root, new FileListOptions(false, SortColumn.Name, false, true, ""));
        _ = FileSearchService.Search(root, "report 42", false, 1000, 100000);

        var results = new List<Metric>();
        results.Add(Measure("list_12000_median_ms", 5, () => DirectoryLister.List(root, new FileListOptions(false, SortColumn.Name, false, true, "")).AllEntries.Count, true));

        var listing = DirectoryLister.List(root, new FileListOptions(false, SortColumn.Name, false, true, ""));
        results.Add(Measure("sort_12000_name_ms", 30, () => FileSorter.Apply(listing.AllEntries, new FileListOptions(false, SortColumn.Name, false, true, "")).Count, false));
        results.Add(Measure("sort_12000_size_ms", 30, () => FileSorter.Apply(listing.AllEntries, new FileListOptions(false, SortColumn.Size, true, true, "")).Count, false));
        results.Add(Measure("filter_12000_ms", 50, () => FileSorter.Apply(listing.AllEntries, new FileListOptions(false, SortColumn.Name, false, true, "report")).Count, false));
        results.Add(Measure("search_recursive_ms", 5, () => FileSearchService.Search(root, "report 42", false, 1000, 100000).Hits.Count, true));
        results.Add(Measure("search_literal_ms", 5, () => FileSearchService.Search(root, "design", false, 1000, 100000).Hits.Count, true));
        var textPath = Path.Combine(root, "docs", "readme-0001.txt");
        results.Add(Measure("preview_text_1000_ms", 50, () => PreviewService.Load(textPath).Kind == PreviewKind.Text ? 1 : 0, false));

        string flatRoot = root + "-flat";
        EnsureFlatTree(flatRoot, files);
        results.Add(Measure("list_flat_12000_median_ms", 5, () => DirectoryLister.List(flatRoot, new FileListOptions(false, SortColumn.Name, false, true, "")).AllEntries.Count, true));

        string indexDir = root + "-index";
        if (Directory.Exists(indexDir)) Directory.Delete(indexDir, recursive: true);
        var coldSw = Stopwatch.StartNew();
        long coldBefore = GC.GetAllocatedBytesForCurrentThread();
        var coldOutcome = FileIndexService.SearchUsingIndex(root, "report 42", false, 1000, null, indexDir);
        coldSw.Stop();
        long coldAlloc = GC.GetAllocatedBytesForCurrentThread() - coldBefore;
        results.Add(new("search_index_cold_ms", Math.Round(coldSw.Elapsed.TotalMilliseconds, 3), Math.Round(coldSw.Elapsed.TotalMilliseconds, 3), coldAlloc, coldOutcome.Hits.Count));
        results.Add(Measure("search_index_warm_ms", 20, () => FileIndexService.SearchUsingIndex(root, "report 42", false, 1000, null, indexDir).Hits.Count, true));
        results.Add(Measure("search_index_filter_warm_ms", 20, () => FileIndexService.SearchUsingIndex(root, "size:>1kb modified:<7d type:document report", false, 1000, null, indexDir).Hits.Count, true));

        results.AddRange(synthetic.Metrics);
        var payload = new
        {
            timestamp = DateTime.UtcNow.ToString("O"),
            root,
            files,
            process = new { workingSetMb = Math.Round(Process.GetCurrentProcess().WorkingSet64 / 1048576.0, 2) },
            syntheticIndexes = synthetic.Indexes,
            metrics = results,
        };
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var m in results)
            Console.WriteLine($"{m.Name}: median={m.MedianMs}ms min={m.MinMs}ms alloc={m.AllocatedBytesPerOp}B result={m.Result}");
        Console.WriteLine("Wrote " + output);
        return 0;
    }

    static (List<Metric> Metrics, List<object> Indexes) RunSyntheticBenchmarks()
    {
        var metrics = new List<Metric>();
        var indexes = new List<object>();
        string[] queries =
        [
            "report",
            "zzz-unmatched-token",
            "客户名单",
            "annual report-0123",
            "annual report",
            "photo type:image ext:png size:>1kb",
            "type:image size:>1kb",
        ];
        string[] labels =
        [
            "single_report", "single_unmatched", "single_cjk", "multi_selective",
            "multi_common", "filtered_photo", "filter_only_image",
        ];
        foreach (int size in new[] { 100_000, 200_000 })
        {
            IndexEntry[] entries = BuildSyntheticEntries(size);
            long heapBefore = GC.GetTotalMemory(true);
            var index = FilenameIndex.FromEntries(@"C:\synthetic", entries, DateTime.UtcNow);
            long heapAfter = GC.GetTotalMemory(true);
            indexes.Add(new
            {
                entries = size,
                normalizedSearchCacheBytes = index.SearchCacheBytes,
                heapDeltaBytesIncludingEntryCopy = heapAfter - heapBefore,
            });
            for (int round = 0; round < 40; round++)
            {
                for (int q = 0; q < queries.Length; q++)
                    _ = FileSearchService.SearchIndex(index, queries[q], false, 1000);
            }
            string sizeTag = (size / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture) + "k";
            for (int q = 0; q < queries.Length; q++)
            {
                string query = queries[q];
                metrics.Add(Measure($"search_index_{sizeTag}_{labels[q]}_ms", 25,
                    () => FileSearchService.SearchIndex(index, query, false, 1000).Hits.Count, true));
            }
        }
        return (metrics, indexes);
    }

    static Metric Measure(string name, int iterations, Func<int> action, bool reportAlloc)
    {
        var samples = new List<double>(iterations);
        long alloc = 0;
        int result = 0;
        for (int i = 0; i < iterations; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            result = action();
            sw.Stop();
            alloc += GC.GetAllocatedBytesForCurrentThread() - before;
            samples.Add(sw.Elapsed.TotalMilliseconds);
        }
        samples.Sort();
        double median = samples[samples.Count / 2];
        return new Metric(name, Math.Round(median, 3), Math.Round(samples[0], 3), reportAlloc ? alloc / iterations : 0, result);
    }

    static IndexEntry[] BuildSyntheticEntries(int count)
    {
        string[] folders =
        [
            "", "docs", "photos", "photos\\2026", "projects\\awa", "projects\\awa\\src",
            "archive\\2025", "财务资料", "客户资料\\2026",
        ];
        string[] topics =
        [
            "annual report", "budget report", "design review", "meeting notes", "project plan",
            "财务报告", "预算报告", "客户资料", "旅行照片", "产品设计", "quarterly report", "readme",
        ];
        string[] extensions = [".txt", ".pdf", ".png", ".jpg", ".cs", ".md", ".zip", ".xlsx", ".docx", ".json"];
        string[] cjkNames = ["年度总结", "财务报表", "预算报告", "客户名单", "项目计划书", "产品说明书"];
        FileKind[] kinds =
        [
            FileKind.Text, FileKind.Pdf, FileKind.Image, FileKind.Image, FileKind.Code,
            FileKind.Markdown, FileKind.Archive, FileKind.Spreadsheet, FileKind.Document, FileKind.Config,
        ];
        var baseDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var entries = new IndexEntry[count];
        for (int i = 0; i < count; i++)
        {
            int bucket = i % 100;
            string topic = topics[(i / 7 + i * 3) % topics.Length];
            string name = bucket switch
            {
                0 => $"report 42 sample {i:000000}",
                1 => $"photo-{i:000000}",
                2 => $"design-note-{i:000000}",
                3 => $"{cjkNames[i % cjkNames.Length]}-{i:000000}",
                _ => $"{topic}-{i:000000}",
            };
            bool isDir = bucket == 99;
            int extIdx = (i * 13 + i / 11) % extensions.Length;
            string? ext = isDir ? null : extensions[extIdx];
            if (!isDir) name += ext;
            string folder = folders[(i / 17 + i * 5) % folders.Length];
            long size = isDir ? 0 : ((i * 7919L) % (5L * 1024 * 1024)) + 120;
            DateTime modified = baseDate.AddHours(i % (24 * 730));
            entries[i] = new IndexEntry(
                name, folder, ext, isDir,
                IsHidden: i % 211 == 0,
                IsSystem: i % 997 == 0,
                IsReparsePoint: i % 401 == 0,
                InHiddenFolder: false,
                size, modified.Ticks, modified.Ticks,
                isDir ? FileKind.Folder : kinds[extIdx]);
        }
        return entries;
    }

    static void EnsureFlatTree(string root, int fileCount)
    {
        string stamp = Path.Combine(root, ".bench-tree");
        if (Directory.Exists(root) && File.Exists(stamp) && File.ReadAllText(stamp) == fileCount.ToString()) return;
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        Directory.CreateDirectory(root);
        for (int i = 0; i < fileCount; i++)
        {
            string name = i % 23 == 0 ? $"report 42 flat {i:00000}.txt" : $"flat-item-{i:00000}.dat";
            string path = Path.Combine(root, name);
            using var fs = File.Create(path);
            if (name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) fs.Write(new byte[768]);
        }
        File.WriteAllText(stamp, fileCount.ToString());
    }

    static void EnsureTree(string root, int fileCount)
    {
        string stamp = Path.Combine(root, ".bench-tree");
        if (Directory.Exists(root) && File.Exists(stamp) && File.ReadAllText(stamp) == fileCount.ToString()) return;
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        Directory.CreateDirectory(Path.Combine(root, "docs"));
        int folders = 80;
        int perFolder = Math.Max(1, (fileCount - 1) / folders);
        for (int d = 0; d < folders; d++)
        {
            string dir = Path.Combine(root, $"area-{d:00}");
            Directory.CreateDirectory(dir);
            for (int i = 0; i < perFolder; i++)
            {
                string name = i % 37 == 0 ? $"report 42 sample {d}-{i}.txt" : $"item-{d:00}-{i:000}.dat";
                string path = Path.Combine(dir, name);
                using var fs = File.Create(path);
                if (name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) fs.Write(new byte[512]);
            }
        }
        for (int d = 0; d < 20; d++)
        {
            string p = Path.Combine(root, "docs", $"readme-{d:0000}.txt");
            File.WriteAllText(p, "Awaf benchmark document line\r\n" + new string('x', 800) + "\r\n");
        }
        for (int i = 0; i < 5; i++)
            File.WriteAllText(Path.Combine(root, $"design-note-{i}.md"), "# Design note\n" + new string('a', 2000));
        File.WriteAllText(stamp, fileCount.ToString());
    }

    sealed record Metric(string Name, double MedianMs, double MinMs, long AllocatedBytesPerOp, int Result);
}
