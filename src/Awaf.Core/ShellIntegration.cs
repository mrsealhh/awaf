using Microsoft.Win32;

namespace Awaf.Core;

/// <summary>
/// Minimal per-user registry abstraction used by shell integration. Implementations represent
/// paths relative to <c>HKEY_CURRENT_USER</c>; no API in this file ever opens HKLM or HKCR.
/// </summary>
public interface IRegistryStore
{
    /// <summary>Whether registry access is available on the current platform.</summary>
    bool IsAvailable { get; }

    bool KeyExists(string keyPath);

    bool TryGetValue(string keyPath, string? valueName, out string value);

    IReadOnlyList<string> GetValueNames(string keyPath);

    IReadOnlyList<string> GetSubKeyNames(string keyPath);

    void SetValue(string keyPath, string? valueName, string value);

    bool DeleteValue(string keyPath, string? valueName);

    bool DeleteTree(string keyPath);
}

/// <summary>In-memory registry fake for tests, headless UI and preview. Never touches the real registry.</summary>
public sealed class InMemoryRegistryStore : IRegistryStore
{
    readonly object _gate = new();
    readonly Dictionary<string, Dictionary<string, string>> _keys = new(StringComparer.OrdinalIgnoreCase);

    public bool IsAvailable => true;

    static string NormalizeKey(string keyPath)
    {
        if (string.IsNullOrWhiteSpace(keyPath)) throw new ArgumentException("Registry key path is required.", nameof(keyPath));
        return keyPath.Replace('/', '\\').Trim('\\');
    }

    static string NormalizeValueName(string? valueName) => valueName ?? "";

    bool TryGetKey(string keyPath, out Dictionary<string, string> values)
    {
        lock (_gate) return _keys.TryGetValue(NormalizeKey(keyPath), out values!);
    }

    bool TryGetKeyLocked(string keyPath, out Dictionary<string, string> values)
    {
        return _keys.TryGetValue(NormalizeKey(keyPath), out values!);
    }

    static void EnsureKeyAndAncestors(Dictionary<string, Dictionary<string, string>> keys, string keyPath)
    {
        string current = "";
        foreach (string part in keyPath.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = current.Length == 0 ? part : current + "\\" + part;
            if (!keys.ContainsKey(current)) keys[current] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public bool KeyExists(string keyPath)
    {
        lock (_gate) return TryGetKeyLocked(keyPath, out _);
    }

    public bool TryGetValue(string keyPath, string? valueName, out string value)
    {
        lock (_gate)
        {
            if (TryGetKeyLocked(keyPath, out var values) &&
                values.TryGetValue(NormalizeValueName(valueName), out string? found))
            {
                value = found;
                return true;
            }
        }
        value = "";
        return false;
    }

    public IReadOnlyList<string> GetValueNames(string keyPath)
    {
        lock (_gate)
        {
            if (!TryGetKeyLocked(keyPath, out var values)) return [];
            return values.Keys.ToArray();
        }
    }

    public IReadOnlyList<string> GetSubKeyNames(string keyPath)
    {
        lock (_gate)
        {
            string normalized = NormalizeKey(keyPath);
            string prefix = normalized + "\\";
            var names = new List<string>();
            foreach (string key in _keys.Keys)
            {
                if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string remainder = key[prefix.Length..];
                if (remainder.Length == 0 || remainder.Contains('\\')) continue;
                names.Add(remainder);
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }
    }

    public void SetValue(string keyPath, string? valueName, string value)
    {
        string normalized = NormalizeKey(keyPath);
        lock (_gate)
        {
            EnsureKeyAndAncestors(_keys, normalized);
            _keys[normalized][NormalizeValueName(valueName)] = value;
        }
    }

    public bool DeleteValue(string keyPath, string? valueName)
    {
        lock (_gate)
        {
            if (!TryGetKeyLocked(keyPath, out var values)) return false;
            return values.Remove(NormalizeValueName(valueName));
        }
    }

    public bool DeleteTree(string keyPath)
    {
        string normalized = NormalizeKey(keyPath);
        lock (_gate)
        {
            string prefix = normalized + "\\";
            var doomed = _keys.Keys
                .Where(key => key.Equals(normalized, StringComparison.OrdinalIgnoreCase) ||
                              key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (string key in doomed) _keys.Remove(key);
            return doomed.Count > 0;
        }
    }

    /// <summary>Returns a detached copy of all keys and values (useful for assertions/debugging).</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Snapshot()
    {
        lock (_gate)
        {
            var copy = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in _keys)
                copy[pair.Key] = new Dictionary<string, string>(pair.Value, StringComparer.OrdinalIgnoreCase);
            return copy;
        }
    }
}

/// <summary>Real registry store scoped strictly to HKEY_CURRENT_USER.</summary>
public sealed class Win32RegistryStore : IRegistryStore
{
    public bool IsAvailable => OperatingSystem.IsWindows();

    static void EnsureAvailable()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Windows per-user shell integration is only available on Windows.");
    }

    public bool KeyExists(string keyPath)
    {
        EnsureAvailable();
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    public bool TryGetValue(string keyPath, string? valueName, out string value)
    {
        value = "";
        EnsureAvailable();
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
            if (key is null) return false;
            object? raw = key.GetValue(valueName ?? "", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (raw is null) return false;
            value = raw as string ?? raw.ToString() ?? "";
            return true;
        }
        catch
        {
            return false;
        }
    }

    public IReadOnlyList<string> GetValueNames(string keyPath)
    {
        EnsureAvailable();
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
            return key?.GetValueNames() ?? [];
        }
        catch
        {
            return [];
        }
    }

    public IReadOnlyList<string> GetSubKeyNames(string keyPath)
    {
        EnsureAvailable();
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
            return key?.GetSubKeyNames() ?? [];
        }
        catch
        {
            return [];
        }
    }

    public void SetValue(string keyPath, string? valueName, string value)
    {
        EnsureAvailable();
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true)
            ?? throw new InvalidOperationException("Unable to create HKCU registry key: " + keyPath);
        key.SetValue(valueName ?? "", value, RegistryValueKind.String);
    }

    public bool DeleteValue(string keyPath, string? valueName)
    {
        EnsureAvailable();
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
            if (key is null) return false;
            key.DeleteValue(valueName ?? "", throwOnMissingValue: false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool DeleteTree(string keyPath)
    {
        EnsureAvailable();
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
            if (key is null) return false;
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>Snapshot of the current per-user shell integration registration.</summary>
public sealed record ShellIntegrationStatus(
    bool Available,
    bool ContextMenuRegistered,
    bool ContextMenuEntryPresent,
    bool DefaultFileManagerEnabled,
    bool DefaultOverridePresent,
    bool BackupPresent,
    string ExecutablePath);

/// <summary>
/// Opt-in, per-user Windows Explorer / Shell integration. Every registry operation is guarded and limited
/// to <c>HKCU\Software\Classes\...</c> and <c>HKCU\Software\Awaf\ShellIntegration</c>. It never touches HKLM,
/// HKCR, Explorer policies, file associations or running Explorer processes.
/// </summary>
public sealed class ShellIntegrationService
{
    public static string FolderOpenTitle => Awaf.Core.Loc.T("在 Awaf 中打开");
    public static string FileOpenTitle => Awaf.Core.Loc.T("用 Awaf 打开");
    public const string FolderPlaceholder = "%1";
    public const string BackgroundPlaceholder = "%V";

    public const string DirectoryVerbKey = @"Software\Classes\Directory\shell\Awaf";
    public const string DirectoryBackgroundVerbKey = @"Software\Classes\Directory\Background\shell\Awaf";
    public const string FileVerbKey = @"Software\Classes\*\shell\Awaf";
    public const string DirectoryDefaultKey = @"Software\Classes\Directory\shell";
    public const string DriveVerbKey = @"Software\Classes\Drive\shell\Awaf";
    public const string DriveDefaultKey = @"Software\Classes\Drive\shell";
    public const string BackupKey = @"Software\Awaf\ShellIntegration\Backup";

    const string DirectoryShellWasSetValue = "DirectoryShellWasSet";
    const string DirectoryShellValue = "DirectoryShellValue";
    const string DriveShellWasSetValue = "DriveShellWasSet";
    const string DriveShellValue = "DriveShellValue";
    const string DefaultRegisteredValue = "DefaultRegistered";

    readonly IRegistryStore _registry;
    readonly string _executablePath;

    public ShellIntegrationService(IRegistryStore registry, string executablePath)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        _executablePath = ValidateExecutablePath(executablePath);
    }

    /// <summary>Production factory: real HKCU registry + the current Awaf executable.</summary>
    public static ShellIntegrationService CreateForCurrentProcess() =>
        new(new Win32RegistryStore(), ResolveCurrentExecutable());

    /// <summary>Safe in-memory factory for tests, headless UI and preview.</summary>
    public static ShellIntegrationService CreateInMemory(string? executablePath = null) =>
        new(new InMemoryRegistryStore(), executablePath ?? ResolveCurrentExecutable());

    public IRegistryStore Registry => _registry;
    public string ExecutablePath => _executablePath;

    static string ResolveCurrentExecutable()
    {
        string? processPath = null;
        try { processPath = Environment.ProcessPath; } catch { }
        if (!string.IsNullOrWhiteSpace(processPath)) return processPath!;
        return Path.Combine(AppContext.BaseDirectory, "Awaf.exe");
    }

    static string ValidateExecutablePath(string executablePath)
    {
        string path = (executablePath ?? "").Trim();
        if (path.Length == 0) throw new ArgumentException("Awaf executable path is required.", nameof(executablePath));
        if (path.IndexOf('"') >= 0 || path.Any(char.IsControl))
            throw new ArgumentException("Awaf executable path contains invalid characters.", nameof(executablePath));
        return path;
    }

    /// <summary>Quotes a path/argument for a Windows registry shell command.</summary>
    public static string QuoteArgument(string value)
    {
        string text = value ?? "";
        if (text.Any(char.IsControl)) throw new ArgumentException("Command value contains control characters.", nameof(value));
        return "\"" + text.Replace("\"", "\\\"") + "\"";
    }

    /// <summary>Builds <c>"C:\path\Awaf.exe" "%1"</c> (or <c>%V</c>) with correct quoting.</summary>
    public static string BuildCommand(string executablePath, string placeholder)
    {
        string path = ValidateExecutablePath(executablePath);
        if (placeholder is not (FolderPlaceholder or BackgroundPlaceholder))
            throw new ArgumentException("Unsupported shell placeholder.", nameof(placeholder));
        return QuoteArgument(path) + " " + QuoteArgument(placeholder);
    }

    /// <summary>Builds <c>"C:\path\Awaf.exe",0</c> for a verb's Icon value.</summary>
    public static string BuildIconValue(string executablePath)
    {
        string path = ValidateExecutablePath(executablePath);
        return QuoteArgument(path) + ",0";
    }

    /// <summary>Rejects any path that is not a relative HKCU Software\Classes or Awaf backup path.</summary>
    internal static string GuardKeyPath(string keyPath)
    {
        if (string.IsNullOrWhiteSpace(keyPath)) throw new ArgumentException("Registry key path is required.", nameof(keyPath));
        string trimmed = keyPath.Replace('/', '\\').Trim('\\');
        bool absoluteHive =
            trimmed.StartsWith("HKLM", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("HKCU", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("HKCR", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("HKU", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("HKEY_CLASSES_ROOT", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("HKEY_USERS", StringComparison.OrdinalIgnoreCase);
        if (absoluteHive)
            throw new ArgumentException("Shell integration only accepts HKCU-relative key paths.", nameof(keyPath));
        if (trimmed.Split('\\').Any(part => part is "." or ".."))
            throw new ArgumentException("Registry key path must not contain relative segments.", nameof(keyPath));
        bool allowed =
            trimmed.StartsWith(@"Software\Classes\", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(@"Software\Classes", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith(@"Software\Awaf\ShellIntegration", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(@"Software\Awaf\ShellIntegration", StringComparison.OrdinalIgnoreCase);
        if (!allowed)
            throw new ArgumentException("Shell integration is limited to HKCU Software\\Classes and Software\\Awaf\\ShellIntegration.", nameof(keyPath));
        return trimmed;
    }

    bool KeyExists(string keyPath) => _registry.KeyExists(GuardKeyPath(keyPath));

    bool TryGetValue(string keyPath, string? valueName, out string value)
    {
        string safeKey = GuardKeyPath(keyPath);
        if (valueName is not null && valueName.Any(char.IsControl))
            throw new ArgumentException("Registry value name contains control characters.", nameof(valueName));
        return _registry.TryGetValue(safeKey, valueName ?? "", out value);
    }

    void SetValue(string keyPath, string? valueName, string value)
    {
        string safeKey = GuardKeyPath(keyPath);
        if (valueName is not null && valueName.Any(char.IsControl))
            throw new ArgumentException("Registry value name contains control characters.", nameof(valueName));
        ArgumentNullException.ThrowIfNull(value);
        _registry.SetValue(safeKey, valueName ?? "", value);
    }

    bool DeleteValue(string keyPath, string? valueName) => _registry.DeleteValue(GuardKeyPath(keyPath), valueName ?? "");

    bool DeleteTree(string keyPath) => _registry.DeleteTree(GuardKeyPath(keyPath));

    void WriteVerb(string verbKey, string title, string command)
    {
        SetValue(verbKey, "", title);
        SetValue(verbKey, "Icon", BuildIconValue(_executablePath));
        SetValue(verbKey + @"\command", "", command);
    }

    bool VerbMatches(string verbKey, string expectedCommand)
    {
        string commandKey = verbKey + @"\command";
        return TryGetValue(verbKey, "", out string title) && title.Length > 0 &&
               TryGetValue(verbKey, "Icon", out string icon) && icon.Length > 0 &&
               TryGetValue(commandKey, "", out string command) &&
               string.Equals(command, expectedCommand, StringComparison.Ordinal);
    }

    bool AnyVerbEntryPresent() =>
        KeyExists(DirectoryVerbKey) || KeyExists(DirectoryBackgroundVerbKey) ||
        KeyExists(FileVerbKey) || KeyExists(DriveVerbKey);

    bool AllContextMenuVerbsPresent() =>
        KeyExists(DirectoryVerbKey) && KeyExists(DirectoryBackgroundVerbKey) && KeyExists(FileVerbKey);

    string DirectoryCommand => BuildCommand(_executablePath, FolderPlaceholder);
    string BackgroundCommand => BuildCommand(_executablePath, BackgroundPlaceholder);

    /// <summary>Registers "在 Awaf 中打开" for folders/background and "用 Awaf 打开" for files under HKCU.</summary>
    public ShellIntegrationStatus RegisterContextMenu()
    {
        if (!_registry.IsAvailable) return GetStatus();
        WriteVerb(DirectoryVerbKey, FolderOpenTitle, DirectoryCommand);
        WriteVerb(DirectoryBackgroundVerbKey, FolderOpenTitle, BackgroundCommand);
        WriteVerb(FileVerbKey, FileOpenTitle, DirectoryCommand);
        return GetStatus();
    }

    /// <summary>
    /// Removes all Awaf context-menu entries (and any default-file-manager override if it depends on them).
    /// Never deletes keys that do not belong to Awaf.
    /// </summary>
    public ShellIntegrationStatus UnregisterContextMenu()
    {
        if (!_registry.IsAvailable) return GetStatus();
        if (KeyExists(BackupKey) || IsDefaultOverrideActive())
            RestoreDefaultCore(removeDriveVerb: true);
        DeleteTree(DirectoryVerbKey);
        DeleteTree(DirectoryBackgroundVerbKey);
        DeleteTree(FileVerbKey);
        DeleteTree(DriveVerbKey);
        return GetStatus();
    }

    /// <summary>
    /// Experimental per-user default folder handler. Saves the previous <c>Directory\shell</c> and
    /// <c>Drive\shell</c> default values in Awaf's own backup key, then selects Awaf's verb. This only
    /// changes double-click/Enter folder and drive opening for the current user; Explorer itself, file-type
    /// associations and system-wide keys are untouched.
    /// </summary>
    public ShellIntegrationStatus EnableDefaultFileManager()
    {
        if (!_registry.IsAvailable) return GetStatus();
        WriteVerb(DirectoryVerbKey, FolderOpenTitle, DirectoryCommand);
        WriteVerb(DriveVerbKey, FolderOpenTitle, DirectoryCommand);

        bool backupExists = KeyExists(BackupKey) && TryGetValue(BackupKey, DefaultRegisteredValue, out _);
        if (!backupExists)
        {
            BackupDefault(DirectoryDefaultKey, DirectoryShellWasSetValue, DirectoryShellValue);
            BackupDefault(DriveDefaultKey, DriveShellWasSetValue, DriveShellValue);
            SetValue(BackupKey, DefaultRegisteredValue, "1");
        }
        SetValue(DirectoryDefaultKey, "", "Awaf");
        SetValue(DriveDefaultKey, "", "Awaf");
        return GetStatus();
    }

    void BackupDefault(string keyPath, string wasSetValueName, string valueName)
    {
        bool wasSet = TryGetValue(keyPath, "", out string oldValue) &&
            !string.Equals(oldValue, "Awaf", StringComparison.Ordinal);
        SetValue(BackupKey, wasSetValueName, wasSet ? "1" : "0");
        if (wasSet) SetValue(BackupKey, valueName, oldValue);
        else DeleteValue(BackupKey, valueName);
    }

    /// <summary>Restores the previous per-user folder/drive defaults and removes Awaf's backup key.</summary>
    public ShellIntegrationStatus RestoreDefaultFileManager()
    {
        if (!_registry.IsAvailable) return GetStatus();
        RestoreDefaultCore(removeDriveVerb: true);
        if (!AreContextMenuEntriesComplete()) DeleteTree(DirectoryVerbKey);
        return GetStatus();
    }

    bool AreContextMenuEntriesComplete() =>
        KeyExists(DirectoryVerbKey) && KeyExists(DirectoryBackgroundVerbKey) && KeyExists(FileVerbKey);

    void RestoreDefaultCore(bool removeDriveVerb)
    {
        bool hadBackup = KeyExists(BackupKey);
        RestoreDefaultKey(DirectoryDefaultKey, hadBackup, DirectoryShellWasSetValue, DirectoryShellValue);
        RestoreDefaultKey(DriveDefaultKey, hadBackup, DriveShellWasSetValue, DriveShellValue);
        DeleteTree(BackupKey);
        if (removeDriveVerb) DeleteTree(DriveVerbKey);
    }

    void RestoreDefaultKey(string keyPath, bool hadBackup, string wasSetValueName, string valueName)
    {
        if (hadBackup && TryGetValue(BackupKey, wasSetValueName, out string wasSet))
        {
            if (wasSet == "1" && TryGetValue(BackupKey, valueName, out string oldValue))
                SetValue(keyPath, "", oldValue);
            else
                DeleteValue(keyPath, "");
            return;
        }
        // No backup (for example the backup key was deleted manually): only clear our own override.
        if (TryGetValue(keyPath, "", out string current) && string.Equals(current, "Awaf", StringComparison.Ordinal))
            DeleteValue(keyPath, "");
    }

    bool IsDefaultOverrideActive()
    {
        if (TryGetValue(DirectoryDefaultKey, "", out string dir) && string.Equals(dir, "Awaf", StringComparison.Ordinal)) return true;
        if (TryGetValue(DriveDefaultKey, "", out string drive) && string.Equals(drive, "Awaf", StringComparison.Ordinal)) return true;
        return false;
    }

    public ShellIntegrationStatus GetStatus()
    {
        bool available = _registry.IsAvailable;
        bool contextRegistered = available &&
            VerbMatches(DirectoryVerbKey, DirectoryCommand) &&
            VerbMatches(DirectoryBackgroundVerbKey, BackgroundCommand) &&
            VerbMatches(FileVerbKey, DirectoryCommand);
        bool entryPresent = available && AnyVerbEntryPresent();

        bool directoryDefault = available && TryGetValue(DirectoryDefaultKey, "", out string dir) &&
            string.Equals(dir, "Awaf", StringComparison.Ordinal);
        bool driveDefault = available && TryGetValue(DriveDefaultKey, "", out string drive) &&
            string.Equals(drive, "Awaf", StringComparison.Ordinal);
        bool backupPresent = available && KeyExists(BackupKey);
        bool defaultEnabled = available && directoryDefault && driveDefault && backupPresent;
        bool defaultOverridePresent = available && (directoryDefault || driveDefault || backupPresent);

        return new ShellIntegrationStatus(
            available,
            contextRegistered,
            entryPresent,
            defaultEnabled,
            defaultOverridePresent,
            backupPresent,
            _executablePath);
    }
}
