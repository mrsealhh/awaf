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
        string root = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.GetFullPath("artifacts/bench-data");
        string output = args.Length > 1 ? Path.GetFullPath(args[1]) : Path.GetFullPath("artifacts/bench-core.json");
        int files = args.Length > 2 && int.TryParse(args[2], out int f) ? f : 12000;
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

        var payload = new
        {
            timestamp = DateTime.UtcNow.ToString("O"),
            root,
            files,
            process = new { workingSetMb = Math.Round(Process.GetCurrentProcess().WorkingSet64 / 1048576.0, 2) },
            metrics = results,
        };
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var m in results)
            Console.WriteLine($"{m.Name}: median={m.MedianMs}ms min={m.MinMs}ms alloc={m.AllocatedBytesPerOp}B result={m.Result}");
        Console.WriteLine("Wrote " + output);
        return 0;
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
