using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Awaf.Core;

namespace Awaf.Gate;

public static class PerfMeasurements
{
    public static void RunSynthetic(List<MeasuredMetric> metrics, Dictionary<string, object?> info)
    {
        // The synthetic microbenchmarks are single-threaded and in-memory, so brief OS preemption on a shared
        // runner dominates percentiles. Raise this process only for the synthetic block and restore it before
        // any packaged-binary process is spawned (child processes inherit the priority class).
        ProcessPriorityClass? previousPriority = null;
        try
        {
            var current = Process.GetCurrentProcess();
            previousPriority = current.PriorityClass;
            current.PriorityClass = ProcessPriorityClass.High;
        }
        catch
        {
            previousPriority = null;
        }
        try
        {
            RunSyntheticCore(metrics, info);
        }
        finally
        {
            if (previousPriority is ProcessPriorityClass priority)
            {
                try { Process.GetCurrentProcess().PriorityClass = priority; } catch { }
            }
        }
    }

    static void RunSyntheticCore(List<MeasuredMetric> metrics, Dictionary<string, object?> info)
    {
        string[] queries = ["annual report", "zzz-unmatched-token", "客户名单", "photo type:image ext:png size:>1kb"];
        string[] labels = ["match", "unmatched", "cjk", "filtered"];
        foreach (int size in new[] { 100_000, 200_000 })
        {
            string tag = (size / 1000).ToString(CultureInfo.InvariantCulture) + "k";
            IndexEntry[] entries = BuildSyntheticEntries(size);

            // Warm up construction/JIT and release the warm index before measuring heap delta.
            var warm = FilenameIndex.FromEntries(@"C:\synthetic", entries, DateTime.UtcNow);
            for (int q = 0; q < queries.Length; q++) _ = FileSearchService.SearchIndex(warm, queries[q], false, 1000);
            warm = null!;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            long heapBefore = GC.GetTotalMemory(true);
            var index = FilenameIndex.FromEntries(@"C:\synthetic", entries, DateTime.UtcNow);
            long heapAfter = GC.GetTotalMemory(true);
            long heapDelta = heapAfter - heapBefore;
            metrics.Add(new($"synthetic_{tag}_memory_estimated_bytes", index.EstimatedMemoryBytes, "bytes", "synthetic",
                $"FilenameIndex.EstimatedMemoryBytes after building {tag} synthetic entries."));
            metrics.Add(new($"synthetic_{tag}_memory_cache_bytes", index.SearchCacheBytes, "bytes", "synthetic",
                $"Flat normalized-name search cache bytes for {tag} entries."));
            metrics.Add(new($"synthetic_{tag}_memory_heap_delta_bytes", heapDelta, "bytes", "synthetic",
                $"GC.GetTotalMemory(true) delta across one FilenameIndex.FromEntries build of {tag} entries (includes entry-array copy and normalized cache)."));

            const int buildIterations = 5;
            var buildSamples = new List<double>(buildIterations);
            for (int i = 0; i < buildIterations; i++)
            {
                // Force a full collection outside the timed region so GC pauses do not dominate build samples.
                GC.Collect();
                var sw = Stopwatch.StartNew();
                var built = FilenameIndex.FromEntries(@"C:\synthetic", entries, DateTime.UtcNow);
                sw.Stop();
                buildSamples.Add(sw.Elapsed.TotalMilliseconds);
                GC.KeepAlive(built);
            }
            metrics.Add(new($"synthetic_{tag}_index_build_ms", RoundMs(Percentile(buildSamples, 50)), "ms", "synthetic",
                $"Median wall time of FilenameIndex.FromEntries over {tag} pre-generated entries ({buildIterations} builds; GC forced between samples)."));

            const int searchIterations = 101;
            for (int q = 0; q < queries.Length; q++)
            {
                string query = queries[q];
                for (int w = 0; w < 4; w++) _ = FileSearchService.SearchIndex(index, query, false, 1000);
                var samples = new List<double>(searchIterations);
                int hits = 0;
                for (int i = 0; i < searchIterations; i++)
                {
                    GC.Collect();
                    var sw = Stopwatch.StartNew();
                    SearchOutcome outcome = FileSearchService.SearchIndex(index, query, false, 1000);
                    sw.Stop();
                    hits = outcome.Hits.Count;
                    samples.Add(sw.Elapsed.TotalMilliseconds);
                }
                string prefix = $"synthetic_{tag}_search_{labels[q]}_";
                metrics.Add(new(prefix + "p50_ms", RoundMs(Percentile(samples, 50)), "ms", "synthetic",
                    $"P50 of {searchIterations} in-memory SearchIndexEngine searches for '{query}' over {tag} entries."));
                metrics.Add(new(prefix + "p95_ms", RoundMs(Percentile(samples, 95)), "ms", "synthetic",
                    $"P95 of {searchIterations} in-memory SearchIndexEngine searches for '{query}' over {tag} entries."));
                info[$"synthetic_{tag}_hits_{labels[q]}"] = hits;
                if (labels[q] == "unmatched" && hits != 0)
                    throw new InvalidOperationException($"Synthetic search '{query}' expected 0 hits, got {hits}.");
                if (labels[q] != "unmatched" && hits <= 0)
                    throw new InvalidOperationException($"Synthetic search '{query}' expected hits, got 0.");
            }

            GC.KeepAlive(index);
            entries = null!;
            index = null!;
            GC.Collect();
        }
    }

    public static string CreateCorpus(string root)
    {
        Directory.CreateDirectory(root);
        string[] extensions = [".txt", ".md", ".cs", ".log"];
        for (int d = 0; d < 15; d++)
        {
            string dir = Path.Combine(root, $"area-{d:00}");
            Directory.CreateDirectory(dir);
            for (int i = 0; i < 20; i++)
            {
                int index = d * 20 + i;
                string path = Path.Combine(dir, $"doc-{d:00}-{i:00}{extensions[index % extensions.Length]}");
                var sb = new StringBuilder(1800);
                sb.Append("// synthetic corpus file ").Append(index.ToString(CultureInfo.InvariantCulture)).Append('\n');
                for (int line = 0; line < 24; line++)
                {
                    sb.Append("line ").Append(line.ToString("00", CultureInfo.InvariantCulture))
                        .Append(" filler text for the deterministic content search benchmark corpus ").Append('\n');
                }
                if (index % 10 == 0) sb.Append("The unique benchmark needle appears on this line.\n");
                if (index % 15 == 0) sb.Append("财务报告：本季度预算执行情况说明。\n");
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }
        return root;
    }

    public static void RunContent(string corpus, string? rgPath, List<MeasuredMetric> metrics, Dictionary<string, object?> info)
    {
        ContentSearchOptions Options() => new()
        {
            MaxResults = 50,
            RipgrepPath = rgPath,
        };

        LocalContentSearchResult warm = LocalTools.SearchContent("needle", [corpus], 50, false, Options());
        if (!warm.Succeeded)
            throw new InvalidOperationException("Content search warmup failed: " + warm.Error);
        info["content_search_engine"] = warm.Engine;
        info["content_search_match_hits"] = warm.Hits.Count;
        if (warm.Hits.Count != 30)
            throw new InvalidOperationException($"Content search 'needle' expected 30 hits, got {warm.Hits.Count}.");

        void MeasureQuery(string query, string label, int expectedHits)
        {
            const int iterations = 15;
            var samples = new List<double>(iterations);
            LocalContentSearchResult last = warm;
            for (int i = 0; i < iterations; i++)
            {
                var sw = Stopwatch.StartNew();
                last = LocalTools.SearchContent(query, [corpus], 50, false, Options());
                sw.Stop();
                if (!last.Succeeded)
                    throw new InvalidOperationException($"Content search '{query}' failed: {last.Error}");
                samples.Add(sw.Elapsed.TotalMilliseconds);
            }
            if (last.Hits.Count != expectedHits)
                throw new InvalidOperationException($"Content search '{query}' expected {expectedHits} hits, got {last.Hits.Count}.");
            string prefix = $"content_search_300_{label}_";
            metrics.Add(new(prefix + "p50_ms", RoundMs(Percentile(samples, 50)), "ms", "content",
                $"Median wall time of LocalTools.SearchContent('{query}') over 300 generated temp files; engine={last.Engine}."));
            metrics.Add(new(prefix + "p95_ms", RoundMs(Percentile(samples, 95)), "ms", "content",
                $"P95 wall time of LocalTools.SearchContent('{query}') over 300 generated temp files; engine={last.Engine}."));
            info[$"content_search_{label}_hits"] = last.Hits.Count;
            info[$"content_search_{label}_scanned_files"] = last.ScannedFiles;
            info[$"content_search_{label}_engine"] = last.Engine;
        }

        MeasureQuery("needle", "match", 30);
        MeasureQuery("财务报告", "cjk", 20);
    }

    static readonly JsonSerializerOptions s_previewJson = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static void RunPreview(string preview, string repoRoot, string tempRoot,
        List<MeasuredMetric> metrics, Dictionary<string, object?> info)
    {
        info["gui_preview_path"] = preview;
        info["gui_preview_version"] = TryGetFileVersion(preview);
        string homeJson = Path.Combine(tempRoot, "gui-home.json");
        string filesJson = Path.Combine(tempRoot, "gui-files.json");
        string largeJson = Path.Combine(tempRoot, "gui-large-10000.json");

        PreviewMetrics home = RunPreviewScene(preview, repoRoot, homeJson, "home", [], 60_000);
        PreviewMetrics files = RunPreviewScene(preview, repoRoot, filesJson, "files", [], 60_000);
        PreviewMetrics large = RunPreviewScene(preview, repoRoot, largeJson, "perf-large",
            ["--large-count", "10000"], 120_000);

        CheckPreviewHealth(home, "home", info);
        CheckPreviewHealth(files, "files", info);
        CheckPreviewHealth(large, "large_10000", info);
        if (files.Scene != "files")
            throw new InvalidOperationException("Preview metrics scene mismatch: expected files, got " + files.Scene);
        if (large.Scene != "perf-large")
            throw new InvalidOperationException("Preview metrics scene mismatch: expected perf-large, got " + large.Scene);

        const int expectedLargeRows = 10000;
        const int maxLargeVisibleRows = 256;
        const int maxLargeNodes = 3000;
        if (large.TotalRows != expectedLargeRows)
            throw new InvalidOperationException($"Large folder listing expected {expectedLargeRows} rows, got {large.TotalRows}.");
        if (!large.Virtualized)
            throw new InvalidOperationException("Large folder file window was not virtualized.");
        if (large.VisibleRows <= 0 || large.VisibleRows > maxLargeVisibleRows)
            throw new InvalidOperationException($"Large folder visible rows {large.VisibleRows} outside healthy range 1..{maxLargeVisibleRows} (virtualization regression?).");
        if (large.NodeCount <= 0 || large.NodeCount > maxLargeNodes)
            throw new InvalidOperationException($"Large folder node count {large.NodeCount} outside healthy range 1..{maxLargeNodes} (virtualization regression?).");
        if (large.ScrollSteps <= 0 || large.ScrollWindowChanges != large.ScrollSteps)
            throw new InvalidOperationException($"Large folder scroll did not move the virtual window on every step ({large.ScrollWindowChanges}/{large.ScrollSteps}).");
        if (large.ScrollMaxNodes <= 0 || large.ScrollMaxNodes > maxLargeNodes)
            throw new InvalidOperationException($"Large folder scroll max node count {large.ScrollMaxNodes} outside healthy range 1..{maxLargeNodes}.");
        if (large.ScrollMaxWindowStart <= large.ScrollMinWindowStart)
            throw new InvalidOperationException("Large folder scroll window never advanced.");

        string scope = home.MeasurementScope;
        info["gui_measurement_scope"] = scope;
        info["gui_home_first_render_ms"] = RoundMs(home.FirstRenderMs);
        info["gui_home_attach_frame_ms"] = RoundMs(home.AttachFrameMs);
        info["gui_home_frames"] = home.FrameCount;
        info["gui_files_navigation_ms"] = RoundMs(files.NavigationMs);
        info["gui_files_navigation_frame_ms"] = RoundMs(files.NavigationFrameMs);
        info["gui_files_frames"] = files.FrameCount;
        info["gui_large_10000_total_rows"] = large.TotalRows;
        info["gui_large_10000_navigation_ms"] = RoundMs(large.NavigationMs);
        info["gui_large_10000_visible_rows"] = large.VisibleRows;
        info["gui_large_10000_virtualized"] = large.Virtualized;
        info["gui_large_10000_scroll_steps"] = large.ScrollSteps;
        info["gui_large_10000_scroll_window_changes"] = large.ScrollWindowChanges;
        info["gui_large_10000_scroll_max_nodes"] = large.ScrollMaxNodes;
        info["gui_large_10000_scroll_min_window_start"] = large.ScrollMinWindowStart;
        info["gui_large_10000_scroll_max_window_start"] = large.ScrollMaxWindowStart;
        info["gui_large_10000_frames"] = large.FrameCount;

        metrics.Add(new("gui_home_first_frame_ms", RoundMs(home.FirstFrameMs), "ms", "gui",
            "Headless Preview home scene: wall time from before host attach through the initial stable frame (minimum 2 frames; includes cold JIT/theme setup)."));
        metrics.Add(new("gui_home_nodes", home.NodeCount, "nodes", "gui",
            "Element tree node count under UIRoot.RootElement for the headless home scene after the initial frame."));
        metrics.Add(new("gui_files_first_frame_ms", RoundMs(files.FirstFrameMs), "ms", "gui",
            "Headless Preview files scene (repo demo/Studio, preview panels skipped): wall time from NavigateAsync through listing-loaded and one rendered listing frame."));
        metrics.Add(new("gui_files_nodes", files.NodeCount, "nodes", "gui",
            "Element tree node count under UIRoot.RootElement for the headless files scene after the listing frame."));
        metrics.Add(new("gui_large_10000_first_frame_ms", RoundMs(large.FirstFrameMs), "ms", "gui",
            "Headless Preview perf-large scene (10,000 generated temp files, generation excluded): wall time from NavigateAsync through listing-loaded and one rendered listing frame."));
        metrics.Add(new("gui_large_10000_scroll_p50_ms", RoundMs(large.ScrollP50Ms), "ms", "gui",
            "P50 of 24 single RunFrame durations after store.ScrollFileTo jumps across the 10,000-row virtual list (reactive rebuild + software render)."));
        metrics.Add(new("gui_large_10000_scroll_p95_ms", RoundMs(large.ScrollP95Ms), "ms", "gui",
            "P95 of 24 single RunFrame durations after store.ScrollFileTo jumps across the 10,000-row virtual list (reactive rebuild + software render)."));
        metrics.Add(new("gui_large_10000_visible_rows", large.VisibleRows, "rows", "gui",
            "Virtual file-list window row count rendered for the 10,000-row perf-large scene (must stay bounded)."));
        metrics.Add(new("gui_large_10000_nodes", large.NodeCount, "nodes", "gui",
            "Element tree node count under UIRoot.RootElement for the headless 10,000-row perf-large scene after the listing frame."));
    }

    static void CheckPreviewHealth(PreviewMetrics m, string tag, Dictionary<string, object?> info)
    {
        info[$"gui_{tag}_warnings"] = m.Warnings;
        info[$"gui_{tag}_errors"] = m.Errors;
        if (m.Warnings != 0 || m.Errors != 0)
            throw new InvalidOperationException($"Preview scene '{m.Scene}' reported warnings={m.Warnings}, errors={m.Errors}.");
        if (m.NodeCount <= 0)
            throw new InvalidOperationException($"Preview scene '{m.Scene}' reported an empty element tree.");
        if (m.FirstFrameMs <= 0)
            throw new InvalidOperationException($"Preview scene '{m.Scene}' reported an invalid first-frame time {m.FirstFrameMs}.");
    }

    static PreviewMetrics RunPreviewScene(string preview, string repoRoot, string metricsPath, string scene,
        string[] extraArgs, int timeoutMs)
    {
        try
        {
            if (File.Exists(metricsPath)) File.Delete(metricsPath);
        }
        catch { }
        var psi = new ProcessStartInfo
        {
            FileName = preview,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = repoRoot,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        psi.ArgumentList.Add("--scene");
        psi.ArgumentList.Add(scene);
        psi.ArgumentList.Add("--width");
        psi.ArgumentList.Add("1440");
        psi.ArgumentList.Add("--height");
        psi.ArgumentList.Add("900");
        foreach (string arg in extraArgs) psi.ArgumentList.Add(arg);
        psi.ArgumentList.Add("--metrics");
        psi.ArgumentList.Add(metricsPath);

        var sw = Stopwatch.StartNew();
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Preview: " + preview);
        Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> errTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(timeoutMs))
        {
            try { proc.Kill(entireProcessTree: true); proc.WaitForExit(2000); } catch { }
            throw new TimeoutException($"Awaf.Preview scene '{scene}' timed out after {timeoutMs} ms.");
        }
        sw.Stop();
        string stdout = outTask.GetAwaiter().GetResult();
        string stderr = errTask.GetAwaiter().GetResult();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"Awaf.Preview scene '{scene}' exited with {proc.ExitCode} after {sw.Elapsed.TotalMilliseconds:0} ms: {stderr.Trim()} {stdout.Trim()}".Trim());
        if (!File.Exists(metricsPath))
            throw new InvalidOperationException($"Awaf.Preview scene '{scene}' did not write metrics at {metricsPath}. stdout={stdout.Trim()} stderr={stderr.Trim()}");
        PreviewMetrics? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<PreviewMetrics>(File.ReadAllText(metricsPath, Encoding.UTF8), s_previewJson);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Awaf.Preview scene '{scene}' metrics JSON parse failed: {ex.Message}");
        }
        return parsed ?? throw new InvalidOperationException($"Awaf.Preview scene '{scene}' metrics JSON was null.");
    }

    public static void RunExe(string exe, string? rgPath, string corpus, List<MeasuredMetric> metrics,
        Dictionary<string, object?> info, LedgerGuard ledger)
    {
        var file = new FileInfo(exe);
        metrics.Add(new("exe_size_bytes", file.Length, "bytes", "exe",
            "Packaged Awaf.exe file size in bytes."));
        info["exe_path"] = exe;
        info["exe_version"] = TryGetFileVersion(exe);
        info["rg_path"] = rgPath ?? "";
        info["ledger_path"] = ledger.Path;
        info["ledger_existed_before"] = ledger.ExistedBefore;

        RunCliContentSearch(exe, rgPath, corpus, metrics, info);
        RunMcpNoBroker(exe, corpus, metrics, info);
        RunMcpBroker(exe, corpus, metrics, info, ledger);
    }

    static void RunCliContentSearch(string exe, string? rgPath, string corpus,
        List<MeasuredMetric> metrics, Dictionary<string, object?> info)
    {
        var samples = new List<double>(3);
        string engine = "";
        int hits = -1;
        for (int i = 0; i < 3; i++)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetTempPath(),
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false),
            };
            psi.ArgumentList.Add("--cli");
            psi.ArgumentList.Add("--json");
            psi.ArgumentList.Add("search-content");
            psi.ArgumentList.Add("needle");
            psi.ArgumentList.Add("--root");
            psi.ArgumentList.Add(corpus);
            psi.ArgumentList.Add("--max");
            psi.ArgumentList.Add("50");
            if (rgPath is not null) psi.Environment["AWAF_RG_PATH"] = rgPath;
            else psi.Environment.Remove("AWAF_RG_PATH");

            var sw = Stopwatch.StartNew();
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start " + exe);
            Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
            Task<string> errTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(20_000))
            {
                try { proc.Kill(entireProcessTree: false); proc.WaitForExit(2000); } catch { }
                throw new TimeoutException("Awaf.exe --cli search-content timed out after 20s.");
            }
            sw.Stop();
            string stdout = outTask.GetAwaiter().GetResult();
            string stderr = errTask.GetAwaiter().GetResult();
            if (proc.ExitCode != 0)
                throw new InvalidOperationException($"Awaf.exe --cli search-content exited with {proc.ExitCode}: {stderr.Trim()}");
            using var doc = JsonDocument.Parse(stdout);
            JsonElement root = doc.RootElement;
            if (root.TryGetProperty("error", out JsonElement errEl) && errEl.ValueKind != JsonValueKind.Null)
                throw new InvalidOperationException("Awaf.exe --cli search-content returned error: " + errEl.GetString());
            engine = root.TryGetProperty("engine", out JsonElement engineEl) ? engineEl.GetString() ?? "" : "";
            hits = root.TryGetProperty("hits", out JsonElement hitsEl) && hitsEl.ValueKind == JsonValueKind.Array
                ? hitsEl.GetArrayLength()
                : -1;
            if (hits != 30)
                throw new InvalidOperationException($"Awaf.exe --cli search-content expected 30 hits, got {hits}.");
            samples.Add(sw.Elapsed.TotalMilliseconds);
        }
        metrics.Add(new("exe_cli_search_content_ms", RoundMs(Percentile(samples, 50)), "ms", "exe",
            "Median native Awaf.exe --cli --json search-content round trip over 300 generated files (includes process startup and rg sidecar resolution)."));
        info["exe_cli_content_engine"] = engine;
        info["exe_cli_content_hits"] = hits;
    }

    static void RunMcpNoBroker(string exe, string corpus, List<MeasuredMetric> metrics, Dictionary<string, object?> info)
    {
        using var session = McpSession.Start(exe, ["--mcp", "--no-broker"], psi =>
        {
            psi.Environment.Remove("AWAF_AGENT_BROKER_PIPE");
        }, Path.GetTempPath());

        var (initMs, listMs, toolCount) = session.Handshake();
        double toolCallMs = session.CallListDirectory(corpus);
        var (workingSet, privateBytes) = session.MeasureIdleMemory();
        double closeStart = session.ElapsedMs;
        session.CloseInput();
        bool exited = session.WaitForExit(5000);
        double stdinExitMs = session.ElapsedMs - closeStart;
        if (!exited)
        {
            session.TryKill();
            throw new InvalidOperationException("MCP --no-broker process did not exit after stdin EOF. stderr=" + session.Stderr);
        }

        metrics.Add(new("exe_mcp_no_broker_startup_ms", RoundMs(initMs), "ms", "exe-mcp",
            "Time from spawning Awaf.exe --mcp --no-broker until the initialize response is received."));
        metrics.Add(new("exe_mcp_no_broker_handshake_ms", RoundMs(listMs), "ms", "exe-mcp",
            "Time from spawning Awaf.exe --mcp --no-broker through initialize + tools/list responses."));
        metrics.Add(new("exe_mcp_no_broker_tool_call_ms", RoundMs(toolCallMs), "ms", "exe-mcp",
            "Incremental latency of one awaf_list_directory tools/call after handshake in --no-broker mode."));
        metrics.Add(new("exe_mcp_no_broker_idle_working_set_bytes", workingSet, "bytes", "exe-mcp",
            "Working set of the idle --mcp --no-broker process after handshake and one list_directory call."));
        metrics.Add(new("exe_mcp_no_broker_idle_private_bytes", privateBytes, "bytes", "exe-mcp",
            "Private bytes of the idle --mcp --no-broker process after handshake and one list_directory call."));
        info["exe_mcp_no_broker_tools_count"] = toolCount;
        info["exe_mcp_no_broker_exit_code"] = session.TryGetExitCode();
        info["exe_mcp_no_broker_stdin_exit_ms"] = RoundMs(stdinExitMs);
    }

    static void RunMcpBroker(string exe, string corpus, List<MeasuredMetric> metrics,
        Dictionary<string, object?> info, LedgerGuard ledger)
    {
        string processName = Path.GetFileNameWithoutExtension(exe);
        var beforeIds = new HashSet<int>();
        foreach (Process p in Process.GetProcessesByName(processName))
        {
            beforeIds.Add(p.Id);
            p.Dispose();
        }

        string pipeName = "Awaf.GateBroker." + Guid.NewGuid().ToString("N");
        Process? broker = null;
        try
        {
            using var session = McpSession.Start(exe, ["--mcp", "--idle-seconds", "2"], psi =>
            {
                psi.Environment["AWAF_AGENT_BROKER_PIPE"] = pipeName;
                psi.Environment.Remove("AWAF_MCP_NO_BROKER");
            }, Path.GetTempPath());

            var (initMs, listMs, toolCount) = session.Handshake();
            double toolCallMs = session.CallListDirectory(corpus);

            foreach (Process p in Process.GetProcessesByName(processName))
            {
                try
                {
                    if (p.Id != session.ProcessId && !beforeIds.Contains(p.Id))
                    {
                        if (broker is null) broker = p;
                        else p.Dispose();
                    }
                    else
                    {
                        p.Dispose();
                    }
                }
                catch
                {
                    p.Dispose();
                }
            }
            if (broker is null)
                throw new InvalidOperationException("No new broker Awaf process was spawned for pipe " + pipeName + "; --mcp may have fallen back to in-process serving. stderr=" + session.Stderr);

            Thread.Sleep(100);
            ledger.RefreshObservation();

            double closeStart = session.ElapsedMs;
            session.CloseInput();
            bool clientExited = session.WaitForExit(5000);
            double clientExitMs = session.ElapsedMs - closeStart;
            if (!clientExited)
            {
                session.TryKill();
                throw new InvalidOperationException("MCP proxy process did not exit after stdin EOF. stderr=" + session.Stderr);
            }

            bool brokerExited = broker.WaitForExit(15_000);
            double brokerExitMs = session.ElapsedMs - closeStart;
            if (!brokerExited)
            {
                try { broker.Kill(entireProcessTree: false); broker.WaitForExit(1000); } catch { }
                throw new InvalidOperationException("Agent broker process did not exit within 15s after --idle-seconds 2.");
            }

            ledger.RefreshObservation();
            metrics.Add(new("exe_mcp_broker_startup_ms", RoundMs(initMs), "ms", "exe-broker",
                "Time from spawning Awaf.exe --mcp through broker connection until the initialize response is received."));
            metrics.Add(new("exe_mcp_broker_handshake_ms", RoundMs(listMs), "ms", "exe-broker",
                "Time from spawning Awaf.exe --mcp through initialize + tools/list responses via the isolated agent broker pipe."));
            metrics.Add(new("exe_mcp_broker_tool_call_ms", RoundMs(toolCallMs), "ms", "exe-broker",
                "Incremental latency of one awaf_list_directory tools/call through the resident broker."));
            metrics.Add(new("exe_broker_idle_exit_ms", RoundMs(brokerExitMs), "ms", "exe-broker",
                "Time from closing the MCP proxy stdin until the spawned --agent-broker process exits with --idle-seconds 2."));
            info["exe_mcp_broker_pid"] = broker.Id;
            info["exe_mcp_broker_pipe"] = pipeName;
            info["exe_mcp_broker_tools_count"] = toolCount;
            info["exe_mcp_broker_client_exit_ms"] = RoundMs(clientExitMs);
            info["exe_mcp_broker_exited"] = true;
            info["ledger_record_added"] = ledger.HasNewContent;
        }
        finally
        {
            if (broker is not null)
            {
                try
                {
                    if (!broker.HasExited)
                    {
                        broker.Kill(entireProcessTree: false);
                        broker.WaitForExit(1000);
                    }
                }
                catch { }
                broker.Dispose();
            }
        }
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
        string[] cjkNames = ["年度总结", "财务报表", "预算报告", "客户名单", "项目计划", "产品说明"];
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

    static string TryGetFileVersion(string exe)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            return info.FileVersion ?? info.ProductVersion ?? "";
        }
        catch
        {
            return "";
        }
    }

    internal static double RoundMs(double value) => Math.Round(value, 3, MidpointRounding.AwayFromZero);

    static double Percentile(List<double> samples, double percentile)
    {
        if (samples.Count == 0) throw new InvalidOperationException("No samples were collected.");
        var sorted = new List<double>(samples);
        sorted.Sort();
        int index = (int)Math.Ceiling(percentile / 100.0 * sorted.Count) - 1;
        index = Math.Clamp(index, 0, sorted.Count - 1);
        return sorted[index];
    }

    sealed class McpSession : IDisposable
    {
        readonly Process _process;
        readonly StreamReader _reader;
        readonly StreamWriter _writer;
        readonly StringBuilder _stderr = new();
        readonly object _stderrLock = new();
        readonly Stopwatch _stopwatch = new();
        bool _inputClosed;

        public int ProcessId => _process.Id;
        public double ElapsedMs => _stopwatch.Elapsed.TotalMilliseconds;
        public string Stderr
        {
            get
            {
                lock (_stderrLock) return _stderr.ToString();
            }
        }

        McpSession(ProcessStartInfo psi)
        {
            _stopwatch.Start();
            _process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start " + psi.FileName);
            _process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is null) return;
                lock (_stderrLock)
                {
                    if (_stderr.Length < 8192) _stderr.AppendLine(e.Data);
                }
            };
            _process.BeginErrorReadLine();
            _reader = _process.StandardOutput;
            _writer = new StreamWriter(_process.StandardInput.BaseStream, new UTF8Encoding(false), 4096, leaveOpen: false)
            {
                AutoFlush = true,
                NewLine = "\n",
            };
        }

        public static McpSession Start(string exe, string[] args, Action<ProcessStartInfo> configure, string workingDirectory)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = workingDirectory,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false),
            };
            foreach (string arg in args) psi.ArgumentList.Add(arg);
            configure(psi);
            return new McpSession(psi);
        }

        public (double InitMs, double ListMs, int ToolCount) Handshake()
        {
            using (var init = Request(1, "initialize", new
            {
                protocolVersion = LocalMcpServer.DefaultProtocolVersion,
                capabilities = new Dictionary<string, object?>(),
                clientInfo = new { name = "awaf-perf-gate", version = "0.18.0" },
            }))
            {
                if (!init.RootElement.TryGetProperty("result", out _))
                    throw new InvalidOperationException("MCP initialize response had no result.");
            }
            double initMs = ElapsedMs;
            _writer.WriteLine("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
            using var list = Request(2, "tools/list", new Dictionary<string, object?>());
            double listMs = ElapsedMs;
            int toolCount = list.RootElement.GetProperty("result").GetProperty("tools").GetArrayLength();
            if (toolCount <= 0)
                throw new InvalidOperationException("MCP tools/list returned no tools.");
            return (initMs, listMs, toolCount);
        }

        public double CallListDirectory(string corpus)
        {
            double start = ElapsedMs;
            using var resp = Request(3, "tools/call", new
            {
                name = "awaf_list_directory",
                arguments = new { path = corpus, limit = 50 },
            });
            double elapsed = ElapsedMs - start;
            if (!resp.RootElement.TryGetProperty("result", out JsonElement result))
                throw new InvalidOperationException("MCP tools/call response had no result.");
            if (result.TryGetProperty("isError", out JsonElement isError) && isError.ValueKind == JsonValueKind.True)
                throw new InvalidOperationException("MCP awaf_list_directory returned isError: " + result);
            if (!result.TryGetProperty("content", out JsonElement content) || content.ValueKind != JsonValueKind.Array || content.GetArrayLength() == 0)
                throw new InvalidOperationException("MCP awaf_list_directory returned empty content.");
            return elapsed;
        }

        public (long WorkingSet, long PrivateBytes) MeasureIdleMemory()
        {
            Thread.Sleep(250);
            _process.Refresh();
            return (_process.WorkingSet64, _process.PrivateMemorySize64);
        }

        public void CloseInput()
        {
            if (_inputClosed) return;
            _inputClosed = true;
            try { _writer.Dispose(); } catch { }
            try { _process.StandardInput.Close(); } catch { }
        }

        public bool WaitForExit(int timeoutMs)
        {
            try { return _process.WaitForExit(timeoutMs); }
            catch { return false; }
        }

        public int? TryGetExitCode()
        {
            try { return _process.HasExited ? _process.ExitCode : null; }
            catch { return null; }
        }

        public void TryKill()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: false);
                    _process.WaitForExit(2000);
                }
            }
            catch { }
        }

        JsonDocument Request(int id, string method, object? parameters, int timeoutMs = 15_000)
        {
            var message = new Dictionary<string, object?>
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = method,
            };
            if (parameters is not null) message["params"] = parameters;
            _writer.WriteLine(JsonSerializer.Serialize(message));
            for (int skip = 0; skip < 10; skip++)
            {
                string? line = ReadLineWithTimeout(timeoutMs).GetAwaiter().GetResult();
                if (line is null)
                    throw new InvalidOperationException($"MCP server exited before responding to {method} (exit={TryGetExitCode()}, stderr={Stderr}).");
                if (string.IsNullOrWhiteSpace(line)) continue;
                JsonDocument doc;
                try { doc = JsonDocument.Parse(line); }
                catch (JsonException) { continue; }
                if (doc.RootElement.TryGetProperty("id", out JsonElement idEl) &&
                    idEl.ValueKind == JsonValueKind.Number &&
                    idEl.TryGetInt32(out int responseId) &&
                    responseId == id)
                {
                    if (doc.RootElement.TryGetProperty("error", out JsonElement errEl))
                    {
                        string errorText = errEl.ToString();
                        doc.Dispose();
                        throw new InvalidOperationException($"MCP error for {method}: {errorText}");
                    }
                    return doc;
                }
                doc.Dispose();
            }
            throw new InvalidOperationException("No matching MCP response for " + method + ". stderr=" + Stderr);
        }

        async Task<string?> ReadLineWithTimeout(int timeoutMs)
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            try
            {
                return await _reader.ReadLineAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"Timed out after {timeoutMs} ms waiting for an MCP response. stderr={Stderr}");
            }
        }

        public void Dispose()
        {
            CloseInput();
            try
            {
                if (!_process.HasExited && !_process.WaitForExit(500))
                {
                    TryKill();
                }
            }
            catch { }
            try { _reader.Dispose(); } catch { }
            try { _process.Dispose(); } catch { }
        }
    }
}
