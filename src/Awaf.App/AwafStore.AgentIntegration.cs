using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    readonly AgentIntegrationService _agentIntegration;
    IReadOnlyList<AgentIntegrationTarget>? _agentIntegrationTargets;
    readonly Dictionary<string, AgentIntegrationDiagnosis?> _agentIntegrationDiagnoses = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, IReadOnlyList<AgentIntegrationBackup>> _agentIntegrationBackups = new(StringComparer.OrdinalIgnoreCase);
    AgentBrokerHealth? _agentBrokerHealth;

    /// <summary>Bumps whenever the cached AI integration target snapshot is refreshed or changed.</summary>
    public State<int> AgentIntegrationVersion { get; } = new(0);

    /// <summary>Bumps whenever cached doctor diagnoses/backups are refreshed or invalidated.</summary>
    public State<int> AgentIntegrationDoctorVersion { get; } = new(0);

    /// <summary>Bumps whenever the cached resident broker health snapshot is refreshed.</summary>
    public State<int> AgentBrokerHealthVersion { get; } = new(0);

    public IReadOnlyList<AgentIntegrationTarget> GetAgentIntegrationTargets()
    {
        var cached = _agentIntegrationTargets;
        if (cached is not null) return cached;
        var targets = _agentIntegration.GetTargets();
        _agentIntegrationTargets = targets;
        return targets;
    }

    public void RefreshAgentIntegrations()
    {
        _agentIntegrationTargets = _agentIntegration.GetTargets();
        InvalidateAgentIntegrationDoctorCaches();
        AgentIntegrationVersion.Value++;
        AgentIntegrationDoctorVersion.Value++;
    }

    /// <summary>Returns the cached doctor diagnosis for a target (computed lazily once per refresh/version).</summary>
    public AgentIntegrationDiagnosis? GetAgentIntegrationDiagnosis(string targetId)
    {
        if (_disposed) return null;
        if (_agentIntegrationDiagnoses.TryGetValue(targetId, out var cached)) return cached;
        AgentIntegrationDiagnosis? diagnosis;
        try
        {
            diagnosis = _agentIntegration.Diagnose(targetId);
        }
        catch (Exception ex)
        {
            AppPaths.Log("agent-integration", ex);
            diagnosis = null;
        }
        _agentIntegrationDiagnoses[targetId] = diagnosis;
        return diagnosis;
    }

    /// <summary>Returns cached integration backups for a target, newest first.</summary>
    public IReadOnlyList<AgentIntegrationBackup> GetAgentIntegrationBackups(string targetId)
    {
        if (_disposed) return [];
        if (_agentIntegrationBackups.TryGetValue(targetId, out var cached)) return cached;
        IReadOnlyList<AgentIntegrationBackup> backups;
        try
        {
            backups = _agentIntegration.ListBackups(targetId);
        }
        catch (Exception ex)
        {
            AppPaths.Log("agent-integration", ex);
            backups = [];
        }
        _agentIntegrationBackups[targetId] = backups;
        return backups;
    }

    /// <summary>Re-runs diagnostics for one target (no writes) and publishes a notice.</summary>
    public AgentIntegrationDiagnosis? DiagnoseAgentIntegration(string targetId)
    {
        if (_disposed) return null;
        try
        {
            _agentIntegrationTargets = _agentIntegration.GetTargets();
            InvalidateAgentIntegrationDoctorCaches();
            var diagnosis = _agentIntegration.Diagnose(targetId);
            _agentIntegrationDiagnoses[targetId] = diagnosis;
            AgentIntegrationVersion.Value++;
            AgentIntegrationDoctorVersion.Value++;
            if (diagnosis is null)
                Notify(Awaf.Core.Loc.T($"未知的 AI 工具：{targetId}。"), NoticeKind.Warning);
            else
                Notify(Awaf.Core.Loc.T($"{diagnosis.DisplayName} 诊断：{diagnosis.Summary} {diagnosis.ActionMessage}"),
                    diagnosis.IsHealthy ? NoticeKind.Success : NoticeKind.Warning);
            return diagnosis;
        }
        catch (Exception ex)
        {
            AppPaths.Log("agent-integration", ex);
            RefreshAgentIntegrations();
            Notify(Awaf.Core.Loc.T("诊断 AI 集成失败：") + ex.Message, NoticeKind.Warning);
            return null;
        }
    }

    /// <summary>Repairs managed integration config for a target (backup-first, verified by read-back).</summary>
    public bool RepairAgentIntegration(string targetId)
    {
        if (_disposed) return false;
        try
        {
            var result = _agentIntegration.Repair(targetId);
            _agentIntegrationTargets = result.Targets;
            InvalidateAgentIntegrationDoctorCaches();
            if (result.TargetId is not null)
                _agentIntegrationDiagnoses[result.TargetId] = result.Diagnosis;
            AgentIntegrationVersion.Value++;
            AgentIntegrationDoctorVersion.Value++;
            string message = result.Success
                ? $"{result.Message} {result.VerificationMessage}"
                : result.Message;
            Notify(message, result.Success ? NoticeKind.Success : NoticeKind.Warning);
            return result.Success;
        }
        catch (Exception ex)
        {
            AppPaths.Log("agent-integration", ex);
            RefreshAgentIntegrations();
            Notify(Awaf.Core.Loc.T("修复 AI 集成失败：") + ex.Message, NoticeKind.Warning);
            return false;
        }
    }

    /// <summary>Restores a validated integration backup file/directory with a pre-restore safety backup.</summary>
    public bool RestoreAgentIntegrationBackup(string backupPath)
    {
        if (_disposed) return false;
        try
        {
            var result = _agentIntegration.RestoreBackup(backupPath);
            _agentIntegrationTargets = result.Targets;
            InvalidateAgentIntegrationDoctorCaches();
            if (result.TargetId is not null && result.Diagnosis is not null)
                _agentIntegrationDiagnoses[result.TargetId] = result.Diagnosis;
            AgentIntegrationVersion.Value++;
            AgentIntegrationDoctorVersion.Value++;
            Notify(result.Message, result.Success ? NoticeKind.Success : NoticeKind.Warning);
            return result.Success;
        }
        catch (Exception ex)
        {
            AppPaths.Log("agent-integration", ex);
            RefreshAgentIntegrations();
            Notify(Awaf.Core.Loc.T("恢复 AI 集成备份失败：") + ex.Message, NoticeKind.Warning);
            return false;
        }
    }

    /// <summary>Returns cached resident broker health (lock-file based, no pipe traffic, no spawning).</summary>
    public AgentBrokerHealth GetAgentBrokerHealth()
    {
        if (_disposed)
            return new AgentBrokerHealth(AgentBrokerHealthState.Unknown, false, false, "", "", null, null, Awaf.Core.Loc.T("无法检测常驻 Agent Broker 状态。"));
        return _agentBrokerHealth ??= AgentBroker.GetHealth();
    }

    /// <summary>Refreshes the broker health snapshot and optionally publishes a notice.</summary>
    public AgentBrokerHealth RefreshAgentBrokerHealth(bool notify = true)
    {
        if (_disposed) return GetAgentBrokerHealth();
        var health = AgentBroker.GetHealth();
        _agentBrokerHealth = health;
        AgentBrokerHealthVersion.Value++;
        if (notify)
            Notify(Awaf.Core.Loc.T($"常驻 Agent Broker 状态：{health.StatusText}。{health.Message}"), NoticeKind.Info);
        return health;
    }

    public bool ApplyAgentIntegration(string targetId)
    {
        if (_disposed) return false;
        try
        {
            var result = _agentIntegration.Apply(targetId);
            PublishAgentIntegrationResult(result);
            return result.Success;
        }
        catch (Exception ex)
        {
            AppPaths.Log("agent-integration", ex);
            RefreshAgentIntegrations();
            Notify(Awaf.Core.Loc.T("应用 AI 集成失败：") + ex.Message, NoticeKind.Warning);
            return false;
        }
    }

    public int ApplyAllDetectedAgentIntegrations()
    {
        if (_disposed) return 0;
        try
        {
            var result = _agentIntegration.ApplyAllDetected();
            PublishAgentIntegrationResult(result);
            if (!result.Success) return 0;
            int applied = 0;
            foreach (var target in result.Targets)
                if (target.Detected) applied++;
            return applied;
        }
        catch (Exception ex)
        {
            AppPaths.Log("agent-integration", ex);
            RefreshAgentIntegrations();
            Notify(Awaf.Core.Loc.T("应用全部 AI 集成失败：") + ex.Message, NoticeKind.Warning);
            return 0;
        }
    }

    public bool RemoveAgentIntegration(string targetId)
    {
        if (_disposed) return false;
        try
        {
            var result = _agentIntegration.Remove(targetId);
            PublishAgentIntegrationResult(result);
            return result.Success;
        }
        catch (Exception ex)
        {
            AppPaths.Log("agent-integration", ex);
            RefreshAgentIntegrations();
            Notify(Awaf.Core.Loc.T("移除 AI 集成失败：") + ex.Message, NoticeKind.Warning);
            return false;
        }
    }

    void PublishAgentIntegrationResult(AgentIntegrationResult result)
    {
        _agentIntegrationTargets = result.Targets;
        InvalidateAgentIntegrationDoctorCaches();
        AgentIntegrationVersion.Value++;
        AgentIntegrationDoctorVersion.Value++;
        Notify(result.Message, result.Success ? NoticeKind.Success : NoticeKind.Warning);
    }

    void InvalidateAgentIntegrationDoctorCaches()
    {
        _agentIntegrationDiagnoses.Clear();
        _agentIntegrationBackups.Clear();
    }

    /// <summary>
    /// Headless/test stores that do not explicitly inject a service get a private non-existent home and backup root,
    /// so reads and writes never touch the real user's config directories.
    /// </summary>
    static AgentIntegrationService CreateIsolatedAgentIntegrationService()
    {
        string root = Path.Combine(Path.GetTempPath(), "awaf-headless-agent-" + Guid.NewGuid().ToString("N"));
        return new AgentIntegrationService(
            Path.Combine(root, "home"),
            Path.Combine(root, "Awaf.exe"),
            Path.Combine(root, "backups"));
    }
}
