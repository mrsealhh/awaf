using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    readonly AgentIntegrationService _agentIntegration;
    IReadOnlyList<AgentIntegrationTarget>? _agentIntegrationTargets;

    /// <summary>Bumps whenever the cached AI integration target snapshot is refreshed or changed.</summary>
    public State<int> AgentIntegrationVersion { get; } = new(0);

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
        AgentIntegrationVersion.Value++;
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
            Notify("应用 AI 集成失败：" + ex.Message, NoticeKind.Warning);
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
            Notify("应用全部 AI 集成失败：" + ex.Message, NoticeKind.Warning);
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
            Notify("移除 AI 集成失败：" + ex.Message, NoticeKind.Warning);
            return false;
        }
    }

    void PublishAgentIntegrationResult(AgentIntegrationResult result)
    {
        _agentIntegrationTargets = result.Targets;
        AgentIntegrationVersion.Value++;
        Notify(result.Message, result.Success ? NoticeKind.Success : NoticeKind.Warning);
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
