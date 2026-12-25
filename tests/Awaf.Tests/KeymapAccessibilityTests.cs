using System.Reflection;
using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;
using CoreKeyGesture = Awaf.Core.KeyGesture;

namespace Awaf.Tests;

public sealed class KeymapAccessibilityTests
{
    static AwafStore NewStore(bool persist = false, string? settingsPath = null, string? indexDirectory = null)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: persist, settingsPath: settingsPath, restoreSession: false, autoLoad: false, indexDirectory: indexDirectory);
    }

    static string MakeData(TempWorkspace ws)
    {
        string data = ws.Dir("profile/data");
        ws.Dir("profile/data/Projects");
        ws.Write("profile/data/Projects/inside.txt", "inside");
        ws.Write("profile/data/Alpha.txt", "alpha body");
        ws.Write("profile/data/note.txt", "hello note");
        return data;
    }

    static string? Attr(Element element, string name)
    {
        foreach (var pair in element.Attributes)
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                return pair.Value;
        return null;
    }

    static bool HasAttr(Element element, string name, string value) =>
        string.Equals(Attr(element, name), value, StringComparison.Ordinal);

    static string NodeText(Element element)
    {
        foreach (string name in new[] { "Text", "Content", "Value", "TextContent" })
        {
            var property = element.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property?.GetValue(element) is string value && value.Length > 0) return value;
        }
        return "";
    }

    static Element FindByClass(HeadlessApp app, string cls) =>
        app.Descendants().First(e => e.Classes.Contains(cls));

    static string TextUnder(HeadlessApp app, Element root) =>
        string.Join("\n", app.Descendants().Where(e => root.IsInclusiveAncestorOf(e)).Select(NodeText).Where(s => s.Length > 0));

    static void ScrollTo(HeadlessApp app, string id)
    {
        var target = app.RequireById(id);
        var scroll = app.Descendants().FirstOrDefault(e => e.Classes.Contains("settings-scroll"));
        var controller = scroll?.ScrollController ?? scroll?.GetScrollContainer();
        if (scroll is null || controller is null) return;
        double desired = target.BoundingRect.Y + controller.OffsetY - scroll.BoundingRect.Y - 180;
        desired = Math.Clamp(desired, 0, Math.Max(0, controller.MaxOffset.Y));
        _ = controller.ScrollTo(controller.OffsetX, desired, ScrollAnimation.Instant);
        app.Pump(3);
    }

    static void ClickSetting(HeadlessApp app, string id)
    {
        ScrollTo(app, id);
        app.Click(app.RequireById(id));
        app.Pump(3);
    }

    [Fact]
    public void KeyGesture_Normalize_IsCaseInsensitiveAndFormatsDisplay()
    {
        Assert.True(CoreKeyGesture.TryNormalize("  ctrl + SHIFT + s ", out string normalized, out _));
        Assert.Equal("Ctrl+Shift+S", normalized);
        Assert.Equal("Ctrl + Shift + S", CoreKeyGesture.FormatDisplay(normalized));
        Assert.True(CoreKeyGesture.TryNormalize("control+alt+p", out string ctrlAlt, out _));
        Assert.Equal("Ctrl+Alt+P", ctrlAlt);
        Assert.True(CoreKeyGesture.TryNormalize("Alt+Left", out string left, out _));
        Assert.Equal("Alt+Left", left);
        Assert.True(CoreKeyGesture.TryNormalize("Alt+ArrowRight", out string right, out _));
        Assert.Equal("Alt+Right", right);
        Assert.False(CoreKeyGesture.TryNormalize("Esc", out _, out _));
    }

    [Fact]
    public void KeyGesture_SupportsPunctuationNamedKeysAndFunctionKeys()
    {
        foreach (string raw in new[] { "Ctrl+,", "Alt+Left", "Ctrl+Tab", "Space", "Delete", "Shift+Delete", "F1", "F12", "Ctrl+Shift+Tab", "Alt+Enter", "Ctrl+=", "Ctrl+?" })
        {
            Assert.True(CoreKeyGesture.TryNormalize(raw, out string normalized, out string error), $"{raw}: {error}");
            Assert.False(string.IsNullOrWhiteSpace(normalized));
        }
        Assert.True(CoreKeyGesture.TryNormalize("Ctrl+,", out string comma, out _));
        Assert.Equal("Ctrl+,", comma);
        Assert.Equal("Ctrl + ,", CoreKeyGesture.FormatDisplay(comma));
        Assert.True(CoreKeyGesture.TryNormalize("Ctrl+?", out string slash, out _));
        Assert.Equal("Ctrl+/", slash);
    }

    [Fact]
    public void KeyGesture_RejectsModifierOnlyUnknownEmptyAndReservedPureKeys()
    {
        foreach (string raw in new[] { "", "   ", "Ctrl", "Ctrl+Shift", "Alt", "Shift+Alt", "Foo+K", "Ctrl+Foo", "Ctrl+A+B", "F13", "Ctrl++" })
        {
            Assert.False(CoreKeyGesture.TryNormalize(raw, out _, out string error), raw);
            Assert.False(string.IsNullOrWhiteSpace(error), raw);
        }
        foreach (string raw in new[] { "A", "r", "1", ",", "Enter", "Escape", "Tab", "Backspace", "Left", "Home", "PageDown" })
        {
            Assert.False(CoreKeyGesture.TryNormalize(raw, out _, out string error), raw);
            Assert.Contains("保留键", error);
        }
        Assert.True(CoreKeyGesture.TryNormalize("F5", out string f5, out _));
        Assert.Equal("F5", f5);
        Assert.True(CoreKeyGesture.TryNormalize("Delete", out string del, out _));
        Assert.Equal("Delete", del);
        Assert.True(CoreKeyGesture.TryNormalize("Space", out string space, out _));
        Assert.Equal("Space", space);
    }

    [Fact]
    public void Catalog_ExposesUniqueIdsDefaultsGroupsAndLegacyAliases()
    {
        Assert.True(ShortcutCatalog.Actions.Count >= 36);
        Assert.Equal(ShortcutCatalog.Actions.Count, ShortcutCatalog.Actions.Select(a => a.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(ShortcutCatalog.Actions.Count, ShortcutCatalog.Actions.Select(a => a.DefaultGesture).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var group in Enum.GetValues<ShortcutGroup>())
            Assert.Contains(ShortcutCatalog.Actions, a => a.Group == group);
        foreach (var action in ShortcutCatalog.Actions)
            Assert.True(CoreKeyGesture.TryNormalize(action.DefaultGesture, out string normalized, out _) && normalized == action.DefaultGesture, action.Id);

        string[] expectedDefaults =
        {
            "palette=Ctrl+K", "quick-search=Ctrl+Shift+S", "focus-search=Ctrl+F", "recursive-search=Ctrl+Shift+F",
            "refresh=F5", "back=Alt+Left", "forward=Alt+Right", "up=Alt+Up", "new-folder=Ctrl+Shift+N",
            "rename=F2", "copy=Ctrl+C", "cut=Ctrl+X", "paste=Ctrl+V", "undo=Ctrl+Z", "redo=Ctrl+Y",
            "properties=Alt+Enter", "delete=Delete", "delete-permanent=Shift+Delete", "select-all=Ctrl+A",
            "toggle-hidden=Ctrl+Shift+H", "history=Ctrl+Shift+O", "quick-look=Space",
            "view-details=Ctrl+1", "view-icons=Ctrl+2", "view-list=Ctrl+3", "view-photos=Ctrl+4", "view-columns=Ctrl+5",
            "new-tab=Ctrl+T", "close-tab=Ctrl+W", "next-tab=Ctrl+Tab", "prev-tab=Ctrl+Shift+Tab",
            "pin-folder=Ctrl+D", "settings=Ctrl+,", "help=F1", "address=Ctrl+L",
        };
        foreach (string pair in expectedDefaults)
        {
            string[] parts = pair.Split('=');
            Assert.Equal(parts[1], ShortcutCatalog.Find(parts[0])!.DefaultGesture);
        }
        Assert.False(string.IsNullOrWhiteSpace(ShortcutCatalog.Find("task-center")!.DefaultGesture));
        Assert.Contains("Ctrl+Shift+P", ShortcutCatalog.Find("palette")!.FixedAliases);
        Assert.Contains("Ctrl+Shift+Z", ShortcutCatalog.Find("redo")!.FixedAliases);
        Assert.Contains("Backspace", ShortcutCatalog.Find("up")!.FixedAliases);
    }

    [Fact]
    public void Settings_NormalizeOverrides_DropsUnknownInvalidDefaultAndConflicts()
    {
        var settings = new AwafSettings
        {
            ShortcutOverrides = new Dictionary<string, string>
            {
                ["refresh"] = "ctrl+r",
                ["unknown-action"] = "Ctrl+U",
                ["quick-search"] = "Alt+Q",
                ["rename"] = "F2",             // equals own default -> dropped
                ["back"] = "Ctrl+C",           // conflicts with copy default -> dropped
                ["cut"] = "Ctrl+Shift+P",      // fixed palette alias -> dropped
                ["paste"] = "R",               // reserved pure key -> dropped
                ["copy"] = "not a key",        // invalid -> dropped
                ["settings"] = "",             // empty -> dropped
            },
        };
        settings.Normalize();
        Assert.Equal(1, settings.ShortcutConfigVersion);
        Assert.Equal(2, settings.ShortcutOverrides.Count);
        Assert.Equal("Ctrl+R", settings.ShortcutOverrides["refresh"]);
        Assert.Equal("Alt+Q", settings.ShortcutOverrides["quick-search"]);
        Assert.False(settings.ShortcutOverrides.ContainsKey("rename"));
        Assert.False(settings.ShortcutOverrides.ContainsKey("back"));
        Assert.False(settings.ShortcutOverrides.ContainsKey("cut"));
    }

    [Fact]
    public void Settings_NormalizeOverrides_DuplicateGestureKeepsFirstInCatalogOrder()
    {
        var settings = new AwafSettings
        {
            ShortcutOverrides = new Dictionary<string, string>
            {
                ["refresh"] = "Ctrl+R",
                ["back"] = "ctrl+r",
            },
        };
        settings.Normalize();
        Assert.Equal("Ctrl+R", settings.ShortcutOverrides["back"]);
        Assert.False(settings.ShortcutOverrides.ContainsKey("refresh"));
        Assert.Single(settings.ShortcutOverrides);
    }

    [Fact]
    public void Settings_ShortcutOverrides_CloneIsDeepAndLegacyJsonDefaults()
    {
        var settings = new AwafSettings { ShortcutOverrides = new Dictionary<string, string> { ["refresh"] = "Ctrl+R" } };
        var clone = settings.Clone();
        clone.ShortcutOverrides["refresh"] = "Ctrl+E";
        clone.ShortcutOverrides["back"] = "Alt+B";
        Assert.Equal("Ctrl+R", settings.ShortcutOverrides["refresh"]);
        Assert.DoesNotContain("back", settings.ShortcutOverrides.Keys);

        using var ws = new TempWorkspace("keymap-legacy");
        string path = ws.Write("settings.json", "{\"SchemaVersion\":1,\"IsLight\":true}");
        var loaded = SettingsStore.Load(path);
        Assert.True(loaded.IsLight);
        Assert.Equal(1, loaded.ShortcutConfigVersion);
        Assert.NotNull(loaded.ShortcutOverrides);
        Assert.Empty(loaded.ShortcutOverrides);

        string bad = ws.Write("bad-settings.json", "{\"ShortcutOverrides\":{\"refresh\":\"Ctrl+R\",\"nope\":\"Ctrl+Q\",\"back\":\"Ctrl+C\"}}");
        var loadedBad = SettingsStore.Load(bad);
        Assert.Single(loadedBad.ShortcutOverrides);
        Assert.Equal("Ctrl+R", loadedBad.ShortcutOverrides["refresh"]);
    }

    [Fact]
    public void Store_DefaultBindingsAreUnchangedAndEmptyOverrides()
    {
        using var store = NewStore();
        Assert.Equal(AwafSettings.CurrentShortcutConfigVersion, store.ShortcutConfigVersion);
        Assert.Empty(store.ShortcutOverrides);
        foreach (var action in ShortcutCatalog.Actions)
        {
            Assert.Equal(action.DefaultGesture, store.EffectiveShortcut(action.Id));
            Assert.Equal(CoreKeyGesture.FormatDisplay(action.DefaultGesture), store.EffectiveShortcutDisplay(action.Id));
            Assert.False(store.IsShortcutOverridden(action.Id));
        }
        Assert.Equal("Ctrl + Shift + S", store.EffectiveShortcutDisplay("quick-search"));
        Assert.Equal("Ctrl + ,", store.EffectiveShortcutDisplay("settings"));
    }

    [Fact]
    public void Store_RemapRefresh_DisablesF5AndEnablesCtrlR()
    {
        using var ws = new TempWorkspace("keymap-refresh");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        Assert.True(store.SetShortcut("refresh", "Ctrl+R", out string error), error);
        Assert.Equal("Ctrl+R", store.EffectiveShortcut("refresh"));
        // Drain any initial file-watcher debounce (320 ms) before measuring manual refresh activity.
        DateTime before = store.Listing.Peek().LoadedAt;
        for (int i = 0; i < 24; i++)
        {
            Thread.Sleep(50);
            app.Pump(3);
            DateTime current = store.Listing.Peek().LoadedAt;
            if (current != before && !store.Listing.Peek().Loading)
            {
                before = current;
                i = 0;
            }
        }
        before = store.Listing.Peek().LoadedAt;
        Thread.Sleep(20);
        app.PressKey(PhysicalKey.F5);
        app.Pump(5);
        Assert.Equal(before, store.Listing.Peek().LoadedAt);
        app.PressKey(PhysicalKey.KeyR, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => store.Listing.Peek().LoadedAt > before && !store.Listing.Peek().Loading));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Store_RemapQuickSearch_AltQWorksAndOldShortcutDisabled()
    {
        using var ws = new TempWorkspace("keymap-quicksearch");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        Assert.True(store.SetShortcut("quick-search", "Alt+Q", out string error), error);
        app.PressKey(PhysicalKey.KeyS, KeyModifiers.Control | KeyModifiers.Shift);
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
        app.PressKey(PhysicalKey.KeyQ, KeyModifiers.Alt);
        app.Pump(3);
        Assert.True(store.QuickSearchOpen.Peek());
        // Toggle closed with the remapped key while the overlay input is focused.
        app.PressKey(PhysicalKey.KeyQ, KeyModifiers.Alt);
        app.Pump(3);
        Assert.False(store.QuickSearchOpen.Peek());
    }

    [Fact]
    public void Store_RemapPalette_OldDisabledAndLegacyAliasStillWorks()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(store.SetShortcut("palette", "Alt+P", out string error), error);
        app.PressKey(PhysicalKey.KeyK, KeyModifiers.Control);
        app.Pump(2);
        Assert.False(store.CommandOpen.Peek());
        app.PressKey(PhysicalKey.KeyP, KeyModifiers.Alt);
        app.Pump(2);
        Assert.True(store.CommandOpen.Peek());
        store.CloseCommandPalette();
        app.Pump(2);
        // Fixed legacy alias Ctrl+Shift+P still opens the palette.
        app.PressKey(PhysicalKey.KeyP, KeyModifiers.Control | KeyModifiers.Shift);
        app.Pump(2);
        Assert.True(store.CommandOpen.Peek());
    }

    [Fact]
    public async Task Store_RemapRedo_LegacyAliasStillWorksAndUndoRemapDoesNotLeakIntoHistoryOverlay()
    {
        using var ws = new TempWorkspace("keymap-redo");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        store.PromptNewFolder();
        store.DialogInput.Value = "Notes";
        var submit = store.SubmitDialogAsync("Notes");
        Assert.True(app.WaitUntil(() => submit.IsCompleted && Directory.Exists(ws.PathOf("profile/data/Notes"))));
        Assert.True(app.WaitUntil(() => store.Listing.Peek().Entries.Any(e => e.Name == "Notes")));
        app.Pump(3);

        app.PressKey(PhysicalKey.KeyZ, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => !Directory.Exists(ws.PathOf("profile/data/Notes")) && store.CanRedo));
        app.Pump(3);

        Assert.True(store.SetShortcut("redo", "Ctrl+Shift+R", out string error), error);
        app.PressKey(PhysicalKey.KeyY, KeyModifiers.Control);
        app.Pump(4);
        Assert.False(Directory.Exists(ws.PathOf("profile/data/Notes")));
        Assert.True(store.CanRedo);

        app.PressKey(PhysicalKey.KeyZ, KeyModifiers.Control | KeyModifiers.Shift);
        Assert.True(app.WaitUntil(() => Directory.Exists(ws.PathOf("profile/data/Notes")) && store.CanUndo));
        app.Pump(3);
        app.PressKey(PhysicalKey.KeyZ, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => !Directory.Exists(ws.PathOf("profile/data/Notes")) && store.CanRedo));
        app.Pump(3);
        app.PressKey(PhysicalKey.KeyR, KeyModifiers.Control | KeyModifiers.Shift);
        Assert.True(app.WaitUntil(() => Directory.Exists(ws.PathOf("profile/data/Notes")) && store.CanUndo));
        app.Pump(3);

        // Remap global undo; while History is open Ctrl+Z remains the fixed inner undo key and the remapped
        // global gesture is swallowed by the overlay.
        Assert.True(store.SetShortcut("undo", "Ctrl+U", out error), error);
        app.PressKey(PhysicalKey.KeyO, KeyModifiers.Control | KeyModifiers.Shift);
        app.Pump(3);
        Assert.True(store.HistoryOpen.Peek());
        app.PressKey(PhysicalKey.KeyU, KeyModifiers.Control);
        app.Pump(4);
        Assert.True(Directory.Exists(ws.PathOf("profile/data/Notes")));
        app.PressKey(PhysicalKey.KeyZ, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => !Directory.Exists(ws.PathOf("profile/data/Notes")) && store.CanRedo));
        Assert.True(store.HistoryOpen.Peek());
    }

    [Fact]
    public void Store_ConflictAndValidation_AreRejectedWithoutMutation()
    {
        using var store = NewStore();
        Assert.True(store.SetShortcut("refresh", "Ctrl+R", out _));

        Assert.False(store.SetShortcut("delete", "Ctrl+C", out string conflict), "must conflict with copy default");
        Assert.Contains("复制", conflict);
        Assert.Equal("Ctrl+C", store.EffectiveShortcut("copy"));
        Assert.Equal("Delete", store.EffectiveShortcut("delete"));

        Assert.False(store.SetShortcut("rename", "Ctrl+Shift+P", out string aliasError));
        Assert.Contains("固定别名", aliasError);

        Assert.False(store.SetShortcut("rename", "Ctrl+R", out string overrideError));
        Assert.Contains("刷新", overrideError);

        Assert.False(store.SetShortcut("rename", "Shift", out string invalidError));
        Assert.False(string.IsNullOrWhiteSpace(invalidError));

        Assert.False(store.SetShortcut("rename", "R", out string reservedError));
        Assert.Contains("保留键", reservedError);

        Assert.False(store.SetShortcut("no-such-action", "Ctrl+Q", out string unknownError));
        Assert.False(string.IsNullOrWhiteSpace(unknownError));

        Assert.True(store.ShortcutConflict("delete", "Ctrl+C", out _));
        Assert.False(store.ShortcutConflict("delete", "Ctrl+Q", out _));
        Assert.Equal("Ctrl+R", store.EffectiveShortcut("refresh"));
        Assert.Equal("F2", store.EffectiveShortcut("rename"));
        Assert.True(store.KeymapStatusIsError.Peek());
        Assert.False(string.IsNullOrWhiteSpace(store.KeymapStatus.Peek()));
    }

    [Fact]
    public void Store_ResetShortcut_AndResetAll_RestoreDefaults()
    {
        using var store = NewStore();
        Assert.True(store.SetShortcut("refresh", "Ctrl+R", out _));
        Assert.True(store.SetShortcut("quick-search", "Alt+Q", out _));
        Assert.Equal(2, store.ShortcutOverrides.Count);

        Assert.True(store.ResetShortcut("refresh"));
        Assert.Equal("F5", store.EffectiveShortcut("refresh"));
        Assert.Single(store.ShortcutOverrides);
        Assert.False(store.IsShortcutOverridden("refresh"));

        store.ResetAllShortcuts();
        Assert.Empty(store.ShortcutOverrides);
        Assert.Equal("Ctrl+Shift+S", store.EffectiveShortcut("quick-search"));
        Assert.False(store.KeymapStatusIsError.Peek());
        Assert.Contains("全部", store.KeymapStatus.Peek());
        Assert.False(store.ResetShortcut("unknown"));
    }

    [Fact]
    public void Store_PersistReload_RoundTripsOverridesAndConfigVersion()
    {
        using var ws = new TempWorkspace("keymap-persist");
        string path = ws.Dir("profile") + Path.DirectorySeparatorChar + "settings.json";
        using (var store = NewStore(persist: true, settingsPath: path, indexDirectory: ws.Dir("profile/index")))
        {
            Assert.True(store.SetShortcut("refresh", "Ctrl+R", out _));
            Assert.True(store.SetShortcut("toggle-hidden", "Alt+H", out _));
        }
        using var restored = NewStore(persist: true, settingsPath: path, indexDirectory: ws.Dir("profile/index"));
        Assert.Equal("Ctrl+R", restored.EffectiveShortcut("refresh"));
        Assert.Equal("Alt+H", restored.EffectiveShortcut("toggle-hidden"));
        Assert.Equal(2, restored.ShortcutOverrides.Count);
        Assert.Equal(AwafSettings.CurrentShortcutConfigVersion, restored.ShortcutConfigVersion);
        restored.ResetAllShortcuts();
        using var cleared = NewStore(persist: true, settingsPath: path, indexDirectory: ws.Dir("profile/index"));
        Assert.Empty(cleared.ShortcutOverrides);
        Assert.Equal("F5", cleared.EffectiveShortcut("refresh"));
    }

    [Fact]
    public void Store_RemappedShortcut_DoesNotFireWhileEditingInput()
    {
        using var ws = new TempWorkspace("keymap-edit-guard");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        Assert.True(store.SetShortcut("toggle-hidden", "Alt+Q", out string error), error);
        app.PressKey(PhysicalKey.KeyF, KeyModifiers.Control);
        app.Pump(3);
        app.PressKey(PhysicalKey.KeyQ, KeyModifiers.Alt);
        app.Pump(3);
        Assert.False(store.ShowHidden.Peek());
        app.PressKey(PhysicalKey.Escape);
        app.Pump(4);
        app.PressKey(PhysicalKey.KeyQ, KeyModifiers.Alt);
        app.Pump(3);
        Assert.True(store.ShowHidden.Peek());
    }

    [Fact]
    public void Store_RemappedShortcut_IsSwallowedByOverlays()
    {
        using var ws = new TempWorkspace("keymap-overlay-guard");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        Assert.True(store.SetShortcut("toggle-hidden", "Alt+Q", out string error), error);
        app.PressKey(PhysicalKey.KeyK, KeyModifiers.Control);
        app.Pump(3);
        Assert.True(store.CommandOpen.Peek());
        app.PressKey(PhysicalKey.KeyQ, KeyModifiers.Alt);
        app.Pump(3);
        Assert.True(store.CommandOpen.Peek());
        Assert.False(store.ShowHidden.Peek());
        store.CloseCommandPalette();
        app.Pump(3);
        store.OpenQuickSearch();
        app.Pump(3);
        Assert.True(store.QuickSearchOpen.Peek());
        app.PressKey(PhysicalKey.KeyQ, KeyModifiers.Alt);
        app.Pump(3);
        Assert.False(store.ShowHidden.Peek());
    }

    [Fact]
    public void Store_GetShortcutList_ReflectsEffectiveBindingsAndAliases()
    {
        using var store = NewStore();
        var defaults = store.GetShortcutList();
        Assert.Contains(defaults, r => r.Keys.Contains("Ctrl + K") && r.Keys.Contains("Ctrl + Shift + P") && r.Description.Contains("命令面板"));
        Assert.Contains(defaults, r => r.Keys.Contains("Ctrl + Y") && r.Keys.Contains("Ctrl + Shift + Z") && r.Description.Contains("重做"));
        Assert.Contains(defaults, r => r.Keys.Contains("Ctrl + F（Quick Look）") && r.Description.Contains("查找"));
        Assert.Contains(defaults, r => r.Keys.Contains("Esc（Quick Look 查找栏）"));

        Assert.True(store.SetShortcut("refresh", "Ctrl+R", out _));
        Assert.True(store.SetShortcut("quick-search", "Alt+Q", out _));
        var dynamicRows = store.GetShortcutList();
        Assert.Contains(dynamicRows, r => r.Keys == "Ctrl + R" && r.Description.Contains("刷新"));
        Assert.DoesNotContain(dynamicRows, r => r.Keys == "F5" && r.Description.Contains("刷新"));
        Assert.Contains(dynamicRows, r => r.Keys == "Alt + Q" && r.Description.Contains("快速搜索"));
        // Static default list stays compatible with legacy assertions.
        Assert.Contains(AwafStore.ShortcutList, r => r.Keys.Contains("Ctrl + Shift + S") && r.Description.Contains("快速搜索"));
    }

    [Fact]
    public void Ui_F1ShortcutDialog_ShowsDynamicBindings()
    {
        using var ws = new TempWorkspace("keymap-f1");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        Assert.True(store.SetShortcut("refresh", "Ctrl+R", out _));
        app.PressKey(PhysicalKey.F1);
        app.Pump(4);
        Assert.Equal(DialogKind.Shortcuts, store.Dialog.Peek()?.Kind);
        var panel = FindByClass(app, "modal");
        Assert.True(HasAttr(panel, "role", "dialog"));
        Assert.True(HasAttr(panel, "aria-modal", "true"));
        Assert.False(string.IsNullOrWhiteSpace(Attr(panel, "aria-label")));
        var list = app.RequireById("shortcut-list");
        Assert.True(HasAttr(list, "role", "list"));
        string allText = TextUnder(app, list);
        Assert.Contains("Ctrl + R", allText);
        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.Null(store.Dialog.Peek());
    }

    [Fact]
    public void Ui_F1ShortcutDialog_RemappedQuickSearchTextAppears()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(store.SetShortcut("refresh", "Ctrl+R", out _));
        Assert.True(store.SetShortcut("quick-search", "Alt+Q", out _));
        app.PressKey(PhysicalKey.F1);
        app.Pump(4);
        var list = app.RequireById("shortcut-list");
        string allText = TextUnder(app, list);
        Assert.Contains("Ctrl + R", allText);
        Assert.Contains("Alt + Q", allText);
        Assert.DoesNotContain("刷新当前文件夹\nF5", allText);
    }

    [Fact]
    public void Ui_SettingsShortcutsSection_RendersGroupsRowsAndControls()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        store.OpenSettings("shortcuts");
        app.Pump(4);
        Assert.NotNull(app.FindById("settings-shortcuts-section"));
        Assert.NotNull(app.FindById("keymap-reset-all"));
        Assert.NotNull(app.FindById("keymap-status"));
        foreach (var action in ShortcutCatalog.Actions)
        {
            Assert.NotNull(app.FindById("keymap-row-" + action.Id));
            Assert.NotNull(app.FindById("keymap-record-" + action.Id));
            Assert.NotNull(app.FindById("keymap-reset-" + action.Id));
        }
        foreach (var group in Enum.GetValues<ShortcutGroup>())
            Assert.NotNull(app.FindById("keymap-group-" + group.ToString().ToLowerInvariant()));
        var status = app.RequireById("keymap-status");
        Assert.True(HasAttr(status, "role", "status"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Ui_CaptureFlow_ClickRecord_PressKey_SetsBindingAndPersistsInUi()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        store.OpenSettings("shortcuts");
        app.Pump(4);
        ClickSetting(app, "keymap-record-refresh");
        Assert.Equal("refresh", store.KeymapCapturingAction.Peek());
        Assert.Contains("请按下新快捷键", TextUnder(app, app.RequireById("keymap-record-refresh")));
        app.PressKey(PhysicalKey.KeyR, KeyModifiers.Control);
        app.Pump(4);
        Assert.Null(store.KeymapCapturingAction.Peek());
        Assert.Equal("Ctrl+R", store.EffectiveShortcut("refresh"));
        Assert.Equal("Ctrl+R", store.ShortcutOverrides["refresh"]);
        Assert.Contains("Ctrl + R", TextUnder(app, app.RequireById("keymap-record-refresh")));
        Assert.Contains("Ctrl + R", store.KeymapStatus.Peek());
        Assert.False(store.KeymapStatusIsError.Peek());
        Assert.Contains("is-custom", app.RequireById("keymap-row-refresh").Classes);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Ui_CaptureFlow_EscCancelsAndKeepsSettingsOpen()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        store.OpenSettings("shortcuts");
        app.Pump(4);
        ClickSetting(app, "keymap-record-refresh");
        Assert.Equal("refresh", store.KeymapCapturingAction.Peek());
        app.PressKey(PhysicalKey.Escape);
        app.Pump(4);
        Assert.Null(store.KeymapCapturingAction.Peek());
        Assert.True(store.SettingsOpen.Peek());
        Assert.Equal("F5", store.EffectiveShortcut("refresh"));
    }

    [Fact]
    public void Ui_CaptureFlow_FKeyAloneAllowed_ConflictShowsErrorAndBlocksGlobalAction()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        store.OpenSettings("shortcuts");
        app.Pump(4);
        ClickSetting(app, "keymap-record-refresh");
        app.PressKey(PhysicalKey.F8);
        app.Pump(4);
        Assert.Equal("F8", store.EffectiveShortcut("refresh"));
        Assert.Null(store.KeymapCapturingAction.Peek());

        // Toggle-hidden conflict: capture must intercept the global shortcut and show an error.
        ClickSetting(app, "keymap-record-refresh");
        app.PressKey(PhysicalKey.KeyH, KeyModifiers.Control | KeyModifiers.Shift);
        app.Pump(4);
        Assert.False(store.ShowHidden.Peek());
        Assert.Equal("refresh", store.KeymapCapturingAction.Peek());
        Assert.Equal("F8", store.EffectiveShortcut("refresh"));
        Assert.True(store.KeymapStatusIsError.Peek());
        Assert.Contains("占用", store.KeymapStatus.Peek());
        Assert.Contains("is-error", app.RequireById("keymap-status").Classes);

        app.PressKey(PhysicalKey.Escape);
        app.Pump(3);
        Assert.Null(store.KeymapCapturingAction.Peek());
        Assert.True(store.SettingsOpen.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Ui_ResetButtons_ResetOneActionAndAllActions()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(store.SetShortcut("refresh", "Ctrl+R", out _));
        Assert.True(store.SetShortcut("quick-search", "Alt+Q", out _));
        store.OpenSettings("shortcuts");
        app.Pump(4);
        ClickSetting(app, "keymap-reset-refresh");
        Assert.Equal("F5", store.EffectiveShortcut("refresh"));
        Assert.Equal("Alt+Q", store.EffectiveShortcut("quick-search"));
        Assert.Contains("F5", TextUnder(app, app.RequireById("keymap-record-refresh")));

        ClickSetting(app, "keymap-reset-all");
        Assert.Empty(store.ShortcutOverrides);
        Assert.Equal("Ctrl+Shift+S", store.EffectiveShortcut("quick-search"));
        Assert.Contains("Ctrl + Shift + S", TextUnder(app, app.RequireById("keymap-record-quick-search")));
        Assert.Equal("已恢复全部默认快捷键。", store.KeymapStatus.Peek());
    }

    [Fact]
    public void Ui_TooltipsAndHints_UpdateAfterRemap()
    {
        using var ws = new TempWorkspace("keymap-tooltips");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        Assert.True(store.SetShortcut("refresh", "Ctrl+R", out _));
        Assert.True(store.SetShortcut("quick-search", "Alt+Q", out _));
        Assert.True(store.SetShortcut("toggle-hidden", "Alt+H", out _));
        Assert.True(store.SetShortcut("quick-look", "Alt+L", out _));
        app.Pump(4);
        Assert.Contains("Ctrl + R", Attr(app.RequireById("nav-refresh"), "title") ?? "");
        Assert.Contains("Alt + Q", Attr(app.RequireById("quick-search-btn"), "title") ?? "");
        Assert.Contains("Alt L 快速预览", TextUnder(app, FindByClass(app, "statusbar")));
        Assert.Equal("Alt+H", store.BuildPaletteItems("").First(i => i.Id == "cmd-hidden").Shortcut);
        Assert.Contains(AwafStore.ShortcutList, r => r.Keys == "F5");
        var palette = store.BuildPaletteItems("");
        Assert.Contains(palette, i => i.Id == "cmd-refresh" && i.Shortcut == "Ctrl+R");
        Assert.Contains(palette, i => i.Id == "cmd-quick-search" && i.Shortcut == "Alt+Q");
    }

    [Fact]
    public void Accessibility_RootSearchRowsTabsAndStatusMetadata()
    {
        using var ws = new TempWorkspace("a11y-main");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);

        var root = app.RequireById("app-root");
        Assert.True(HasAttr(root, "role", "application"));
        Assert.Equal("Awaf", Attr(root, "aria-label"));

        var search = app.RequireById("search-input");
        Assert.True(HasAttr(search, "role", "searchbox"));
        Assert.False(string.IsNullOrWhiteSpace(Attr(search, "aria-label")));

        var list = FindByClass(app, "file-scroll");
        Assert.True(HasAttr(list, "role", "listbox"));
        Assert.True(HasAttr(list, "aria-multiselectable", "true"));
        var row0 = app.RequireById("row-0");
        var row1 = app.RequireById("row-1");
        Assert.True(HasAttr(row0, "role", "option"));
        Assert.True(HasAttr(row0, "aria-selected", "true"));
        Assert.True(HasAttr(row1, "aria-selected", "false"));
        Assert.False(string.IsNullOrWhiteSpace(Attr(row0, "aria-label")));

        app.PressKey(PhysicalKey.ArrowDown);
        app.Pump(4);
        Assert.True(HasAttr(app.RequireById("row-0"), "aria-selected", "false"));
        Assert.True(HasAttr(app.RequireById("row-1"), "aria-selected", "true"));

        Assert.NotNull(app.Descendants().FirstOrDefault(e => HasAttr(e, "role", "tablist")));
        var tab = app.RequireById("tab-row-0");
        Assert.True(HasAttr(tab, "role", "tab"));
        Assert.False(string.IsNullOrWhiteSpace(Attr(tab, "aria-selected")));
        Assert.False(string.IsNullOrWhiteSpace(Attr(tab, "aria-label")));
        Assert.True(HasAttr(app.RequireById("side-home"), "aria-label", "主页"));

        var status = FindByClass(app, "statusbar");
        Assert.True(HasAttr(status, "role", "status"));
        Assert.True(HasAttr(status, "aria-live", "polite"));
    }

    [Fact]
    public void Accessibility_TabSelectionAriaUpdatesWhenSwitchingTabs()
    {
        using var ws = new TempWorkspace("a11y-tabs");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        app.PressKey(PhysicalKey.KeyT, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => store.Tabs.Count == 2 && store.ActiveTab.Peek() == 1));
        app.Pump(4);
        Assert.True(HasAttr(app.RequireById("tab-row-0"), "aria-selected", "false"));
        Assert.True(HasAttr(app.RequireById("tab-row-1"), "aria-selected", "true"));
        app.PressKey(PhysicalKey.Tab, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => store.ActiveTab.Peek() == 0));
        app.Pump(4);
        Assert.True(HasAttr(app.RequireById("tab-row-0"), "aria-selected", "true"));
        Assert.True(HasAttr(app.RequireById("tab-row-1"), "aria-selected", "false"));
    }

    [Fact]
    public void Accessibility_OverlaysDialogsMenusAndToastExposeRoles()
    {
        using var ws = new TempWorkspace("a11y-overlays");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        // F1 dialog
        store.OpenShortcutsDialog();
        app.Pump(3);
        var modal = FindByClass(app, "modal");
        Assert.True(HasAttr(modal, "role", "dialog"));
        Assert.True(HasAttr(modal, "aria-modal", "true"));
        store.CloseDialog();
        app.Pump(3);

        // Command palette
        store.OpenCommandPalette();
        app.Pump(3);
        var cmdkPanel = FindByClass(app, "cmdk-panel");
        Assert.True(HasAttr(cmdkPanel, "role", "dialog"));
        Assert.True(HasAttr(cmdkPanel, "aria-modal", "true"));
        var cmdkInput = app.RequireById("cmdk-input");
        Assert.True(HasAttr(cmdkInput, "role", "combobox"));
        Assert.False(string.IsNullOrWhiteSpace(Attr(cmdkInput, "aria-label")));
        var cmdkList = app.RequireById("cmdk-list");
        Assert.True(HasAttr(cmdkList, "role", "listbox"));
        var item0 = app.RequireById("cmdk-item-0");
        Assert.True(HasAttr(item0, "role", "option"));
        Assert.True(HasAttr(item0, "aria-selected", "true"));
        store.CloseCommandPalette();
        app.Pump(3);

        // Quick search overlay
        store.OpenQuickSearch();
        app.Pump(3);
        var qsPanel = app.RequireById("quick-search-panel");
        Assert.True(HasAttr(qsPanel, "role", "dialog"));
        Assert.True(HasAttr(qsPanel, "aria-modal", "true"));
        var qsInput = app.RequireById("quick-search-input");
        Assert.True(HasAttr(qsInput, "role", "searchbox"));
        var qsList = app.RequireById("quick-search-results");
        Assert.True(HasAttr(qsList, "role", "listbox"));
        var qsStatus = app.RequireById("quick-search-status");
        Assert.True(HasAttr(qsStatus, "role", "status"));
        store.CloseQuickSearch();
        app.Pump(3);

        // History overlay
        store.OpenHistory();
        app.Pump(3);
        var historyPanel = app.RequireById("history-panel");
        Assert.True(HasAttr(historyPanel, "role", "dialog"));
        Assert.True(HasAttr(historyPanel, "aria-modal", "true"));
        store.CloseHistory();
        app.Pump(3);

        // Task center overlay
        store.OpenTaskCenter();
        app.Pump(3);
        var tcPanel = app.RequireById("task-center-panel");
        Assert.True(HasAttr(tcPanel, "role", "dialog"));
        Assert.True(HasAttr(tcPanel, "aria-modal", "true"));
        store.CloseTaskCenter();
        app.Pump(3);

        // Settings drawer
        store.OpenSettings("shortcuts");
        app.Pump(3);
        var drawer = FindByClass(app, "settings-drawer");
        Assert.True(HasAttr(drawer, "role", "dialog"));
        Assert.True(HasAttr(drawer, "aria-modal", "true"));
        store.CloseSettings();
        app.Pump(3);

        // Context menu
        store.OpenBackgroundContextMenu(600, 400);
        app.Pump(3);
        var menu = FindByClass(app, "ctx-menu");
        Assert.True(HasAttr(menu, "role", "menu"));
        var menuItem = app.RequireById("bg-shortcuts");
        Assert.True(HasAttr(menuItem, "role", "menuitem"));
        store.CloseContextMenu();
        app.Pump(3);

        // Toast
        store.Notify("测试提示", NoticeKind.Info);
        app.Pump(3);
        var toast = app.RequireById("toast");
        Assert.True(HasAttr(toast, "role", "status"));
        Assert.True(HasAttr(toast, "aria-live", "polite"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Accessibility_FocusVisibleCssRulesCoverInteractiveControls()
    {
        string css = AppStyles.Css;
        foreach (string selector in new[]
        {
            ".btn:focus-visible", ".icon-btn:focus-visible", ".seg-btn:focus-visible", ".seg-opt:focus-visible",
            ".fav-tile:focus-visible", ".side-home:focus-visible", ".tab-row:focus-visible", ".crumb:focus-visible",
            ".quick-card:focus-visible", ".switch:focus-visible", ".caption-btn:focus-visible", ".ctx-quick-btn:focus-visible",
            ".cmdk-item:focus-visible", ".ctx-item:focus-visible", ".file-row:focus-visible", ".icon-card:focus-visible",
            ".list-item:focus-visible", ".photo-card:focus-visible", ".column-row:focus-visible", ".drive-row:focus-visible",
            ".pinned-row:focus-visible", ".library-nav-row:focus-visible", ".theme-preset-card:focus-visible",
            ".keymap-pill:focus-visible", ".keymap-reset:focus-visible", ".search-input:focus-visible",
            ".quick-search-input:focus-visible", ".cmdk-input:focus-visible", ".address-input:focus-visible",
        })
        {
            Assert.Contains(selector, css);
        }
    }

    [Fact]
    public void Accessibility_SettingsAndOverlaysZeroDiagnosticsDarkLight()
    {
        using var ws = new TempWorkspace("a11y-diag");
        string data = MakeData(ws);
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, 1440, 900);
        Assert.True(app.Navigate(data));
        app.Pump(4);
        store.OpenSettings("shortcuts");
        app.Pump(4);
        Assert.NotNull(app.FindById("settings-shortcuts-section"));
        ClickSetting(app, "keymap-record-refresh");
        app.PressKey(PhysicalKey.KeyR, KeyModifiers.Control);
        app.Pump(4);
        store.SetLight(true);
        app.Pump(4);
        store.SetLight(false);
        app.Pump(4);
        store.CloseSettings();
        app.Pump(3);
        store.OpenShortcutsDialog();
        app.Pump(3);
        store.CloseDialog();
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
