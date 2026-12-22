using Awaf.Core;

namespace Awaf.Tests;

public sealed class SettingsRecoveryTests
{
    static string PathOf(TempWorkspace ws) => ws.PathOf("profile/settings.json");

    static AwafSettings WithAccent(string accent, bool light = false) => new()
    {
        Accent = accent,
        IsLight = light,
        Tabs = [new SavedTab(@"C:\work", Title: "Work")],
    };

    [Fact]
    public void Save_BacksUpPreviousValidSettings_AndUpdatesBackupOnEachSuccessfulSave()
    {
        using var ws = new TempWorkspace("settings-backup-cycle");
        string path = PathOf(ws);
        string backup = SettingsStore.BackupPath(path);
        Assert.Equal(path + ".bak", backup);

        Assert.True(SettingsStore.Save(WithAccent("azure"), path));
        Assert.False(File.Exists(backup)); // first save has no previous valid file to preserve

        Assert.True(SettingsStore.Save(WithAccent("violet"), path));
        Assert.True(File.Exists(backup));
        Assert.Equal("azure", SettingsStore.Load(backup).Accent);
        Assert.Equal("violet", SettingsStore.Load(path).Accent);

        Assert.True(SettingsStore.Save(WithAccent("rose"), path));
        Assert.Equal("violet", SettingsStore.Load(backup).Accent);
        Assert.Equal("rose", SettingsStore.Load(path).Accent);
        Assert.False(File.Exists(path + ".tmp"));
        Assert.False(File.Exists(backup + ".tmp"));
    }

    [Fact]
    public void Load_CorruptPrimary_FallsBackToBackup_AndRestoresPrimary()
    {
        using var ws = new TempWorkspace("settings-backup-corrupt");
        string path = PathOf(ws);
        string backup = SettingsStore.BackupPath(path);
        Assert.True(SettingsStore.Save(WithAccent("azure"), path));
        Assert.True(SettingsStore.Save(WithAccent("violet"), path));
        File.WriteAllText(path, "{ this is not json");
        Assert.True(File.Exists(backup));

        var loaded = SettingsStore.Load(path);
        Assert.Equal("azure", loaded.Accent);
        Assert.Single(loaded.Tabs);
        Assert.Equal("Work", loaded.Tabs[0].Title);

        // Primary was restored from the backup and is valid again without altering the backup.
        Assert.Equal("azure", SettingsStore.Load(path).Accent);
        Assert.Equal("azure", SettingsStore.Load(backup).Accent);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void Load_MissingPrimary_RestoresFromBackup()
    {
        using var ws = new TempWorkspace("settings-backup-missing");
        string path = PathOf(ws);
        string backup = SettingsStore.BackupPath(path);
        Assert.True(SettingsStore.Save(WithAccent("azure"), path));
        Assert.True(SettingsStore.Save(WithAccent("violet"), path));
        File.Delete(path);
        Assert.True(File.Exists(backup));

        var loaded = SettingsStore.Load(path);
        Assert.Equal("azure", loaded.Accent);
        Assert.True(File.Exists(path));
        Assert.Equal("azure", SettingsStore.Load(path).Accent);
    }

    [Fact]
    public void Load_BothPrimaryAndBackupCorrupt_ReturnsDefaultsWithoutThrowing()
    {
        using var ws = new TempWorkspace("settings-backup-both-bad");
        string path = PathOf(ws);
        string backup = SettingsStore.BackupPath(path);
        ws.Write("profile/settings.json", "{ bad primary");
        ws.Write("profile/settings.json.bak", "not json either");

        var loaded = SettingsStore.Load(path);
        Assert.False(loaded.IsLight);
        Assert.Equal("aurora", loaded.Accent);
        Assert.Equal("details", loaded.DefaultView);
        Assert.Empty(loaded.Tabs);
        Assert.True(File.Exists(backup));
    }

    [Fact]
    public void Save_WithCorruptPrimary_DoesNotClobberGoodBackupWithCorruptContent()
    {
        using var ws = new TempWorkspace("settings-backup-preserve");
        string path = PathOf(ws);
        string backup = SettingsStore.BackupPath(path);
        Assert.True(SettingsStore.Save(WithAccent("azure"), path));
        Assert.True(SettingsStore.Save(WithAccent("violet"), path));
        string goodBackup = File.ReadAllText(backup);
        File.WriteAllText(path, "{ corrupted primary");

        Assert.True(SettingsStore.Save(WithAccent("rose"), path));
        Assert.Equal(goodBackup, File.ReadAllText(backup));
        Assert.Equal("rose", SettingsStore.Load(path).Accent);

        File.WriteAllText(path, "{ corrupted again");
        Assert.Equal("azure", SettingsStore.Load(path).Accent);
    }

    [Fact]
    public void Save_BackupIoFailure_DoesNotPreventPrimarySave()
    {
        using var ws = new TempWorkspace("settings-backup-io");
        string path = PathOf(ws);
        string backup = SettingsStore.BackupPath(path);
        Assert.True(SettingsStore.Save(WithAccent("azure"), path));
        Directory.CreateDirectory(backup); // makes writing settings.json.bak fail

        Assert.True(SettingsStore.Save(WithAccent("violet"), path));
        Assert.Equal("violet", SettingsStore.Load(path).Accent);
        Assert.False(File.Exists(backup + ".tmp"));
    }

    [Fact]
    public void Save_PrimaryWriteFailure_CleansUpTempFile()
    {
        using var ws = new TempWorkspace("settings-write-io");
        string path = PathOf(ws);
        Directory.CreateDirectory(path); // primary path is a directory, so File.Move fails

        Assert.False(SettingsStore.Save(WithAccent("azure"), path));
        Assert.False(File.Exists(path + ".tmp"));
        Assert.False(File.Exists(SettingsStore.BackupPath(path) + ".tmp"));
    }

    [Fact]
    public void RestoreFromBackup_ExplicitRestore_WorksAndRejectsMissingOrInvalidBackup()
    {
        using var ws = new TempWorkspace("settings-restore-api");
        string path = PathOf(ws);
        string backup = SettingsStore.BackupPath(path);
        Assert.False(SettingsStore.RestoreFromBackup(path));

        Assert.True(SettingsStore.Save(WithAccent("azure"), path));
        Assert.True(SettingsStore.Save(WithAccent("violet"), path));
        File.WriteAllText(path, "{ broken");
        Assert.True(SettingsStore.RestoreFromBackup(path));
        Assert.Equal("azure", SettingsStore.Load(path).Accent);
        Assert.True(File.Exists(backup));

        File.WriteAllText(backup, "{ broken backup");
        Assert.False(SettingsStore.RestoreFromBackup(path));
        Assert.Equal("azure", SettingsStore.Load(path).Accent);
    }

    [Fact]
    public void Load_LegacyMinimalJson_UsesDefaultsAndNormalizesSchema()
    {
        using var ws = new TempWorkspace("settings-legacy");
        string path = ws.Write("profile/settings.json", "{\"IsLight\":true}");
        var loaded = SettingsStore.Load(path);
        Assert.True(loaded.IsLight);
        Assert.Equal("aurora", loaded.Accent);
        Assert.Equal("details", loaded.DefaultView);
        Assert.Equal(AwafSettings.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.NotNull(loaded.Tabs);
        Assert.NotNull(loaded.RecentLocations);
        Assert.NotNull(loaded.RecentFiles);
        Assert.NotNull(loaded.ShortcutOverrides);
    }

    [Fact]
    public void Load_UnsupportedFutureSchema_IsRejectedInFavorOfBackupOrDefaults()
    {
        using var ws = new TempWorkspace("settings-future-schema");
        string path = PathOf(ws);
        Assert.True(SettingsStore.Save(WithAccent("azure"), path));
        Assert.True(SettingsStore.Save(WithAccent("violet"), path));
        File.WriteAllText(path, "{\"SchemaVersion\":99,\"IsLight\":true,\"Accent\":\"rose\"}");

        var loaded = SettingsStore.Load(path);
        Assert.Equal("azure", loaded.Accent); // falls back to the valid backup

        File.Delete(SettingsStore.BackupPath(path));
        File.WriteAllText(path, "{\"SchemaVersion\":99,\"IsLight\":true,\"Accent\":\"rose\"}");
        var defaults = SettingsStore.Load(path);
        Assert.Equal("aurora", defaults.Accent);
        Assert.False(defaults.IsLight);
    }

    [Fact]
    public void Load_CorruptReadOnlyPrimary_StillReturnsBackupWithoutThrowing()
    {
        using var ws = new TempWorkspace("settings-readonly-primary");
        string path = PathOf(ws);
        Assert.True(SettingsStore.Save(WithAccent("azure"), path));
        Assert.True(SettingsStore.Save(WithAccent("violet"), path));
        File.WriteAllText(path, "{ corrupt");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var loaded = SettingsStore.Load(path);
            Assert.Equal("azure", loaded.Accent);
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    [Fact]
    public void Save_NormalizesSchemaAndInvalidValuesBeforeWriting()
    {
        using var ws = new TempWorkspace("settings-normalize-save");
        string path = PathOf(ws);
        var settings = new AwafSettings
        {
            SchemaVersion = 0,
            Accent = "",
            DefaultView = "bogus",
            RecentLocations = [.. Enumerable.Range(0, 30).Select(i => "loc" + i)],
            Tabs = [.. Enumerable.Range(0, 30).Select(i => new SavedTab("tab" + i))],
        };
        Assert.True(SettingsStore.Save(settings, path));
        var loaded = SettingsStore.Load(path);
        Assert.Equal(AwafSettings.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal("aurora", loaded.Accent);
        Assert.Equal("details", loaded.DefaultView);
        Assert.Equal(16, loaded.RecentLocations.Count);
        Assert.Equal(24, loaded.Tabs.Count);
        Assert.Equal(AwafSettings.CurrentSchemaVersion, settings.SchemaVersion);
    }
}
