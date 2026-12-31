using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class SettingsOverlay
{
    static Node BuildAgentIntegrationSection(AwafStore store)
    {
        _ = store.AgentIntegrationVersion.Value;
        _ = store.AgentIntegrationDoctorVersion.Value;
        _ = store.AgentBrokerHealthVersion.Value;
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
            Awaf.Core.Loc.T("一键应用到已检测 AI"),
            _ => store.ApplyAllDetectedAgentIntegrations(),
            "btn sm primary agent-apply-all",
            disabled: !anyDetected,
            tooltip: anyDetected ? Awaf.Core.Loc.T("为所有已检测到的 AI 工具写入 Awaf MCP 配置与 Skill/指令（先备份现有文件）") : Awaf.Core.Loc.T("未检测到可配置的 AI 工具"));
        var refresh = Ui.IconTextButton(
            "settings-agent-refresh",
            UiIcons.Refresh,
            Awaf.Core.Loc.T("刷新检测"),
            _ => { store.RefreshAgentIntegrations(); store.RefreshAgentBrokerHealth(notify: false); },
            "btn sm",
            tooltip: Awaf.Core.Loc.T("重新检测本机 AI 工具与配置状态"),
            iconSize: "13px");

        var head = new Div
        {
            Class = (ClassValue)"set-section-head agent-section-head",
            Children =
            [
                new Text(Awaf.Core.Loc.T("AI 集成与 MCP")) { Class = (ClassValue)"set-section-title" },
                new Text("AI INTEGRATION") { Class = (ClassValue)"set-section-tag" },
                new Div { Class = (ClassValue)"flex-spacer" },
                applyAll,
                refresh,
            ],
        };
        section.Children.Add(head);
        section.Children.Add(new Text(Awaf.Core.Loc.T("一键为本机 AI 编程工具写入 Awaf 本地只读 MCP（Awaf.exe --mcp）与 Awaf Skill/指令。仅修改 Awaf 托管的条目，保留其他设置；写入前会先备份到 AppData\\Roaming\\Awaf\\agent-backups，可随时移除。"))
        {
            Class = (ClassValue)"set-desc agent-section-desc",
        });
        section.Children.Add(BuildMcpPolicyCard(store));
        section.Children.Add(BuildBrokerHealthRow(store));

        foreach (var target in targets)
            section.Children.Add(BuildAgentCard(store, target));

        return section;
    }

    static Node BuildBrokerHealthRow(AwafStore store)
    {
        var health = store.GetAgentBrokerHealth();
        string statusClass = "is-" + health.StatusKey;
        var row = new Div
        {
            Id = "agent-broker-health",
            Class = (ClassValue)("broker-health-row " + statusClass),
        };
        row.Attributes["aria-label"] = Awaf.Core.Loc.T("常驻 Agent Broker 状态：") + health.StatusText;

        row.Children.Add(new Div
        {
            Class = (ClassValue)"broker-health-icon",
            Children = [Ui.Glyph(UiIcons.CircleDot, "13px")],
        });
        string ageSuffix = health.LockFileAge is TimeSpan age ? Awaf.Core.Loc.T($"（锁文件更新于 {FormatBrokerAge(age)}前）") : "";
        var main = new Div
        {
            Class = (ClassValue)"broker-health-main",
            Children =
            [
                new Text(Awaf.Core.Loc.T("常驻 Agent Broker")) { Class = (ClassValue)"broker-health-title" },
                new Text(health.Message + ageSuffix)
                {
                    Id = "agent-broker-health-message",
                    Class = (ClassValue)"set-desc broker-health-message",
                },
            ],
        };
        row.Children.Add(main);
        row.Children.Add(new Div { Class = (ClassValue)"flex-spacer" });
        var brokerBadge = new Text(health.StatusText)
        {
            Id = "agent-broker-health-badge",
            Class = (ClassValue)("agent-badge broker-health-badge " + statusClass),
        };
        brokerBadge.Attributes["aria-label"] = Awaf.Core.Loc.T("Broker 状态：") + health.StatusText;
        row.Children.Add(brokerBadge);
        row.Children.Add(Ui.IconButton(
            "agent-broker-health-refresh",
            UiIcons.Refresh,
            Awaf.Core.Loc.T("刷新 Broker 状态（仅检查锁文件，不连接管道）"),
            _ => store.RefreshAgentBrokerHealth(),
            "icon-btn",
            size: "13px"));
        return row;
    }

    static string FormatBrokerAge(TimeSpan age)
    {
        if (age.TotalSeconds < 60) return Awaf.Core.Loc.T($"{Math.Max(0, (int)age.TotalSeconds)} 秒");
        if (age.TotalMinutes < 60) return Awaf.Core.Loc.T($"{(int)age.TotalMinutes} 分钟");
        if (age.TotalHours < 24) return Awaf.Core.Loc.T($"{(int)age.TotalHours} 小时");
        return Awaf.Core.Loc.T($"{(int)age.TotalDays} 天");
    }

    static string DoctorStatusClass(AgentIntegrationDiagnosisStatus status) => status switch
    {
        AgentIntegrationDiagnosisStatus.Healthy => "is-healthy",
        AgentIntegrationDiagnosisStatus.NotInstalled => "is-notinstalled",
        AgentIntegrationDiagnosisStatus.NotConfigured => "is-notconfigured",
        AgentIntegrationDiagnosisStatus.NeedsRepair => "is-needsrepair",
        AgentIntegrationDiagnosisStatus.StaleExecutable => "is-stale",
        AgentIntegrationDiagnosisStatus.InvalidConfig => "is-error",
        AgentIntegrationDiagnosisStatus.InvalidInstruction => "is-error",
        AgentIntegrationDiagnosisStatus.UnmanagedConflict => "is-error",
        _ => "is-unknown",
    };

    static string DoctorStatusLabel(AgentIntegrationDiagnosisStatus status) => status switch
    {
        AgentIntegrationDiagnosisStatus.Healthy => Awaf.Core.Loc.T("健康"),
        AgentIntegrationDiagnosisStatus.NotInstalled => Awaf.Core.Loc.T("未检测到"),
        AgentIntegrationDiagnosisStatus.NotConfigured => Awaf.Core.Loc.T("未配置"),
        AgentIntegrationDiagnosisStatus.NeedsRepair => Awaf.Core.Loc.T("需修复"),
        AgentIntegrationDiagnosisStatus.StaleExecutable => Awaf.Core.Loc.T("路径过期"),
        AgentIntegrationDiagnosisStatus.InvalidConfig => Awaf.Core.Loc.T("配置无效"),
        AgentIntegrationDiagnosisStatus.InvalidInstruction => Awaf.Core.Loc.T("指令异常"),
        AgentIntegrationDiagnosisStatus.UnmanagedConflict => Awaf.Core.Loc.T("文件冲突"),
        _ => Awaf.Core.Loc.T("未知"),
    };

    static string BackupRoleLabel(string role) => role switch
    {
        "config" => Awaf.Core.Loc.T("MCP 配置"),
        "skill" => "Skill",
        "instruction" => Awaf.Core.Loc.T("指令"),
        _ => role.StartsWith("pre-restore-", StringComparison.OrdinalIgnoreCase) ? Awaf.Core.Loc.T("恢复前备份") : role,
    };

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
            AgentIntegrationStatus.Configured => Awaf.Core.Loc.T("已配置"),
            AgentIntegrationStatus.NotConfigured => Awaf.Core.Loc.T("未配置"),
            AgentIntegrationStatus.NeedsUpdate => Awaf.Core.Loc.T("需更新"),
            AgentIntegrationStatus.Error => Awaf.Core.Loc.T("需处理"),
            _ => Awaf.Core.Loc.T("未检测到"),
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
            ? Awaf.Core.Loc.T("未检测到该工具；可复制手动配置片段")
            : target.Status == AgentIntegrationStatus.NeedsUpdate
                ? Awaf.Core.Loc.T("更新 Awaf MCP 配置与 Skill/指令（先备份现有文件）")
                : Awaf.Core.Loc.T("写入 Awaf MCP 配置与 Skill/指令（先备份现有文件）");
        actions.Children.Add(Ui.Button(
            "agent-apply-" + id,
            Awaf.Core.Loc.T("一键应用"),
            _ => store.ApplyAgentIntegration(id),
            "btn sm primary agent-apply-btn",
            disabled: !target.Detected,
            tooltip: applyTip));
        var backupList = store.GetAgentIntegrationBackups(id);
        var latestBackup = backupList.Count > 0 ? backupList[0] : null;
        actions.Children.Add(Ui.Button(
            "agent-diagnose-" + id,
            Awaf.Core.Loc.T("诊断"),
            _ => store.DiagnoseAgentIntegration(id),
            "btn sm agent-diagnose-btn",
            tooltip: Awaf.Core.Loc.T($"诊断 {target.DisplayName} 的 Awaf 配置、指令与备份状态（只读）")));
        actions.Children.Add(Ui.Button(
            "agent-repair-" + id,
            Awaf.Core.Loc.T("修复"),
            _ => store.RepairAgentIntegration(id),
            "btn sm agent-repair-btn",
            disabled: !target.Detected,
            tooltip: target.Detected
                ? Awaf.Core.Loc.T("重新写入并回读验证 Awaf 托管配置（先备份现有文件）")
                : Awaf.Core.Loc.T("未检测到该工具；无法修复")));
        actions.Children.Add(Ui.Button(
            "agent-restore-" + id,
            Awaf.Core.Loc.T("恢复备份"),
            _ =>
            {
                var current = store.GetAgentIntegrationBackups(id);
                if (current.Count > 0) store.RestoreAgentIntegrationBackup(current[0].BackupPath);
            },
            "btn sm agent-restore-btn",
            disabled: latestBackup is null,
            tooltip: latestBackup is null
                ? Awaf.Core.Loc.T("没有可恢复的备份")
                : Awaf.Core.Loc.T($"恢复最近备份到 {latestBackup.OriginalPath}（恢复前会再次备份当前文件）")));
        actions.Children.Add(Ui.Button(
            "agent-remove-" + id,
            Awaf.Core.Loc.T("移除"),
            _ => store.RemoveAgentIntegration(id),
            "btn sm agent-remove-btn",
            disabled: !target.HasManagedContent,
            tooltip: target.HasManagedContent
                ? Awaf.Core.Loc.T("仅移除 Awaf 托管的 MCP 条目、指令块或 Skill 文件（先备份）")
                : Awaf.Core.Loc.T("没有可移除的 Awaf 托管内容")));
        actions.Children.Add(Ui.IconButton(
            "agent-copy-" + id,
            UiIcons.Copy,
            Awaf.Core.Loc.T("复制手动配置片段"),
            ev => { _ = store.CopyTextAsync(target.ManualSnippet, Awaf.Core.Loc.T($"已复制 {target.DisplayName} 的 Awaf MCP 手动配置")); },
            "icon-btn",
            size: "14px"));
        head.Children.Add(actions);
        card.Children.Add(head);

        card.Children.Add(new Text(target.StatusText)
        {
            Id = "agent-status-text-" + id,
            Class = (ClassValue)"set-desc agent-status-text",
        });

        var diagnosis = store.GetAgentIntegrationDiagnosis(id);
        if (diagnosis is not null)
        {
            string doctorClass = DoctorStatusClass(diagnosis.Status);
            var doctorWrap = new Div
            {
                Class = (ClassValue)("agent-doctor " + doctorClass),
            };
            doctorWrap.Attributes["aria-label"] = Awaf.Core.Loc.T($"诊断状态：{DoctorStatusLabel(diagnosis.Status)}。{diagnosis.Summary}");
            var doctorLine = new Div { Class = (ClassValue)"agent-doctor-line" };
            var doctorBadge = new Text(Awaf.Core.Loc.T("诊断：") + DoctorStatusLabel(diagnosis.Status))
            {
                Id = "agent-doctor-" + id,
                Class = (ClassValue)("agent-badge agent-doctor-badge " + doctorClass),
            };
            doctorBadge.Attributes["aria-label"] = Awaf.Core.Loc.T("诊断：") + DoctorStatusLabel(diagnosis.Status);
            doctorLine.Children.Add(doctorBadge);
            doctorLine.Children.Add(new Text(diagnosis.BackupCount > 0 && diagnosis.LatestBackupTime is DateTimeOffset latest
                    ? Awaf.Core.Loc.T($"最近备份：{latest.ToLocalTime():yyyy-MM-dd HH:mm}（共 {diagnosis.BackupCount} 份）")
                    : Awaf.Core.Loc.T("尚无备份"))
            {
                Id = "agent-backup-info-" + id,
                Class = (ClassValue)"agent-backup-info",
            });
            doctorWrap.Children.Add(doctorLine);
            doctorWrap.Children.Add(new Text(diagnosis.Summary + (diagnosis.IsHealthy ? "" : " " + diagnosis.ActionMessage))
            {
                Id = "agent-doctor-message-" + id,
                Class = (ClassValue)"set-desc agent-doctor-message",
            });
            card.Children.Add(doctorWrap);
        }

        var paths = new Div { Class = (ClassValue)"agent-paths" };
        paths.Children.Add(new Text(Awaf.Core.Loc.T("配置：") + target.ConfigPath)
        {
            Id = "agent-config-path-" + id,
            Class = (ClassValue)"agent-path",
        });
        paths.Children.Add(new Text(Awaf.Core.Loc.T("指令/Skill：") + target.InstructionPath)
        {
            Id = "agent-instruction-path-" + id,
            Class = (ClassValue)"agent-path",
        });
        card.Children.Add(paths);

        if (!target.Detected)
        {
            var snippetWrap = new Div { Class = (ClassValue)"agent-snippet-wrap" };
            snippetWrap.Children.Add(new Text(Awaf.Core.Loc.T("未检测到本机安装目录；如使用该客户端，可复制以下配置手动添加："))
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
