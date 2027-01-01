using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Awaf.Core;

public sealed record LocalDirectoryEntry(
    string Name,
    string Path,
    bool IsDirectory,
    long Size,
    string Modified,
    string? Extension,
    string Kind,
    bool IsHidden,
    bool IsSystem,
    bool IsReparsePoint);

public sealed record LocalListDirectoryResult(
    string Path,
    IReadOnlyList<LocalDirectoryEntry> Entries,
    int Total,
    int Shown,
    int HiddenCount,
    bool Truncated,
    string? Error)
{
    public bool Succeeded => Error is null;
}

public sealed record LocalSearchHit(
    string Name,
    string Path,
    string RelativeFolder,
    bool IsDirectory,
    long Size,
    string Modified,
    string Kind);

public sealed record LocalSearchResult(
    string Root,
    string Query,
    IReadOnlyList<LocalSearchHit> Hits,
    int DirectoriesScanned,
    double ElapsedMs,
    bool Truncated,
    string FilterSummary,
    IReadOnlyList<string> Warnings,
    string? Error,
    bool Indexed = false)
{
    public bool Succeeded => Error is null;
}

public sealed record LocalGlobalSearchRoot(
    string Root,
    bool Indexed,
    int Hits,
    int DirectoriesScanned,
    bool Truncated,
    string? Error)
{
    public bool Succeeded => Error is null;
}

public sealed record LocalGlobalSearchHit(
    string Name,
    string Path,
    string Root,
    string RelativeFolder,
    bool IsDirectory,
    long Size,
    string Modified,
    string Kind,
    int Score,
    bool Indexed);

public sealed record LocalGlobalSearchResult(
    string Query,
    int MaxResults,
    IReadOnlyList<string> Roots,
    IReadOnlyList<string> IndexedRoots,
    IReadOnlyList<LocalGlobalSearchRoot> RootStatuses,
    IReadOnlyList<LocalGlobalSearchHit> Hits,
    double ElapsedMs,
    bool Truncated,
    string FilterSummary,
    IReadOnlyList<string> Warnings,
    string? Error)
{
    public bool Succeeded => Error is null;
}

public sealed record LocalContentSearchHit(
    string Name,
    string Path,
    string Root,
    string RelativeFolder,
    long Size,
    string Modified,
    string Kind,
    int Line,
    int Column,
    string Snippet,
    string MatchedTerm,
    int Score)
{
    /// <summary>Optional context lines before the matching line (when context_lines / --context is requested).</summary>
    public IReadOnlyList<string> ContextBefore { get; init; } = [];

    /// <summary>Optional context lines after the matching line (when context_lines / --context is requested).</summary>
    public IReadOnlyList<string> ContextAfter { get; init; } = [];
}

public sealed record LocalContentSearchResult(
    string Query,
    IReadOnlyList<string> Terms,
    int MaxResults,
    IReadOnlyList<string> Roots,
    IReadOnlyList<LocalGlobalSearchRoot> RootStatuses,
    IReadOnlyList<LocalContentSearchHit> Hits,
    int ScannedFiles,
    long ScannedBytes,
    int DirectoriesScanned,
    double ElapsedMs,
    bool Truncated,
    string FilterSummary,
    IReadOnlyList<string> Warnings,
    string? Error)
{
    public bool Succeeded => Error is null;

    /// <summary>Backing engine used for this search: <c>rg</c> or <c>scan</c>.</summary>
    public string Engine { get; init; } = "scan";

    /// <summary>Effective per-file hit limit (1..20, default 1).</summary>
    public int MaxHitsPerFile { get; init; } = 1;
}

public sealed record LocalFileInfoResult(
    string Path,
    bool Exists,
    bool IsDirectory,
    long Size,
    string? Created,
    string? Modified,
    bool IsHidden,
    bool IsSystem,
    bool IsReparsePoint,
    IReadOnlyList<string> Attributes,
    string? Kind,
    string? Extension,
    string? LinkTarget,
    string? Hash,
    string? HashAlgorithm,
    string? Error)
{
    public bool Succeeded => Error is null;
}

public sealed record LocalReadTextResult(
    string Path,
    string Text,
    bool Truncated,
    long ByteCount,
    int BytesRead,
    string Encoding,
    string? Error)
{
    public bool Succeeded => Error is null;
}

public sealed record LocalArchiveEntry(
    string Name,
    bool IsDirectory,
    long Size,
    long CompressedSize,
    bool Unsafe,
    bool Special);

public sealed record LocalArchiveResult(
    string Path,
    string? Format,
    IReadOnlyList<LocalArchiveEntry> Entries,
    int TotalEntries,
    int FileCount,
    int DirectoryCount,
    long TotalUncompressedBytes,
    long TotalCompressedBytes,
    double CompressionRatio,
    bool Truncated,
    string? Error)
{
    public bool Succeeded => Error is null;
}

/// <summary>
/// Shared read-only local tools used by the stdio MCP server and the command-line interface.
/// Every operation only reads file system metadata or content; nothing is written, moved or persisted.
/// </summary>
public static class LocalTools
{
    public const int DefaultListLimit = 200;
    public const int MaxListLimit = 1000;
    public const int DefaultSearchMaxResults = 100;
    public const int MaxSearchMaxResults = 500;
    public const int MaxGlobalRoots = 16;
    public const int DefaultContentMaxResults = 50;
    public const int MaxContentMaxResults = 200;
    public const int DefaultContentMaxHitsPerFile = 1;
    public const int MaxContentMaxHitsPerFile = 20;
    public const int DefaultArchiveLimit = 100;
    public const int MaxArchiveLimit = 500;
    public const int DefaultReadTextChars = 4000;
    public const int MaxReadTextChars = 16000;
    public const int MaxReadTextBytes = 64 * 1024;
    public const long MaxHashBytes = 64L * 1024 * 1024;

    static readonly UTF8Encoding s_utf8Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    static readonly FileAttributes[] s_attributeOrder =
    [
        FileAttributes.ReadOnly, FileAttributes.Hidden, FileAttributes.System, FileAttributes.Directory,
        FileAttributes.Archive, FileAttributes.ReparsePoint, FileAttributes.Compressed, FileAttributes.Encrypted,
        FileAttributes.Offline, FileAttributes.Temporary, FileAttributes.SparseFile, FileAttributes.NotContentIndexed,
    ];

    public static LocalListDirectoryResult ListDirectory(
        string? path,
        int limit = DefaultListLimit,
        bool showHidden = false,
        CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, MaxListLimit);
        string raw = path ?? "";
        if (string.IsNullOrWhiteSpace(raw))
            return ListDirectoryError(raw, Awaf.Core.Loc.T("缺少路径参数。"));
        if (!PathUtil.TryNormalize(raw, null, out string full, out string normalizeError))
            return ListDirectoryError(raw, Awaf.Core.Loc.T("路径格式无效：") + normalizeError);

        if (File.Exists(full))
            return ListDirectoryError(full, Awaf.Core.Loc.T($"路径“{full}”是文件，不是文件夹。"));

        DirectoryListing listing = DirectoryLister.List(full, new FileListOptions(ShowHidden: showHidden), ct);
        if (!listing.Success)
            return ListDirectoryError(listing.Path, listing.Error ?? Awaf.Core.Loc.T("列出文件夹失败。"));

        var entries = listing.Entries;
        int total = entries.Count;
        int shown = Math.Min(total, limit);
        var result = new List<LocalDirectoryEntry>(shown);
        for (int i = 0; i < shown; i++)
        {
            FileEntry entry = entries[i];
            result.Add(new LocalDirectoryEntry(
                entry.Name,
                entry.Path,
                entry.IsDirectory,
                entry.IsDirectory ? 0 : entry.Size,
                Iso(entry.Modified),
                entry.Extension,
                entry.Kind.ToString(),
                entry.IsHidden,
                entry.IsSystem,
                entry.IsReparsePoint));
        }
        return new LocalListDirectoryResult(listing.Path, result, total, shown, listing.HiddenCount, total > limit, null);
    }

    static LocalListDirectoryResult ListDirectoryError(string path, string error) =>
        new(path, [], 0, 0, 0, false, error);

    public static LocalSearchResult SearchFiles(
        string? root,
        string? query,
        int maxResults = DefaultSearchMaxResults,
        bool includeHidden = false,
        CancellationToken ct = default) =>
        SearchFiles(root, query, maxResults, includeHidden, useIndex: false, indexDirectory: null, ct: ct);

    public static LocalSearchResult SearchFiles(
        string? root,
        string? query,
        int maxResults,
        bool includeHidden,
        bool useIndex,
        string? indexDirectory = null,
        CancellationToken ct = default)
    {
        maxResults = Math.Clamp(maxResults, 1, MaxSearchMaxResults);
        string rawRoot = root ?? "";
        string rawQuery = query ?? "";
        if (string.IsNullOrWhiteSpace(rawRoot))
            return SearchError(rawRoot, rawQuery, Awaf.Core.Loc.T("缺少搜索根目录参数。"));
        if (string.IsNullOrWhiteSpace(rawQuery))
            return SearchError(rawRoot, rawQuery, Awaf.Core.Loc.T("缺少搜索关键字或筛选条件。"));

        SearchOutcome outcome = useIndex
            ? SearchIndexReadOnly(rawRoot, rawQuery, includeHidden, maxResults, indexDirectory, ct: ct)
            : FileSearchService.Search(rawRoot, rawQuery, includeHidden, maxResults, ct: ct);
        if (outcome.Error is not null)
            return SearchError(outcome.Root, rawQuery, outcome.Error);

        var hits = new List<LocalSearchHit>(outcome.Hits.Count);
        foreach (SearchHit hit in outcome.Hits)
        {
            FileEntry entry = hit.Entry;
            hits.Add(new LocalSearchHit(
                entry.Name,
                entry.Path,
                hit.RelativeFolder,
                entry.IsDirectory,
                entry.IsDirectory ? 0 : entry.Size,
                Iso(entry.Modified),
                entry.Kind.ToString()));
        }
        return new LocalSearchResult(
            outcome.Root,
            rawQuery,
            hits,
            outcome.DirectoriesScanned,
            Math.Round(outcome.Elapsed.TotalMilliseconds, 3),
            outcome.Truncated,
            outcome.FilterSummary ?? "",
            outcome.Warnings ?? [],
            null,
            outcome.FromIndex && outcome.Error is null);
    }

    static LocalSearchResult SearchError(string root, string query, string error) =>
        new(root, query, [], 0, 0, false, "", [], error);

    /// <summary>
    /// Searches one root reusing a fresh persistent index strictly read-only: <see cref="FilenameIndex.TryLoad"/>
    /// is called but an index is never built, saved, refreshed or repaired. Missing, stale or corrupt indexes fall
    /// back to a direct <see cref="FileSearchService.Search"/> scan. Direct scans and index queries never write files.
    /// </summary>
    public static SearchOutcome SearchIndexReadOnly(
        string? root,
        string? query,
        bool includeHidden = false,
        int maxResults = DefaultSearchMaxResults,
        string? indexDirectory = null,
        TimeSpan? indexTtl = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        maxResults = Math.Clamp(maxResults, 1, MaxSearchMaxResults);
        string rawRoot = root ?? "";
        string rawQuery = query ?? "";
        if (string.IsNullOrWhiteSpace(rawQuery))
            return new SearchOutcome(rawRoot, rawQuery, [], 0, false, TimeSpan.Zero, Awaf.Core.Loc.T("缺少搜索关键字或筛选条件。"));
        var sw = Stopwatch.StartNew();
        if (!SearchQuery.TryParse(rawQuery, out SearchQuery parsed, out _))
            return FileSearchService.Search(rawRoot, rawQuery, includeHidden, maxResults, ct: ct);

        string fullRoot;
        try { fullRoot = PathUtil.NormalizeOrThrow(rawRoot); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new SearchOutcome(rawRoot, rawQuery, [], 0, false, sw.Elapsed, ex.Message);
        }
        if (!Directory.Exists(fullRoot))
            return new SearchOutcome(fullRoot, rawQuery, [], 0, false, sw.Elapsed, Awaf.Core.Loc.T("搜索位置不存在或已被移动。"));

        FilenameIndex? index = null;
        try
        {
            index = FilenameIndex.TryLoad(fullRoot, indexDirectory, out _);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            index = null;
        }
        if (index is not null)
        {
            try
            {
                if (index.IsFresh(DateTime.UtcNow, indexTtl))
                    return FileSearchService.SearchIndex(index, parsed, includeHidden, maxResults, sw.Elapsed, ct);
            }
            finally
            {
                index.Dispose();
            }
        }
        return FileSearchService.Search(fullRoot, rawQuery, includeHidden, maxResults, ct: ct);
    }

    /// <summary>
    /// Read-only global search across several roots (or all ready fixed drives when <paramref name="roots"/> is
    /// omitted/null). Each root reuses a fresh persistent index when available (load only, no index writes) and
    /// falls back to a direct scan otherwise. Hits are deduplicated by full path, sorted by score/depth/name and
    /// capped at <paramref name="maxResults"/>; per-root errors are reported without aborting the other roots.
    /// </summary>
    public static LocalGlobalSearchResult SearchGlobal(
        string? query,
        IReadOnlyList<string>? roots = null,
        int maxResults = DefaultSearchMaxResults,
        bool includeHidden = false,
        bool useIndex = true,
        string? indexDirectory = null,
        TimeSpan? indexTtl = null,
        CancellationToken ct = default)
    {
        maxResults = Math.Clamp(maxResults, 1, MaxSearchMaxResults);
        string rawQuery = query ?? "";
        if (string.IsNullOrWhiteSpace(rawQuery))
            return GlobalSearchError(rawQuery, maxResults, [], [], Awaf.Core.Loc.T("缺少搜索关键字或筛选条件。"));

        var warnings = new List<string>();
        var rootDisplay = new List<string>();
        var rootStatuses = new List<LocalGlobalSearchRoot>();
        var pending = new List<string>();
        if (roots is null || roots.Count == 0)
        {
            pending.AddRange(ResolveDefaultGlobalRoots());
            if (pending.Count == 0)
                return GlobalSearchError(rawQuery, maxResults, [], warnings, Awaf.Core.Loc.T("没有可用的固定磁盘作为搜索范围。"));
            rootDisplay.AddRange(pending);
        }
        else
        {
            bool capped = false;
            foreach (string? raw in roots)
            {
                string rawText = raw ?? "";
                if (pending.Count >= MaxGlobalRoots)
                {
                    capped = true;
                    continue;
                }
                if (string.IsNullOrWhiteSpace(rawText))
                {
                    rootDisplay.Add(rawText);
                    rootStatuses.Add(new LocalGlobalSearchRoot(rawText, false, 0, 0, false, Awaf.Core.Loc.T("搜索根目录路径为空。")));
                    continue;
                }
                string normalized;
                try { normalized = PathUtil.NormalizeOrThrow(rawText); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    rootDisplay.Add(rawText);
                    rootStatuses.Add(new LocalGlobalSearchRoot(rawText, false, 0, 0, false, Awaf.Core.Loc.T("路径格式无效：") + ex.Message));
                    continue;
                }
                if (pending.Contains(normalized, StringComparer.OrdinalIgnoreCase)) continue;
                pending.Add(normalized);
                rootDisplay.Add(normalized);
            }
            if (capped) warnings.Add(Awaf.Core.Loc.T($"根目录数量超过上限 {MaxGlobalRoots}，已忽略其余目录。"));
            if (pending.Count == 0)
            {
                string failure = rootStatuses.Count > 0 ? Awaf.Core.Loc.T("所有搜索根目录均不可用。") : Awaf.Core.Loc.T("缺少搜索根目录。");
                return new LocalGlobalSearchResult(rawQuery, maxResults, rootDisplay, [], rootStatuses, [], 0, false, "", warnings, failure);
            }
        }

        if (!SearchQuery.TryParse(rawQuery, out SearchQuery parsed, out _))
            return GlobalSearchError(rawQuery, maxResults, rootDisplay, warnings, Awaf.Core.Loc.T("搜索关键字无效。"));

        var sw = Stopwatch.StartNew();
        var candidates = new List<(SearchHit Hit, string Root, bool Indexed)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool truncated = false;
        string filterSummary = "";
        try
        {
            foreach (string root in pending)
            {
                ct.ThrowIfCancellationRequested();
                SearchOutcome outcome;
                bool indexed = false;
                try
                {
                    if (useIndex)
                    {
                        FilenameIndex? index = null;
                        try { index = FilenameIndex.TryLoad(root, indexDirectory, out _); }
                        catch (Exception ex) when (ex is not OutOfMemoryException) { index = null; }
                        try
                        {
                            if (index is not null && index.IsFresh(DateTime.UtcNow, indexTtl))
                            {
                                outcome = FileSearchService.SearchIndex(index, parsed, includeHidden, maxResults, sw.Elapsed, ct);
                                indexed = outcome.Error is null;
                            }
                            else
                            {
                                outcome = FileSearchService.Search(root, rawQuery, includeHidden, maxResults, ct: ct);
                            }
                        }
                        finally
                        {
                            index?.Dispose();
                        }
                    }
                    else
                    {
                        outcome = FileSearchService.Search(root, rawQuery, includeHidden, maxResults, ct: ct);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    outcome = new SearchOutcome(root, rawQuery, [], 0, false, sw.Elapsed, ex.Message);
                }

                if (outcome.Error is not null)
                {
                    rootStatuses.Add(new LocalGlobalSearchRoot(root, false, 0, outcome.DirectoriesScanned, outcome.Truncated, outcome.Error));
                    continue;
                }
                rootStatuses.Add(new LocalGlobalSearchRoot(root, indexed, outcome.Hits.Count, outcome.DirectoriesScanned, outcome.Truncated, null));
                if (outcome.Truncated) truncated = true;
                if (filterSummary.Length == 0 && !string.IsNullOrEmpty(outcome.FilterSummary)) filterSummary = outcome.FilterSummary!;
                if (outcome.Warnings is not null)
                {
                    foreach (string warning in outcome.Warnings)
                        if (!warnings.Contains(warning, StringComparer.Ordinal)) warnings.Add(warning);
                }
                foreach (SearchHit hit in outcome.Hits)
                {
                    if (!seen.Add(hit.Entry.Path)) continue;
                    candidates.Add((hit, outcome.Root, indexed));
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }

        candidates.Sort(static (a, b) =>
        {
            int c = a.Hit.Score.CompareTo(b.Hit.Score);
            if (c != 0) return c;
            c = RelativeDepth(a.Hit.RelativeFolder).CompareTo(RelativeDepth(b.Hit.RelativeFolder));
            if (c != 0) return c;
            c = NaturalStringComparer.Instance.Compare(a.Hit.Entry.Name, b.Hit.Entry.Name);
            if (c != 0) return c;
            c = string.Compare(a.Hit.RelativeFolder, b.Hit.RelativeFolder, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
            c = string.Compare(a.Root, b.Root, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
            return string.Compare(a.Hit.Entry.Path, b.Hit.Entry.Path, StringComparison.OrdinalIgnoreCase);
        });
        if (candidates.Count > maxResults)
        {
            truncated = true;
            candidates.RemoveRange(maxResults, candidates.Count - maxResults);
        }

        var hits = new List<LocalGlobalSearchHit>(candidates.Count);
        foreach (var candidate in candidates)
        {
            FileEntry entry = candidate.Hit.Entry;
            hits.Add(new LocalGlobalSearchHit(
                entry.Name,
                entry.Path,
                candidate.Root,
                candidate.Hit.RelativeFolder,
                entry.IsDirectory,
                entry.IsDirectory ? 0 : entry.Size,
                Iso(entry.Modified),
                entry.Kind.ToString(),
                candidate.Hit.Score,
                candidate.Indexed));
        }
        sw.Stop();

        var indexedRoots = new List<string>();
        bool anySucceeded = false;
        foreach (var status in rootStatuses)
        {
            if (status.Error is not null) continue;
            anySucceeded = true;
            if (status.Indexed) indexedRoots.Add(status.Root);
        }
        string? error = !anySucceeded && rootStatuses.Count > 0 ? Awaf.Core.Loc.T("所有搜索根目录均不可用。") : null;
        return new LocalGlobalSearchResult(
            rawQuery,
            maxResults,
            rootDisplay,
            indexedRoots,
            rootStatuses,
            hits,
            Math.Round(sw.Elapsed.TotalMilliseconds, 3),
            truncated,
            filterSummary,
            warnings,
            error);
    }

    static LocalGlobalSearchResult GlobalSearchError(string query, int maxResults, IReadOnlyList<string> roots, IReadOnlyList<string> warnings, string error) =>
        new(query, maxResults, roots, [], [], [], 0, false, "", warnings, error);

    /// <summary>
    /// Read-only, bounded full-text content search across one or more roots (or all ready fixed drives when
    /// <paramref name="roots"/> is null/empty). Content terms are ANDed case-insensitively; optional Awaf smart
    /// filters (type:/ext:/size:/modified:) narrow the candidate files. Never writes any file or index.
    /// </summary>
    public static LocalContentSearchResult SearchContent(
        string? query,
        IReadOnlyList<string>? roots = null,
        int maxResults = DefaultContentMaxResults,
        bool includeHidden = false,
        CancellationToken ct = default) =>
        SearchContent(query, roots, maxResults, includeHidden, options: null, ct);

    /// <summary>
    /// Structured-options overload of <see cref="SearchContent(string?, IReadOnlyList{string}?, int, bool, CancellationToken)"/>.
    /// Advanced options (regex, fixed strings, case sensitivity, globs, context, timeout, rg override) are honored by
    /// the ripgrep engine and by the managed scan fallback where supported.
    /// </summary>
    public static LocalContentSearchResult SearchContent(
        string? query,
        IReadOnlyList<string>? roots,
        int maxResults,
        bool includeHidden,
        ContentSearchOptions? options,
        CancellationToken ct = default)
    {
        if (options is not null && options.MaxResults != new ContentSearchOptions().MaxResults)
            maxResults = options.MaxResults;
        if (options?.IncludeHidden == true) includeHidden = true;
        maxResults = Math.Clamp(maxResults, 1, MaxContentMaxResults);
        string rawQuery = query ?? "";
        if (string.IsNullOrWhiteSpace(rawQuery))
            return ContentSearchError(rawQuery, maxResults, [], Awaf.Core.Loc.T("缺少搜索关键字或筛选条件。"));

        var warnings = new List<string>();
        var rootDisplay = new List<string>();
        var presetStatuses = new List<LocalGlobalSearchRoot>();
        var pending = new List<string>();
        if (roots is null || roots.Count == 0)
        {
            pending.AddRange(ResolveDefaultGlobalRoots());
            if (pending.Count == 0)
                return ContentSearchError(rawQuery, maxResults, [], Awaf.Core.Loc.T("没有可用的固定磁盘作为搜索范围。"));
            rootDisplay.AddRange(pending);
        }
        else
        {
            bool capped = false;
            foreach (string? raw in roots)
            {
                string rawText = raw ?? "";
                if (pending.Count >= MaxGlobalRoots)
                {
                    capped = true;
                    continue;
                }
                if (string.IsNullOrWhiteSpace(rawText))
                {
                    rootDisplay.Add(rawText);
                    presetStatuses.Add(new LocalGlobalSearchRoot(rawText, false, 0, 0, false, Awaf.Core.Loc.T("搜索根目录路径为空。")));
                    continue;
                }
                string normalized;
                try { normalized = PathUtil.NormalizeOrThrow(rawText); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    rootDisplay.Add(rawText);
                    presetStatuses.Add(new LocalGlobalSearchRoot(rawText, false, 0, 0, false, Awaf.Core.Loc.T("路径格式无效：") + ex.Message));
                    continue;
                }
                if (pending.Contains(normalized, StringComparer.OrdinalIgnoreCase)) continue;
                pending.Add(normalized);
                rootDisplay.Add(normalized);
            }
            if (capped) warnings.Add(Awaf.Core.Loc.T($"根目录数量超过上限 {MaxGlobalRoots}，已忽略其余目录。"));
            if (pending.Count == 0)
            {
                return ContentSearchError(rawQuery, maxResults, rootDisplay, Awaf.Core.Loc.T("所有搜索根目录均不可用。"), presetStatuses, warnings);
            }
        }

        var searchOptions = options is null
            ? new ContentSearchOptions
            {
                IncludeHidden = includeHidden,
                MaxResults = maxResults,
            }
            : CloneContentSearchOptions(options, maxResults, includeHidden);
        ContentSearchOutcome outcome = RipgrepSearchService.Search(pending, rawQuery, searchOptions, progress: null, ct);

        var statuses = new List<LocalGlobalSearchRoot>(presetStatuses.Count + outcome.RootStatuses.Count);
        statuses.AddRange(presetStatuses);
        foreach (ContentSearchRootStatus status in outcome.RootStatuses)
        {
            statuses.Add(new LocalGlobalSearchRoot(
                status.Root, false, status.Hits, status.DirectoriesScanned, status.Truncated, status.Error));
        }

        foreach (string warning in outcome.Warnings)
            if (!warnings.Contains(warning, StringComparer.Ordinal)) warnings.Add(warning);

        var hits = new List<LocalContentSearchHit>(outcome.Hits.Count);
        foreach (ContentSearchHit hit in outcome.Hits)
        {
            FileEntry entry = hit.Entry;
            hits.Add(new LocalContentSearchHit(
                entry.Name,
                entry.Path,
                hit.Root,
                hit.RelativeFolder,
                entry.Size,
                Iso(entry.Modified),
                entry.Kind.ToString(),
                hit.LineNumber,
                hit.Column,
                hit.Snippet,
                hit.MatchedTerm,
                hit.Score)
            {
                ContextBefore = hit.ContextBefore,
                ContextAfter = hit.ContextAfter,
            });
        }

        return new LocalContentSearchResult(
            rawQuery,
            outcome.Terms,
            maxResults,
            rootDisplay,
            statuses,
            hits,
            outcome.ScannedFiles,
            outcome.ScannedBytes,
            outcome.DirectoriesScanned,
            Math.Round(outcome.Elapsed.TotalMilliseconds, 3),
            outcome.Truncated,
            outcome.FilterSummary,
            warnings,
            outcome.Error)
        {
            Engine = outcome.Engine,
            MaxHitsPerFile = Math.Clamp(searchOptions.MaxHitsPerFile, 1, MaxContentMaxHitsPerFile),
        };
    }

    static ContentSearchOptions CloneContentSearchOptions(ContentSearchOptions source, int maxResults, bool includeHidden) => new()
    {
        IncludeHidden = includeHidden,
        MaxResults = maxResults,
        MaxHitsPerFile = Math.Clamp(source.MaxHitsPerFile, 1, MaxContentMaxHitsPerFile),
        MaxFileBytes = source.MaxFileBytes,
        MaxScanBytesPerFile = source.MaxScanBytesPerFile,
        MaxTotalScannedBytes = source.MaxTotalScannedBytes,
        MaxEntries = source.MaxEntries,
        MaxDepth = source.MaxDepth,
        Parallelism = source.Parallelism,
        MaxWarnings = source.MaxWarnings,
        SnippetLength = source.SnippetLength,
        Now = source.Now,
        Regex = source.Regex,
        FixedStrings = source.FixedStrings,
        CaseSensitive = source.CaseSensitive,
        Globs = source.Globs,
        ContextLines = source.ContextLines,
        TimeoutMs = source.TimeoutMs,
        MaxFileSizeBytes = source.MaxFileSizeBytes,
        RipgrepPath = source.RipgrepPath,
        Query = source.Query,
        Roots = source.Roots,
        CancellationToken = source.CancellationToken,
    };

    static LocalContentSearchResult ContentSearchError(
        string query,
        int maxResults,
        IReadOnlyList<string> roots,
        string error,
        IReadOnlyList<LocalGlobalSearchRoot>? statuses = null,
        IReadOnlyList<string>? warnings = null) =>
        new(query, [], maxResults, roots, statuses ?? [], [], 0, 0, 0, 0, false, "", warnings ?? [], error);

    static IReadOnlyList<string> ResolveDefaultGlobalRoots()
    {
        var roots = new List<string>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
                    string root = PathUtil.NormalizeOrThrow(drive.RootDirectory.FullName);
                    if (!roots.Contains(root, StringComparer.OrdinalIgnoreCase)) roots.Add(root);
                }
                catch
                {
                    // Drives can disappear or deny queries while enumerating.
                }
                if (roots.Count >= MaxGlobalRoots) break;
            }
        }
        catch
        {
            // Drive enumeration is best effort.
        }
        return roots;
    }

    static int RelativeDepth(string relativeFolder) =>
        relativeFolder.Length == 0 ? 0 : relativeFolder.Count(c => c == Path.DirectorySeparatorChar) + 1;

    public static LocalFileInfoResult FileInfo(
        string? path,
        bool hash = false,
        CancellationToken ct = default)
    {
        string raw = path ?? "";
        if (string.IsNullOrWhiteSpace(raw))
            return FileInfoError(raw, Awaf.Core.Loc.T("缺少路径参数。"));
        if (!PathUtil.TryNormalize(raw, null, out string full, out string normalizeError))
            return FileInfoError(raw, Awaf.Core.Loc.T("路径格式无效：") + normalizeError);

        bool isDirectory = Directory.Exists(full);
        bool isFile = File.Exists(full);
        if (!isDirectory && !isFile)
            return FileInfoError(full, Awaf.Core.Loc.T($"路径不存在：{full}"));

        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return FileInfoError(full, Awaf.Core.Loc.T("无法访问路径：") + FriendlyIoError(ex));
        }

        FileSystemInfo info = isDirectory ? new DirectoryInfo(full) : new FileInfo(full);
        FileEntry entry = DirectoryLister.FromInfo(info, attributes);

        var attributeNames = new List<string>();
        foreach (FileAttributes flag in s_attributeOrder)
        {
            if ((attributes & flag) == flag) attributeNames.Add(flag.ToString());
        }

        string? hashValue = null;
        string? hashAlgorithm = null;
        string? error = null;
        if (hash)
        {
            if (entry.IsDirectory)
            {
                error = Awaf.Core.Loc.T("文件夹不支持计算哈希，请指定文件路径。");
            }
            else if (entry.IsReparsePoint)
            {
                error = Awaf.Core.Loc.T("不支持对符号链接或重解析点计算哈希。");
            }
            else if (entry.Size > MaxHashBytes)
            {
                error = Awaf.Core.Loc.T($"文件大小（{entry.Size} 字节）超过哈希计算上限（{MaxHashBytes} 字节），无法计算 SHA-256。");
            }
            else
            {
                try
                {
                    hashValue = ComputeSha256(full, ct);
                    hashAlgorithm = "SHA-256";
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    error = Awaf.Core.Loc.T("计算文件哈希失败：") + FriendlyIoError(ex);
                }
            }
        }

        return new LocalFileInfoResult(
            entry.Path,
            true,
            entry.IsDirectory,
            entry.IsDirectory ? 0 : entry.Size,
            Iso(entry.Created),
            Iso(entry.Modified),
            entry.IsHidden,
            entry.IsSystem,
            entry.IsReparsePoint,
            attributeNames,
            entry.Kind.ToString(),
            entry.Extension,
            entry.LinkTarget,
            hashValue,
            hashAlgorithm,
            error);
    }

    static LocalFileInfoResult FileInfoError(string path, string error) =>
        new(path, false, false, 0, null, null, false, false, false, [], null, null, null, null, null, error);

    static string ComputeSha256(string path, CancellationToken ct)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 80 * 1024, FileOptions.SequentialScan);
        byte[] buffer = new byte[80 * 1024];
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int read = stream.Read(buffer, 0, buffer.Length);
            if (read <= 0) break;
            hasher.AppendData(buffer, 0, read);
        }
        byte[] digest = hasher.GetHashAndReset();
        return Convert.ToHexStringLower(digest);
    }

    public static LocalReadTextResult ReadText(
        string? path,
        int maxChars = DefaultReadTextChars,
        CancellationToken ct = default)
    {
        maxChars = Math.Clamp(maxChars, 1, MaxReadTextChars);
        string raw = path ?? "";
        if (string.IsNullOrWhiteSpace(raw))
            return ReadTextError(raw, Awaf.Core.Loc.T("缺少路径参数。"));
        if (!PathUtil.TryNormalize(raw, null, out string full, out string normalizeError))
            return ReadTextError(raw, Awaf.Core.Loc.T("路径格式无效：") + normalizeError);

        if (Directory.Exists(full))
            return ReadTextError(full, Awaf.Core.Loc.T($"路径“{full}”是文件夹，无法作为文本读取。"));
        if (!File.Exists(full))
            return ReadTextError(full, Awaf.Core.Loc.T($"文件不存在：{full}"));

        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return ReadTextError(full, Awaf.Core.Loc.T("无法访问文件：") + FriendlyIoError(ex));
        }
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            return ReadTextError(full, Awaf.Core.Loc.T("不支持读取符号链接或重解析点，请指定实际文件路径。"));
        if ((attributes & FileAttributes.Directory) != 0)
            return ReadTextError(full, Awaf.Core.Loc.T("路径是文件夹，无法作为文本读取。"));

        string name = Path.GetFileName(full);
        if (FileClassifier.Classify(name, isDirectory: false) == FileKind.Archive || ArchiveService.IsSupportedArchive(full))
            return ReadTextError(full, Awaf.Core.Loc.T("不支持直接读取压缩包内容，请使用 awaf_list_archive 查看条目。"));

        long totalBytes;
        try
        {
            totalBytes = new FileInfo(full).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return ReadTextError(full, Awaf.Core.Loc.T("无法读取文件信息：") + FriendlyIoError(ex));
        }

        byte[] buffer = new byte[MaxReadTextBytes];
        int bytesRead = 0;
        try
        {
            using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 80 * 1024, FileOptions.SequentialScan);
            while (bytesRead < buffer.Length)
            {
                ct.ThrowIfCancellationRequested();
                int read = stream.Read(buffer, bytesRead, buffer.Length - bytesRead);
                if (read <= 0) break;
                bytesRead += read;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return ReadTextError(full, Awaf.Core.Loc.T("读取文件失败：") + FriendlyIoError(ex));
        }

        bool bytesTruncated = totalBytes > bytesRead;
        bool textLike = FileClassifier.IsTextLike(name);
        if (!TryDecodeText(buffer, bytesRead, bytesTruncated, textLike, out string text, out string encodingName, out string? decodeError))
            return ReadTextError(full, decodeError ?? Awaf.Core.Loc.T("文件不是可读取的文本文件。"));

        bool charsTruncated = text.Length > maxChars;
        if (charsTruncated)
        {
            int cut = maxChars;
            if (cut > 0 && char.IsHighSurrogate(text[cut - 1])) cut--;
            text = text[..cut];
        }

        return new LocalReadTextResult(
            full,
            text,
            bytesTruncated || charsTruncated,
            totalBytes,
            bytesRead,
            encodingName,
            null);
    }

    static LocalReadTextResult ReadTextError(string path, string error) =>
        new(path, "", false, 0, 0, "", error);

    static bool TryDecodeText(byte[] buffer, int length, bool truncatedBytes, bool textLike, out string text, out string encodingName, out string? error)
    {
        text = "";
        encodingName = "utf-8";
        error = null;
        if (length == 0) return true;

        int offset = 0;
        int unitSize = 1;
        Encoding? encoding = null;
        ReadOnlySpan<byte> bytes = buffer.AsSpan(0, length);

        if (length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
        {
            encoding = new UTF32Encoding(bigEndian: false, byteOrderMark: false, throwOnInvalidCharacters: true);
            encodingName = "utf-32-le";
            offset = 4;
            unitSize = 4;
        }
        else if (length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF)
        {
            encoding = new UTF32Encoding(bigEndian: true, byteOrderMark: false, throwOnInvalidCharacters: true);
            encodingName = "utf-32-be";
            offset = 4;
            unitSize = 4;
        }
        else if (length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            encoding = s_utf8Strict;
            encodingName = "utf-8-bom";
            offset = 3;
        }
        else if (length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true);
            encodingName = "utf-16-le";
            offset = 2;
            unitSize = 2;
        }
        else if (length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            encoding = new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true);
            encodingName = "utf-16-be";
            offset = 2;
            unitSize = 2;
        }

        if (encoding is not null)
        {
            ReadOnlySpan<byte> body = bytes[offset..];
            if (truncatedBytes)
            {
                if (unitSize > 1)
                {
                    int remainder = body.Length % unitSize;
                    if (remainder != 0) body = body[..^remainder];
                }
                else if (encodingName == "utf-8-bom")
                {
                    int trimmed = TrimIncompleteUtf8(body);
                    if (trimmed > 0 && trimmed < body.Length) body = body[..trimmed];
                }
            }
            try
            {
                text = encoding.GetString(body);
            }
            catch (DecoderFallbackException)
            {
                error = Awaf.Core.Loc.T("文件文本编码无效或已损坏，无法解码。");
                return false;
            }
            return ValidateDecodedText(text, out error);
        }

        // No BOM: reject NUL and binary control bytes before trying to decode.
        for (int i = 0; i < length; i++)
        {
            byte b = bytes[i];
            if (b == 0 || (b < 0x20 && b != 0x09 && b != 0x0A && b != 0x0C && b != 0x0D))
            {
                error = Awaf.Core.Loc.T("文件包含二进制数据或控制字符，无法作为文本读取。");
                return false;
            }
        }

        ReadOnlySpan<byte> payload = bytes;
        if (truncatedBytes)
        {
            int trimmed = TrimIncompleteUtf8(payload);
            if (trimmed > 0 && trimmed < payload.Length) payload = payload[..trimmed];
        }

        try
        {
            text = s_utf8Strict.GetString(payload);
            encodingName = "utf-8";
        }
        catch (DecoderFallbackException)
        {
            if (!textLike)
            {
                error = Awaf.Core.Loc.T("文件不是有效的 UTF-8 文本或可能是二进制文件。");
                return false;
            }
            text = DecodeFallback(payload);
            encodingName = "ansi";
        }
        return ValidateDecodedText(text, out error);
    }

    static bool ValidateDecodedText(string value, out string? error)
    {
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\0' || c == '\u007F' || (c < 0x20 && c != '\t' && c != '\n' && c != '\r' && c != '\f'))
            {
                error = Awaf.Core.Loc.T("文件包含二进制数据或控制字符，无法作为文本读取。");
                return false;
            }
        }
        error = null;
        return true;
    }

    static string DecodeFallback(ReadOnlySpan<byte> payload)
    {
        try
        {
            int codePage = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
            if (codePage > 0)
            {
                Encoding encoding = Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                return encoding.GetString(payload);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            // Code page provider is unavailable on this platform; fall back to a replacement decode.
        }
        return Encoding.UTF8.GetString(payload);
    }

    static int TrimIncompleteUtf8(ReadOnlySpan<byte> bytes)
    {
        int len = bytes.Length;
        if (len == 0) return 0;
        int i = len - 1;
        int continuation = 0;
        while (i >= 0 && (bytes[i] & 0xC0) == 0x80)
        {
            continuation++;
            i--;
            if (continuation > 3) return len;
        }
        if (i < 0) return len;
        byte lead = bytes[i];
        int needed = lead < 0x80 ? 1
            : (lead & 0xE0) == 0xC0 ? 2
            : (lead & 0xF0) == 0xE0 ? 3
            : (lead & 0xF8) == 0xF0 ? 4
            : 1;
        int available = 1 + continuation;
        return available < needed ? i : len;
    }

    public static LocalArchiveResult ListArchive(
        string? path,
        int limit = DefaultArchiveLimit,
        CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, MaxArchiveLimit);
        string raw = path ?? "";
        if (string.IsNullOrWhiteSpace(raw))
            return ArchiveError(raw, null, Awaf.Core.Loc.T("缺少压缩包路径参数。"));

        ArchiveListResult listing = ArchiveService.List(raw, limit, 20000, ct);
        string? format = FormatName(listing.Format);
        if (!listing.Succeeded)
            return ArchiveError(listing.Path, format, listing.Error ?? listing.Message);

        var entries = new List<LocalArchiveEntry>(Math.Min(listing.Entries.Count, limit));
        foreach (ArchiveEntryInfo entry in listing.Entries)
        {
            entries.Add(new LocalArchiveEntry(
                entry.Name,
                entry.IsDirectory,
                entry.Size,
                entry.CompressedSize,
                entry.Unsafe,
                entry.Special));
        }
        double ratio = listing.TotalCompressedBytes > 0
            ? Math.Round((double)listing.TotalUncompressedBytes / listing.TotalCompressedBytes, 3)
            : 0;
        return new LocalArchiveResult(
            listing.Path,
            format,
            entries,
            listing.TotalEntries,
            listing.FileCount,
            listing.DirectoryCount,
            listing.TotalUncompressedBytes,
            listing.TotalCompressedBytes,
            ratio,
            listing.Truncated,
            null);
    }

    static LocalArchiveResult ArchiveError(string path, string? format, string error) =>
        new(path, format, [], 0, 0, 0, 0, 0, 0, false, error);

    static string? FormatName(ArchiveFormat? format) => format switch
    {
        ArchiveFormat.Zip => "zip",
        ArchiveFormat.Tar => "tar",
        ArchiveFormat.TarGz => "tar.gz",
        ArchiveFormat.GZip => "gzip",
        _ => null,
    };

    static string Iso(DateTime value) => value.ToString("O", CultureInfo.InvariantCulture);

    static string FriendlyIoError(Exception ex) => ex switch
    {
        UnauthorizedAccessException => Awaf.Core.Loc.T("没有权限访问该位置。"),
        DirectoryNotFoundException => Awaf.Core.Loc.T("文件夹不存在或已被移动。"),
        FileNotFoundException => Awaf.Core.Loc.T("文件不存在或已被移动。"),
        PathTooLongException => Awaf.Core.Loc.T("路径过长。"),
        IOException => ex.Message,
        NotSupportedException => ex.Message,
        _ => ex.Message,
    };
}

/// <summary>NativeAOT-safe manual JSON serialization for local tool results (no reflection).</summary>
public static class LocalJson
{
    static readonly JsonWriterOptions s_options = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Error(string message) =>
        Write(w =>
        {
            w.WriteStartObject();
            w.WriteString("error", message);
            w.WriteEndObject();
        });

    public static string Serialize(LocalListDirectoryResult result) =>
        Write(w =>
        {
            w.WriteStartObject();
            w.WriteString("path", result.Path);
            w.WriteNumber("total", result.Total);
            w.WriteNumber("shown", result.Shown);
            w.WriteNumber("hiddenCount", result.HiddenCount);
            w.WriteBoolean("truncated", result.Truncated);
            WriteStringOrNull(w, "error", result.Error);
            w.WriteStartArray("entries");
            foreach (LocalDirectoryEntry entry in result.Entries)
            {
                w.WriteStartObject();
                w.WriteString("name", entry.Name);
                w.WriteString("path", entry.Path);
                w.WriteBoolean("isDirectory", entry.IsDirectory);
                w.WriteNumber("size", entry.Size);
                w.WriteString("modified", entry.Modified);
                WriteStringOrNull(w, "extension", entry.Extension);
                w.WriteString("kind", entry.Kind);
                w.WriteBoolean("isHidden", entry.IsHidden);
                w.WriteBoolean("isSystem", entry.IsSystem);
                w.WriteBoolean("isReparsePoint", entry.IsReparsePoint);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        });

    public static string Serialize(LocalSearchResult result) =>
        Write(w =>
        {
            w.WriteStartObject();
            w.WriteString("root", result.Root);
            w.WriteString("query", result.Query);
            w.WriteNumber("directoriesScanned", result.DirectoriesScanned);
            w.WriteNumber("elapsedMs", result.ElapsedMs);
            w.WriteBoolean("truncated", result.Truncated);
            w.WriteBoolean("indexed", result.Indexed);
            w.WriteString("filterSummary", result.FilterSummary);
            w.WriteStartArray("warnings");
            foreach (string warning in result.Warnings) w.WriteStringValue(warning);
            w.WriteEndArray();
            WriteStringOrNull(w, "error", result.Error);
            w.WriteStartArray("hits");
            foreach (LocalSearchHit hit in result.Hits)
            {
                w.WriteStartObject();
                w.WriteString("name", hit.Name);
                w.WriteString("path", hit.Path);
                w.WriteString("relativeFolder", hit.RelativeFolder);
                w.WriteBoolean("isDirectory", hit.IsDirectory);
                w.WriteNumber("size", hit.Size);
                w.WriteString("modified", hit.Modified);
                w.WriteString("kind", hit.Kind);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        });

    public static string Serialize(LocalGlobalSearchResult result) =>
        Write(w =>
        {
            w.WriteStartObject();
            w.WriteString("query", result.Query);
            w.WriteNumber("maxResults", result.MaxResults);
            w.WriteStartArray("roots");
            foreach (string root in result.Roots) w.WriteStringValue(root);
            w.WriteEndArray();
            w.WriteStartArray("indexed");
            foreach (string root in result.IndexedRoots) w.WriteStringValue(root);
            w.WriteEndArray();
            w.WriteStartArray("rootErrors");
            foreach (LocalGlobalSearchRoot status in result.RootStatuses)
            {
                if (status.Error is null) continue;
                w.WriteStartObject();
                w.WriteString("root", status.Root);
                w.WriteString("error", status.Error);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("rootStatuses");
            foreach (LocalGlobalSearchRoot status in result.RootStatuses)
            {
                w.WriteStartObject();
                w.WriteString("root", status.Root);
                w.WriteBoolean("indexed", status.Indexed);
                w.WriteNumber("hits", status.Hits);
                w.WriteNumber("directoriesScanned", status.DirectoriesScanned);
                w.WriteBoolean("truncated", status.Truncated);
                WriteStringOrNull(w, "error", status.Error);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteNumber("elapsedMs", result.ElapsedMs);
            w.WriteBoolean("truncated", result.Truncated);
            w.WriteString("filterSummary", result.FilterSummary);
            w.WriteStartArray("warnings");
            foreach (string warning in result.Warnings) w.WriteStringValue(warning);
            w.WriteEndArray();
            WriteStringOrNull(w, "error", result.Error);
            w.WriteStartArray("hits");
            foreach (LocalGlobalSearchHit hit in result.Hits)
            {
                w.WriteStartObject();
                w.WriteString("name", hit.Name);
                w.WriteString("path", hit.Path);
                w.WriteString("root", hit.Root);
                w.WriteString("relativeFolder", hit.RelativeFolder);
                w.WriteBoolean("isDirectory", hit.IsDirectory);
                w.WriteNumber("size", hit.Size);
                w.WriteString("modified", hit.Modified);
                w.WriteString("kind", hit.Kind);
                w.WriteNumber("score", hit.Score);
                w.WriteBoolean("indexed", hit.Indexed);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        });

    public static string Serialize(LocalContentSearchResult result) =>
        Write(w =>
        {
            w.WriteStartObject();
            w.WriteString("query", result.Query);
            w.WriteString("engine", result.Engine);
            w.WriteStartArray("terms");
            foreach (string term in result.Terms) w.WriteStringValue(term);
            w.WriteEndArray();
            w.WriteNumber("maxResults", result.MaxResults);
            w.WriteNumber("maxHitsPerFile", result.MaxHitsPerFile);
            w.WriteStartArray("roots");
            foreach (string root in result.Roots) w.WriteStringValue(root);
            w.WriteEndArray();
            w.WriteStartArray("rootErrors");
            foreach (LocalGlobalSearchRoot status in result.RootStatuses)
            {
                if (status.Error is null) continue;
                w.WriteStartObject();
                w.WriteString("root", status.Root);
                w.WriteString("error", status.Error);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("rootStatuses");
            foreach (LocalGlobalSearchRoot status in result.RootStatuses)
            {
                w.WriteStartObject();
                w.WriteString("root", status.Root);
                w.WriteNumber("hits", status.Hits);
                w.WriteNumber("directoriesScanned", status.DirectoriesScanned);
                w.WriteBoolean("truncated", status.Truncated);
                WriteStringOrNull(w, "error", status.Error);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteNumber("scannedFiles", result.ScannedFiles);
            w.WriteNumber("scannedBytes", result.ScannedBytes);
            w.WriteNumber("directoriesScanned", result.DirectoriesScanned);
            w.WriteNumber("elapsedMs", result.ElapsedMs);
            w.WriteBoolean("truncated", result.Truncated);
            w.WriteString("filterSummary", result.FilterSummary);
            w.WriteStartArray("warnings");
            foreach (string warning in result.Warnings) w.WriteStringValue(warning);
            w.WriteEndArray();
            WriteStringOrNull(w, "error", result.Error);
            w.WriteStartArray("hits");
            foreach (LocalContentSearchHit hit in result.Hits)
            {
                w.WriteStartObject();
                w.WriteString("name", hit.Name);
                w.WriteString("path", hit.Path);
                w.WriteString("root", hit.Root);
                w.WriteString("relativeFolder", hit.RelativeFolder);
                w.WriteString("kind", hit.Kind);
                w.WriteNumber("size", hit.Size);
                w.WriteString("modified", hit.Modified);
                w.WriteNumber("line", hit.Line);
                w.WriteNumber("column", hit.Column);
                w.WriteString("snippet", hit.Snippet);
                w.WriteString("matchedTerm", hit.MatchedTerm);
                w.WriteStartArray("contextBefore");
                foreach (string line in hit.ContextBefore) w.WriteStringValue(line);
                w.WriteEndArray();
                w.WriteStartArray("contextAfter");
                foreach (string line in hit.ContextAfter) w.WriteStringValue(line);
                w.WriteEndArray();
                w.WriteNumber("score", hit.Score);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        });

    public static string Serialize(LocalFileInfoResult result) =>
        Write(w =>
        {
            w.WriteStartObject();
            w.WriteString("path", result.Path);
            w.WriteBoolean("exists", result.Exists);
            w.WriteBoolean("isDirectory", result.IsDirectory);
            w.WriteNumber("size", result.Size);
            WriteStringOrNull(w, "created", result.Created);
            WriteStringOrNull(w, "modified", result.Modified);
            w.WriteBoolean("isHidden", result.IsHidden);
            w.WriteBoolean("isSystem", result.IsSystem);
            w.WriteBoolean("isReparsePoint", result.IsReparsePoint);
            w.WriteStartArray("attributes");
            foreach (string attribute in result.Attributes) w.WriteStringValue(attribute);
            w.WriteEndArray();
            WriteStringOrNull(w, "kind", result.Kind);
            WriteStringOrNull(w, "extension", result.Extension);
            WriteStringOrNull(w, "linkTarget", result.LinkTarget);
            WriteStringOrNull(w, "hash", result.Hash);
            WriteStringOrNull(w, "hashAlgorithm", result.HashAlgorithm);
            WriteStringOrNull(w, "error", result.Error);
            w.WriteEndObject();
        });

    public static string Serialize(LocalReadTextResult result) =>
        Write(w =>
        {
            w.WriteStartObject();
            w.WriteString("path", result.Path);
            w.WriteString("text", result.Text);
            w.WriteBoolean("truncated", result.Truncated);
            w.WriteNumber("byteCount", result.ByteCount);
            w.WriteNumber("bytesRead", result.BytesRead);
            w.WriteString("encoding", result.Encoding);
            WriteStringOrNull(w, "error", result.Error);
            w.WriteEndObject();
        });

    public static string Serialize(LocalArchiveResult result) =>
        Write(w =>
        {
            w.WriteStartObject();
            w.WriteString("path", result.Path);
            WriteStringOrNull(w, "format", result.Format);
            w.WriteNumber("totalEntries", result.TotalEntries);
            w.WriteNumber("fileCount", result.FileCount);
            w.WriteNumber("directoryCount", result.DirectoryCount);
            w.WriteNumber("totalUncompressedBytes", result.TotalUncompressedBytes);
            w.WriteNumber("totalCompressedBytes", result.TotalCompressedBytes);
            w.WriteNumber("compressionRatio", result.CompressionRatio);
            w.WriteBoolean("truncated", result.Truncated);
            WriteStringOrNull(w, "error", result.Error);
            w.WriteStartArray("entries");
            foreach (LocalArchiveEntry entry in result.Entries)
            {
                w.WriteStartObject();
                w.WriteString("name", entry.Name);
                w.WriteBoolean("isDirectory", entry.IsDirectory);
                w.WriteNumber("size", entry.Size);
                w.WriteNumber("compressedSize", entry.CompressedSize);
                w.WriteBoolean("unsafe", entry.Unsafe);
                w.WriteBoolean("special", entry.Special);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        });

    static void WriteStringOrNull(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null) writer.WriteNull(name);
        else writer.WriteString(name, value);
    }

    static string Write(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream(256);
        using (var writer = new Utf8JsonWriter(stream, s_options))
        {
            write(writer);
        }
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }
}
