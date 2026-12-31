using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Awaf.Core;

namespace Awaf.Bench;

/// <summary>
/// Deterministic in-memory filename-index benchmark (build / save / load / query latency / memory).
/// Invoked as <c>Awaf.Bench --index-bench [entries] [--out path]</c>.
/// </summary>
public static class IndexBench
{
    const int DefaultEntries = 200_000;
    const string SyntheticRoot = @"C:\synthetic-index-bench";

    public static int Run(string[] args)
    {
        int entriesCount = DefaultEntries;
        string output = Path.GetFullPath("artifacts/bench-index.json");
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--out")
            {
                if (i + 1 >= args.Length)
                {
                    Console.Error.WriteLine("--out requires a path");
                    return 2;
                }
                output = Path.GetFullPath(args[++i]);
            }
            else if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed > 0)
            {
                entriesCount = parsed;
            }
            else if (arg == "--index-bench")
            {
                // Already stripped by Program; tolerate a repeated flag.
            }
            else
            {
                Console.Error.WriteLine($"Unknown argument: {arg}");
                return 2;
            }
        }

        long heapBefore = GC.GetTotalMemory(forceFullCollection: true);
        // Tiny JIT warmup so the first timed build does not include one-time codegen costs.
        using (FilenameIndex warmup = FilenameIndex.FromEntries(SyntheticRoot, BuildSyntheticEntries(64), DateTime.UtcNow))
        {
            _ = warmup.EntryCount;
        }

        IndexEntry[]? entries = BuildSyntheticEntries(entriesCount);
        var swBuild = Stopwatch.StartNew();
        FilenameIndex index = FilenameIndex.FromEntries(SyntheticRoot, entries, DateTime.UtcNow);
        swBuild.Stop();
        entries = null;
        long heapAfterBuild = GC.GetTotalMemory(forceFullCollection: true);

        string tempDir = Path.Combine(Path.GetTempPath(), "awaf-index-bench-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        double saveMs;
        double loadMs;
        long indexFileBytes;
        bool loadOk;
        int loadedEntries;
        string loadError;
        try
        {
            var swSave = Stopwatch.StartNew();
            index.Save(tempDir);
            swSave.Stop();
            saveMs = swSave.Elapsed.TotalMilliseconds;

            string indexPath = FilenameIndex.FilePathForRoot(SyntheticRoot, tempDir);
            indexFileBytes = new FileInfo(indexPath).Length;

            var swLoad = Stopwatch.StartNew();
            FilenameIndex? loaded = FilenameIndex.TryLoad(SyntheticRoot, tempDir, out loadError);
            swLoad.Stop();
            loadMs = swLoad.Elapsed.TotalMilliseconds;
            loadOk = loaded is not null;
            loadedEntries = loaded?.EntryCount ?? 0;
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        long heapAfterLoad = GC.GetTotalMemory(forceFullCollection: true);

        (string Label, string Query)[] queries =
        [
            ("report", "report"),
            ("cjk", "客户"),
            ("exact", "annual report-0123"),
            ("miss", "zzz-unmatched-token-9999"),
        ];

        // Warmup all queries (JIT, tiered PGO, caches) before measuring.
        for (int round = 0; round < 15; round++)
        {
            foreach (var (_, query) in queries)
                _ = FileSearchService.SearchIndex(index, query, includeHidden: false, maxResults: 1000);
        }

        var searchResults = new List<IndexSearchMetric>(queries.Length);
        foreach (var (label, query) in queries)
        {
            const int iterations = 60;
            var samples = new double[iterations];
            long allocated = 0;
            int hits = 0;
            for (int i = 0; i < iterations; i++)
            {
                long allocBefore = GC.GetAllocatedBytesForCurrentThread();
                var sw = Stopwatch.StartNew();
                SearchOutcome outcome = FileSearchService.SearchIndex(index, query, includeHidden: false, maxResults: 1000);
                sw.Stop();
                allocated += GC.GetAllocatedBytesForCurrentThread() - allocBefore;
                samples[i] = sw.Elapsed.TotalMilliseconds;
                hits = outcome.Hits.Count;
            }
            Array.Sort(samples);
            searchResults.Add(new IndexSearchMetric(
                label,
                query,
                Math.Round(Percentile(samples, 50), 4),
                Math.Round(Percentile(samples, 95), 4),
                Math.Round(samples[0], 4),
                Math.Round(samples[^1], 4),
                allocated / iterations,
                hits));
        }

        var process = Process.GetCurrentProcess();
        var payload = new IndexBenchPayload
        {
            Timestamp = DateTime.UtcNow.ToString("O"),
            Entries = entriesCount,
            Root = SyntheticRoot,
            BuildMs = Math.Round(swBuild.Elapsed.TotalMilliseconds, 3),
            HeapBeforeBytes = heapBefore,
            HeapAfterBuildBytes = heapAfterBuild,
            HeapDeltaBytes = heapAfterBuild - heapBefore,
            EstimatedMemoryBytes = index.EstimatedMemoryBytes,
            SearchCacheBytes = index.SearchCacheBytes,
            SaveMs = Math.Round(saveMs, 3),
            IndexFileBytes = indexFileBytes,
            LoadMs = Math.Round(loadMs, 3),
            LoadSuccess = loadOk,
            LoadedEntries = loadedEntries,
            LoadError = loadError,
            HeapAfterLoadBytes = heapAfterLoad,
            WorkingSet64 = process.WorkingSet64,
            PrivateMemorySize64 = process.PrivateMemorySize64,
            Searches = searchResults,
        };

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));

        Console.WriteLine("=== Awaf index benchmark ===");
        Console.WriteLine($"entries={entriesCount:N0} root={SyntheticRoot}");
        Console.WriteLine($"Build : {payload.BuildMs,9:F3} ms  heapDelta={Mb(payload.HeapDeltaBytes),7:F2} MB  estimated={Mb(payload.EstimatedMemoryBytes),7:F2} MB  searchCache={Mb(payload.SearchCacheBytes),7:F2} MB");
        Console.WriteLine($"Save  : {payload.SaveMs,9:F3} ms  file={payload.IndexFileBytes:N0} bytes ({Mb(payload.IndexFileBytes):F2} MB)");
        Console.WriteLine($"Load  : {payload.LoadMs,9:F3} ms  ok={payload.LoadSuccess} entries={payload.LoadedEntries:N0} error=\"{payload.LoadError}\"");
        Console.WriteLine($"Memory: before={Mb(payload.HeapBeforeBytes):F2} MB  afterBuild={Mb(payload.HeapAfterBuildBytes):F2} MB  afterLoad={Mb(payload.HeapAfterLoadBytes):F2} MB  workingSet={Mb(payload.WorkingSet64):F2} MB  private={Mb(payload.PrivateMemorySize64):F2} MB");
        Console.WriteLine();
        Console.WriteLine($"{"Query",-10} {"Text",-26} {"P50 ms",10} {"P95 ms",10} {"Min ms",10} {"Max ms",10} {"Alloc B/op",12} {"Hits",7}");
        foreach (var m in payload.Searches)
        {
            Console.WriteLine($"{m.Label,-10} {m.Query,-26} {m.P50Ms,10:F3} {m.P95Ms,10:F3} {m.MinMs,10:F3} {m.MaxMs,10:F3} {m.AllocatedBytesPerOp,12:N0} {m.Hits,7:N0}");
        }
        Console.WriteLine();
        Console.WriteLine("Wrote " + output);
        return 0;
    }

    static double Percentile(double[] sortedSamples, double percentile)
    {
        int rank = (int)Math.Ceiling(percentile / 100.0 * sortedSamples.Length) - 1;
        rank = Math.Clamp(rank, 0, sortedSamples.Length - 1);
        return sortedSamples[rank];
    }

    static double Mb(long bytes) => bytes / 1048576.0;

    static IndexEntry[] BuildSyntheticEntries(int count)
    {
        string[] folders =
        [
            "", "docs", "docs\\reports", "docs\\reports\\2025", "docs\\reports\\2026",
            "photos", "photos\\2026", "photos\\旅行", "projects", "projects\\awa",
            "projects\\awa\\src", "projects\\awa\\tests", "archive", "archive\\2025",
            "财务资料", "财务资料\\2026", "客户资料", "客户资料\\2026", "客户资料\\重点客户",
            "设计资料", "src", "src\\core", "src\\ui", "tests", "build", "logs",
            "downloads", "music", "videos", "backup", "backup\\2024", "shared", "shared\\team",
        ];
        string[] topics =
        [
            "annual report", "budget report", "design review", "meeting notes", "project plan",
            "quarterly report", "photo album", "release notes", "test fixture", "config snapshot",
        ];
        string[] cjkNames =
        [
            "客户名单", "年度总结", "财务报表", "预算报告", "项目计划", "产品说明", "客户合同", "会议纪要",
        ];
        string[] extensions =
        [
            ".txt", ".pdf", ".png", ".jpg", ".cs", ".md", ".zip", ".xlsx", ".docx", ".json",
            ".log", ".ts", ".py", ".mp4", ".mp3",
        ];
        string[] duplicateNames = ["README.md", "index.ts", "package.json", "config.json", "notes.txt"];
        var baseDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var entries = new IndexEntry[count];
        for (int i = 0; i < count; i++)
        {
            int bucket = i % 100;
            bool isDir = bucket is 98 or 99;
            string name;
            if (isDir)
            {
                name = bucket == 99 ? $"folder-{i:000000}" : $"目录-{i:000000}";
            }
            else
            {
                name = bucket switch
                {
                    0 => $"annual report-{i % 2000:0000}",
                    1 => $"客户名单-{i % 500:0000}",
                    2 => $"report 42 sample {i:000000}",
                    3 => $"{cjkNames[i % cjkNames.Length]}-{i:000000}",
                    4 => $"report-{i:000000}",
                    5 or 6 or 7 => duplicateNames[(i / 100 + bucket) % duplicateNames.Length],
                    _ => $"{topics[(i / 7 + i * 3) % topics.Length]}-{i:000000}",
                };
            }
            int extIdx = (i * 13 + i / 11) % extensions.Length;
            string? ext = isDir ? null : extensions[extIdx];
            if (!isDir) name += ext;
            string folder = folders[(i / 17 + i * 5) % folders.Length];
            long size;
            if (isDir)
            {
                size = 0;
            }
            else
            {
                size = (i % 10) switch
                {
                    0 => 2_000_000L + (i * 7919L) % 48_000_000L,
                    1 => 500_000L + (i * 104_729L) % 1_500_000L,
                    _ => 120L + (i * 131L) % 250_000L,
                };
            }
            DateTime modified = baseDate.AddHours(i % (24 * 730));
            DateTime created = modified.AddDays(-(i % 90));
            FileKind kind = isDir ? FileKind.Folder : FileClassifier.Classify(name, isDirectory: false);
            entries[i] = new IndexEntry(
                name,
                folder,
                ext,
                isDir,
                IsHidden: i % 211 == 0,
                IsSystem: i % 997 == 0,
                IsReparsePoint: i % 401 == 0,
                InHiddenFolder: false,
                size,
                modified.Ticks,
                created.Ticks,
                kind);
        }
        return entries;
    }

    sealed class IndexBenchPayload
    {
        public string Timestamp { get; set; } = "";
        public int Entries { get; set; }
        public string Root { get; set; } = "";
        public double BuildMs { get; set; }
        public long HeapBeforeBytes { get; set; }
        public long HeapAfterBuildBytes { get; set; }
        public long HeapDeltaBytes { get; set; }
        public long EstimatedMemoryBytes { get; set; }
        public long SearchCacheBytes { get; set; }
        public double SaveMs { get; set; }
        public long IndexFileBytes { get; set; }
        public double LoadMs { get; set; }
        public bool LoadSuccess { get; set; }
        public int LoadedEntries { get; set; }
        public string LoadError { get; set; } = "";
        public long HeapAfterLoadBytes { get; set; }
        public long WorkingSet64 { get; set; }
        public long PrivateMemorySize64 { get; set; }
        public List<IndexSearchMetric> Searches { get; set; } = [];
    }

    sealed record IndexSearchMetric(
        string Label,
        string Query,
        double P50Ms,
        double P95Ms,
        double MinMs,
        double MaxMs,
        long AllocatedBytesPerOp,
        int Hits);
}
