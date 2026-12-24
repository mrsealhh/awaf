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
        store.OpenSettings();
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
}
