using System.Text.Json.Nodes;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class AgentIntegrationTests
{
    const string ExePath = @"C:\Program Files\Awaf Test\Awaf.exe";
    const string UpdatedExePath = @"D:\Tools\Awaf New\Awaf.exe";

    static AgentIntegrationService NewService(TempWorkspace ws, string exe = ExePath) =>
        new(ws.Dir("home"), exe, ws.PathOf("backups"));

    static AgentIntegrationTarget Target(AgentIntegrationService service, string id) =>
        service.GetTargets().Single(t => t.Id == id);

    static string Home(TempWorkspace ws) => ws.PathOf("home");

    static string Norm(string text) => text.Replace("\r\n", "\n");

    static void AssertManifestContains(string? backupDirectory, string originalPath)
    {
        Assert.NotNull(backupDirectory);
        string manifestPath = Path.Combine(backupDirectory!, "manifest.json");
        Assert.True(File.Exists(manifestPath));
        var manifest = (JsonObject)JsonNode.Parse(File.ReadAllText(manifestPath))!;
        var files = manifest["files"]!.AsArray();
        Assert.Contains(files, node => string.Equals(node!["originalPath"]!.GetValue<string>(), originalPath, StringComparison.OrdinalIgnoreCase));
        Assert.All(files, node => Assert.True(File.Exists(Path.Combine(backupDirectory!, node!["backupFile"]!.GetValue<string>()))));
    }

    [Fact]
    public void Targets_DetectConfiguredDirs_PathsAndPreviewDoesNotWrite()
    {
        using var ws = new TempWorkspace("agent-detect");
        var service = NewService(ws);
        Directory.CreateDirectory(Path.Combine(Home(ws), ".claude"));
        Directory.CreateDirectory(Path.Combine(Home(ws), ".cursor"));

        var targets = service.GetTargets();
        Assert.Equal(new[] { "claude-code", "codex", "cursor", "gemini" }, targets.Select(t => t.Id).ToArray());

        var claude = targets.Single(t => t.Id == "claude-code");
        Assert.True(claude.Detected);
        Assert.Equal(AgentIntegrationStatus.NotConfigured, claude.Status);
        Assert.Equal(Path.Combine(Home(ws), ".claude.json"), claude.ConfigPath);
        Assert.Equal(Path.Combine(Home(ws), ".claude", "skills", "awaf", "SKILL.md"), claude.InstructionPath);
        Assert.False(claude.HasManagedContent);
        Assert.Contains("mcpServers", claude.ManualSnippet);
        Assert.Contains("--mcp", claude.ManualSnippet);

        var codex = targets.Single(t => t.Id == "codex");
        Assert.False(codex.Detected);
        Assert.Equal(AgentIntegrationStatus.NotInstalled, codex.Status);
        Assert.Equal(Path.Combine(Home(ws), ".codex", "config.toml"), codex.ConfigPath);
        Assert.Equal(Path.Combine(Home(ws), ".codex", "AGENTS.md"), codex.InstructionPath);
        Assert.Contains("[mcp_servers.awaf]", codex.ManualSnippet);
        Assert.Contains("--mcp", codex.ManualSnippet);

        var cursor = targets.Single(t => t.Id == "cursor");
        Assert.True(cursor.Detected);
        Assert.Equal(AgentIntegrationStatus.NotConfigured, cursor.Status);
        Assert.Equal(Path.Combine(Home(ws), ".cursor", "mcp.json"), cursor.ConfigPath);
        Assert.Equal(Path.Combine(Home(ws), ".cursor", "rules", "awaf.mdc"), cursor.InstructionPath);

        var gemini = targets.Single(t => t.Id == "gemini");
        Assert.False(gemini.Detected);
        Assert.Equal(AgentIntegrationStatus.NotInstalled, gemini.Status);
        Assert.Equal(Path.Combine(Home(ws), ".gemini", "settings.json"), gemini.ConfigPath);
        Assert.Equal(Path.Combine(Home(ws), ".gemini", "GEMINI.md"), gemini.InstructionPath);

        // Claude is also considered detected through ~/.claude.json even without the ~/.claude directory.
        using var ws2 = new TempWorkspace("agent-detect-claude-home");
        ws2.Write("home/.claude.json", "{}");
        var claudeOnly = Target(NewService(ws2), "claude-code");
        Assert.True(claudeOnly.Detected);
        Assert.Equal(AgentIntegrationStatus.NotConfigured, claudeOnly.Status);

        // Preview reports planned files without creating directories or backups.
        var preview = service.Preview("claude-code");
        Assert.Equal("claude-code", preview.TargetId);
        Assert.Equal(2, preview.Files.Count);
        Assert.Equal(AgentIntegrationChangeKind.Create, preview.Files[0].Action);
        Assert.Equal(AgentIntegrationChangeKind.Create, preview.Files[1].Action);
        Assert.False(File.Exists(claude.ConfigPath));
        Assert.False(File.Exists(claude.InstructionPath));
        Assert.False(Directory.Exists(ws.PathOf("backups")));
        Assert.False(Directory.Exists(Path.Combine(Home(ws), ".codex")));
        Assert.False(Directory.Exists(Path.Combine(Home(ws), ".gemini")));
    }

    [Fact]
    public void ClaudeJsonApply_PreservesOtherSettings_BacksUp_IsIdempotent_AndRemovesOnlyAwaf()
    {
        using var ws = new TempWorkspace("agent-claude");
        Directory.CreateDirectory(Path.Combine(Home(ws), ".claude"));
        string claudeJson = ws.Write("home/.claude.json",
            """
            {
              "theme": "dark",
              "nested": { "keep": true, "count": 3 },
              "mcpServers": {
                "github": { "command": "gh", "args": ["mcp"] }
              }
            }
            """);
        string original = File.ReadAllText(claudeJson);

        var service = NewService(ws);
        string skillPath = Path.Combine(Home(ws), ".claude", "skills", "awaf", "SKILL.md");
        var result = service.Apply("claude-code");

        Assert.True(result.Success, result.Message);
        Assert.Equal(2, result.Changes.Count);
        Assert.Contains(result.Changes, c => c.Role == "config" && c.Action == AgentIntegrationChangeKind.Update && c.Path == claudeJson);
        Assert.Contains(result.Changes, c => c.Role == "skill" && c.Action == AgentIntegrationChangeKind.Create && c.Path == skillPath);
        Assert.NotNull(result.BackupDirectory);
        Assert.True(Directory.Exists(result.BackupDirectory));
        string backupConfig = Path.Combine(result.BackupDirectory!, "claude-code-config.json");
        Assert.True(File.Exists(backupConfig));
        Assert.Equal(Norm(original), Norm(File.ReadAllText(backupConfig)));
        Assert.True(File.Exists(Path.Combine(result.BackupDirectory!, "manifest.json")));
        AssertManifestContains(result.BackupDirectory, claudeJson);

        var root = (JsonObject)JsonNode.Parse(File.ReadAllText(claudeJson))!;
        Assert.Equal("dark", root["theme"]!.GetValue<string>());
        Assert.True(root["nested"]!["keep"]!.GetValue<bool>());
        Assert.Equal(3, root["nested"]!["count"]!.GetValue<int>());
        var servers = root["mcpServers"]!.AsObject();
        Assert.Equal(2, servers.Count);
        Assert.Equal("gh", servers["github"]!["command"]!.GetValue<string>());
        var awaf = servers["awaf"]!.AsObject();
        Assert.Equal(ExePath, awaf["command"]!.GetValue<string>());
        Assert.Equal(new[] { "--mcp" }, awaf["args"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());

        string skill = File.ReadAllText(skillPath);
        Assert.StartsWith("---", skill);
        Assert.Contains("name: awaf", skill);
        Assert.Contains("<!-- awaf managed begin -->", skill);
        Assert.Contains("<!-- awaf managed end -->", skill);
        foreach (string tool in new[] { "awaf_global_search", "awaf_search_files", "awaf_search_content", "awaf_list_directory", "awaf_file_info", "awaf_read_text", "awaf_list_archive" })
            Assert.Contains(tool, skill);
        Assert.Contains("写入类工具", skill);

        var configured = Target(service, "claude-code");
        Assert.Equal(AgentIntegrationStatus.Configured, configured.Status);
        Assert.True(configured.HasManagedContent);

        // Idempotent re-apply: no changes, no rewrite and no new backup.
        string configAfterFirst = File.ReadAllText(claudeJson);
        string skillAfterFirst = File.ReadAllText(skillPath);
        var again = service.Apply("claude-code");
        Assert.True(again.Success, again.Message);
        Assert.Empty(again.Changes);
        Assert.Null(again.BackupDirectory);
        Assert.Equal(configAfterFirst, File.ReadAllText(claudeJson));
        Assert.Equal(skillAfterFirst, File.ReadAllText(skillPath));

        // Missing skill becomes NeedsUpdate; re-apply restores only the skill.
        File.Delete(skillPath);
        Assert.Equal(AgentIntegrationStatus.NeedsUpdate, Target(service, "claude-code").Status);
        var restoreSkill = service.Apply("claude-code");
        Assert.True(restoreSkill.Success, restoreSkill.Message);
        Assert.Single(restoreSkill.Changes);
        Assert.Equal("skill", restoreSkill.Changes[0].Role);
        Assert.Equal(AgentIntegrationChangeKind.Create, restoreSkill.Changes[0].Action);
        Assert.Equal(configAfterFirst, File.ReadAllText(claudeJson));
        Assert.Equal(skillAfterFirst, File.ReadAllText(skillPath));
        Assert.Equal(AgentIntegrationStatus.Configured, Target(service, "claude-code").Status);

        // Updating the executable path rewrites the MCP entry and creates a unique backup directory.
        var updated = NewService(ws, UpdatedExePath);
        Assert.Equal(AgentIntegrationStatus.NeedsUpdate, Target(updated, "claude-code").Status);
        var updateResult = updated.Apply("claude-code");
        Assert.True(updateResult.Success, updateResult.Message);
        Assert.Single(updateResult.Changes);
        Assert.Equal("config", updateResult.Changes[0].Role);
        Assert.NotNull(updateResult.BackupDirectory);
        Assert.NotEqual(result.BackupDirectory, updateResult.BackupDirectory);
        var updatedRoot = (JsonObject)JsonNode.Parse(File.ReadAllText(claudeJson))!;
        Assert.Equal(UpdatedExePath, updatedRoot["mcpServers"]!["awaf"]!["command"]!.GetValue<string>());
        Assert.Equal("gh", updatedRoot["mcpServers"]!["github"]!["command"]!.GetValue<string>());
        Assert.Equal(AgentIntegrationStatus.Configured, Target(updated, "claude-code").Status);

        // Remove only removes the awaf entry and managed skill file, preserving everything else.
        var remove = updated.Remove("claude-code");
        Assert.True(remove.Success, remove.Message);
        Assert.Equal(2, remove.Changes.Count);
        Assert.All(remove.Changes, c => Assert.Equal(AgentIntegrationChangeKind.Remove, c.Action));
        Assert.NotNull(remove.BackupDirectory);
        Assert.True(Directory.Exists(remove.BackupDirectory));
        Assert.False(File.Exists(skillPath));
        var removedRoot = (JsonObject)JsonNode.Parse(File.ReadAllText(claudeJson))!;
        Assert.Equal("dark", removedRoot["theme"]!.GetValue<string>());
        Assert.True(removedRoot["nested"]!["keep"]!.GetValue<bool>());
        Assert.False(removedRoot["mcpServers"]!.AsObject().ContainsKey("awaf"));
        Assert.Equal("gh", removedRoot["mcpServers"]!["github"]!["command"]!.GetValue<string>());
        var afterRemove = Target(updated, "claude-code");
        Assert.Equal(AgentIntegrationStatus.NotConfigured, afterRemove.Status);
        Assert.False(afterRemove.HasManagedContent);

        // Removing again is a no-op.
        var removeAgain = updated.Remove("claude-code");
        Assert.True(removeAgain.Success, removeAgain.Message);
        Assert.Empty(removeAgain.Changes);
        Assert.Null(removeAgain.BackupDirectory);
    }

    [Fact]
    public void CodexTomlApply_IsIdempotent_PreservesContent_EscapesSpaces_AndRemovesManagedContent()
    {
        using var ws = new TempWorkspace("agent-codex");
        Directory.CreateDirectory(Path.Combine(Home(ws), ".codex"));
        string configPath = ws.Write("home/.codex/config.toml",
            "# codex config\r\nmodel = \"gpt-5\"\r\n\r\n[profiles.work]\r\napproval = \"never\"\r\n");
        ws.Write("home/.codex/AGENTS.md", "# 我的指令\n\n始终用中文回答。\n");

        var service = NewService(ws);
        string agentsPath = Path.Combine(Home(ws), ".codex", "AGENTS.md");
        var result = service.Apply("codex");
        Assert.True(result.Success, result.Message);
        Assert.Equal(2, result.Changes.Count);
        Assert.NotNull(result.BackupDirectory);
        Assert.True(File.Exists(Path.Combine(result.BackupDirectory!, "codex-config.toml")));
        AssertManifestContains(result.BackupDirectory, configPath);
        AssertManifestContains(result.BackupDirectory, Path.Combine(Home(ws), ".codex", "AGENTS.md"));

        string toml = File.ReadAllText(configPath);
        Assert.Contains("model = \"gpt-5\"", toml);
        Assert.Contains("[profiles.work]", toml);
        Assert.Contains("approval = \"never\"", toml);
        Assert.Contains("# >>> awaf managed begin", toml);
        Assert.Contains("# <<< awaf managed end", toml);
        Assert.Contains("[mcp_servers.awaf]", toml);
        Assert.Contains("command = \"C:\\\\Program Files\\\\Awaf Test\\\\Awaf.exe\"", toml);
        Assert.Contains("args = [\"--mcp\"]", toml);
        Assert.Equal(1, CountOccurrences(toml, "[mcp_servers.awaf]"));

        string agents = File.ReadAllText(agentsPath);
        Assert.Contains("# 我的指令", agents);
        Assert.Contains("始终用中文回答。", agents);
        Assert.Contains("<!-- awaf managed begin -->", agents);
        Assert.Contains("awaf_search_content", agents);

        var configured = Target(service, "codex");
        Assert.Equal(AgentIntegrationStatus.Configured, configured.Status);
        Assert.True(configured.HasManagedContent);

        // Second apply is a no-op with no duplicate TOML table or instruction block.
        string tomlFirst = File.ReadAllText(configPath);
        string agentsFirst = File.ReadAllText(agentsPath);
        var again = service.Apply("codex");
        Assert.True(again.Success, again.Message);
        Assert.Empty(again.Changes);
        Assert.Null(again.BackupDirectory);
        Assert.Equal(tomlFirst, File.ReadAllText(configPath));
        Assert.Equal(agentsFirst, File.ReadAllText(agentsPath));
        Assert.Equal(1, CountOccurrences(tomlFirst, "[mcp_servers.awaf]"));
        Assert.Equal(1, CountOccurrences(agentsFirst, "<!-- awaf managed begin -->"));

        // Re-apply with a different executable path updates the managed block in place.
        var updated = NewService(ws, UpdatedExePath);
        Assert.Equal(AgentIntegrationStatus.NeedsUpdate, Target(updated, "codex").Status);
        var updatedResult = updated.Apply("codex");
        Assert.True(updatedResult.Success, updatedResult.Message);
        Assert.Single(updatedResult.Changes);
        Assert.Equal("config", updatedResult.Changes[0].Role);
        Assert.NotNull(updatedResult.BackupDirectory);
        Assert.NotEqual(result.BackupDirectory, updatedResult.BackupDirectory);
        string tomlUpdated = File.ReadAllText(configPath);
        Assert.Contains("command = \"D:\\\\Tools\\\\Awaf New\\\\Awaf.exe\"", tomlUpdated);
        Assert.DoesNotContain("C:\\\\Program Files\\\\Awaf Test", tomlUpdated);
        Assert.Equal(1, CountOccurrences(tomlUpdated, "[mcp_servers.awaf]"));
        Assert.Contains("model = \"gpt-5\"", tomlUpdated);
        Assert.Contains("[profiles.work]", tomlUpdated);
        Assert.Equal(AgentIntegrationStatus.Configured, Target(updated, "codex").Status);

        // Remove strips the managed TOML block and instruction block, keeping user content.
        var remove = updated.Remove("codex");
        Assert.True(remove.Success, remove.Message);
        Assert.Equal(2, remove.Changes.Count);
        string tomlRemoved = File.ReadAllText(configPath);
        Assert.DoesNotContain("awaf managed", tomlRemoved);
        Assert.DoesNotContain("[mcp_servers.awaf]", tomlRemoved);
        Assert.Contains("model = \"gpt-5\"", tomlRemoved);
        Assert.Contains("[profiles.work]", tomlRemoved);
        Assert.Contains("approval = \"never\"", tomlRemoved);
        string agentsRemoved = File.ReadAllText(agentsPath);
        Assert.DoesNotContain("awaf managed", agentsRemoved);
        Assert.Contains("# 我的指令", agentsRemoved);
        Assert.Contains("始终用中文回答。", agentsRemoved);
        Assert.Equal(AgentIntegrationStatus.NotConfigured, Target(updated, "codex").Status);
    }

    [Fact]
    public void CodexToml_ReplacesUnmanagedAwafTableWithoutDuplicates_AndRemovePreservesOtherTables()
    {
        using var ws = new TempWorkspace("agent-codex-unmanaged");
        Directory.CreateDirectory(Path.Combine(Home(ws), ".codex"));
        string configPath = ws.Write("home/.codex/config.toml",
            """
            [mcp_servers.awaf]
            command = "C:\\Old\\Awaf.exe"
            args = ["--mcp"]

            [other]
            enabled = true
            """);

        var service = NewService(ws);
        Assert.Equal(AgentIntegrationStatus.NeedsUpdate, Target(service, "codex").Status);
        var apply = service.Apply("codex");
        Assert.True(apply.Success, apply.Message);

        string toml = File.ReadAllText(configPath);
        Assert.Equal(1, CountOccurrences(toml, "[mcp_servers.awaf]"));
        Assert.DoesNotContain("C:\\\\Old\\\\Awaf.exe", toml);
        Assert.Contains(ExePath.Replace("\\", "\\\\"), toml);
        Assert.Contains("[other]", toml);
        Assert.Contains("enabled = true", toml);
        Assert.Contains("# >>> awaf managed begin", toml);
        Assert.Equal(AgentIntegrationStatus.Configured, Target(service, "codex").Status);

        var remove = service.Remove("codex");
        Assert.True(remove.Success, remove.Message);
        string after = File.ReadAllText(configPath);
        Assert.DoesNotContain("[mcp_servers.awaf]", after);
        Assert.Contains("[other]", after);
        Assert.Contains("enabled = true", after);
    }

    [Fact]
    public void InvalidExistingJson_RefusesApplyAndRemove_LeavesFileUntouched()
    {
        using var ws = new TempWorkspace("agent-invalid-json");
        Directory.CreateDirectory(Path.Combine(Home(ws), ".cursor"));
        string configPath = ws.Write("home/.cursor/mcp.json", "{ \"mcpServers\": { \"awaf\": ");
        string original = File.ReadAllText(configPath);
        var service = NewService(ws);

        var target = Target(service, "cursor");
        Assert.Equal(AgentIntegrationStatus.Error, target.Status);
        Assert.Contains("无法解析", target.StatusText);

        var apply = service.Apply("cursor");
        Assert.False(apply.Success);
        Assert.Contains("无效", apply.Message);
        Assert.Equal(original, File.ReadAllText(configPath));
        Assert.False(File.Exists(Path.Combine(Home(ws), ".cursor", "rules", "awaf.mdc")));
        Assert.False(Directory.Exists(ws.PathOf("backups")));

        var remove = service.Remove("cursor");
        Assert.False(remove.Success);
        Assert.Equal(original, File.ReadAllText(configPath));
        Assert.False(Directory.Exists(ws.PathOf("backups")));

        // Invalid mcpServers shape is also refused without overwriting.
        using var ws2 = new TempWorkspace("agent-invalid-shape");
        Directory.CreateDirectory(Path.Combine(Home(ws2), ".gemini"));
        string geminiPath = ws2.Write("home/.gemini/settings.json", "{ \"mcpServers\": [1, 2, 3], \"theme\": \"dark\" }");
        string geminiOriginal = File.ReadAllText(geminiPath);
        var geminiService = NewService(ws2);
        Assert.Equal(AgentIntegrationStatus.Error, Target(geminiService, "gemini").Status);
        var geminiApply = geminiService.Apply("gemini");
        Assert.False(geminiApply.Success);
        Assert.Equal(geminiOriginal, File.ReadAllText(geminiPath));
        Assert.False(File.Exists(Path.Combine(Home(ws2), ".gemini", "GEMINI.md")));
    }

    [Fact]
    public void ApplyAllDetected_OnlyTouchesDetectedTargets_AndSupportsCursorAndGeminiRoundTrip()
    {
        using var ws = new TempWorkspace("agent-apply-all");
        var service = NewService(ws);

        var none = service.ApplyAllDetected();
        Assert.True(none.Success, none.Message);
        Assert.Empty(none.Changes);
        Assert.Null(none.BackupDirectory);
        Assert.False(Directory.Exists(Path.Combine(Home(ws), ".claude")));
        Assert.False(Directory.Exists(Path.Combine(Home(ws), ".codex")));
        Assert.False(Directory.Exists(Path.Combine(Home(ws), ".cursor")));
        Assert.False(Directory.Exists(Path.Combine(Home(ws), ".gemini")));
        Assert.False(Directory.Exists(ws.PathOf("backups")));

        Directory.CreateDirectory(Path.Combine(Home(ws), ".claude"));
        Directory.CreateDirectory(Path.Combine(Home(ws), ".cursor"));
        Directory.CreateDirectory(Path.Combine(Home(ws), ".gemini"));
        ws.Write("home/.claude.json", "{ \"mcpServers\": { \"google\": { \"command\": \"g\", \"args\": [] } } }");
        ws.Write("home/.gemini/GEMINI.md", "用户自己的 Gemini 指令\n");

        var result = service.ApplyAllDetected();
        Assert.True(result.Success, result.Message);
        Assert.Equal(6, result.Changes.Count); // 2 files for each of claude/cursor/gemini
        Assert.NotNull(result.BackupDirectory);
        Assert.Equal(AgentIntegrationStatus.Configured, Target(service, "claude-code").Status);
        Assert.Equal(AgentIntegrationStatus.Configured, Target(service, "cursor").Status);
        Assert.Equal(AgentIntegrationStatus.Configured, Target(service, "gemini").Status);
        Assert.Equal(AgentIntegrationStatus.NotInstalled, Target(service, "codex").Status);
        Assert.False(Directory.Exists(Path.Combine(Home(ws), ".codex")));
        Assert.False(File.Exists(Path.Combine(Home(ws), ".codex", "config.toml")));

        // Cursor: JSON mcpServers + managed .mdc rule with frontmatter.
        var cursorRoot = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Home(ws), ".cursor", "mcp.json")))!;
        Assert.Equal(ExePath, cursorRoot["mcpServers"]!["awaf"]!["command"]!.GetValue<string>());
        string mdcPath = Path.Combine(Home(ws), ".cursor", "rules", "awaf.mdc");
        string mdc = File.ReadAllText(mdcPath);
        Assert.StartsWith("---", mdc);
        Assert.Contains("alwaysApply: true", mdc);
        Assert.Contains("<!-- awaf managed begin -->", mdc);
        Assert.Contains("awaf_list_directory", mdc);

        // Gemini: JSON settings + GEMINI.md appends block while preserving user content.
        var geminiRoot = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Home(ws), ".gemini", "settings.json")))!;
        Assert.Equal(ExePath, geminiRoot["mcpServers"]!["awaf"]!["command"]!.GetValue<string>());
        string geminiMd = File.ReadAllText(Path.Combine(Home(ws), ".gemini", "GEMINI.md"));
        Assert.Contains("用户自己的 Gemini 指令", geminiMd);
        Assert.Contains("<!-- awaf managed begin -->", geminiMd);
        Assert.Contains("awaf_read_text", geminiMd);

        // Re-apply all is idempotent.
        var again = service.ApplyAllDetected();
        Assert.True(again.Success, again.Message);
        Assert.Empty(again.Changes);
        Assert.Null(again.BackupDirectory);

        // Cursor remove deletes our .mdc rule when it only contains managed content.
        var cursorRemove = service.Remove("cursor");
        Assert.True(cursorRemove.Success, cursorRemove.Message);
        Assert.False(File.Exists(mdcPath));
        var cursorConfig = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Home(ws), ".cursor", "mcp.json")))!;
        Assert.False(cursorConfig["mcpServers"]!.AsObject().ContainsKey("awaf"));

        // Gemini remove strips only the managed block and preserves user instruction content.
        var geminiRemove = service.Remove("gemini");
        Assert.True(geminiRemove.Success, geminiRemove.Message);
        string geminiMdAfter = File.ReadAllText(Path.Combine(Home(ws), ".gemini", "GEMINI.md"));
        Assert.DoesNotContain("awaf managed", geminiMdAfter);
        Assert.Contains("用户自己的 Gemini 指令", geminiMdAfter);
        var geminiConfigAfter = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Home(ws), ".gemini", "settings.json")))!;
        Assert.False(geminiConfigAfter["mcpServers"]!.AsObject().ContainsKey("awaf"));

        // Claude still configured, other servers preserved.
        var claudeRoot = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Home(ws), ".claude.json")))!;
        Assert.Equal("g", claudeRoot["mcpServers"]!["google"]!["command"]!.GetValue<string>());
        Assert.True(claudeRoot["mcpServers"]!.AsObject().ContainsKey("awaf"));
    }

    [Fact]
    public void UnmanagedSkillFile_IsNeverOverwrittenOrDeleted()
    {
        using var ws = new TempWorkspace("agent-unmanaged-skill");
        Directory.CreateDirectory(Path.Combine(Home(ws), ".claude", "skills", "awaf"));
        string skillPath = ws.Write("home/.claude/skills/awaf/SKILL.md", "---\nname: custom\n---\n我的自定义技能\n");
        string original = File.ReadAllText(skillPath);
        var service = NewService(ws);

        var target = Target(service, "claude-code");
        Assert.Equal(AgentIntegrationStatus.Error, target.Status);
        Assert.Contains("不会覆盖", target.StatusText);

        var apply = service.Apply("claude-code");
        Assert.False(apply.Success);
        Assert.Equal(original, File.ReadAllText(skillPath));
        Assert.False(File.Exists(Path.Combine(Home(ws), ".claude.json")));

        var applyConfigOnly = service.Apply("claude-code", applySkill: false);
        Assert.True(applyConfigOnly.Success, applyConfigOnly.Message);
        Assert.Equal(original, File.ReadAllText(skillPath));
        Assert.True(File.Exists(Path.Combine(Home(ws), ".claude.json")));

        var remove = service.Remove("claude-code");
        Assert.True(remove.Success, remove.Message);
        Assert.Equal(original, File.ReadAllText(skillPath));
        string configPath = Path.Combine(Home(ws), ".claude.json");
        Assert.True(File.Exists(configPath));
        var remaining = (JsonObject)JsonNode.Parse(File.ReadAllText(configPath))!;
        Assert.False(remaining["mcpServers"]!.AsObject().ContainsKey("awaf"));
    }

    [Fact]
    public void Preview_ReportsKeepAndUpdateWithoutWriting_AndUnknownTargetFailsStructurally()
    {
        using var ws = new TempWorkspace("agent-preview");
        Directory.CreateDirectory(Path.Combine(Home(ws), ".cursor"));
        var service = NewService(ws);
        Assert.True(service.Apply("cursor").Success);

        string configPath = Path.Combine(Home(ws), ".cursor", "mcp.json");
        string rulePath = Path.Combine(Home(ws), ".cursor", "rules", "awaf.mdc");
        string configText = File.ReadAllText(configPath);
        string ruleText = File.ReadAllText(rulePath);

        var preview = service.Preview("cursor");
        Assert.Equal("cursor", preview.TargetId);
        Assert.All(preview.Files, f => Assert.Equal(AgentIntegrationChangeKind.Keep, f.Action));
        Assert.Contains("无需修改", preview.Summary);
        Assert.Equal(configText, File.ReadAllText(configPath));
        Assert.Equal(ruleText, File.ReadAllText(rulePath));

        // Missing skill previews as Create for Claude even though detected dir exists.
        Directory.CreateDirectory(Path.Combine(Home(ws), ".claude"));
        var claudePreview = service.Preview("claude-code");
        Assert.Equal(AgentIntegrationChangeKind.Create, claudePreview.Files.Single(f => f.Role == "config").Action);
        Assert.Equal(AgentIntegrationChangeKind.Create, claudePreview.Files.Single(f => f.Role == "instruction").Action);
        Assert.False(File.Exists(Path.Combine(Home(ws), ".claude.json")));

        Assert.Throws<ArgumentException>(() => service.Preview("unknown-tool"));
        var fail = service.Apply("unknown-tool");
        Assert.False(fail.Success);
        Assert.Empty(fail.Changes);
        var removeFail = service.Remove("unknown-tool");
        Assert.False(removeFail.Success);
    }

    [Fact]
    public void Diagnose_HealthyStaleMissingInvalidConfigInvalidInstruction_NoWrites()
    {
        using var ws = new TempWorkspace("agent-doctor");
        Directory.CreateDirectory(Path.Combine(Home(ws), ".claude"));
        string claudeJson = ws.Write("home/.claude.json", "{ \"theme\": \"dark\" }");
        var service = NewService(ws);
        Assert.True(service.Apply("claude-code").Success);

        var healthy = service.Diagnose("claude-code");
        Assert.NotNull(healthy);
        Assert.Equal(AgentIntegrationDiagnosisStatus.Healthy, healthy!.Status);
        Assert.True(healthy.IsHealthy);
        Assert.True(healthy.Detected);
        Assert.True(healthy.ConfigExists);
        Assert.True(healthy.ConfigParseable);
        Assert.True(healthy.ConfigEntryPresent);
        Assert.True(healthy.ConfigMatchesExecutable);
        Assert.True(healthy.ConfigMatchesArgs);
        Assert.True(healthy.InstructionExists);
        Assert.True(healthy.InstructionBlockPresent);
        Assert.True(healthy.InstructionBlockIntact);
        Assert.Null(healthy.StaleExecutablePath);
        Assert.Equal(1, healthy.BackupCount);
        Assert.NotNull(healthy.LatestBackupTime);
        Assert.Contains("健康", healthy.Summary);

        // Diagnosis is strictly read-only: unchanged files, unchanged backup count.
        string beforeConfig = File.ReadAllText(claudeJson);
        string beforeSkill = File.ReadAllText(Path.Combine(Home(ws), ".claude", "skills", "awaf", "SKILL.md"));
        var again = service.Diagnose("claude-code");
        Assert.Equal(AgentIntegrationDiagnosisStatus.Healthy, again!.Status);
        Assert.Equal(1, again.BackupCount);
        Assert.Equal(beforeConfig, File.ReadAllText(claudeJson));
        Assert.Equal(beforeSkill, File.ReadAllText(Path.Combine(Home(ws), ".claude", "skills", "awaf", "SKILL.md")));

        // Stale executable path is reported as a warning without rewriting anything.
        var movedService = NewService(ws, UpdatedExePath);
        var stale = movedService.Diagnose("claude-code");
        Assert.Equal(AgentIntegrationDiagnosisStatus.StaleExecutable, stale!.Status);
        Assert.False(stale.IsHealthy);
        Assert.False(stale.ConfigMatchesExecutable);
        Assert.Equal(ExePath, stale.StaleExecutablePath);
        Assert.Equal(beforeConfig, File.ReadAllText(claudeJson));
        Assert.Contains("旧程序路径", stale.Summary);
        Assert.Contains("修复", stale.ActionMessage);

        // Missing / not configured and unknown targets.
        using var wsMissing = new TempWorkspace("agent-doctor-missing");
        Directory.CreateDirectory(Path.Combine(Home(wsMissing), ".cursor"));
        var missingService = NewService(wsMissing);
        var missing = missingService.Diagnose("cursor");
        Assert.NotNull(missing);
        Assert.Equal(AgentIntegrationDiagnosisStatus.NotConfigured, missing!.Status);
        Assert.True(missing.Detected);
        Assert.False(missing.ConfigExists);
        Assert.False(missing.InstructionExists);
        Assert.Equal(0, missing.BackupCount);
        Assert.Null(missing.LatestBackupTime);
        Assert.False(Directory.Exists(wsMissing.PathOf("backups")));
        Assert.Null(missingService.Diagnose("unknown-tool"));
        Assert.Equal(4, missingService.DiagnoseAll().Count);
        Assert.Equal(AgentIntegrationDiagnosisStatus.NotInstalled, missingService.Diagnose("codex")!.Status);

        // Invalid JSON config.
        ws.Write("home/.claude.json", "{ \"broken\": [ ");
        var invalidConfig = service.Diagnose("claude-code");
        Assert.Equal(AgentIntegrationDiagnosisStatus.InvalidConfig, invalidConfig!.Status);
        Assert.True(invalidConfig.ConfigExists);
        Assert.False(invalidConfig.ConfigParseable);
        Assert.False(invalidConfig.IsHealthy);
        Assert.Contains("JSON", invalidConfig.Summary);

        // Invalid instruction markers (missing end marker).
        ws.Write("home/.claude.json", "{ \"theme\": \"dark\" }");
        string skillPath = Path.Combine(Home(ws), ".claude", "skills", "awaf", "SKILL.md");
        string skillText = File.ReadAllText(skillPath);
        File.WriteAllText(skillPath, skillText.Replace("<!-- awaf managed end -->", ""));
        var invalidInstruction = service.Diagnose("claude-code");
        Assert.Equal(AgentIntegrationDiagnosisStatus.InvalidInstruction, invalidInstruction!.Status);
        Assert.True(invalidInstruction.InstructionExists);
        Assert.False(invalidInstruction.InstructionBlockPresent);
        Assert.False(invalidInstruction.InstructionBlockIntact);
        Assert.Contains("托管标记", invalidInstruction.Summary);
    }

    [Fact]
    public void Repair_ReappliesAndVerifiesReadback_IsIdempotent_AndRejectsUnsafeTargets()
    {
        using var ws = new TempWorkspace("agent-repair");
        Directory.CreateDirectory(Path.Combine(Home(ws), ".claude"));
        string claudeJson = ws.Write("home/.claude.json", "{ \"keep\": true }");
        var service = NewService(ws);

        var initial = service.Diagnose("claude-code");
        Assert.Equal(AgentIntegrationDiagnosisStatus.NotConfigured, initial!.Status);

        var repaired = service.Repair("claude-code");
        Assert.True(repaired.Success, repaired.Message);
        Assert.True(repaired.Verified, repaired.Message);
        Assert.Equal("claude-code", repaired.TargetId);
        Assert.Equal(2, repaired.Changes.Count);
        Assert.NotNull(repaired.BackupDirectory);
        Assert.True(Directory.Exists(repaired.BackupDirectory));
        Assert.NotNull(repaired.Diagnosis);
        Assert.Equal(AgentIntegrationDiagnosisStatus.Healthy, repaired.Diagnosis!.Status);
        Assert.True(repaired.Diagnosis.IsHealthy);
        Assert.Contains("回读验证", repaired.VerificationMessage);
        var root = (JsonObject)JsonNode.Parse(File.ReadAllText(claudeJson))!;
        Assert.True(root["keep"]!.GetValue<bool>());
        Assert.Equal(ExePath, root["mcpServers"]!["awaf"]!["command"]!.GetValue<string>());
        Assert.Equal("--mcp", root["mcpServers"]!["awaf"]!["args"]![0]!.GetValue<string>());
        string skillPath = Path.Combine(Home(ws), ".claude", "skills", "awaf", "SKILL.md");
        Assert.Contains("awaf managed begin", File.ReadAllText(skillPath));

        // Already healthy: no changes and no duplicate backup directory.
        int backupFilesBefore = Directory.GetFiles(ws.PathOf("backups"), "*", SearchOption.AllDirectories).Length;
        var noop = service.Repair("claude-code");
        Assert.True(noop.Success, noop.Message);
        Assert.True(noop.Verified);
        Assert.Empty(noop.Changes);
        Assert.Null(noop.BackupDirectory);
        Assert.Equal(backupFilesBefore, Directory.GetFiles(ws.PathOf("backups"), "*", SearchOption.AllDirectories).Length);

        // New executable path: repair rewrites the stale command and verifies read-back.
        var moved = NewService(ws, UpdatedExePath);
        var stale = moved.Diagnose("claude-code");
        Assert.Equal(AgentIntegrationDiagnosisStatus.StaleExecutable, stale!.Status);
        var rewired = moved.Repair("claude-code");
        Assert.True(rewired.Success, rewired.Message);
        Assert.True(rewired.Verified);
        Assert.NotNull(rewired.BackupDirectory);
        Assert.Equal(AgentIntegrationDiagnosisStatus.Healthy, rewired.Diagnosis!.Status);
        var updatedRoot = (JsonObject)JsonNode.Parse(File.ReadAllText(claudeJson))!;
        Assert.Equal(UpdatedExePath, updatedRoot["mcpServers"]!["awaf"]!["command"]!.GetValue<string>());

        // Invalid config is never overwritten by repair.
        ws.Write("home/.claude.json", "{ invalid json");
        string preserved = File.ReadAllText(claudeJson);
        var invalid = service.Repair("claude-code");
        Assert.False(invalid.Success);
        Assert.False(invalid.Verified);
        Assert.Equal(AgentIntegrationDiagnosisStatus.InvalidConfig, invalid.Diagnosis!.Status);
        Assert.Equal(preserved, File.ReadAllText(claudeJson));

        // Not installed and unknown targets fail cleanly.
        var notInstalled = service.Repair("codex");
        Assert.False(notInstalled.Success);
        Assert.False(notInstalled.Verified);
        Assert.Contains("未检测到", notInstalled.Message);
        Assert.False(Directory.Exists(Path.Combine(Home(ws), ".codex")));

        var unknown = service.Repair("unknown-tool");
        Assert.False(unknown.Success);
        Assert.Null(unknown.Diagnosis);
        Assert.Contains("未知", unknown.Message);
    }

    [Fact]
    public void Backups_ListValidateAndRestore_WithSafetyBackupAndManifestValidation()
    {
        using var ws = new TempWorkspace("agent-backup-restore");
        Directory.CreateDirectory(Path.Combine(Home(ws), ".cursor"));
        string configPath = ws.Write("home/.cursor/mcp.json",
            """
            {
              "mcpServers": {
                "keep": { "command": "keep-server" }
              }
            }
            """);
        string original = Norm(File.ReadAllText(configPath));
        var service = NewService(ws);
        var apply = service.Apply("cursor");
        Assert.True(apply.Success, apply.Message);
        Assert.NotNull(apply.BackupDirectory);

        var backups = service.ListBackups("cursor");
        Assert.NotEmpty(backups);
        var latest = backups[0];
        Assert.Equal("cursor", latest.TargetId);
        Assert.Equal("config", latest.Role);
        Assert.Equal(configPath, latest.OriginalPath, ignoreCase: true);
        Assert.StartsWith(ws.PathOf("backups"), latest.BackupPath, StringComparison.OrdinalIgnoreCase);
        Assert.True(latest.SizeBytes > 0);
        Assert.True(latest.CreatedAt > DateTimeOffset.Now.AddHours(-1));
        Assert.Empty(service.ListBackups("unknown-tool"));
        Assert.NotEmpty(service.ListBackups("cursor"));

        // Mutate current config, then restore the specific backup file.
        ws.Write("home/.cursor/mcp.json", "{ \"mcpServers\": { \"awaf\": { \"command\": \"broken\" } } }");
        var restore = service.RestoreBackup(latest.BackupPath);
        Assert.True(restore.Success, restore.Message);
        Assert.Equal("cursor", restore.TargetId);
        Assert.Contains(configPath, restore.RestoredPaths);
        Assert.NotNull(restore.SafetyBackupDirectory);
        Assert.True(Directory.Exists(restore.SafetyBackupDirectory));
        Assert.Equal(original, Norm(File.ReadAllText(configPath)));
        Assert.NotNull(restore.Diagnosis);
        Assert.Equal(AgentIntegrationDiagnosisStatus.NeedsRepair, restore.Diagnosis!.Status);
        Assert.True(service.ListBackups("cursor").Count > backups.Count - 1);

        // Directory restore also works and is idempotent.
        var directoryRestore = service.RestoreBackup(apply.BackupDirectory!);
        Assert.True(directoryRestore.Success, directoryRestore.Message);
        Assert.Equal(original, Norm(File.ReadAllText(configPath)));
        var noopRestore = service.RestoreBackup(latest.BackupPath);
        Assert.True(noopRestore.Success, noopRestore.Message);
        Assert.Empty(noopRestore.RestoredPaths);

        // Paths outside the backup root are rejected.
        string outside = ws.Write("outside.json", "{ \"safe\": true }");
        var rejected = service.RestoreBackup(outside);
        Assert.False(rejected.Success);
        Assert.Contains("备份路径", rejected.Message);
        Assert.Equal("{ \"safe\": true }", File.ReadAllText(outside));
        string traversal = Path.Combine(ws.PathOf("backups"), "..", "outside.json");
        Assert.False(service.RestoreBackup(traversal).Success);

        // Tampered manifest pointing outside known Awaf config paths is rejected.
        string evilBackupDir = Path.Combine(ws.PathOf("backups"), "tampered-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(evilBackupDir);
        File.WriteAllText(Path.Combine(evilBackupDir, "cursor-config.json"), "{ \"pwn\": true }");
        string evilTarget = ws.PathOf("evil.txt");
        var tamperedManifest = new JsonObject
        {
            ["createdAt"] = DateTime.Now.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            ["files"] = new JsonArray(new JsonObject
            {
                ["originalPath"] = evilTarget,
                ["backupFile"] = "cursor-config.json",
            }),
        };
        File.WriteAllText(Path.Combine(evilBackupDir, "manifest.json"), tamperedManifest.ToJsonString());
        var tampered = service.RestoreBackup(Path.Combine(evilBackupDir, "cursor-config.json"));
        Assert.False(tampered.Success);
        Assert.False(File.Exists(evilTarget));
    }

    static int CountOccurrences(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }
}
