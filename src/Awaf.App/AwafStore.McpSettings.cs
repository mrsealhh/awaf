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
    bool _mcpAllowWrite;
    bool _mcpAllowPermanentDelete;
    bool _mcpAuditEnabled = true;
    string _mcpRootDraft = "";

    /// <summary>Bumps whenever any persisted MCP permission/audit setting or allowed root changes.</summary>
    public State<int> McpSettingsVersion { get; } = new(0);

    /// <summary>Bumps when the allowed-root input draft or its inline error changes.</summary>
    public State<int> McpRootDraftVersion { get; } = new(0);

    /// <summary>Inline validation error for the allowed-root input; empty when there is no error.</summary>
    public State<string> McpRootError { get; } = new("");

    public bool McpAllowWrite => _mcpAllowWrite;
    public bool McpAllowPermanentDelete => _mcpAllowPermanentDelete;
    public bool McpAuditEnabled => _mcpAuditEnabled;
    public IReadOnlyList<string> McpAllowedRoots => _mcpAllowedRoots;
    public string McpRootInput => _mcpRootDraft;

    void ApplyMcpSettings(AwafSettings settings)
    {
        _mcpAllowWrite = settings.McpAllowWrite;
        _mcpAllowPermanentDelete = settings.McpAllowPermanentDelete;
        _mcpAuditEnabled = settings.McpAuditEnabled;
        _mcpAllowedRoots.Clear();
        _mcpAllowedRoots.AddRange(AwafSettings.NormalizeMcpAllowedRoots(settings.McpAllowedRoots));
        _mcpRootDraft = "";
        McpRootError.Value = "";
    }

    void WriteMcpSettings(AwafSettings settings)
    {
        settings.McpAllowWrite = _mcpAllowWrite;
        settings.McpAllowedRoots = [.. _mcpAllowedRoots];
        settings.McpAllowPermanentDelete = _mcpAllowPermanentDelete;
        settings.McpAuditEnabled = _mcpAuditEnabled;
    }

    public void SetMcpAllowWrite(bool allowWrite)
    {
        if (_mcpAllowWrite == allowWrite) return;
        _mcpAllowWrite = allowWrite;
        McpSettingsVersion.Value++;
        Persist();
        Notify(
            allowWrite
                ? "已允许 AI 写入文件；新启动的 MCP 会话生效，已运行会话需重启客户端。"
                : "已关闭 AI 写入文件，新启动的 MCP 会话恢复只读。",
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
                ? "已允许永久删除；awaf_delete 仍需 confirm=true，且需同时开启 AI 写入。"
                : "已关闭永久删除，awaf_delete 默认移到回收站。",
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
                ? "已开启 AI 调用审计，仅记录调用元数据到本地 ledger.jsonl。"
                : "已关闭 AI 调用审计。",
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
        if (text.Length == 0) return FailMcpRoot("请输入目录路径。", out error);
        if (LooksLikeVirtualMcpRoot(text))
            return FailMcpRoot("不支持虚拟路径、压缩包内部路径或资源库路径，请输入本地文件夹完整路径。", out error);
        if (!Path.IsPathFullyQualified(text))
            return FailMcpRoot("请输入完整路径（例如 D:\\Work）。", out error);
        if (!PathUtil.TryNormalize(text, null, out string normalized, out string formatError))
            return FailMcpRoot(formatError, out error);
        if (!Directory.Exists(normalized))
            return FailMcpRoot("文件夹不存在：" + normalized, out error);
        if (_mcpAllowedRoots.Any(root => string.Equals(root, normalized, StringComparison.OrdinalIgnoreCase)))
            return FailMcpRoot("该目录已在允许写入的根目录列表中。", out error);
        if (_mcpAllowedRoots.Count >= AwafSettings.MaxMcpAllowedRoots)
            return FailMcpRoot($"最多添加 {AwafSettings.MaxMcpAllowedRoots} 个允许写入的根目录。", out error);

        _mcpAllowedRoots.Add(normalized);
        error = "";
        McpRootError.Value = "";
        _mcpRootDraft = "";
        McpRootDraftVersion.Value++;
        McpSettingsVersion.Value++;
        Persist();
        Notify($"已添加允许 AI 写入的根目录：{normalized}", NoticeKind.Success);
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
        Notify($"已移除允许 AI 写入的根目录：{removed}", NoticeKind.Info);
        return true;
    }

    public void ClearMcpAllowedRoots()
    {
        if (_mcpAllowedRoots.Count == 0) return;
        _mcpAllowedRoots.Clear();
        McpRootError.Value = "";
        McpSettingsVersion.Value++;
        Persist();
        Notify("已清空允许写入的根目录；新启动的 MCP 会话将允许写入任意非受保护本地路径。", NoticeKind.Info);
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
