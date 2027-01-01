using System.Diagnostics;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Read-only virtual archive browsing: archive location loading, per-entry preview/open via the bounded
/// temp caches, whole-archive extraction trigger and disposal of the caches. Supports nested archive
/// chains (e.g. outer.zip!/inner.zip!/docs) with the same read-only behavior.
/// </summary>
public sealed partial class AwafStore
{
    readonly ArchiveBrowserCache _archiveCache = new();
    readonly ArchiveNestedCache _nestedCache = new();

    public int ArchiveCacheEntryCount => _archiveCache.Count;
    public long ArchiveCacheTotalBytes => _archiveCache.TotalBytes;
    public int NestedArchiveCacheEntryCount => _nestedCache.Count;

    /// <summary>Deletes temp files tracked by the archive and nested-archive caches; they refill lazily on demand.</summary>
    internal void ReleaseArchiveCaches()
    {
        try { _archiveCache.Clear(); } catch { }
        try { _nestedCache.Clear(); } catch { }
    }

    /// <summary>Snapshot of the currently open virtual archive directory (null outside archive views).</summary>
    public State<ArchiveBrowseResult?> ArchiveListing { get; } = new((ArchiveBrowseResult?)null);

    /// <summary>Temp cache used for preview / Quick Look / shell-open extraction of inner entries.</summary>
    internal ArchiveBrowserCache ArchiveCache => _archiveCache;

    /// <summary>Bounded temp cache used to resolve nested archives extracted from outer archives.</summary>
    internal ArchiveNestedCache NestedArchiveCache => _nestedCache;

    /// <summary>Test hook replacing the shell launch for virtual archive entries.</summary>
    internal Func<string, Task>? ArchiveShellOpenHook { get; set; }

    public bool IsArchiveView => Locations.TryParseArchiveChain(ActiveTabModel.Location, out _);

    /// <summary>Parsed chain of the active virtual archive location, or null outside archive views.</summary>
    public ArchiveLocationChain? ActiveArchiveChain =>
        Locations.TryParseArchiveChain(ActiveTabModel.Location, out ArchiveLocationChain chain) ? chain : null;

    public bool IsNestedArchiveView => ActiveArchiveChain is { IsNested: true };

    public string? ActiveArchivePath => ActiveArchiveChain?.OuterArchivePath;

    public string? ActiveArchiveInnerDirectory => ActiveArchiveChain?.InnerDirectory;

    void DisposeArchiveBrowse()
    {
        try { _archiveCache.Dispose(); } catch { }
        try { _nestedCache.Dispose(); } catch { }
    }

    /// <summary>True for non-directory ZIP, TAR, TAR.GZ/TGZ, GZ, 7Z and RAR entries that can be browsed as virtual folders.</summary>
    public bool CanBrowseArchive(FileEntry? entry) =>
        entry is { IsDirectory: false } && ArchiveBrowserService.IsArchiveFileName(entry.Name);

    /// <summary>Opens an archive in the current tab as a read-only virtual folder (adds navigation history).</summary>
    public Task<bool> OpenArchiveAsync(string archivePath, string? innerDirectory = null) =>
        OpenArchiveChainAsync(Locations.CreateArchiveChain(archivePath, null, innerDirectory));

    /// <summary>Opens a nested archive chain in the current tab (adds navigation history).</summary>
    public Task<bool> OpenArchiveChainAsync(ArchiveLocationChain chain)
    {
        if (_disposed) return Task.FromResult(false);
        string archivePath = chain.OuterArchivePath ?? "";
        if (!PathUtil.TryNormalize(archivePath, null, out string full, out string error))
        {
            Notify(Awaf.Core.Loc.T("压缩包路径无效：") + error, NoticeKind.Error);
            return Task.FromResult(false);
        }
        if (!File.Exists(full))
        {
            Notify(Awaf.Core.Loc.T($"找不到压缩包“{Path.GetFileName(full)}”。"), NoticeKind.Error);
            return Task.FromResult(false);
        }
        var normalized = new ArchiveLocationChain(full, chain.NestedArchivePaths, ArchiveBrowserService.NormalizeInnerPath(chain.InnerDirectory));
        return NavigateAsync(Locations.ArchiveLocation(normalized));
    }

    /// <summary>Leaves the archive view and returns to the archive's real parent folder selecting the archive file.</summary>
    public async Task ExitArchiveAsync()
    {
        if (!Locations.TryParseArchiveChain(ActiveTabModel.Location, out ArchiveLocationChain chain)) return;
        string archivePath = chain.OuterArchivePath;
        string parent = Path.GetDirectoryName(archivePath) ?? "";
        if (parent.Length == 0 || !Directory.Exists(parent))
        {
            await NavigateAsync(Locations.Home).ConfigureAwait(true);
            return;
        }
        string? select = File.Exists(archivePath) ? archivePath : null;
        await NavigateAsync(parent, addToHistory: true, forceReload: true, selectPath: select).ConfigureAwait(true);
    }

    async Task<bool> LoadArchiveAsync(string archivePath, string innerDirectory, string? selectPath = null) =>
        await LoadArchiveAsync(Locations.CreateArchiveChain(archivePath, null, innerDirectory), selectPath).ConfigureAwait(true);

    async Task<bool> LoadArchiveAsync(ArchiveLocationChain chain, string? selectPath = null)
    {
        if (_disposed) return false;
        string normalizedOuter = chain.OuterArchivePath ?? "";
        try
        {
            if (PathUtil.TryNormalize(normalizedOuter, null, out string full, out _)) normalizedOuter = full;
        }
        catch { }
        string normalizedInner = ArchiveBrowserService.NormalizeInnerPath(chain.InnerDirectory);
        string[] nested = chain.NestedArchivePaths.Select(ArchiveBrowserService.NormalizeInnerPath).Where(p => p.Length > 0).ToArray();
        var canonicalChain = new ArchiveLocationChain(normalizedOuter, nested, normalizedInner);
        string location = Locations.ArchiveLocation(canonicalChain);

        int generation = ++_navGeneration;
        CancelLoad();
        UpdateWatcher(null);
        StopLibraryWatchers();
        CancelPreview();
        Preview.Value = new PreviewTargetState(null, false);
        LibraryListing.Value = null;
        _libraryOrigins.Clear();
        AddressEditing.Value = false;
        if (ViewMode.Peek() == Awaf.App.ViewMode.Columns)
        {
            ViewMode.Value = Awaf.App.ViewMode.Details;
            ResetColumnPanes();
        }

        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var ct = cts.Token;
        Listing.Value = new ListingState(location, [], [], 0, true, null, TimeSpan.Zero, DateTime.MinValue);
        ArchiveListing.Value = ArchiveBrowserService.LoadingState(canonicalChain);
        TabsVersion.Value++;

        ArchiveBrowseResult result;
        try
        {
            var options = BuildListOptions(Filter.Peek());
            result = await RunOnUiAsync(() => ArchiveBrowserService.ListDirectoryWithCache(canonicalChain, options, _nestedCache, ct), ct);
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            if (generation != _navGeneration || _disposed) return false;
            result = ArchiveBrowserService.Failure(canonicalChain, Awaf.Core.Loc.T("无法读取归档：") + ex.Message);
        }
        if (generation != _navGeneration || _disposed) return false;
        if (!string.Equals(ActiveTabModel.Location, result.Location, StringComparison.OrdinalIgnoreCase)) return false;

        ArchiveListing.Value = result;
        if (!result.Succeeded)
        {
            Listing.Value = new ListingState(location, [], [], 0, false, result.Error ?? result.Message, TimeSpan.Zero, DateTime.Now);
            TabsVersion.Value++;
            Persist();
            return false;
        }

        var all = result.AllEntries;
        var entries = result.Entries;
        Listing.Value = new ListingState(location, all, entries, 0, false, null, TimeSpan.Zero, DateTime.Now);
        _selected.Clear();
        string? selected = null;
        if (!string.IsNullOrEmpty(selectPath))
        {
            foreach (var entry in entries)
                if (string.Equals(entry.Path, selectPath, StringComparison.OrdinalIgnoreCase)) { selected = entry.Path; break; }
        }
        if (selected is null && entries.Count > 0) selected = entries[0].Path;
        if (selected is not null)
        {
            _selected.Add(selected);
            _selectionAnchor = selected;
            _selectionAnchorIndex = IndexOfRow(entries, selected);
            _selectionCursorIndex = _selectionAnchorIndex;
        }
        else
        {
            _selectionAnchor = "";
            _selectionAnchorIndex = -1;
            _selectionCursorIndex = _selectionAnchorIndex;
        }
        TabsVersion.Value++;
        SelectionVersion.Value++;
        RefreshPreviewForSelection();
        Persist();
        FocusListSoon();
        SchedulePostUseMemoryTrim();
        return true;
    }

    FileEntry? FindArchiveEntryForPreview(string path)
    {
        foreach (var entry in Listing.Peek().AllEntries)
            if (string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase)) return entry;
        return null;
    }

    static bool SameArchiveScope(ArchiveBrowseResult active, ArchiveLocationChain chain)
    {
        if (!string.Equals(active.ArchivePath, chain.OuterArchivePath, StringComparison.OrdinalIgnoreCase)) return false;
        if (active.NestedArchivePaths.Count != chain.NestedArchivePaths.Count) return false;
        for (int i = 0; i < active.NestedArchivePaths.Count; i++)
            if (!string.Equals(active.NestedArchivePaths[i], chain.NestedArchivePaths[i], StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    PreviewData? TryBuildArchiveFolderPreview(string path)
    {
        if (!Locations.TryParseArchiveChain(path, out ArchiveLocationChain chain)) return null;
        var entry = FindArchiveEntryForPreview(path);
        if (entry is not null && !entry.IsDirectory) return null;

        string inner = chain.InnerDirectory;
        var active = ArchiveListing.Peek();
        bool sameArchive = active is not null && SameArchiveScope(active, chain);
        if (inner.Length > 0 && entry is null)
        {
            if (active is null || !sameArchive || !active.DirectoryItemCounts.ContainsKey(inner)) return null;
        }
        if (inner.Length == 0 && chain.IsNested && entry is null && !sameArchive) return null;

        int count = 0;
        if (inner.Length == 0)
        {
            if (sameArchive && active!.Succeeded) count = active.CurrentEntryCount;
        }
        else if (sameArchive && active!.DirectoryItemCounts.TryGetValue(inner, out int childCount))
        {
            count = childCount;
        }
        string name = inner.Length == 0
            ? ArchiveBrowserService.ArchiveNameFor(chain.OuterArchivePath)
            : inner[(inner.LastIndexOf('/') + 1)..];
        return new PreviewData(path, name, PreviewKind.Folder, FileKind.Folder, 0, DateTime.MinValue, DateTime.MinValue,
            ChildCount: count, Message: Awaf.Core.Loc.T("归档内文件夹 · 双击进入浏览"));
    }

    async Task<PreviewData> ResolvePreviewDataAsync(string path, FileEntry? knownEntry, CancellationToken ct)
    {
        if (Locations.TryParseRecycleItemLocation(path, out _) && RecycleEntryForPath(path) is { } recycleEntry)
            return await ResolveRecyclePreviewAsync(path, recycleEntry, ct).ConfigureAwait(true);
        if (!Locations.TryParseArchiveChain(path, out ArchiveLocationChain chain))
            return await RunOnUiAsync(() => PreviewService.Load(path, ct), ct).ConfigureAwait(true);
        PreviewData? folder = TryBuildArchiveFolderPreview(path);
        if (folder is not null) return folder;
        string inner = chain.InnerDirectory;
        string name = knownEntry?.Name ?? (inner.Contains('/') ? inner[(inner.LastIndexOf('/') + 1)..] : inner);
        if (name.Length == 0) name = ArchiveBrowserService.ArchiveNameFor(chain.OuterArchivePath);
        long knownSize = knownEntry?.Size ?? -1;
        return await RunOnUiAsync(() => LoadArchiveEntryPreview(chain, path, name, knownSize, ct), ct).ConfigureAwait(true);
    }

    PreviewData LoadArchiveEntryPreview(ArchiveLocationChain chain, string virtualPath, string name, long knownSize, CancellationToken ct)
    {
        if (chain.InnerDirectory.Length == 0)
        {
            return new PreviewData(virtualPath, name, PreviewKind.Error, FileClassifier.Classify(name, false),
                knownSize < 0 ? 0 : knownSize, DateTime.MinValue, DateTime.MinValue,
                Message: Awaf.Core.Loc.T("未指定要预览的归档条目。"));
        }
        string archivePath = chain.OuterArchivePath;
        if (chain.NestedArchivePaths.Count > 0)
        {
            ArchiveNestedResolveResult nested = _nestedCache.Resolve(archivePath, chain.NestedArchivePaths, ct);
            if (!nested.Succeeded)
            {
                return new PreviewData(virtualPath, name, PreviewKind.Error, FileClassifier.Classify(name, false),
                    knownSize < 0 ? 0 : knownSize, DateTime.MinValue, DateTime.MinValue,
                    Message: nested.Error ?? Awaf.Core.Loc.T("无法打开嵌套归档。"));
            }
            archivePath = nested.ArchivePath;
        }
        ArchiveCacheResult cached = _archiveCache.GetOrExtract(archivePath, chain.InnerDirectory, ArchiveBrowserCache.PreviewMaxEntryBytes, ct);
        if (!cached.Succeeded || cached.FilePath is null)
        {
            return new PreviewData(virtualPath, name, PreviewKind.Error, FileClassifier.Classify(name, false),
                knownSize < 0 ? 0 : knownSize, DateTime.MinValue, DateTime.MinValue,
                Message: cached.Error ?? Awaf.Core.Loc.T("无法预览归档条目。"));
        }
        PreviewData data;
        try
        {
            data = PreviewService.Load(cached.FilePath, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return new PreviewData(virtualPath, name, PreviewKind.Error, FileClassifier.Classify(name, false),
                knownSize < 0 ? 0 : knownSize, DateTime.MinValue, DateTime.MinValue,
                Message: Awaf.Core.Loc.T("无法预览：") + ex.Message);
        }
        return data with
        {
            Path = virtualPath,
            Name = name,
            Size = knownSize >= 0 ? knownSize : data.Size,
            Modified = DateTime.MinValue,
            Created = DateTime.MinValue,
        };
    }

    /// <summary>
    /// Extracts the archive entry for shell open into the bounded temp cache and returns the temp path
    /// (never the real archive or archive directory). Exposed internally for tests.
    /// </summary>
    internal async Task<string?> PrepareArchiveEntryForOpenAsync(string virtualPath, CancellationToken ct = default)
    {
        if (!Locations.TryParseArchiveChain(virtualPath, out ArchiveLocationChain chain) || chain.InnerDirectory.Length == 0) return null;
        string archivePath = chain.OuterArchivePath;
        if (chain.NestedArchivePaths.Count > 0)
        {
            ArchiveNestedResolveResult nested = await RunOnUiAsync(
                () => _nestedCache.Resolve(archivePath, chain.NestedArchivePaths, ct), ct).ConfigureAwait(true);
            if (!nested.Succeeded)
            {
                Notify(nested.Error ?? Awaf.Core.Loc.T("无法打开嵌套归档。"), NoticeKind.Error);
                return null;
            }
            archivePath = nested.ArchivePath;
        }
        string entryInner = chain.InnerDirectory;
        ArchiveCacheResult result = await RunOnUiAsync(
            () => _archiveCache.GetOrExtract(archivePath, entryInner, ArchiveBrowserCache.OpenMaxEntryBytes, ct), ct).ConfigureAwait(true);
        if (!result.Succeeded || result.FilePath is null)
        {
            Notify(result.Error ?? Awaf.Core.Loc.T("无法打开归档条目。"), NoticeKind.Error);
            return null;
        }
        return result.FilePath;
    }

    async Task OpenArchiveEntryInShellAsync(string virtualPath)
    {
        string? tempPath;
        try
        {
            tempPath = await PrepareArchiveEntryForOpenAsync(virtualPath).ConfigureAwait(true);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Notify(Awaf.Core.Loc.T("无法打开此条目：") + ex.Message, NoticeKind.Error);
            return;
        }
        if (tempPath is null) return;
        try
        {
            if (ArchiveShellOpenHook is { } hook)
            {
                await hook(tempPath).ConfigureAwait(true);
                return;
            }
            Process.Start(new ProcessStartInfo(tempPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Notify(Awaf.Core.Loc.T("无法打开此文件：") + ex.Message, NoticeKind.Error);
        }
    }

    /// <summary>
    /// Handles Enter/double-click on rows inside a read-only archive view: directories navigate inside
    /// the archive, archive files extend the nested chain and open as another virtual archive, and all
    /// other files are extracted to the bounded temp cache and opened with the shell.
    /// </summary>
    async Task<bool> TryOpenVirtualArchiveEntryAsync(FileEntry entry, bool newTab)
    {
        if (!Locations.TryParseArchiveChain(entry.Path, out ArchiveLocationChain chain)) return false;
        if (entry.IsDirectory)
        {
            if (newTab) await NewTabAsync(entry.Path).ConfigureAwait(true);
            else await NavigateAsync(entry.Path).ConfigureAwait(true);
            return true;
        }
        string entryRelative = chain.InnerDirectory;
        if (entryRelative.Length > 0 && ArchiveBrowserService.IsArchiveFileName(entry.Name))
        {
            var nested = new List<string>(chain.NestedArchivePaths) { entryRelative };
            var next = new ArchiveLocationChain(chain.OuterArchivePath, nested, "");
            string location = Locations.ArchiveLocation(next);
            if (newTab) await NewTabAsync(location).ConfigureAwait(true);
            else await NavigateAsync(location).ConfigureAwait(true);
            return true;
        }
        if (newTab) await OpenArchiveEntryInShellAsync(entry.Path).ConfigureAwait(true);
        else await OpenArchiveEntryInShellAsync(entry.Path).ConfigureAwait(true);
        return true;
    }

    /// <summary>
    /// Banner action: extracts the whole archive currently being browsed into a unique sibling subfolder
    /// using the existing queued/safe extraction flow (with refresh, toast and undo). Nested archives and
    /// system 7z/RAR archives only support read-only browsing and report a friendly limitation.
    /// </summary>
    public async Task<ArchiveExtractResult> ExtractBrowsedArchiveToSubfolderAsync()
    {
        if (!Locations.TryParseArchiveChain(ActiveTabModel.Location, out ArchiveLocationChain chain))
            return FailureResult("", Awaf.Core.Loc.T("当前不在归档视图中。"));
        string archivePath = chain.OuterArchivePath;
        if (chain.IsNested)
        {
            string nestedBlocked = Awaf.Core.Loc.T("嵌套归档不支持整包解压");
            Notify(nestedBlocked, NoticeKind.Info);
            return FailureResult(archivePath, nestedBlocked);
        }
        if (ArchiveService.IsSystemArchiveName(archivePath))
        {
            string systemBlocked = Awaf.Core.Loc.T("7Z/RAR 归档仅支持只读浏览，暂不支持整包解压；可打开压缩包后提取单个条目。");
            Notify(systemBlocked, NoticeKind.Info);
            return FailureResult(archivePath, systemBlocked);
        }
        if (!File.Exists(archivePath))
        {
            string message = Awaf.Core.Loc.T($"找不到压缩包“{Path.GetFileName(archivePath)}”。");
            Notify(message, NoticeKind.Error);
            return FailureResult(archivePath, message);
        }
        FileEntry archiveEntry;
        try
        {
            archiveEntry = DirectoryLister.FromPath(archivePath);
        }
        catch (Exception ex)
        {
            string message = Awaf.Core.Loc.T("无法读取压缩包：") + ex.Message;
            Notify(message, NoticeKind.Error);
            return FailureResult(archivePath, message);
        }
        return await ExtractArchiveToSubfolderAsync(archiveEntry).ConfigureAwait(true);
    }
}
