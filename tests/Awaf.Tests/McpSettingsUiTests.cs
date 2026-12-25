using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class McpSettingsUiTests
{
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
    public void Store_McpSettings_RoundTripsThroughPersistAndReload()
    {
        using var ws = new TempWorkspace("mcp-settings-store");
        string settingsPath = ws.PathOf("settings.json");
        string rootA = ws.Dir("root-a");
        string rootB = ws.Dir("root-b");

        using (var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false))
        {
            Assert.False(store.McpAllowWrite);
            Assert.False(store.McpAllowPermanentDelete);
            Assert.True(store.McpAuditEnabled);
            Assert.Empty(store.McpAllowedRoots);

            int version = store.McpSettingsVersion.Peek();
            store.SetMcpAllowWrite(true);
            Assert.True(store.McpAllowWrite);
            Assert.True(store.McpSettingsVersion.Peek() > version);

            version = store.McpSettingsVersion.Peek();
            store.SetMcpAllowPermanentDelete(true);
            Assert.True(store.McpAllowPermanentDelete);
            Assert.True(store.McpSettingsVersion.Peek() > version);

            version = store.McpSettingsVersion.Peek();
            store.SetMcpAuditEnabled(false);
            Assert.False(store.McpAuditEnabled);
            Assert.True(store.McpSettingsVersion.Peek() > version);
            Assert.True(store.McpAllowWrite);
            Assert.True(store.McpAllowPermanentDelete);

            Assert.True(store.TryAddMcpAllowedRoot("  \"" + rootA + "\"  ", out string error), error);
            Assert.Equal("", error);
            Assert.True(store.TryAddMcpAllowedRoot(rootB, out error), error);
            Assert.Equal([rootA, rootB], store.McpAllowedRoots);

            // An unrelated settings change persists the whole settings object and must keep MCP fields.
            store.SetLight(true);
            AwafSettings saved = SettingsStore.LoadReadOnly(settingsPath);
            Assert.True(saved.McpAllowWrite);
            Assert.True(saved.McpAllowPermanentDelete);
            Assert.False(saved.McpAuditEnabled);
            Assert.Equal([rootA, rootB], saved.McpAllowedRoots);
        }

        using (var reloaded = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false))
        {
            Assert.True(reloaded.McpAllowWrite);
            Assert.True(reloaded.McpAllowPermanentDelete);
            Assert.False(reloaded.McpAuditEnabled);
            Assert.Equal([rootA, rootB], reloaded.McpAllowedRoots);

            Assert.False(reloaded.RemoveMcpAllowedRootAt(-1));
            Assert.False(reloaded.RemoveMcpAllowedRootAt(2));
            Assert.True(reloaded.RemoveMcpAllowedRootAt(0));
            Assert.Equal([rootB], reloaded.McpAllowedRoots);

            // Another unrelated persist keeps the remaining roots and flags.
            reloaded.SetLight(false);
            AwafSettings saved = SettingsStore.LoadReadOnly(settingsPath);
            Assert.True(saved.McpAllowWrite);
            Assert.True(saved.McpAllowPermanentDelete);
            Assert.False(saved.McpAuditEnabled);
            Assert.Equal([rootB], saved.McpAllowedRoots);

            reloaded.ClearMcpAllowedRoots();
            Assert.Empty(reloaded.McpAllowedRoots);
            reloaded.ClearMcpAllowedRoots();
            Assert.Empty(SettingsStore.LoadReadOnly(settingsPath).McpAllowedRoots);
            AwafSettings afterClear = SettingsStore.LoadReadOnly(settingsPath);
            Assert.True(afterClear.McpAllowWrite);
            Assert.True(afterClear.McpAllowPermanentDelete);
            Assert.False(afterClear.McpAuditEnabled);
        }
    }

    [Fact]
    public void Store_McpAllowedRoots_ValidatesRejectsInvalidAndEnforcesCap()
    {
        using var ws = new TempWorkspace("mcp-settings-roots");
        string settingsPath = ws.PathOf("settings.json");
        string rootA = ws.Dir("root-a");
        using var store = new AwafStore(persist: false, settingsPath: settingsPath, restoreSession: false, autoLoad: false);

        Assert.False(store.TryAddMcpAllowedRoot(null, out string error));
        Assert.NotEqual("", error);
        Assert.False(store.TryAddMcpAllowedRoot("   ", out error));
        Assert.False(store.TryAddMcpAllowedRoot(@"relative\folder", out error));
        Assert.False(store.TryAddMcpAllowedRoot(ws.PathOf("does-not-exist"), out error));
        Assert.False(store.TryAddMcpAllowedRoot("awaf://library/downloads", out error));
        Assert.False(store.TryAddMcpAllowedRoot("awaf://recycle", out error));
        Assert.False(store.TryAddMcpAllowedRoot(@"Z:\awaf-no-such-root-" + Guid.NewGuid().ToString("N"), out error));
        Assert.Empty(store.McpAllowedRoots);

        Assert.True(store.TryAddMcpAllowedRoot(rootA, out error), error);
        Assert.False(store.TryAddMcpAllowedRoot(rootA + Path.DirectorySeparatorChar, out error));
        Assert.Contains("已在", error);
        Assert.False(store.TryAddMcpAllowedRoot(rootA.ToUpperInvariant(), out error));
        Assert.Single(store.McpAllowedRoots);

        for (int i = 1; i < AwafSettings.MaxMcpAllowedRoots; i++)
        {
            string dir = ws.Dir("roots/r" + i);
            Assert.True(store.TryAddMcpAllowedRoot(dir, out error), error);
        }
        Assert.Equal(AwafSettings.MaxMcpAllowedRoots, store.McpAllowedRoots.Count);
        string extra = ws.Dir("roots/extra");
        Assert.False(store.TryAddMcpAllowedRoot(extra, out error));
        Assert.Contains(AwafSettings.MaxMcpAllowedRoots.ToString(), error);
        Assert.Equal(AwafSettings.MaxMcpAllowedRoots, store.McpAllowedRoots.Count);

        store.SetMcpAllowWrite(true);
        store.SetMcpAllowPermanentDelete(true);
        store.SetMcpAuditEnabled(false);
        Assert.True(store.McpAllowWrite);
        Assert.True(store.McpAllowPermanentDelete);
        Assert.False(store.McpAuditEnabled);
        Assert.True(store.McpSettingsVersion.Peek() > 0);

        store.ClearMcpAllowedRoots();
        Assert.Empty(store.McpAllowedRoots);
        Assert.False(store.RemoveMcpAllowedRootAt(0));
        Assert.False(File.Exists(settingsPath));
    }

    [Fact]
    public void Headless_SettingsMcpPolicy_TogglesAndRootEditorUpdateStoreAndFile()
    {
        using var ws = new TempWorkspace("mcp-settings-ui");
        string settingsPath = ws.PathOf("settings.json");
        string rootA = ws.Dir("root-a");
        string rootB = ws.Dir("root-b");
        string missing = ws.PathOf("missing-dir");

        using var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false);
        using var app = HeadlessApp.Start(store);
        store.OpenSettings("ai");
        app.Pump(4);

        Assert.NotNull(app.FindById("settings-agent-section"));
        var card = app.RequireById("mcp-policy-card");
        Assert.Contains("agent-card", card.Classes);
        Assert.Contains("mcp-policy-card", card.Classes);
        Assert.NotNull(app.FindById("mcp-policy-title"));
        Assert.NotNull(app.FindById("mcp-command"));
        Assert.Equal("Awaf.exe --mcp", app.RequireById("mcp-command").TextContent);
        Assert.NotNull(app.FindById("mcp-copy-command"));
        Assert.NotNull(app.FindById("mcp-ledger-path"));
        Assert.Contains("ledger.jsonl", app.RequireById("mcp-ledger-path").TextContent);
        Assert.NotNull(app.FindById("mcp-roots-empty"));
        Assert.NotNull(app.FindById("mcp-root-input"));
        Assert.NotNull(app.FindById("mcp-root-add"));
        Assert.NotNull(app.FindById("mcp-protected-note"));
        Assert.NotNull(app.FindById("settings-mcp-allow-write"));
        Assert.NotNull(app.FindById("settings-mcp-allow-permanent-delete"));
        Assert.NotNull(app.FindById("settings-mcp-audit"));

        // Defaults: write off, permanent off + disabled/greyed, audit on.
        Element allowWrite = app.RequireById("settings-mcp-allow-write");
        Assert.DoesNotContain("is-on", allowWrite.Classes);
        Assert.Equal("false", allowWrite.GetAttribute("aria-checked"));
        Element permanent = app.RequireById("settings-mcp-allow-permanent-delete");
        Assert.Contains("disabled", permanent.Classes);
        Assert.Equal("true", permanent.GetAttribute("aria-disabled"));
        Assert.Equal("false", permanent.GetAttribute("aria-checked"));
        var audit = app.RequireById("settings-mcp-audit");
        Assert.Contains("is-on", audit.Classes);
        Assert.Equal("true", audit.GetAttribute("aria-checked"));
        Assert.Empty(store.McpAllowedRoots);

        // Enabling write persists immediately and unlocks permanent delete.
        ClickSetting(app, "settings-mcp-allow-write");
        Assert.True(store.McpAllowWrite);
        Assert.Contains("is-on", app.RequireById("settings-mcp-allow-write").Classes);
        Assert.Equal("true", app.RequireById("settings-mcp-allow-write").GetAttribute("aria-checked"));
        Assert.True(SettingsStore.LoadReadOnly(settingsPath).McpAllowWrite);
        Assert.NotNull(app.FindById("settings-mcp-allow-write"));

        Element unlockedPermanent = app.RequireById("settings-mcp-allow-permanent-delete");
        Assert.DoesNotContain("disabled", unlockedPermanent.Classes);
        ClickSetting(app, "settings-mcp-allow-permanent-delete");
        Assert.True(store.McpAllowPermanentDelete);
        Assert.Contains("is-on", app.RequireById("settings-mcp-allow-permanent-delete").Classes);
        Assert.True(SettingsStore.LoadReadOnly(settingsPath).McpAllowPermanentDelete);

        // Audit toggle off persists.
        ClickSetting(app, "settings-mcp-audit");
        Assert.False(store.McpAuditEnabled);
        Assert.DoesNotContain("is-on", app.RequireById("settings-mcp-audit").Classes);
        Assert.Equal("false", app.RequireById("settings-mcp-audit").GetAttribute("aria-checked"));
        Assert.False(SettingsStore.LoadReadOnly(settingsPath).McpAuditEnabled);

        // Add an allowed root by typing into the real input and clicking add.
        ScrollTo(app, "mcp-root-input");
        app.Click(app.RequireById("mcp-root-input"));
        app.Pump(1);
        app.SendText(rootA);
        app.Pump(2);
        Assert.Equal(rootA, store.McpRootInput);
        ClickSetting(app, "mcp-root-add");
        Assert.Equal([rootA], store.McpAllowedRoots);
        Assert.Equal("", store.McpRootInput);
        Assert.Equal(rootA, app.RequireById("mcp-root-path-0").TextContent);
        Assert.NotNull(app.FindById("mcp-root-remove-0"));
        Assert.Null(app.FindById("mcp-roots-empty"));
        Assert.Equal([rootA], SettingsStore.LoadReadOnly(settingsPath).McpAllowedRoots);

        // Invalid missing folder is rejected with inline error, leaves existing roots intact.
        ScrollTo(app, "mcp-root-input");
        app.Click(app.RequireById("mcp-root-input"));
        app.Pump(1);
        app.SendText(missing);
        app.Pump(2);
        Assert.Equal(missing, store.McpRootInput);
        ClickSetting(app, "mcp-root-add");
        Assert.Equal([rootA], store.McpAllowedRoots);
        Element rootError = app.RequireById("mcp-root-error");
        Assert.Contains("不存在", rootError.TextContent);
        Assert.Equal(NoticeKind.Warning, store.Notice.Peek()?.Kind);

        // Editing clears the inline error; add second root.
        store.SetMcpRootDraft("");
        app.Pump(2);
        Assert.Null(app.FindById("mcp-root-error"));
        ScrollTo(app, "mcp-root-input");
        app.Click(app.RequireById("mcp-root-input"));
        app.Pump(1);
        app.SendText(rootB);
        app.Pump(2);
        ClickSetting(app, "mcp-root-add");
        Assert.Equal([rootA, rootB], store.McpAllowedRoots);
        Assert.Equal(rootA, app.RequireById("mcp-root-path-0").TextContent);
        Assert.Equal(rootB, app.RequireById("mcp-root-path-1").TextContent);

        // Remove the first root through its icon button.
        ClickSetting(app, "mcp-root-remove-0");
        Assert.Equal([rootB], store.McpAllowedRoots);
        Assert.Equal(rootB, app.RequireById("mcp-root-path-0").TextContent);
        Assert.Null(app.FindById("mcp-root-path-1"));
        Assert.Equal([rootB], SettingsStore.LoadReadOnly(settingsPath).McpAllowedRoots);

        // Pressing Enter in the input submits the root as well.
        ScrollTo(app, "mcp-root-input");
        app.Click(app.RequireById("mcp-root-input"));
        app.Pump(1);
        app.SendText(rootA);
        app.Pump(2);
        Assert.Equal(rootA, store.McpRootInput);
        app.PressKey(PhysicalKey.Enter);
        app.Pump(3);
        Assert.Equal([rootB, rootA], store.McpAllowedRoots);
        Assert.Equal("", store.McpRootInput);

        // Clear button removes all roots and persists.
        ClickSetting(app, "mcp-roots-clear");
        Assert.Empty(store.McpAllowedRoots);
        Assert.NotNull(app.FindById("mcp-roots-empty"));
        Assert.Null(app.FindById("mcp-root-path-0"));
        Assert.Empty(SettingsStore.LoadReadOnly(settingsPath).McpAllowedRoots);

        // Disabling write greys out permanent delete but does not silently change its stored value.
        ClickSetting(app, "settings-mcp-allow-write");
        Assert.False(store.McpAllowWrite);
        Assert.False(SettingsStore.LoadReadOnly(settingsPath).McpAllowWrite);
        Assert.True(store.McpAllowPermanentDelete);
        Element lockedPermanent = app.RequireById("settings-mcp-allow-permanent-delete");
        Assert.Contains("disabled", lockedPermanent.Classes);
        Assert.Equal("true", lockedPermanent.GetAttribute("aria-disabled"));
        Assert.Contains("is-on", lockedPermanent.Classes);
        Assert.Equal("true", lockedPermanent.GetAttribute("aria-checked"));
        ClickSetting(app, "settings-mcp-allow-permanent-delete");
        Assert.True(store.McpAllowPermanentDelete);

        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Store_McpClientPolicies_ValidatePersistRemoveAndClear()
    {
        using var ws = new TempWorkspace("mcp-client-policies-store");
        string settingsPath = ws.PathOf("settings.json");
        string rootA = ws.Dir("client-root-a");
        string rootB = ws.Dir("client-root-b");
        string missing = ws.PathOf("missing-client-root");

        using (var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false))
        {
            Assert.Empty(store.McpClientPolicies);
            Assert.Equal("", store.McpClientInput);
            Assert.Equal("", store.McpClientRootsInput);
            Assert.False(store.McpClientAllowWriteDraft);
            Assert.False(store.McpClientAllowPermanentDeleteDraft);
            Assert.Equal("", store.McpClientError.Value);

            Assert.False(store.TryAddMcpClientPolicy(null, true, false, null, out string error));
            Assert.NotEqual("", error);
            Assert.NotEqual("", store.McpClientError.Value);
            store.SetMcpClientDraft("x");
            Assert.Equal("", store.McpClientError.Value);
            store.SetMcpClientDraft("");
            Assert.False(store.TryAddMcpClientPolicy("   ", true, false, null, out error));
            Assert.False(store.TryAddMcpClientPolicy(new string('a', AwafSettings.MaxMcpClientPatternLength + 1), true, false, null, out error));
            Assert.Contains(AwafSettings.MaxMcpClientPatternLength.ToString(), error);
            Assert.False(store.TryAddMcpClientPolicy("Codex", true, false, "relative-folder", out error));
            Assert.False(store.TryAddMcpClientPolicy("Codex", true, false, missing, out error));
            Assert.Contains("不存在", error);
            Assert.False(store.TryAddMcpClientPolicy("Codex", true, false, "awaf://recycle", out error));
            Assert.Empty(store.McpClientPolicies);

            int version = store.McpSettingsVersion.Peek();
            Assert.True(store.TryAddMcpClientPolicy("  Codex*  ", true, true, $" {rootA} ; {rootB} ; {rootA} ", out error), error);
            Assert.Equal("", error);
            Assert.Equal("", store.McpClientError.Value);
            var rule = Assert.Single(store.McpClientPolicies);
            Assert.Equal("Codex*", rule.ClientPattern);
            Assert.True(rule.AllowWrite);
            Assert.True(rule.AllowPermanentDelete);
            Assert.Equal([rootA, rootB], rule.AllowedRoots);
            Assert.True(store.McpSettingsVersion.Peek() > version);
            AwafSettings saved = SettingsStore.LoadReadOnly(settingsPath);
            var savedRule = Assert.Single(saved.McpClientPolicies);
            Assert.Equal("Codex*", savedRule.ClientPattern);
            Assert.Equal([rootA, rootB], savedRule.AllowedRoots);

            // Duplicate patterns are rejected case-insensitively and do not clobber existing rules.
            Assert.False(store.TryAddMcpClientPolicy("codex*", false, false, null, out error));
            Assert.Contains("已存在", error);
            Assert.Single(store.McpClientPolicies);

            Assert.True(store.TryAddMcpClientPolicy("claude-code", false, false, "", out error), error);
            Assert.Equal(2, store.McpClientPolicies.Count);
            Assert.False(store.RemoveMcpClientPolicyAt(-1));
            Assert.False(store.RemoveMcpClientPolicyAt(5));
            Assert.True(store.RemoveMcpClientPolicyAt(0));
            Assert.Single(store.McpClientPolicies);
            Assert.Equal("claude-code", store.McpClientPolicies[0].ClientPattern);
            Assert.Equal("claude-code", Assert.Single(SettingsStore.LoadReadOnly(settingsPath).McpClientPolicies).ClientPattern);

            // Fill to the cap; the next rule is rejected.
            for (int i = store.McpClientPolicies.Count; i < AwafSettings.MaxMcpClientPolicies; i++)
                Assert.True(store.TryAddMcpClientPolicy("ai-" + i, i % 2 == 0, false, null, out error), error);
            Assert.Equal(AwafSettings.MaxMcpClientPolicies, store.McpClientPolicies.Count);
            Assert.False(store.TryAddMcpClientPolicy("overflow-ai", true, false, null, out error));
            Assert.Contains(AwafSettings.MaxMcpClientPolicies.ToString(), error);
            Assert.Equal(AwafSettings.MaxMcpClientPolicies, store.McpClientPolicies.Count);

            store.ClearMcpClientPolicies();
            Assert.Empty(store.McpClientPolicies);
            Assert.Empty(SettingsStore.LoadReadOnly(settingsPath).McpClientPolicies);
            store.ClearMcpClientPolicies();
        }

        using (var reloaded = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false))
        {
            Assert.Empty(reloaded.McpClientPolicies);
            Assert.True(reloaded.TryAddMcpClientPolicy("reloaded-ai", false, false, rootA, out string error), error);
            Assert.Single(reloaded.McpClientPolicies);
            Assert.Equal([rootA], reloaded.McpClientPolicies[0].AllowedRoots);
            reloaded.SetLight(true);
            var persisted = Assert.Single(SettingsStore.LoadReadOnly(settingsPath).McpClientPolicies);
            Assert.Equal("reloaded-ai", persisted.ClientPattern);
            Assert.Equal([rootA], persisted.AllowedRoots);
        }
    }

    [Fact]
    public void Headless_SettingsMcpClientPolicies_AddValidateRemoveClearAndPersist()
    {
        using var ws = new TempWorkspace("mcp-client-policies-ui");
        string settingsPath = ws.PathOf("settings.json");
        string rootA = ws.Dir("client-root-a");
        string rootB = ws.Dir("client-root-b");
        string missing = ws.PathOf("missing-client-root");

        using var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false);
        using var app = HeadlessApp.Start(store);
        store.OpenSettings("ai");
        app.Pump(4);

        Assert.NotNull(app.FindById("settings-mcp-clients"));
        Assert.NotNull(app.FindById("settings-mcp-clients-empty"));
        Assert.NotNull(app.FindById("settings-mcp-clients-desc"));
        Assert.NotNull(app.FindById("settings-mcp-client-input"));
        Assert.NotNull(app.FindById("settings-mcp-client-roots-input"));
        Assert.NotNull(app.FindById("settings-mcp-client-add"));
        Assert.NotNull(app.FindById("settings-mcp-client-hint"));
        Element draftWrite = app.RequireById("settings-mcp-client-allow-write");
        Element draftPermanent = app.RequireById("settings-mcp-client-allow-permanent-delete");
        Assert.Equal("false", draftWrite.GetAttribute("aria-checked"));
        Assert.Equal("false", draftPermanent.GetAttribute("aria-checked"));
        Assert.Contains("disabled", draftPermanent.Classes);
        Assert.Equal("true", draftPermanent.GetAttribute("aria-disabled"));

        // Draft toggles update store/render and unlock permanent delete once write is enabled.
        ClickSetting(app, "settings-mcp-client-allow-write");
        Assert.True(store.McpClientAllowWriteDraft);
        Assert.Equal("true", app.RequireById("settings-mcp-client-allow-write").GetAttribute("aria-checked"));
        Assert.DoesNotContain("disabled", app.RequireById("settings-mcp-client-allow-permanent-delete").Classes);
        ClickSetting(app, "settings-mcp-client-allow-permanent-delete");
        Assert.True(store.McpClientAllowPermanentDeleteDraft);
        Assert.Equal("true", app.RequireById("settings-mcp-client-allow-permanent-delete").GetAttribute("aria-checked"));

        // Type pattern + optional roots, then add.
        ScrollTo(app, "settings-mcp-client-input");
        app.Click(app.RequireById("settings-mcp-client-input"));
        app.Pump(1);
        app.SendText("Codex*");
        app.Pump(2);
        Assert.Equal("Codex*", store.McpClientInput);
        ScrollTo(app, "settings-mcp-client-roots-input");
        app.Click(app.RequireById("settings-mcp-client-roots-input"));
        app.Pump(1);
        app.SendText(rootA + ";" + rootB);
        app.Pump(2);
        Assert.Equal(rootA + ";" + rootB, store.McpClientRootsInput);
        ClickSetting(app, "settings-mcp-client-add");

        var created = Assert.Single(store.McpClientPolicies);
        Assert.Equal("Codex*", created.ClientPattern);
        Assert.True(created.AllowWrite);
        Assert.True(created.AllowPermanentDelete);
        Assert.Equal([rootA, rootB], created.AllowedRoots);
        Assert.Equal("", store.McpClientInput);
        Assert.Equal("", store.McpClientRootsInput);
        Assert.False(store.McpClientAllowWriteDraft);
        Assert.False(store.McpClientAllowPermanentDeleteDraft);
        Assert.Null(app.FindById("settings-mcp-clients-empty"));
        Assert.NotNull(app.FindById("settings-mcp-client-row-0"));
        string label = app.RequireById("settings-mcp-client-label-0").TextContent;
        Assert.Contains("Codex*", label);
        Assert.Contains("允许写入", label);
        Assert.Contains("允许永久删除", label);
        Assert.Contains(rootA, label);
        Assert.NotNull(app.FindById("settings-mcp-client-remove-0"));
        Assert.NotNull(app.FindById("settings-mcp-client-clear"));
        var persisted = Assert.Single(SettingsStore.LoadReadOnly(settingsPath).McpClientPolicies);
        Assert.Equal("Codex*", persisted.ClientPattern);
        Assert.Equal([rootA, rootB], persisted.AllowedRoots);

        // Blank pattern shows an inline error without adding a rule; editing clears the error.
        ClickSetting(app, "settings-mcp-client-add");
        Assert.Single(store.McpClientPolicies);
        Assert.NotNull(app.FindById("settings-mcp-client-error"));
        Assert.Equal(NoticeKind.Warning, store.Notice.Peek()?.Kind);
        ScrollTo(app, "settings-mcp-client-input");
        app.Click(app.RequireById("settings-mcp-client-input"));
        app.Pump(1);
        app.SendText("x");
        app.Pump(2);
        Assert.Null(app.FindById("settings-mcp-client-error"));
        Assert.Equal("x", store.McpClientInput);

        // A non-existent rule root is rejected inline and leaves existing rules intact.
        store.SetMcpClientDraft("claude-code");
        store.SetMcpClientAllowWriteDraft(false);
        store.SetMcpClientAllowPermanentDeleteDraft(false);
        store.SetMcpClientRootsDraft(missing);
        app.Pump(2);
        ClickSetting(app, "settings-mcp-client-add");
        Assert.Single(store.McpClientPolicies);
        Assert.Contains("不存在", app.RequireById("settings-mcp-client-error").TextContent);
        Assert.Equal(NoticeKind.Warning, store.Notice.Peek()?.Kind);

        // Adding a read-only rule with inherited roots renders its summary and persists.
        store.SetMcpClientRootsDraft("");
        store.SetMcpClientDraft("claude-code");
        app.Pump(2);
        ClickSetting(app, "settings-mcp-client-add");
        Assert.Equal(2, store.McpClientPolicies.Count);
        Assert.Null(app.FindById("settings-mcp-client-error"));
        string secondLabel = app.RequireById("settings-mcp-client-label-1").TextContent;
        Assert.Contains("claude-code", secondLabel);
        Assert.Contains("只读", secondLabel);
        Assert.Contains("沿用全局", secondLabel);
        Assert.Equal(2, SettingsStore.LoadReadOnly(settingsPath).McpClientPolicies.Count);

        // Remove first row via its remove button.
        ClickSetting(app, "settings-mcp-client-remove-0");
        var remaining = Assert.Single(store.McpClientPolicies);
        Assert.Equal("claude-code", remaining.ClientPattern);
        Assert.Equal("claude-code", app.RequireById("settings-mcp-client-label-0").TextContent.Split(' ')[0]);
        Assert.Null(app.FindById("settings-mcp-client-row-1"));
        Assert.Equal("claude-code", Assert.Single(SettingsStore.LoadReadOnly(settingsPath).McpClientPolicies).ClientPattern);

        // Clear all rules and persist the empty list.
        ClickSetting(app, "settings-mcp-client-clear");
        Assert.Empty(store.McpClientPolicies);
        Assert.NotNull(app.FindById("settings-mcp-clients-empty"));
        Assert.Null(app.FindById("settings-mcp-client-row-0"));
        Assert.Empty(SettingsStore.LoadReadOnly(settingsPath).McpClientPolicies);

        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
