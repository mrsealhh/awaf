using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class SessionRecoveryTests
{
    static string SettingsPath(TempWorkspace ws) => ws.PathOf("profile/settings.json");

    static AwafStore NewStore(TempWorkspace ws, bool persist = true, bool restore = true, bool autoLoad = false, string? recoveryPath = null)
    {
        return new AwafStore(
            persist: persist,
            settingsPath: SettingsPath(ws),
            restoreSession: restore,
            autoLoad: autoLoad,
            indexDirectory: ws.Dir("profile/index"),
            recoveryPath: recoveryPath);
    }

    static SessionRecoverySnapshot Snapshot(params SavedTab[] tabs) => new()
    {
        SchemaVersion = SessionRecoveryStore.CurrentSchemaVersion,
        SavedAtUtc = DateTimeOffset.UtcNow,
        Tabs = [.. tabs],
        ActiveTab = 0,
    };

    [Fact]
    public void Snapshot_SaveLoad_RoundTripsTabsActiveRecentAndTimestamp()
    {
        using var ws = new TempWorkspace("recovery-roundtrip");
        string path = ws.PathOf("profile/settings.json.recovery");
        var stamp = new DateTimeOffset(2026, 12, 22, 8, 30, 0, TimeSpan.Zero);
        var snapshot = new SessionRecoverySnapshot
        {
            SavedAtUtc = stamp,
            Tabs =
            [
                new SavedTab(ws.Dir("work"), Pinned: true, Title: "Work"),
                new SavedTab(Locations.Home),
                new SavedTab(Locations.Recycle),
            ],
            ActiveTab = 2,
            RecentLocations = [ws.PathOf("work"), Locations.Home],
            RecentFiles = [ws.Write("work/readme.md", "hello")],
            LastFolder = ws.PathOf("work"),
        };

        Assert.True(SessionRecoveryStore.Save(snapshot, path));
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
        string json = File.ReadAllText(path);
        Assert.Contains("Work", json);
        Assert.Contains("readme.md", json);

        var loaded = SessionRecoveryStore.Load(path);
        Assert.NotNull(loaded);
        Assert.Equal(SessionRecoveryStore.CurrentSchemaVersion, loaded!.SchemaVersion);
        Assert.Equal(stamp, loaded.SavedAtUtc);
        Assert.Equal(3, loaded.Tabs.Count);
        Assert.True(loaded.Tabs[0].Pinned);
        Assert.Equal("Work", loaded.Tabs[0].Title);
        Assert.Equal(2, loaded.ActiveTab);
        Assert.Equal([ws.PathOf("work"), Locations.Home], loaded.RecentLocations);
        Assert.Single(loaded.RecentFiles);
        Assert.Equal(ws.PathOf("work"), loaded.LastFolder);
    }

    [Fact]
    public void Snapshot_Normalize_BoundsTabsAndRecents_AndClampsActive()
    {
        var snapshot = new SessionRecoverySnapshot
        {
            Tabs = [.. Enumerable.Range(0, 40).Select(i => new SavedTab("tab" + i, i % 2 == 0, i == 0 ? new string('t', 200) : " "))],
            ActiveTab = 39,
            RecentLocations = [.. Enumerable.Range(0, 30).Select(i => "loc" + i), "", "loc0"],
            RecentFiles = [.. Enumerable.Range(0, 30).Select(i => "file" + i), "  "],
            LastFolder = "  ",
        };

        snapshot.Normalize();

        Assert.Equal(SessionRecoveryStore.MaxTabs, snapshot.Tabs.Count);
        Assert.Equal(120, snapshot.Tabs[0].Title!.Length);
        Assert.Null(snapshot.Tabs[1].Title);
        Assert.Equal(SessionRecoveryStore.MaxTabs - 1, snapshot.ActiveTab);
        Assert.Equal(SessionRecoveryStore.MaxRecentLocations, snapshot.RecentLocations.Count);
        Assert.Equal(SessionRecoveryStore.MaxRecentFiles, snapshot.RecentFiles.Count);
        Assert.Equal("loc0", snapshot.RecentLocations[0]);
        Assert.Null(snapshot.LastFolder);
        Assert.NotEqual(default, snapshot.SavedAtUtc);
        var blank = Snapshot(new SavedTab(" "));
        blank.Normalize();
        Assert.Empty(blank.Tabs);
    }

    [Fact]
    public void Snapshot_Normalize_BlankAndNullEntriesAreDropped_AndActiveClampedToZero()
    {
        var snapshot = new SessionRecoverySnapshot
        {
            Tabs = [new SavedTab(""), new SavedTab("   "), null!],
            ActiveTab = 9,
            RecentLocations = null!,
            RecentFiles = null!,
        };
        snapshot.Normalize();
        Assert.Empty(snapshot.Tabs);
        Assert.Equal(0, snapshot.ActiveTab);
        Assert.Empty(snapshot.RecentLocations);
        Assert.Empty(snapshot.RecentFiles);
    }

    [Fact]
    public void Load_Missing_ReturnsNull()
    {
        using var ws = new TempWorkspace("recovery-missing");
        Assert.Null(SessionRecoveryStore.Load(ws.PathOf("profile/nope.recovery")));
        Assert.Null(SessionRecoveryStore.Load(""));
        Assert.False(SessionRecoveryStore.Exists(ws.PathOf("profile/nope.recovery")));
    }

    [Fact]
    public void Load_CorruptJson_ReturnsNull()
    {
        using var ws = new TempWorkspace("recovery-corrupt");
        string path = ws.Write("profile/settings.json.recovery", "{ not valid json");
        Assert.Null(SessionRecoveryStore.Load(path));
    }

    [Fact]
    public void Load_UnsupportedSchemaVersion_ReturnsNull()
    {
        using var ws = new TempWorkspace("recovery-schema");
        string path = ws.PathOf("profile/settings.json.recovery");
        var snapshot = Snapshot(new SavedTab(ws.Root));
        snapshot.SchemaVersion = SessionRecoveryStore.CurrentSchemaVersion + 1;
        Assert.True(SessionRecoveryStore.Save(snapshot, path));
        // Save normalizes to the current schema; overwrite with an explicitly unsupported document.
        string json = File.ReadAllText(path).Replace($"\"SchemaVersion\": {SessionRecoveryStore.CurrentSchemaVersion}", "\"SchemaVersion\": 99");
        File.WriteAllText(path, json);
        Assert.Null(SessionRecoveryStore.Load(path));
    }

    [Fact]
    public void Load_OversizedSnapshot_IsIgnored()
    {
        using var ws = new TempWorkspace("recovery-oversized");
        string path = ws.PathOf("profile/settings.json.recovery");
        string padding = new string('x', SessionRecoveryStore.MaxSnapshotBytes + 128);
        ws.Write("profile/settings.json.recovery", "{\"SchemaVersion\":1,\"Padding\":\"" + padding + "\"}");
        Assert.Null(SessionRecoveryStore.Load(path));
    }

    [Fact]
    public void Save_OverwritesAtomically_AndCreatesMissingDirectory()
    {
        using var ws = new TempWorkspace("recovery-atomic");
        string path = ws.PathOf("deep/new/dir/session.recovery");
        var first = Snapshot(new SavedTab(ws.Dir("one")));
        var second = Snapshot(new SavedTab(ws.Dir("two")), new SavedTab(ws.Dir("three")));
        Assert.True(SessionRecoveryStore.Save(first, path));
        Assert.True(SessionRecoveryStore.Save(second, path));
        Assert.False(File.Exists(path + ".tmp"));
        var loaded = SessionRecoveryStore.Load(path);
        Assert.NotNull(loaded);
        Assert.Equal(2, loaded!.Tabs.Count);
        Assert.EndsWith("two", loaded.Tabs[0].Path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Save_UnwritableTarget_ReturnsFalseWithoutThrowingOrLeavingTemp()
    {
        using var ws = new TempWorkspace("recovery-unwritable");
        string asDirectory = ws.Dir("profile/settings.json.recovery");
        Assert.False(SessionRecoveryStore.Save(Snapshot(new SavedTab(ws.Root)), asDirectory));
        Assert.False(File.Exists(asDirectory + ".tmp"));

        string readOnly = ws.PathOf("profile/readonly.recovery");
        Assert.True(SessionRecoveryStore.Save(Snapshot(new SavedTab(ws.Root)), readOnly));
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        try
        {
            Assert.False(SessionRecoveryStore.Save(Snapshot(new SavedTab(ws.Root)), readOnly));
            Assert.False(File.Exists(readOnly + ".tmp"));
            Assert.True(SessionRecoveryStore.Load(readOnly) is not null);
        }
        finally
        {
            File.SetAttributes(readOnly, FileAttributes.Normal);
        }
        Assert.Throws<ArgumentNullException>(() => SessionRecoveryStore.Save(null!, readOnly));
        Assert.False(SessionRecoveryStore.Save(Snapshot(new SavedTab(ws.Root)), ""));
    }

    [Fact]
    public void DefaultPathFor_AppendsRecoverySuffix()
    {
        Assert.Equal(@"C:\data\settings.json.recovery", SessionRecoveryStore.DefaultPathFor(@"C:\data\settings.json"));
    }

    [Fact]
    public async Task Store_WritesRecoveryAfterTabChanges_DebouncedAndFlushWritesLatestState()
    {
        using var ws = new TempWorkspace("recovery-store-flush");
        string a = ws.Dir("profile/a");
        string b = ws.Dir("profile/b");
        using var store = NewStore(ws);
        store.RecoveryDebounceMilliseconds = 100000;

        await store.NewTabAsync(a);
        await store.NewTabAsync(b);
        store.TogglePinTab(1);

        string path = SessionRecoveryStore.DefaultPathFor(SettingsPath(ws));
        Assert.Equal(path, store.RecoverySnapshotPath);
        Assert.False(File.Exists(path));
        Assert.True(store.FlushRecoverySnapshot());
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));

        var snapshot = SessionRecoveryStore.Load(path);
        Assert.NotNull(snapshot);
        Assert.Equal(3, snapshot!.Tabs.Count);
        Assert.Equal(2, snapshot.ActiveTab);
        Assert.True(snapshot.Tabs[1].Pinned);
        Assert.Equal(Locations.Home, snapshot.Tabs[0].Path);
        Assert.Equal(b, snapshot.Tabs[2].Path);
        Assert.Equal(b, snapshot.RecentLocations[0]);
    }

    [Fact]
    public async Task Store_DebouncedAutosave_CoalescesRapidChangesIntoLatestSnapshot()
    {
        using var ws = new TempWorkspace("recovery-store-debounce");
        string a = ws.Dir("profile/a");
        string b = ws.Dir("profile/b");
        using var store = NewStore(ws);
        store.RecoveryDebounceMilliseconds = 60;

        await store.NewTabAsync(a);
        await store.NewTabAsync(b);
        store.TogglePinTab(1);
        store.AddRecentFile(ws.Write("profile/readme.txt", "x"));

        string path = SessionRecoveryStore.DefaultPathFor(SettingsPath(ws));
        await TempWorkspace.WaitAsync(() => File.Exists(path), 5000);
        Assert.True(File.Exists(path));
        var snapshot = SessionRecoveryStore.Load(path);
        Assert.NotNull(snapshot);
        Assert.Equal(3, snapshot!.Tabs.Count);
        Assert.Equal(2, snapshot.ActiveTab);
        Assert.True(snapshot.Tabs[1].Pinned);
        Assert.Contains(snapshot.RecentFiles, f => f.EndsWith("readme.txt", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Store_CrashRecovery_RestoresTabsActiveTitlePinnedRecentAndConsumesFile()
    {
        using var ws = new TempWorkspace("recovery-store-crash");
        string a = ws.Dir("profile/a");
        string b = ws.Dir("profile/b");
        string recentFile = ws.Write("profile/readme.txt", "hello");
        string recoveryPath = SessionRecoveryStore.DefaultPathFor(SettingsPath(ws));

        var crashed = NewStore(ws);
        crashed.RecoveryDebounceMilliseconds = 100000;
        await crashed.NewTabAsync(a);
        await crashed.NewTabAsync(b);
        crashed.TogglePinTab(1);
        crashed.PromptRenameTab(1);
        await crashed.SubmitDialogAsync("Work");
        crashed.AddRecentFile(recentFile);
        await crashed.SwitchTabAsync(0);
        Assert.True(crashed.SimulateCrashForTests());
        Assert.True(File.Exists(recoveryPath));

        using var restored = NewStore(ws, autoLoad: true);
        Assert.True(restored.RecoveredSession);
        Assert.Equal(3, restored.RecoveredTabCount);
        Assert.Equal(3, restored.Tabs.Count);
        Assert.Equal(Locations.Home, restored.Tabs[0].Location);
        Assert.Equal(a, restored.Tabs[1].Location);
        Assert.True(restored.Tabs[1].Pinned);
        Assert.Equal("Work", restored.Tabs[1].CustomTitle);
        Assert.Equal(b, restored.Tabs[2].Location);
        Assert.Equal(0, restored.ActiveTab.Peek());
        Assert.Equal(recentFile, restored.RecentFiles[0]);
        Assert.Contains(b, restored.RecentLocations);
        Assert.False(File.Exists(recoveryPath));

        restored.Start();
        var notice = restored.Notice.Peek();
        Assert.NotNull(notice);
        Assert.Equal(NoticeKind.Info, notice!.Kind);
        Assert.Contains("已恢复上次未正常关闭的会话", notice.Text);
        Assert.Contains("3 个标签", notice.Text);
    }

    [Fact]
    public void Store_CrashRecovery_PrefersSnapshotOverNewerSettingsTabs()
    {
        using var ws = new TempWorkspace("recovery-store-prefer");
        string oldDir = ws.Dir("profile/old");
        string newDir = ws.Dir("profile/new");
        string settingsPath = SettingsPath(ws);
        var settings = new AwafSettings { Tabs = [new SavedTab(oldDir, Title: "Old")], RecentLocations = [oldDir] };
        Assert.True(SettingsStore.Save(settings, settingsPath));
        string recoveryPath = SessionRecoveryStore.DefaultPathFor(settingsPath);
        Assert.True(SessionRecoveryStore.Save(new SessionRecoverySnapshot
        {
            SavedAtUtc = DateTimeOffset.UtcNow.AddMinutes(1),
            Tabs = [new SavedTab(newDir, Pinned: true, Title: "Recovered")],
            ActiveTab = 0,
            RecentLocations = [newDir],
            RecentFiles = [ws.Write("profile/new.txt", "x")],
        }, recoveryPath));

        using var store = NewStore(ws);
        Assert.True(store.RecoveredSession);
        Assert.Equal(1, store.RecoveredTabCount);
        Assert.Single(store.Tabs);
        Assert.Equal(newDir, store.ActiveTabModel.Location);
        Assert.True(store.ActiveTabModel.Pinned);
        Assert.Equal("Recovered", store.ActiveTabModel.CustomTitle);
        Assert.Equal(newDir, store.RecentLocations[0]);
        Assert.False(File.Exists(recoveryPath));
    }

    [Fact]
    public async Task Store_CleanDispose_RemovesRecoveryAndPersistsSessionToSettings()
    {
        using var ws = new TempWorkspace("recovery-store-clean");
        string a = ws.Dir("profile/a");
        string recoveryPath = SessionRecoveryStore.DefaultPathFor(SettingsPath(ws));
        using (var store = NewStore(ws))
        {
            store.RecoveryDebounceMilliseconds = 100000;
            await store.NewTabAsync(a);
            Assert.True(store.FlushRecoverySnapshot());
            Assert.True(File.Exists(recoveryPath));
        }
        Assert.False(File.Exists(recoveryPath));

        var saved = SettingsStore.Load(SettingsPath(ws));
        Assert.Equal(2, saved.Tabs.Count);
        Assert.Equal(a, saved.Tabs[1].Path);

        using var next = NewStore(ws, autoLoad: true);
        Assert.False(next.RecoveredSession);
        Assert.Equal(0, next.RecoveredTabCount);
        Assert.Equal(2, next.Tabs.Count);
        Assert.Equal(a, next.Tabs[1].Location);
        next.Start();
        Assert.Null(next.Notice.Peek());
    }

    [Fact]
    public void Store_CorruptRecovery_IsIgnoredConsumedAndFallsBackToSettings()
    {
        using var ws = new TempWorkspace("recovery-store-corrupt");
        string savedDir = ws.Dir("profile/saved");
        string settingsPath = SettingsPath(ws);
        Assert.True(SettingsStore.Save(new AwafSettings { Tabs = [new SavedTab(savedDir, Title: "Saved")], ActiveTab = 0 }, settingsPath));
        string recoveryPath = SessionRecoveryStore.DefaultPathFor(settingsPath);
        File.WriteAllText(recoveryPath, "{ broken recovery");

        using var store = NewStore(ws);
        Assert.False(store.RecoveredSession);
        Assert.Single(store.Tabs);
        Assert.Equal(savedDir, store.ActiveTabModel.Location);
        Assert.Equal("Saved", store.ActiveTabModel.CustomTitle);
        Assert.False(File.Exists(recoveryPath));
    }

    [Fact]
    public void Store_Recovery_MissingFoldersSkipped_VirtualHomeRecycleRestored()
    {
        using var ws = new TempWorkspace("recovery-store-missing");
        string existing = ws.Dir("profile/existing");
        string missing = ws.PathOf("profile/missing");
        string recoveryPath = SessionRecoveryStore.DefaultPathFor(SettingsPath(ws));
        Assert.True(SessionRecoveryStore.Save(new SessionRecoverySnapshot
        {
            SavedAtUtc = DateTimeOffset.UtcNow,
            Tabs =
            [
                new SavedTab(missing),
                new SavedTab(existing, Title: "Existing"),
                new SavedTab(Locations.Home),
                new SavedTab(Locations.Recycle),
            ],
            ActiveTab = 1,
            RecentLocations = [missing, existing],
        }, recoveryPath));

        using var store = NewStore(ws);
        Assert.True(store.RecoveredSession);
        Assert.Equal(3, store.RecoveredTabCount);
        Assert.Equal(3, store.Tabs.Count);
        Assert.Equal(existing, store.Tabs[0].Location);
        Assert.Equal("Existing", store.Tabs[0].CustomTitle);
        Assert.Equal(Locations.Home, store.Tabs[1].Location);
        Assert.Equal(Locations.Recycle, store.Tabs[2].Location);
        Assert.Equal(Locations.Home, store.ActiveTabModel.Location);
    }

    [Fact]
    public void Store_Recovery_RestoresArchiveAndEnabledLibraryVirtualTabs_SkipsUnknown()
    {
        using var ws = new TempWorkspace("recovery-store-virtual");
        string zip = ws.Write("profile/bundle.zip", "not a real zip");
        string missingZip = ws.Write("profile/gone.zip", "x");
        File.Delete(missingZip);
        string archiveLoc = Locations.ArchiveLocation(zip, "docs");
        string missingArchiveLoc = Locations.ArchiveLocation(missingZip, "docs");
        string libraryLoc = Locations.LibraryLocation(LibraryCatalog.DocumentsId);
        string recoveryPath = SessionRecoveryStore.DefaultPathFor(SettingsPath(ws));
        Assert.True(SessionRecoveryStore.Save(new SessionRecoverySnapshot
        {
            SavedAtUtc = DateTimeOffset.UtcNow,
            Tabs =
            [
                new SavedTab(archiveLoc, Title: "Archive"),
                new SavedTab(libraryLoc),
                new SavedTab("awaf://library/unknown"),
                new SavedTab(missingArchiveLoc),
            ],
            ActiveTab = 0,
        }, recoveryPath));

        using var store = NewStore(ws);
        Assert.True(store.RecoveredSession);
        Assert.Equal(2, store.Tabs.Count);
        Assert.Equal(archiveLoc, store.Tabs[0].Location);
        Assert.Equal("Archive", store.Tabs[0].CustomTitle);
        Assert.Equal(libraryLoc, store.Tabs[1].Location);
    }

    [Fact]
    public void Store_Recovery_RespectsDisabledLibrarySetting()
    {
        using var ws = new TempWorkspace("recovery-store-library-off");
        string settingsPath = SettingsPath(ws);
        string docs = Locations.LibraryLocation(LibraryCatalog.DocumentsId);
        var settings = new AwafSettings();
        settings.Normalize();
        settings.Libraries.Single(l => l.Id == LibraryCatalog.DocumentsId).Enabled = false;
        Assert.True(SettingsStore.Save(settings, settingsPath));
        string recoveryPath = SessionRecoveryStore.DefaultPathFor(settingsPath);
        Assert.True(SessionRecoveryStore.Save(new SessionRecoverySnapshot
        {
            SavedAtUtc = DateTimeOffset.UtcNow,
            Tabs = [new SavedTab(docs), new SavedTab(Locations.Home)],
            ActiveTab = 0,
        }, recoveryPath));

        using var store = NewStore(ws);
        Assert.True(store.RecoveredSession);
        Assert.Single(store.Tabs);
        Assert.Equal(Locations.Home, store.ActiveTabModel.Location);
        Assert.Equal(1, store.RecoveredTabCount);
    }

    [Fact]
    public void Store_Recovery_BoundsSnapshotTabsAndRecents()
    {
        using var ws = new TempWorkspace("recovery-store-bounds");
        string[] dirs = [.. Enumerable.Range(0, 30).Select(i => ws.Dir("profile/d" + i))];
        string recoveryPath = SessionRecoveryStore.DefaultPathFor(SettingsPath(ws));
        Assert.True(SessionRecoveryStore.Save(new SessionRecoverySnapshot
        {
            SavedAtUtc = DateTimeOffset.UtcNow,
            Tabs = [.. dirs.Select(d => new SavedTab(d))],
            ActiveTab = 29,
            RecentLocations = [.. dirs],
            RecentFiles = [.. dirs.Select(d => Path.Combine(d, "f.txt"))],
        }, recoveryPath));

        using var store = NewStore(ws);
        Assert.True(store.RecoveredSession);
        Assert.Equal(SessionRecoveryStore.MaxTabs, store.Tabs.Count);
        Assert.Equal(SessionRecoveryStore.MaxTabs, store.RecoveredTabCount);
        Assert.Equal(SessionRecoveryStore.MaxTabs - 1, store.ActiveTab.Peek());
        Assert.Equal(SessionRecoveryStore.MaxRecentLocations, store.RecentLocations.Count);
        Assert.Equal(SessionRecoveryStore.MaxRecentFiles, store.RecentFiles.Count);
    }

    [Fact]
    public async Task Store_Recovery_UnwritablePath_DoesNotThrowOrBreakPersistence()
    {
        using var ws = new TempWorkspace("recovery-store-unwritable");
        string folder = ws.Dir("profile/work");
        string asDirectory = ws.Dir("profile/settings.json.recovery");
        using (var store = NewStore(ws, recoveryPath: asDirectory))
        {
            store.RecoveryDebounceMilliseconds = 20;
            await store.NewTabAsync(folder);
            Assert.False(store.FlushRecoverySnapshot());
            store.Persist();
        }
        using var next = NewStore(ws);
        Assert.Equal(2, next.Tabs.Count);
        Assert.Equal(folder, next.Tabs[1].Location);
    }

    [Fact]
    public void Store_Recovery_DisabledWithoutPersistOrExplicitPath()
    {
        using var ws = new TempWorkspace("recovery-store-disabled");
        string recoveryPath = SessionRecoveryStore.DefaultPathFor(SettingsPath(ws));
        Assert.True(SessionRecoveryStore.Save(Snapshot(new SavedTab(ws.Dir("profile/a"))), recoveryPath));

        var store = new AwafStore(persist: false, settingsPath: SettingsPath(ws), restoreSession: true, autoLoad: false, indexDirectory: ws.Dir("index"));
        try
        {
            Assert.False(store.RecoveredSession);
            Assert.Single(store.Tabs);
            Assert.Equal(Locations.Home, store.ActiveTabModel.Location);
            Assert.True(File.Exists(recoveryPath));
        }
        finally
        {
            store.Dispose();
        }
        Assert.True(File.Exists(recoveryPath)); // disabled store must not touch the recovery file
    }

    [Fact]
    public async Task Store_Recovery_ExplicitPathWorksWithoutPersist_AndCleanDisposeRemovesIt()
    {
        using var ws = new TempWorkspace("recovery-store-explicit");
        string folder = ws.Dir("profile/a");
        string customRecovery = ws.PathOf("custom/session.recovery");
        using (var store = new AwafStore(persist: false, settingsPath: SettingsPath(ws), restoreSession: true, autoLoad: false,
            indexDirectory: ws.Dir("index"), recoveryPath: customRecovery))
        {
            store.RecoveryDebounceMilliseconds = 100000;
            await store.NewTabAsync(folder);
            Assert.Equal(customRecovery, store.RecoverySnapshotPath);
            Assert.True(store.FlushRecoverySnapshot());
            Assert.True(File.Exists(customRecovery));
            Assert.False(File.Exists(SessionRecoveryStore.DefaultPathFor(SettingsPath(ws))));
        }
        Assert.False(File.Exists(customRecovery));

        // Recreate a snapshot at the explicit path and verify restore works for persist:false stores too.
        Assert.True(SessionRecoveryStore.Save(Snapshot(new SavedTab(folder, Title: "Explicit")), customRecovery));
        using var restored = new AwafStore(persist: false, settingsPath: SettingsPath(ws), restoreSession: true, autoLoad: false,
            indexDirectory: ws.Dir("index2"), recoveryPath: customRecovery);
        Assert.True(restored.RecoveredSession);
        Assert.Equal(1, restored.RecoveredTabCount);
        Assert.Equal(folder, restored.ActiveTabModel.Location);
        Assert.Equal("Explicit", restored.ActiveTabModel.CustomTitle);
        Assert.False(File.Exists(customRecovery));
    }

    [Fact]
    public void Store_Recovery_RestoreSessionFalseIgnoresFile_ThenCleanExitRemovesIt()
    {
        using var ws = new TempWorkspace("recovery-store-norestore");
        string folder = ws.Dir("profile/a");
        string recoveryPath = SessionRecoveryStore.DefaultPathFor(SettingsPath(ws));
        Assert.True(SessionRecoveryStore.Save(Snapshot(new SavedTab(folder)), recoveryPath));
        var store = NewStore(ws, restore: false);
        try
        {
            Assert.False(store.RecoveredSession);
            Assert.Single(store.Tabs);
            Assert.Equal(Locations.Home, store.ActiveTabModel.Location);
            Assert.True(File.Exists(recoveryPath));
        }
        finally
        {
            store.Dispose();
        }
        Assert.False(File.Exists(recoveryPath));
    }

    [Fact]
    public void Store_Recovery_ShowsFriendlyNoticeWhenHostAttaches()
    {
        using var ws = new TempWorkspace("recovery-store-headless");
        string folder = ws.Dir("profile/work");
        string settingsPath = SettingsPath(ws);
        string recoveryPath = SessionRecoveryStore.DefaultPathFor(settingsPath);
        Assert.True(SessionRecoveryStore.Save(Snapshot(new SavedTab(folder, Title: "Work")), recoveryPath));

        var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: true, autoLoad: false,
            indexDirectory: ws.Dir("index"));
        using var app = HeadlessApp.Start(store);
        var notice = store.Notice.Peek();
        Assert.NotNull(notice);
        Assert.Equal(NoticeKind.Info, notice!.Kind);
        Assert.Contains("已恢复上次未正常关闭的会话", notice.Text);
        Assert.Contains("1 个标签", notice.Text);
        store.Dispose();
    }
}
