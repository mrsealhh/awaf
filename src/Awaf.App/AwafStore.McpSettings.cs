using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// MCP permission and audit settings persisted with the rest of the app settings and edited from the
/// "AI 集成与 MCP" settings section. Program.cs re-reads settings.json on every `--mcp` launch, so changes
/// affect newly started MCP sessions; already running clients must be restarted.
/// </summary>
public sealed partial class AwafStore
{
    readonly List<string> _mcpAllowedRoots = [];
    readonly List<McpClientPolicy> _mcpClientPolicies = [];
    bool _mcpAllowWrite;
    bool _mcpAllowPermanentDelete;
    bool _mcpRequireApproval;
    bool _mcpAuditEnabled = true;
    string _mcpRootDraft = "";
    string _mcpClientDraft = "";
    string _mcpClientRootsDraft = "";
    bool _mcpClientAllowWriteDraft;
    bool _mcpClientAllowPermanentDeleteDraft;

    /// <summary>Bumps whenever any persisted MCP permission/audit setting or allowed root changes.</summary>
    public State<int> McpSettingsVersion { get; } = new(0);

    /// <summary>Bumps when the allowed-root input draft or its inline error changes.</summary>
    public State<int> McpRootDraftVersion { get; } = new(0);

    /// <summary>Inline validation error for the allowed-root input; empty when there is no error.</summary>
    public State<string> McpRootError { get; } = new("");

    /// <summary>Bumps when any per-client rule draft field or its inline error changes.</summary>
    public State<int> McpClientDraftVersion { get; } = new(0);

    /// <summary>Inline validation error for the per-client rule form; empty when there is no error.</summary>
    public State<string> McpClientError { get; } = new("");

    public bool McpAllowWrite => _mcpAllowWrite;
    public bool McpAllowPermanentDelete => _mcpAllowPermanentDelete;
    public bool McpRequireApproval => _mcpRequireApproval;
    public bool McpAuditEnabled => _mcpAuditEnabled;
    public IReadOnlyList<string> McpAllowedRoots => _mcpAllowedRoots;
    public string McpRootInput => _mcpRootDraft;
    public IReadOnlyList<McpClientPolicy> McpClientPolicies => _mcpClientPolicies;
    public string McpClientInput => _mcpClientDraft;
    public string McpClientRootsInput => _mcpClientRootsDraft;
    public bool McpClientAllowWriteDraft => _mcpClientAllowWriteDraft;
    public bool McpClientAllowPermanentDeleteDraft => _mcpClientAllowPermanentDeleteDraft;

    void ApplyMcpSettings(AwafSettings settings)
    {
        _mcpAllowWrite = settings.McpAllowWrite;
        _mcpAllowPermanentDelete = settings.McpAllowPermanentDelete;
        _mcpRequireApproval = settings.McpRequireApproval;
        _mcpAuditEnabled = settings.McpAuditEnabled;
        _mcpAllowedRoots.Clear();
        _mcpAllowedRoots.AddRange(AwafSettings.NormalizeMcpAllowedRoots(settings.McpAllowedRoots));
        _mcpRootDraft = "";
        McpRootError.Value = "";
        _mcpClientPolicies.Clear();
        _mcpClientPolicies.AddRange(AwafSettings.NormalizeMcpClientPolicies(settings.McpClientPolicies));
        _mcpClientDraft = "";
        _mcpClientRootsDraft = "";
        _mcpClientAllowWriteDraft = false;
        _mcpClientAllowPermanentDeleteDraft = false;
        McpClientError.Value = "";
    }

    void WriteMcpSettings(AwafSettings settings)
    {
        settings.McpAllowWrite = _mcpAllowWrite;
        settings.McpAllowedRoots = [.. _mcpAllowedRoots];
        settings.McpAllowPermanentDelete = _mcpAllowPermanentDelete;
        settings.McpRequireApproval = _mcpRequireApproval;
        settings.McpAuditEnabled = _mcpAuditEnabled;
        settings.McpClientPolicies = [.. _mcpClientPolicies.Select(rule => rule.Copy())];
    }

    public void SetMcpAllowWrite(bool allowWrite)
    {
        if (_mcpAllowWrite == allowWrite) return;
        _mcpAllowWrite = allowWrite;
        McpSettingsVersion.Value++;
        Persist();
        Notify(
            allowWrite
                ? Awaf.Core.Loc.T("已允许 AI 写入文件；新启动的 MCP 会话生效，已运行会话需重启客户端。")
                : Awaf.Core.Loc.T("已关闭 AI 写入文件，新启动的 MCP 会话恢复只读。"),
            NoticeKind.Info);
    }

    public void SetMcpAllowPermanentDelete(bool allowPermanentDelete)
    {
        if (_mcpAllowPermanentDelete == allowPermanentDelete) return;
        _mcpAllowPermanentDelete = allowPermanentDelete;
        McpSettingsVersion.Value++;
        Persist();
        Notify(
            allowPermanentDelete
                ? Awaf.Core.Loc.T("已允许永久删除；awaf_delete 仍需 confirm=true，且需同时开启 AI 写入。")
                : Awaf.Core.Loc.T("已关闭永久删除，awaf_delete 默认移到回收站。"),
            NoticeKind.Info);
    }

    public void SetMcpRequireApproval(bool requireApproval)
    {
        if (_mcpRequireApproval == requireApproval) return;
        _mcpRequireApproval = requireApproval;
        McpSettingsVersion.Value++;
        Persist();
        Notify(
            requireApproval
                ? Awaf.Core.Loc.T("已开启高风险操作人工审批；删除与覆盖复制/移动将进入本机待审批队列，新启动的 MCP 会话生效。")
                : Awaf.Core.Loc.T("已关闭高风险操作人工审批；新启动的 MCP 会话将直接执行删除与覆盖操作。"),
            NoticeKind.Info);
    }

    public void SetMcpAuditEnabled(bool enabled)
    {
        if (_mcpAuditEnabled == enabled) return;
        _mcpAuditEnabled = enabled;
        McpSettingsVersion.Value++;
        Persist();
        Notify(
            enabled
                ? Awaf.Core.Loc.T("已开启 AI 调用审计，仅记录调用元数据到本地 ledger.jsonl。")
                : Awaf.Core.Loc.T("已关闭 AI 调用审计。"),
            NoticeKind.Info);
    }

    public void SetMcpRootDraft(string? value)
    {
        string next = value ?? "";
        bool errorCleared = false;
        if (McpRootError.Value.Length > 0)
        {
            McpRootError.Value = "";
            errorCleared = true;
        }
        if (_mcpRootDraft == next && !errorCleared) return;
        _mcpRootDraft = next;
        McpRootDraftVersion.Value++;
    }

    /// <summary>
    /// Validates and adds an existing, fully-qualified local folder as an allowed write root.
    /// Empty roots mean "any non-protected local path"; once any root is present only paths under a root are writable.
    /// </summary>
    public bool TryAddMcpAllowedRoot(string? raw, out string error)
    {
        string text = (raw ?? "").Trim().Trim('"').Trim();
        if (text.Length == 0) return FailMcpRoot(Awaf.Core.Loc.T("请输入目录路径。"), out error);
        if (LooksLikeVirtualMcpRoot(text))
            return FailMcpRoot(Awaf.Core.Loc.T("不支持虚拟路径、压缩包内部路径或资源库路径，请输入本地文件夹完整路径。"), out error);
        if (!Path.IsPathFullyQualified(text))
            return FailMcpRoot(Awaf.Core.Loc.T("请输入完整路径（例如 D:\\Work）。"), out error);
        if (!PathUtil.TryNormalize(text, null, out string normalized, out string formatError))
            return FailMcpRoot(formatError, out error);
        if (!Directory.Exists(normalized))
            return FailMcpRoot(Awaf.Core.Loc.T("文件夹不存在：") + normalized, out error);
        if (_mcpAllowedRoots.Any(root => string.Equals(root, normalized, StringComparison.OrdinalIgnoreCase)))
            return FailMcpRoot(Awaf.Core.Loc.T("该目录已在允许写入的根目录列表中。"), out error);
        if (_mcpAllowedRoots.Count >= AwafSettings.MaxMcpAllowedRoots)
            return FailMcpRoot(Awaf.Core.Loc.T($"最多添加 {AwafSettings.MaxMcpAllowedRoots} 个允许写入的根目录。"), out error);

        _mcpAllowedRoots.Add(normalized);
        error = "";
        McpRootError.Value = "";
        _mcpRootDraft = "";
        McpRootDraftVersion.Value++;
        McpSettingsVersion.Value++;
        Persist();
        Notify(Awaf.Core.Loc.T($"已添加允许 AI 写入的根目录：{normalized}"), NoticeKind.Success);
        return true;
    }

    public bool RemoveMcpAllowedRootAt(int index)
    {
        if (index < 0 || index >= _mcpAllowedRoots.Count) return false;
        string removed = _mcpAllowedRoots[index];
        _mcpAllowedRoots.RemoveAt(index);
        McpRootError.Value = "";
        McpSettingsVersion.Value++;
        Persist();
        Notify(Awaf.Core.Loc.T($"已移除允许 AI 写入的根目录：{removed}"), NoticeKind.Info);
        return true;
    }

    public void ClearMcpAllowedRoots()
    {
        if (_mcpAllowedRoots.Count == 0) return;
        _mcpAllowedRoots.Clear();
        McpRootError.Value = "";
        McpSettingsVersion.Value++;
        Persist();
        Notify(Awaf.Core.Loc.T("已清空允许写入的根目录；新启动的 MCP 会话将允许写入任意非受保护本地路径。"), NoticeKind.Info);
    }

    public void SetMcpClientDraft(string? value) => UpdateMcpClientDraft(_mcpClientDraft == (value ?? ""), () => _mcpClientDraft = value ?? "");

    public void SetMcpClientRootsDraft(string? value) => UpdateMcpClientDraft(_mcpClientRootsDraft == (value ?? ""), () => _mcpClientRootsDraft = value ?? "");

    public void SetMcpClientAllowWriteDraft(bool allowWrite)
    {
        UpdateMcpClientDraft(_mcpClientAllowWriteDraft == allowWrite, () => _mcpClientAllowWriteDraft = allowWrite);
    }

    public void SetMcpClientAllowPermanentDeleteDraft(bool allowPermanentDelete)
    {
        UpdateMcpClientDraft(_mcpClientAllowPermanentDeleteDraft == allowPermanentDelete, () => _mcpClientAllowPermanentDeleteDraft = allowPermanentDelete);
    }

    void UpdateMcpClientDraft(bool unchanged, Action apply)
    {
        bool errorCleared = false;
        if (McpClientError.Value.Length > 0)
        {
            McpClientError.Value = "";
            errorCleared = true;
        }
        if (unchanged && !errorCleared) return;
        apply();
        McpClientDraftVersion.Value++;
    }

    /// <summary>
    /// Validates and adds a per-client permission rule. A blank pattern is rejected; patterns are trimmed,
    /// bounded to <see cref="AwafSettings.MaxMcpClientPatternLength"/> and unique case-insensitively.
    /// <paramref name="rootsText"/> is optional (newline/';' separated): when present every entry must be an
    /// existing fully-qualified local folder and at most <see cref="AwafSettings.MaxMcpAllowedRoots"/> are allowed.
    /// </summary>
    public bool TryAddMcpClientPolicy(string? pattern, bool allowWrite, bool allowPermanentDelete, string? rootsText, out string error)
    {
        string cleaned = (pattern ?? "").Trim();
        if (cleaned.Length == 0)
            return FailMcpClient(Awaf.Core.Loc.T("请输入 AI 客户端名称或通配符模式（例如 Codex、claude-code 或 *）。"), out error);
        if (cleaned.Length > AwafSettings.MaxMcpClientPatternLength)
            return FailMcpClient(Awaf.Core.Loc.T($"客户端名称模式过长（最多 {AwafSettings.MaxMcpClientPatternLength} 个字符）。"), out error);
        if (_mcpClientPolicies.Any(rule => string.Equals(rule.ClientPattern, cleaned, StringComparison.OrdinalIgnoreCase)))
            return FailMcpClient(Awaf.Core.Loc.T("已存在相同的客户端权限规则：") + cleaned, out error);
        if (_mcpClientPolicies.Count >= AwafSettings.MaxMcpClientPolicies)
            return FailMcpClient(Awaf.Core.Loc.T($"最多添加 {AwafSettings.MaxMcpClientPolicies} 条客户端权限规则。"), out error);

        var roots = new List<string>();
        var lines = (rootsText ?? "").Split([';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string candidate = rawLine.Trim().Trim('"').Trim();
            if (candidate.Length == 0) continue;
            if (LooksLikeVirtualMcpRoot(candidate))
                return FailMcpClient(Awaf.Core.Loc.T("不支持的虚拟路径、压缩包内部路径或资源库路径：") + candidate, out error);
            if (!Path.IsPathFullyQualified(candidate))
                return FailMcpClient(Awaf.Core.Loc.T("客户端允许目录必须是完整本地路径（例如 D:\\Work）：") + candidate, out error);
            if (!PathUtil.TryNormalize(candidate, null, out string normalized, out string formatError))
                return FailMcpClient(formatError, out error);
            if (!Directory.Exists(normalized))
                return FailMcpClient(Awaf.Core.Loc.T("客户端允许目录不存在：") + normalized, out error);
            if (!roots.Any(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)))
                roots.Add(normalized);
            if (roots.Count > AwafSettings.MaxMcpAllowedRoots)
                return FailMcpClient(Awaf.Core.Loc.T($"每条客户端规则最多 {AwafSettings.MaxMcpAllowedRoots} 个允许目录。"), out error);
        }

        var rule = new McpClientPolicy
        {
            ClientPattern = cleaned,
            AllowWrite = allowWrite,
            AllowPermanentDelete = allowPermanentDelete,
            AllowedRoots = roots,
        };
        _mcpClientPolicies.Add(rule);
        _mcpClientDraft = "";
        _mcpClientRootsDraft = "";
        _mcpClientAllowWriteDraft = false;
        _mcpClientAllowPermanentDeleteDraft = false;
        McpClientError.Value = "";
        McpClientDraftVersion.Value++;
        McpSettingsVersion.Value++;
        Persist();
        string summary = allowWrite
            ? allowPermanentDelete ? Awaf.Core.Loc.T("允许写入与永久删除") : Awaf.Core.Loc.T("允许写入")
            : Awaf.Core.Loc.T("只读");
        Notify(Awaf.Core.Loc.T($"已添加 AI 客户端权限规则：{cleaned}（{summary}）"), NoticeKind.Success);
        error = "";
        return true;
    }

    public bool RemoveMcpClientPolicyAt(int index)
    {
        if (index < 0 || index >= _mcpClientPolicies.Count) return false;
        string removed = _mcpClientPolicies[index].ClientPattern;
        _mcpClientPolicies.RemoveAt(index);
        McpClientError.Value = "";
        McpClientDraftVersion.Value++;
        McpSettingsVersion.Value++;
        Persist();
        Notify(Awaf.Core.Loc.T($"已移除 AI 客户端权限规则：{removed}"), NoticeKind.Info);
        return true;
    }

    public void ClearMcpClientPolicies()
    {
        if (_mcpClientPolicies.Count == 0) return;
        _mcpClientPolicies.Clear();
        McpClientError.Value = "";
        McpClientDraftVersion.Value++;
        McpSettingsVersion.Value++;
        Persist();
        Notify(Awaf.Core.Loc.T("已清空 AI 客户端权限规则；所有客户端沿用全局 MCP 设置。"), NoticeKind.Info);
    }

    bool FailMcpClient(string message, out string error)
    {
        error = message;
        McpClientError.Value = message;
        Notify(message, NoticeKind.Warning);
        return false;
    }

    bool FailMcpRoot(string message, out string error)
    {
        error = message;
        McpRootError.Value = message;
        Notify(message, NoticeKind.Warning);
        return false;
    }

    static bool LooksLikeVirtualMcpRoot(string text) =>
        text.StartsWith("awaf://", StringComparison.OrdinalIgnoreCase) ||
        text.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("::", StringComparison.Ordinal) ||
        Locations.IsArchive(text) ||
        Locations.IsLibrary(text) ||
        Locations.IsRecycle(text) ||
        Locations.IsHome(text);
}
