using System.Diagnostics;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Read-only virtual archive browsing: archive location loading, per-entry preview/open via the bounded
/// temp cache, whole-archive extraction trigger and disposal of the cache.
/// </summary>
public sealed partial class AwafStore
{
    readonly ArchiveBrowserCache _archiveCache = new();

    /// <summary>Snapshot of the currently open virtual archive directory (null outside archive views).</summary>
    public State<ArchiveBrowseResult?> ArchiveListing { get; } = new((ArchiveBrowseResult?)null);

    /// <summary>Temp cache used for preview / Quick Look / shell-open extraction of inner entries.</summary>
    internal ArchiveBrowserCache ArchiveCache => _archiveCache;

    /// <summary>Test hook replacing the shell launch for virtual archive entries.</summary>
    internal Func<string, Task>? ArchiveShellOpenHook { get; set; }

    public bool IsArchiveView => Locations.TryParseArchiveLocation(ActiveTabModel.Location, out _, out _);

    public string? ActiveArchivePath =>
        Locations.TryParseArchiveLocation(ActiveTabModel.Location, out string archivePath, out _) ? archivePath : null;

    public string? ActiveArchiveInnerDirectory =>
        Locations.TryParseArchiveLocation(ActiveTabModel.Location, out _, out string inner) ? inner : null;

    void DisposeArchiveBrowse()
    {
        try { _archiveCache.Dispose(); } catch { }
    }

    /// <summary>True for non-directory ZIP, TAR, TAR.GZ/TGZ and GZ entries that can be browsed as virtual folders.</summary>
    public bool CanBrowseArchive(FileEntry? entry) =>
        entry is { IsDirectory: false } && ArchiveBrowserService.IsArchiveFileName(entry.Name);

    /// <summary>Opens an archive in the current tab as a read-only virtual folder (adds navigation history).</summary>
    public Task<bool> OpenArchiveAsync(string archivePath, string? innerDirectory = null)
    {
        if (_disposed) return Task.FromResult(false);
        if (!PathUtil.TryNormalize(archivePath, null, out string full, out string error))
        {
            Notify("压缩包路径无效：" + error, NoticeKind.Error);
            return Task.FromResult(false);
        }
        if (!File.Exists(full))
        {
            Notify($"找不到压缩包“{Path.GetFileName(full)}”。", NoticeKind.Error);
            return Task.FromResult(false);
        }
        return NavigateAsync(Locations.ArchiveLocation(full, innerDirectory));
    }

    /// <summary>Leaves the archive view and returns to the archive's real parent folder selecting the archive file.</summary>
    public async Task ExitArchiveAsync()
    {
        if (!Locations.TryParseArchiveLocation(ActiveTabModel.Location, out string archivePath, out _)) return;
        string parent = Path.GetDirectoryName(archivePath) ?? "";
        if (parent.Length == 0 || !Directory.Exists(parent))
        {
            await NavigateAsync(Locations.Home).ConfigureAwait(true);
            return;
        }
        string? select = File.Exists(archivePath) ? archivePath : null;
        await NavigateAsync(parent, addToHistory: true, forceReload: true, selectPath: select).ConfigureAwait(true);
    }

    async Task<bool> LoadArchiveAsync(string archivePath, string innerDirectory, string? selectPath = null)
    {
        if (_disposed) return false;
        string normalizedArchive = archivePath;
        try
        {
            if (PathUtil.TryNormalize(archivePath, null, out string full, out _)) normalizedArchive = full;
        }
        catch { }
        string normalizedInner = ArchiveBrowserService.NormalizeInnerPath(innerDirectory);
        string location = Locations.ArchiveLocation(normalizedArchive, normalizedInner);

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
        ArchiveListing.Value = ArchiveBrowserService.LoadingState(normalizedArchive, normalizedInner);
        TabsVersion.Value++;

        ArchiveBrowseResult result;
        try
        {
            var options = BuildListOptions(Filter.Peek());
            result = await RunOnUiAsync(() => ArchiveBrowserService.ListDirectory(normalizedArchive, normalizedInner, options, ct), ct);
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            if (generation != _navGeneration || _disposed) return false;
            result = ArchiveBrowserService.Failure(normalizedArchive, normalizedInner, "无法读取归档：" + ex.Message);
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
        }
        else
        {
            _selectionAnchor = "";
            _selectionAnchorIndex = -1;
        }
        TabsVersion.Value++;
        SelectionVersion.Value++;
        RefreshPreviewForSelection();
        Persist();
        FocusListSoon();
        return true;
    }

    FileEntry? FindArchiveEntryForPreview(string path)
    {
        foreach (var entry in Listing.Peek().AllEntries)
            if (string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase)) return entry;
        return null;
    }

    PreviewData? TryBuildArchiveFolderPreview(string path)
    {
        if (!Locations.TryParseArchiveLocation(path, out string archivePath, out string inner)) return null;
        if (inner.Length > 0)
        {
            var entry = FindArchiveEntryForPreview(path);
            if (entry is not null && !entry.IsDirectory) return null;
            if (entry is null)
            {
                var current = ArchiveListing.Peek();
                if (current is null ||
                    !string.Equals(current.ArchivePath, archivePath, StringComparison.OrdinalIgnoreCase) ||
                    !current.DirectoryItemCounts.ContainsKey(inner)) return null;
            }
        }
        var active = ArchiveListing.Peek();
        bool sameArchive = active is not null && string.Equals(active.ArchivePath, archivePath, StringComparison.OrdinalIgnoreCase);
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
            ? ArchiveBrowserService.ArchiveNameFor(archivePath)
            : inner[(inner.LastIndexOf('/') + 1)..];
        return new PreviewData(path, name, PreviewKind.Folder, FileKind.Folder, 0, DateTime.MinValue, DateTime.MinValue,
            ChildCount: count, Message: "归档内文件夹 · 双击进入浏览");
    }

    async Task<PreviewData> ResolvePreviewDataAsync(string path, FileEntry? knownEntry, CancellationToken ct)
    {
        if (Locations.TryParseRecycleItemLocation(path, out _) && RecycleEntryForPath(path) is { } recycleEntry)
            return await ResolveRecyclePreviewAsync(path, recycleEntry, ct).ConfigureAwait(true);
        if (!Locations.TryParseArchiveLocation(path, out string archivePath, out string inner))
            return await RunOnUiAsync(() => PreviewService.Load(path, ct), ct).ConfigureAwait(true);
        PreviewData? folder = TryBuildArchiveFolderPreview(path);
        if (folder is not null) return folder;
        string name = knownEntry?.Name ?? (inner.Contains('/') ? inner[(inner.LastIndexOf('/') + 1)..] : inner);
        if (name.Length == 0) name = ArchiveBrowserService.ArchiveNameFor(archivePath);
        long knownSize = knownEntry?.Size ?? -1;
        return await RunOnUiAsync(() => LoadArchiveEntryPreview(archivePath, inner, path, name, knownSize, ct), ct).ConfigureAwait(true);
    }

    PreviewData LoadArchiveEntryPreview(string archivePath, string inner, string virtualPath, string name, long knownSize, CancellationToken ct)
    {
        ArchiveCacheResult cached = _archiveCache.GetOrExtract(archivePath, inner, ArchiveBrowserCache.PreviewMaxEntryBytes, ct);
        if (!cached.Succeeded || cached.FilePath is null)
        {
            return new PreviewData(virtualPath, name, PreviewKind.Error, FileClassifier.Classify(name, false),
                knownSize < 0 ? 0 : knownSize, DateTime.MinValue, DateTime.MinValue,
                Message: cached.Error ?? "无法预览归档条目。");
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
                Message: "无法预览：" + ex.Message);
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
        if (!Locations.TryParseArchiveLocation(virtualPath, out string archivePath, out string inner) || inner.Length == 0) return null;
        ArchiveCacheResult result = await RunOnUiAsync(
            () => _archiveCache.GetOrExtract(archivePath, inner, ArchiveBrowserCache.OpenMaxEntryBytes, ct), ct).ConfigureAwait(true);
        if (!result.Succeeded || result.FilePath is null)
        {
            Notify(result.Error ?? "无法打开归档条目。", NoticeKind.Error);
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
            Notify("无法打开此条目：" + ex.Message, NoticeKind.Error);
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
            Notify("无法打开此文件：" + ex.Message, NoticeKind.Error);
        }
    }

    /// <summary>
    /// Banner action: extracts the whole archive currently being browsed into a unique sibling subfolder
    /// using the existing queued/safe extraction flow (with refresh, toast and undo).
    /// </summary>
    public async Task<ArchiveExtractResult> ExtractBrowsedArchiveToSubfolderAsync()
    {
        if (!Locations.TryParseArchiveLocation(ActiveTabModel.Location, out string archivePath, out _))
            return FailureResult("", "当前不在归档视图中。");
        if (!File.Exists(archivePath))
        {
            string message = $"找不到压缩包“{Path.GetFileName(archivePath)}”。";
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
            string message = "无法读取压缩包：" + ex.Message;
            Notify(message, NoticeKind.Error);
            return FailureResult(archivePath, message);
        }
        return await ExtractArchiveToSubfolderAsync(archiveEntry).ConfigureAwait(true);
    }
}
