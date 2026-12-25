using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Awaf.Core;

namespace Awaf.Gate;

public static class Program
{
    const int ExitPass = 0;
    const int ExitFail = 1;
    const int ExitUsage = 2;

    static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    const string Usage =
        """
        Awaf performance gate (v0.18)

        Usage: Awaf.Gate [options]

        Options:
          --exe <path>         Packaged Awaf.exe to measure (default: <repo>/artifacts/publish-aot/Awaf.exe)
          --rg <path>          rg sidecar (default: publish-aot/rg.exe, artifacts/rg.exe, tools/rg.exe, then PATH)
          --preview <path>     Awaf.Preview.exe for headless GUI metrics
                               (default: <repo>/tools/Awaf.Preview/bin/Release/net10.0-windows/Awaf.Preview.exe)
          --skip-preview       Skip headless GUI metrics (GUI baseline metrics are reported as skipped)
          --require-preview    Fail if Awaf.Preview.exe is missing instead of skipping GUI metrics
          --baseline <path>    Baseline JSON (default: <repo>/tools/perf-baseline.json)
          --report <path>      Report JSON output (default: <repo>/artifacts/perf/gate-report.json)
          --root <path>        Repository root used for default paths
          --update-baseline    Rewrite the baseline JSON from the current run (keeps existing tolerances)
          --skip-exe           Skip packaged-binary metrics (source-only run)
          --json               Print the full JSON report to stdout instead of the table
          -h, --help           Show this help

        Exit codes: 0 = pass (or baseline updated), 1 = regression/measurement failure, 2 = usage/config error.
        """;

    public static int Main(string[] args)
    {
        try { Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false); }
        catch { }
        GateOptions options;
        string repoRoot;
        string exePath;
        string previewPath;
        string? rgPath;
        string rgSource;
        string baselinePath;
        string reportPath;
        try
        {
            options = Parse(args);
            if (options.Help)
            {
                Console.WriteLine(Usage);
                return ExitPass;
            }
            repoRoot = Path.GetFullPath(options.Root ?? FindRepoRoot());
            exePath = Path.GetFullPath(options.Exe ?? Path.Combine(repoRoot, "artifacts", "publish-aot", "Awaf.exe"));
            if (options.ExeExplicit && !options.SkipExe && !File.Exists(exePath))
                throw new UsageException("exe not found: " + exePath);
            previewPath = Path.GetFullPath(options.Preview ?? Path.Combine(repoRoot, "tools", "Awaf.Preview", "bin", "Release", "net10.0-windows", "Awaf.Preview.exe"));
            if (!File.Exists(previewPath) && !options.PreviewExplicit)
            {
                string debugPreview = Path.Combine(repoRoot, "tools", "Awaf.Preview", "bin", "Debug", "net10.0-windows", "Awaf.Preview.exe");
                if (File.Exists(debugPreview)) previewPath = Path.GetFullPath(debugPreview);
            }
            ResolveRg(options.Rg, options.RgExplicit, repoRoot, out rgPath, out rgSource);
            baselinePath = Path.GetFullPath(options.Baseline ?? Path.Combine(repoRoot, "tools", "perf-baseline.json"));
            reportPath = Path.GetFullPath(options.Report ?? Path.Combine(repoRoot, "artifacts", "perf", "gate-report.json"));
        }
        catch (UsageException ex)
        {
            Console.Error.WriteLine("error: " + ex.Message);
            Console.Error.WriteLine();
            Console.Error.WriteLine(Usage);
            return ExitUsage;
        }

        bool skipExe = options.SkipExe || !File.Exists(exePath);
        bool skipPreview = options.SkipPreview || !File.Exists(previewPath);
        var report = new GateReport
        {
            TimestampUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            Machine = MachineInfo.Collect(),
            ExePath = exePath,
            ExeExists = File.Exists(exePath),
            PreviewPath = previewPath,
            PreviewExists = File.Exists(previewPath),
            RgPath = rgPath,
            RgSource = rgSource,
            BaselinePath = baselinePath,
            ReportPath = reportPath,
            SkippedExe = skipExe,
            SkippedPreview = skipPreview,
        };

        var measured = new List<MeasuredMetric>();
        string tempRoot = Path.Combine(Path.GetTempPath(), "awaf-perf-gate-" + Guid.NewGuid().ToString("N"));
        LedgerGuard? ledger = null;
        try
        {
            Directory.CreateDirectory(tempRoot);
            string corpus = PerfMeasurements.CreateCorpus(Path.Combine(tempRoot, "corpus"));
            PerfMeasurements.RunSynthetic(measured, report.Info);
            PerfMeasurements.RunContent(corpus, rgPath, measured, report.Info);
            if (!skipExe)
            {
                ledger = new LedgerGuard();
                PerfMeasurements.RunExe(exePath, rgPath, corpus, measured, report.Info, ledger);
            }
            else
            {
                report.Info["exe_skipped_reason"] = options.SkipExe ? "--skip-exe" : "exe not found at " + exePath;
            }
            if (!skipPreview)
            {
                PerfMeasurements.RunPreview(previewPath, repoRoot, tempRoot, measured, report.Info);
            }
            else
            {
                report.Info["gui_skipped_reason"] = options.SkipPreview ? "--skip-preview" : "preview not found at " + previewPath;
                if (options.RequirePreview)
                    report.Failures.Add("preview required but not available: " + previewPath);
            }
        }
        catch (Exception ex)
        {
            report.Failures.Add("measurement error: " + ex.Message);
            report.Info["error"] = ex.ToString();
        }
        finally
        {
            ledger?.Dispose();
            CleanupTemp(tempRoot, report.Info);
            if (report.Info.TryGetValue("temp_cleanup_error", out object? cleanupError) && cleanupError is not null)
                report.Failures.Add("temp cleanup failed: " + cleanupError);
        }

        BaselineFile? baseline = null;
        if (File.Exists(baselinePath))
        {
            try
            {
                string existingText = File.ReadAllText(baselinePath, Encoding.UTF8);
                baseline = JsonSerializer.Deserialize<BaselineFile>(existingText, s_json);
                if (baseline is null) report.Failures.Add("baseline parse error: file is empty or null");
            }
            catch (Exception ex)
            {
                report.Failures.Add("baseline parse error: " + ex.Message);
            }
        }

        if (options.UpdateBaseline)
        {
            if (report.Failures.Count == 0)
            {
                BaselineFile updated = BuildUpdatedBaseline(baseline, measured, report, skipExe, skipPreview);
                try
                {
                    SaveJson(baselinePath, updated);
                    baseline = updated;
                    report.UpdatedBaseline = true;
                }
                catch (Exception ex)
                {
                    report.Failures.Add("failed to write baseline: " + ex.Message);
                }
            }
        }
        else if (baseline is null && !report.Failures.Any(f => f.StartsWith("baseline parse error", StringComparison.Ordinal)))
        {
            report.Failures.Add("baseline file not found: " + baselinePath + " (run with --update-baseline to create it)");
        }

        Evaluate(report, measured, baseline, skipExe, skipPreview);
        report.Passed = report.Failures.Count == 0;

        string reportJson;
        try
        {
            reportJson = SerializeJson(report);
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            File.WriteAllText(reportPath, reportJson, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("error: failed to write report: " + ex.Message);
            return ExitFail;
        }

        if (options.Json)
        {
            Console.Out.WriteLine(reportJson);
        }
        else
        {
            PrintSummary(report);
        }
        return report.Passed ? ExitPass : ExitFail;
    }

    static void ResolveRg(string? explicitRg, bool rgExplicit, string repoRoot, out string? rgPath, out string rgSource)
    {
        if (rgExplicit)
        {
            string full = Path.GetFullPath(explicitRg!);
            if (!File.Exists(full)) throw new UsageException("ripgrep sidecar not found: " + full);
            rgPath = full;
            rgSource = "explicit";
            return;
        }
        string[] candidates =
        [
            Path.Combine(repoRoot, "artifacts", "publish-aot", "rg.exe"),
            Path.Combine(repoRoot, "artifacts", "rg.exe"),
            Path.Combine(repoRoot, "tools", "rg.exe"),
        ];
        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                rgPath = Path.GetFullPath(candidate);
                rgSource = "repo-artifacts";
                return;
            }
        }
        RipgrepResolution resolution = RipgrepSearchService.ResolvePath();
        if (resolution.Found)
        {
            rgPath = Path.GetFullPath(resolution.Path!);
            rgSource = resolution.Source;
            return;
        }
        rgPath = null;
        rgSource = "none";
    }

    static BaselineFile BuildUpdatedBaseline(BaselineFile? existing, List<MeasuredMetric> measured, GateReport report, bool skippedExe, bool skippedPreview)
    {
        var updated = new BaselineFile
        {
            SchemaVersion = 1,
            Profile = existing?.Profile is { Length: > 0 } profile ? profile : "win-x64-aot",
            MeasuredAtUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            Machine = report.Machine.ToDictionary(),
            Notes = existing?.Notes is { Length: > 0 } notes
                ? notes
                : "Measured with tools/Awaf.Gate. Effective limit = min(max, value * maxRatio + slack). Tune tolerances deliberately when blessing a new baseline.",
            Metrics = new Dictionary<string, BaselineMetric>(StringComparer.Ordinal),
        };

        if (existing is not null)
        {
            foreach (var pair in existing.Metrics)
            {
                if ((skippedExe && IsExeMetric(pair.Key, pair.Value.Category)) ||
                    (skippedPreview && IsPreviewMetric(pair.Key, pair.Value.Category)))
                    updated.Metrics[pair.Key] = pair.Value;
            }
        }

        foreach (MeasuredMetric metric in measured)
        {
            BaselineMetric? old = null;
            existing?.Metrics.TryGetValue(metric.Name, out old);
            double ratio;
            double slack;
            string rationale;
            if (old is not null && string.Equals(old.Unit, metric.Unit, StringComparison.Ordinal) && old.MaxRatio > 1d && old.Slack >= 0d)
            {
                ratio = old.MaxRatio;
                slack = old.Slack;
                rationale = old.Rationale is { Length: > 0 } existingRationale
                    ? existingRationale
                    : DefaultTolerance(metric.Name, metric.Unit).Rationale;
            }
            else
            {
                (ratio, slack, rationale) = DefaultTolerance(metric.Name, metric.Unit);
            }
            double value = string.Equals(metric.Unit, "bytes", StringComparison.Ordinal)
                ? Math.Round(metric.Value, 0, MidpointRounding.AwayFromZero)
                : Math.Round(metric.Value, 3, MidpointRounding.AwayFromZero);
            double effective = value * ratio + slack;
            double max = old is not null && string.Equals(old.Unit, metric.Unit, StringComparison.Ordinal) && old.Max >= effective
                ? old.Max
                : ComputeMax(effective, metric.Unit);
            updated.Metrics[metric.Name] = new BaselineMetric
            {
                Value = value,
                Unit = metric.Unit,
                Category = metric.Category,
                MaxRatio = ratio,
                Slack = slack,
                Max = max,
                Rationale = rationale,
                Description = metric.Description,
            };
        }
        return updated;
    }

    static (double Ratio, double Slack, string Rationale) DefaultTolerance(string name, string unit)
    {
        if (name.StartsWith("gui_", StringComparison.Ordinal))
        {
            if (unit == "ms")
            {
                if (name.Contains("scroll_p50", StringComparison.Ordinal))
                    return (3.5, 20, "Headless software-rendered frame after virtual-list ScrollFileTo (reactive rebuild + render); allow 3.5x + 20ms for shared-runner CPU/GC scheduling.");
                if (name.Contains("scroll_p95", StringComparison.Ordinal))
                    return (4.5, 40, "P95 scroll frame is sensitive to single GC/scheduling spikes on shared runners; allow 4.5x + 40ms while still catching broad regressions.");
                if (name.Contains("first_frame", StringComparison.Ordinal))
                    return (3.5, 400, "Headless Preview first-frame readiness includes cold JIT/theme setup or directory enumeration/polling on shared runners; allow 3.5x + 400ms while catching order-of-magnitude regressions.");
            }
            if (unit == "nodes")
                return (1.5, 50, "Element-tree node count for a fixed headless scene; allow 50% + 50 nodes for small UI/build differences while catching unbounded row rendering.");
            if (unit == "rows")
                return (1.5, 4, "Virtualized rendered window row count; allow 50% + 4 rows for viewport/overscan changes while health checks enforce a hard bound.");
            return (2.0, 10, "Headless GUI metric; allow 2x + 10 for shared-runner variance.");
        }
        if (name == "exe_size_bytes")
            return (1.08, 320 * 1024, "NativeAOT binary size; allow 8% + 320 KiB for toolchain drift while catching accidental dependency growth.");
        if (name.Contains("memory_", StringComparison.Ordinal) && unit == "bytes")
            return (1.40, 4 * 1024 * 1024, "Managed index/heap estimate; allow 40% + 4 MiB for GC layout and runtime variance.");
        if (unit == "bytes")
            return (1.40, 4 * 1024 * 1024, "Process memory footprint; allow 40% + 4 MiB for runtime/GC and OS accounting variance.");
        if (unit == "ms")
        {
            if (name.Contains("idle_exit", StringComparison.Ordinal))
                return (1.5, 500, "Broker idle timeout is configured to 2s; allow 50% + 500ms for scheduling and monitor polling.");
            if (name.Contains("tool_call", StringComparison.Ordinal))
                return (3.0, 8, "Single small MCP tool call is sub-10ms and sensitive to scheduling; allow 3x + 8ms.");
            if (name.StartsWith("exe_mcp_broker_", StringComparison.Ordinal))
                return (3.0, 600, "Broker startup includes the fixed ~400ms initial pipe-connect wait plus broker NativeAOT spawn and handshake; allow 3x + 600ms for cold disk, antivirus, scheduling and observed shared-runner spikes.");
            if (name.Contains("startup", StringComparison.Ordinal) || name.Contains("handshake", StringComparison.Ordinal))
                return (2.5, 150, "NativeAOT process startup plus MCP handshake; allow 2.5x + 150ms for cold disk, antivirus and CI jitter.");
            if (name.Contains("content_search", StringComparison.Ordinal) || name.Contains("search_content", StringComparison.Ordinal))
            {
                if (name.Contains("p50", StringComparison.Ordinal))
                    return (2.5, 100, "Content search P50 over 300 generated files (rg or scan fallback); allow 2.5x + 100ms for rg process startup, antivirus/IO and shared-runner variance.");
                if (name.Contains("p95", StringComparison.Ordinal))
                    return (3.0, 300, "Content search P95 over 300 generated files; a single cold rg/AV stall dominates the tail, so allow 3x + 300ms while still catching broad slowdowns.");
                return (2.5, 150, "Native Awaf.exe CLI content search round trip over 300 generated files; allow 2.5x + 150ms for process startup, rg/AV/IO variance.");
            }
            if (name.Contains("p95", StringComparison.Ordinal))
                return (4.0, 10, "P95 latency is sensitive to scheduling jitter on shared runners; allow 4x + 10ms while still catching broad slowdowns.");
            if (name.Contains("p50", StringComparison.Ordinal))
                return (3.5, 5, "P50 latency over synthetic in-memory data; allow 3.5x + 5ms for shared-runner CPU/load variance.");
            if (name.Contains("index_build", StringComparison.Ordinal))
                return (2.5, 25, "Single-threaded synthetic index construction; allow 2.5x + 25ms for CPU/frequency and load variance.");
            return (2.0, 10, "Wall-clock latency; allow 2x + 10ms for CI/runner variance.");
        }
        return (1.5, 0, "Default guard: allow up to 50% regression.");
    }

    static double ComputeMax(double effective, string unit)
    {
        double max = effective * 1.25;
        if (string.Equals(unit, "bytes", StringComparison.Ordinal))
            return Math.Ceiling(max / 1024.0) * 1024.0;
        if (string.Equals(unit, "ms", StringComparison.Ordinal))
            return Math.Ceiling(max * 10.0) / 10.0;
        return Math.Ceiling(max);
    }

    static bool IsExeMetric(string name, string category) =>
        category.StartsWith("exe", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("exe_", StringComparison.OrdinalIgnoreCase);

    static bool IsPreviewMetric(string name, string category) =>
        category.StartsWith("gui", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("gui_", StringComparison.OrdinalIgnoreCase);

    static void Evaluate(GateReport report, List<MeasuredMetric> measured, BaselineFile? baseline, bool skippedExe, bool skippedPreview)
    {
        report.Metrics.Clear();
        if (baseline is null)
        {
            foreach (MeasuredMetric metric in measured)
            {
                report.Metrics.Add(new MetricResult
                {
                    Name = metric.Name,
                    Value = metric.Value,
                    Unit = metric.Unit,
                    Category = metric.Category,
                    Description = metric.Description,
                    Status = "new",
                });
            }
            return;
        }

        var byName = measured.ToDictionary(m => m.Name, StringComparer.Ordinal);
        var evaluated = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in baseline.Metrics)
        {
            string name = pair.Key;
            BaselineMetric bm = pair.Value;
            if ((skippedExe && IsExeMetric(name, bm.Category)) ||
                (skippedPreview && IsPreviewMetric(name, bm.Category)))
            {
                report.Metrics.Add(new MetricResult
                {
                    Name = name,
                    Unit = bm.Unit,
                    Category = bm.Category,
                    Description = bm.Description,
                    Baseline = bm.Value,
                    Threshold = bm.Threshold,
                    Status = "skip",
                    Rationale = bm.Rationale,
                });
                continue;
            }
            if (!byName.TryGetValue(name, out MeasuredMetric? metric))
            {
                report.Failures.Add($"missing metric: {name} was not measured (baseline {FormatNumber(bm.Value, bm.Unit)})");
                report.Metrics.Add(new MetricResult
                {
                    Name = name,
                    Unit = bm.Unit,
                    Category = bm.Category,
                    Description = bm.Description,
                    Baseline = bm.Value,
                    Threshold = bm.Threshold,
                    Status = "fail",
                    Rationale = bm.Rationale,
                });
                continue;
            }

            double threshold = bm.Threshold;
            double ratio = bm.Value > 0d ? metric.Value / bm.Value : 0d;
            bool unitMismatch = !string.Equals(bm.Unit, metric.Unit, StringComparison.Ordinal);
            bool pass = !unitMismatch && metric.Value <= threshold + 1e-9;
            if (unitMismatch)
            {
                report.Failures.Add($"{name}: unit changed from {bm.Unit} to {metric.Unit}");
            }
            else if (!pass)
            {
                report.Failures.Add($"{name}: {FormatNumber(metric.Value, metric.Unit)} exceeds limit {FormatNumber(threshold, bm.Unit)} " +
                    $"(baseline {FormatNumber(bm.Value, bm.Unit)}, maxRatio {bm.MaxRatio.ToString("0.###", CultureInfo.InvariantCulture)}, " +
                    $"slack {FormatNumber(bm.Slack, bm.Unit)}, max {FormatNumber(bm.Max, bm.Unit)})");
            }
            evaluated.Add(name);
            report.Metrics.Add(new MetricResult
            {
                Name = name,
                Value = metric.Value,
                Unit = metric.Unit,
                Category = metric.Category,
                Description = metric.Description,
                Baseline = bm.Value,
                Threshold = threshold,
                Ratio = ratio,
                Status = pass ? "pass" : "fail",
                Rationale = bm.Rationale,
            });
        }

        foreach (MeasuredMetric metric in measured)
        {
            if (evaluated.Contains(metric.Name) || baseline.Metrics.ContainsKey(metric.Name)) continue;
            report.Metrics.Add(new MetricResult
            {
                Name = metric.Name,
                Value = metric.Value,
                Unit = metric.Unit,
                Category = metric.Category,
                Description = metric.Description,
                Status = "new",
            });
        }
    }

    static void PrintSummary(GateReport report)
    {
        Console.WriteLine("Awaf performance gate (v0.18)");
        Console.WriteLine("  baseline : " + report.BaselinePath);
        Console.WriteLine("  report   : " + report.ReportPath);
        if (report.SkippedExe)
        {
            Console.WriteLine("  exe      : skipped" + (report.Info.TryGetValue("exe_skipped_reason", out object? reason) && reason is not null ? " (" + reason + ")" : ""));
        }
        else
        {
            string size = report.ExeExists ? " (" + FormatBytes(new FileInfo(report.ExePath!).Length) + ")" : "";
            Console.WriteLine("  exe      : " + report.ExePath + size);
        }
        if (report.SkippedPreview)
        {
            Console.WriteLine("  preview  : skipped" + (report.Info.TryGetValue("gui_skipped_reason", out object? guiReason) && guiReason is not null ? " (" + guiReason + ")" : ""));
        }
        else
        {
            Console.WriteLine("  preview  : " + report.PreviewPath);
        }
        Console.WriteLine("  rg       : " + (string.IsNullOrEmpty(report.RgPath) ? "(not found; scan fallback)" : report.RgPath) + " [" + report.RgSource + "]");
        Console.WriteLine($"  machine  : {report.Machine.Os} / {report.Machine.Architecture} / {report.Machine.ProcessorCount} cores / {report.Machine.Runtime}");
        Console.WriteLine();

        string[] keyInfo =
        [
            "content_search_engine", "content_search_match_hits", "content_search_cjk_hits",
            "exe_cli_content_engine", "exe_cli_content_hits",
            "exe_mcp_no_broker_tools_count", "exe_mcp_no_broker_exit_code", "exe_mcp_no_broker_stdin_exit_ms",
            "exe_mcp_broker_pid", "exe_mcp_broker_exited", "exe_mcp_broker_client_exit_ms",
            "ledger_record_added", "exe_skipped_reason", "gui_skipped_reason",
            "gui_preview_version", "gui_large_10000_total_rows", "gui_large_10000_visible_rows",
            "gui_large_10000_virtualized", "gui_large_10000_scroll_max_nodes",
            "gui_home_frames", "gui_files_frames", "gui_large_10000_frames", "temp_cleanup_error",
        ];
        bool anyInfo = false;
        foreach (string key in keyInfo)
        {
            if (!report.Info.TryGetValue(key, out object? value) || value is null) continue;
            if (!anyInfo)
            {
                Console.WriteLine();
                anyInfo = true;
            }
            Console.WriteLine($"  info.{key} = {Convert.ToString(value, CultureInfo.InvariantCulture)}");
        }

        Console.WriteLine();
        int nameWidth = Math.Max("Metric".Length, report.Metrics.Count == 0 ? 0 : report.Metrics.Max(m => m.Name.Length));
        int actualWidth = Math.Max("Actual".Length, 14);
        int baselineWidth = Math.Max("Baseline".Length, 14);
        int limitWidth = Math.Max("Limit".Length, 14);
        Console.WriteLine(
            "Metric".PadRight(nameWidth) + "  " +
            "Actual".PadLeft(actualWidth) + "  " +
            "Baseline".PadLeft(baselineWidth) + "  " +
            "Limit".PadLeft(limitWidth) + "  " +
            "Ratio".PadLeft(7) + "  Status");
        Console.WriteLine(new string('-', nameWidth + actualWidth + baselineWidth + limitWidth + 7 + 14 + 8));
        foreach (MetricResult result in report.Metrics)
        {
            string actual = result.Value is double value ? FormatNumber(value, result.Unit) : "-";
            string baseline = result.Baseline is double baseValue ? FormatNumber(baseValue, result.Unit) : "-";
            string limit = result.Threshold is double threshold ? FormatNumber(threshold, result.Unit) : "-";
            string ratio = result.Ratio is double ratioValue ? ratioValue.ToString("0.00", CultureInfo.InvariantCulture) + "x" : "-";
            Console.WriteLine(
                result.Name.PadRight(nameWidth) + "  " +
                actual.PadLeft(actualWidth) + "  " +
                baseline.PadLeft(baselineWidth) + "  " +
                limit.PadLeft(limitWidth) + "  " +
                ratio.PadLeft(7) + "  " +
                result.Status.ToUpperInvariant());
        }

        if (report.Failures.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("FAILURES:");
            foreach (string failure in report.Failures)
                Console.WriteLine("  - " + failure);
        }
        Console.WriteLine();
        Console.WriteLine(report.Passed ? "PERF GATE: PASS" : "PERF GATE: FAIL");
        if (report.UpdatedBaseline)
            Console.WriteLine("Baseline updated: " + report.BaselinePath);
    }

    static string FormatNumber(double value, string unit)
    {
        if (string.Equals(unit, "bytes", StringComparison.Ordinal)) return FormatBytes(value);
        if (string.Equals(unit, "ms", StringComparison.Ordinal)) return FormatMs(value);
        string number = value.ToString("0.###", CultureInfo.InvariantCulture);
        return unit.Length == 0 ? number : number + " " + unit;
    }

    static string FormatBytes(double value)
    {
        double abs = Math.Abs(value);
        if (abs >= 1024d * 1024d * 1024d) return (value / (1024d * 1024d * 1024d)).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
        if (abs >= 1024d * 1024d) return (value / (1024d * 1024d)).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
        if (abs >= 1024d) return (value / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        return value.ToString("0", CultureInfo.InvariantCulture) + " B";
    }

    static string FormatMs(double value)
    {
        double abs = Math.Abs(value);
        if (abs >= 100d) return value.ToString("0.0", CultureInfo.InvariantCulture) + " ms";
        if (abs >= 10d) return value.ToString("0.00", CultureInfo.InvariantCulture) + " ms";
        return value.ToString("0.000", CultureInfo.InvariantCulture) + " ms";
    }

    static void CleanupTemp(string tempRoot, Dictionary<string, object?> info)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100 * (attempt + 1));
            }
            catch (Exception ex)
            {
                info["temp_cleanup_error"] = ex.Message;
                return;
            }
        }
        if (Directory.Exists(tempRoot))
            info["temp_cleanup_error"] = "temp directory still exists: " + tempRoot;
    }

    static string SerializeJson<T>(T value)
    {
        string text = JsonSerializer.Serialize(value, s_json).Replace("\r\n", "\n");
        if (!text.EndsWith('\n')) text += "\n";
        return text;
    }

    static void SaveJson<T>(string path, T value)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(path, SerializeJson(value), new UTF8Encoding(false));
    }

    static string FindRepoRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            try
            {
                DirectoryInfo? dir = new(start);
                while (dir is not null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "Awaf.slnx"))) return dir.FullName;
                    dir = dir.Parent;
                }
            }
            catch
            {
                // Try the next starting directory.
            }
        }
        return Directory.GetCurrentDirectory();
    }

    static GateOptions Parse(string[] args)
    {
        var options = new GateOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    options.Help = true;
                    break;
                case "--update-baseline":
                    options.UpdateBaseline = true;
                    break;
                case "--skip-exe":
                    options.SkipExe = true;
                    break;
                case "--skip-preview":
                    options.SkipPreview = true;
                    break;
                case "--require-preview":
                    options.RequirePreview = true;
                    break;
                case "--json":
                    options.Json = true;
                    break;
                case "--exe":
                    options.Exe = RequireValue(args, ref i, arg);
                    options.ExeExplicit = true;
                    break;
                case "--rg":
                    options.Rg = RequireValue(args, ref i, arg);
                    options.RgExplicit = true;
                    break;
                case "--preview":
                    options.Preview = RequireValue(args, ref i, arg);
                    options.PreviewExplicit = true;
                    break;
                case "--baseline":
                    options.Baseline = RequireValue(args, ref i, arg);
                    break;
                case "--report":
                    options.Report = RequireValue(args, ref i, arg);
                    break;
                case "--root":
                    options.Root = RequireValue(args, ref i, arg);
                    break;
                default:
                    throw new UsageException("unknown argument: " + arg);
            }
        }
        return options;
    }

    static string RequireValue(string[] args, ref int index, string name)
    {
        if (index + 1 >= args.Length) throw new UsageException("missing value for " + name);
        index++;
        return args[index];
    }

    sealed class GateOptions
    {
        public bool Help { get; set; }
        public bool UpdateBaseline { get; set; }
        public bool SkipExe { get; set; }
        public bool SkipPreview { get; set; }
        public bool RequirePreview { get; set; }
        public bool Json { get; set; }
        public string? Exe { get; set; }
        public bool ExeExplicit { get; set; }
        public string? Preview { get; set; }
        public bool PreviewExplicit { get; set; }
        public string? Rg { get; set; }
        public bool RgExplicit { get; set; }
        public string? Baseline { get; set; }
        public string? Report { get; set; }
        public string? Root { get; set; }
    }

    sealed class UsageException(string message) : Exception(message);
}
