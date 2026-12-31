using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Local UI state and commands for the MCP high-risk approval queue. Approval is intentionally available only
/// inside the Awaf desktop UI; MCP sessions can enqueue requests but have no approval tool.
/// </summary>
public sealed partial class AwafStore
{
    readonly List<AgentApprovalRequest> _pendingAgentApprovals = [];
    string _agentApprovalPath = AppPaths.AgentApprovalsFile;
    string _agentLedgerPath = AppPaths.AgentLedgerFile;
    AgentApprovalService? _agentApprovalService;

    /// <summary>Bumps whenever the pending approval list, error or expired counter changes.</summary>
    public State<int> AgentApprovalVersion { get; } = new(0);

    /// <summary>Non-empty when the approval queue file cannot be read or written.</summary>
    public State<string> AgentApprovalError { get; } = new("");

    /// <summary>Number of expired approval records pruned during the last refresh.</summary>
    public State<int> AgentApprovalExpiredCount { get; } = new(0);

    public IReadOnlyList<AgentApprovalRequest> PendingAgentApprovals => _pendingAgentApprovals;
    public string AgentApprovalFilePath => _agentApprovalPath;
    public string AgentLedgerFilePath => _agentLedgerPath;

    void ConfigureAgentApprovals(string? approvalPath, string? ledgerPath, bool isolated)
    {
        string? effectiveApproval = (approvalPath ?? "").Trim();
        if (effectiveApproval.Length == 0)
        {
            if (isolated)
            {
                if (!string.IsNullOrWhiteSpace(_settingsPath) && !string.Equals(_settingsPath, AppPaths.SettingsFile, StringComparison.OrdinalIgnoreCase))
                {
                    string? settingsDir = Path.GetDirectoryName(_settingsPath);
                    if (!string.IsNullOrEmpty(settingsDir))
                        effectiveApproval = Path.Combine(settingsDir, "agent", "approvals.json");
                }
                if (string.IsNullOrEmpty(effectiveApproval))
                    effectiveApproval = Path.Combine(Path.GetTempPath(), "awaf-agent-isolated", Guid.NewGuid().ToString("N"), "approvals.json");
            }
            else
            {
                effectiveApproval = AppPaths.AgentApprovalsFile;
            }
        }
        try
        {
            effectiveApproval = effectiveApproval.IndexOf('\0') >= 0 ? effectiveApproval : Path.GetFullPath(effectiveApproval);
        }
        catch
        {
            // Keep the raw path; the service reports a readable error when it cannot open the file.
        }
        _agentApprovalPath = effectiveApproval!;

        string? effectiveLedger = (ledgerPath ?? "").Trim();
        if (effectiveLedger.Length == 0)
        {
            if (!string.IsNullOrWhiteSpace(approvalPath) || isolated)
            {
                string? approvalDir = Path.GetDirectoryName(_agentApprovalPath);
                if (!string.IsNullOrEmpty(approvalDir))
                    effectiveLedger = Path.Combine(approvalDir, "ledger.jsonl");
            }
            if (string.IsNullOrEmpty(effectiveLedger))
                effectiveLedger = isolated
                    ? Path.Combine(Path.GetTempPath(), "awaf-agent-isolated", Guid.NewGuid().ToString("N"), "ledger.jsonl")
                    : AppPaths.AgentLedgerFile;
        }
        try
        {
            effectiveLedger = effectiveLedger.IndexOf('\0') >= 0 ? effectiveLedger : Path.GetFullPath(effectiveLedger);
        }
        catch
        {
            // Keep the raw path; audit appends are best effort.
        }
        _agentLedgerPath = effectiveLedger!;
        _agentApprovalService = new AgentApprovalService(_agentApprovalPath);
    }

    void LoadAgentApprovals() => RefreshAgentApprovals();

    /// <summary>Reloads pending approvals from disk (pruning expired records) and updates reactive UI state.</summary>
    public void RefreshAgentApprovals()
    {
        if (_agentApprovalService is null) ConfigureAgentApprovals(null, null, isolated: true);
        AgentApprovalSnapshot snapshot = _agentApprovalService!.Inspect();
        _pendingAgentApprovals.Clear();
        _pendingAgentApprovals.AddRange(snapshot.Pending);
        AgentApprovalError.Value = snapshot.Error ?? "";
        AgentApprovalExpiredCount.Value = snapshot.ExpiredCount;
        AgentApprovalVersion.Value++;
    }

    /// <summary>Approves one pending operation locally, revalidating current policy before execution.</summary>
    public AgentApprovalDecision ApproveAgentApproval(string? id)
    {
        if (_agentApprovalService is null) ConfigureAgentApprovals(null, null, isolated: true);
        AgentApprovalDecision decision = _agentApprovalService!.Approve(id, CreateAgentApprovalMcpOptions());
        RefreshAgentApprovals();
        if (decision.Succeeded)
            Notify(decision.Message, NoticeKind.Success);
        else if (decision.Outcome is AgentApprovalOutcome.NotFound or AgentApprovalOutcome.Expired)
            Notify(decision.Message, NoticeKind.Warning);
        else
            Notify(Awaf.Core.Loc.T("审批执行失败：") + (decision.Error ?? decision.Message), NoticeKind.Error);
        return decision;
    }

    public AgentApprovalDecision ApproveAgentApprovalAt(int index)
    {
        if (index < 0 || index >= _pendingAgentApprovals.Count)
            return new AgentApprovalDecision { Outcome = AgentApprovalOutcome.NotFound, Message = Awaf.Core.Loc.T("未找到待审批操作（可能已被处理）。") };
        string id = _pendingAgentApprovals[index].Id;
        return ApproveAgentApproval(id);
    }

    /// <summary>Rejects one pending operation locally without executing it.</summary>
    public AgentApprovalDecision RejectAgentApproval(string? id)
    {
        if (_agentApprovalService is null) ConfigureAgentApprovals(null, null, isolated: true);
        AgentApprovalDecision decision = _agentApprovalService!.Reject(id);
        RefreshAgentApprovals();
        if (decision.Outcome == AgentApprovalOutcome.Rejected)
            Notify(decision.Message, NoticeKind.Info);
        else if (decision.Outcome is AgentApprovalOutcome.NotFound or AgentApprovalOutcome.Expired)
            Notify(decision.Message, NoticeKind.Warning);
        else
            Notify(Awaf.Core.Loc.T("拒绝审批失败：") + (decision.Error ?? decision.Message), NoticeKind.Error);
        return decision;
    }

    public AgentApprovalDecision RejectAgentApprovalAt(int index)
    {
        if (index < 0 || index >= _pendingAgentApprovals.Count)
            return new AgentApprovalDecision { Outcome = AgentApprovalOutcome.NotFound, Message = Awaf.Core.Loc.T("未找到待审批操作（可能已被处理）。") };
        string id = _pendingAgentApprovals[index].Id;
        return RejectAgentApproval(id);
    }

    McpServerOptions CreateAgentApprovalMcpOptions() => new()
    {
        AllowWrite = _mcpAllowWrite,
        AllowedRoots = [.. _mcpAllowedRoots],
        AllowPermanentDelete = _mcpAllowPermanentDelete,
        RequireApproval = _mcpRequireApproval,
        ApprovalPath = _agentApprovalPath,
        ClientPolicies = [.. _mcpClientPolicies.Select(rule => rule.Copy())],
        AuditEnabled = _mcpAuditEnabled,
        LedgerPath = _agentLedgerPath,
    };
}
