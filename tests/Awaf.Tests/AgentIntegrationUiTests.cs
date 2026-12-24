using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class AgentIntegrationUiTests
{
    const string ExePath = @"C:\Program Files\Awaf Test\Awaf.exe";

    static string Home(TempWorkspace ws) => ws.PathOf("home");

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
    public void Headless_SettingsAgentSection_AppliesRemovesAndRefreshesInInjectedTempHome()
    {
        using var ws = new TempWorkspace("agent-ui");
        Directory.CreateDirectory(Path.Combine(Home(ws), ".claude"));
        ws.Write("home/.claude.json", "{ \"existing\": true }");
        string backupRoot = ws.PathOf("backups");
        var service = new AgentIntegrationService(Home(ws), ExePath, backupRoot);
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false, agentIntegration: service);
        using var app = HeadlessApp.Start(store);
        store.OpenSettings();
        app.Pump(4);

        Assert.NotNull(app.FindById("settings-agent-section"));
        Assert.NotNull(app.FindById("settings-agent-apply-all"));
        Assert.NotNull(app.FindById("settings-agent-refresh"));
        foreach (string id in new[] { "claude-code", "codex", "cursor", "gemini" })
        {
            Assert.NotNull(app.FindById("agent-row-" + id));
            Assert.NotNull(app.FindById("agent-copy-" + id));
            Assert.NotNull(app.FindById("agent-config-path-" + id));
            Assert.NotNull(app.FindById("agent-instruction-path-" + id));
        }
        Assert.Equal("未配置", app.RequireById("agent-status-claude-code").TextContent);
        Assert.Equal("未检测到", app.RequireById("agent-status-codex").TextContent);
        Assert.Contains("disabled", app.RequireById("agent-apply-codex").Classes);
        Assert.Contains("disabled", app.RequireById("agent-remove-claude-code").Classes);
        Assert.DoesNotContain("disabled", app.RequireById("agent-apply-claude-code").Classes);
        Assert.DoesNotContain("disabled", app.RequireById("settings-agent-apply-all").Classes);
        Assert.NotNull(app.FindById("agent-snippet-codex"));
        Assert.Contains("mcp_servers.awaf", app.RequireById("agent-snippet-codex").TextContent);
        Assert.NotNull(app.FindById("agent-snippet-gemini"));
        Assert.All(store.GetAgentIntegrationTargets(), t =>
        {
            Assert.StartsWith(Home(ws), t.ConfigPath, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith(Home(ws), t.InstructionPath, StringComparison.OrdinalIgnoreCase);
        });

        int version = store.AgentIntegrationVersion.Peek();
        ClickSetting(app, "agent-apply-claude-code");
        Assert.True(store.AgentIntegrationVersion.Peek() > version);
        Assert.Equal(AgentIntegrationStatus.Configured, store.GetAgentIntegrationTargets().Single(t => t.Id == "claude-code").Status);
        Assert.Equal("已配置", app.RequireById("agent-status-claude-code").TextContent);
        Assert.DoesNotContain("disabled", app.RequireById("agent-remove-claude-code").Classes);
        string skillPath = Path.Combine(Home(ws), ".claude", "skills", "awaf", "SKILL.md");
        Assert.True(File.Exists(skillPath));
        Assert.Contains("awaf", File.ReadAllText(Path.Combine(Home(ws), ".claude.json")));
        Assert.True(Directory.Exists(backupRoot));
        Assert.NotNull(store.Notice.Peek());
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()!.Kind);
        Assert.Contains("写入", store.Notice.Peek()!.Text);

        ClickSetting(app, "agent-remove-claude-code");
        Assert.Equal(AgentIntegrationStatus.NotConfigured, store.GetAgentIntegrationTargets().Single(t => t.Id == "claude-code").Status);
        Assert.Equal("未配置", app.RequireById("agent-status-claude-code").TextContent);
        Assert.Contains("disabled", app.RequireById("agent-remove-claude-code").Classes);
        Assert.False(File.Exists(skillPath));
        Assert.DoesNotContain("awaf", File.ReadAllText(Path.Combine(Home(ws), ".claude.json")));
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()!.Kind);
        Assert.Contains("移除", store.Notice.Peek()!.Text);

        ClickSetting(app, "settings-agent-apply-all");
        Assert.Equal(AgentIntegrationStatus.Configured, store.GetAgentIntegrationTargets().Single(t => t.Id == "claude-code").Status);
        Assert.Equal(AgentIntegrationStatus.NotInstalled, store.GetAgentIntegrationTargets().Single(t => t.Id == "codex").Status);
        Assert.False(Directory.Exists(Path.Combine(Home(ws), ".codex")));
        Assert.False(Directory.Exists(Path.Combine(Home(ws), ".gemini")));
        Assert.Equal("已配置", app.RequireById("agent-status-claude-code").TextContent);
        Assert.True(Directory.Exists(backupRoot));

        version = store.AgentIntegrationVersion.Peek();
        ClickSetting(app, "settings-agent-refresh");
        Assert.True(store.AgentIntegrationVersion.Peek() > version);
        Assert.NotNull(app.FindById("agent-status-claude-code"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_PaletteCommandAiIntegration_OpensSettingsSection()
    {
        using var ws = new TempWorkspace("agent-ui-palette");
        Directory.CreateDirectory(Path.Combine(Home(ws), ".cursor"));
        var service = new AgentIntegrationService(Home(ws), ExePath, ws.PathOf("backups"));
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false, agentIntegration: service);
        using var app = HeadlessApp.Start(store);

        var item = store.BuildPaletteItems("AI 集成与 MCP").FirstOrDefault(i => i.Id == "cmd-ai-integration");
        Assert.NotNull(item);
        Assert.Equal("AI 集成与 MCP", item!.Title);
        Assert.Contains("Claude Code", item.Subtitle);

        store.ExecutePaletteItem(item);
        app.Pump(5);
        Assert.True(store.SettingsOpen.Peek());
        Assert.NotNull(app.FindById("settings-agent-section"));
        Assert.NotNull(app.FindById("agent-row-cursor"));
        Assert.NotNull(app.FindById("agent-snippet-codex"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void HeadlessStore_DefaultAgentIntegration_IsIsolatedFromRealConfigDirectories()
    {
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        var targets = store.GetAgentIntegrationTargets();
        Assert.Equal(4, targets.Count);
        Assert.All(targets, target =>
        {
            Assert.False(target.Detected);
            Assert.Equal(AgentIntegrationStatus.NotInstalled, target.Status);
            Assert.Contains("awaf-headless-agent-", target.ConfigPath);
            Assert.Contains("awaf-headless-agent-", target.InstructionPath);
        });
        int version = store.AgentIntegrationVersion.Peek();
        Assert.Equal(0, store.ApplyAllDetectedAgentIntegrations());
        Assert.True(store.AgentIntegrationVersion.Peek() > version);
        Assert.All(store.GetAgentIntegrationTargets(), target => Assert.False(File.Exists(target.ConfigPath)));
        Assert.DoesNotContain("已写入", store.Notice.Peek()?.Text ?? "");
        Assert.All(store.GetAgentIntegrationTargets(), target => Assert.False(File.Exists(target.InstructionPath)));
    }
}
