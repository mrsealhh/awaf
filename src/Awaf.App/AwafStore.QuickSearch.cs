using System.Diagnostics;
using System.Globalization;
using System.Text;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;
using QuickSearchModeValue = Awaf.App.QuickSearchMode;

namespace Awaf.App;

/// <summary>Quick search mode: filename index search or bounded full-text content search.</summary>
public enum QuickSearchMode
{
    FileName,
    Content,
}

/// <summary>One result of the global quick search overlay.</summary>
public sealed record QuickSearchHit(FileEntry Entry, string Root, string RelativeFolder, int Score, bool FromIndex)
{
    public string Name => Entry.Name;
    public string Path => Entry.Path;
    public bool IsDirectory => Entry.IsDirectory;
}

/// <summary>Per-root diagnostic snapshot of the latest quick search.</summary>
public sealed record QuickSearchRootStatus(string Root, bool Searched, bool Indexed, int Hits, int DirectoriesScanned, bool Truncated, string? Error);

public sealed partial class AwafStore
{
    public const int DefaultQuickSearchLimit = 200;
    public const int MaxQuickSearchLimit = 500;
    public const int QuickSearchDebounceMs = 120;
    public const int QuickSearchContentDebounceMs = 180;
    public const int MaxQuickSearchRoots = 16;
    public const int QuickSearchPageSize = 8;
    public const int MaxQuickSearchContentContextLines = 3;
    public const int DefaultQuickSearchContentMaxHitsPerFile = SavedSearch.DefaultContentMaxHitsPerFile;
    public const int MaxQuickSearchContentMaxHitsPerFile = SavedSearch.MaxContentMaxHitsPerFile;
    public const int MaxQuickSearchContentGlobs = ContentGlobRules.MaxGlobPatterns;
    public const int MaxQuickSearchContentGlobLength = ContentGlobRules.MaxGlobLength;
    public const int MaxQuickSearchContentGlobsInputLength = ContentGlobRules.MaxGlobInputLength;
    /// <summary>Allowed per-file hit counts cycled by the quick search content options button.</summary>
    public static readonly int[] QuickSearchContentMaxHitsPerFileOptions = [1, 2, 3, 5];

    // ---- Quick search reactive state -------------------------------------------------------------------

    public State<bool> QuickSearchOpen { get; } = new(false);
    public State<QuickSearchMode> QuickSearchMode { get; } = new(QuickSearchModeValue.FileName);
    public State<string> QuickSearchQuery { get; } = new("");
    public State<string> QuickSearchLastQuery { get; } = new("");
    public State<IReadOnlyList<QuickSearchHit>> QuickSearchResults { get; } = new(Array.Empty<QuickSearchHit>());
    public State<IReadOnlyList<ContentSearchHit>> QuickSearchContentResults { get; } = new(Array.Empty<ContentSearchHit>());
    public State<int> QuickSearchContentScannedFiles { get; } = new(0);
    public State<IReadOnlyList<SavedSearch>> SavedSearches { get; } = new(Array.Empty<SavedSearch>());
    public State<int> SavedSearchesVersion { get; } = new(0);
    public State<bool> QuickSearchSaveBarOpen { get; } = new(false);
    public State<string> QuickSearchSaveName { get; } = new("");
    public Ref<Element> QuickSearchSaveInputRef { get; } = new();
    readonly List<SavedSearch> _savedSearches = [];
    public State<bool> QuickSearchLoading { get; } = new(false);
    public State<bool> QuickSearchIndexing { get; } = new(false);
    public State<int> QuickSearchSelectedIndex { get; } = new(0);
    public State<int> QuickSearchVersion { get; } = new(0);
    public State<IReadOnlyList<QuickSearchRootStatus>> QuickSearchRootStatuses { get; } = new(Array.Empty<QuickSearchRootStatus>());
    public State<string> QuickSearchActiveRoot { get; } = new("");
    public State<int> QuickSearchProgressEntries { get; } = new(0);
    public State<int> QuickSearchProgressDirectories { get; } = new(0);
    public State<string> QuickSearchProgressFolder { get; } = new("");
    public State<double> QuickSearchElapsedMs { get; } = new(0);
    public State<bool> QuickSearchTruncated { get; } = new(false);
    public State<IReadOnlyList<string>> QuickSearchWarnings { get; } = new(Array.Empty<string>());
    public State<int> QuickSearchSearchedRoots { get; } = new(0);
    public State<int> QuickSearchIndexedRoots { get; } = new(0);
    public State<int> QuickSearchTotalRoots { get; } = new(0);
    public State<string> QuickSearchScopeLabel { get; } = new(Awaf.Core.Loc.T("固定磁盘"));
    public State<string?> QuickSearchError { get; } = new((string?)null);
    public Ref<Element> QuickSearchInputRef { get; } = new();
    public Ref<Element> QuickSearchGlobsInputRef { get; } = new();

    // ---- Quick search content advanced options --------------------------------------------------------

    public State<bool> QuickSearchContentRegex { get; } = new(false);
    public State<bool> QuickSearchContentCaseSensitive { get; } = new(false);
    public State<bool> QuickSearchContentFixed { get; } = new(false);
    public State<int> QuickSearchContentContextLines { get; } = new(0);
    public State<string> QuickSearchContentGlobs { get; } = new("");
    public State<string> QuickSearchContentEngine { get; } = new("");
    public State<int> QuickSearchContentMaxHitsPerFile { get; } = new(DefaultQuickSearchContentMaxHitsPerFile);

    /// <summary>True when regex mode is enabled and not overridden by fixed-string mode.</summary>
    public bool QuickSearchContentRegexEffective =>
        QuickSearchContentRegex.Peek() && !QuickSearchContentFixed.Peek();

    /// <summary>Sanitized, bounded effective per-file hit count (1..20; default 1 gains classic one-hit-per-file behavior).</summary>
    public int QuickSearchContentMaxHitsEffective
    {
        get
        {
            int value = QuickSearchContentMaxHitsPerFile.Peek();
            if (value <= 0) return DefaultQuickSearchContentMaxHitsPerFile;
            return Math.Clamp(value, 1, MaxQuickSearchContentMaxHitsPerFile);
        }
    }

    /// <summary>Alias of <see cref="QuickSearchContentMaxHitsEffective"/> for callers that spell out the state name.</summary>
    public int QuickSearchContentMaxHitsPerFileEffective => QuickSearchContentMaxHitsEffective;

    /// <summary>Sanitized include/exclude glob patterns parsed from <see cref="QuickSearchContentGlobs"/>.</summary>
    public IReadOnlyList<string> QuickSearchContentGlobList => ParseQuickSearchGlobs(QuickSearchContentGlobs.Peek());

    /// <summary>Short human-readable summary of the active content-mode options (empty when all defaults).</summary>
    public string QuickSearchContentOptionsSummary
    {
        get
        {
            var parts = new List<string>();
            bool fixedStrings = QuickSearchContentFixed.Peek();
            bool regex = QuickSearchContentRegex.Peek();
            if (fixedStrings && regex) parts.Add(Awaf.Core.Loc.T("固定字符串（优先于正则）"));
            else if (fixedStrings) parts.Add(Awaf.Core.Loc.T("固定字符串"));
            else if (regex) parts.Add(Awaf.Core.Loc.T("正则"));
            if (QuickSearchContentCaseSensitive.Peek()) parts.Add(Awaf.Core.Loc.T("区分大小写"));
            int context = Math.Clamp(QuickSearchContentContextLines.Peek(), 0, MaxQuickSearchContentContextLines);
            if (context > 0) parts.Add(Awaf.Core.Loc.T($"上下文 {context} 行"));
            int globCount = QuickSearchContentGlobList.Count;
            if (globCount > 0) parts.Add(Awaf.Core.Loc.T($"Glob {globCount} 条"));
            int maxHits = QuickSearchContentMaxHitsEffective;
            if (maxHits > DefaultQuickSearchContentMaxHitsPerFile) parts.Add(Awaf.Core.Loc.T($"每文件 {maxHits} 条"));
            return parts.Count == 0 ? "" : string.Join(" · ", parts);
        }
    }

    /// <summary>
    /// Parses comma/space/semicolon separated include/exclude glob patterns, sanitizing whitespace,
    /// quotes, leading "./" and backslashes, deduplicating and capping at <see cref="MaxQuickSearchContentGlobs"/>.
    /// </summary>
    public static IReadOnlyList<string> ParseQuickSearchGlobs(string? raw) => ContentGlobRules.Parse(raw);

    public void SetQuickSearchContentRegex(bool enabled)
    {
        if (_disposed) return;
        if (QuickSearchContentRegex.Peek() == enabled) return;
        QuickSearchContentRegex.Value = enabled;
        NotifyQuickSearchContentOptionsChanged();
    }

    public void ToggleQuickSearchContentRegex() => SetQuickSearchContentRegex(!QuickSearchContentRegex.Peek());

    public void SetQuickSearchContentCaseSensitive(bool enabled)
    {
        if (_disposed) return;
        if (QuickSearchContentCaseSensitive.Peek() == enabled) return;
        QuickSearchContentCaseSensitive.Value = enabled;
        NotifyQuickSearchContentOptionsChanged();
    }

    public void ToggleQuickSearchContentCaseSensitive() => SetQuickSearchContentCaseSensitive(!QuickSearchContentCaseSensitive.Peek());

    public void SetQuickSearchContentFixed(bool enabled)
    {
        if (_disposed) return;
        if (QuickSearchContentFixed.Peek() == enabled) return;
        QuickSearchContentFixed.Value = enabled;
        NotifyQuickSearchContentOptionsChanged();
    }

    public void ToggleQuickSearchContentFixed() => SetQuickSearchContentFixed(!QuickSearchContentFixed.Peek());

    public void SetQuickSearchContentContextLines(int lines)
    {
        if (_disposed) return;
        int clamped = Math.Clamp(lines, 0, MaxQuickSearchContentContextLines);
        if (QuickSearchContentContextLines.Peek() == clamped) return;
        QuickSearchContentContextLines.Value = clamped;
        NotifyQuickSearchContentOptionsChanged();
    }

    public int CycleQuickSearchContentContextLines()
    {
        int next = (Math.Clamp(QuickSearchContentContextLines.Peek(), 0, MaxQuickSearchContentContextLines) + 1) % (MaxQuickSearchContentContextLines + 1);
        SetQuickSearchContentContextLines(next);
        return next;
    }

    /// <summary>Sets the per-file hit cap (clamped to 1..20; default 1 = classic one hit per file).</summary>
    public void SetQuickSearchContentMaxHitsPerFile(int maxHitsPerFile)
    {
        if (_disposed) return;
        int clamped = maxHitsPerFile <= 0
            ? DefaultQuickSearchContentMaxHitsPerFile
            : Math.Clamp(maxHitsPerFile, 1, MaxQuickSearchContentMaxHitsPerFile);
        if (QuickSearchContentMaxHitsPerFile.Peek() == clamped) return;
        QuickSearchContentMaxHitsPerFile.Value = clamped;
        NotifyQuickSearchContentOptionsChanged();
    }

    /// <summary>Cycles the per-file hit cap through 1 → 2 → 3 → 5 → 1 (values between cycle steps advance to the next step).</summary>
    public int CycleQuickSearchContentMaxHitsPerFile()
    {
        int current = QuickSearchContentMaxHitsEffective;
        int next = QuickSearchContentMaxHitsPerFileOptions[0];
        foreach (int candidate in QuickSearchContentMaxHitsPerFileOptions)
        {
            if (candidate > current) { next = candidate; break; }
        }
        SetQuickSearchContentMaxHitsPerFile(next);
        return QuickSearchContentMaxHitsEffective;
    }

    public void SetQuickSearchContentGlobs(string? value)
    {
        if (_disposed) return;
        string text = (value ?? "").Replace('\r', ' ').Replace('\n', ' ');
        if (text.Length > MaxQuickSearchContentGlobsInputLength)
            text = text[..MaxQuickSearchContentGlobsInputLength];
        if (string.Equals(QuickSearchContentGlobs.Peek(), text, StringComparison.Ordinal)) return;
        QuickSearchContentGlobs.Value = text;
        NotifyQuickSearchContentOptionsChanged();
    }

    /// <summary>Resets all content-mode advanced options back to their defaults (query/mode stay untouched).</summary>
    public void ResetQuickSearchContentOptions()
    {
        if (_disposed) return;
        bool changed = QuickSearchContentRegex.Peek() || QuickSearchContentCaseSensitive.Peek() ||
                       QuickSearchContentFixed.Peek() || QuickSearchContentContextLines.Peek() != 0 ||
                       QuickSearchContentGlobs.Peek().Length != 0 ||
                       QuickSearchContentMaxHitsPerFile.Peek() != DefaultQuickSearchContentMaxHitsPerFile;
        if (!changed) return;
        QuickSearchContentRegex.Value = false;
        QuickSearchContentCaseSensitive.Value = false;
        QuickSearchContentFixed.Value = false;
        QuickSearchContentContextLines.Value = 0;
        QuickSearchContentGlobs.Value = "";
        QuickSearchContentMaxHitsPerFile.Value = DefaultQuickSearchContentMaxHitsPerFile;
        NotifyQuickSearchContentOptionsChanged();
    }

    void NotifyQuickSearchContentOptionsChanged()
    {
        QuickSearchVersion.Value++;
        if (!QuickSearchOpen.Peek() || QuickSearchMode.Peek() != QuickSearchModeValue.Content) return;
        string query = QuickSearchQuery.Peek();
        if (!string.IsNullOrWhiteSpace(query))
            ScheduleQuickSearch(query, preserveResults: true);
    }

    /// <summary>
    /// Optional explicit root override for quick search. Null (default) searches every ready fixed drive;
    /// an explicit list (tests or future settings) limits the scope to those folders.
    /// </summary>
    public State<IReadOnlyList<string>?> QuickSearchRoots { get; } = new((IReadOnlyList<string>?)null);

    /// <summary>Maximum number of merged quick search results (clamped to 1..500).</summary>
    public int QuickSearchResultLimit { get; set; } = DefaultQuickSearchLimit;

    /// <summary>True when the last query/mode/results snapshot is retained and will be restored on reopen.</summary>
    public bool QuickSearchHasPreservedState =>
        QuickSearchQuery.Peek().Length > 0 ||
        QuickSearchMode.Peek() != QuickSearchModeValue.FileName ||
        QuickSearchResults.Peek().Count > 0 ||
        QuickSearchContentResults.Peek().Count > 0 ||
        QuickSearchRootStatuses.Peek().Count > 0 ||
        QuickSearchError.Peek() is not null;

    /// <summary>Concise index readiness indicator for the quick search overlay: 索引就绪 / 更新中 / 直接扫描.</summary>
    public string QuickSearchIndexIndicator
    {
        get
        {
            if (QuickSearchMode.Peek() == QuickSearchModeValue.Content) return Awaf.Core.Loc.T("直接扫描");
            bool loading = QuickSearchLoading.Peek();
            bool indexing = QuickSearchIndexing.Peek();
            if (loading && indexing) return Awaf.Core.Loc.T("更新中");
            var statuses = QuickSearchRootStatuses.Peek();
            int indexed = 0;
            foreach (var status in statuses) if (status.Indexed) indexed++;
            if (loading)
            {
                if (statuses.Count > 0 && indexed == statuses.Count) return Awaf.Core.Loc.T("索引就绪");
                return Awaf.Core.Loc.T("更新中");
            }
            if (statuses.Count == 0) return Awaf.Core.Loc.T("索引就绪");
            return indexed > 0 ? Awaf.Core.Loc.T("索引就绪") : Awaf.Core.Loc.T("直接扫描");
        }
    }

    /// <summary>Short detail (root readiness / entries) shown as the indicator tooltip.</summary>
    public string QuickSearchIndexIndicatorDetail
    {
        get
        {
            string state = QuickSearchIndexIndicator;
            if (QuickSearchMode.Peek() == QuickSearchModeValue.Content)
            {
                int scanned = QuickSearchContentScannedFiles.Peek();
                return scanned > 0 ? Awaf.Core.Loc.T($"{state} · 已扫描 {scanned} 个文件") : state;
            }
            var statuses = QuickSearchRootStatuses.Peek();
            int indexed = 0;
            foreach (var status in statuses) if (status.Indexed) indexed++;
            int entries = QuickSearchProgressEntries.Peek();
            var sb = new StringBuilder(state);
            if (statuses.Count > 0) sb.Append(Awaf.Core.Loc.T(" · 索引根 ")).Append(indexed).Append('/').Append(statuses.Count);
            if (entries > 0) sb.Append(" · ").Append(entries).Append(Awaf.Core.Loc.T(" 个条目"));
            return sb.ToString();
        }
    }

    /// <summary>
    /// Compact diagnostic line for the quick search overlay: engine (USN / scan fallback), entry/folder coverage,
    /// truncation and clear fallback reasons. Content mode scans directly and never reads the filename index.
    /// </summary>
    public string QuickSearchIndexDiagnosticText
    {
        get
        {
            if (QuickSearchMode.Peek() == QuickSearchModeValue.Content)
                return Awaf.Core.Loc.T("内容搜索：直接扫描（不读取文件名索引）");
            return IndexDiagnosticsFormatter.FormatQuickSearchSummary(
                QuickSearchRootStatuses.Peek(),
                CurrentIndexDiagnostics.Roots,
                QuickSearchLoading.Peek(),
                QuickSearchIndexing.Peek(),
                QuickSearchProgressDirectories.Peek(),
                QuickSearchProgressEntries.Peek(),
                QuickSearchError.Peek());
        }
    }

    /// <summary>Short engine badge for the compact diagnostic line (USN / 扫描 / 直接扫描 / 内容扫描).</summary>
    public string QuickSearchIndexEngineBadge =>
        IndexDiagnosticsFormatter.EngineBadge(
            QuickSearchRootStatuses.Peek(),
            CurrentIndexDiagnostics.Roots,
            QuickSearchMode.Peek() == QuickSearchModeValue.Content,
            QuickSearchLoading.Peek());

    /// <summary>Detailed multi-line tooltip for the quick search diagnostic line.</summary>
    public string QuickSearchIndexDiagnosticDetail =>
        IndexDiagnosticsFormatter.FormatQuickSearchDetail(CurrentIndexDiagnostics, QuickSearchRootStatuses.Peek());

    CancellationTokenSource? _quickSearchCts;
    int _quickSearchGeneration;

    /// <summary>Sets (or clears, with null) the explicit quick search root override.</summary>
    public void SetQuickSearchRoots(params string[]? roots)
    {
        if (roots is null)
        {
            QuickSearchRoots.Value = null;
        }
        else
        {
            var list = new List<string>();
            foreach (string raw in roots)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string trimmed = raw.Trim();
                if (!list.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                    list.Add(trimmed);
                if (list.Count >= MaxQuickSearchRoots) break;
            }
            QuickSearchRoots.Value = list;
        }
        if (!QuickSearchLoading.Peek()) RefreshQuickSearchScope();
    }

    /// <summary>Returns the roots a quick search would scan right now and the friendly scope label.</summary>
    public IReadOnlyList<string> EffectiveQuickSearchRoots(out string scopeLabel)
    {
        var configured = QuickSearchRoots.Peek();
        if (configured is not null)
        {
            scopeLabel = Awaf.Core.Loc.T("自定义范围");
            var list = new List<string>();
            foreach (string raw in configured)
            {
                if (list.Count >= MaxQuickSearchRoots) break;
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string normalized;
                try { normalized = PathUtil.NormalizeOrThrow(raw); }
                catch { normalized = raw.Trim(); }
                if (!list.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                    list.Add(normalized);
            }
            return list;
        }

        scopeLabel = Awaf.Core.Loc.T("固定磁盘");
        var drives = new List<string>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
                    string root = PathUtil.NormalizeOrThrow(drive.RootDirectory.FullName);
                    if (!drives.Contains(root, StringComparer.OrdinalIgnoreCase))
                        drives.Add(root);
                }
                catch
                {
                    // Ignore drives that disappear or cannot be queried.
                }
                if (drives.Count >= MaxQuickSearchRoots) break;
            }
        }
        catch
        {
            // Drive enumeration is best effort.
        }
        return drives;
    }

    /// <summary>Updates the displayed scope label and root count from the current override or fixed drives.</summary>
    public void RefreshQuickSearchScope()
    {
        var roots = EffectiveQuickSearchRoots(out string label);
        QuickSearchScopeLabel.Value = label;
        QuickSearchTotalRoots.Value = roots.Count;
    }

    public string QuickSearchScopeText => Awaf.Core.Loc.T($"{QuickSearchScopeLabel.Peek()} · {QuickSearchTotalRoots.Peek()} 个根目录");

    /// <summary>Human readable status line shown in the quick search overlay.</summary>
    public string QuickSearchStatusText
    {
        get
        {
            string scope = QuickSearchScopeLabel.Peek();
            int total = QuickSearchTotalRoots.Peek();
            string query = QuickSearchQuery.Peek().Trim();
            if (QuickSearchMode.Peek() == QuickSearchModeValue.Content)
            {
                string optionsSummary = QuickSearchContentOptionsSummary;
                if (query.Length == 0)
                {
                    string suffix = optionsSummary.Length == 0 ? "" : Awaf.Core.Loc.T($" · 当前选项：{optionsSummary}");
                    return Awaf.Core.Loc.T($"范围：{scope}（{total} 个根目录）· 内容模式：输入文件内容关键字，可用 type: / ext: / size: / modified: 附加筛选{suffix}");
                }
                if (QuickSearchLoading.Peek())
                {
                    int scanned = QuickSearchContentScannedFiles.Peek();
                    string folder = QuickSearchProgressFolder.Peek();
                    string tail = string.IsNullOrEmpty(folder) ? "" : " · " + folder;
                    string suffix = optionsSummary.Length == 0 ? "" : " · " + optionsSummary;
                    return Awaf.Core.Loc.T($"范围：{scope} · 正在搜索文件内容（已扫描 {scanned} 个文件）{tail}{suffix}");
                }
                if (QuickSearchError.Peek() is { } contentError)
                    return Awaf.Core.Loc.T($"范围：{scope}（{total} 个根目录）· {contentError}");
                var contentResults = QuickSearchContentResults.Peek();
                var contentStatuses = QuickSearchRootStatuses.Peek();
                int contentErrorCount = 0;
                foreach (var status in contentStatuses) if (status.Error is not null) contentErrorCount++;
                var csb = new StringBuilder(128);
                csb.Append(Awaf.Core.Loc.T("范围：")).Append(scope).Append('（').Append(total).Append(Awaf.Core.Loc.T(" 个根目录）· "));
                csb.Append(contentResults.Count == 0 ? Awaf.Core.Loc.T("没有找到匹配项") : Awaf.Core.Loc.T($"找到 {contentResults.Count} 项内容匹配"));
                csb.Append(Awaf.Core.Loc.T(" · 已扫描 ")).Append(QuickSearchContentScannedFiles.Peek()).Append(Awaf.Core.Loc.T(" 个文件"));
                csb.Append(Awaf.Core.Loc.T(" · 用时 ")).Append(QuickSearchElapsedMs.Peek().ToString("0.#", CultureInfo.InvariantCulture)).Append(" ms");
                if (QuickSearchTruncated.Peek()) csb.Append(Awaf.Core.Loc.T(" · 已截断（最多 ")).Append(Math.Clamp(QuickSearchResultLimit, 1, MaxQuickSearchLimit)).Append(Awaf.Core.Loc.T(" 项）"));
                if (optionsSummary.Length > 0) csb.Append(Awaf.Core.Loc.T(" · 选项：")).Append(optionsSummary);
                string engine = QuickSearchContentEngine.Peek();
                if (engine.Length > 0) csb.Append(Awaf.Core.Loc.T(" · 引擎 ")).Append(engine);
                if (contentErrorCount > 0) csb.Append(" · ").Append(contentErrorCount).Append(Awaf.Core.Loc.T(" 个根目录不可用"));
                return csb.ToString();
            }
            if (query.Length == 0)
                return Awaf.Core.Loc.T($"范围：{scope}（{total} 个根目录）· 输入文件名，或 type: / ext: / size: / modified: 智能筛选");

            if (QuickSearchLoading.Peek())
            {
                string activeRoot = QuickSearchActiveRoot.Peek();
                if (QuickSearchIndexing.Peek() && activeRoot.Length > 0)
                {
                    int dirs = QuickSearchProgressDirectories.Peek();
                    int entries = QuickSearchProgressEntries.Peek();
                    string folder = QuickSearchProgressFolder.Peek();
                    string tail = string.IsNullOrEmpty(folder) ? "" : " · " + folder;
                    return Awaf.Core.Loc.T($"范围：{scope} · 正在建立索引：{activeRoot}（{dirs} 个文件夹 / {entries} 个条目）{tail}");
                }
                if (activeRoot.Length > 0)
                    return Awaf.Core.Loc.T($"范围：{scope} · 正在搜索：{activeRoot}（{Math.Min(total, QuickSearchSearchedRoots.Peek() + 1)}/{Math.Max(1, total)}）");
                return Awaf.Core.Loc.T($"范围：{scope} · 正在搜索 {total} 个根目录…");
            }

            if (QuickSearchError.Peek() is { } error)
                return Awaf.Core.Loc.T($"范围：{scope}（{total} 个根目录）· {error}");

            var results = QuickSearchResults.Peek();
            var statuses = QuickSearchRootStatuses.Peek();
            int indexedHits = 0;
            foreach (var hit in results) if (hit.FromIndex) indexedHits++;
            int errorCount = 0;
            foreach (var status in statuses) if (status.Error is not null) errorCount++;
            int scannedRoots = Math.Max(0, QuickSearchSearchedRoots.Peek() - QuickSearchIndexedRoots.Peek());

            var sb = new StringBuilder(128);
            sb.Append(Awaf.Core.Loc.T("范围：")).Append(scope).Append('（').Append(total).Append(Awaf.Core.Loc.T(" 个根目录）· "));
            sb.Append(results.Count == 0 ? Awaf.Core.Loc.T("没有找到匹配项") : Awaf.Core.Loc.T($"找到 {results.Count} 项"));
            if (results.Count > 0)
            {
                sb.Append(Awaf.Core.Loc.T(" · 索引命中 ")).Append(indexedHits).Append(Awaf.Core.Loc.T(" 项"));
                if (scannedRoots > 0) sb.Append(Awaf.Core.Loc.T(" · 直接扫描 ")).Append(scannedRoots).Append(Awaf.Core.Loc.T(" 个根目录"));
            }
            sb.Append(Awaf.Core.Loc.T(" · 用时 ")).Append(QuickSearchElapsedMs.Peek().ToString("0.#", CultureInfo.InvariantCulture)).Append(" ms");
            if (QuickSearchTruncated.Peek()) sb.Append(Awaf.Core.Loc.T(" · 已截断（最多 ")).Append(Math.Clamp(QuickSearchResultLimit, 1, MaxQuickSearchLimit)).Append(Awaf.Core.Loc.T(" 项）"));
            if (statuses.Count > 0) sb.Append(Awaf.Core.Loc.T(" · 索引根 ")).Append(QuickSearchIndexedRoots.Peek()).Append('/').Append(statuses.Count);
            if (errorCount > 0) sb.Append(" · ").Append(errorCount).Append(Awaf.Core.Loc.T(" 个根目录不可用"));
            return sb.ToString();
        }
    }

    // ---- Open / close ----------------------------------------------------------------------------------

    public void OpenQuickSearch()
    {
        if (_disposed) return;
        if (AgentActivityOpen.Peek()) CloseAgentActivity();
        CloseContextMenu();
        CloseTabMenu();
        if (CommandOpen.Peek()) CloseCommandPalette();
        if (QuickLookOpen.Peek()) CloseQuickLook();
        if (TaskCenterOpen.Peek()) CloseTaskCenter();
        if (HistoryOpen.Peek()) CloseHistory();
        if (!QuickSearchOpen.Peek())
        {
            bool hadPreservedState = QuickSearchHasPreservedState;
            QuickSearchOpen.Value = true;
            CloseQuickSearchSaveBarInternal();
            RefreshQuickSearchScope();
            EnsureIndexDiagnosticsLoaded();
            if (!hadPreservedState)
            {
                QuickSearchMode.Value = QuickSearchModeValue.FileName;
                QuickSearchQuery.Value = "";
                QuickSearchLastQuery.Value = "";
                ResetQuickSearchState();
            }
            QuickSearchVersion.Value++;
            string query = QuickSearchQuery.Peek();
            if (!string.IsNullOrWhiteSpace(query))
                ScheduleQuickSearch(query, preserveResults: true);
        }
        FocusLater(QuickSearchInputRef);
    }

    public void CloseQuickSearch()
    {
        bool wasOpen = QuickSearchOpen.Peek();
        bool hadActivity = wasOpen || _quickSearchCts is not null || QuickSearchLoading.Peek() || QuickSearchIndexing.Peek();
        CancelQuickSearchInternal();
        if (wasOpen) QuickSearchOpen.Value = false;
        CloseQuickSearchSaveBarInternal();
        QuickSearchLoading.Value = false;
        QuickSearchIndexing.Value = false;
        QuickSearchActiveRoot.Value = "";
        QuickSearchVersion.Value++;
        if (wasOpen) FocusListSoon();
        // Use-and-release: closing Quick Search releases the worker process immediately; the next open respawns it
        // lazily from the persisted index.
        try { SuspendIndexWorker(); } catch { }
        if (hadActivity) SchedulePostUseMemoryTrim();
    }

    /// <summary>
    /// Explicitly clears the current query and results while keeping the overlay open and preserving the selected mode.
    /// </summary>
    public void ClearQuickSearchQuery()
    {
        if (_disposed) return;
        CancelQuickSearchInternal();
        QuickSearchQuery.Value = "";
        QuickSearchLastQuery.Value = "";
        ResetQuickSearchState();
        RefreshQuickSearchScope();
        if (QuickSearchOpen.Peek()) FocusLater(QuickSearchInputRef);
    }

    /// <summary>
    /// Explicitly resets all quick search state (query, mode, results and status) back to a clean blank filename search.
    /// </summary>
    public void ClearQuickSearchState()
    {
        if (_disposed) return;
        CancelQuickSearchInternal();
        QuickSearchQuery.Value = "";
        QuickSearchLastQuery.Value = "";
        QuickSearchMode.Value = QuickSearchModeValue.FileName;
        ResetQuickSearchState();
        RefreshQuickSearchScope();
        if (QuickSearchOpen.Peek()) FocusLater(QuickSearchInputRef);
    }

    public void ToggleQuickSearch()
    {
        if (QuickSearchOpen.Peek()) CloseQuickSearch();
        else OpenQuickSearch();
    }

    void DisposeQuickSearch()
    {
        CancelQuickSearchInternal();
        QuickSearchOpen.Value = false;
        QuickSearchLoading.Value = false;
        QuickSearchIndexing.Value = false;
    }

    // ---- Mode switch & inline save bar -----------------------------------------------------------------

    /// <summary>Switches between filename and content search. An open overlay re-runs the current query.</summary>
    public void SetQuickSearchMode(QuickSearchMode mode)
    {
        if (_disposed) return;
        if (QuickSearchMode.Peek() == mode) return;
        QuickSearchMode.Value = mode;
        CloseQuickSearchSaveBarInternal();
        if (QuickSearchOpen.Peek())
        {
            QuickSearchSelectedIndex.Value = 0;
            QuickSearchVersion.Value++;
            ScheduleQuickSearch(QuickSearchQuery.Peek());
            FocusLater(QuickSearchInputRef);
        }
        else
        {
            QuickSearchVersion.Value++;
        }
    }

    public void ToggleQuickSearchMode() =>
        SetQuickSearchMode(QuickSearchMode.Peek() == QuickSearchModeValue.Content ? QuickSearchModeValue.FileName : QuickSearchModeValue.Content);

    public void OpenQuickSearchSaveBar()
    {
        if (_disposed || !QuickSearchOpen.Peek()) return;
        string query = QuickSearchQuery.Peek().Trim();
        if (query.Length == 0) return;
        string initial = query.Length > AwafSettings.MaxSavedSearchNameLength
            ? query[..AwafSettings.MaxSavedSearchNameLength].TrimEnd()
            : query;
        QuickSearchSaveName.Value = initial;
        QuickSearchSaveBarOpen.Value = true;
        QuickSearchVersion.Value++;
        FocusLater(QuickSearchSaveInputRef);
    }

    public void CloseQuickSearchSaveBar()
    {
        if (_disposed) return;
        CloseQuickSearchSaveBarInternal();
        QuickSearchVersion.Value++;
        if (QuickSearchOpen.Peek()) FocusLater(QuickSearchInputRef);
    }

    void CloseQuickSearchSaveBarInternal()
    {
        if (!QuickSearchSaveBarOpen.Peek() && QuickSearchSaveName.Peek().Length == 0) return;
        QuickSearchSaveBarOpen.Value = false;
        QuickSearchSaveName.Value = "";
    }

    public void SetQuickSearchSaveName(string? value)
    {
        if (_disposed) return;
        QuickSearchSaveName.Value = value ?? "";
        QuickSearchVersion.Value++;
    }

    /// <summary>Persists the current query+mode using the inline save bar name, then closes the bar.</summary>
    public SavedSearch? ConfirmQuickSearchSave()
    {
        if (_disposed) return null;
        SavedSearch? saved = SaveQuickSearchPreset(QuickSearchSaveName.Peek());
        CloseQuickSearchSaveBar();
        return saved;
    }

    // ---- Saved search presets --------------------------------------------------------------------------

    void PublishSavedSearches()
    {
        SavedSearches.Value = _savedSearches.Select(s => s.Copy()).ToArray();
        SavedSearchesVersion.Value++;
    }

    /// <summary>Copy of the current saved search presets (safe to enumerate while the store changes).</summary>
    public IReadOnlyList<SavedSearch> SavedSearchSnapshot => _savedSearches.Select(s => s.Copy()).ToArray();

    /// <summary>
    /// Saves the current quick search query+mode as a preset (content presets also capture the current advanced
    /// options and per-file hit cap). A blank name falls back to the query text; an existing preset with the same
    /// mode+query (options ignored for dedupe) updates its name and captured options; the list is bounded to 20
    /// (oldest evicted). Returns the saved preset or null when the query is blank/disposed.
    /// </summary>
    public SavedSearch? SaveQuickSearchPreset(string? name = null)
    {
        if (_disposed) return null;
        string query = QuickSearchQuery.Peek().Trim();
        if (query.Length == 0) return null;
        string mode = QuickSearchMode.Peek() == QuickSearchModeValue.Content ? "content" : "name";
        if (query.Length > AwafSettings.MaxSavedSearchQueryLength)
            query = query[..AwafSettings.MaxSavedSearchQueryLength].TrimEnd();
        if (query.Length == 0) return null;
        string displayName = (name ?? "").Trim();
        if (displayName.Length == 0) displayName = query;
        if (displayName.Length > AwafSettings.MaxSavedSearchNameLength)
            displayName = displayName[..AwafSettings.MaxSavedSearchNameLength].TrimEnd();
        if (displayName.Length == 0) displayName = query;

        var list = _savedSearches.Select(s => s.Copy()).ToList();
        int existing = list.FindIndex(s =>
            string.Equals(s.Query, query, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(s.Mode, mode, StringComparison.OrdinalIgnoreCase));
        SavedSearch saved;
        if (existing >= 0)
        {
            saved = list[existing];
            saved.Name = displayName;
        }
        else
        {
            string id;
            do { id = "s" + Guid.NewGuid().ToString("N")[..8]; }
            while (list.Any(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)));
            saved = new SavedSearch(id, displayName, query, mode);
            list.Add(saved);
            while (list.Count > AwafSettings.MaxSavedSearches) list.RemoveAt(0);
        }
        if (mode == "content")
        {
            saved.ContentRegex = QuickSearchContentRegex.Peek();
            saved.ContentCaseSensitive = QuickSearchContentCaseSensitive.Peek();
            saved.ContentFixed = QuickSearchContentFixed.Peek();
            saved.ContentContextLines = Math.Clamp(QuickSearchContentContextLines.Peek(), 0, MaxQuickSearchContentContextLines);
            saved.ContentGlobs = ContentGlobRules.Normalize(QuickSearchContentGlobs.Peek());
            saved.ContentMaxHitsPerFile = QuickSearchContentMaxHitsEffective;
        }
        else
        {
            saved.ContentRegex = false;
            saved.ContentCaseSensitive = false;
            saved.ContentFixed = false;
            saved.ContentContextLines = 0;
            saved.ContentGlobs = "";
            saved.ContentMaxHitsPerFile = SavedSearch.DefaultContentMaxHitsPerFile;
        }
        var normalized = AwafSettings.NormalizeSavedSearches(list);
        _savedSearches.Clear();
        _savedSearches.AddRange(normalized);
        PublishSavedSearches();
        Persist();
        return _savedSearches.FirstOrDefault(s => string.Equals(s.Id, saved.Id, StringComparison.OrdinalIgnoreCase))?.Copy();
    }

    public bool DeleteSavedSearch(string? id)
    {
        if (_disposed) return false;
        string key = (id ?? "").Trim();
        if (key.Length == 0) return false;
        int index = _savedSearches.FindIndex(s => string.Equals(s.Id, key, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        _savedSearches.RemoveAt(index);
        PublishSavedSearches();
        Persist();
        return true;
    }

    /// <summary>
    /// Applies a saved preset: opens the overlay if needed, sets mode+query, restores the captured content
    /// advanced options (content presets only; legacy presets restore their defaults) and runs the search.
    /// </summary>
    public bool ApplySavedSearch(string? id)
    {
        if (_disposed) return false;
        string key = (id ?? "").Trim();
        if (key.Length == 0) return false;
        SavedSearch? saved = _savedSearches.FirstOrDefault(s => string.Equals(s.Id, key, StringComparison.OrdinalIgnoreCase));
        if (saved is null) return false;
        if (!QuickSearchOpen.Peek()) OpenQuickSearch();
        if (!QuickSearchOpen.Peek()) return false;
        var mode = string.Equals(saved.Mode, "content", StringComparison.OrdinalIgnoreCase)
            ? QuickSearchModeValue.Content
            : QuickSearchModeValue.FileName;
        CloseQuickSearchSaveBarInternal();
        if (mode == QuickSearchModeValue.Content)
        {
            QuickSearchContentRegex.Value = saved.ContentRegex;
            QuickSearchContentCaseSensitive.Value = saved.ContentCaseSensitive;
            QuickSearchContentFixed.Value = saved.ContentFixed;
            QuickSearchContentContextLines.Value = Math.Clamp(saved.ContentContextLines, 0, MaxQuickSearchContentContextLines);
            string globs = ContentGlobRules.Normalize(saved.ContentGlobs);
            QuickSearchContentGlobs.Value = globs.Length > MaxQuickSearchContentGlobsInputLength
                ? globs[..MaxQuickSearchContentGlobsInputLength]
                : globs;
            QuickSearchContentMaxHitsPerFile.Value = saved.ContentMaxHitsPerFile <= 0
                ? DefaultQuickSearchContentMaxHitsPerFile
                : Math.Clamp(saved.ContentMaxHitsPerFile, 1, MaxQuickSearchContentMaxHitsPerFile);
        }
        QuickSearchMode.Value = mode;
        QuickSearchQuery.Value = saved.Query;
        QuickSearchLastQuery.Value = saved.Query;
        QuickSearchSelectedIndex.Value = 0;
        QuickSearchVersion.Value++;
        RefreshQuickSearchScope();
        ScheduleQuickSearch(saved.Query);
        FocusLater(QuickSearchInputRef);
        return true;
    }

    void CancelQuickSearchInternal()
    {
        _quickSearchGeneration++;
        var cts = _quickSearchCts;
        _quickSearchCts = null;
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
    }

    void ResetQuickSearchState()
    {
        QuickSearchResults.Value = Array.Empty<QuickSearchHit>();
        QuickSearchContentResults.Value = Array.Empty<ContentSearchHit>();
        QuickSearchContentScannedFiles.Value = 0;
        QuickSearchSaveBarOpen.Value = false;
        QuickSearchSaveName.Value = "";
        QuickSearchRootStatuses.Value = Array.Empty<QuickSearchRootStatus>();
        QuickSearchWarnings.Value = Array.Empty<string>();
        QuickSearchSelectedIndex.Value = 0;
        QuickSearchLoading.Value = false;
        QuickSearchIndexing.Value = false;
        QuickSearchActiveRoot.Value = "";
        QuickSearchProgressEntries.Value = 0;
        QuickSearchProgressDirectories.Value = 0;
        QuickSearchProgressFolder.Value = "";
        QuickSearchElapsedMs.Value = 0;
        QuickSearchTruncated.Value = false;
        QuickSearchSearchedRoots.Value = 0;
        QuickSearchIndexedRoots.Value = 0;
        QuickSearchError.Value = null;
        QuickSearchContentEngine.Value = "";
        QuickSearchVersion.Value++;
    }

    // ---- Query & search --------------------------------------------------------------------------------

    public void SetQuickSearchQuery(string? value)
    {
        if (_disposed) return;
        string query = value ?? "";
        if (string.Equals(QuickSearchQuery.Peek(), query, StringComparison.Ordinal)) return;
        QuickSearchQuery.Value = query;
        QuickSearchLastQuery.Value = query;
        QuickSearchSelectedIndex.Value = 0;
        QuickSearchVersion.Value++;
        if (!QuickSearchOpen.Peek()) return;
        ScheduleQuickSearch(query);
    }

    void ScheduleQuickSearch(string query, bool preserveResults = false)
    {
        CancelQuickSearchInternal();
        int generation = _quickSearchGeneration;
        var mode = QuickSearchMode.Peek();
        if (preserveResults)
        {
            // Silent refresh (e.g. reopening a preserved query): keep the visible results/status snapshot
            // in place while the background search updates it, and keep the selected index.
            QuickSearchError.Value = null;
            QuickSearchSearchedRoots.Value = 0;
            QuickSearchIndexedRoots.Value = 0;
            QuickSearchActiveRoot.Value = "";
            QuickSearchIndexing.Value = false;
            QuickSearchProgressEntries.Value = 0;
            QuickSearchProgressDirectories.Value = 0;
            QuickSearchProgressFolder.Value = "";
            QuickSearchContentScannedFiles.Value = 0;
        }
        else
        {
            QuickSearchSelectedIndex.Value = 0;
            QuickSearchError.Value = null;
            QuickSearchResults.Value = Array.Empty<QuickSearchHit>();
            QuickSearchContentResults.Value = Array.Empty<ContentSearchHit>();
            QuickSearchContentScannedFiles.Value = 0;
            QuickSearchContentEngine.Value = "";
            QuickSearchRootStatuses.Value = Array.Empty<QuickSearchRootStatus>();
            QuickSearchWarnings.Value = Array.Empty<string>();
            QuickSearchTruncated.Value = false;
            QuickSearchElapsedMs.Value = 0;
            QuickSearchSearchedRoots.Value = 0;
            QuickSearchIndexedRoots.Value = 0;
            QuickSearchActiveRoot.Value = "";
            QuickSearchIndexing.Value = false;
            QuickSearchProgressEntries.Value = 0;
            QuickSearchProgressDirectories.Value = 0;
            QuickSearchProgressFolder.Value = "";
        }
        RefreshQuickSearchScope();

        if (string.IsNullOrWhiteSpace(query))
        {
            QuickSearchLoading.Value = false;
            QuickSearchVersion.Value++;
            return;
        }

        var cts = new CancellationTokenSource();
        _quickSearchCts = cts;
        QuickSearchLoading.Value = true;
        QuickSearchVersion.Value++;
        _ = RunQuickSearchDebouncedAsync(query, generation, mode, cts.Token);
    }

    async Task RunQuickSearchDebouncedAsync(string query, int generation, QuickSearchMode mode, CancellationToken ct)
    {
        try
        {
            int delay = mode == QuickSearchModeValue.Content ? QuickSearchContentDebounceMs : QuickSearchDebounceMs;
            if (delay > 0)
                await Task.Delay(delay, ct).ConfigureAwait(false);
            await SwitchToUiThread();
            if (ct.IsCancellationRequested || generation != _quickSearchGeneration || _disposed || !QuickSearchOpen.Peek()) return;
            if (mode == QuickSearchModeValue.Content)
                await ExecuteQuickSearchContentAsync(query, generation, ct).ConfigureAwait(true);
            else
                await ExecuteQuickSearchAsync(query, generation, ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer query, closed overlay or disposed store.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (generation == _quickSearchGeneration && !_disposed)
                ApplyQuickSearchFailure(ex.Message, generation);
        }
    }

    /// <summary>Runs the current query immediately, bypassing the debounce delay (useful for tests and explicit refresh).</summary>
    public async Task<bool> RunQuickSearchNowAsync()
    {
        if (_disposed || !QuickSearchOpen.Peek()) return false;
        string query = QuickSearchQuery.Peek();
        if (string.IsNullOrWhiteSpace(query))
        {
            QuickSearchResults.Value = Array.Empty<QuickSearchHit>();
            QuickSearchContentResults.Value = Array.Empty<ContentSearchHit>();
            QuickSearchContentScannedFiles.Value = 0;
            QuickSearchLoading.Value = false;
            QuickSearchVersion.Value++;
            return false;
        }
        CancelQuickSearchInternal();
        int generation = _quickSearchGeneration;
        var mode = QuickSearchMode.Peek();
        var cts = new CancellationTokenSource();
        _quickSearchCts = cts;
        QuickSearchLoading.Value = true;
        QuickSearchError.Value = null;
        QuickSearchResults.Value = Array.Empty<QuickSearchHit>();
        QuickSearchContentResults.Value = Array.Empty<ContentSearchHit>();
        QuickSearchContentScannedFiles.Value = 0;
        QuickSearchContentEngine.Value = "";
        QuickSearchRootStatuses.Value = Array.Empty<QuickSearchRootStatus>();
        QuickSearchWarnings.Value = Array.Empty<string>();
        QuickSearchTruncated.Value = false;
        QuickSearchElapsedMs.Value = 0;
        QuickSearchSearchedRoots.Value = 0;
        QuickSearchIndexedRoots.Value = 0;
        QuickSearchActiveRoot.Value = "";
        RefreshQuickSearchScope();
        QuickSearchVersion.Value++;
        try
        {
            if (mode == QuickSearchModeValue.Content)
                await ExecuteQuickSearchContentAsync(query, generation, cts.Token).ConfigureAwait(true);
            else
                await ExecuteQuickSearchAsync(query, generation, cts.Token).ConfigureAwait(true);
            return generation == _quickSearchGeneration && !_disposed;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (generation == _quickSearchGeneration && !_disposed)
            {
                ApplyQuickSearchFailure(ex.Message, generation);
                return true;
            }
            return false;
        }
    }

    async Task ExecuteQuickSearchAsync(string query, int generation, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var roots = EffectiveQuickSearchRoots(out string scope);
        int limit = Math.Clamp(QuickSearchResultLimit, 1, MaxQuickSearchLimit);
        QuickSearchScopeLabel.Value = scope;
        QuickSearchTotalRoots.Value = roots.Count;

        if (roots.Count == 0)
        {
            QuickSearchLoading.Value = false;
            ApplyQuickSearchFailure(Awaf.Core.Loc.T("没有可搜索的位置。"), generation);
            return;
        }

        bool includeHidden = ShowHidden.Peek();
        string queryText = query.Trim();
        var candidates = new List<(SearchHit Hit, string Root, bool FromIndex)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var statuses = new List<QuickSearchRootStatus>();
        var warnings = new List<string>();
        bool truncated = false;
        int searched = 0;
        int indexedRoots = 0;

        if (UseEverythingEngine.Peek() && SearchQuery.TryParse(queryText, out SearchQuery everythingQuery, out _) &&
            everythingQuery.Terms.Count > 0 && !everythingQuery.HasFilters)
        {
            try
            {
                EverythingSearchProvider.SearchResult everything = await Task.Run(
                    () => EverythingSearchProvider.SearchGlobal(roots, everythingQuery, includeHidden, limit, EverythingDllPath.Peek(), ct), ct)
                    .ConfigureAwait(false);
                if (everything.Succeeded && everything.Outcome is { } eo)
                {
                    var ehits = new List<QuickSearchHit>(eo.Hits.Count);
                    foreach (SearchHit hit in eo.Hits)
                    {
                        string matchedRoot = roots[0];
                        foreach (string r in roots)
                        {
                            if (hit.Entry.Path.StartsWith(r, StringComparison.OrdinalIgnoreCase)) { matchedRoot = r; break; }
                        }
                        ehits.Add(new QuickSearchHit(hit.Entry, matchedRoot, hit.RelativeFolder, hit.Score, true));
                    }
                    var estatuses = new List<QuickSearchRootStatus>(roots.Count);
                    foreach (string r in roots)
                    {
                        int hitCount = 0;
                        foreach (QuickSearchHit h in ehits)
                            if (string.Equals(h.Root, r, StringComparison.OrdinalIgnoreCase)) hitCount++;
                        estatuses.Add(new QuickSearchRootStatus(r, true, true, hitCount, 0, eo.Truncated, null));
                    }
                    sw.Stop();
                    QuickSearchResults.Value = ehits.ToArray();
                    QuickSearchSelectedIndex.Value = ehits.Count == 0 ? 0 : Math.Clamp(QuickSearchSelectedIndex.Peek(), 0, ehits.Count - 1);
                    QuickSearchLoading.Value = false;
                    QuickSearchIndexing.Value = false;
                    QuickSearchActiveRoot.Value = "";
                    QuickSearchElapsedMs.Value = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
                    QuickSearchTruncated.Value = eo.Truncated;
                    QuickSearchWarnings.Value = eo.Warnings?.ToArray() ?? [];
                    QuickSearchRootStatuses.Value = estatuses.ToArray();
                    QuickSearchTotalRoots.Value = roots.Count;
                    QuickSearchSearchedRoots.Value = roots.Count;
                    QuickSearchIndexedRoots.Value = roots.Count;
                    QuickSearchError.Value = null;
                    QuickSearchVersion.Value++;
                    return;
                }
            }
            catch (OperationCanceledException) { return; }
            catch { /* fall back to built-in index */ }
        }

        try
        {
            for (int i = 0; i < roots.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (generation != _quickSearchGeneration || _disposed || !QuickSearchOpen.Peek()) return;
                string root = roots[i];
                QuickSearchActiveRoot.Value = root;
                QuickSearchIndexing.Value = false;
                QuickSearchProgressEntries.Value = 0;
                QuickSearchProgressDirectories.Value = 0;
                QuickSearchProgressFolder.Value = "";
                QuickSearchVersion.Value++;

                SearchOutcome outcome;
                IndexRootState? detailedState = null;
                try
                {
                    var progress = new QuickSearchProgress(this, generation, root);
                    if (_indexWorkerOptions is not null)
                    {
                        var client = GetIndexWorkerClient();
                        if (client is not null)
                        {
                            IndexWorkerSearchResult detailed = await client.SearchDetailedAsync(
                                root, queryText, includeHidden, limit, progress, ct).ConfigureAwait(false);
                            outcome = detailed.Outcome;
                            detailedState = detailed.Index;
                        }
                        else
                        {
                            outcome = await FileIndexService.SearchUsingIndexAsync(
                                root, queryText, includeHidden, limit, progress, _searchIndexDirectory, ct: ct).ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        outcome = await FileIndexService.SearchUsingIndexAsync(
                            root, queryText, includeHidden, limit, progress, _searchIndexDirectory, ct: ct).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    outcome = new SearchOutcome(root, queryText, [], 0, false, TimeSpan.Zero, ex.Message);
                }

                await SwitchToUiThread();
                if (ct.IsCancellationRequested || generation != _quickSearchGeneration || _disposed || !QuickSearchOpen.Peek()) return;

                searched++;
                bool fromIndex = outcome.FromIndex && outcome.Error is null;
                if (fromIndex) indexedRoots++;
                if (detailedState is not null) PublishIndexRootState(detailedState);
                else if (_indexWorkerOptions is null) PublishLegacySearchRoot(outcome, fromIndex);
                statuses.Add(new QuickSearchRootStatus(
                    outcome.Root, true, fromIndex, outcome.Error is null ? outcome.Hits.Count : 0,
                    outcome.DirectoriesScanned, outcome.Truncated, outcome.Error));
                if (outcome.Truncated) truncated = true;
                if (outcome.Warnings is not null)
                {
                    foreach (string warning in outcome.Warnings)
                        if (!warnings.Contains(warning, StringComparer.Ordinal)) warnings.Add(warning);
                }
                if (outcome.Error is null)
                {
                    foreach (SearchHit hit in outcome.Hits)
                    {
                        if (!seen.Add(hit.Entry.Path)) continue;
                        candidates.Add((hit, outcome.Root, fromIndex));
                    }
                }

                QuickSearchRootStatuses.Value = statuses.ToArray();
                QuickSearchSearchedRoots.Value = searched;
                QuickSearchIndexedRoots.Value = indexedRoots;
                QuickSearchIndexing.Value = false;
                QuickSearchElapsedMs.Value = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
                QuickSearchVersion.Value++;
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (generation != _quickSearchGeneration || _disposed || !QuickSearchOpen.Peek()) return;

        candidates.Sort(static (a, b) =>
        {
            int c = a.Hit.Score.CompareTo(b.Hit.Score);
            if (c != 0) return c;
            c = QuickSearchDepth(a.Hit.RelativeFolder).CompareTo(QuickSearchDepth(b.Hit.RelativeFolder));
            if (c != 0) return c;
            c = NaturalStringComparer.Instance.Compare(a.Hit.Entry.Name, b.Hit.Entry.Name);
            if (c != 0) return c;
            c = string.Compare(a.Hit.RelativeFolder, b.Hit.RelativeFolder, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
            c = string.Compare(a.Root, b.Root, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
            return string.Compare(a.Hit.Entry.Path, b.Hit.Entry.Path, StringComparison.OrdinalIgnoreCase);
        });
        if (candidates.Count > limit)
        {
            truncated = true;
            candidates.RemoveRange(limit, candidates.Count - limit);
        }

        var results = new List<QuickSearchHit>(candidates.Count);
        foreach (var candidate in candidates)
            results.Add(new QuickSearchHit(candidate.Hit.Entry, candidate.Root, candidate.Hit.RelativeFolder, candidate.Hit.Score, candidate.FromIndex));

        sw.Stop();
        QuickSearchResults.Value = results.ToArray();
        QuickSearchSelectedIndex.Value = results.Count == 0 ? 0 : Math.Clamp(QuickSearchSelectedIndex.Peek(), 0, results.Count - 1);
        QuickSearchLoading.Value = false;
        QuickSearchIndexing.Value = false;
        QuickSearchActiveRoot.Value = "";
        QuickSearchElapsedMs.Value = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
        QuickSearchTruncated.Value = truncated;
        QuickSearchWarnings.Value = warnings.ToArray();
        QuickSearchRootStatuses.Value = statuses.ToArray();
        QuickSearchTotalRoots.Value = roots.Count;
        QuickSearchSearchedRoots.Value = searched;
        QuickSearchIndexedRoots.Value = indexedRoots;
        bool anySucceeded = false;
        foreach (var status in statuses) if (status.Error is null) { anySucceeded = true; break; }
        QuickSearchError.Value = statuses.Count > 0 && !anySucceeded ? Awaf.Core.Loc.T("所有搜索位置均不可用。") : null;
        QuickSearchVersion.Value++;
    }

    static int QuickSearchDepth(string relativeFolder) =>
        relativeFolder.Length == 0 ? 0 : relativeFolder.Count(c => c == Path.DirectorySeparatorChar) + 1;

    async Task ExecuteQuickSearchContentAsync(string query, int generation, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var roots = EffectiveQuickSearchRoots(out string scope);
        int limit = Math.Clamp(QuickSearchResultLimit, 1, MaxQuickSearchLimit);
        QuickSearchScopeLabel.Value = scope;
        QuickSearchTotalRoots.Value = roots.Count;

        if (roots.Count == 0)
        {
            QuickSearchLoading.Value = false;
            ApplyQuickSearchFailure(Awaf.Core.Loc.T("没有可搜索的位置。"), generation);
            return;
        }

        bool includeHidden = ShowHidden.Peek();
        var globPatterns = QuickSearchContentGlobList;
        var options = new ContentSearchOptions
        {
            IncludeHidden = includeHidden,
            MaxResults = limit,
            Regex = QuickSearchContentRegex.Peek(),
            FixedStrings = QuickSearchContentFixed.Peek(),
            CaseSensitive = QuickSearchContentCaseSensitive.Peek(),
            Globs = globPatterns.Count > 0 ? globPatterns : null,
            ContextLines = Math.Clamp(QuickSearchContentContextLines.Peek(), 0, MaxQuickSearchContentContextLines),
            MaxHitsPerFile = QuickSearchContentMaxHitsEffective,
        };
        var progress = new QuickSearchContentProgress(this, generation);
        ContentSearchOutcome outcome;
        try
        {
            outcome = await Task.Run(
                () => RipgrepSearchService.Search(roots, query, options, progress, ct), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            await SwitchToUiThread();
            if (generation == _quickSearchGeneration && !_disposed)
                ApplyQuickSearchFailure(ex.Message, generation);
            return;
        }

        await SwitchToUiThread();
        if (ct.IsCancellationRequested || generation != _quickSearchGeneration || _disposed || !QuickSearchOpen.Peek()) return;
        sw.Stop();

        var statuses = new List<QuickSearchRootStatus>(outcome.RootStatuses.Count);
        foreach (var status in outcome.RootStatuses)
        {
            statuses.Add(new QuickSearchRootStatus(
                status.Root, status.Searched, false, status.Hits, status.DirectoriesScanned, status.Truncated, status.Error));
        }
        int searched = 0;
        foreach (var status in statuses) if (status.Searched) searched++;

        QuickSearchResults.Value = Array.Empty<QuickSearchHit>();
        QuickSearchContentResults.Value = outcome.Hits;
        QuickSearchContentScannedFiles.Value = outcome.ScannedFiles;
        QuickSearchContentEngine.Value = string.IsNullOrWhiteSpace(outcome.Engine) ? "scan" : outcome.Engine;
        QuickSearchRootStatuses.Value = statuses.ToArray();
        QuickSearchWarnings.Value = outcome.Warnings;
        QuickSearchTruncated.Value = outcome.Truncated;
        QuickSearchElapsedMs.Value = Math.Round(outcome.Elapsed.TotalMilliseconds, 1);
        QuickSearchSearchedRoots.Value = searched;
        QuickSearchIndexedRoots.Value = 0;
        QuickSearchTotalRoots.Value = roots.Count;
        QuickSearchActiveRoot.Value = "";
        QuickSearchIndexing.Value = false;
        QuickSearchLoading.Value = false;
        QuickSearchSelectedIndex.Value = outcome.Hits.Count == 0 ? 0 : Math.Clamp(QuickSearchSelectedIndex.Peek(), 0, outcome.Hits.Count - 1);
        QuickSearchError.Value = outcome.Error;
        QuickSearchVersion.Value++;
    }

    void ApplyQuickSearchFailure(string message, int generation)
    {
        if (generation != _quickSearchGeneration || _disposed) return;
        QuickSearchResults.Value = Array.Empty<QuickSearchHit>();
        QuickSearchContentResults.Value = Array.Empty<ContentSearchHit>();
        QuickSearchContentScannedFiles.Value = 0;
        QuickSearchContentEngine.Value = "";
        QuickSearchSelectedIndex.Value = 0;
        QuickSearchLoading.Value = false;
        QuickSearchIndexing.Value = false;
        QuickSearchActiveRoot.Value = "";
        QuickSearchError.Value = message;
        QuickSearchVersion.Value++;
    }

    sealed class QuickSearchProgress : IProgress<IndexBuildProgress>
    {
        readonly AwafStore _store;
        readonly int _generation;
        readonly string _root;

        public QuickSearchProgress(AwafStore store, int generation, string root)
        {
            _store = store;
            _generation = generation;
            _root = root;
        }

        public void Report(IndexBuildProgress value)
        {
            void Apply()
            {
                if (_store._disposed || _generation != _store._quickSearchGeneration || !_store.QuickSearchOpen.Peek()) return;
                _store.QuickSearchIndexing.Value = true;
                _store.QuickSearchActiveRoot.Value = _root;
                _store.QuickSearchProgressDirectories.Value = value.DirectoriesScanned;
                _store.QuickSearchProgressEntries.Value = value.EntriesFound;
                _store.QuickSearchProgressFolder.Value = value.CurrentFolder;
                _store.QuickSearchVersion.Value++;
            }

            try
            {
                var dispatcher = _store._uiRoot?.Host?.Dispatcher;
                if (dispatcher is not null && !dispatcher.CheckAccess()) dispatcher.Post(Apply);
                else Apply();
            }
            catch
            {
                // Progress is best effort; the store may be disposing while an index build unwinds.
            }
        }
    }

    sealed class QuickSearchContentProgress : IProgress<ContentSearchProgress>
    {
        readonly AwafStore _store;
        readonly int _generation;

        public QuickSearchContentProgress(AwafStore store, int generation)
        {
            _store = store;
            _generation = generation;
        }

        public void Report(ContentSearchProgress value)
        {
            void Apply()
            {
                if (_store._disposed || _generation != _store._quickSearchGeneration || !_store.QuickSearchOpen.Peek()) return;
                _store.QuickSearchContentScannedFiles.Value = value.ScannedFiles;
                _store.QuickSearchProgressFolder.Value = value.CurrentPath;
                _store.QuickSearchProgressEntries.Value = value.ScannedFiles;
                _store.QuickSearchIndexing.Value = false;
                _store.QuickSearchVersion.Value++;
            }

            try
            {
                var dispatcher = _store._uiRoot?.Host?.Dispatcher;
                if (dispatcher is not null && !dispatcher.CheckAccess()) dispatcher.Post(Apply);
                else Apply();
            }
            catch
            {
                // Progress is best effort; the store may be disposing while a content search unwinds.
            }
        }
    }

    // ---- Selection & activation ------------------------------------------------------------------------

    int ActiveQuickSearchResultCount =>
        QuickSearchMode.Peek() == QuickSearchModeValue.Content
            ? QuickSearchContentResults.Peek().Count
            : QuickSearchResults.Peek().Count;

    public QuickSearchHit? SelectedQuickSearchHit
    {
        get
        {
            if (QuickSearchMode.Peek() == QuickSearchModeValue.Content)
            {
                var contentResults = QuickSearchContentResults.Peek();
                if (contentResults.Count == 0) return null;
                var hit = contentResults[Math.Clamp(QuickSearchSelectedIndex.Peek(), 0, contentResults.Count - 1)];
                return new QuickSearchHit(hit.Entry, hit.Root, hit.RelativeFolder, hit.Score, false);
            }
            var results = QuickSearchResults.Peek();
            if (results.Count == 0) return null;
            return results[Math.Clamp(QuickSearchSelectedIndex.Peek(), 0, results.Count - 1)];
        }
    }

    public void MoveQuickSearchSelection(int delta)
    {
        int count = ActiveQuickSearchResultCount;
        if (count == 0 || delta == 0) return;
        int index = Math.Clamp(QuickSearchSelectedIndex.Peek(), 0, count - 1);
        index = ((index + delta) % count + count) % count;
        if (index == QuickSearchSelectedIndex.Peek()) return;
        QuickSearchSelectedIndex.Value = index;
        QuickSearchVersion.Value++;
    }

    public void SetQuickSearchSelectedIndex(int index)
    {
        int count = ActiveQuickSearchResultCount;
        if (count == 0) return;
        int clamped = Math.Clamp(index, 0, count - 1);
        if (clamped == QuickSearchSelectedIndex.Peek()) return;
        QuickSearchSelectedIndex.Value = clamped;
        QuickSearchVersion.Value++;
    }

    void MoveQuickSearchPage(int direction)
    {
        int count = ActiveQuickSearchResultCount;
        if (count == 0) return;
        int current = Math.Clamp(QuickSearchSelectedIndex.Peek(), 0, count - 1);
        SetQuickSearchSelectedIndex(current + direction * QuickSearchPageSize);
    }

    public bool HandleQuickSearchKeyDown(KeyEvent e)
    {
        if (!QuickSearchOpen.Peek()) return false;
        string key = e.Key;
        if (string.IsNullOrEmpty(key)) return false;
        bool ctrl = (e.Modifiers & KeyModifiers.Control) != 0;
        bool shift = (e.Modifiers & KeyModifiers.Shift) != 0;
        string lower = key.ToLowerInvariant();

        if (MatchesShortcutAction("quick-search", e)) { ToggleQuickSearch(); return true; }
        if (QuickSearchSaveBarOpen.Peek())
        {
            if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase)) { CloseQuickSearchSaveBar(); return true; }
            if (key.Equals("Enter", StringComparison.OrdinalIgnoreCase)) { ConfirmQuickSearchSave(); return true; }
            return false;
        }
        if (ctrl && key.Equals("Tab", StringComparison.OrdinalIgnoreCase)) { ToggleQuickSearchMode(); return true; }
        if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase)) { CloseQuickSearch(); return true; }
        if (key.Equals("ArrowDown", StringComparison.OrdinalIgnoreCase)) { MoveQuickSearchSelection(1); return true; }
        if (key.Equals("ArrowUp", StringComparison.OrdinalIgnoreCase)) { MoveQuickSearchSelection(-1); return true; }
        if (key.Equals("PageDown", StringComparison.OrdinalIgnoreCase)) { MoveQuickSearchPage(1); return true; }
        if (key.Equals("PageUp", StringComparison.OrdinalIgnoreCase)) { MoveQuickSearchPage(-1); return true; }
        if (key.Equals("Home", StringComparison.OrdinalIgnoreCase)) { SetQuickSearchSelectedIndex(0); return true; }
        if (key.Equals("End", StringComparison.OrdinalIgnoreCase)) { SetQuickSearchSelectedIndex(ActiveQuickSearchResultCount - 1); return true; }
        if (key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
        {
            _ = ActivateQuickSearchSelectionAsync(reveal: ctrl);
            return true;
        }
        return false;
    }

    public Task<bool> ActivateQuickSearchSelectionAsync(bool reveal = false)
    {
        if (_disposed || !QuickSearchOpen.Peek()) return Task.FromResult(false);
        if (QuickSearchMode.Peek() == QuickSearchModeValue.Content)
        {
            var contentResults = QuickSearchContentResults.Peek();
            if (contentResults.Count == 0) return Task.FromResult(false);
            var contentHit = contentResults[Math.Clamp(QuickSearchSelectedIndex.Peek(), 0, contentResults.Count - 1)];
            return ActivateContentSearchHitAsync(contentHit, reveal);
        }
        return ActivateQuickSearchHitAsync(SelectedQuickSearchHit, reveal);
    }

    public Task<bool> ActivateQuickSearchResultAsync(int index, bool reveal = false)
    {
        if (QuickSearchMode.Peek() == QuickSearchModeValue.Content)
        {
            var contentResults = QuickSearchContentResults.Peek();
            if (index < 0 || index >= contentResults.Count) return Task.FromResult(false);
            return ActivateContentSearchHitAsync(contentResults[index], reveal);
        }
        var results = QuickSearchResults.Peek();
        if (index < 0 || index >= results.Count) return Task.FromResult(false);
        return ActivateQuickSearchHitAsync(results[index], reveal);
    }

    Task<bool> ActivateContentSearchHitAsync(ContentSearchHit hit, bool reveal) =>
        ActivateQuickSearchHitAsync(new QuickSearchHit(hit.Entry, hit.Root, hit.RelativeFolder, hit.Score, false), reveal);

    async Task<bool> ActivateQuickSearchHitAsync(QuickSearchHit? hit, bool reveal)
    {
        if (hit is null) return false;
        CloseQuickSearch();
        try
        {
            if (reveal)
            {
                string path = hit.Path;
                string? parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path));
                if (string.IsNullOrEmpty(parent))
                {
                    if (Directory.Exists(path))
                    {
                        await NavigateAsync(path).ConfigureAwait(true);
                        return true;
                    }
                    return false;
                }
                await NavigateAsync(parent, addToHistory: true, forceReload: false, selectPath: path).ConfigureAwait(true);
                return true;
            }
            await OpenEntryAsync(hit.Entry).ConfigureAwait(true);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Notify(Awaf.Core.Loc.T("无法打开所选项目：") + ex.Message, NoticeKind.Error);
            return false;
        }
    }
}
