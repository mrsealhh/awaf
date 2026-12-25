using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Awaf.Core;

/// <summary>Result of resolving a ripgrep executable (path or diagnostics).</summary>
public sealed record RipgrepResolution(string? Path, string Source, IReadOnlyList<string> Diagnostics)
{
    public bool Found => !string.IsNullOrEmpty(Path);
}

/// <summary>
/// Ripgrep-backed content search engine. Uses rg only as a streaming candidate finder and post-filters every
/// candidate through the same decoding, smart-filter, snippet and scoring logic as
/// <see cref="ContentSearchService"/>, so results stay compatible with the managed scanner. When rg is missing
/// or cannot be launched, searches transparently fall back to <see cref="ContentSearchService"/>.
/// </summary>
public static class RipgrepSearchService
{
    public const string EngineName = "rg";
    public const string ScanEngineName = "scan";

    /// <summary>Optional test/integration seam returning an rg path (or a bogus path to force fallback).</summary>
    public static Func<string?>? PathResolver { get; set; }

    sealed class RipgrepLaunchException : Exception
    {
        public RipgrepLaunchException(string message, Exception inner) : base(message, inner) { }
    }

    sealed class QueryPlan
    {
        public string RawQuery { get; init; } = "";
        public string[] Terms { get; set; } = [];
        public string FilterSummary { get; set; } = "";
        public SearchQuery Parsed { get; set; } = SearchQuery.Empty;
        public Regex? Regex { get; set; }
        public bool RegexMode { get; init; }
        public bool FixedMode { get; init; }
        public bool CaseSensitive { get; init; }
        public List<string> Warnings { get; } = [];
    }

    sealed class RootWork
    {
        public RootWork(string root) { Root = root; }
        public string Root { get; }
        public string? Error { get; set; }
        public int Hits { get; set; }
        public int FilesScanned { get; set; }
        public int SkippedLargeFiles { get; set; }
        public HashSet<string> Directories { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    static string TimeoutError(int timeoutMs) => $"内容搜索超时（{timeoutMs} ms），已终止。";

    // ---- Executable resolution ----------------------------------------------------------------------

    /// <summary>Resolves ripgrep using the standard lookup order and returns the resolved path when found.</summary>
    public static bool TryResolvePath(out string path)
    {
        RipgrepResolution resolution = ResolvePath();
        path = resolution.Path ?? "";
        return resolution.Found;
    }

    /// <summary>Resolves ripgrep with an optional explicit override (diagnostics available via <see cref="ResolvePath"/>).</summary>
    public static bool TryResolvePath(out string path, string? explicitPath)
    {
        RipgrepResolution resolution = ResolvePath(explicitPath);
        path = resolution.Path ?? "";
        return resolution.Found;
    }

    /// <summary>
    /// Resolves rg in this order: explicit override, <see cref="PathResolver"/>, <c>AWAF_RG_PATH</c>,
    /// <c>rg.exe</c> beside the app, <c>tools\rg.exe</c> beside the app, then <c>PATH</c>. Explicit overrides
    /// are authoritative: if they point at a missing file resolution fails instead of silently using another rg.
    /// </summary>
    public static RipgrepResolution ResolvePath(string? explicitPath = null)
    {
        var diagnostics = new List<string>();
        string? overrideValue = !string.IsNullOrWhiteSpace(explicitPath) ? explicitPath : PathResolver?.Invoke();
        if (!string.IsNullOrWhiteSpace(overrideValue))
        {
            string source = !string.IsNullOrWhiteSpace(explicitPath) ? "explicit" : "resolver";
            string? resolved = ResolveCandidate(overrideValue, diagnostics);
            if (resolved is not null) return new RipgrepResolution(resolved, source, diagnostics);
            diagnostics.Add($"已指定 ripgrep 路径但找不到可执行文件：{overrideValue.Trim()}");
            return new RipgrepResolution(null, source, diagnostics);
        }

        string? envValue = Environment.GetEnvironmentVariable("AWAF_RG_PATH");
        if (!string.IsNullOrWhiteSpace(envValue))
        {
            string? resolved = ResolveCandidate(envValue, diagnostics);
            if (resolved is not null) return new RipgrepResolution(resolved, "env", diagnostics);
            diagnostics.Add($"环境变量 AWAF_RG_PATH 指向的 ripgrep 不存在：{envValue.Trim()}");
            return new RipgrepResolution(null, "env", diagnostics);
        }

        string baseDir = AppContext.BaseDirectory;
        foreach (string candidate in AppDirCandidates(baseDir))
        {
            if (IsExecutableFile(candidate))
                return new RipgrepResolution(Path.GetFullPath(candidate), "appdir", diagnostics);
            diagnostics.Add($"未找到：{candidate}");
        }

        string? exeDir = null;
        try { exeDir = Path.GetDirectoryName(Environment.ProcessPath ?? ""); } catch { }
        if (!string.IsNullOrEmpty(exeDir) && !string.Equals(exeDir, baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            foreach (string candidate in AppDirCandidates(exeDir))
            {
                if (IsExecutableFile(candidate))
                    return new RipgrepResolution(Path.GetFullPath(candidate), "appdir", diagnostics);
                diagnostics.Add($"未找到：{candidate}");
            }
        }

        string rgName = OperatingSystem.IsWindows() ? "rg.exe" : "rg";
        string? resolvedOnPath = FindOnPath(rgName);
        if (resolvedOnPath is not null)
            return new RipgrepResolution(resolvedOnPath, "path", diagnostics);

        diagnostics.Add($"未在应用目录或 PATH 中找到 {rgName}。");
        return new RipgrepResolution(null, "none", diagnostics);
    }

    static IEnumerable<string> AppDirCandidates(string baseDir)
    {
        string rgName = OperatingSystem.IsWindows() ? "rg.exe" : "rg";
        yield return Path.Combine(baseDir, rgName);
        yield return Path.Combine(baseDir, "tools", rgName);
    }

    static string? ResolveCandidate(string candidate, List<string> diagnostics)
    {
        string trimmed = candidate.Trim().Trim('"');
        if (trimmed.Length == 0) return null;
        bool hasSeparator = trimmed.Contains(Path.DirectorySeparatorChar) || trimmed.Contains(Path.AltDirectorySeparatorChar)
            || (Path.DirectorySeparatorChar != '/' && trimmed.Contains('/'));
        if (!hasSeparator && !Path.IsPathRooted(trimmed))
        {
            string? onPath = FindOnPath(trimmed);
            if (onPath is not null) return onPath;
            if (OperatingSystem.IsWindows() && !trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                onPath = FindOnPath(trimmed + ".exe");
                if (onPath is not null) return onPath;
            }
            return null;
        }
        try
        {
            string full = Path.GetFullPath(trimmed);
            if (IsExecutableFile(full)) return full;
            diagnostics.Add($"未找到：{full}");
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            diagnostics.Add($"rg 路径无效：{trimmed}（{ex.Message}）");
        }
        return null;
    }

    static string? FindOnPath(string fileName)
    {
        string? pathVar = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathVar)) return null;
        foreach (string rawSegment in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string segment = rawSegment.Trim().Trim('"').Trim();
            if (segment.Length == 0) continue;
            try
            {
                string candidate = Path.Combine(segment, fileName);
                if (IsExecutableFile(candidate)) return Path.GetFullPath(candidate);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // Malformed PATH entries are ignored; lookup continues.
            }
        }
        return null;
    }

    static bool IsExecutableFile(string path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) && File.Exists(path) && !Directory.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    // ---- Public search surface ----------------------------------------------------------------------

    public static ContentSearchOutcome Search(
        string root,
        string? query,
        ContentSearchOptions? options = null,
        IProgress<ContentSearchProgress>? progress = null,
        CancellationToken ct = default) =>
        Search([root], query, options, progress, rgPath: null, ct);

    public static ContentSearchOutcome Search(
        IReadOnlyList<string> roots,
        string? query,
        ContentSearchOptions? options = null,
        IProgress<ContentSearchProgress>? progress = null,
        CancellationToken ct = default) =>
        Search(roots, query, options, progress, rgPath: null, ct);

    /// <summary>Searches with an extra explicit rg path override (for diagnostics/tests).</summary>
    /// <summary>Convenience entry point reading query, roots and cancellation from <paramref name="options"/>.</summary>
    public static ContentSearchOutcome Search(ContentSearchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return Search(
            options.Roots ?? [],
            options.Query,
            options,
            progress: null,
            options.RipgrepPath,
            options.CancellationToken);
    }

    public static ContentSearchOutcome Search(
        IReadOnlyList<string> roots,
        string? query,
        ContentSearchOptions? options,
        IProgress<ContentSearchProgress>? progress,
        string? rgPath,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(roots);
        options ??= new ContentSearchOptions();
        var sw = Stopwatch.StartNew();
        string rawQuery = query ?? "";
        int maxResults = Math.Clamp(options.MaxResults, 1, 1000);
        QueryPlan plan = PrepareQuery(rawQuery, options, sw.Elapsed, out ContentSearchOutcome? errorOutcome);
        if (errorOutcome is not null) return errorOutcome;

        if (roots.Count == 0)
        {
            return new ContentSearchOutcome(
                rawQuery, plan.Terms, plan.FilterSummary, [], [], 0, 0, 0, false, sw.Elapsed,
                plan.Warnings.ToArray(), ContentSearchService.NoRootsError) { Engine = ScanEngineName };
        }

        RipgrepResolution resolution = ResolvePath(rgPath ?? options.RipgrepPath);
        if (resolution.Path is null)
            return Fallback(roots, rawQuery, plan, options, progress, sw, ct);

        try
        {
            return SearchWithRipgrep(roots, plan, options, resolution.Path, maxResults, progress, sw, ct)
                .GetAwaiter().GetResult();
        }
        catch (RipgrepLaunchException)
        {
            return Fallback(roots, rawQuery, plan, options, progress, sw, ct);
        }
    }

    static QueryPlan PrepareQuery(string rawQuery, ContentSearchOptions options, TimeSpan elapsed, out ContentSearchOutcome? error)
    {
        bool fixedMode = options.FixedStrings;
        var plan = new QueryPlan
        {
            RawQuery = rawQuery,
            RegexMode = options.Regex && !fixedMode,
            FixedMode = fixedMode,
            CaseSensitive = options.CaseSensitive,
        };
        error = null;
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            plan.Terms = [];
            error = new ContentSearchOutcome(rawQuery, [], "", [], [], 0, 0, 0, false, elapsed, [], ContentSearchService.EmptyQueryError)
            {
                Engine = ScanEngineName,
            };
            return plan;
        }

        if (fixedMode)
        {
            plan.Terms = [rawQuery];
            plan.Parsed = SearchQuery.Empty;
            plan.FilterSummary = "";
            return plan;
        }

        if (plan.RegexMode)
        {
            try
            {
                plan.Regex = new Regex(
                    rawQuery,
                    (options.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant,
                    TimeSpan.FromSeconds(5));
            }
            catch (ArgumentException ex)
            {
                plan.Terms = [];
                error = new ContentSearchOutcome(rawQuery, [], "", [], [], 0, 0, 0, false, elapsed, [], "正则表达式无效：" + ex.Message)
                {
                    Engine = ScanEngineName,
                };
                return plan;
            }
            plan.Terms = [rawQuery];
            plan.Parsed = SearchQuery.Empty;
            plan.FilterSummary = "";
            return plan;
        }

        string parseError;
        bool ok = options.Now is { } now
            ? SearchQuery.TryParse(rawQuery, now, out SearchQuery parsed, out parseError)
            : SearchQuery.TryParse(rawQuery, out parsed, out parseError);
        plan.Parsed = parsed;
        if (!ok)
        {
            plan.Terms = [];
            error = new ContentSearchOutcome(rawQuery, [], "", [], [], 0, 0, 0, false, elapsed, [], parseError)
            {
                Engine = ScanEngineName,
            };
            return plan;
        }

        plan.Terms = parsed.Terms.ToArray();
        plan.FilterSummary = parsed.HasFilters ? parsed.FilterSummary : "";
        plan.Warnings.AddRange(parsed.Warnings);
        if (plan.Terms.Length == 0)
        {
            error = new ContentSearchOutcome(
                rawQuery, plan.Terms, plan.FilterSummary, [], [], 0, 0, 0, false, elapsed,
                [.. parsed.Warnings], ContentSearchService.NoContentTermsError) { Engine = ScanEngineName };
        }
        return plan;
    }

    static ContentSearchOutcome Fallback(
        IReadOnlyList<string> roots,
        string rawQuery,
        QueryPlan plan,
        ContentSearchOptions options,
        IProgress<ContentSearchProgress>? progress,
        Stopwatch sw,
        CancellationToken ct)
    {
        CancellationTokenSource? timeoutCts = null;
        try
        {
            CancellationToken token = ct;
            if (options.TimeoutMs > 0)
            {
                timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(options.TimeoutMs);
                token = timeoutCts.Token;
            }
            ContentSearchOutcome outcome = ContentSearchService.Search(roots, rawQuery, options, progress, token);
            return outcome with { Engine = ScanEngineName };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && timeoutCts is not null && timeoutCts.IsCancellationRequested)
        {
            return new ContentSearchOutcome(
                rawQuery, plan.Terms, plan.FilterSummary, [], [], 0, 0, 0, false, sw.Elapsed,
                plan.Warnings.ToArray(), TimeoutError(options.TimeoutMs)) { Engine = ScanEngineName };
        }
        finally
        {
            timeoutCts?.Dispose();
        }
    }

    // ---- Ripgrep execution --------------------------------------------------------------------------

    static async Task<ContentSearchOutcome> SearchWithRipgrep(
        IReadOnlyList<string> roots,
        QueryPlan plan,
        ContentSearchOptions options,
        string rgPath,
        int maxResults,
        IProgress<ContentSearchProgress>? progress,
        Stopwatch sw,
        CancellationToken ct)
    {
        string rawQuery = plan.RawQuery;
        var warnings = new List<string>();
        int maxWarnings = Math.Max(1, options.MaxWarnings);
        foreach (string warning in plan.Warnings)
            if (warnings.Count < maxWarnings && !warnings.Contains(warning, StringComparer.Ordinal)) warnings.Add(warning);
        var warningLock = new object();

        void AddWarning(string message)
        {
            lock (warningLock)
            {
                if (warnings.Contains(message, StringComparer.Ordinal)) return;
                if (warnings.Count >= maxWarnings)
                {
                    const string more = "还有更多警告未显示。";
                    if (!warnings.Contains(more, StringComparer.Ordinal)) warnings.Add(more);
                    return;
                }
                warnings.Add(message);
            }
        }

        bool includeHidden = options.IncludeHidden;
        int snippetLength = Math.Clamp(options.SnippetLength, 20, 1000);
        long configuredMaxFileBytes = options.MaxFileSizeBytes is > 0 ? options.MaxFileSizeBytes.Value : options.MaxFileBytes;
        long maxFileBytes = configuredMaxFileBytes > 0 ? configuredMaxFileBytes : long.MaxValue;
        long maxScanBytes = options.MaxScanBytesPerFile > 0 ? options.MaxScanBytesPerFile : maxFileBytes;
        int timeoutMs = options.TimeoutMs;

        var hits = new List<ContentSearchHit>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rootWorks = new List<RootWork>();
        int scannedFiles = 0;
        long scannedBytes = 0;
        int skippedLargeFiles = 0;
        bool truncated = false;
        bool capReached = false;
        bool timedOut = false;
        bool stoppedEarly = false;
        string? fatalError = null;
        long lastProgressTicks = 0;

        void ReportProgress(string currentPath)
        {
            if (progress is null) return;
            long now = Stopwatch.GetTimestamp();
            long last = Interlocked.Read(ref lastProgressTicks);
            if (now - last < Stopwatch.Frequency / 10) return;
            if (Interlocked.CompareExchange(ref lastProgressTicks, now, last) != last) return;
            try
            {
                int dirs = 0;
                foreach (RootWork work in rootWorks) dirs += work.Directories.Count;
                progress.Report(new ContentSearchProgress(scannedFiles, dirs, hits.Count, currentPath));
            }
            catch
            {
                // Progress callbacks are best effort and must never break the search.
            }
        }

        bool ProcessCandidate(string root, RootWork work, string candidatePath)
        {
            FileEntry entry;
            try
            {
                entry = DirectoryLister.FromPath(candidatePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException)
            {
                AddWarning("无法访问文件：" + candidatePath + "（" + ex.Message + "）");
                return false;
            }
            if (entry.IsDirectory || entry.IsReparsePoint) return false;
            if (!includeHidden && (entry.IsHidden || entry.IsSystem)) return false;
            if (!ContentSearchService.IsCandidate(entry)) return false;
            if (entry.Size <= 0) return false;
            if (entry.Size > maxFileBytes)
            {
                skippedLargeFiles++;
                work.SkippedLargeFiles++;
                return false;
            }
            string relativeFolder = RelativeFolder(root, entry.Path);
            if (!plan.FixedMode && !plan.RegexMode && !plan.Parsed.Matches(entry)) return false;
            if (!ContentSearchService.MatchesGlobs(entry, relativeFolder, options.Globs)) return false;

            long scanLimit = Math.Min(maxScanBytes, maxFileBytes);
            int readCap = (int)Math.Min(entry.Size, Math.Min(scanLimit, int.MaxValue));
            if (readCap <= 0) return false;
            byte[] buffer = new byte[readCap];
            int read = 0;
            try
            {
                using var stream = new FileStream(
                    entry.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                    64 * 1024, FileOptions.SequentialScan);
                while (read < readCap)
                {
                    ct.ThrowIfCancellationRequested();
                    int n = stream.Read(buffer, read, readCap - read);
                    if (n <= 0) break;
                    read += n;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
            {
                AddWarning("无法读取文件：" + entry.Path + "（" + ex.Message + "）");
                return false;
            }
            if (read <= 0) return false;
            scannedBytes += read;
            if (!ContentSearchService.TryDecodeText(buffer, read, entry.Name, out string text) || text.Length == 0) return false;
            scannedFiles++;
            work.FilesScanned++;

            int matchIndex;
            int matchLength;
            string matchedTerm;
            string matchDisplay;
            if (plan.Regex is not null)
            {
                Match match;
                try { match = plan.Regex.Match(text); }
                catch (RegexMatchTimeoutException) { return false; }
                if (!match.Success) return false;
                matchIndex = match.Index;
                matchLength = Math.Max(1, Math.Min(match.Length, text.Length - matchIndex));
                matchedTerm = rawQuery;
                matchDisplay = text.Substring(matchIndex, matchLength);
            }
            else
            {
                if (!ContentSearchService.TryFindTerms(text, plan.Terms, options.CaseSensitive, out matchIndex, out int termIndex))
                    return false;
                matchedTerm = plan.Terms[termIndex];
                matchLength = Math.Min(matchedTerm.Length, text.Length - matchIndex);
                matchDisplay = text.Substring(matchIndex, Math.Min(matchLength, text.Length - matchIndex));
            }

            if (hits.Count >= maxResults)
            {
                truncated = true;
                return false;
            }

            ContentSearchService.ComputeLineAndColumn(text, matchIndex, out int lineNumber, out int lineStart, out int lineEnd);
            ContentSearchService.ExtractContextLines(text, lineStart, lineEnd, options.ContextLines, out string[] contextBefore, out string[] contextAfter);
            int column = matchIndex - lineStart + 1;
            int trimmedStart = lineStart;
            int trimmedEnd = lineEnd;
            while (trimmedStart < lineEnd && char.IsWhiteSpace(text[trimmedStart])) trimmedStart++;
            while (trimmedEnd > trimmedStart && char.IsWhiteSpace(text[trimmedEnd - 1])) trimmedEnd--;
            ContentSearchService.BuildSnippet(
                text, trimmedStart, trimmedEnd, matchIndex, matchLength, snippetLength,
                out string snippet, out int snippetMatchStart, out int snippetMatchLength);

            int nameHits = 0;
            if (plan.Regex is not null)
            {
                if (entry.Name.IndexOf(matchDisplay, StringComparison.OrdinalIgnoreCase) >= 0) nameHits = 1;
            }
            else
            {
                StringComparison comparison = options.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                foreach (string term in plan.Terms)
                    if (entry.Name.IndexOf(term, comparison) >= 0) nameHits++;
            }
            int score = nameHits > 0 ? 0 : lineNumber == 1 ? 1 : 2;

            hits.Add(new ContentSearchHit(
                entry, root, relativeFolder, lineNumber, column,
                snippet, snippetMatchStart, snippetMatchLength, matchedTerm, score)
            {
                ContextBefore = contextBefore,
                ContextAfter = contextAfter,
            });
            work.Hits++;
            work.Directories.Add(relativeFolder);
            ReportProgress(entry.Path);
            return true;
        }

        bool rgStarted = false;
        foreach (string? rawRoot in roots)
        {
            ct.ThrowIfCancellationRequested();
            string raw = rawRoot ?? "";
            if (string.IsNullOrWhiteSpace(raw))
            {
                rootWorks.Add(new RootWork(raw) { Error = "搜索根目录路径为空。" });
                continue;
            }

            string fullRoot;
            try { fullRoot = PathUtil.NormalizeOrThrow(raw); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                rootWorks.Add(new RootWork(raw) { Error = "路径格式无效：" + ex.Message });
                continue;
            }

            var work = new RootWork(fullRoot);
            rootWorks.Add(work);
            if (!Directory.Exists(fullRoot))
            {
                work.Error = "搜索位置不存在或已被移动。";
                continue;
            }
            work.Directories.Add("");
            if (stoppedEarly || capReached || timedOut || fatalError is not null) continue;

            if (timeoutMs > 0 && sw.Elapsed.TotalMilliseconds >= timeoutMs)
            {
                timedOut = true;
                stoppedEarly = true;
                continue;
            }

            ProcessStartInfo psi = BuildStartInfo(rgPath, fullRoot, plan, options, maxFileBytes);
            using var process = new Process { StartInfo = psi };
            try
            {
                if (!process.Start())
                    throw new RipgrepLaunchException("无法启动 ripgrep 进程。", new InvalidOperationException("Process.Start returned false."));
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                if (!rgStarted)
                    throw new RipgrepLaunchException(ex.Message, ex);
                work.Error = "无法启动 ripgrep：" + ex.Message;
                AddWarning("无法启动 ripgrep：" + ex.Message);
                stoppedEarly = true;
                continue;
            }
            rgStarted = true;

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (timeoutMs > 0)
            {
                int remaining = (int)Math.Max(1, timeoutMs - sw.Elapsed.TotalMilliseconds);
                linked.CancelAfter(remaining);
            }
            using var registration = linked.Token.Register(() => TryKill(process));
            Task<string> stderrTask = ReadBoundedAsync(process.StandardError);
            bool killForCap = false;

            try
            {
                while (true)
                {
                    string? line;
                    try
                    {
                        line = await process.StandardOutput.ReadLineAsync(linked.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) { break; }
                    catch (IOException) { break; }
                    if (line is null) break;
                    if (!TryGetMatchPath(line, out string? candidatePath) || string.IsNullOrEmpty(candidatePath)) continue;
                    string fullCandidate = ResolveCandidatePath(candidatePath, fullRoot);
                    if (!seenPaths.Add(fullCandidate)) continue;
                    if (ProcessCandidate(fullRoot, work, fullCandidate))
                    {
                        if (hits.Count >= maxResults)
                        {
                            truncated = true;
                            capReached = true;
                            killForCap = true;
                            break;
                        }
                    }
                }
            }
            finally
            {
                // Always make sure a cancelled/over-cap process is stopped before leaving this root.
                if (killForCap || linked.IsCancellationRequested) TryKill(process);
            }

            bool normalExit = false;
            if (!killForCap && !linked.IsCancellationRequested)
            {
                try
                {
                    await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
                    normalExit = true;
                }
                catch (OperationCanceledException) { }
                catch (InvalidOperationException) { }
            }
            if (!normalExit)
            {
                TryKill(process);
                await WaitForExitQuietAsync(process).ConfigureAwait(false);
            }

            if (ct.IsCancellationRequested)
            {
                _ = await SafeStderrAsync(stderrTask).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
            }

            string stderrText = await SafeStderrAsync(stderrTask).ConfigureAwait(false);
            if (killForCap)
            {
                stoppedEarly = true;
                continue;
            }
            if (!normalExit && linked.IsCancellationRequested)
            {
                timedOut = true;
                stoppedEarly = true;
                continue;
            }

            int exitCode = 0;
            try { exitCode = process.ExitCode; }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException) { exitCode = -1; }
            if (exitCode is 0 or 1)
            {
                string warningText = CleanStderr(stderrText);
                if (warningText.Length > 0) AddWarning("ripgrep 警告：" + warningText);
            }
            else
            {
                string detail = CleanStderr(stderrText);
                if (detail.Length == 0) detail = $"ripgrep 退出码 {exitCode}";
                if (detail.Length > 300) detail = detail[..300] + "…";
                fatalError = "内容搜索失败：" + detail;
                stoppedEarly = true;
            }
        }

        if (skippedLargeFiles > 0)
            AddWarning($"已跳过 {skippedLargeFiles} 个超过大小上限（{maxFileBytes} 字节）的文件。");
        if (capReached)
            AddWarning($"已达到结果数量上限（{maxResults}），其余文件未扫描。");

        sw.Stop();
        hits.Sort(ContentSearchService.CompareHits);

        var rootStatuses = new List<ContentSearchRootStatus>(rootWorks.Count);
        int directoriesScanned = 0;
        bool anySucceeded = false;
        foreach (RootWork work in rootWorks)
        {
            if (work.Error is null) anySucceeded = true;
            directoriesScanned += work.Directories.Count;
            rootStatuses.Add(new ContentSearchRootStatus(
                work.Root,
                work.Directories.Count > 0 || work.Error is null,
                work.Hits,
                work.Directories.Count,
                work.FilesScanned,
                truncated && work.Error is null,
                work.Error));
        }

        string? error = fatalError;
        if (error is null && timedOut) error = TimeoutError(timeoutMs);
        if (error is null && !anySucceeded && rootStatuses.Count > 0) error = ContentSearchService.AllRootsUnavailableError;

        return new ContentSearchOutcome(
            rawQuery,
            plan.Terms,
            plan.FilterSummary,
            hits.ToArray(),
            rootStatuses,
            scannedFiles,
            scannedBytes,
            directoriesScanned,
            truncated,
            sw.Elapsed,
            warnings.ToArray(),
            error) { Engine = EngineName };
    }

    static ProcessStartInfo BuildStartInfo(string rgPath, string root, QueryPlan plan, ContentSearchOptions options, long maxFileBytes)
    {
        var psi = new ProcessStartInfo(rgPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Directory.Exists(root) ? root : Path.GetTempPath(),
        };

        psi.ArgumentList.Add("--json");
        psi.ArgumentList.Add("--no-config");
        psi.ArgumentList.Add("--color=never");
        psi.ArgumentList.Add("--no-ignore");
        psi.ArgumentList.Add("--line-number");
        psi.ArgumentList.Add("--column");

        int threads = Math.Clamp(options.Parallelism > 0 ? options.Parallelism : 2, 1, 4);
        psi.ArgumentList.Add("--threads");
        psi.ArgumentList.Add(threads.ToString(CultureInfo.InvariantCulture));

        if (options.IncludeHidden) psi.ArgumentList.Add("--hidden");
        if (maxFileBytes > 0 && maxFileBytes < long.MaxValue)
        {
            psi.ArgumentList.Add("--max-filesize");
            psi.ArgumentList.Add(maxFileBytes.ToString(CultureInfo.InvariantCulture));
        }
        if (!options.CaseSensitive) psi.ArgumentList.Add("-i");
        else psi.ArgumentList.Add("-s");

        if (plan.RegexMode)
        {
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(plan.RawQuery);
        }
        else
        {
            psi.ArgumentList.Add("-F");
            string prefilter = plan.Terms.Length == 0 ? plan.RawQuery : plan.Terms[0];
            foreach (string term in plan.Terms)
                if (term.Length > prefilter.Length) prefilter = term;
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(prefilter);

            if (!options.CaseSensitive && !plan.FixedMode && plan.Parsed.Extensions.Count > 0)
            {
                foreach (string ext in plan.Parsed.Extensions)
                {
                    psi.ArgumentList.Add("--iglob");
                    psi.ArgumentList.Add("*" + ext);
                }
            }
        }

        if (options.Globs is not null)
        {
            foreach (string? rawGlob in options.Globs)
            {
                if (string.IsNullOrWhiteSpace(rawGlob)) continue;
                psi.ArgumentList.Add("--glob");
                psi.ArgumentList.Add(rawGlob.Trim());
            }
        }

        psi.ArgumentList.Add("--");
        psi.ArgumentList.Add(root);
        return psi;
    }

    static string RelativeFolder(string root, string filePath)
    {
        try
        {
            string relative = Path.GetRelativePath(root, filePath);
            if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)) return "";
            string? folder = Path.GetDirectoryName(relative);
            return string.IsNullOrEmpty(folder) || folder == "." ? "" : folder;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "";
        }
    }

    static string ResolveCandidatePath(string candidate, string root)
    {
        try
        {
            if (Path.IsPathFullyQualified(candidate)) return Path.GetFullPath(candidate);
            return Path.GetFullPath(Path.Combine(root, candidate));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return candidate;
        }
    }

    static bool TryGetMatchPath(string line, out string? path)
    {
        path = null;
        if (line.Length < 2 || line[0] != '{') return false;
        if (!line.Contains("\"type\":\"match\"", StringComparison.Ordinal)) return false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            if (!root.TryGetProperty("type", out JsonElement type) || type.ValueKind != JsonValueKind.String
                || !string.Equals(type.GetString(), "match", StringComparison.Ordinal)) return false;
            if (!root.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object) return false;
            if (!data.TryGetProperty("path", out JsonElement pathElement)) return false;
            path = ReadRgText(pathElement);
            return !string.IsNullOrEmpty(path);
        }
        catch (JsonException)
        {
            return false;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    static string? ReadRgText(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        if (element.TryGetProperty("text", out JsonElement text) && text.ValueKind == JsonValueKind.String)
            return text.GetString();
        if (element.TryGetProperty("bytes", out JsonElement bytes) && bytes.ValueKind == JsonValueKind.String)
        {
            string? base64 = bytes.GetString();
            if (string.IsNullOrEmpty(base64)) return null;
            byte[] data = Convert.FromBase64String(base64);
            return Encoding.UTF8.GetString(data);
        }
        return null;
    }

    static async Task<string> ReadBoundedAsync(StreamReader reader)
    {
        const int maxChars = 4096;
        var builder = new StringBuilder();
        char[] buffer = new char[1024];
        try
        {
            int read;
            while ((read = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
            {
                if (builder.Length >= maxChars) continue;
                int take = Math.Min(read, maxChars - builder.Length);
                builder.Append(buffer, 0, take);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Process shutdown or pipe close: diagnostics are best effort.
        }
        return builder.ToString();
    }

    static string CleanStderr(string stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr)) return "";
        string trimmed = stderr.Trim();
        if (trimmed.Length > 600) trimmed = trimmed[..600];
        return trimmed.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim();
    }

    static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException or ObjectDisposedException)
        {
            // The process already exited or is not killable; nothing left to clean up.
        }
    }

    static async Task WaitForExitQuietAsync(Process process)
    {
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or OperationCanceledException or ObjectDisposedException)
        {
            // Best-effort reaping; the process tree was already killed.
        }
    }

    static async Task<string> SafeStderrAsync(Task<string> stderrTask)
    {
        try
        {
            return await stderrTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return "";
        }
    }
}
