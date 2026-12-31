using Awaf.Core;

namespace Awaf.App;

/// <summary>
/// Crash-safe session recovery: keeps a debounced, atomically written snapshot of the live workspace
/// while the app is running and consumes it on startup after an unclean exit. A normal Dispose persists
/// settings first and then removes the snapshot, so absence of the file means the last exit was clean.
/// </summary>
public sealed partial class AwafStore
{
    const int DefaultRecoveryDebounceMilliseconds = 1500;

    readonly string _recoveryPath;
    readonly bool _recoveryEnabled;
    readonly object _recoveryGate = new();
    System.Threading.Timer? _recoveryTimer;
    SessionRecoverySnapshot? _pendingRecovery;
    bool _recoveryClosed;
    bool _recoveredSession;
    int _recoveredTabCount;
    bool _recoveryNoticeAnnounced;
    int _recoveryDebounceMilliseconds = DefaultRecoveryDebounceMilliseconds;

    /// <summary>True when a crash-recovery snapshot was applied and consumed during construction.</summary>
    public bool RecoveredSession => _recoveredSession;

    /// <summary>Number of workspace tabs restored from the crash-recovery snapshot (0 when not recovered).</summary>
    public int RecoveredTabCount => _recoveredTabCount;

    internal string RecoverySnapshotPath => _recoveryPath;

    internal int RecoveryDebounceMilliseconds
    {
        get => Volatile.Read(ref _recoveryDebounceMilliseconds);
        set => Volatile.Write(ref _recoveryDebounceMilliseconds, Math.Clamp(value, 1, 60000));
    }

    void RestoreSavedTabs(IEnumerable<SavedTab> savedTabs)
    {
        foreach (var saved in savedTabs)
        {
            string loc = Locations.IsHome(saved.Path) ? Locations.Home : saved.Path;
            if (Locations.TryGetLibraryId(loc, out string libraryId))
            {
                var library = FindLibrary(libraryId);
                if (library is null || !library.Enabled) continue;
                loc = Locations.LibraryLocation(libraryId);
            }
            else if (Locations.IsRecycle(loc))
            {
                loc = Locations.Recycle;
            }
            else if (Locations.TryParseArchiveChain(loc, out ArchiveLocationChain archiveChain))
            {
                if (!File.Exists(archiveChain.OuterArchivePath)) continue;
                loc = Locations.ArchiveLocation(archiveChain);
            }
            else if (!Locations.IsHome(loc) && !Directory.Exists(loc)) continue;
            _tabs.Add(new WorkspaceTab(loc, saved.Pinned, saved.Title));
        }
    }

    SessionRecoverySnapshot BuildRecoverySnapshot()
    {
        string? lastFolder = IsHome || IsLibraryView || IsRecycleView
            ? _recentLocations.FirstOrDefault()
            : ActiveArchivePath is { } archive
                ? (Path.GetDirectoryName(archive) ?? _recentLocations.FirstOrDefault())
                : ActiveTabModel.Location;
        return new SessionRecoverySnapshot
        {
            SchemaVersion = SessionRecoveryStore.CurrentSchemaVersion,
            SavedAtUtc = DateTimeOffset.UtcNow,
            Tabs = [.. _tabs.Select(t => new SavedTab(t.Location, t.Pinned, t.CustomTitle))],
            ActiveTab = Math.Clamp(ActiveTab.Peek(), 0, Math.Max(0, _tabs.Count - 1)),
            RecentLocations = [.. _recentLocations],
            RecentFiles = [.. _recentFiles],
            LastFolder = lastFolder,
        };
    }

    /// <summary>Queues a debounced recovery snapshot after any meaningful workspace change.</summary>
    internal void ScheduleRecoverySnapshot()
    {
        if (!_recoveryEnabled || _disposed) return;
        if (_recoveryClosed) return;
        SessionRecoverySnapshot snapshot = BuildRecoverySnapshot();
        lock (_recoveryGate)
        {
            if (_recoveryClosed || _disposed) return;
            _pendingRecovery = snapshot;
            _recoveryTimer?.Dispose();
            _recoveryTimer = new System.Threading.Timer(
                static state => ((AwafStore)state!).OnRecoveryTimerElapsed(),
                this,
                Math.Clamp(_recoveryDebounceMilliseconds, 1, 60000),
                Timeout.Infinite);
        }
    }

    void OnRecoveryTimerElapsed()
    {
        lock (_recoveryGate)
        {
            if (_recoveryClosed || _disposed) return;
            _recoveryTimer?.Dispose();
            _recoveryTimer = null;
            SessionRecoverySnapshot? snapshot = _pendingRecovery;
            _pendingRecovery = null;
            if (snapshot is null) return;
            snapshot.SavedAtUtc = DateTimeOffset.UtcNow;
            SessionRecoveryStore.Save(snapshot, _recoveryPath);
        }
    }

    /// <summary>Immediately writes the latest workspace snapshot, bypassing the debounce delay.</summary>
    internal bool FlushRecoverySnapshot()
    {
        if (!_recoveryEnabled) return false;
        SessionRecoverySnapshot snapshot;
        lock (_recoveryGate)
        {
            if (_recoveryClosed || _disposed) return false;
            _recoveryTimer?.Dispose();
            _recoveryTimer = null;
            snapshot = _pendingRecovery ?? BuildRecoverySnapshot();
            _pendingRecovery = null;
            snapshot.SavedAtUtc = DateTimeOffset.UtcNow;
            return SessionRecoveryStore.Save(snapshot, _recoveryPath);
        }
    }

    /// <summary>
    /// Test seam: flushes the current snapshot and stops timers without deleting the file, emulating a
    /// process crash (the store can no longer persist or clean up afterwards).
    /// </summary>
    internal bool SimulateCrashForTests()
    {
        if (!_recoveryEnabled) return false;
        lock (_recoveryGate)
        {
            if (_disposed) return false;
            _recoveryTimer?.Dispose();
            _recoveryTimer = null;
            _pendingRecovery = null;
            var snapshot = BuildRecoverySnapshot();
            snapshot.SavedAtUtc = DateTimeOffset.UtcNow;
            bool written = SessionRecoveryStore.Save(snapshot, _recoveryPath);
            _recoveryClosed = true;
            _disposed = true;
            return written;
        }
    }

    void AnnounceRecoveredSessionIfNeeded()
    {
        if (!_recoveredSession || _recoveryNoticeAnnounced || _disposed) return;
        _recoveryNoticeAnnounced = true;
        Notify(Awaf.Core.Loc.T($"已恢复上次未正常关闭的会话（{_recoveredTabCount} 个标签）"), NoticeKind.Info);
    }

    void StopRecoverySchedulerForExit()
    {
        if (!_recoveryEnabled) return;
        lock (_recoveryGate)
        {
            _recoveryClosed = true;
            _pendingRecovery = null;
            _recoveryTimer?.Dispose();
            _recoveryTimer = null;
        }
    }

    void DeleteRecoveryOnCleanExit()
    {
        if (!_recoveryEnabled) return;
        lock (_recoveryGate)
        {
            _recoveryClosed = true;
            SessionRecoveryStore.Delete(_recoveryPath);
        }
    }
}
