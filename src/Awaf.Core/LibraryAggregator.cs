using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace Awaf.Core;

/// <summary>Per-source outcome of an aggregated library scan (counts, truncation and first error).</summary>
public sealed record LibrarySourceStatus(
    string Path,
    bool Exists,
    int MatchedFiles,
    int ScannedFiles,
    int IgnoredFiles,
    int HiddenSkipped,
    int LinksSkipped,
    bool Truncated,
    string? Error);

/// <summary>Immutable result of recursively aggregating all source folders of one library category.</summary>
public sealed record LibraryAggregateResult(
    string CollectionId,
    IReadOnlyList<FileEntry> Entries,
    IReadOnlyList<LibrarySourceStatus> Sources,
    IReadOnlyList<string> Errors,
    bool Truncated,
    int ScannedFiles,
    int IgnoredFiles,
    int HiddenSkipped,
    int LinksSkipped,
    TimeSpan Elapsed)
{
    public int Count => Entries.Count;
}

/// <summary>Immutable snapshot of an open aggregated library view (used by the store and UI).</summary>
public sealed record LibraryListing(
    string CollectionId,
    string Location,
    string Label,
    IReadOnlyList<string> Sources,
    IReadOnlyList<FileEntry> Entries,
    IReadOnlyList<LibrarySourceStatus> SourceStatuses,
    IReadOnlyList<string> Errors,
    bool Truncated,
    bool Loading,
    TimeSpan Elapsed,
    DateTime LoadedAt,
    string? Error = null)
{
    public bool Success => Error is null;
    public int TotalCount => Entries.Count;
    public int SourceCount => Sources.Count;

    public static LibraryListing LoadingState(string collectionId, string location, string label, IReadOnlyList<string> sources) =>
        new(collectionId, location, label, sources, [], [], [], false, true, TimeSpan.Zero, DateTime.MinValue);

    public static LibraryListing ErrorState(string collectionId, string location, string label, IReadOnlyList<string> sources, string error, TimeSpan elapsed = default) =>
        new(collectionId, location, label, sources, [], [], [], false, false, elapsed, DateTime.Now, error);
}

/// <summary>
/// Recursively collects files from a library category's source folders and filters them by kind.
/// Skips reparse points (symlinks/junctions) so loops are impossible, honours hidden/system flags,
/// dedupes by full path (case-insensitive) and bounds both output (20k matched files) and visited work.
/// Never throws for missing/inaccessible folders; those are reported per source.
/// </summary>
public static class LibraryAggregator
{
    public const int DefaultMaxFiles = 20_000;
    public const int DefaultMaxDepth = 16;
    public const int DefaultMaxScannedEntries = 200_000;

    [SuppressMessage("Design", "CA1068:CancellationToken parameters must come last", Justification = "Options follow the cancellation token in this public API; callers may pass ct positionally.")]
    public static LibraryAggregateResult Aggregate(
        LibraryCollection collection,
        bool includeHidden = false,
        CancellationToken ct = default,
        int maxFiles = DefaultMaxFiles,
        int maxDepth = DefaultMaxDepth,
        int maxScannedEntries = DefaultMaxScannedEntries)
    {
        ArgumentNullException.ThrowIfNull(collection);
        return Aggregate(collection.Id, collection.Directories, includeHidden, ct, maxFiles, maxDepth, maxScannedEntries);
    }

    [SuppressMessage("Design", "CA1068:CancellationToken parameters must come last", Justification = "Options follow the cancellation token in this public API; callers may pass ct positionally.")]
    public static LibraryAggregateResult Aggregate(
        string collectionId,
        IReadOnlyList<string>? sources,
        bool includeHidden = false,
        CancellationToken ct = default,
        int maxFiles = DefaultMaxFiles,
        int maxDepth = DefaultMaxDepth,
        int maxScannedEntries = DefaultMaxScannedEntries)
    {
        string id = LibraryCatalog.NormalizeId(collectionId);
        ct.ThrowIfCancellationRequested();
        var sw = Stopwatch.StartNew();
        var entries = new List<FileEntry>();
        var statuses = new List<LibrarySourceStatus>();
        var errors = new List<string>();
        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int totalScanned = 0, totalIgnored = 0, totalHidden = 0, totalLinks = 0;
        bool truncated = false;
        bool stopAll = false;
        if (maxFiles < 0) maxFiles = 0;
        if (maxDepth < 0) maxDepth = 0;
        if (maxScannedEntries <= 0) maxScannedEntries = 1;

        if (sources is not null)
        {
            foreach (string? rawSource in sources)
            {
                ct.ThrowIfCancellationRequested();
                if (stopAll) break;
                if (string.IsNullOrWhiteSpace(rawSource)) continue;
                if (!LibraryCatalog.TryNormalizeSource(rawSource, out string source, out string formatError))
                {
                    statuses.Add(new LibrarySourceStatus(rawSource, false, 0, 0, 0, 0, 0, false, formatError));
                    errors.Add($"{rawSource}: {formatError}");
                    continue;
                }
                if (!seenSources.Add(source)) continue;

                int matched = 0, scanned = 0, ignored = 0, hidden = 0, links = 0;
                bool sourceTruncated = false;
                string? error = null;
                bool exists = Directory.Exists(source);
                if (!exists)
                {
                    // A file path is reported separately from a missing folder to help diagnose sources.
                    string message = File.Exists(source) ? Awaf.Core.Loc.T("来源不是文件夹") : Awaf.Core.Loc.T("文件夹不存在");
                    statuses.Add(new LibrarySourceStatus(source, false, 0, 0, 0, 0, 0, false, message));
                    errors.Add($"{source}: {message}");
                    continue;
                }

                var stack = new Stack<(string Path, int Depth)>();
                stack.Push((source, 0));
                while (stack.Count > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    var (directory, depth) = stack.Pop();
                    try
                    {
                        foreach (var entry in DirectoryLister.EnumerateChildren(directory, ct))
                        {
                            ct.ThrowIfCancellationRequested();
                            // Never follow symlinks / junctions (files or directories) to avoid loops leaving the source.
                            if (entry.IsReparsePoint) { links++; totalLinks++; continue; }
                            if (!includeHidden && (entry.IsHidden || entry.IsSystem)) { hidden++; totalHidden++; continue; }
                            if (entry.IsDirectory)
                            {
                                if (depth >= maxDepth)
                                {
                                    sourceTruncated = true;
                                    continue;
                                }
                                stack.Push((entry.Path, depth + 1));
                                continue;
                            }

                            if (totalScanned >= maxScannedEntries)
                            {
                                sourceTruncated = true;
                                stopAll = true;
                                stack.Clear();
                                break;
                            }
                            totalScanned++;
                            scanned++;
                            if (!LibraryCatalog.MatchesCategory(id, entry.Kind)) { ignored++; totalIgnored++; continue; }
                            if (!seenFiles.Add(entry.Path)) continue;
                            if (entries.Count >= maxFiles)
                            {
                                sourceTruncated = true;
                                stopAll = true;
                                stack.Clear();
                                break;
                            }
                            entries.Add(entry);
                            matched++;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        error ??= DirectoryLister.FriendlyError(ex);
                    }
                    if (stopAll) break;
                }

                if (sourceTruncated) truncated = true;
                statuses.Add(new LibrarySourceStatus(source, true, matched, scanned, ignored, hidden, links, sourceTruncated, error));
                if (error is not null) errors.Add($"{source}: {error}");
                if (stopAll) break;
            }
        }

        sw.Stop();
        return new LibraryAggregateResult(
            id,
            entries,
            statuses,
            errors,
            truncated,
            totalScanned,
            totalIgnored,
            totalHidden,
            totalLinks,
            sw.Elapsed);
    }
}
