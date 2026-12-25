using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class SettingsOverlay
{
    static Node BuildAgentIntegrationSection(AwafStore store)
    {
        _ = store.AgentIntegrationVersion.Value;
        _ = store.McpSettingsVersion.Value;
        _ = store.McpRootDraftVersion.Value;
        _ = store.McpRootError.Value;
        _ = store.McpClientDraftVersion.Value;
        _ = store.McpClientError.Value;
        _ = store.AgentApprovalVersion.Value;
        _ = store.AgentApprovalError.Value;
        _ = store.AgentApprovalExpiredCount.Value;
        var targets = store.GetAgentIntegrationTargets();
        bool anyDetected = false;
        foreach (var target in targets)
        {
            if (target.Detected) { anyDetected = true; break; }
        }

        var section = new Div
        {
            Id = "settings-agent-section",
            Class = (ClassValue)"set-section agent-section",
        };

        var applyAll = Ui.Button(
            "settings-agent-apply-all",
            "一键应用到已检测 AI",
            _ => store.ApplyAllDetectedAgentIntegrations(),
            "btn sm primary agent-apply-all",
            disabled: !anyDetected,
            tooltip: anyDetected ? "为所有已检测到的 AI 工具写入 Awaf MCP 配置与 Skill/指令（先备份现有文件）" : "未检测到可配置的 AI 工具");
        var refresh = Ui.IconTextButton(
            "settings-agent-refresh",
            UiIcons.Refresh,
            "刷新检测",
            _ => store.RefreshAgentIntegrations(),
            "btn sm",
            tooltip: "重新检测本机 AI 工具与配置状态",
            iconSize: "13px");

        var head = new Div
        {
            Class = (ClassValue)"set-section-head agent-section-head",
            Children =
            [
                new Text("AI 集成与 MCP") { Class = (ClassValue)"set-section-title" },
                new Text("AI INTEGRATION") { Class = (ClassValue)"set-section-tag" },
                new Div { Class = (ClassValue)"flex-spacer" },
                applyAll,
                refresh,
            ],
        };
        section.Children.Add(head);
        section.Children.Add(new Text("一键为本机 AI 编程工具写入 Awaf 本地只读 MCP（Awaf.exe --mcp）与 Awaf Skill/指令。仅修改 Awaf 托管的条目，保留其他设置；写入前会先备份到 AppData\\Roaming\\Awaf\\agent-backups，可随时移除。")
        {
            Class = (ClassValue)"set-desc agent-section-desc",
        });
        section.Children.Add(BuildMcpPolicyCard(store));

        foreach (var target in targets)
            section.Children.Add(BuildAgentCard(store, target));

        return section;
    }

    static Node BuildAgentCard(AwafStore store, AgentIntegrationTarget target)
    {
        string id = target.Id;
        string statusClass = target.Status switch
        {
            AgentIntegrationStatus.Configured => "is-configured",
            AgentIntegrationStatus.NotConfigured => "is-notconfigured",
            AgentIntegrationStatus.NeedsUpdate => "is-needsupdate",
            AgentIntegrationStatus.Error => "is-error",
            _ => "is-notinstalled",
        };
        string badgeText = target.Status switch
        {
            AgentIntegrationStatus.Configured => "已配置",
            AgentIntegrationStatus.NotConfigured => "未配置",
            AgentIntegrationStatus.NeedsUpdate => "需更新",
            AgentIntegrationStatus.Error => "需处理",
            _ => "未检测到",
        };

        var card = new Div
        {
            Id = "agent-row-" + id,
            Class = (ClassValue)("agent-card " + statusClass),
        };

        var head = new Div { Class = (ClassValue)"agent-card-head" };
        head.Children.Add(new Div
        {
            Class = (ClassValue)"agent-card-icon",
            Children = [Ui.Glyph(UiIcons.Command, "15px")],
        });
        head.Children.Add(new Div
        {
            Class = (ClassValue)"agent-card-title-wrap",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"agent-card-title-line",
                    Children =
                    [
                        new Text(target.DisplayName) { Id = "agent-name-" + id, Class = (ClassValue)"agent-card-title" },
                        new Text(badgeText) { Id = "agent-status-" + id, Class = (ClassValue)("agent-badge " + statusClass) },
                    ],
                },
                new Text(target.Description) { Class = (ClassValue)"agent-card-desc" },
            ],
        });
        head.Children.Add(new Div { Class = (ClassValue)"flex-spacer" });

        var actions = new Div { Class = (ClassValue)"agent-card-actions" };
        string applyTip = !target.Detected
            ? "未检测到该工具；可复制手动配置片段"
            : target.Status == AgentIntegrationStatus.NeedsUpdate
                ? "更新 Awaf MCP 配置与 Skill/指令（先备份现有文件）"
                : "写入 Awaf MCP 配置与 Skill/指令（先备份现有文件）";
        actions.Children.Add(Ui.Button(
            "agent-apply-" + id,
            "一键应用",
            _ => store.ApplyAgentIntegration(id),
            "btn sm primary agent-apply-btn",
            disabled: !target.Detected,
            tooltip: applyTip));
        actions.Children.Add(Ui.Button(
            "agent-remove-" + id,
            "移除",
            _ => store.RemoveAgentIntegration(id),
            "btn sm agent-remove-btn",
            disabled: !target.HasManagedContent,
            tooltip: target.HasManagedContent
                ? "仅移除 Awaf 托管的 MCP 条目、指令块或 Skill 文件（先备份）"
                : "没有可移除的 Awaf 托管内容"));
        actions.Children.Add(Ui.IconButton(
            "agent-copy-" + id,
            UiIcons.Copy,
            "复制手动配置片段",
            ev => { _ = store.CopyTextAsync(target.ManualSnippet, $"已复制 {target.DisplayName} 的 Awaf MCP 手动配置"); },
            "icon-btn",
            size: "14px"));
        head.Children.Add(actions);
        card.Children.Add(head);

        card.Children.Add(new Text(target.StatusText)
        {
            Id = "agent-status-text-" + id,
            Class = (ClassValue)"set-desc agent-status-text",
        });

        var paths = new Div { Class = (ClassValue)"agent-paths" };
        paths.Children.Add(new Text("配置：" + target.ConfigPath)
        {
            Id = "agent-config-path-" + id,
            Class = (ClassValue)"agent-path",
        });
        paths.Children.Add(new Text("指令/Skill：" + target.InstructionPath)
        {
            Id = "agent-instruction-path-" + id,
            Class = (ClassValue)"agent-path",
        });
        card.Children.Add(paths);

        if (!target.Detected)
        {
            var snippetWrap = new Div { Class = (ClassValue)"agent-snippet-wrap" };
            snippetWrap.Children.Add(new Text("未检测到本机安装目录；如使用该客户端，可复制以下配置手动添加：")
            {
                Class = (ClassValue)"set-desc agent-snippet-hint",
            });
            snippetWrap.Children.Add(new Text(target.ManualSnippet)
            {
                Id = "agent-snippet-" + id,
                Class = (ClassValue)"agent-snippet",
            });
            card.Children.Add(snippetWrap);
        }

        return card;
    }
}
