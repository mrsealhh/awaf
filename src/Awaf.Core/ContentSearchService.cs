using System.Diagnostics;
using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;

namespace Awaf.Core;

/// <summary>One file containing a content match (deduplicated: at most one hit per file).</summary>
public sealed record ContentSearchHit(
    FileEntry Entry,
    string Root,
    string RelativeFolder,
    int LineNumber,
    int Column,
    string Snippet,
    int MatchStart,
    int MatchLength,
    string MatchedTerm,
    int Score)
{
    public string Name => Entry.Name;
    public string Path => Entry.Path;
    public long Size => Entry.Size;
    public DateTime Modified => Entry.Modified;
    public FileKind Kind => Entry.Kind;

    /// <summary>Optional context lines before the matching line when <see cref="ContentSearchOptions.ContextLines"/> is set.</summary>
    public IReadOnlyList<string> ContextBefore { get; init; } = [];

    /// <summary>Optional context lines after the matching line when <see cref="ContentSearchOptions.ContextLines"/> is set.</summary>
    public IReadOnlyList<string> ContextAfter { get; init; } = [];
}

/// <summary>Per-root diagnostic snapshot of a content search.</summary>
public sealed record ContentSearchRootStatus(
    string Root,
    bool Searched,
    int Hits,
    int DirectoriesScanned,
    int FilesScanned,
    bool Truncated,
    string? Error);

/// <summary>Throttled progress snapshot reported while content files are being scanned.</summary>
public sealed record ContentSearchProgress(
    int ScannedFiles,
    int DirectoriesScanned,
    int Hits,
    string CurrentPath);

/// <summary>Result of a bounded full-text content search.</summary>
public sealed record ContentSearchOutcome(
    string Query,
    IReadOnlyList<string> Terms,
    string FilterSummary,
    IReadOnlyList<ContentSearchHit> Hits,
    IReadOnlyList<ContentSearchRootStatus> RootStatuses,
    int ScannedFiles,
    long ScannedBytes,
    int DirectoriesScanned,
    bool Truncated,
    TimeSpan Elapsed,
    IReadOnlyList<string> Warnings,
    string? Error = null)
{
    public bool Succeeded => Error is null;

    /// <summary>Backing engine used for this search: <c>rg</c> or <c>scan</c>.</summary>
    public string Engine { get; init; } = "scan";
}

/// <summary>Bounds and decoding switches for <see cref="ContentSearchService"/>.</summary>
public sealed class ContentSearchOptions
{
    /// <summary>Include hidden/system files and folders (default false).</summary>
    public bool IncludeHidden { get; init; }

    /// <summary>Maximum number of hits returned (clamped to at least 1).</summary>
    public int MaxResults { get; init; } = 100;

    /// <summary>Maximum number of hits returned per file (clamped to 1..20; default 1 preserves single-hit-per-file behavior).</summary>
    public int MaxHitsPerFile { get; init; } = 1;

    /// <summary>Files larger than this many bytes are skipped with a warning.</summary>
    public int MaxFileBytes { get; init; } = 8 * 1024 * 1024;

    /// <summary>Only the first N bytes of each file are decoded and searched.</summary>
    public int MaxScanBytesPerFile { get; init; } = 512 * 1024;

    /// <summary>Total bytes read across all roots before the search stops (0 or less = unlimited).</summary>
    public long MaxTotalScannedBytes { get; init; } = 128L * 1024 * 1024;

    /// <summary>Maximum directory entries visited (0 or less = unlimited).</summary>
    public int MaxEntries { get; init; } = 50_000;

    /// <summary>Maximum subdirectory depth below each root (0 = only the root folder).</summary>
    public int MaxDepth { get; init; } = 32;

    /// <summary>Bounded parallel file readers (clamped to 1..4).</summary>
    public int Parallelism { get; init; } = 2;

    /// <summary>Upper bound of distinct diagnostic warnings kept in the outcome.</summary>
    public int MaxWarnings { get; init; } = 20;

    /// <summary>Approximate snippet length in UTF-16 chars (clamped to 20..1000).</summary>
    public int SnippetLength { get; init; } = 120;

    /// <summary>Reference local time for modified: filters (null = DateTime.Now).</summary>
    public DateTime? Now { get; init; }

    /// <summary>Treat the query as a regular expression instead of smart-filtered literal terms.</summary>
    public bool Regex { get; init; }

    /// <summary>Force literal string matching even if <see cref="Regex"/> is also set.</summary>
    public bool FixedStrings { get; init; }

    /// <summary>Match case-sensitively (default false, matching classic content search).</summary>
    public bool CaseSensitive { get; init; }

    /// <summary>Optional include/exclude glob patterns (for example <c>*.cs</c> or <c>!bin/**</c>).</summary>
    public IReadOnlyList<string>? Globs { get; init; }

    /// <summary>Optional number of context lines requested from the backing engine (0 = none).</summary>
    public int ContextLines { get; init; }

    /// <summary>Optional overall timeout in milliseconds (0 or less = no timeout).</summary>
    public int TimeoutMs { get; init; }

    /// <summary>Optional explicit per-file size bound in bytes (overrides <see cref="MaxFileBytes"/> when positive).</summary>
    public long? MaxFileSizeBytes { get; init; }

    /// <summary>Optional explicit ripgrep executable path/candidate for diagnostics and tests.</summary>
    public string? RipgrepPath { get; init; }

    /// <summary>Optional query carried by options when using the options-only search entry points.</summary>
    public string? Query { get; init; }

    /// <summary>Optional search roots carried by options when using the options-only search entry points.</summary>
    public IReadOnlyList<string>? Roots { get; init; }

    /// <summary>Optional cancellation token carried by options when using the options-only search entry points.</summary>
    public CancellationToken CancellationToken { get; init; }
}

/// <summary>
/// Bounded, read-only full-text content search. Searches text/code/Markdown/config-like files below one or more
/// roots for every whitespace-separated term (case-insensitive ordinal AND, quoted phrases become one term), and
/// accepts Awaf smart filters (<c>type:</c>, <c>ext:</c>, <c>size:</c>, <c>modified:</c>) as additional file
/// filters. Results contain at most one hit per file, with 1-based line/column, a ~120 char snippet carrying match
/// offsets and a deterministic score (0 = term also in file name, 1 = match on line 1, 2 = other). Binary/media/
/// archive/executable extensions, reparse points and files with NUL bytes in the sample are skipped. Files are
/// decoded as UTF-8 (BOM or strict) or UTF-16 LE/BE with BOM; non-UTF-8 text-like files fall back to UTF-8
/// replacement decoding. Scans are capped per file, per total bytes, by entry count, depth and result count.
/// </summary>
public static class ContentSearchService
{
    public static string EmptyQueryError => Awaf.Core.Loc.T("请输入要搜索的文件内容关键字。");
    public static string NoContentTermsError => Awaf.Core.Loc.T("内容搜索需要至少一个内容关键字；type:/ext:/size:/modified: 只能作为附加筛选条件。");
    public static string AllRootsUnavailableError => Awaf.Core.Loc.T("所有搜索位置均不可用。");
    public static string NoRootsError => Awaf.Core.Loc.T("没有可搜索的位置。");

    static readonly UTF8Encoding s_utf8Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    static readonly UTF8Encoding s_utf8Replacement = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    // Extensions classified as "Other" by FileClassifier that are still known to be binary containers.
    static readonly HashSet<string> s_binaryOtherExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bin", ".dat", ".class", ".o", ".lib", ".so", ".dylib", ".pyc", ".pdb", ".dmp",
        ".jar", ".war", ".ear", ".nupkg", ".whl", ".vsix", ".pak", ".icns", ".cur", ".woff", ".woff2",
    };

    /// <summary>Searches a single root.</summary>
    public static ContentSearchOutcome Search(
        string root,
        string? query,
        ContentSearchOptions? options = null,
        IProgress<ContentSearchProgress>? progress = null,
        CancellationToken ct = default) =>
        Search([root], query, options, progress, ct);

    /// <summary>Searches one or more roots. Cancellation propagates as <see cref="OperationCanceledException"/>.</summary>
    public static ContentSearchOutcome Search(
        IReadOnlyList<string> roots,
        string? query,
        ContentSearchOptions? options = null,
        IProgress<ContentSearchProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roots);
        options ??= new ContentSearchOptions();
        var sw = Stopwatch.StartNew();
        string rawQuery = query ?? "";
        int maxResults = Math.Clamp(options.MaxResults, 1, 1000);

        if (string.IsNullOrWhiteSpace(rawQuery))
            return Failed(rawQuery, [], [], maxResults, sw.Elapsed, EmptyQueryError);

        bool fixedMode = options.FixedStrings;
        bool regexMode = options.Regex && !fixedMode;
        Regex? regex = null;
        SearchQuery parsed = SearchQuery.Empty;
        string[] terms;
        string filterSummary = "";
        if (fixedMode)
        {
            terms = [rawQuery];
        }
        else if (regexMode)
        {
            try
            {
                regex = new Regex(
                    rawQuery,
                    (options.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant,
                    TimeSpan.FromSeconds(5));
            }
            catch (ArgumentException ex)
            {
                return Failed(rawQuery, [], [], maxResults, sw.Elapsed, Awaf.Core.Loc.T("正则表达式无效：") + ex.Message);
            }
            terms = [rawQuery];
        }
        else
        {
            string parseError;
            bool ok = options.Now is { } now
                ? SearchQuery.TryParse(rawQuery, now, out parsed, out parseError)
                : SearchQuery.TryParse(rawQuery, out parsed, out parseError);
            if (!ok)
                return Failed(rawQuery, [], [], maxResults, sw.Elapsed, parseError);

            terms = parsed.Terms.ToArray();
            filterSummary = parsed.HasFilters ? parsed.FilterSummary : "";
            if (terms.Length == 0)
                return Failed(rawQuery, terms, [filterSummary], maxResults, sw.Elapsed, NoContentTermsError, [.. parsed.Warnings]);
        }

        var warnings = new List<string>();
        int maxWarnings = Math.Max(1, options.MaxWarnings);
        foreach (string warning in parsed.Warnings)
            if (warnings.Count < maxWarnings && !warnings.Contains(warning, StringComparer.Ordinal)) warnings.Add(warning);

        if (roots.Count == 0)
            return new ContentSearchOutcome(rawQuery, terms, filterSummary, [], [], 0, 0, 0, false, sw.Elapsed, warnings.ToArray(), NoRootsError);

        bool includeHidden = options.IncludeHidden;
        int maxEntries = options.MaxEntries > 0 ? options.MaxEntries : int.MaxValue;
        int maxDepth = options.MaxDepth >= 0 ? options.MaxDepth : int.MaxValue;
        long configuredMaxFileBytes = options.MaxFileSizeBytes is > 0 ? options.MaxFileSizeBytes.Value : options.MaxFileBytes;
        int maxFileBytes = configuredMaxFileBytes > 0 ? (int)Math.Min(configuredMaxFileBytes, int.MaxValue) : int.MaxValue;
        int maxScanBytes = options.MaxScanBytesPerFile > 0 ? options.MaxScanBytesPerFile : maxFileBytes;
        long maxTotalBytes = options.MaxTotalScannedBytes > 0 ? options.MaxTotalScannedBytes : long.MaxValue;
        int snippetLength = Math.Clamp(options.SnippetLength, 20, 1000);
        int maxHitsPerFile = Math.Clamp(options.MaxHitsPerFile, 1, 20);

        var rootWorks = new List<RootWork>();
        var candidates = new List<Candidate>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int entriesScanned = 0;
        int directoriesScanned = 0;
        int skippedLargeFiles = 0;
        bool truncated = false;
        bool entryCapWarned = false;
        bool depthCapWarned = false;
        bool largeWarned = false;
        var warningLock = new object();

        void AddWarning(string message)
        {
            lock (warningLock)
            {
                if (warnings.Contains(message, StringComparer.Ordinal)) return;
                if (warnings.Count >= maxWarnings)
                {
                    string more = Awaf.Core.Loc.T("还有更多警告未显示。");
                    if (!warnings.Contains(more, StringComparer.Ordinal)) warnings.Add(more);
                    return;
                }
                warnings.Add(message);
            }
        }

        foreach (string? rawRoot in roots)
        {
            ct.ThrowIfCancellationRequested();
            string raw = rawRoot ?? "";
            if (string.IsNullOrWhiteSpace(raw))
            {
                rootWorks.Add(new RootWork(raw) { Error = Awaf.Core.Loc.T("搜索根目录路径为空。") });
                continue;
            }

            string fullRoot;
            try { fullRoot = PathUtil.NormalizeOrThrow(raw); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                rootWorks.Add(new RootWork(raw) { Error = Awaf.Core.Loc.T("路径格式无效：") + ex.Message });
                continue;
            }

            var rootWork = new RootWork(fullRoot);
            rootWorks.Add(rootWork);
            if (!Directory.Exists(fullRoot))
            {
                rootWork.Error = Awaf.Core.Loc.T("搜索位置不存在或已被移动。");
                continue;
            }

            var queue = new Queue<(string Dir, string Relative, int Depth)>();
            queue.Enqueue((fullRoot, "", 0));
            while (queue.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                if (entriesScanned >= maxEntries)
                {
                    truncated = true;
                    if (!entryCapWarned)
                    {
                        entryCapWarned = true;
                        AddWarning(Awaf.Core.Loc.T($"已达到扫描条目上限（{maxEntries}），其余文件未扫描。"));
                    }
                    break;
                }

                var (dir, relative, depth) = queue.Dequeue();
                rootWork.DirectoriesScanned++;
                directoriesScanned++;
                bool hitEntryCap = false;
                try
                {
                    foreach (FileEntry entry in DirectoryLister.EnumerateChildren(dir, ct))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (entriesScanned >= maxEntries)
                        {
                            truncated = true;
                            if (!entryCapWarned)
                            {
                                entryCapWarned = true;
                                AddWarning(Awaf.Core.Loc.T($"已达到扫描条目上限（{maxEntries}），其余文件未扫描。"));
                            }
                            hitEntryCap = true;
                            break;
                        }
                        entriesScanned++;
                        if (!includeHidden && (entry.IsHidden || entry.IsSystem)) continue;

                        if (entry.IsDirectory)
                        {
                            if (entry.IsReparsePoint) continue;
                            if (depth >= maxDepth)
                            {
                                truncated = true;
                                if (!depthCapWarned)
                                {
                                    depthCapWarned = true;
                                    AddWarning(Awaf.Core.Loc.T($"已达到目录深度上限（{maxDepth} 层），更深的子文件夹未扫描。"));
                                }
                                continue;
                            }
                            string childRelative = relative.Length == 0 ? entry.Name : Path.Combine(relative, entry.Name);
                            queue.Enqueue((entry.Path, childRelative, depth + 1));
                            continue;
                        }

                        if (entry.IsReparsePoint) continue;
                        if (!IsCandidate(entry)) continue;
                        if (entry.Size > maxFileBytes)
                        {
                            skippedLargeFiles++;
                            rootWork.SkippedLargeFiles++;
                            continue;
                        }
                        if (entry.Size <= 0) continue;
                        if (!fixedMode && !regexMode && !parsed.Matches(entry)) continue;
                        if (!MatchesGlobs(entry, relative, options.Globs)) continue;
                        if (!seenPaths.Add(entry.Path)) continue;
                        candidates.Add(new Candidate(entry, fullRoot, relative, rootWork));
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
                {
                    string message = Awaf.Core.Loc.T("无法访问文件夹：") + dir + "（" + DirectoryLister.FriendlyError(ex) + "）";
                    AddWarning(message);
                }
                if (hitEntryCap) break;
            }
        }

        if (skippedLargeFiles > 0 && !largeWarned)
        {
            largeWarned = true;
            AddWarning(Awaf.Core.Loc.T($"已跳过 {skippedLargeFiles} 个超过大小上限（{maxFileBytes} 字节）的文件。"));
        }

        var hits = new List<ContentSearchHit>();
        var scanLock = new object();
        int scannedFiles = 0;
        long scannedBytes = 0;
        long reservedBytes = 0;
        int hitCount = 0;
        bool totalCapWarned = false;
        bool hitCapWarned = false;
        long lastProgressTicks = 0;
        int parallelism = Math.Clamp(options.Parallelism, 1, 4);

        void ReportProgress(string currentPath)
        {
            if (progress is null) return;
            long now = Stopwatch.GetTimestamp();
            long last = Interlocked.Read(ref lastProgressTicks);
            if (now - last < Stopwatch.Frequency / 10) return;
            if (Interlocked.CompareExchange(ref lastProgressTicks, now, last) != last) return;
            try
            {
                progress.Report(new ContentSearchProgress(
                    Volatile.Read(ref scannedFiles), directoriesScanned, Volatile.Read(ref hitCount), currentPath));
            }
            catch
            {
                // Progress callbacks are best effort and must never break the search.
            }
        }

        using var internalCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CancellationToken linked = internalCts.Token;

        try
        {
            Parallel.ForEach(
                candidates,
                new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = linked },
                (candidate, _) =>
                {
                    linked.ThrowIfCancellationRequested();
                    var entry = candidate.Entry;
                    if (entry.Size > maxFileBytes) return;

                    int readCap = (int)Math.Min(entry.Size, maxScanBytes);
                    if (readCap <= 0) return;

                    long reserved = Interlocked.Add(ref reservedBytes, readCap);
                    if (reserved > maxTotalBytes)
                    {
                        bool warn;
                        lock (scanLock)
                        {
                            truncated = true;
                            warn = !totalCapWarned;
                            totalCapWarned = true;
                        }
                        if (warn) AddWarning(Awaf.Core.Loc.T($"已达到扫描字节上限（{maxTotalBytes} 字节），其余文件未扫描。"));
                        internalCts.Cancel();
                        return;
                    }

                    byte[] buffer = new byte[readCap];
                    int read;
                    try
                    {
                        using var stream = new FileStream(
                            entry.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                            64 * 1024, FileOptions.SequentialScan);
                        read = 0;
                        while (read < readCap)
                        {
                            linked.ThrowIfCancellationRequested();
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
                        AddWarning(Awaf.Core.Loc.T("无法读取文件：") + entry.Path + "（" + ex.Message + "）");
                        return;
                    }
                    if (read <= 0) return;
                    Interlocked.Add(ref scannedBytes, read);

                    if (!TryDecodeText(buffer, read, entry.Name, out string text) || text.Length == 0) return;
                    Interlocked.Increment(ref scannedFiles);
                    lock (scanLock) candidate.RootWork.FilesScanned++;

                    List<ContentMatch> matches = FindMatches(
                        text, rawQuery, terms, options.CaseSensitive, regex, maxHitsPerFile);
                    if (matches.Count == 0) return;

                    var fileHits = new List<ContentSearchHit>(matches.Count);
                    foreach (ContentMatch match in matches)
                    {
                        fileHits.Add(CreateHit(
                            entry, candidate.Root, candidate.RelativeFolder, text, match,
                            regex is not null, terms, options.CaseSensitive, snippetLength, options.ContextLines));
                    }

                    bool hitWarn = false;
                    bool reachedMax = false;
                    lock (scanLock)
                    {
                        foreach (ContentSearchHit fileHit in fileHits)
                        {
                            if (hits.Count >= maxResults)
                            {
                                truncated = true;
                                hitWarn = !hitCapWarned;
                                hitCapWarned = true;
                                break;
                            }
                            hits.Add(fileHit);
                            hitCount = hits.Count;
                            candidate.RootWork.Hits++;
                            if (hits.Count >= maxResults)
                            {
                                reachedMax = true;
                                truncated = true;
                                break;
                            }
                        }
                    }
                    if (hitWarn)
                    {
                        AddWarning(Awaf.Core.Loc.T($"已达到结果数量上限（{maxResults}），其余文件未扫描。"));
                        internalCts.Cancel();
                        return;
                    }
                    if (reachedMax)
                    {
                        internalCts.Cancel();
                        return;
                    }

                    ReportProgress(entry.Path);
                });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Internal cap (hits / total bytes) cancelled the remaining file scans.
        }
        ct.ThrowIfCancellationRequested();

        sw.Stop();
        hits.Sort(CompareHits);

        var rootStatuses = new List<ContentSearchRootStatus>(rootWorks.Count);
        bool anySucceeded = false;
        foreach (RootWork work in rootWorks)
        {
            if (work.Error is null) anySucceeded = true;
            rootStatuses.Add(new ContentSearchRootStatus(
                work.Root, work.DirectoriesScanned > 0 || work.Error is null, work.Hits,
                work.DirectoriesScanned, work.FilesScanned, truncated && work.Error is null, work.Error));
        }
        string? error = !anySucceeded && rootStatuses.Count > 0 ? AllRootsUnavailableError : null;

        return new ContentSearchOutcome(
            rawQuery,
            terms,
            filterSummary,
            hits.ToArray(),
            rootStatuses,
            scannedFiles,
            scannedBytes,
            directoriesScanned,
            truncated,
            sw.Elapsed,
            warnings.ToArray(),
            error);
    }

    static ContentSearchOutcome Failed(
        string query,
        IReadOnlyList<string> terms,
        IReadOnlyList<string> filterLabels,
        int maxResults,
        TimeSpan elapsed,
        string error,
        IReadOnlyList<string>? warnings = null) =>
        new(query, terms, filterLabels.Count > 0 ? string.Join(" · ", filterLabels) : "", [], [], 0, 0, 0, false, elapsed, warnings ?? [], error);

    internal static bool IsCandidate(FileEntry entry)
    {
        if (entry.IsDirectory || entry.IsReparsePoint) return false;
        string name = entry.Name;
        if (FileClassifier.IsTextLike(name)) return true;
        string? ext = entry.Extension;
        if (!string.IsNullOrEmpty(ext) && s_binaryOtherExtensions.Contains(ext)) return false;
        return entry.Kind is FileKind.Text or FileKind.Markdown or FileKind.Code or FileKind.Config or FileKind.Other;
    }

    /// <summary>A single matched span inside decoded text (line/column are computed later).</summary>
    internal readonly record struct ContentMatch(int Index, int Length, int TermIndex, string MatchedTerm, string Display);

    internal static List<ContentMatch> FindMatches(
        string text, string rawQuery, string[] terms, bool caseSensitive, Regex? regex, int maxHits)
    {
        var results = new List<ContentMatch>();
        maxHits = Math.Clamp(maxHits, 1, 20);
        if (text.Length == 0) return results;

        if (regex is not null)
        {
            int searchStart = 0;
            int lastIndex = -1;
            while (results.Count < maxHits && searchStart <= text.Length)
            {
                Match match;
                try { match = regex.Match(text, searchStart); }
                catch (RegexMatchTimeoutException) { break; }
                if (!match.Success) break;
                int index = match.Index;
                int length = Math.Max(1, Math.Min(match.Length, text.Length - index));
                if (index != lastIndex)
                {
                    string display = text.Substring(index, Math.Min(length, text.Length - index));
                    results.Add(new ContentMatch(index, length, 0, rawQuery, display));
                    lastIndex = index;
                }
                int advance = Math.Max(1, match.Length);
                if (index > int.MaxValue - advance) break;
                searchStart = index + advance;
            }
            return results;
        }

        if (terms.Length == 0) return results;
        StringComparison comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int[] positions = new int[terms.Length];
        for (int i = 0; i < terms.Length; i++)
        {
            string term = terms[i] ?? "";
            if (term.Length == 0)
            {
                positions[i] = -1;
                continue;
            }
            positions[i] = text.IndexOf(term, comparison);
            if (positions[i] < 0) return results;
        }

        while (results.Count < maxHits)
        {
            int bestTerm = -1;
            int bestIndex = int.MaxValue;
            for (int i = 0; i < terms.Length; i++)
            {
                int pos = positions[i];
                if (pos < 0) continue;
                if (pos < bestIndex)
                {
                    bestIndex = pos;
                    bestTerm = i;
                }
            }
            if (bestTerm < 0) break;
            string matchedTerm = terms[bestTerm];
            int matchLength = Math.Min(matchedTerm.Length, text.Length - bestIndex);
            string display = text.Substring(bestIndex, matchLength);
            results.Add(new ContentMatch(bestIndex, matchLength, bestTerm, matchedTerm, display));

            // Advance every term occurring at this exact position (dedupe same position; ties keep earlier term index).
            for (int i = 0; i < terms.Length; i++)
            {
                if (positions[i] != bestIndex) continue;
                string term = terms[i] ?? "";
                int next = bestIndex + Math.Max(1, term.Length);
                positions[i] = next < text.Length ? text.IndexOf(term, next, comparison) : -1;
            }
        }
        return results;
    }

    internal static ContentSearchHit CreateHit(
        FileEntry entry, string root, string relativeFolder, string text, ContentMatch match,
        bool regexMode, string[] terms, bool caseSensitive, int snippetLength, int contextLines)
    {
        int matchIndex = match.Index;
        int matchLength = match.Length;
        ComputeLineAndColumn(text, matchIndex, out int lineNumber, out int lineStart, out int lineEnd);
        ExtractContextLines(text, lineStart, lineEnd, contextLines, out string[] contextBefore, out string[] contextAfter);
        int column = matchIndex - lineStart + 1;
        int trimmedStart = lineStart;
        int trimmedEnd = lineEnd;
        while (trimmedStart < lineEnd && char.IsWhiteSpace(text[trimmedStart])) trimmedStart++;
        while (trimmedEnd > trimmedStart && char.IsWhiteSpace(text[trimmedEnd - 1])) trimmedEnd--;
        BuildSnippet(text, trimmedStart, trimmedEnd, matchIndex, matchLength, snippetLength,
            out string snippet, out int snippetMatchStart, out int snippetMatchLength);
        int nameHits = 0;
        if (regexMode)
        {
            if (match.Display.Length > 0 && entry.Name.IndexOf(match.Display, StringComparison.OrdinalIgnoreCase) >= 0) nameHits = 1;
        }
        else
        {
            StringComparison nameComparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            foreach (string term in terms)
                if (term.Length > 0 && entry.Name.IndexOf(term, nameComparison) >= 0) nameHits++;
        }
        int score = nameHits > 0 ? 0 : lineNumber == 1 ? 1 : 2;
        return new ContentSearchHit(
            entry, root, relativeFolder, lineNumber, column,
            snippet, snippetMatchStart, snippetMatchLength, match.MatchedTerm, score)
        {
            ContextBefore = contextBefore,
            ContextAfter = contextAfter,
        };
    }

    /// <summary>Case-insensitive (or case-sensitive) ordinal AND over all terms; picks the earliest occurrence (ties: earlier term).</summary>
    internal static bool TryFindTerms(string text, string[] terms, bool caseSensitive, out int matchIndex, out int termIndex)
    {
        matchIndex = int.MaxValue;
        termIndex = -1;
        StringComparison comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        for (int i = 0; i < terms.Length; i++)
        {
            string term = terms[i];
            if (term.Length == 0) continue;
            int found = text.IndexOf(term, comparison);
            if (found < 0) return false;
            if (found < matchIndex)
            {
                matchIndex = found;
                termIndex = i;
            }
        }
        return termIndex >= 0;
    }

    internal static bool MatchesGlobs(FileEntry entry, string relativeFolder, IReadOnlyList<string>? globs)
    {
        if (globs is null || globs.Count == 0) return true;
        string relativePath = relativeFolder.Length == 0
            ? entry.Name
            : relativeFolder.Replace('\\', '/') + "/" + entry.Name;
        bool hasPositive = false;
        bool matched = false;
        bool included = false;
        foreach (string? raw in globs)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string pattern = raw.Trim();
            bool negate = pattern.StartsWith('!');
            if (negate) pattern = pattern[1..];
            if (pattern.StartsWith("./", StringComparison.Ordinal)) pattern = pattern[2..];
            if (pattern.Length == 0) continue;
            bool match;
            if (pattern.Contains('/') || pattern.Contains('\\'))
            {
                string normalizedPattern = pattern.Replace('\\', '/');
                match = FileSystemName.MatchesSimpleExpression(normalizedPattern, relativePath, ignoreCase: true);
            }
            else
            {
                match = FileSystemName.MatchesSimpleExpression(pattern, entry.Name, ignoreCase: true);
            }
            if (!negate) hasPositive = true;
            if (match)
            {
                matched = true;
                included = !negate;
            }
        }
        return matched ? included : !hasPositive;
    }

    internal static void ComputeLineAndColumn(string text, int index, out int lineNumber, out int lineStart, out int lineEnd)
    {
        lineNumber = 1;
        lineStart = 0;
        for (int i = 0; i < index && i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\n')
            {
                lineNumber++;
                lineStart = i + 1;
            }
            else if (c == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n'))
            {
                lineNumber++;
                lineStart = i + 1;
            }
        }
        lineEnd = index;
        while (lineEnd < text.Length && text[lineEnd] != '\r' && text[lineEnd] != '\n') lineEnd++;
    }

    internal static void ExtractContextLines(
        string text, int lineStart, int lineEnd, int contextLines,
        out string[] before, out string[] after)
    {
        contextLines = Math.Clamp(contextLines, 0, 50);
        if (contextLines == 0 || text.Length == 0)
        {
            before = [];
            after = [];
            return;
        }

        var beforeList = new List<string>(contextLines);
        int pos = Math.Clamp(lineStart, 0, text.Length);
        while (beforeList.Count < contextLines && pos > 0)
        {
            int prevEnd = pos;
            if (prevEnd > 0 && text[prevEnd - 1] == '\n')
            {
                prevEnd--;
                if (prevEnd > 0 && text[prevEnd - 1] == '\r') prevEnd--;
            }
            else if (prevEnd > 0 && text[prevEnd - 1] == '\r')
            {
                prevEnd--;
            }
            int prevStart = prevEnd;
            while (prevStart > 0 && text[prevStart - 1] != '\n' && text[prevStart - 1] != '\r') prevStart--;
            beforeList.Add(text.Substring(prevStart, prevEnd - prevStart));
            if (prevStart == pos) break;
            pos = prevStart;
        }
        beforeList.Reverse();
        before = beforeList.ToArray();

        var afterList = new List<string>(contextLines);
        int next = Math.Clamp(lineEnd, 0, text.Length);
        while (afterList.Count < contextLines && next < text.Length)
        {
            if (next < text.Length && text[next] == '\r') next++;
            if (next < text.Length && text[next] == '\n') next++;
            if (next >= text.Length) break;
            int end = next;
            while (end < text.Length && text[end] != '\r' && text[end] != '\n') end++;
            afterList.Add(text.Substring(next, end - next));
            next = end;
        }
        after = afterList.ToArray();
    }

    internal static void BuildSnippet(
        string text, int lineStart, int lineEnd, int matchIndex, int matchLength, int maxLength,
        out string snippet, out int snippetMatchStart, out int snippetMatchLength)
    {
        int lineLength = lineEnd - lineStart;
        int relative = matchIndex - lineStart;
        if (lineLength <= maxLength)
        {
            snippet = text.Substring(lineStart, lineLength);
            snippetMatchStart = Math.Clamp(relative, 0, snippet.Length);
            snippetMatchLength = Math.Clamp(matchLength, 0, snippet.Length - snippetMatchStart);
            return;
        }

        int termLength = Math.Clamp(matchLength, 1, maxLength - 2);
        int context = maxLength - termLength - 2;
        int before = Math.Clamp(context / 2, 0, Math.Max(0, relative));
        int start = Math.Clamp(relative - before, 0, Math.Max(0, lineLength - termLength));
        // If the match is near the end, shift the window left to use the available room.
        if (start + termLength + 0 > lineLength) start = Math.Max(0, lineLength - termLength);
        int end = Math.Min(lineLength, start + (maxLength - 2));
        if (end < start + termLength)
        {
            start = Math.Max(0, lineLength - (maxLength - 2));
            end = Math.Min(lineLength, start + (maxLength - 2));
        }
        else if (start == 0)
        {
            end = Math.Min(lineLength, Math.Max(end, maxLength - 1));
        }
        else if (end == lineLength)
        {
            start = Math.Max(0, Math.Min(start, lineLength - (maxLength - 1)));
        }

        bool prefix = start > 0;
        bool suffix = end < lineLength;
        string content = text.Substring(lineStart + start, end - start);
        snippet = (prefix ? "…" : "") + content + (suffix ? "…" : "");
        snippetMatchStart = Math.Clamp((prefix ? 1 : 0) + (relative - start), 0, snippet.Length);
        snippetMatchLength = Math.Clamp(termLength, 0, Math.Max(0, Math.Min(end - Math.Max(start, relative), snippet.Length - snippetMatchStart)));
    }

    internal static bool TryDecodeText(byte[] bytes, int count, string name, out string text)
    {
        text = "";
        if (count <= 0) return false;
        bool textLike = FileClassifier.IsTextLike(name);

        if (count >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            int sampleEnd = Math.Min(count, 3 + 8192);
            if (ContainsNul(bytes, 3, sampleEnd)) return false;
            try
            {
                text = s_utf8Strict.GetString(bytes, 3, count - 3);
                return true;
            }
            catch (DecoderFallbackException)
            {
                if (!textLike && !LooksLikeText(bytes, 3, count)) return false;
                text = s_utf8Replacement.GetString(bytes, 3, count - 3);
                return true;
            }
        }

        if (count >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            int usable = (count - 2) & ~1;
            text = new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: false)
                .GetString(bytes, 2, usable);
            return true;
        }

        if (count >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            int usable = (count - 2) & ~1;
            text = new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: false)
                .GetString(bytes, 2, usable);
            return true;
        }

        int sample = Math.Min(count, 8192);
        if (ContainsNul(bytes, 0, sample)) return false;
        try
        {
            text = s_utf8Strict.GetString(bytes, 0, count);
            return true;
        }
        catch (DecoderFallbackException)
        {
            if (!textLike && !LooksLikeText(bytes, 0, count)) return false;
            text = s_utf8Replacement.GetString(bytes, 0, count);
            return true;
        }
    }

    internal static bool ContainsNul(byte[] bytes, int offset, int end)
    {
        for (int i = offset; i < end; i++)
            if (bytes[i] == 0) return true;
        return false;
    }

    static bool LooksLikeText(byte[] bytes, int offset, int count)
    {
        int end = Math.Min(count, offset + 4096);
        for (int i = offset; i < end; i++)
        {
            byte b = bytes[i];
            if (b == 0) return false;
            if (b < 0x20 && b is not (0x09 or 0x0A or 0x0D or 0x0C)) return false;
            if (b == 0x7F) return false;
        }
        return true;
    }

    internal static int CompareHits(ContentSearchHit a, ContentSearchHit b)
    {
        int c = a.Score.CompareTo(b.Score);
        if (c != 0) return c;
        c = RelativeDepth(a.RelativeFolder).CompareTo(RelativeDepth(b.RelativeFolder));
        if (c != 0) return c;
        c = NaturalStringComparer.Instance.Compare(a.Entry.Name, b.Entry.Name);
        if (c != 0) return c;
        c = string.Compare(a.RelativeFolder, b.RelativeFolder, StringComparison.OrdinalIgnoreCase);
        if (c != 0) return c;
        c = string.Compare(a.Root, b.Root, StringComparison.OrdinalIgnoreCase);
        if (c != 0) return c;
        c = string.Compare(a.Entry.Path, b.Entry.Path, StringComparison.OrdinalIgnoreCase);
        if (c != 0) return c;
        c = a.LineNumber.CompareTo(b.LineNumber);
        if (c != 0) return c;
        return a.Column.CompareTo(b.Column);
    }

    internal static int RelativeDepth(string relativeFolder) =>
        relativeFolder.Length == 0 ? 0 : relativeFolder.Count(ch => ch == Path.DirectorySeparatorChar) + 1;

    sealed class RootWork
    {
        public RootWork(string root) { Root = root; }
        public string Root { get; }
        public string? Error { get; set; }
        public int DirectoriesScanned { get; set; }
        public int FilesScanned { get; set; }
        public int Hits { get; set; }
        public int SkippedLargeFiles { get; set; }
    }

    sealed record Candidate(FileEntry Entry, string Root, string RelativeFolder, RootWork RootWork);
}
