using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class ThemeStudioTests
{
    static AwafStore NewStore(bool persist = false, string? settingsPath = null, string? indexDirectory = null)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: persist, settingsPath: settingsPath, restoreSession: false, autoLoad: false, indexDirectory: indexDirectory);
    }

    static string SettingsPath(TempWorkspace ws) => ws.PathOf("profile/settings.json");

    static string GetVar(Element element, string name) => element.ComputedStyle?.GetCustomPropertyText(name) ?? "";

    static Element FindByClass(HeadlessApp app, string cls) =>
        app.Descendants().First(e => e.Classes.Contains(cls));

    [Fact]
    public void Settings_NewFields_DefaultsMatchThemeStudio()
    {
        var settings = new AwafSettings();
        Assert.Equal("classic", settings.ThemePreset);
        Assert.Equal("", settings.AccentCustom);
        Assert.Equal(0.85, settings.GlassOpacity);
        Assert.Equal("comfortable", settings.Density);
        Assert.Equal("aurora", settings.Accent);
        Assert.False(settings.IsLight);
    }

    [Fact]
    public void Settings_Normalize_PresetDensityAndHex()
    {
        var settings = new AwafSettings
        {
            ThemePreset = "  MIDNIGHT ",
            Density = "COMPACT",
            AccentCustom = "  #AbCdEf ",
        };
        settings.Normalize();
        Assert.Equal("midnight", settings.ThemePreset);
        Assert.Equal("compact", settings.Density);
        Assert.Equal("#abcdef", settings.AccentCustom);

        settings.ThemePreset = "unknown";
        settings.Density = "spacious";
        settings.AccentCustom = "not-a-color";
        settings.Normalize();
        Assert.Equal("classic", settings.ThemePreset);
        Assert.Equal("comfortable", settings.Density);
        Assert.Equal("", settings.AccentCustom);

        foreach (string invalid in new[] { "#12345", "#1234567", "#gggggg", "red", "#12g456" })
        {
            settings.AccentCustom = invalid;
            settings.Normalize();
            Assert.Equal("", settings.AccentCustom);
        }

        settings.AccentCustom = "FF7A59";
        settings.Normalize();
        Assert.Equal("#ff7a59", settings.AccentCustom);
    }

    [Fact]
    public void Settings_Normalize_ClampsAndSanitizesGlassOpacity()
    {
        var settings = new AwafSettings { GlassOpacity = 0.2 };
        settings.Normalize();
        Assert.Equal(0.60, settings.GlassOpacity);

        settings.GlassOpacity = 4.2;
        settings.Normalize();
        Assert.Equal(1.00, settings.GlassOpacity);

        settings.GlassOpacity = 0.734;
        settings.Normalize();
        Assert.Equal(0.73, settings.GlassOpacity);

        settings.GlassOpacity = double.NaN;
        settings.Normalize();
        Assert.Equal(0.85, settings.GlassOpacity);

        settings.GlassOpacity = double.PositiveInfinity;
        settings.Normalize();
        Assert.Equal(0.85, settings.GlassOpacity);

        Assert.Equal(0.60, ThemeRuntime.NormalizeGlassOpacity(-10));
        Assert.Equal(1.00, ThemeRuntime.NormalizeGlassOpacity(10));
    }

    [Fact]
    public void Settings_Clone_CopiesThemeStudioFields()
    {
        var settings = new AwafSettings
        {
            ThemePreset = "forest",
            AccentCustom = "#00ff88",
            GlassOpacity = 0.75,
            Density = "compact",
        };
        var clone = settings.Clone();
        Assert.Equal("forest", clone.ThemePreset);
        Assert.Equal("#00ff88", clone.AccentCustom);
        Assert.Equal(0.75, clone.GlassOpacity);
        Assert.Equal("compact", clone.Density);

        clone.ThemePreset = "midnight";
        clone.AccentCustom = "";
        clone.GlassOpacity = 1.0;
        clone.Density = "comfortable";
        Assert.Equal("forest", settings.ThemePreset);
        Assert.Equal("#00ff88", settings.AccentCustom);
        Assert.Equal(0.75, settings.GlassOpacity);
        Assert.Equal("compact", settings.Density);
    }

    [Fact]
    public void Settings_SaveLoad_RoundTripsThemeStudioFields()
    {
        using var ws = new TempWorkspace("theme-settings");
        string path = SettingsPath(ws);
        var settings = new AwafSettings
        {
            IsLight = true,
            Accent = "violet",
            ThemePreset = "sunset",
            AccentCustom = "#12ABEF",
            GlassOpacity = 0.60,
            Density = "compact",
            ShowHidden = true,
        };
        Assert.True(SettingsStore.Save(settings, path));

        var loaded = SettingsStore.Load(path);
        Assert.Equal("sunset", loaded.ThemePreset);
        Assert.Equal("#12abef", loaded.AccentCustom);
        Assert.Equal(0.60, loaded.GlassOpacity);
        Assert.Equal("compact", loaded.Density);
        Assert.Equal("violet", loaded.Accent);
        Assert.True(loaded.IsLight);
        Assert.True(loaded.ShowHidden);
    }

    [Fact]
    public void Settings_Load_LegacyJsonWithoutThemeFields_UsesDefaults()
    {
        using var ws = new TempWorkspace("theme-legacy");
        string path = ws.Write("settings.json", """
            {
              "IsLight": true,
              "Accent": "ember",
              "ShowHidden": true,
              "DefaultView": "icons"
            }
            """);
        var loaded = SettingsStore.Load(path);
        Assert.True(loaded.IsLight);
        Assert.Equal("ember", loaded.Accent);
        Assert.True(loaded.ShowHidden);
        Assert.Equal("classic", loaded.ThemePreset);
        Assert.Equal("", loaded.AccentCustom);
        Assert.Equal(0.85, loaded.GlassOpacity);
        Assert.Equal("comfortable", loaded.Density);
    }

    [Fact]
    public void ThemeRuntime_RootAndScopeClasses_IncludeThemeStudioClasses()
    {
        using var store = NewStore();
        Assert.Equal("app theme-dark accent-aurora preset-classic glass-85 density-comfortable motion solid-mode", ThemeRuntime.RootClass(store));
        Assert.Equal("app-scope theme-dark accent-aurora preset-classic glass-85 density-comfortable solid-mode", ThemeRuntime.ScopeClass(store));

        store.SetThemePreset("forest");
        store.SetAccent("violet");
        store.SetAccentCustom("#FF7A59");
        store.SetGlassOpacity(0.60);
        store.SetDensity("compact");
        store.SetLight(true);

        string root = ThemeRuntime.RootClass(store);
        string scope = ThemeRuntime.ScopeClass(store);
        foreach (string part in new[] { "theme-light", "accent-violet", "accent-custom", "preset-forest", "glass-60", "density-compact" })
        {
            Assert.Contains(part, root.Split(' '));
            Assert.Contains(part, scope.Split(' '));
        }
        Assert.DoesNotContain("accent-aurora", root.Split(' '));
        Assert.Equal("glass-85", ThemeRuntime.GlassClass(0.85));
        Assert.Equal("glass-100", ThemeRuntime.GlassClass(9));
    }

    [Fact]
    public void ThemeRuntime_DynamicCss_DerivesCustomAccentTokensForBothThemes()
    {
        using var store = NewStore();
        store.SetAccentCustom("#FF3366");
        string css = ThemeRuntime.BuildDynamicCss(store);

        Assert.Contains(".app.accent-custom.accent-custom.accent-custom.theme-dark", css);
        Assert.Contains(".app.accent-custom.accent-custom.accent-custom.theme-light", css);
        Assert.Contains("--accent: #ff3366;", css);
        Assert.Contains("--accent-hover:", css);
        Assert.Contains("--accent-ink:", css);
        Assert.Contains("--accent-soft: rgba(255, 51, 102,", css);
        Assert.Contains("--accent-border: rgba(255, 51, 102,", css);
        Assert.Contains("--row-selected: rgba(255, 51, 102,", css);
        Assert.Contains("--glow-a: rgba(255, 51, 102,", css);
        Assert.Contains("--accent-2:", css);
        Assert.Contains("--glow-b:", css);
        Assert.Contains("--glow-c:", css);

        // Derived dark hover is lighter than input; light hover is darker.
        var dark = css[..css.IndexOf("theme-light", StringComparison.Ordinal)];
        var light = css[css.IndexOf("theme-light", StringComparison.Ordinal)..];
        Assert.NotEqual(Extract(dark, "--accent-hover:"), Extract(light, "--accent-hover:"));
        Assert.NotEqual(Extract(dark, "--accent-soft:"), Extract(light, "--accent-soft:"));
    }

    static string Extract(string css, string key)
    {
        int index = css.IndexOf(key, StringComparison.Ordinal);
        if (index < 0) return "";
        int end = css.IndexOf(';', index);
        return end < 0 ? "" : css[(index + key.Length)..end].Trim();
    }

    [Fact]
    public void ThemeRuntime_DynamicCss_ChangesGlassTokensWithOpacity()
    {
        using var store = NewStore();
        store.SetGlassOpacity(0.60);
        string low = ThemeRuntime.BuildDynamicCss(store);
        store.SetGlassOpacity(1.00);
        string high = ThemeRuntime.BuildDynamicCss(store);
        Assert.Contains("--panel: rgba(8, 22, 29, 0.55);", low);
        Assert.Contains("--panel: rgba(8, 22, 29, 1);", high);
        Assert.NotEqual(Extract(low, "--glass-1:"), Extract(high, "--glass-1:"));
        Assert.NotEqual(Extract(low, "--panel:"), Extract(high, "--panel:"));
        Assert.Contains(".app.theme-dark.preset-forest.glass-60", low);
        Assert.Contains(".app.theme-light.preset-sunset.glass-100", high);
    }

    [Fact]
    public void ThemeRuntime_DynamicCss_IgnoresInvalidCustomAccent()
    {
        using var store = NewStore();
        store.AccentCustom.Value = "url(javascript:alert(1))";
        string css = ThemeRuntime.BuildDynamicCss(store);
        Assert.DoesNotContain("accent-custom", css);
        Assert.DoesNotContain("javascript", css);
        Assert.Contains("glass-85", ThemeRuntime.RootClass(store));
    }

    [Fact]
    public void Store_AppearanceApis_NormalizeAndPersist()
    {
        using var ws = new TempWorkspace("theme-store");
        string path = SettingsPath(ws);
        using (var store = NewStore(persist: true, settingsPath: path))
        {
            store.SetThemePreset(" FOREST ");
            Assert.Equal("forest", store.ThemePreset.Peek());
            Assert.True(store.SetAccentCustom(" #FF7A59 "));
            Assert.Equal("#ff7a59", store.AccentCustom.Peek());
            Assert.Equal("#ff7a59", store.ThemeAccentDraft.Peek());
            Assert.False(store.SetAccentCustom("bogus"));
            Assert.Equal("#ff7a59", store.AccentCustom.Peek());
            store.SetGlassOpacity(0.75);
            Assert.Equal(0.75, store.GlassOpacity.Peek());
            store.SetDensity("COMPACT");
            Assert.Equal("compact", store.Density.Peek());
        }

        using var restored = NewStore(persist: true, settingsPath: path);
        Assert.Equal("forest", restored.ThemePreset.Peek());
        Assert.Equal("#ff7a59", restored.AccentCustom.Peek());
        Assert.Equal("#ff7a59", restored.ThemeAccentDraft.Peek());
        Assert.Equal(0.75, restored.GlassOpacity.Peek());
        Assert.Equal("compact", restored.Density.Peek());

        restored.SetGlassOpacity(-5);
        Assert.Equal(0.60, restored.GlassOpacity.Peek());
        restored.SetGlassOpacity(5);
        Assert.Equal(1.00, restored.GlassOpacity.Peek());
        restored.SetThemePreset("nope");
        Assert.Equal("classic", restored.ThemePreset.Peek());
        restored.SetDensity("nope");
        Assert.Equal("comfortable", restored.Density.Peek());
    }

    [Fact]
    public void Store_SetAccent_ClearsCustomAccent_AndClearRestoresPreset()
    {
        using var store = NewStore();
        store.SetAccent("azure");
        Assert.True(store.SetAccentCustom("#00ccaa"));
        Assert.Equal("#00ccaa", store.AccentCustom.Peek());

        store.SetAccent("violet");
        Assert.Equal("violet", store.Accent.Peek());
        Assert.Equal("", store.AccentCustom.Peek());
        Assert.Equal("", store.ThemeAccentDraft.Peek());
        Assert.DoesNotContain("accent-custom", ThemeRuntime.RootClass(store));

        store.SetAccentCustom("#112233");
        store.ClearAccentCustom();
        Assert.Equal("", store.AccentCustom.Peek());
        Assert.Equal("violet", store.Accent.Peek());
        Assert.Equal("", store.ThemeAccentDraft.Peek());
    }

    [Fact]
    public void Store_ResetAppearance_ResetsThemeStudioAndPreservesOtherSettings()
    {
        using var store = NewStore();
        store.SetLight(true);
        store.SetAccent("violet");
        store.ToggleHidden();
        store.SetThemePreset("sunset");
        store.SetSolidMode(false);
        store.SetAccentCustom("#AA5500");
        store.SetGlassOpacity(0.60);
        store.SetDensity("compact");
        store.SetBackdropOpacity(0.45);

        store.ResetAppearance();
        Assert.Equal("classic", store.ThemePreset.Peek());
        Assert.True(store.SolidMode.Peek());
        Assert.Equal("", store.AccentCustom.Peek());
        Assert.Equal("", store.ThemeAccentDraft.Peek());
        Assert.Equal(0.85, store.GlassOpacity.Peek());
        Assert.Equal("comfortable", store.Density.Peek());
        Assert.Equal("", store.BackdropImagePath.Peek());
        Assert.Equal(0.28, store.BackdropOpacity.Peek());
        Assert.True(store.IsLight.Peek());
        Assert.Equal("violet", store.Accent.Peek());
        Assert.True(store.ShowHidden.Peek());
    }

    [Fact]
    public void Store_LoadsLegacySettings_WithThemeStudioDefaults()
    {
        using var ws = new TempWorkspace("theme-store-legacy");
        string path = ws.Write("settings.json", """
            { "IsLight": true, "Accent": "violet", "ShowHidden": true }
            """);
        using var store = NewStore(persist: true, settingsPath: path);
        Assert.True(store.IsLight.Peek());
        Assert.Equal("violet", store.Accent.Peek());
        Assert.True(store.ShowHidden.Peek());
        Assert.Equal("classic", store.ThemePreset.Peek());
        Assert.Equal("", store.AccentCustom.Peek());
        Assert.Equal(0.85, store.GlassOpacity.Peek());
        Assert.Equal("comfortable", store.Density.Peek());
    }

    [Fact]
    public void Headless_LiveCustomAccent_UpdatesRootAndOverlayComputedTokens()
    {
        using var store = NewStore();
        store.SetSolidMode(false);
        using var app = HeadlessApp.Start(store);
        store.OpenSettings();
        app.Pump(4);

        var root = app.RequireById("app-root");
        var overlay = FindByClass(app, "settings-backdrop");
        string beforeRoot = GetVar(root, "--accent");
        string beforeOverlay = GetVar(overlay, "--accent");
        Assert.Contains("#5ff2e0", beforeRoot);
        Assert.Contains("#5ff2e0", beforeOverlay);

        Assert.True(store.SetAccentCustom("#FF3366"));
        app.Pump(4);
        Assert.Contains("#ff3366", GetVar(root, "--accent").ToLowerInvariant());
        Assert.Contains("#ff3366", GetVar(overlay, "--accent").ToLowerInvariant());
        Assert.Contains("rgba(255, 51, 102", GetVar(root, "--accent-soft"));
        Assert.Contains("rgba(255, 51, 102", GetVar(overlay, "--accent-soft"));
        Assert.NotEqual(beforeRoot, GetVar(root, "--accent"));

        // Light theme also receives the derived custom accent tokens live.
        store.SetLight(true);
        app.Pump(4);
        Assert.Contains("#ff3366", GetVar(root, "--accent").ToLowerInvariant());
        Assert.Contains("#ff3366", GetVar(overlay, "--accent").ToLowerInvariant());

        store.ClearAccentCustom();
        app.Pump(4);
        Assert.DoesNotContain("#ff3366", GetVar(root, "--accent").ToLowerInvariant());
        Assert.DoesNotContain("#ff3366", GetVar(overlay, "--accent").ToLowerInvariant());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_LivePresetGlassDensity_UpdateRootComputedTokensAndRowHeight()
    {
        using var ws = new TempWorkspace("theme-live");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/alpha.txt", "alpha");
        ws.Write("profile/data/beta.txt", "beta");
        using var store = NewStore();
        store.SetSolidMode(false);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        var root = app.RequireById("app-root");
        string classicBg = GetVar(root, "--bg");
        store.SetThemePreset("forest");
        app.Pump(4);
        string forestBg = GetVar(root, "--bg");
        Assert.NotEqual(classicBg, forestBg);
        Assert.Contains("preset-forest", ThemeRuntime.RootClass(store));
        Assert.Equal("preset-forest", string.Join(" ", root.Classes).Split(' ').First(c => c.StartsWith("preset-", StringComparison.Ordinal)));

        store.SetGlassOpacity(0.60);
        app.Pump(4);
        string panel60 = GetVar(root, "--panel");
        Assert.Contains("glass-60", root.ClassName);
        store.SetGlassOpacity(1.00);
        app.Pump(4);
        string panel100 = GetVar(root, "--panel");
        Assert.NotEqual(panel60, panel100);
        Assert.Contains("glass-100", root.ClassName);

        var rowBefore = app.RequireById("row-0");
        double heightBefore = rowBefore.BoundingRect.Height;
        store.SetDensity("compact");
        app.Pump(5);
        Assert.Contains("density-compact", root.ClassName);
        var rowAfter = app.RequireById("row-0");
        double heightAfter = rowAfter.BoundingRect.Height;
        Assert.True(heightAfter < heightBefore, $"expected compact row to be shorter: comfortable={heightBefore}, compact={heightAfter}");
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_Presets_AreVisuallyDistinct_DarkAndLight_ZeroDiagnostics()
    {
        using var store = NewStore();
        store.SetSolidMode(false);
        using var app = HeadlessApp.Start(store);
        var root = app.RequireById("app-root");

        foreach (bool light in new[] { false, true })
        {
            store.SetLight(light);
            var backgrounds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var panels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var preset in ThemeRuntime.Presets)
            {
                store.SetThemePreset(preset.Id);
                app.Pump(3);
                Assert.Contains("preset-" + preset.Id, root.ClassName);
                Assert.Equal(0, app.ErrorCount);
                Assert.Equal(0, app.WarningCount);
                string bg = GetVar(root, "--bg");
                string panel = GetVar(root, "--panel");
                Assert.NotEqual("", bg);
                Assert.NotEqual("", panel);
                backgrounds.Add(bg);
                panels.Add(panel);
            }
            Assert.Equal(6, backgrounds.Count);
            Assert.Equal(6, panels.Count);
        }
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_SettingsUi_PresetButtons_UpdateStoreAndRootClass()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        store.OpenSettings();
        app.Pump(4);
        Assert.NotNull(app.RequireById("theme-preview"));
        foreach (var preset in ThemeRuntime.Presets)
            Assert.NotNull(app.RequireById("theme-preset-" + preset.Id));

        app.Click(app.RequireById("theme-preset-midnight"));
        app.Pump(4);
        Assert.Equal("midnight", store.ThemePreset.Peek());
        Assert.Contains("preset-midnight", app.RequireById("app-root").ClassName);
        Assert.Contains("is-active", app.RequireById("theme-preset-midnight").ClassName);
        Assert.DoesNotContain("is-active", app.RequireById("theme-preset-classic").ClassName);

        app.Click(app.RequireById("theme-preset-sunset"));
        app.Pump(4);
        Assert.Equal("sunset", store.ThemePreset.Peek());
        Assert.Contains("preset-sunset", app.RequireById("app-root").ClassName);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_SettingsUi_CustomAccentInput_ApplyInvalidValidAndClear()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        store.OpenSettings();
        app.Pump(4);
        var input = app.RequireById("theme-accent-custom");
        app.Click(input);
        app.SendText("#12ABEF");
        app.Pump(2);
        app.Click(app.RequireById("theme-accent-apply"));
        app.Pump(4);
        Assert.Equal("#12abef", store.AccentCustom.Peek());
        Assert.Contains("accent-custom", app.RequireById("app-root").ClassName);
        Assert.Contains("#12abef", GetVar(app.RequireById("app-root"), "--accent").ToLowerInvariant());

        app.Click(app.RequireById("theme-accent-clear"));
        app.Pump(4);
        Assert.Equal("", store.AccentCustom.Peek());
        Assert.DoesNotContain("accent-custom", app.RequireById("app-root").ClassName);

        app.Click(app.RequireById("theme-accent-custom"));
        app.SendText("not-a-color");
        app.Pump(2);
        app.Click(app.RequireById("theme-accent-apply"));
        app.Pump(4);
        Assert.Equal("", store.AccentCustom.Peek());
        Assert.NotNull(store.Notice.Peek());
        Assert.Equal(NoticeKind.Warning, store.Notice.Peek()!.Kind);

        // Choosing a preset accent also exits custom-accent mode.
        store.ThemeAccentDraft.Value = "#00cc88";
        app.Pump(2);
        app.Click(app.RequireById("theme-accent-apply"));
        app.Pump(4);
        Assert.Equal("#00cc88", store.AccentCustom.Peek());
        app.Click(app.RequireById("accent-violet"));
        app.Pump(4);
        Assert.Equal("violet", store.Accent.Peek());
        Assert.Equal("", store.AccentCustom.Peek());
        Assert.DoesNotContain("accent-custom", app.RequireById("app-root").ClassName);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_SettingsUi_GlassAndDensityButtons_UpdateStoreLive()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        store.OpenSettings();
        app.Pump(4);
        foreach (string id in new[] { "theme-glass-60", "theme-glass-75", "theme-glass-85", "theme-glass-100" })
            Assert.NotNull(app.RequireById(id));

        app.Click(app.RequireById("theme-glass-60"));
        app.Pump(4);
        Assert.Equal(0.60, store.GlassOpacity.Peek());
        Assert.Contains("glass-60", app.RequireById("app-root").ClassName);
        Assert.Contains("is-active", app.RequireById("theme-glass-60").ClassName);

        app.Click(app.RequireById("theme-glass-100"));
        app.Pump(4);
        Assert.Equal(1.00, store.GlassOpacity.Peek());
        Assert.Contains("glass-100", app.RequireById("app-root").ClassName);

        var preview = app.RequireById("theme-preview");
        Assert.NotNull(preview);
        app.Click(app.RequireById("theme-density-compact"));
        app.Pump(4);
        Assert.Equal("compact", store.Density.Peek());
        Assert.Contains("density-compact", app.RequireById("app-root").ClassName);
        Assert.Contains("is-active", app.RequireById("theme-density-compact").ClassName);

        app.Click(app.RequireById("theme-density-comfortable"));
        app.Pump(4);
        Assert.Equal("comfortable", store.Density.Peek());
        Assert.Contains("density-comfortable", app.RequireById("app-root").ClassName);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_SettingsUi_ResetButton_RestoresDefaultsWhileKeepingOtherSettings()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        store.SetLight(true);
        store.SetAccent("ember");
        store.ToggleHidden();
        store.SetThemePreset("mono");
        store.SetSolidMode(false);
        store.SetAccentCustom("#CC3366");
        store.SetGlassOpacity(0.60);
        store.SetDensity("compact");
        store.SetBackdropOpacity(0.45);
        store.OpenSettings();
        app.Pump(4);
        Assert.NotNull(app.RequireById("theme-reset"));

        app.Click(app.RequireById("theme-reset"));
        app.Pump(4);
        Assert.Equal("classic", store.ThemePreset.Peek());
        Assert.True(store.SolidMode.Peek());
        Assert.Equal("", store.AccentCustom.Peek());
        Assert.Equal(0.85, store.GlassOpacity.Peek());
        Assert.Equal("comfortable", store.Density.Peek());
        Assert.Equal("", store.BackdropImagePath.Peek());
        Assert.Equal(0.28, store.BackdropOpacity.Peek());
        Assert.True(store.IsLight.Peek());
        Assert.Equal("ember", store.Accent.Peek());
        Assert.True(store.ShowHidden.Peek());
        string rootClass = app.RequireById("app-root").ClassName;
        Assert.Contains("preset-classic", rootClass);
        Assert.Contains("glass-85", rootClass);
        Assert.Contains("density-comfortable", rootClass);
        Assert.Contains("solid-mode", rootClass);
        Assert.DoesNotContain("accent-custom", rootClass);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_SettingsUi_ShowsThemeStudioControls_At1440x900()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, 1440, 900);
        store.OpenSettings();
        app.Pump(4);

        foreach (string id in new[]
        {
            "theme-preview", "theme-accent-custom", "theme-accent-apply", "theme-accent-clear", "theme-reset",
            "theme-glass-60", "theme-glass-75", "theme-glass-85", "theme-glass-100",
            "theme-density-comfortable", "theme-density-compact",
            "accent-aurora", "accent-azure", "accent-violet", "accent-ember",
            "set-theme-dark", "set-theme-light", "set-reduce-motion",
        })
        {
            Assert.NotNull(app.FindById(id));
        }
        var scroll = FindByClass(app, "settings-scroll");
        Assert.True(scroll.BoundingRect.Height <= 900);
        var scrollStyle = scroll.ComputedStyle;
        Assert.NotNull(scrollStyle);
        Assert.Equal("Auto", scrollStyle.OverflowY.ToString());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_SettingsUi_ChangesPersistAndReload()
    {
        using var ws = new TempWorkspace("theme-ui-persist");
        string path = SettingsPath(ws);
        using (var store = NewStore(persist: true, settingsPath: path, indexDirectory: ws.Dir("profile/index")))
        using (var app = HeadlessApp.Start(store))
        {
            store.OpenSettings();
            app.Pump(4);
            app.Click(app.RequireById("theme-preset-midnight"));
            app.Pump(3);
            app.Click(app.RequireById("theme-glass-75"));
            app.Pump(3);
            app.Click(app.RequireById("theme-density-compact"));
            app.Pump(3);
            app.Click(app.RequireById("theme-accent-custom"));
            app.SendText("#AA33CC");
            app.Pump(2);
            app.Click(app.RequireById("theme-accent-apply"));
            app.Pump(3);
            Assert.Equal("midnight", store.ThemePreset.Peek());
            Assert.Equal(0.75, store.GlassOpacity.Peek());
            Assert.Equal("compact", store.Density.Peek());
            Assert.Equal("#aa33cc", store.AccentCustom.Peek());
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }

        using var restored = NewStore(persist: true, settingsPath: path, indexDirectory: ws.Dir("profile/index"));
        Assert.Equal("midnight", restored.ThemePreset.Peek());
        Assert.Equal(0.75, restored.GlassOpacity.Peek());
        Assert.Equal("compact", restored.Density.Peek());
        Assert.Equal("#aa33cc", restored.AccentCustom.Peek());
        Assert.Equal("#aa33cc", restored.ThemeAccentDraft.Peek());
    }

    [Fact]
    public void Headless_Overlays_ShareCustomAccentAndPresetTokens_ZeroDiagnostics()
    {
        using var store = NewStore();
        store.SetSolidMode(false);
        using var app = HeadlessApp.Start(store);
        store.SetThemePreset("sunset");
        store.SetAccentCustom("#00AAFF");
        app.Pump(3);

        void CheckOverlay(string cls, Action open, Action close)
        {
            open();
            app.Pump(3);
            var overlay = FindByClass(app, cls);
            Assert.Contains("app-scope", overlay.ClassNames());
            Assert.Contains("accent-custom", overlay.ClassNames());
            Assert.Contains("preset-sunset", overlay.ClassNames());
            Assert.Contains("#00aaff", GetVar(overlay, "--accent").ToLowerInvariant());
            Assert.Contains("rgba(0, 170, 255", GetVar(overlay, "--accent-soft"));
            close();
            app.Pump(2);
        }

        CheckOverlay("settings-backdrop", store.OpenSettings, store.CloseSettings);
        CheckOverlay("cmdk-backdrop", store.OpenCommandPalette, () => store.CommandOpen.Value = false);
        CheckOverlay("tc-backdrop", store.OpenTaskCenter, store.CloseTaskCenter);
        CheckOverlay("modal-backdrop", store.OpenAboutDialog, store.CloseDialog);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void MinimalPreset_IsRegistered_AndNormalizesPersists()
    {
        var info = ThemeRuntime.Presets.First(p => p.Id == "minimal");
        Assert.Equal("极简", info.Label);
        Assert.Equal("MINIMAL", info.Subtitle);
        Assert.Equal(6, ThemeRuntime.Presets.Length);
        Assert.Equal(6, ThemeSettingValues.PresetIds.Length);
        Assert.Equal("minimal", ThemeRuntime.NormalizePreset("  MINIMAL "));
        Assert.Equal("minimal", ThemeRuntime.PresetInfo("minimal").Id);
        Assert.Equal("classic", ThemeRuntime.NormalizePreset("minimal-extra"));
        Assert.Equal("classic", ThemeRuntime.NormalizePreset("unknown"));

        var settings = new AwafSettings { ThemePreset = " MINIMAL " };
        settings.Normalize();
        Assert.Equal("minimal", settings.ThemePreset);

        using var ws = new TempWorkspace("theme-minimal-persist");
        string path = SettingsPath(ws);
        Assert.True(SettingsStore.Save(new AwafSettings { ThemePreset = "minimal", IsLight = true }, path));
        var loaded = SettingsStore.Load(path);
        Assert.Equal("minimal", loaded.ThemePreset);
        Assert.True(loaded.IsLight);

        // Legacy settings without theme fields remain safe and fall back to classic.
        string legacy = ws.Write("legacy.json", """{ "IsLight": false, "ShowHidden": true }""");
        Assert.Equal("classic", SettingsStore.Load(legacy).ThemePreset);
    }

    [Fact]
    public void MinimalPreset_RootAndScopeClasses_IncludePresetMinimal()
    {
        using var store = NewStore();
        store.SetThemePreset(" MINIMAL ");
        Assert.Equal("minimal", store.ThemePreset.Peek());

        string[] root = ThemeRuntime.RootClass(store).Split(' ');
        string[] scope = ThemeRuntime.ScopeClass(store).Split(' ');
        Assert.Contains("preset-minimal", root);
        Assert.Contains("preset-minimal", scope);
        Assert.DoesNotContain("preset-classic", root);

        store.SetAccentCustom("#FF3366");
        Assert.Contains("preset-minimal", ThemeRuntime.RootClass(store).Split(' '));
        Assert.Contains("preset-minimal", ThemeRuntime.ScopeClass(store).Split(' '));
        Assert.Contains("accent-custom", ThemeRuntime.ScopeClass(store).Split(' '));

        string dynamicCss = ThemeRuntime.BuildDynamicCss(store);
        Assert.Contains(".app.theme-dark.preset-minimal.glass-85", dynamicCss);
        Assert.Contains(".app.theme-light.preset-minimal.glass-85", dynamicCss);
        Assert.Contains("--panel: rgba(24, 25, 28,", dynamicCss);
        Assert.Contains("--panel: rgba(252, 251, 248,", dynamicCss);
    }

    [Fact]
    public void MinimalPreset_Css_DefinesNeutralTokensQuietBackdropAndCalmControls()
    {
        string css = AppStyles.Css;
        Assert.Contains(".app.preset-minimal, .app-scope.preset-minimal", css);
        Assert.Contains(".app.theme-light.preset-minimal, .app-scope.theme-light.preset-minimal", css);
        Assert.Contains(".app.preset-minimal:not(.accent-custom)", css);
        Assert.Contains(".app.theme-light.preset-minimal:not(.accent-custom)", css);

        // Neutral accents, quiet borders and selection tokens for both modes.
        Assert.Contains("--accent: #c7c8cc;", css);
        Assert.Contains("--accent: #4c4b48;", css);
        Assert.Contains("--row-selected: rgba(200, 202, 207, 0.10);", css);
        Assert.Contains("--row-selected: rgba(60, 58, 54, 0.085);", css);
        Assert.Contains("--grid-line: rgba(255, 255, 255, 0);", css);
        Assert.Contains("--grid-line: rgba(40, 36, 30, 0);", css);

        // Decorative backdrop removed; primary buttons, selection and focus stay deliberate.
        Assert.Contains(".app.preset-minimal .bg-glow, .app-scope.preset-minimal .bg-glow", css);
        Assert.Contains(".app.preset-minimal .bg-grid, .app-scope.preset-minimal .bg-grid", css);
        Assert.Contains(".app.preset-minimal .btn.primary, .app-scope.preset-minimal .btn.primary", css);
        Assert.Contains(".app.preset-minimal .file-row.is-selected", css);
        Assert.Contains(".app.preset-minimal .btn:focus-visible", css);
        Assert.Contains(".theme-preset-swatch.preset-swatch-minimal", css);
        Assert.Contains("grid-template-columns: repeat(6, minmax(0, 1fr))", css);
    }

    [Fact]
    public void Headless_MinimalPreset_UsesNeutralTokensDarkAndLight_ZeroDiagnostics()
    {
        using var store = NewStore();
        store.SetSolidMode(false);
        using var app = HeadlessApp.Start(store);
        var root = app.RequireById("app-root");

        foreach (bool light in new[] { false, true })
        {
            store.SetLight(light);
            store.SetAccent("violet");
            store.SetThemePreset("minimal");
            app.Pump(4);

            Assert.Contains("preset-minimal", root.ClassName);
            Assert.Equal(light ? "#f4f2ee" : "#121315", GetVar(root, "--bg").ToLowerInvariant());
            Assert.Equal(light ? "#4c4b48" : "#c7c8cc", GetVar(root, "--accent").ToLowerInvariant());
            Assert.DoesNotContain("#b69cff", GetVar(root, "--accent").ToLowerInvariant());
            Assert.Equal(light ? "rgba(60, 58, 54, 0.085)" : "rgba(200, 202, 207, 0.1)", GetVar(root, "--row-selected"));
            Assert.Contains(", 0)", GetVar(root, "--grid-line"));
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }
    }

    [Fact]
    public void Headless_MinimalPreset_CustomAccent_AppliesLiveAndKeepsMinimalSurfaces()
    {
        using var store = NewStore();
        store.SetSolidMode(false);
        using var app = HeadlessApp.Start(store);
        var root = app.RequireById("app-root");
        store.SetThemePreset("minimal");
        Assert.True(store.SetAccentCustom("#FF3366"));
        app.Pump(4);

        Assert.Contains("preset-minimal", root.ClassName);
        Assert.Contains("accent-custom", root.ClassName);
        Assert.Contains("#ff3366", GetVar(root, "--accent").ToLowerInvariant());
        Assert.Contains("rgba(255, 51, 102", GetVar(root, "--accent-soft"));
        Assert.Equal("#121315", GetVar(root, "--bg").ToLowerInvariant());

        store.SetLight(true);
        app.Pump(4);
        Assert.Contains("preset-minimal", root.ClassName);
        Assert.Contains("#ff3366", GetVar(root, "--accent").ToLowerInvariant());
        Assert.Equal("#f4f2ee", GetVar(root, "--bg").ToLowerInvariant());

        store.OpenSettings();
        app.Pump(4);
        var overlay = FindByClass(app, "settings-backdrop");
        Assert.Contains("preset-minimal", overlay.ClassNames());
        Assert.Contains("accent-custom", overlay.ClassNames());
        Assert.Contains("#ff3366", GetVar(overlay, "--accent").ToLowerInvariant());
        store.CloseSettings();
        app.Pump(2);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_SettingsUi_MinimalPresetCard_ShowsSwitchesAndPersists()
    {
        using var ws = new TempWorkspace("theme-ui-minimal");
        string path = SettingsPath(ws);
        using (var store = NewStore(persist: true, settingsPath: path, indexDirectory: ws.Dir("profile/index")))
        using (var app = HeadlessApp.Start(store, 1440, 900))
        {
            store.OpenSettings();
            app.Pump(4);
            foreach (var preset in ThemeRuntime.Presets)
                Assert.NotNull(app.FindById("theme-preset-" + preset.Id));

            var card = app.RequireById("theme-preset-minimal");
            var drawer = FindByClass(app, "settings-drawer");
            Assert.True(card.BoundingRect.Width >= 80, $"minimal preset card too narrow: {card.BoundingRect.Width}");
            Assert.True(card.BoundingRect.X >= drawer.BoundingRect.X);
            Assert.True(card.BoundingRect.X + card.BoundingRect.Width <= drawer.BoundingRect.X + drawer.BoundingRect.Width + 1);

            app.Click(card);
            app.Pump(4);
            Assert.Equal("minimal", store.ThemePreset.Peek());
            Assert.Contains("preset-minimal", app.RequireById("app-root").ClassName);
            Assert.Contains("is-active", app.RequireById("theme-preset-minimal").ClassName);
            Assert.DoesNotContain("is-active", app.RequireById("theme-preset-classic").ClassName);
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }

        using var restored = NewStore(persist: true, settingsPath: path, indexDirectory: ws.Dir("profile/index"));
        Assert.Equal("minimal", restored.ThemePreset.Peek());
    }
}

internal static class ElementThemeTestExtensions
{
    public static string ClassNames(this Element element) => string.Join(" ", element.Classes);
}
