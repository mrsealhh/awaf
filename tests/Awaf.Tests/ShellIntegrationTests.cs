using Awaf.App;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class ShellIntegrationTests
{
    const string ExePath = @"C:\Program Files\Awaf Test\Awaf.exe";

    static InMemoryRegistryStore NewRegistry() => new();

    static string Read(IRegistryStore registry, string key, string? value = null)
    {
        Assert.True(registry.TryGetValue(key, value ?? "", out string found), $"Missing registry value {key} [{value ?? "(default)"}]");
        return found;
    }

    static void AssertSnapshotEqual(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> expected,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        foreach (var (key, values) in expected)
        {
            Assert.True(actual.ContainsKey(key), "Missing key " + key);
            Assert.Equal(values.Count, actual[key].Count);
            foreach (var (name, value) in values)
                Assert.Equal(value, actual[key][name]);
        }
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Awaf.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found");
    }

    [Fact]
    public void RegisterContextMenu_WritesExpectedHkcuEntriesAndQuotedCommands()
    {
        var registry = NewRegistry();
        var service = new ShellIntegrationService(registry, ExePath);

        var status = service.RegisterContextMenu();

        Assert.True(status.Available);
        Assert.True(status.ContextMenuRegistered);
        Assert.True(status.ContextMenuEntryPresent);
        Assert.False(status.DefaultFileManagerEnabled);
        Assert.False(status.DefaultOverridePresent);
        Assert.False(status.BackupPresent);
        Assert.Equal(ExePath, status.ExecutablePath);

        string quotedExe = "\"C:\\Program Files\\Awaf Test\\Awaf.exe\"";
        string icon = quotedExe + ",0";

        Assert.Equal(ShellIntegrationService.FolderOpenTitle, Read(registry, ShellIntegrationService.DirectoryVerbKey));
        Assert.Equal(icon, Read(registry, ShellIntegrationService.DirectoryVerbKey, "Icon"));
        Assert.Equal(quotedExe + " \"%1\"", Read(registry, ShellIntegrationService.DirectoryVerbKey + @"\command"));

        Assert.Equal(ShellIntegrationService.FolderOpenTitle, Read(registry, ShellIntegrationService.DirectoryBackgroundVerbKey));
        Assert.Equal(icon, Read(registry, ShellIntegrationService.DirectoryBackgroundVerbKey, "Icon"));
        Assert.Equal(quotedExe + " \"%V\"", Read(registry, ShellIntegrationService.DirectoryBackgroundVerbKey + @"\command"));

        Assert.Equal(ShellIntegrationService.FileOpenTitle, Read(registry, ShellIntegrationService.FileVerbKey));
        Assert.Equal(icon, Read(registry, ShellIntegrationService.FileVerbKey, "Icon"));
        Assert.Equal(quotedExe + " \"%1\"", Read(registry, ShellIntegrationService.FileVerbKey + @"\command"));

        Assert.All(registry.Snapshot().Keys, key =>
        {
            Assert.True(key.Equals("Software", StringComparison.OrdinalIgnoreCase) ||
                        key.StartsWith(@"Software\", StringComparison.OrdinalIgnoreCase), "Unexpected key " + key);
            Assert.DoesNotContain("HKLM", key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("HKEY_", key, StringComparison.OrdinalIgnoreCase);
        });
        Assert.All(registry.Snapshot().Where(kv => kv.Value.Count > 0).Select(kv => kv.Key), key =>
            Assert.StartsWith(@"Software\Classes\", key, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RegisterContextMenu_IsIdempotent()
    {
        var registry = NewRegistry();
        var service = new ShellIntegrationService(registry, ExePath);

        service.RegisterContextMenu();
        var first = registry.Snapshot();
        var secondStatus = service.RegisterContextMenu();
        var second = registry.Snapshot();

        Assert.True(secondStatus.ContextMenuRegistered);
        AssertSnapshotEqual(first, second);
    }

    [Fact]
    public void UnregisterContextMenu_RemovesOnlyAwafEntries_AndIsIdempotent()
    {
        var registry = NewRegistry();
        registry.SetValue(@"Software\Classes\Directory\shell\open\command", "", "\"explorer.exe\" \"%1\"");
        registry.SetValue(@"Software\Classes\Directory\shell", "", "open");
        registry.SetValue(@"Software\Classes\*\shell\Other", "", "Other");
        registry.SetValue(@"Software\Classes\Directory\shell\AwafBackup", "", "keep");
        var service = new ShellIntegrationService(registry, ExePath);

        service.RegisterContextMenu();
        Assert.True(service.GetStatus().ContextMenuRegistered);
        var status = service.UnregisterContextMenu();

        Assert.False(status.ContextMenuRegistered);
        Assert.False(status.ContextMenuEntryPresent);
        Assert.False(registry.KeyExists(ShellIntegrationService.DirectoryVerbKey));
        Assert.False(registry.KeyExists(ShellIntegrationService.DirectoryBackgroundVerbKey));
        Assert.False(registry.KeyExists(ShellIntegrationService.FileVerbKey));
        Assert.False(registry.KeyExists(ShellIntegrationService.BackupKey));
        Assert.Equal("\"explorer.exe\" \"%1\"", Read(registry, @"Software\Classes\Directory\shell\open\command"));
        Assert.Equal("open", Read(registry, @"Software\Classes\Directory\shell"));
        Assert.Equal("Other", Read(registry, @"Software\Classes\*\shell\Other"));
        Assert.Equal("keep", Read(registry, @"Software\Classes\Directory\shell\AwafBackup"));

        var again = service.UnregisterContextMenu();
        Assert.False(again.ContextMenuRegistered);
        Assert.Equal("keep", Read(registry, @"Software\Classes\Directory\shell\AwafBackup"));
    }

    [Fact]
    public void EnableDefaultFileManager_BacksUpPreviousDefaults_AndRestoresThem()
    {
        var registry = NewRegistry();
        registry.SetValue(@"Software\Classes\Directory\shell", "", "open");
        registry.SetValue(@"Software\Classes\Directory\shell\open", "", "打开");
        registry.SetValue(@"Software\Classes\Drive\shell", "", "none");
        registry.SetValue(@"Software\Classes\Directory\shell", "SortOrder", "keep");
        var service = new ShellIntegrationService(registry, ExePath);
        service.RegisterContextMenu();

        var status = service.EnableDefaultFileManager();

        Assert.True(status.DefaultFileManagerEnabled);
        Assert.True(status.DefaultOverridePresent);
        Assert.True(status.BackupPresent);
        Assert.True(status.ContextMenuRegistered);
        Assert.Equal("Awaf", Read(registry, ShellIntegrationService.DirectoryDefaultKey));
        Assert.Equal("Awaf", Read(registry, ShellIntegrationService.DriveDefaultKey));
        Assert.Equal(ShellIntegrationService.FolderOpenTitle, Read(registry, ShellIntegrationService.DriveVerbKey));
        Assert.Equal("\"C:\\Program Files\\Awaf Test\\Awaf.exe\" \"%1\"", Read(registry, ShellIntegrationService.DriveVerbKey + @"\command"));
        Assert.Equal("1", Read(registry, ShellIntegrationService.BackupKey, "DefaultRegistered"));
        Assert.Equal("1", Read(registry, ShellIntegrationService.BackupKey, "DirectoryShellWasSet"));
        Assert.Equal("open", Read(registry, ShellIntegrationService.BackupKey, "DirectoryShellValue"));
        Assert.Equal("1", Read(registry, ShellIntegrationService.BackupKey, "DriveShellWasSet"));
        Assert.Equal("none", Read(registry, ShellIntegrationService.BackupKey, "DriveShellValue"));

        // Re-enabling must not overwrite the original backup with our own override.
        var snapshot = registry.Snapshot();
        var second = service.EnableDefaultFileManager();
        Assert.True(second.DefaultFileManagerEnabled);
        AssertSnapshotEqual(snapshot, registry.Snapshot());

        var restored = service.RestoreDefaultFileManager();

        Assert.False(restored.DefaultFileManagerEnabled);
        Assert.False(restored.DefaultOverridePresent);
        Assert.False(restored.BackupPresent);
        Assert.True(restored.ContextMenuRegistered);
        Assert.Equal("open", Read(registry, ShellIntegrationService.DirectoryDefaultKey));
        Assert.Equal("none", Read(registry, ShellIntegrationService.DriveDefaultKey));
        Assert.Equal("keep", Read(registry, ShellIntegrationService.DirectoryDefaultKey, "SortOrder"));
        Assert.Equal("打开", Read(registry, @"Software\Classes\Directory\shell\open"));
        Assert.False(registry.KeyExists(ShellIntegrationService.BackupKey));
        Assert.False(registry.KeyExists(ShellIntegrationService.DriveVerbKey));
        Assert.True(registry.KeyExists(ShellIntegrationService.DirectoryVerbKey));
    }

    [Fact]
    public void EnableDefaultFileManager_WithoutPreviousDefault_RestoresToUnsetAndCleansVerbs()
    {
        var registry = NewRegistry();
        registry.SetValue(@"Software\Classes\Directory\shell\open", "", "keep");
        var service = new ShellIntegrationService(registry, ExePath);

        var enabled = service.EnableDefaultFileManager();
        Assert.True(enabled.DefaultFileManagerEnabled);
        Assert.Equal("Awaf", Read(registry, ShellIntegrationService.DirectoryDefaultKey));
        Assert.Equal("Awaf", Read(registry, ShellIntegrationService.DriveDefaultKey));
        Assert.Equal("0", Read(registry, ShellIntegrationService.BackupKey, "DirectoryShellWasSet"));
        Assert.Equal("0", Read(registry, ShellIntegrationService.BackupKey, "DriveShellWasSet"));

        var restored = service.RestoreDefaultFileManager();
        Assert.False(restored.DefaultFileManagerEnabled);
        Assert.False(restored.DefaultOverridePresent);
        Assert.False(restored.BackupPresent);
        Assert.False(restored.ContextMenuRegistered);
        Assert.False(restored.ContextMenuEntryPresent);
        Assert.False(registry.TryGetValue(ShellIntegrationService.DirectoryDefaultKey, "", out _));
        Assert.False(registry.TryGetValue(ShellIntegrationService.DriveDefaultKey, "", out _));
        Assert.False(registry.KeyExists(ShellIntegrationService.DirectoryVerbKey));
        Assert.False(registry.KeyExists(ShellIntegrationService.DriveVerbKey));
        Assert.Equal("keep", Read(registry, @"Software\Classes\Directory\shell\open"));

        var again = service.RestoreDefaultFileManager();
        Assert.False(again.DefaultFileManagerEnabled);
        Assert.Equal("keep", Read(registry, @"Software\Classes\Directory\shell\open"));
    }

    [Fact]
    public void UnregisterContextMenu_WhenDefaultEnabled_RestoresFoldersAndRemovesEverything()
    {
        var registry = NewRegistry();
        registry.SetValue(@"Software\Classes\Directory\shell", "", "open");
        registry.SetValue(@"Software\Classes\Drive\shell", "", "open");
        var service = new ShellIntegrationService(registry, ExePath);

        service.RegisterContextMenu();
        Assert.True(service.EnableDefaultFileManager().DefaultFileManagerEnabled);
        var status = service.UnregisterContextMenu();

        Assert.False(status.ContextMenuRegistered);
        Assert.False(status.ContextMenuEntryPresent);
        Assert.False(status.DefaultFileManagerEnabled);
        Assert.False(status.DefaultOverridePresent);
        Assert.False(status.BackupPresent);
        Assert.Equal("open", Read(registry, ShellIntegrationService.DirectoryDefaultKey));
        Assert.Equal("open", Read(registry, ShellIntegrationService.DriveDefaultKey));
        Assert.False(registry.KeyExists(ShellIntegrationService.DirectoryVerbKey));
        Assert.False(registry.KeyExists(ShellIntegrationService.DirectoryBackgroundVerbKey));
        Assert.False(registry.KeyExists(ShellIntegrationService.FileVerbKey));
        Assert.False(registry.KeyExists(ShellIntegrationService.DriveVerbKey));
        Assert.False(registry.KeyExists(ShellIntegrationService.BackupKey));
    }

    [Fact]
    public void Status_DetectsStaleExecutableAndRefreshAfterReregister()
    {
        var registry = NewRegistry();
        string oldExe = @"C:\Old\Awaf.exe";
        string newExe = @"D:\New Folder\Awaf.exe";
        var oldService = new ShellIntegrationService(registry, oldExe);
        var newService = new ShellIntegrationService(registry, newExe);

        oldService.RegisterContextMenu();
        var stale = newService.GetStatus();
        Assert.True(stale.ContextMenuEntryPresent);
        Assert.False(stale.ContextMenuRegistered);

        var registered = newService.RegisterContextMenu();
        Assert.True(registered.ContextMenuRegistered);
        Assert.False(oldService.GetStatus().ContextMenuRegistered);
        Assert.Equal("\"D:\\New Folder\\Awaf.exe\" \"%1\"", Read(registry, ShellIntegrationService.DirectoryVerbKey + @"\command"));

        Assert.False(newService.UnregisterContextMenu().ContextMenuRegistered);
    }

    [Fact]
    public void Quoting_HandlesSpacesAndRejectsInvalidPathsOrPlaceholders()
    {
        const string exe = @"C:\Program Files (x86)\Awaf Tools\Awaf.exe";
        Assert.Equal("\"C:\\Program Files (x86)\\Awaf Tools\\Awaf.exe\" \"%1\"",
            ShellIntegrationService.BuildCommand(exe, "%1"));
        Assert.Equal("\"C:\\Program Files (x86)\\Awaf Tools\\Awaf.exe\" \"%V\"",
            ShellIntegrationService.BuildCommand(exe, "%V"));
        Assert.Equal("\"C:\\Program Files (x86)\\Awaf Tools\\Awaf.exe\",0",
            ShellIntegrationService.BuildIconValue(exe));
        Assert.Equal("\"a b\"", ShellIntegrationService.QuoteArgument("a b"));

        Assert.Throws<ArgumentException>(() => ShellIntegrationService.BuildCommand("", "%1"));
        Assert.Throws<ArgumentException>(() => ShellIntegrationService.BuildCommand("C:\\bad\"path\\Awaf.exe", "%1"));
        Assert.Throws<ArgumentException>(() => ShellIntegrationService.BuildCommand(exe, "%W"));
        Assert.Throws<ArgumentException>(() => ShellIntegrationService.QuoteArgument("bad\nvalue"));
    }

    [Fact]
    public void GuardKeyPath_RejectsMachineHiveAndUnrelatedKeys()
    {
        Assert.Equal(@"Software\Classes\Directory\shell\Awaf",
            ShellIntegrationService.GuardKeyPath(@"Software\Classes\Directory\shell\Awaf"));
        Assert.Equal(@"Software\Awaf\ShellIntegration\Backup",
            ShellIntegrationService.GuardKeyPath(@"Software\Awaf\ShellIntegration\Backup"));

        string[] rejected =
        [
            @"HKLM\Software\Classes\Directory\shell\Awaf",
            @"HKEY_LOCAL_MACHINE\Software\Classes\Directory\shell\Awaf",
            @"HKCU\Software\Classes\Directory\shell\Awaf",
            @"HKCR\Directory\shell\Awaf",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
            @"Software\Classes\Directory\shell\Awaf\..\..\..\Microsoft",
            "",
        ];
        foreach (string path in rejected)
            Assert.Throws<ArgumentException>(() => ShellIntegrationService.GuardKeyPath(path));
    }

    [Fact]
    public void ServiceSource_NeverAccessesMachineHiveOrClassesRoot()
    {
        string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Awaf.Core", "ShellIntegration.cs"));
        Assert.DoesNotContain("Registry.LocalMachine", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Registry.ClassesRoot", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Registry.Users", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Registry.CurrentConfig", source, StringComparison.Ordinal);
        Assert.Contains("Registry.CurrentUser", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Store_ShellIntegrationCommands_UpdateStatusAndNotices_WithInjectedRegistry()
    {
        var registry = NewRegistry();
        var service = new ShellIntegrationService(registry, ExePath);
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false, shellIntegration: service);

        Assert.Equal(ExePath, store.ShellIntegration.ExecutablePath);
        Assert.False(store.ShellIntegrationStatus.Peek().ContextMenuRegistered);
        int version = store.ShellIntegrationVersion.Peek();

        Assert.True(store.RegisterShellContextMenu());
        Assert.True(store.ShellIntegrationStatus.Peek().ContextMenuRegistered);
        Assert.True(store.ShellIntegrationVersion.Peek() > version);
        Assert.Contains("右键菜单", store.Notice.Peek()!.Text);

        Assert.True(store.EnableShellDefaultFileManager());
        Assert.True(store.ShellIntegrationStatus.Peek().DefaultFileManagerEnabled);

        Assert.True(store.RestoreShellDefaultFileManager());
        Assert.False(store.ShellIntegrationStatus.Peek().DefaultFileManagerEnabled);
        Assert.True(store.ShellIntegrationStatus.Peek().ContextMenuRegistered);

        Assert.True(store.UnregisterShellContextMenu());
        Assert.False(store.ShellIntegrationStatus.Peek().ContextMenuRegistered);
        Assert.False(store.ShellIntegrationStatus.Peek().ContextMenuEntryPresent);

        version = store.ShellIntegrationVersion.Peek();
        var refreshed = store.RefreshShellIntegrationStatus();
        Assert.False(refreshed.ContextMenuRegistered);
        Assert.True(store.ShellIntegrationVersion.Peek() > version);
    }

    static void ScrollTo(HeadlessApp app, string id)
    {
        var target = app.RequireById(id);
        var scroll = app.Descendants().FirstOrDefault(e => e.Classes.Contains("settings-scroll"));
        var controller = scroll?.ScrollController ?? scroll?.GetScrollContainer();
        if (scroll is null || controller is null) return;
        double desired = target.BoundingRect.Y + controller.OffsetY - scroll.BoundingRect.Y - 180;
        desired = Math.Clamp(desired, 0, Math.Max(0, controller.MaxOffset.Y));
        _ = controller.ScrollTo(controller.OffsetX, desired, AwAUI.UI.ScrollAnimation.Instant);
        app.Pump(3);
    }

    static void ClickSetting(HeadlessApp app, string id)
    {
        ScrollTo(app, id);
        app.Click(app.RequireById(id));
        app.Pump(3);
    }

    [Fact]
    public void Headless_SettingsShellIntegration_ButtonsDriveInjectedRegistryWithoutDiagnostics()
    {
        var registry = NewRegistry();
        var service = new ShellIntegrationService(registry, ExePath);
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false, shellIntegration: service);
        using var app = HeadlessApp.Start(store);
        store.OpenSettings("window");
        app.Pump(3);

        Assert.NotNull(app.FindById("settings-shell-register-menu"));
        Assert.NotNull(app.FindById("settings-shell-unregister-menu"));
        Assert.NotNull(app.FindById("settings-shell-refresh"));
        Assert.NotNull(app.FindById("settings-shell-enable-default"));
        Assert.NotNull(app.FindById("settings-shell-restore-default"));
        Assert.NotNull(app.FindById("settings-shell-menu-status"));
        Assert.NotNull(app.FindById("settings-shell-default-status"));

        ClickSetting(app, "settings-shell-register-menu");
        Assert.True(store.ShellIntegrationStatus.Peek().ContextMenuRegistered);
        Assert.Equal("\"C:\\Program Files\\Awaf Test\\Awaf.exe\" \"%1\"", Read(registry, ShellIntegrationService.DirectoryVerbKey + @"\command"));

        ClickSetting(app, "settings-shell-enable-default");
        Assert.True(store.ShellIntegrationStatus.Peek().DefaultFileManagerEnabled);
        Assert.Equal("Awaf", Read(registry, ShellIntegrationService.DirectoryDefaultKey));

        ClickSetting(app, "settings-shell-restore-default");
        Assert.False(store.ShellIntegrationStatus.Peek().DefaultFileManagerEnabled);
        Assert.True(store.ShellIntegrationStatus.Peek().ContextMenuRegistered);

        ClickSetting(app, "settings-shell-unregister-menu");
        Assert.False(store.ShellIntegrationStatus.Peek().ContextMenuRegistered);
        Assert.False(store.ShellIntegrationStatus.Peek().ContextMenuEntryPresent);

        ClickSetting(app, "settings-shell-refresh");
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
