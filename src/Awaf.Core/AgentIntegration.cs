using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Awaf.Core;

public enum AgentIntegrationStatus
{
    NotInstalled,
    NotConfigured,
    Configured,
    NeedsUpdate,
    Error,
}

public enum AgentIntegrationChangeKind
{
    Create,
    Update,
    Remove,
    Keep,
    Skip,
}

public sealed record AgentIntegrationFileChange(string Role, string Path, AgentIntegrationChangeKind Action);

public sealed record AgentIntegrationPlannedFile(string Role, string Path, bool Exists, AgentIntegrationChangeKind Action);

public sealed record AgentIntegrationTarget(
    string Id,
    string DisplayName,
    string Description,
    bool Detected,
    string ConfigPath,
    string InstructionPath,
    AgentIntegrationStatus Status,
    string StatusText,
    string ManualSnippet,
    bool HasManagedContent);

public sealed record AgentIntegrationPreview(
    string TargetId,
    string DisplayName,
    bool Detected,
    string Summary,
    IReadOnlyList<AgentIntegrationPlannedFile> Files,
    string ManualSnippet);

public sealed record AgentIntegrationResult(
    bool Success,
    string Message,
    string TargetId,
    IReadOnlyList<AgentIntegrationFileChange> Changes,
    string? BackupDirectory,
    IReadOnlyList<AgentIntegrationTarget> Targets);

public enum AgentIntegrationDiagnosisStatus
{
    Healthy,
    NotInstalled,
    NotConfigured,
    NeedsRepair,
    StaleExecutable,
    InvalidConfig,
    InvalidInstruction,
    UnmanagedConflict,
}

public sealed record AgentIntegrationDiagnosis(
    string TargetId,
    string DisplayName,
    AgentIntegrationDiagnosisStatus Status,
    bool IsHealthy,
    bool Detected,
    bool ConfigExists,
    bool ConfigParseable,
    bool ConfigEntryPresent,
    bool ConfigMatchesExecutable,
    bool ConfigMatchesArgs,
    bool InstructionExists,
    bool InstructionBlockPresent,
    bool InstructionBlockIntact,
    string? StaleExecutablePath,
    int BackupCount,
    DateTimeOffset? LatestBackupTime,
    string Summary,
    string ActionMessage,
    string ConfigPath,
    string InstructionPath,
    string ConfigDetail,
    string InstructionDetail);

public sealed record AgentIntegrationBackup(
    string TargetId,
    string Role,
    string OriginalPath,
    string BackupPath,
    string BackupDirectory,
    DateTimeOffset CreatedAt,
    long SizeBytes);

public sealed record AgentIntegrationRepairResult(
    bool Success,
    string Message,
    string TargetId,
    IReadOnlyList<AgentIntegrationFileChange> Changes,
    string? BackupDirectory,
    bool Verified,
    string VerificationMessage,
    AgentIntegrationDiagnosis? Diagnosis,
    IReadOnlyList<AgentIntegrationTarget> Targets);

public sealed record AgentIntegrationRestoreResult(
    bool Success,
    string Message,
    string? TargetId,
    IReadOnlyList<string> RestoredPaths,
    string? SafetyBackupDirectory,
    AgentIntegrationDiagnosis? Diagnosis,
    IReadOnlyList<AgentIntegrationTarget> Targets);

/// <summary>
/// Backup-first one-click integration of Awaf's local MCP server and Awaf Skill/instructions into
/// locally installed AI coding tools. All writes are scoped to the injected home directory and backup root.
/// </summary>
public sealed class AgentIntegrationService
{
    public const string McpServerName = "awaf";
    public const string McpArgument = "--mcp";

    const string MarkdownBegin = "<!-- awaf managed begin -->";
    const string MarkdownEnd = "<!-- awaf managed end -->";
    const string TomlBegin = "# >>> awaf managed begin";
    const string TomlEnd = "# <<< awaf managed end";

    static readonly JsonSerializerOptions s_jsonSaveOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    static readonly JsonSerializerOptions s_jsonSnippetOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    readonly AgentAdapter[] _adapters =
    [
        new ClaudeCodeAdapter(),
        new CodexAdapter(),
        new CursorAdapter(),
        new GeminiAdapter(),
    ];

    public string HomeDirectory { get; }
    public string ExecutablePath { get; }
    public string BackupRoot { get; }

    public AgentIntegrationService(string homeDirectory, string executablePath, string? backupRoot = null)
    {
        if (string.IsNullOrWhiteSpace(homeDirectory)) throw new ArgumentException("Home directory is required.", nameof(homeDirectory));
        if (string.IsNullOrWhiteSpace(executablePath)) throw new ArgumentException("Executable path is required.", nameof(executablePath));
        HomeDirectory = Path.GetFullPath(homeDirectory);
        ExecutablePath = executablePath.Trim().Trim('"');
        BackupRoot = string.IsNullOrWhiteSpace(backupRoot)
            ? Path.Combine(AppPaths.DataDirectory, "agent-backups")
            : Path.GetFullPath(backupRoot);
    }

    public static AgentIntegrationService CreateDefault() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Awaf.exe"),
        Path.Combine(AppPaths.DataDirectory, "agent-backups"));

    // ---- Public operations ----------------------------------------------------------------------------

    public IReadOnlyList<AgentIntegrationTarget> GetTargets()
    {
        var targets = new List<AgentIntegrationTarget>(_adapters.Length);
        foreach (var adapter in _adapters)
            targets.Add(BuildTarget(adapter));
        return targets;
    }

    public AgentIntegrationPreview Preview(string targetId)
    {
        var adapter = RequireAdapter(targetId);
        var target = BuildTarget(adapter);
        var configState = adapter.InspectConfig(this);
        var instructionState = adapter.InspectInstruction(this);
        string configPath = adapter.ConfigPath(HomeDirectory);
        string instructionPath = adapter.InstructionPath(HomeDirectory);
        bool configExists = File.Exists(configPath);
        bool instructionExists = File.Exists(instructionPath);

        var files = new List<AgentIntegrationPlannedFile>(2)
        {
            new("config", configPath, configExists, ConfigPreviewAction(configState.State)),
        };
        if (!target.Detected)
        {
            // Explicit per-target apply is still possible, so keep the planned instruction action visible.
        }
        files.Add(new("instruction", instructionPath, instructionExists, InstructionPreviewAction(instructionState.State, instructionExists)));

        var changedParts = new List<string>();
        foreach (var file in files)
        {
            if (file.Action is AgentIntegrationChangeKind.Keep or AgentIntegrationChangeKind.Skip) continue;
            string role = file.Role == "config" ? Awaf.Core.Loc.T("MCP 配置") : adapter.InstructionRoleLabel;
            string action = file.Action switch
            {
                AgentIntegrationChangeKind.Create => Awaf.Core.Loc.T("创建"),
                AgentIntegrationChangeKind.Update => Awaf.Core.Loc.T("更新"),
                AgentIntegrationChangeKind.Remove => Awaf.Core.Loc.T("移除"),
                _ => "",
            };
            changedParts.Add($"{role}（{action}）：{file.Path}");
        }

        string summary;
        if (changedParts.Count == 0)
        {
            summary = target.Status == AgentIntegrationStatus.Configured
                ? Awaf.Core.Loc.T("所有配置均为最新，无需修改。")
                : target.Status == AgentIntegrationStatus.NotInstalled
                    ? Awaf.Core.Loc.T("尚未检测到该工具。")
                    : Awaf.Core.Loc.T("没有需要修改的文件：") + target.StatusText;
        }
        else
        {
            summary = Awaf.Core.Loc.T($"将修改 {changedParts.Count} 个文件：") + string.Join("；", changedParts);
        }

        return new AgentIntegrationPreview(target.Id, target.DisplayName, target.Detected, summary, files, target.ManualSnippet);
    }

    public AgentIntegrationResult Apply(string targetId, bool applySkill = true)
    {
        var adapter = RequireAdapterOrNull(targetId);
        if (adapter is null)
            return Failure(Awaf.Core.Loc.T($"未知的 AI 工具：{targetId}。"), targetId);
        var operation = new AgentIntegrationOperation(BackupRoot);
        var (success, message, changes) = ApplyAdapterCore(adapter, applySkill, operation);
        operation.WriteManifest();
        return new AgentIntegrationResult(success, message, adapter.Id, changes, operation.BackupDirectory, GetTargets());
    }

    public AgentIntegrationResult ApplyAllDetected(bool applySkill = true)
    {
        var detected = new List<AgentAdapter>();
        foreach (var adapter in _adapters)
            if (adapter.IsDetected(HomeDirectory)) detected.Add(adapter);

        if (detected.Count == 0)
        {
            return new AgentIntegrationResult(
                true,
                Awaf.Core.Loc.T("未检测到已安装的 AI 工具，未做任何修改。可在各工具行复制手动配置片段。"),
                "all",
                [],
                null,
                GetTargets());
        }

        var operation = new AgentIntegrationOperation(BackupRoot);
        var allChanges = new List<AgentIntegrationFileChange>();
        var succeeded = new List<string>();
        var failures = new List<string>();
        foreach (var adapter in detected)
        {
            var (success, message, changes) = ApplyAdapterCore(adapter, applySkill, operation);
            allChanges.AddRange(changes);
            if (success) succeeded.Add($"{adapter.DisplayName}{(changes.Count == 0 ? Awaf.Core.Loc.T("（已是最新）") : Awaf.Core.Loc.T($"（{changes.Count} 个文件）"))}");
            else failures.Add($"{adapter.DisplayName}：{message}");
        }
        operation.WriteManifest();

        string summary;
        if (failures.Count == 0)
        {
            summary = Awaf.Core.Loc.T($"已完成 {succeeded.Count} 个 AI 工具：{string.Join("、", succeeded)}。");
            if (operation.BackupDirectory is not null) summary += Awaf.Core.Loc.T($" 备份目录：{operation.BackupDirectory}");
        }
        else
        {
            summary = Awaf.Core.Loc.T($"部分完成（成功 {succeeded.Count} 个，失败 {failures.Count} 个）：{string.Join("；", failures)}");
            if (succeeded.Count > 0) summary += Awaf.Core.Loc.T($"；成功：{string.Join("、", succeeded)}。");
            if (operation.BackupDirectory is not null) summary += Awaf.Core.Loc.T($" 备份目录：{operation.BackupDirectory}");
        }

        return new AgentIntegrationResult(failures.Count == 0, summary, "all", allChanges, operation.BackupDirectory, GetTargets());
    }

    public AgentIntegrationResult Remove(string targetId)
    {
        var adapter = RequireAdapterOrNull(targetId);
        if (adapter is null)
            return Failure(Awaf.Core.Loc.T($"未知的 AI 工具：{targetId}。"), targetId);
        var operation = new AgentIntegrationOperation(BackupRoot);
        var (success, message, changes) = RemoveAdapterCore(adapter, operation);
        operation.WriteManifest();
        return new AgentIntegrationResult(success, message, adapter.Id, changes, operation.BackupDirectory, GetTargets());
    }

    // ---- Diagnostics / repair / backup restore ---------------------------------------------------------

    public AgentIntegrationDiagnosis? Diagnose(string targetId)
    {
        var adapter = RequireAdapterOrNull(targetId);
        return adapter is null ? null : DiagnoseAdapter(adapter);
    }

    public IReadOnlyList<AgentIntegrationDiagnosis> DiagnoseAll()
    {
        var diagnoses = new List<AgentIntegrationDiagnosis>(_adapters.Length);
        foreach (var adapter in _adapters)
            diagnoses.Add(DiagnoseAdapter(adapter));
        return diagnoses;
    }

    public IReadOnlyList<AgentIntegrationBackup> ListBackups(string targetId)
    {
        var adapter = RequireAdapterOrNull(targetId);
        return adapter is null ? [] : ListBackupsCore(adapter.Id);
    }

    public AgentIntegrationRepairResult Repair(string targetId, bool applySkill = true)
    {
        var adapter = RequireAdapterOrNull(targetId);
        if (adapter is null)
        {
            string unknown = Awaf.Core.Loc.T($"未知的 AI 工具：{targetId}。");
            return new(false, unknown, targetId, [], null, false, unknown, null, GetTargets());
        }

        var before = DiagnoseAdapter(adapter);
        if (!before.Detected)
        {
            return new(
                false,
                $"{before.Summary} {before.ActionMessage}",
                adapter.Id,
                [],
                null,
                false,
                Awaf.Core.Loc.T("未执行修复：未检测到该工具。"),
                before,
                GetTargets());
        }
        if (before.IsHealthy)
        {
            string ok = Awaf.Core.Loc.T($"「{adapter.DisplayName}」诊断健康，无需修复。");
            return new(true, ok, adapter.Id, [], null, true, Awaf.Core.Loc.T("已回读验证：托管配置健康。"), before, GetTargets());
        }

        var operation = new AgentIntegrationOperation(BackupRoot);
        var (success, message, changes) = ApplyAdapterCore(adapter, applySkill, operation);
        operation.WriteManifest();
        var after = DiagnoseAdapter(adapter);
        bool verified = success && after.IsHealthy;
        string verification = !success
            ? Awaf.Core.Loc.T("修复未完成：") + after.ActionMessage
            : verified
                ? Awaf.Core.Loc.T($"已回读验证：MCP 配置与{adapter.InstructionRoleLabel}均正确且指向当前程序。")
                : Awaf.Core.Loc.T("回读验证未通过：") + after.ActionMessage;
        string finalMessage = success && !verified ? Awaf.Core.Loc.T($"{message} 但{verification}") : message;
        return new(
            success && verified,
            finalMessage,
            adapter.Id,
            changes,
            operation.BackupDirectory,
            verified,
            verification,
            after,
            GetTargets());
    }

    public AgentIntegrationRestoreResult RestoreBackup(string backupPath)
    {
        var targets = GetTargets();
        if (string.IsNullOrWhiteSpace(backupPath))
            return new(false, Awaf.Core.Loc.T("未指定要恢复的备份路径。"), null, [], null, null, targets);
        if (!TryResolveBackupLocation(backupPath, out string fullPath, out string locationError))
            return new(false, locationError, null, [], null, null, targets);

        bool isDirectory = Directory.Exists(fullPath);
        bool isFile = File.Exists(fullPath);
        if (!isDirectory && !isFile)
            return new(false, Awaf.Core.Loc.T($"备份不存在：{backupPath}"), null, [], null, null, targets);

        var entries = new List<RestoreEntry>();
        string? entryError = null;
        try
        {
            if (isDirectory) CollectRestoreEntriesFromDirectory(fullPath, null, entries, strict: true, out entryError);
            else CollectRestoreEntriesFromFile(fullPath, entries, out entryError);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            entryError = Awaf.Core.Loc.T("读取备份失败：") + ex.Message;
        }
        if (!string.IsNullOrEmpty(entryError) || entries.Count == 0)
            return new(false, string.IsNullOrEmpty(entryError) ? Awaf.Core.Loc.T("备份中没有可恢复的 Awaf 配置文件。") : entryError, null, [], null, null, targets);

        var prepared = new List<(RestoreEntry Entry, byte[] Bytes)>();
        try
        {
            foreach (var entry in entries)
                prepared.Add((entry, File.ReadAllBytes(entry.BackupFilePath)));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new(false, Awaf.Core.Loc.T("读取备份文件失败，未修改任何配置：") + ex.Message, null, [], null, null, targets);
        }

        var operation = new AgentIntegrationOperation(BackupRoot);
        var restored = new List<string>();
        var targetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var (entry, bytes) in prepared)
            {
                targetIds.Add(entry.TargetId);
                bool exists = File.Exists(entry.OriginalPath);
                if (exists && File.ReadAllBytes(entry.OriginalPath).AsSpan().SequenceEqual(bytes))
                    continue;
                if (exists)
                    operation.BackupFile(entry.TargetId, "pre-restore-" + entry.Role, entry.OriginalPath);
                AtomicWriteBytes(entry.OriginalPath, bytes);
                if (!File.ReadAllBytes(entry.OriginalPath).AsSpan().SequenceEqual(bytes))
                    throw new AgentIntegrationException(Awaf.Core.Loc.T("恢复后回读校验失败：") + entry.OriginalPath);
                restored.Add(entry.OriginalPath);
            }
            operation.WriteManifest();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            string safety = operation.BackupDirectory is null ? "" : Awaf.Core.Loc.T($"（恢复前备份：{operation.BackupDirectory}）");
            return new(false, Awaf.Core.Loc.T("从备份恢复失败：") + ex.Message + safety, null, restored, operation.BackupDirectory, null, GetTargets());
        }

        string? targetId = targetIds.Count == 1 ? targetIds.First() : null;
        var diagnosis = targetId is null ? null : Diagnose(targetId);
        string msg = restored.Count == 0
            ? Awaf.Core.Loc.T("当前配置已与备份内容一致，无需恢复。")
            : Awaf.Core.Loc.T($"已从备份恢复 {restored.Count} 个文件：{string.Join("、", restored)}。");
        if (operation.BackupDirectory is not null) msg += Awaf.Core.Loc.T($" 恢复前已备份当前文件到：{operation.BackupDirectory}");
        return new(true, msg, targetId, restored, operation.BackupDirectory, diagnosis, GetTargets());
    }

    // ---- Target inspection ----------------------------------------------------------------------------

    AgentIntegrationTarget BuildTarget(AgentAdapter adapter)
    {
        bool detected = adapter.IsDetected(HomeDirectory);
        string configPath = adapter.ConfigPath(HomeDirectory);
        string instructionPath = adapter.InstructionPath(HomeDirectory);
        var config = adapter.InspectConfig(this);
        var instruction = adapter.InspectInstruction(this);
        string snippet = adapter.ManualSnippet(ExecutablePath);

        AgentIntegrationStatus status;
        string statusText;
        bool hasManaged = detected && (
            config.State is ConfigState.Current or ConfigState.Outdated ||
            instruction.State is InstructionState.Current or InstructionState.Outdated);

        if (!detected)
        {
            status = AgentIntegrationStatus.NotInstalled;
            statusText = Awaf.Core.Loc.T($"未检测到（未发现 ~/{adapter.ConfigDirName}）");
        }
        else if (config.State == ConfigState.Invalid)
        {
            status = AgentIntegrationStatus.Error;
            statusText = Awaf.Core.Loc.T("配置文件无法解析：") + config.Detail + Awaf.Core.Loc.T("（不会覆盖原文件）");
        }
        else if (instruction.State == InstructionState.Invalid)
        {
            status = AgentIntegrationStatus.Error;
            statusText = Awaf.Core.Loc.T("指令文件托管标记异常：") + instruction.Detail + Awaf.Core.Loc.T("（不会覆盖原文件）");
        }
        else if (instruction.State == InstructionState.UnmanagedConflict)
        {
            status = AgentIntegrationStatus.Error;
            statusText = instruction.Detail;
        }
        else
        {
            bool configCurrent = config.State == ConfigState.Current;
            bool instructionCurrent = instruction.State == InstructionState.Current;
            bool configPresent = config.State is ConfigState.Current or ConfigState.Outdated;
            bool instructionPresent = instruction.State is InstructionState.Current or InstructionState.Outdated;
            if (configCurrent && instructionCurrent)
            {
                status = AgentIntegrationStatus.Configured;
                statusText = Awaf.Core.Loc.T($"已配置：MCP 与{adapter.InstructionRoleLabel}均指向当前 Awaf。");
            }
            else if (config.State == ConfigState.Outdated || instruction.State == InstructionState.Outdated ||
                     (configPresent != instructionPresent))
            {
                status = AgentIntegrationStatus.NeedsUpdate;
                if (!configPresent)
                    statusText = Awaf.Core.Loc.T($"需要更新：缺少 MCP 配置（{McpServerName}）。");
                else if (!instructionPresent)
                    statusText = Awaf.Core.Loc.T($"需要更新：缺少{adapter.InstructionRoleLabel}。");
                else
                    statusText = Awaf.Core.Loc.T($"需要更新：现有 Awaf 配置路径、参数或指令内容已变化（当前程序：{ExecutablePath}）。");
            }
            else
            {
                status = AgentIntegrationStatus.NotConfigured;
                statusText = Awaf.Core.Loc.T("未配置 Awaf MCP。");
            }
        }

        return new AgentIntegrationTarget(
            adapter.Id,
            adapter.DisplayName,
            adapter.Description,
            detected,
            configPath,
            instructionPath,
            status,
            statusText,
            snippet,
            hasManaged);
    }

    // ---- Diagnosis / backup core ----------------------------------------------------------------------

    AgentIntegrationDiagnosis DiagnoseAdapter(AgentAdapter adapter)
    {
        bool detected = adapter.IsDetected(HomeDirectory);
        string configPath = adapter.ConfigPath(HomeDirectory);
        string instructionPath = adapter.InstructionPath(HomeDirectory);
        var config = adapter.ConfigFormat == AgentConfigFormat.Toml
            ? InspectTomlConfigDetailed(configPath)
            : InspectJsonConfigDetailed(configPath);
        var instruction = InspectInstructionDiagnostics(adapter);
        var backups = ListBackupsCore(adapter.Id);
        int backupCount = backups.Count;
        DateTimeOffset? latestBackup = null;
        if (backups.Count > 0)
        {
            latestBackup = backups[0].CreatedAt;
            foreach (var backup in backups)
                if (latestBackup is null || backup.CreatedAt > latestBackup.Value) latestBackup = backup.CreatedAt;
        }

        AgentIntegrationDiagnosisStatus status;
        string summary;
        string action;
        if (!detected)
        {
            status = AgentIntegrationDiagnosisStatus.NotInstalled;
            summary = Awaf.Core.Loc.T($"未检测到 {adapter.DisplayName}（未发现 ~/{adapter.ConfigDirName}）。");
            action = Awaf.Core.Loc.T("如已安装该工具，请确认其配置目录存在，或复制手动配置片段自行添加。");
        }
        else if (config.Exists && !config.Parseable)
        {
            status = AgentIntegrationDiagnosisStatus.InvalidConfig;
            summary = Awaf.Core.Loc.T("配置文件无效：") + config.Detail;
            action = Awaf.Core.Loc.T("请先手动修复该配置文件，再重新诊断；Awaf 不会覆盖无法解析的文件。");
        }
        else if (instruction.Malformed)
        {
            status = AgentIntegrationDiagnosisStatus.InvalidInstruction;
            summary = Awaf.Core.Loc.T("指令/Skill 托管标记异常：") + instruction.Detail;
            action = Awaf.Core.Loc.T("请先手动修复该文件的 Awaf 托管标记，再重新诊断；Awaf 不会覆盖异常文件。");
        }
        else if (instruction.UnmanagedConflict)
        {
            status = AgentIntegrationDiagnosisStatus.UnmanagedConflict;
            summary = instruction.Detail;
            action = Awaf.Core.Loc.T("请先备份并移走该非 Awaf 托管的 Skill 文件，再重新应用或修复。");
        }
        else
        {
            bool configOk = config.EntryPresent && config.MatchesExecutable && config.MatchesArgs;
            bool instructionOk = instruction.BlockPresent && instruction.BlockIntact;
            if (configOk && instructionOk)
            {
                status = AgentIntegrationDiagnosisStatus.Healthy;
                summary = Awaf.Core.Loc.T($"健康：MCP 配置与{adapter.InstructionRoleLabel}均指向当前 Awaf。");
                action = Awaf.Core.Loc.T("无需修复。");
            }
            else if (config.EntryPresent && !config.MatchesExecutable && config.StaleExecutablePath is not null)
            {
                status = AgentIntegrationDiagnosisStatus.StaleExecutable;
                summary = Awaf.Core.Loc.T($"MCP 配置指向旧程序路径：{config.StaleExecutablePath}");
                action = Awaf.Core.Loc.T($"点击“修复”更新为当前程序：{ExecutablePath}（会先备份现有配置）。");
            }
            else if (!config.EntryPresent && !instruction.BlockPresent)
            {
                status = AgentIntegrationDiagnosisStatus.NotConfigured;
                summary = Awaf.Core.Loc.T($"未配置 Awaf MCP 与{adapter.InstructionRoleLabel}。");
                action = Awaf.Core.Loc.T("点击“修复”或“一键应用”写入 Awaf 托管配置（会先备份现有文件）。");
            }
            else
            {
                status = AgentIntegrationDiagnosisStatus.NeedsRepair;
                string detail = "";
                if (!config.EntryPresent) detail = Awaf.Core.Loc.T("缺少 MCP 配置（awaf）");
                else if (!config.MatchesExecutable || !config.MatchesArgs) detail = config.Detail.Length > 0 ? config.Detail : Awaf.Core.Loc.T("MCP 配置参数与当前版本不一致");
                else if (!instruction.BlockPresent) detail = Awaf.Core.Loc.T($"缺少{adapter.InstructionRoleLabel}");
                else if (!instruction.BlockIntact) detail = Awaf.Core.Loc.T($"{adapter.InstructionRoleLabel}内容缺失或已过期");
                summary = Awaf.Core.Loc.T("需要修复：") + detail + "。";
                action = Awaf.Core.Loc.T("点击“修复”重新写入 Awaf 托管配置并回读验证（会先备份现有文件）。");
            }
        }

        return new AgentIntegrationDiagnosis(
            adapter.Id,
            adapter.DisplayName,
            status,
            status == AgentIntegrationDiagnosisStatus.Healthy,
            detected,
            config.Exists,
            config.Parseable,
            config.EntryPresent,
            config.MatchesExecutable,
            config.MatchesArgs,
            instruction.Exists,
            instruction.BlockPresent,
            instruction.BlockIntact,
            config.StaleExecutablePath,
            backupCount,
            latestBackup,
            summary,
            action,
            configPath,
            instructionPath,
            config.Detail,
            instruction.Detail);
    }

    ConfigDiagnostics InspectJsonConfigDetailed(string path)
    {
        if (!File.Exists(path)) return new(false, false, false, false, false, null, "");
        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception ex) { return new(true, false, false, false, false, null, Awaf.Core.Loc.T("无法读取文件：") + ex.Message); }
        if (string.IsNullOrWhiteSpace(text)) return new(true, false, false, false, false, null, Awaf.Core.Loc.T("文件为空，不是有效 JSON"));
        JsonNode? parsed;
        try { parsed = JsonNode.Parse(text); }
        catch (JsonException) { return new(true, false, false, false, false, null, Awaf.Core.Loc.T("JSON 语法无效")); }
        if (parsed is not JsonObject root) return new(true, false, false, false, false, null, Awaf.Core.Loc.T("JSON 根节点不是对象"));
        if (!root.TryGetPropertyValue("mcpServers", out JsonNode? serversNode) || serversNode is null)
            return new(true, true, false, false, false, null, "");
        if (serversNode is not JsonObject servers)
            return new(true, false, false, false, false, null, Awaf.Core.Loc.T("mcpServers 不是对象"));
        if (!servers.TryGetPropertyValue(McpServerName, out JsonNode? entryNode))
            return new(true, true, false, false, false, null, "");
        if (entryNode is not JsonObject entry)
            return new(true, true, true, false, false, null, Awaf.Core.Loc.T("awaf 条目不是对象"));

        string? command = null;
        if (entry.TryGetPropertyValue("command", out JsonNode? commandNode) &&
            commandNode is JsonValue commandValue &&
            commandValue.TryGetValue(out string? parsedCommand) &&
            parsedCommand is not null)
        {
            command = parsedCommand;
        }
        bool argsOk = false;
        string argsDetail = Awaf.Core.Loc.T("awaf 条目 args 应仅为 [\"--mcp\"]");
        if (entry.TryGetPropertyValue("args", out JsonNode? argsNode) && argsNode is JsonArray args && args.Count == 1 &&
            args[0] is JsonValue argValue &&
            argValue.TryGetValue(out string? arg) &&
            arg is not null &&
            string.Equals(arg, McpArgument, StringComparison.Ordinal))
        {
            argsOk = true;
            argsDetail = "";
        }
        bool matchesExecutable = command is not null && PathsEqual(command, ExecutablePath);
        string? stale = command is not null && !matchesExecutable ? command : null;
        string detail = command is null ? Awaf.Core.Loc.T("awaf 条目缺少 command") : !argsOk ? argsDetail : "";
        return new(true, true, true, matchesExecutable, argsOk, stale, detail);
    }

    ConfigDiagnostics InspectTomlConfigDetailed(string path)
    {
        if (!File.Exists(path)) return new(false, false, false, false, false, null, "");
        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception ex) { return new(true, false, false, false, false, null, Awaf.Core.Loc.T("无法读取文件：") + ex.Message); }
        string[] lines = SplitLines(text);
        var lookup = LocateTomlBlock(lines, out int begin, out int end, out string error);
        if (lookup == BlockLookup.Malformed)
            return new(true, false, false, false, false, null, Awaf.Core.Loc.T("托管标记") + error);
        if (lookup == BlockLookup.Found)
        {
            ReadTomlCommandArgs(lines, begin + 1, end, out string? command, out bool argsOk);
            bool matchesExecutable = command is not null && PathsEqual(command, ExecutablePath);
            string? stale = command is not null && !matchesExecutable ? command : null;
            string detail = command is null ? Awaf.Core.Loc.T("托管配置缺少 command") : !argsOk ? Awaf.Core.Loc.T("托管配置 args 应仅为 [\"--mcp\"]") : "";
            return new(true, true, true, matchesExecutable, argsOk, stale, detail);
        }

        var tables = FindUnmanagedAwafTables(lines, -1, -1);
        if (tables.Count == 0) return new(true, true, false, false, false, null, "");
        ReadTomlCommandArgs(lines, tables[0].Start + 1, tables[0].EndExclusive, out string? tableCommand, out bool tableArgsOk);
        bool tableMatches = tableCommand is not null && PathsEqual(tableCommand, ExecutablePath);
        string? tableStale = tableCommand is not null && !tableMatches ? tableCommand : null;
        string tableDetail = tables.Count > 1
            ? Awaf.Core.Loc.T("存在多个 awaf 配置表")
            : tableCommand is null ? Awaf.Core.Loc.T("awaf 配置表缺少 command") : !tableArgsOk ? Awaf.Core.Loc.T("awaf 配置表 args 应仅为 [\"--mcp\"]") : "";
        return new(true, true, true, tableMatches, tableArgsOk, tableStale, tableDetail);
    }

    static void ReadTomlCommandArgs(string[] lines, int start, int endExclusive, out string? command, out bool argsOk)
    {
        command = null;
        argsOk = false;
        for (int i = start; i < endExclusive && i < lines.Length; i++)
        {
            string t = lines[i].Trim();
            if (t.Length == 0 || t.StartsWith('#') || t.StartsWith('[')) continue;
            if (!TrySplitTomlAssignment(t, out string key, out string value)) continue;
            if (key == "command")
            {
                if (TryParseTomlString(value, out string parsed)) command = parsed;
            }
            else if (key == "args")
            {
                argsOk = TomlArgsEqualMcp(value);
            }
        }
    }

    InstructionDiagnostics InspectInstructionDiagnostics(AgentAdapter adapter)
    {
        string path = adapter.InstructionPath(HomeDirectory);
        if (!File.Exists(path)) return new(false, false, false, false, false, "");
        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception ex) { return new(true, false, false, false, true, Awaf.Core.Loc.T("无法读取文件：") + ex.Message); }
        string newline = DetectNewline(text);
        string expectedBlock = adapter.InstructionFormat == AgentInstructionFormat.SkillFile
            ? BuildSkillBlock(newline)
            : BuildInstructionBlock(newline);
        var lookup = LocateMarkdownBlock(text, out int start, out int endExclusive, out string error);
        if (lookup == BlockLookup.Malformed)
            return new(true, false, false, false, true, Awaf.Core.Loc.T("托管标记") + error);
        if (lookup == BlockLookup.None)
        {
            if (adapter.InstructionFormat == AgentInstructionFormat.SkillFile)
                return new(true, false, false, true, false, Awaf.Core.Loc.T($"已存在非 Awaf 托管的技能文件：{path}"));
            return new(true, false, false, false, false, "");
        }
        string existing = text[start..endExclusive];
        bool intact = NormalizeNewlines(existing) == NormalizeNewlines(expectedBlock);
        return new(true, true, intact, false, false, intact ? "" : Awaf.Core.Loc.T($"{adapter.InstructionRoleLabel}托管块内容缺失或与当前版本不一致"));
    }

    // ---- Backup listing / restore helpers -------------------------------------------------------------

    bool TryResolveBackupLocation(string path, out string fullPath, out string error)
    {
        fullPath = "";
        error = "";
        try
        {
            fullPath = Path.GetFullPath(path);
            string root = Path.GetFullPath(BackupRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string prefix = root + Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!fullPath.StartsWith(prefix, comparison))
            {
                error = Awaf.Core.Loc.T("备份路径不在 Awaf 备份目录内，已拒绝操作。");
                return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            error = Awaf.Core.Loc.T("备份路径无效：") + ex.Message;
            return false;
        }
    }

    static bool TryResolveChildPath(string directory, string relative, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) return false;
        try
        {
            string dir = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string combined = Path.GetFullPath(Path.Combine(dir, relative));
            string prefix = dir + Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!combined.StartsWith(prefix, comparison)) return false;
            fullPath = combined;
            return true;
        }
        catch
        {
            return false;
        }
    }

    bool TryResolveKnownTargetPath(string originalPath, out AgentAdapter? adapter, out string role, out string canonicalPath)
    {
        adapter = null;
        role = "";
        canonicalPath = "";
        try
        {
            string full = Path.GetFullPath(originalPath);
            foreach (var candidate in _adapters)
            {
                string configPath = Path.GetFullPath(candidate.ConfigPath(HomeDirectory));
                if (PathsEqual(full, configPath))
                {
                    adapter = candidate;
                    role = "config";
                    canonicalPath = configPath;
                    return true;
                }
                string instructionPath = Path.GetFullPath(candidate.InstructionPath(HomeDirectory));
                if (PathsEqual(full, instructionPath))
                {
                    adapter = candidate;
                    role = candidate.InstructionFormat == AgentInstructionFormat.SkillFile ? "skill" : "instruction";
                    canonicalPath = instructionPath;
                    return true;
                }
            }
        }
        catch
        {
            // Invalid path: treat as an unknown target path.
        }
        return false;
    }

    bool TryDeriveBackupEntry(string directory, string filePath, out RestoreEntry entry)
    {
        entry = null!;
        string name = Path.GetFileName(filePath);
        string stem = Path.GetFileNameWithoutExtension(name);
        foreach (var adapter in _adapters.OrderByDescending(a => a.Id.Length))
        {
            string prefix = adapter.Id + "-";
            if (!stem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            string role = stem[prefix.Length..];
            while (true)
            {
                int dash = role.LastIndexOf('-');
                if (dash <= 0 || dash + 1 >= role.Length) break;
                bool allDigits = true;
                for (int i = dash + 1; i < role.Length; i++)
                {
                    if (!char.IsDigit(role[i])) { allDigits = false; break; }
                }
                if (!allDigits) break;
                role = role[..dash];
            }
            string? originalPath = null;
            string expectedRole;
            if (role.Equals("config", StringComparison.OrdinalIgnoreCase))
            {
                originalPath = adapter.ConfigPath(HomeDirectory);
                expectedRole = "config";
            }
            else
            {
                expectedRole = adapter.InstructionFormat == AgentInstructionFormat.SkillFile ? "skill" : "instruction";
                if (role.Equals(expectedRole, StringComparison.OrdinalIgnoreCase) ||
                    role.Equals("instruction", StringComparison.OrdinalIgnoreCase))
                {
                    originalPath = adapter.InstructionPath(HomeDirectory);
                }
            }
            if (originalPath is null) continue;
            if (!TryResolveKnownTargetPath(originalPath, out var resolved, out string canonicalRole, out string canonicalPath)) continue;
            DateTimeOffset created;
            try { created = new DateTimeOffset(File.GetLastWriteTimeUtc(filePath)); }
            catch { created = DateTimeOffset.MinValue; }
            entry = new RestoreEntry(resolved!.Id, canonicalRole, canonicalPath, filePath, directory, created);
            return true;
        }
        return false;
    }

    void CollectRestoreEntriesFromDirectory(
        string directory,
        string? onlyFile,
        List<RestoreEntry> entries,
        bool strict,
        out string? error)
    {
        error = null;
        string manifestPath = Path.Combine(directory, "manifest.json");
        JsonObject? manifest = null;
        DateTimeOffset manifestCreated = default;
        if (File.Exists(manifestPath))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(manifestPath)) is JsonObject parsed)
                {
                    manifest = parsed;
                    if (parsed["createdAt"] is JsonValue createdValue &&
                        createdValue.TryGetValue(out string? createdText) &&
                        createdText is not null &&
                        DateTimeOffset.TryParse(createdText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsedCreated))
                    {
                        manifestCreated = parsedCreated;
                    }
                }
            }
            catch
            {
                manifest = null;
            }
        }

        bool manifestMatchedOnly = false;
        if (manifest?["files"] is JsonArray files)
        {
            foreach (var node in files)
            {
                if (node is not JsonObject fileObject) continue;
                string? backupName = fileObject["backupFile"] is JsonValue backupValue && backupValue.TryGetValue(out string? b) ? b : null;
                string? originalPath = fileObject["originalPath"] is JsonValue originalValue && originalValue.TryGetValue(out string? o) ? o : null;
                if (string.IsNullOrWhiteSpace(backupName) || string.IsNullOrWhiteSpace(originalPath))
                {
                    if (strict)
                    {
                        error = Awaf.Core.Loc.T("备份清单包含无效条目。");
                        return;
                    }
                    continue;
                }
                if (onlyFile is not null &&
                    !string.Equals(Path.GetFileName(backupName), onlyFile, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                manifestMatchedOnly = true;
                if (!TryResolveChildPath(directory, backupName, out string backupPath) || !File.Exists(backupPath))
                {
                    if (strict)
                    {
                        error = Awaf.Core.Loc.T("备份文件缺失或路径无效：") + backupName;
                        return;
                    }
                    continue;
                }
                if (!TryResolveKnownTargetPath(originalPath, out var adapter, out string role, out string canonicalPath))
                {
                    if (strict)
                    {
                        error = Awaf.Core.Loc.T("备份清单中的原始路径不是受支持的 Awaf 配置文件：") + originalPath;
                        return;
                    }
                    continue;
                }
                DateTimeOffset created = manifestCreated != default
                    ? manifestCreated
                    : new DateTimeOffset(File.GetLastWriteTimeUtc(backupPath));
                entries.Add(new RestoreEntry(adapter!.Id, role, canonicalPath, backupPath, directory, created));
            }
        }

        bool useManifestOnly = manifest is not null && (onlyFile is null || manifestMatchedOnly);
        if (useManifestOnly)
        {
            if (strict && entries.Count == 0) error ??= Awaf.Core.Loc.T("备份中没有可恢复的 Awaf 配置文件。");
            return;
        }

        IEnumerable<string> fallbackFiles;
        if (onlyFile is not null)
        {
            if (!TryResolveChildPath(directory, onlyFile, out string singlePath) || !File.Exists(singlePath))
            {
                if (strict) error = Awaf.Core.Loc.T("备份文件不存在：") + onlyFile;
                return;
            }
            fallbackFiles = [singlePath];
        }
        else
        {
            try
            {
                fallbackFiles = Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
                    .Where(f => !string.Equals(Path.GetFileName(f), "manifest.json", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (strict) error = Awaf.Core.Loc.T("无法读取备份目录：") + ex.Message;
                return;
            }
        }

        foreach (string file in fallbackFiles)
        {
            if (TryDeriveBackupEntry(directory, file, out var entry))
                entries.Add(entry);
        }
        if (strict && entries.Count == 0) error ??= Awaf.Core.Loc.T("备份中没有可恢复的 Awaf 配置文件。");
    }

    void CollectRestoreEntriesFromFile(string filePath, List<RestoreEntry> entries, out string? error)
    {
        string directory = Path.GetDirectoryName(filePath) ?? BackupRoot;
        CollectRestoreEntriesFromDirectory(directory, Path.GetFileName(filePath), entries, strict: true, out error);
    }

    IReadOnlyList<AgentIntegrationBackup> ListBackupsCore(string targetId)
    {
        var results = new List<AgentIntegrationBackup>();
        if (!Directory.Exists(BackupRoot)) return results;
        try
        {
            foreach (string directory in Directory.EnumerateDirectories(BackupRoot))
            {
                if (!TryResolveBackupLocation(directory, out string fullDirectory, out _)) continue;
                var entries = new List<RestoreEntry>();
                CollectRestoreEntriesFromDirectory(fullDirectory, null, entries, strict: false, out _);
                foreach (var entry in entries)
                {
                    if (!string.Equals(entry.TargetId, targetId, StringComparison.OrdinalIgnoreCase)) continue;
                    long size = 0;
                    try { size = new FileInfo(entry.BackupFilePath).Length; } catch { }
                    results.Add(new AgentIntegrationBackup(
                        entry.TargetId,
                        entry.Role,
                        entry.OriginalPath,
                        entry.BackupFilePath,
                        entry.BackupDirectory,
                        entry.CreatedAt,
                        size));
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _ = ex;
        }
        results.Sort(static (a, b) =>
        {
            int byTime = b.CreatedAt.CompareTo(a.CreatedAt);
            return byTime != 0 ? byTime : string.Compare(b.BackupPath, a.BackupPath, StringComparison.OrdinalIgnoreCase);
        });
        return results;
    }

    // ---- Apply / Remove core --------------------------------------------------------------------------

    (bool Success, string Message, List<AgentIntegrationFileChange> Changes) ApplyAdapterCore(
        AgentAdapter adapter, bool applySkill, AgentIntegrationOperation operation)
    {
        var changes = new List<AgentIntegrationFileChange>();
        try
        {
            var config = adapter.InspectConfig(this);
            if (config.State == ConfigState.Invalid)
                return (false, Awaf.Core.Loc.T($"配置「{adapter.ConfigPath(HomeDirectory)}」无效：{config.Detail}，已保留原文件未修改。"), changes);
            if (applySkill)
            {
                var instruction = adapter.InspectInstruction(this);
                if (instruction.State == InstructionState.Invalid)
                    return (false, Awaf.Core.Loc.T($"指令文件「{adapter.InstructionPath(HomeDirectory)}」的 {instruction.Detail}，已保留原文件未修改。"), changes);
                if (instruction.State == InstructionState.UnmanagedConflict)
                    return (false, instruction.Detail, changes);
            }

            ApplyConfig(adapter, operation, changes);
            if (applySkill) ApplyInstruction(adapter, operation, changes);

            string name = adapter.DisplayName;
            if (changes.Count == 0)
                return (true, Awaf.Core.Loc.T($"「{name}」的 Awaf MCP 配置与{adapter.InstructionRoleLabel}已是最新，无需修改。"), changes);
            string wrote = string.Join("、", changes.Select(c => c.Role == "config" ? Awaf.Core.Loc.T("MCP 配置") : adapter.InstructionRoleLabel));
            string message = Awaf.Core.Loc.T($"已为「{name}」写入 {wrote}。");
            if (operation.BackupDirectory is not null) message += Awaf.Core.Loc.T($" 修改前已备份到：{operation.BackupDirectory}");
            return (true, message, changes);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            string message = Awaf.Core.Loc.T($"为「{adapter.DisplayName}」应用 Awaf 集成失败：{ex.Message}");
            if (operation.BackupDirectory is not null) message += Awaf.Core.Loc.T($"（备份目录：{operation.BackupDirectory}）");
            return (false, message, changes);
        }
    }

    (bool Success, string Message, List<AgentIntegrationFileChange> Changes) RemoveAdapterCore(
        AgentAdapter adapter, AgentIntegrationOperation operation)
    {
        var changes = new List<AgentIntegrationFileChange>();
        try
        {
            var config = adapter.InspectConfig(this);
            if (config.State == ConfigState.Invalid)
                return (false, Awaf.Core.Loc.T($"配置「{adapter.ConfigPath(HomeDirectory)}」无效：{config.Detail}，已保留原文件未修改。"), changes);
            var instruction = adapter.InspectInstruction(this);
            if (instruction.State == InstructionState.Invalid)
                return (false, Awaf.Core.Loc.T($"指令文件「{adapter.InstructionPath(HomeDirectory)}」的 {instruction.Detail}，已保留原文件未修改。"), changes);

            RemoveConfig(adapter, operation, changes);
            RemoveInstruction(adapter, operation, changes);

            string name = adapter.DisplayName;
            if (changes.Count == 0)
                return (true, Awaf.Core.Loc.T($"「{name}」没有检测到 Awaf 托管配置，无需移除。"), changes);
            string message = Awaf.Core.Loc.T($"已从「{name}」移除 Awaf 托管的 MCP 配置与{adapter.InstructionRoleLabel}（其余内容保留）。");
            if (operation.BackupDirectory is not null) message += Awaf.Core.Loc.T($" 修改前已备份到：{operation.BackupDirectory}");
            return (true, message, changes);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            string message = Awaf.Core.Loc.T($"从「{adapter.DisplayName}」移除 Awaf 集成失败：{ex.Message}");
            if (operation.BackupDirectory is not null) message += Awaf.Core.Loc.T($"（备份目录：{operation.BackupDirectory}）");
            return (false, message, changes);
        }
    }

    void ApplyConfig(AgentAdapter adapter, AgentIntegrationOperation operation, List<AgentIntegrationFileChange> changes)
    {
        string path = adapter.ConfigPath(HomeDirectory);
        string role = "config";
        if (adapter.ConfigFormat == AgentConfigFormat.Toml)
            ApplyTomlConfig(adapter.Id, path, role, operation, changes);
        else
            ApplyJsonConfig(adapter.Id, path, role, operation, changes);
    }

    void RemoveConfig(AgentAdapter adapter, AgentIntegrationOperation operation, List<AgentIntegrationFileChange> changes)
    {
        string path = adapter.ConfigPath(HomeDirectory);
        string role = "config";
        if (adapter.ConfigFormat == AgentConfigFormat.Toml)
            RemoveTomlConfig(adapter.Id, path, role, operation, changes);
        else
            RemoveJsonConfig(adapter.Id, path, role, operation, changes);
    }

    void ApplyInstruction(AgentAdapter adapter, AgentIntegrationOperation operation, List<AgentIntegrationFileChange> changes)
    {
        string path = adapter.InstructionPath(HomeDirectory);
        string role = adapter.InstructionFormat == AgentInstructionFormat.SkillFile ? "skill" : "instruction";
        bool exists = File.Exists(path);
        string text = exists ? File.ReadAllText(path) : "";
        string newline = exists ? DetectNewline(text) : Environment.NewLine;
        string block = adapter.InstructionFormat == AgentInstructionFormat.SkillFile
            ? BuildSkillBlock(newline)
            : BuildInstructionBlock(newline);

        switch (adapter.InstructionFormat)
        {
            case AgentInstructionFormat.SkillFile:
            {
                if (!exists)
                {
                    string content = BuildSkillFrontmatter(newline) + newline + newline + block + newline;
                    AtomicWrite(path, content);
                    changes.Add(new AgentIntegrationFileChange(role, path, AgentIntegrationChangeKind.Create));
                    return;
                }
                var lookup = LocateMarkdownBlock(text, out int start, out int endExclusive, out string error);
                if (lookup == BlockLookup.Malformed)
                    throw new AgentIntegrationException(Awaf.Core.Loc.T("技能文件的托管标记不完整或重复，已保留原文件未修改"));
                if (lookup == BlockLookup.None)
                    throw new AgentIntegrationException(Awaf.Core.Loc.T($"已存在非 Awaf 托管的技能文件，未覆盖：{path}"));
                string existingBlock = text[start..endExclusive];
                if (NormalizeNewlines(existingBlock) == NormalizeNewlines(block)) return;
                string updated = text[..start] + block + text[endExclusive..];
                operation.BackupFile(adapter.Id, role, path);
                AtomicWrite(path, updated);
                changes.Add(new AgentIntegrationFileChange(role, path, AgentIntegrationChangeKind.Update));
                return;
            }
            case AgentInstructionFormat.MarkdownBlock:
            case AgentInstructionFormat.CursorRule:
            {
                if (!exists)
                {
                    string content;
                    if (adapter.InstructionFormat == AgentInstructionFormat.CursorRule)
                        content = BuildCursorFrontmatter(newline) + newline + newline + block + newline;
                    else
                        content = block + newline;
                    AtomicWrite(path, content);
                    changes.Add(new AgentIntegrationFileChange(role, path, AgentIntegrationChangeKind.Create));
                    return;
                }
                var lookup = LocateMarkdownBlock(text, out int start, out int endExclusive, out string error);
                if (lookup == BlockLookup.Malformed)
                    throw new AgentIntegrationException(Awaf.Core.Loc.T("指令文件的托管标记不完整或重复，已保留原文件未修改"));
                if (lookup == BlockLookup.Found)
                {
                    string existingBlock = text[start..endExclusive];
                    if (NormalizeNewlines(existingBlock) == NormalizeNewlines(block)) return;
                    string updated = text[..start] + block + text[endExclusive..];
                    operation.BackupFile(adapter.Id, role, path);
                    AtomicWrite(path, updated);
                    changes.Add(new AgentIntegrationFileChange(role, path, AgentIntegrationChangeKind.Update));
                    return;
                }
                string appended = AppendManagedBlock(text, block, newline);
                operation.BackupFile(adapter.Id, role, path);
                AtomicWrite(path, appended);
                changes.Add(new AgentIntegrationFileChange(role, path, AgentIntegrationChangeKind.Update));
                return;
            }
        }
    }

    void RemoveInstruction(AgentAdapter adapter, AgentIntegrationOperation operation, List<AgentIntegrationFileChange> changes)
    {
        string path = adapter.InstructionPath(HomeDirectory);
        string role = adapter.InstructionFormat == AgentInstructionFormat.SkillFile ? "skill" : "instruction";
        if (!File.Exists(path)) return;
        string text = File.ReadAllText(path);
        string newline = DetectNewline(text);
        var lookup = LocateMarkdownBlock(text, out int start, out int endExclusive, out string error);
        if (lookup == BlockLookup.Malformed)
            throw new AgentIntegrationException(Awaf.Core.Loc.T("指令文件的托管标记不完整或重复，已保留原文件未修改"));
        if (lookup == BlockLookup.None) return;

        if (adapter.InstructionFormat == AgentInstructionFormat.SkillFile)
        {
            operation.BackupFile(adapter.Id, role, path);
            File.Delete(path);
            changes.Add(new AgentIntegrationFileChange(role, path, AgentIntegrationChangeKind.Remove));
            return;
        }

        string remainder = text[..start] + text[endExclusive..];
        string trimmed = remainder.Trim();
        bool deleteFile = trimmed.Length == 0;
        if (!deleteFile && adapter.InstructionFormat == AgentInstructionFormat.CursorRule)
        {
            string normRemainder = NormalizeNewlines(remainder).Trim();
            string normFrontmatter = NormalizeNewlines(BuildCursorFrontmatter("\n")).Trim();
            if (normRemainder == normFrontmatter) deleteFile = true;
        }
        operation.BackupFile(adapter.Id, role, path);
        if (deleteFile)
        {
            File.Delete(path);
        }
        else
        {
            string updated = remainder.TrimEnd() + newline;
            AtomicWrite(path, updated);
        }
        changes.Add(new AgentIntegrationFileChange(role, path, AgentIntegrationChangeKind.Remove));
    }

    // ---- JSON config (Claude Code / Cursor / Gemini CLI) ----------------------------------------------

    (ConfigState State, string Detail) InspectJsonConfig(string path)
    {
        if (!File.Exists(path)) return (ConfigState.Missing, "");
        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception ex) { return (ConfigState.Invalid, Awaf.Core.Loc.T("无法读取文件：") + ex.Message); }
        if (string.IsNullOrWhiteSpace(text)) return (ConfigState.Invalid, Awaf.Core.Loc.T("文件为空，不是有效 JSON"));
        JsonNode? parsed;
        try { parsed = JsonNode.Parse(text); }
        catch (JsonException) { return (ConfigState.Invalid, Awaf.Core.Loc.T("JSON 语法无效")); }
        if (parsed is not JsonObject root) return (ConfigState.Invalid, Awaf.Core.Loc.T("JSON 根节点不是对象"));
        if (!root.TryGetPropertyValue("mcpServers", out JsonNode? serversNode) || serversNode is null)
            return (ConfigState.Missing, "");
        if (serversNode is not JsonObject servers)
            return (ConfigState.Invalid, Awaf.Core.Loc.T("mcpServers 不是对象"));
        if (!servers.TryGetPropertyValue(McpServerName, out JsonNode? entryNode))
            return (ConfigState.Missing, "");
        if (entryNode is not JsonObject entry) return (ConfigState.Outdated, "");
        return IsMcpEntryCurrent(entry) ? (ConfigState.Current, "") : (ConfigState.Outdated, "");
    }

    void ApplyJsonConfig(string targetId, string path, string role, AgentIntegrationOperation operation, List<AgentIntegrationFileChange> changes)
    {
        bool exists = File.Exists(path);
        string text = exists ? File.ReadAllText(path) : "";
        string newline = exists ? DetectNewline(text) : Environment.NewLine;
        JsonObject root;
        if (exists)
        {
            if (string.IsNullOrWhiteSpace(text))
                throw new AgentIntegrationException(Awaf.Core.Loc.T("现有 JSON 文件为空，不是有效 JSON，已保留原文件未修改"));
            JsonNode? parsed;
            try { parsed = JsonNode.Parse(text); }
            catch (JsonException) { throw new AgentIntegrationException(Awaf.Core.Loc.T("现有 JSON 语法无效，已保留原文件未修改")); }
            if (parsed is not JsonObject obj)
                throw new AgentIntegrationException(Awaf.Core.Loc.T("现有 JSON 根节点不是对象，已保留原文件未修改"));
            root = obj;
            if (root.TryGetPropertyValue("mcpServers", out JsonNode? serversExisting) && serversExisting is not null)
            {
                if (serversExisting is not JsonObject existingServers)
                    throw new AgentIntegrationException(Awaf.Core.Loc.T("现有配置中的 mcpServers 不是对象，已保留原文件未修改"));
                if (existingServers.TryGetPropertyValue(McpServerName, out JsonNode? awafExisting) &&
                    awafExisting is JsonObject awafObject && IsMcpEntryCurrent(awafObject))
                {
                    return; // Already current: do not reformat or rewrite the user's file.
                }
            }
        }
        else
        {
            root = new JsonObject();
        }

        JsonObject servers;
        if (root.TryGetPropertyValue("mcpServers", out JsonNode? serversNode) && serversNode is JsonObject existing)
        {
            servers = existing;
        }
        else
        {
            servers = new JsonObject();
            root["mcpServers"] = servers;
        }
        servers[McpServerName] = BuildJsonMcpEntry(ExecutablePath);

        string serialized = root.ToJsonString(s_jsonSaveOptions).Replace("\r\n", "\n");
        if (newline == "\r\n") serialized = serialized.Replace("\n", "\r\n");
        serialized = serialized.TrimEnd() + newline;

        if (exists) operation.BackupFile(targetId, role, path);
        AtomicWrite(path, serialized);
        changes.Add(new AgentIntegrationFileChange(role, path, exists ? AgentIntegrationChangeKind.Update : AgentIntegrationChangeKind.Create));
    }

    void RemoveJsonConfig(string targetId, string path, string role, AgentIntegrationOperation operation, List<AgentIntegrationFileChange> changes)
    {
        if (!File.Exists(path)) return;
        string text = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(text))
            throw new AgentIntegrationException(Awaf.Core.Loc.T("现有 JSON 文件为空，不是有效 JSON，已保留原文件未修改"));
        JsonNode? parsed;
        try { parsed = JsonNode.Parse(text); }
        catch (JsonException) { throw new AgentIntegrationException(Awaf.Core.Loc.T("现有 JSON 语法无效，已保留原文件未修改")); }
        if (parsed is not JsonObject root)
            throw new AgentIntegrationException(Awaf.Core.Loc.T("现有 JSON 根节点不是对象，已保留原文件未修改"));
        if (!root.TryGetPropertyValue("mcpServers", out JsonNode? serversNode) || serversNode is null) return;
        if (serversNode is not JsonObject servers)
            throw new AgentIntegrationException(Awaf.Core.Loc.T("现有配置中的 mcpServers 不是对象，已保留原文件未修改"));
        if (!servers.ContainsKey(McpServerName)) return;

        string newline = DetectNewline(text);
        servers.Remove(McpServerName);
        string serialized = root.ToJsonString(s_jsonSaveOptions).Replace("\r\n", "\n");
        if (newline == "\r\n") serialized = serialized.Replace("\n", "\r\n");
        serialized = serialized.TrimEnd() + newline;
        operation.BackupFile(targetId, role, path);
        AtomicWrite(path, serialized);
        changes.Add(new AgentIntegrationFileChange(role, path, AgentIntegrationChangeKind.Remove));
    }

    // ---- TOML config (Codex CLI) ----------------------------------------------------------------------

    (ConfigState State, string Detail) InspectTomlConfig(string path)
    {
        if (!File.Exists(path)) return (ConfigState.Missing, "");
        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception ex) { return (ConfigState.Invalid, Awaf.Core.Loc.T("无法读取文件：") + ex.Message); }
        string[] lines = SplitLines(text);
        var lookup = LocateTomlBlock(lines, out int begin, out int end, out string error);
        if (lookup == BlockLookup.Malformed)
            return (ConfigState.Invalid, error);
        if (lookup == BlockLookup.Found)
            return TomlBlockMatches(lines, begin, end, ExecutablePath) ? (ConfigState.Current, "") : (ConfigState.Outdated, "");

        var tables = FindUnmanagedAwafTables(lines, -1, -1);
        if (tables.Count == 0) return (ConfigState.Missing, "");
        if (tables.Count == 1 && TomlTableIsCurrent(lines, tables[0].Start, tables[0].EndExclusive, ExecutablePath))
            return (ConfigState.Current, "");
        return (ConfigState.Outdated, "");
    }

    void ApplyTomlConfig(string targetId, string path, string role, AgentIntegrationOperation operation, List<AgentIntegrationFileChange> changes)
    {
        bool exists = File.Exists(path);
        string text = exists ? File.ReadAllText(path) : "";
        string newline = exists ? DetectNewline(text) : Environment.NewLine;
        string[] lines = exists ? SplitLines(text) : [];
        var lookup = LocateTomlBlock(lines, out int begin, out int end, out string error);
        if (lookup == BlockLookup.Malformed)
            throw new AgentIntegrationException(Awaf.Core.Loc.T("现有 TOML 配置的托管标记") + error + Awaf.Core.Loc.T("，已保留原文件未修改"));

        var unmanagedTables = FindUnmanagedAwafTables(lines, lookup == BlockLookup.Found ? begin : -1, lookup == BlockLookup.Found ? end : -1);
        if (lookup == BlockLookup.Found && unmanagedTables.Count == 0 && TomlBlockMatches(lines, begin, end, ExecutablePath))
            return; // Already current.
        if (lookup == BlockLookup.None && unmanagedTables.Count == 1 &&
            TomlTableIsCurrent(lines, unmanagedTables[0].Start, unmanagedTables[0].EndExclusive, ExecutablePath))
        {
            return; // Existing user table already matches; leave it untouched.
        }

        string[] block = BuildTomlBlockLines(ExecutablePath);
        var remove = new bool[lines.Length];
        int insertAt = lines.Length;
        if (lookup == BlockLookup.Found)
        {
            for (int i = begin; i <= end; i++) remove[i] = true;
            insertAt = begin;
        }
        foreach (var table in unmanagedTables)
        {
            for (int i = table.Start; i < table.EndExclusive; i++) remove[i] = true;
            if (insertAt == lines.Length || table.Start < insertAt) insertAt = table.Start;
        }

        var result = new List<string>(lines.Length + block.Length + 2);
        bool inserted = false;
        bool afterBlock = false;
        for (int i = 0; i <= lines.Length; i++)
        {
            if (!inserted && i == insertAt)
            {
                if (result.Count > 0 && result[^1].Trim().Length > 0) result.Add("");
                result.AddRange(block);
                inserted = true;
                afterBlock = true;
            }
            if (i == lines.Length) break;
            if (remove[i]) continue;
            if (afterBlock)
            {
                if (lines[i].Trim().Length > 0) result.Add("");
                afterBlock = false;
            }
            result.Add(lines[i]);
        }
        if (!inserted)
        {
            if (result.Count > 0 && result[^1].Trim().Length > 0) result.Add("");
            result.AddRange(block);
        }

        string serialized = string.Join(newline, result) + newline;
        if (exists) operation.BackupFile(targetId, role, path);
        AtomicWrite(path, serialized);
        changes.Add(new AgentIntegrationFileChange(role, path, exists ? AgentIntegrationChangeKind.Update : AgentIntegrationChangeKind.Create));
    }

    void RemoveTomlConfig(string targetId, string path, string role, AgentIntegrationOperation operation, List<AgentIntegrationFileChange> changes)
    {
        if (!File.Exists(path)) return;
        string text = File.ReadAllText(path);
        string newline = DetectNewline(text);
        string[] lines = SplitLines(text);
        var lookup = LocateTomlBlock(lines, out int begin, out int end, out string error);
        if (lookup == BlockLookup.Malformed)
            throw new AgentIntegrationException(Awaf.Core.Loc.T("现有 TOML 配置的托管标记") + error + Awaf.Core.Loc.T("，已保留原文件未修改"));
        var tables = FindUnmanagedAwafTables(lines, lookup == BlockLookup.Found ? begin : -1, lookup == BlockLookup.Found ? end : -1);
        if (lookup == BlockLookup.None && tables.Count == 0) return;

        var remove = new bool[lines.Length];
        if (lookup == BlockLookup.Found)
            for (int i = begin; i <= end; i++) remove[i] = true;
        foreach (var table in tables)
            for (int i = table.Start; i < table.EndExclusive; i++) remove[i] = true;

        var result = new List<string>(lines.Length);
        for (int i = 0; i < lines.Length; i++)
            if (!remove[i]) result.Add(lines[i]);
        while (result.Count > 0 && result[0].Trim().Length == 0) result.RemoveAt(0);
        while (result.Count > 0 && result[^1].Trim().Length == 0) result.RemoveAt(result.Count - 1);

        operation.BackupFile(targetId, role, path);
        if (result.Count == 0)
        {
            File.Delete(path);
        }
        else
        {
            AtomicWrite(path, string.Join(newline, result) + newline);
        }
        changes.Add(new AgentIntegrationFileChange(role, path, AgentIntegrationChangeKind.Remove));
    }

    // ---- TOML helpers ---------------------------------------------------------------------------------

    static BlockLookup LocateTomlBlock(string[] lines, out int begin, out int end, out string error)
    {
        begin = -1;
        end = -1;
        error = "";
        bool duplicateBegin = false;
        bool duplicateEnd = false;
        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (trimmed.StartsWith(TomlBegin, StringComparison.Ordinal))
            {
                if (begin >= 0) duplicateBegin = true;
                else begin = i;
            }
            else if (trimmed.StartsWith(TomlEnd, StringComparison.Ordinal))
            {
                if (end >= 0) duplicateEnd = true;
                else end = i;
            }
        }
        if (begin < 0 && end < 0) return BlockLookup.None;
        if (duplicateBegin || duplicateEnd) { error = Awaf.Core.Loc.T("重复"); return BlockLookup.Malformed; }
        if (begin < 0 || end < 0 || end < begin) { error = Awaf.Core.Loc.T("不完整"); return BlockLookup.Malformed; }
        return BlockLookup.Found;
    }

    static bool TomlBlockMatches(string[] lines, int begin, int end, string executablePath)
    {
        if (end - begin < 3) return false;
        // Expected layout: begin marker, [mcp_servers.awaf], command, args, end marker.
        bool hasTable = false;
        string? command = null;
        bool argsOk = false;
        for (int i = begin + 1; i < end; i++)
        {
            string t = lines[i].Trim();
            if (t == "[mcp_servers.awaf]") { hasTable = true; continue; }
            if (t.StartsWith("command", StringComparison.Ordinal) && TrySplitTomlAssignment(t, out string key, out string value) && key == "command")
            {
                if (TryParseTomlString(value, out string parsed)) command = parsed;
                continue;
            }
            if (t.StartsWith("args", StringComparison.Ordinal) && TrySplitTomlAssignment(t, out string key2, out string value2) && key2 == "args")
            {
                argsOk = TomlArgsEqualMcp(value2);
            }
        }
        return hasTable && command is not null && PathsEqual(command, executablePath) && argsOk;
    }

    static bool TomlTableIsCurrent(string[] lines, int start, int endExclusive, string executablePath)
    {
        string? command = null;
        bool argsOk = false;
        for (int i = start + 1; i < endExclusive; i++)
        {
            string t = lines[i].Trim();
            if (t.Length == 0 || t.StartsWith('#')) continue;
            if (!TrySplitTomlAssignment(t, out string key, out string value)) continue;
            if (key == "command")
            {
                if (TryParseTomlString(value, out string parsed)) command = parsed;
            }
            else if (key == "args")
            {
                argsOk = TomlArgsEqualMcp(value);
            }
        }
        return command is not null && PathsEqual(command, executablePath) && argsOk;
    }

    static bool TrySplitTomlAssignment(string line, out string key, out string value)
    {
        key = "";
        value = "";
        int eq = line.IndexOf('=');
        if (eq <= 0) return false;
        key = line[..eq].Trim();
        value = line[(eq + 1)..].Trim();
        int hash = FindTomlCommentStart(value);
        if (hash >= 0) value = value[..hash].Trim();
        return key.Length > 0;
    }

    static int FindTomlCommentStart(string value)
    {
        bool inDouble = false;
        bool inSingle = false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (inDouble)
            {
                if (c == '\\') { i++; continue; }
                if (c == '"') inDouble = false;
            }
            else if (inSingle)
            {
                if (c == '\'') inSingle = false;
            }
            else if (c == '"') inDouble = true;
            else if (c == '\'') inSingle = true;
            else if (c == '#') return i;
        }
        return -1;
    }

    static bool TryParseTomlString(string raw, out string value)
    {
        value = "";
        raw = raw.Trim();
        if (raw.Length < 2) return false;
        if (raw[0] == '\'')
        {
            int close = raw.IndexOf('\'', 1);
            if (close <= 0) return false;
            value = raw[1..close];
            return true;
        }
        if (raw[0] != '"') return false;
        var sb = new StringBuilder(raw.Length);
        for (int i = 1; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '"') { value = sb.ToString(); return true; }
            if (c != '\\') { sb.Append(c); continue; }
            if (i + 1 >= raw.Length) return false;
            char e = raw[++i];
            switch (e)
            {
                case '"': sb.Append('"'); break;
                case '\\': sb.Append('\\'); break;
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 't': sb.Append('\t'); break;
                case 'b': sb.Append('\b'); break;
                case 'f': sb.Append('\f'); break;
                case 'u':
                    if (i + 4 >= raw.Length || !int.TryParse(raw.AsSpan(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code)) return false;
                    sb.Append((char)code);
                    i += 4;
                    break;
                default: return false;
            }
        }
        return false;
    }

    static bool TomlArgsEqualMcp(string raw)
    {
        raw = raw.Trim();
        if (raw.Length < 2 || raw[0] != '[') return false;
        int close = raw.LastIndexOf(']');
        if (close < 0) return false;
        string inner = raw[1..close].Trim();
        if (inner.Length == 0) return false;
        var args = new List<string>();
        int index = 0;
        while (index < inner.Length)
        {
            while (index < inner.Length && (char.IsWhiteSpace(inner[index]) || inner[index] == ',')) index++;
            if (index >= inner.Length) break;
            if (inner[index] != '"' && inner[index] != '\'')
            {
                int comma = inner.IndexOf(',', index);
                if (comma < 0) comma = inner.Length;
                args.Add(inner[index..comma].Trim());
                index = comma + 1;
                continue;
            }
            int start = index;
            char quote = inner[index++];
            if (quote == '\'')
            {
                int endQuote = inner.IndexOf('\'', index);
                if (endQuote < 0) return false;
                index = endQuote + 1;
            }
            else
            {
                bool closed = false;
                while (index < inner.Length)
                {
                    if (inner[index] == '\\') { index += 2; continue; }
                    if (inner[index] == '"') { index++; closed = true; break; }
                    index++;
                }
                if (!closed) return false;
            }
            if (!TryParseTomlString(inner[start..index], out string parsed)) return false;
            args.Add(parsed);
        }
        return args.Count == 1 && string.Equals(args[0], McpArgument, StringComparison.Ordinal);
    }

    static string EscapeTomlString(string value)
    {
        var sb = new StringBuilder(value.Length + 8);
        foreach (char c in value)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20 || c == 0x7f) sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    static bool IsTomlTableHeader(string line)
    {
        string t = line.TrimStart();
        if (!t.StartsWith('[')) return false;
        // Only treat lines that look like [name] or [[name]] headers as table boundaries.
        int end = t.IndexOf(']');
        return end > 1;
    }

    static bool IsAwafTomlTableHeader(string line)
    {
        string t = line.Trim();
        if (!t.StartsWith('[')) return false;
        int hash = t.IndexOf('#');
        if (hash >= 0) t = t[..hash].Trim();
        if (t.StartsWith("[[", StringComparison.Ordinal))
        {
            if (!t.EndsWith("]]", StringComparison.Ordinal)) return false;
            t = t[2..^2];
        }
        else
        {
            if (!t.EndsWith(']')) return false;
            t = t[1..^1];
        }
        string normalized = t.Replace(" ", "").Replace("\t", "").Replace("\"", "").Replace("'", "");
        return normalized == "mcp_servers.awaf";
    }

    static List<(int Start, int EndExclusive)> FindUnmanagedAwafTables(string[] lines, int managedBegin, int managedEnd)
    {
        var ranges = new List<(int, int)>();
        int i = 0;
        while (i < lines.Length)
        {
            if (managedBegin >= 0 && i >= managedBegin && i <= managedEnd)
            {
                i = managedEnd + 1;
                continue;
            }
            if (IsAwafTomlTableHeader(lines[i]))
            {
                int j = i + 1;
                while (j < lines.Length && !IsTomlTableHeader(lines[j]))
                {
                    if (managedBegin >= 0 && j >= managedBegin) break;
                    j++;
                }
                if (managedBegin >= 0 && j > managedBegin) j = managedBegin;
                ranges.Add((i, j));
                i = j;
            }
            else
            {
                i++;
            }
        }
        return ranges;
    }

    static string[] BuildTomlBlockLines(string executablePath) =>
    [
        TomlBegin + " (managed by Awaf; edits inside this block are overwritten)",
        "[mcp_servers.awaf]",
        "command = \"" + EscapeTomlString(executablePath) + "\"",
        "args = [\"--mcp\"]",
        TomlEnd,
    ];

    static string BuildTomlSnippet(string executablePath) => string.Join("\n",
        "[mcp_servers.awaf]",
        "command = \"" + EscapeTomlString(executablePath) + "\"",
        "args = [\"--mcp\"]");

    // ---- Markdown helpers -----------------------------------------------------------------------------

    static BlockLookup LocateMarkdownBlock(string text, out int start, out int endExclusive, out string error)
    {
        start = -1;
        endExclusive = -1;
        error = "";
        int begin = text.IndexOf(MarkdownBegin, StringComparison.Ordinal);
        int end = text.IndexOf(MarkdownEnd, StringComparison.Ordinal);
        if (begin < 0 && end < 0) return BlockLookup.None;
        if (begin < 0 || end < 0 || end < begin) { error = Awaf.Core.Loc.T("不完整"); return BlockLookup.Malformed; }
        if (text.IndexOf(MarkdownBegin, begin + MarkdownBegin.Length, StringComparison.Ordinal) >= 0 ||
            text.IndexOf(MarkdownEnd, end + MarkdownEnd.Length, StringComparison.Ordinal) >= 0)
        {
            error = Awaf.Core.Loc.T("重复");
            return BlockLookup.Malformed;
        }
        start = begin;
        endExclusive = end + MarkdownEnd.Length;
        return BlockLookup.Found;
    }

    static string BuildSkillBlock(string newline) => BuildMarkdownGuidanceBlock(newline, Awaf.Core.Loc.T("# Awaf MCP 文件检索与读取"));

    static string BuildInstructionBlock(string newline) => BuildMarkdownGuidanceBlock(newline, Awaf.Core.Loc.T("## Awaf MCP 文件检索与读取"));

    static string BuildMarkdownGuidanceBlock(string newline, string heading)
    {
        string[] lines =
        [
            MarkdownBegin,
            heading,
            "",
            Awaf.Core.Loc.T("当需要在本机查找、浏览或读取文件时，优先使用 Awaf MCP 服务器（`awaf`，通过 `Awaf.exe --mcp` 启动）提供的工具，而不是盲目递归目录或整文件硬读："),
            "",
            Awaf.Core.Loc.T("- `awaf_global_search`：跨多个根目录按文件名全局搜索（支持 `type:/ext:/size:/modified:` 智能筛选）。"),
            Awaf.Core.Loc.T("- `awaf_search_files`：在指定文件夹内递归搜索文件或文件夹。"),
            Awaf.Core.Loc.T("- `awaf_search_content`：按关键字全文搜索文本、代码、Markdown 与配置文件。"),
            Awaf.Core.Loc.T("- `awaf_list_directory`：列出文件夹内容（有数量上限）。"),
            Awaf.Core.Loc.T("- `awaf_file_info`：查看文件或文件夹元数据，可选计算 SHA-256。"),
            Awaf.Core.Loc.T("- `awaf_read_text`：读取文本文件开头（UTF-8，最大约 64 KB / 16000 字符）。"),
            Awaf.Core.Loc.T("- `awaf_list_archive`：只读列出 ZIP / TAR / GZ 压缩包条目。"),
            "",
            Awaf.Core.Loc.T("使用原则："),
            Awaf.Core.Loc.T("- 仅调用当前会话中已启用且可用的 Awaf 工具；写入类工具仅在工具可用且用户明确要求时使用。"),
            Awaf.Core.Loc.T("- 不要绕过 Awaf 的只读策略或权限限制；工具不可用时再回退到常规命令。"),
            Awaf.Core.Loc.T("- 引用结果时给出完整路径；引用文本内容时附带行号，并先搜索确认相关文件再读取。"),
            MarkdownEnd,
        ];
        return string.Join(newline, lines);
    }

    static string BuildSkillFrontmatter(string newline) => string.Join(newline,
        "---",
        "name: awaf",
        Awaf.Core.Loc.T("description: 使用 Awaf MCP 在本机搜索、浏览和读取文件（文件名搜索、全文搜索、目录列表、文件信息与文本读取）。"),
        "---");

    static string BuildCursorFrontmatter(string newline) => string.Join(newline,
        "---",
        Awaf.Core.Loc.T("description: Awaf MCP 文件检索与读取指南"),
        "alwaysApply: true",
        "---");

    static string AppendManagedBlock(string existing, string block, string newline)
    {
        if (existing.Trim().Length == 0) return block + newline;
        string trimmed = existing.TrimEnd('\r', '\n');
        return trimmed + newline + newline + block + newline;
    }

    static string NormalizeNewlines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    static string DetectNewline(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    // ---- Shared helpers -------------------------------------------------------------------------------

    static JsonObject BuildJsonMcpEntry(string executablePath) => new()
    {
        ["command"] = executablePath,
        ["args"] = new JsonArray(McpArgument),
    };

    bool IsMcpEntryCurrent(JsonObject entry)
    {
        if (!entry.TryGetPropertyValue("command", out JsonNode? commandNode) || commandNode is not JsonValue commandValue ||
            !commandValue.TryGetValue(out string? command) || command is null)
            return false;
        if (!PathsEqual(command, ExecutablePath)) return false;
        if (!entry.TryGetPropertyValue("args", out JsonNode? argsNode) || argsNode is not JsonArray args) return false;
        if (args.Count != 1) return false;
        JsonNode? first = args[0];
        if (first is not JsonValue argValue || !argValue.TryGetValue(out string? arg) || arg is null) return false;
        return string.Equals(arg, McpArgument, StringComparison.Ordinal);
    }

    static bool PathsEqual(string left, string right) =>
        string.Equals(left, right, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    static string BuildJsonSnippet(string executablePath)
    {
        var root = new JsonObject
        {
            ["mcpServers"] = new JsonObject
            {
                [McpServerName] = BuildJsonMcpEntry(executablePath),
            },
        };
        return root.ToJsonString(s_jsonSnippetOptions);
    }

    static string[] SplitLines(string text)
    {
        if (text.Length == 0) return [];
        string normalized = NormalizeNewlines(text);
        string[] parts = normalized.Split('\n');
        int count = parts.Length;
        if (count > 0 && parts[^1].Length == 0) count--;
        string[] lines = new string[count];
        Array.Copy(parts, lines, count);
        return lines;
    }

    static void AtomicWrite(string path, string content)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        string temp = path + ".awaf-tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    static void AtomicWriteBytes(string path, byte[] content)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        string temp = path + ".awaf-tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, content);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    AgentAdapter RequireAdapter(string targetId) =>
        RequireAdapterOrNull(targetId) ?? throw new ArgumentException(Awaf.Core.Loc.T($"未知的 AI 工具：{targetId}"), nameof(targetId));

    AgentAdapter? RequireAdapterOrNull(string targetId)
    {
        if (string.IsNullOrWhiteSpace(targetId)) return null;
        foreach (var adapter in _adapters)
            if (string.Equals(adapter.Id, targetId, StringComparison.OrdinalIgnoreCase)) return adapter;
        return null;
    }

    static AgentIntegrationChangeKind ConfigPreviewAction(ConfigState state) => state switch
    {
        ConfigState.Missing => AgentIntegrationChangeKind.Create,
        ConfigState.Current => AgentIntegrationChangeKind.Keep,
        ConfigState.Outdated => AgentIntegrationChangeKind.Update,
        _ => AgentIntegrationChangeKind.Skip,
    };

    static AgentIntegrationChangeKind InstructionPreviewAction(InstructionState state, bool exists) => state switch
    {
        InstructionState.Missing => exists ? AgentIntegrationChangeKind.Update : AgentIntegrationChangeKind.Create,
        InstructionState.Current => AgentIntegrationChangeKind.Keep,
        InstructionState.Outdated => AgentIntegrationChangeKind.Update,
        _ => AgentIntegrationChangeKind.Skip,
    };

    AgentIntegrationResult Failure(string message, string targetId) =>
        new(false, message, targetId, [], null, GetTargets());

    // ---- Internal state types -------------------------------------------------------------------------

    enum BlockLookup { None, Found, Malformed }
    enum ConfigState { Missing, Current, Outdated, Invalid }
    enum InstructionState { Missing, Current, Outdated, UnmanagedConflict, Invalid }
    enum AgentConfigFormat { Json, Toml }
    enum AgentInstructionFormat { SkillFile, MarkdownBlock, CursorRule }

    sealed class AgentIntegrationException(string message) : Exception(message);

    sealed record ConfigDiagnostics(
        bool Exists,
        bool Parseable,
        bool EntryPresent,
        bool MatchesExecutable,
        bool MatchesArgs,
        string? StaleExecutablePath,
        string Detail);

    sealed record InstructionDiagnostics(
        bool Exists,
        bool BlockPresent,
        bool BlockIntact,
        bool UnmanagedConflict,
        bool Malformed,
        string Detail);

    sealed record RestoreEntry(
        string TargetId,
        string Role,
        string OriginalPath,
        string BackupFilePath,
        string BackupDirectory,
        DateTimeOffset CreatedAt);

    sealed class AgentIntegrationOperation(string backupRoot)
    {
        readonly List<(string OriginalPath, string BackupFile)> _entries = [];
        readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
        public string? BackupDirectory { get; private set; }

        public void BackupFile(string targetId, string role, string path)
        {
            if (!File.Exists(path)) return;
            try
            {
                if (BackupDirectory is null)
                {
                    Directory.CreateDirectory(backupRoot);
                    string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
                    string dir = Path.Combine(backupRoot, stamp + "-" + Guid.NewGuid().ToString("N")[..8]);
                    Directory.CreateDirectory(dir);
                    BackupDirectory = dir;
                }
                string extension = Path.GetExtension(path);
                string baseName = SafeFileName(targetId + "-" + role);
                string name = baseName + extension;
                int suffix = 2;
                while (!_names.Add(name))
                {
                    name = baseName + "-" + suffix.ToString(CultureInfo.InvariantCulture) + extension;
                    suffix++;
                }
                string destination = Path.Combine(BackupDirectory, name);
                File.Copy(path, destination, overwrite: false);
                _entries.Add((path, name));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                throw new AgentIntegrationException(Awaf.Core.Loc.T("备份现有配置失败，已取消写入：") + ex.Message);
            }
        }

        public void WriteManifest()
        {
            if (BackupDirectory is null || _entries.Count == 0) return;
            try
            {
                var files = new JsonArray();
                foreach (var (originalPath, name) in _entries)
                {
                    files.Add((JsonNode)new JsonObject
                    {
                        ["originalPath"] = originalPath,
                        ["backupFile"] = name,
                    });
                }
                var manifest = new JsonObject
                {
                    ["createdAt"] = DateTime.Now.ToString("O", CultureInfo.InvariantCulture),
                    ["files"] = files,
                };
                File.WriteAllText(
                    Path.Combine(BackupDirectory, "manifest.json"),
                    manifest.ToJsonString(s_jsonSaveOptions),
                    new UTF8Encoding(false));
            }
            catch
            {
                // Backups themselves already exist; the manifest is best-effort metadata only.
            }
        }

        static string SafeFileName(string value)
        {
            var sb = new StringBuilder(value.Length);
            foreach (char c in value)
                sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-');
            return sb.Length == 0 ? "backup" : sb.ToString();
        }
    }

    abstract class AgentAdapter
    {
        public abstract string Id { get; }
        public abstract string DisplayName { get; }
        public abstract string Description { get; }
        public abstract string ConfigDirName { get; }
        public abstract string ConfigFileName { get; }
        public virtual bool ConfigInHome => false;
        public abstract string InstructionRelativePath { get; }
        public abstract AgentConfigFormat ConfigFormat { get; }
        public abstract AgentInstructionFormat InstructionFormat { get; }
        public abstract string InstructionRoleLabel { get; }

        public bool IsDetected(string home)
        {
            if (Directory.Exists(Path.Combine(home, ConfigDirName))) return true;
            return ConfigInHome && File.Exists(Path.Combine(home, ConfigFileName));
        }

        public string ConfigPath(string home) => ConfigInHome
            ? Path.Combine(home, ConfigFileName)
            : Path.Combine(home, ConfigDirName, ConfigFileName);

        public string InstructionPath(string home) =>
            Path.Combine(home, InstructionRelativePath.Replace('/', Path.DirectorySeparatorChar));

        public string ManualSnippet(string executablePath) => ConfigFormat == AgentConfigFormat.Toml
            ? BuildTomlSnippet(executablePath)
            : BuildJsonSnippet(executablePath);

        public (ConfigState State, string Detail) InspectConfig(AgentIntegrationService service)
        {
            string path = ConfigPath(service.HomeDirectory);
            return ConfigFormat == AgentConfigFormat.Toml
                ? service.InspectTomlConfig(path)
                : service.InspectJsonConfig(path);
        }

        public (InstructionState State, string Detail) InspectInstruction(AgentIntegrationService service)
        {
            string path = InstructionPath(service.HomeDirectory);
            if (!File.Exists(path)) return (InstructionState.Missing, "");
            string text;
            try { text = File.ReadAllText(path); }
            catch (Exception ex) { return (InstructionState.Invalid, Awaf.Core.Loc.T("无法读取文件：") + ex.Message); }
            string newline = DetectNewline(text);
            string expectedBlock = InstructionFormat == AgentInstructionFormat.SkillFile
                ? BuildSkillBlock(newline)
                : BuildInstructionBlock(newline);
            var lookup = LocateMarkdownBlock(text, out int start, out int endExclusive, out string error);
            if (lookup == BlockLookup.Malformed)
                return (InstructionState.Invalid, Awaf.Core.Loc.T("标记") + error);
            if (lookup == BlockLookup.None)
            {
                if (InstructionFormat == AgentInstructionFormat.SkillFile)
                    return (InstructionState.UnmanagedConflict, Awaf.Core.Loc.T($"已存在非 Awaf 托管的技能文件：{path}（不会覆盖）"));
                return (InstructionState.Missing, "");
            }
            string existing = text[start..endExclusive];
            return NormalizeNewlines(existing) == NormalizeNewlines(expectedBlock)
                ? (InstructionState.Current, "")
                : (InstructionState.Outdated, "");
        }
    }

    sealed class ClaudeCodeAdapter : AgentAdapter
    {
        public override string Id => "claude-code";
        public override string DisplayName => "Claude Code";
        public override string Description => Awaf.Core.Loc.T("写入 ~/.claude.json 的 mcpServers.awaf，并安装 Awaf Skill 到 ~/.claude/skills/awaf/SKILL.md。");
        public override string ConfigDirName => ".claude";
        public override string ConfigFileName => ".claude.json";
        public override bool ConfigInHome => true;
        public override string InstructionRelativePath => ".claude/skills/awaf/SKILL.md";
        public override AgentConfigFormat ConfigFormat => AgentConfigFormat.Json;
        public override AgentInstructionFormat InstructionFormat => AgentInstructionFormat.SkillFile;
        public override string InstructionRoleLabel => "Awaf Skill";
    }

    sealed class CodexAdapter : AgentAdapter
    {
        public override string Id => "codex";
        public override string DisplayName => "Codex CLI";
        public override string Description => Awaf.Core.Loc.T("在 ~/.codex/config.toml 写入托管的 [mcp_servers.awaf] 段，并在 ~/.codex/AGENTS.md 追加 Awaf 指令块。");
        public override string ConfigDirName => ".codex";
        public override string ConfigFileName => "config.toml";
        public override string InstructionRelativePath => ".codex/AGENTS.md";
        public override AgentConfigFormat ConfigFormat => AgentConfigFormat.Toml;
        public override AgentInstructionFormat InstructionFormat => AgentInstructionFormat.MarkdownBlock;
        public override string InstructionRoleLabel => Awaf.Core.Loc.T("Awaf 指令");
    }

    sealed class CursorAdapter : AgentAdapter
    {
        public override string Id => "cursor";
        public override string DisplayName => "Cursor";
        public override string Description => Awaf.Core.Loc.T("在 ~/.cursor/mcp.json 写入 mcpServers.awaf，并创建规则 ~/.cursor/rules/awaf.mdc。");
        public override string ConfigDirName => ".cursor";
        public override string ConfigFileName => "mcp.json";
        public override string InstructionRelativePath => ".cursor/rules/awaf.mdc";
        public override AgentConfigFormat ConfigFormat => AgentConfigFormat.Json;
        public override AgentInstructionFormat InstructionFormat => AgentInstructionFormat.CursorRule;
        public override string InstructionRoleLabel => Awaf.Core.Loc.T("Awaf 规则");
    }

    sealed class GeminiAdapter : AgentAdapter
    {
        public override string Id => "gemini";
        public override string DisplayName => "Gemini CLI";
        public override string Description => Awaf.Core.Loc.T("在 ~/.gemini/settings.json 写入 mcpServers.awaf，并在 ~/.gemini/GEMINI.md 追加 Awaf 指令块。");
        public override string ConfigDirName => ".gemini";
        public override string ConfigFileName => "settings.json";
        public override string InstructionRelativePath => ".gemini/GEMINI.md";
        public override AgentConfigFormat ConfigFormat => AgentConfigFormat.Json;
        public override AgentInstructionFormat InstructionFormat => AgentInstructionFormat.MarkdownBlock;
        public override string InstructionRoleLabel => Awaf.Core.Loc.T("Awaf 指令");
    }
}
