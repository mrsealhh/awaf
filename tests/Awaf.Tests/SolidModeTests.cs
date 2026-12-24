using System.Reflection;
using System.Text.Json;
using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class SolidModeTests
{
    const string TinyPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAYAAADED76LAAAAXElEQVR42hXKMQEDQQgAsJPyUpCCFKQgBSk4acOQLe+9+n0ESdEMy3ufQJAUzbDfhRAIkqIZNi6kQJAUzbB5oQSCpGiGrQstECRFM2xfGIEgKZph58IKBEnRDMsf+pGXwU1D2IUAAAAASUVORK5CYII=";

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

    static string Attr(Element element, string name)
    {
        foreach (var pair in element.Attributes)
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                return pair.Value;
        return "";
    }

    static string NodeText(Element element)
    {
        foreach (string name in new[] { "Text", "Content", "Value", "TextContent" })
        {
            var property = element.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property?.GetValue(element) is string value && value.Length > 0) return value;
        }
        return "";
    }

    static string CssRule(string selector)
    {
        string css = AppStyles.Css;
        int index = css.IndexOf(selector, StringComparison.Ordinal);
        Assert.True(index >= 0, "missing selector: " + selector);
        int open = css.IndexOf('{', index);
        int close = css.IndexOf('}', open);
        Assert.True(open > index && close > open, "malformed rule: " + selector);
        return css[(open + 1)..close];
    }

    static string SolidBlock()
    {
        string css = AppStyles.Css;
        int start = css.IndexOf("/* ---------- Solid color mode", StringComparison.Ordinal);
        Assert.True(start > 0);
        return css[start..];
    }

    static void AssertCalmSelection(string selector, bool allowSidebarRail = false)
    {
        string body = CssRule(selector);
        Assert.Contains("background-color: var(--sel-bg)", body);
        Assert.Contains("border-color: var(--sel-border)", body);
        Assert.DoesNotContain("linear-gradient", body);
        Assert.DoesNotContain("radial-gradient", body);
        Assert.DoesNotContain("background-image", body);
        Assert.DoesNotContain("accent-soft", body);
        Assert.DoesNotContain("accent-shadow", body);
        Assert.DoesNotContain("transform", body);
        Assert.DoesNotContain("scale(", body);
        if (allowSidebarRail)
        {
            Assert.Contains("box-shadow: inset 2px 0 0 var(--accent)", body);
            Assert.DoesNotContain("var(--accent-shadow)", body);
        }
        else
        {
            Assert.DoesNotContain("box-shadow: inset", body);
            Assert.DoesNotContain("box-shadow: 0", body);
            Assert.DoesNotContain("box-shadow: var", body);
        }
    }

    // ---- Settings model -------------------------------------------------------------------------------

    [Fact]
    public void Settings_SolidMode_DefaultsToOn()
    {
        var settings = new AwafSettings();
        Assert.True(settings.SolidMode);
        Assert.True(ThemeSettingValues.DefaultSolidMode);
        Assert.False(ThemeSettingValues.NormalizeSolidMode(false));
        Assert.True(ThemeSettingValues.NormalizeSolidMode(true));
    }

    [Fact]
    public void Settings_Normalize_Clone_PreservesSolidMode()
    {
        var settings = new AwafSettings { SolidMode = true, ThemePreset = "forest", Density = "compact" };
        settings.Normalize();
        Assert.True(settings.SolidMode);

        var clone = settings.Clone();
        Assert.True(clone.SolidMode);
        clone.SolidMode = false;
        Assert.True(settings.SolidMode);
        Assert.Equal("forest", settings.ThemePreset);
    }

    [Fact]
    public void Settings_SaveLoad_RoundTripsSolidMode()
    {
        using var ws = new TempWorkspace("solid-settings");
        string path = SettingsPath(ws);

        Assert.True(SettingsStore.Save(new AwafSettings { SolidMode = true, IsLight = true, ThemePreset = "minimal" }, path));
        var loaded = SettingsStore.Load(path);
        Assert.True(loaded.SolidMode);
        Assert.True(loaded.IsLight);
        Assert.Equal("minimal", loaded.ThemePreset);

        Assert.True(SettingsStore.Save(new AwafSettings { SolidMode = false }, path));
        Assert.False(SettingsStore.Load(path).SolidMode);

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        Assert.True(doc.RootElement.TryGetProperty("SolidMode", out var solid));
        Assert.False(solid.GetBoolean());
    }

    [Fact]
    public void Settings_Load_LegacyJsonWithoutSolidMode_DefaultsOn()
    {
        using var ws = new TempWorkspace("solid-legacy");
        string path = ws.Write("settings.json", """
            {
              "IsLight": true,
              "Accent": "ember",
              "ThemePreset": "sunset",
              "GlassOpacity": 0.6,
              "Density": "compact",
              "ShowHidden": true
            }
            """);
        var loaded = SettingsStore.Load(path);
        Assert.True(loaded.SolidMode);
        Assert.True(loaded.IsLight);
        Assert.Equal("ember", loaded.Accent);
        Assert.Equal("sunset", loaded.ThemePreset);
        Assert.Equal(0.6, loaded.GlassOpacity);
        Assert.Equal("compact", loaded.Density);
        Assert.True(loaded.ShowHidden);
    }

    [Fact]
    public void MemoryBudget_Profiles_SelectByMode_AndReduceStyledFootprint()
    {
        var solid = MemoryBudget.For(true);
        var styled = MemoryBudget.For(false);
        Assert.True(solid.SolidMode);
        Assert.False(styled.SolidMode);
        Assert.Equal(MemoryBudget.Solid, solid);
        Assert.Equal(MemoryBudget.Styled, styled);

        // Both profiles stay bounded; solid mode is the tightest.
        Assert.InRange(solid.ShellIconMaxEntries, 1, styled.ShellIconMaxEntries);
        Assert.InRange(solid.ShellIconMaxBytes, 1, styled.ShellIconMaxBytes);
        Assert.InRange(solid.RenderImageCacheBytes, 1, styled.RenderImageCacheBytes);
        Assert.InRange(solid.RenderGlyphCacheBytes, 1, styled.RenderGlyphCacheBytes);
        Assert.InRange(solid.RetainedImageBytes, 1, styled.RetainedImageBytes);
        Assert.InRange(solid.RetainedEncodedBytes, 1, styled.RetainedEncodedBytes);
        Assert.InRange(solid.TextShapeCacheEntries, 1, styled.TextShapeCacheEntries);
        Assert.InRange(solid.ThumbnailCacheMaxEntries, 1, styled.ThumbnailCacheMaxEntries);
        Assert.InRange(solid.ThumbnailCacheMaxBytes, 1, styled.ThumbnailCacheMaxBytes);
        Assert.InRange(solid.PendingThumbnailMaxEntries, 1, styled.PendingThumbnailMaxEntries);
        Assert.InRange(solid.PendingThumbnailMaxBytes, 1, styled.PendingThumbnailMaxBytes);
        Assert.InRange(solid.PreviewImageMaxEntries, 1, styled.PreviewImageMaxEntries);
        Assert.InRange(solid.PreviewImageMaxBytes, 1, styled.PreviewImageMaxBytes);

        // Styled mode is meaningfully tighter than the historic caps while preserving visuals.
        Assert.True(styled.ShellIconMaxEntries < 192);
        Assert.True(styled.ShellIconMaxBytes < 4L * 1024 * 1024);
        Assert.True(styled.RenderImageCacheBytes < 8L * 1024 * 1024);
        Assert.True(styled.RenderGlyphCacheBytes < 4L * 1024 * 1024);
        Assert.True(styled.RetainedImageBytes < 16L * 1024 * 1024);
        Assert.True(styled.RetainedEncodedBytes < 16L * 1024 * 1024);
        Assert.True(styled.TextShapeCacheEntries < 1024);
        Assert.True(styled.ThumbnailCacheMaxEntries < 64);
        Assert.True(styled.ThumbnailCacheMaxBytes < 24L * 1024 * 1024);
        Assert.True(styled.PendingThumbnailMaxEntries < 32);
        Assert.True(styled.PendingThumbnailMaxBytes < 8L * 1024 * 1024);
        Assert.True(styled.PreviewImageMaxEntries < 8);
        Assert.True(styled.PreviewImageMaxBytes < 16L * 1024 * 1024);
        Assert.True(solid.ShellIconMaxEntries < styled.ShellIconMaxEntries);
        Assert.True(solid.RetainedImageBytes < styled.RetainedImageBytes);
        Assert.True(solid.ThumbnailCacheMaxEntries < styled.ThumbnailCacheMaxEntries);
    }

    [Fact]
    public void Store_ExplicitSavedSolidModeFalse_RestoresStyledModeAndBudgets()
    {
        using var ws = new TempWorkspace("solid-explicit-false");
        string path = SettingsPath(ws);
        Assert.True(SettingsStore.Save(new AwafSettings { SolidMode = false }, path));
        try
        {
            using var store = NewStore(persist: true, settingsPath: path);
            Assert.False(store.SolidMode.Peek());
            Assert.DoesNotContain("solid-mode", ThemeRuntime.RootClass(store).Split(' '));
            Assert.Equal(MemoryBudget.Styled, store.CurrentMemoryBudget);
            Assert.Equal(MemoryBudget.StyledThumbnailCacheMaxEntries, store.ThumbnailCacheMaxEntries);
            Assert.Equal(MemoryBudget.StyledThumbnailCacheMaxBytes, store.ThumbnailCacheMaxBytes);
            Assert.Equal(MemoryBudget.StyledPendingThumbnailMaxEntries, store.PendingThumbnailMaxEntries);
            Assert.Equal(MemoryBudget.StyledPreviewImageMaxEntries, store.PreviewImageMaxEntries);
            Assert.Equal(MemoryBudget.StyledShellIconMaxEntries, ShellIconService.CurrentMaxEntries);
            Assert.Equal(MemoryBudget.StyledShellIconMaxBytes, ShellIconService.CurrentMaxBytes);
        }
        finally
        {
            ShellIconService.ConfigureBudget(MemoryBudget.ShellIconMaxEntries, MemoryBudget.ShellIconMaxBytes);
        }
    }

    [Fact]
    public void Store_ModeSwitch_AppliesMemoryBudgets_TrimsCachesAndReleasesStyledBackdrop()
    {
        using var ws = new TempWorkspace("solid-mode-budgets");
        string image = ws.WriteBytes("wall.png", Convert.FromBase64String(TinyPngBase64));
        var solid = MemoryBudget.For(true);
        var styled = MemoryBudget.For(false);
        using var store = NewStore();
        try
        {
            Assert.True(store.SolidMode.Peek());
            Assert.Equal(solid, store.CurrentMemoryBudget);
            Assert.Equal(solid.ThumbnailCacheMaxEntries, store.ThumbnailCacheMaxEntries);
            Assert.Equal(solid.ThumbnailCacheMaxBytes, store.ThumbnailCacheMaxBytes);
            Assert.Equal(solid.PendingThumbnailMaxEntries, store.PendingThumbnailMaxEntries);
            Assert.Equal(solid.PendingThumbnailMaxBytes, store.PendingThumbnailMaxBytes);
            Assert.Equal(solid.PreviewImageMaxEntries, store.PreviewImageMaxEntries);
            Assert.Equal(solid.PreviewImageMaxBytes, store.PreviewImageMaxBytes);
            Assert.Equal(solid.ShellIconMaxEntries, ShellIconService.CurrentMaxEntries);
            Assert.Equal(solid.ShellIconMaxBytes, ShellIconService.CurrentMaxBytes);

            using var app = HeadlessApp.Start(store, 1440, 900);
            var images = app.Host.Root.Images;
            Assert.True(images.MaxRetainedDecodedBytes <= solid.RetainedImageBytes);
            Assert.True(images.MaxEncodedBytes <= solid.RetainedEncodedBytes);
            Assert.DoesNotContain(app.Descendants(), e => e.Classes.Contains("hero-visual"));
            Assert.DoesNotContain(app.Descendants(), e => e.Classes.Contains("orbit-canvas"));

            store.SetSolidMode(false);
            app.Pump(4);
            Assert.Equal(styled, store.CurrentMemoryBudget);
            Assert.Equal(styled.ThumbnailCacheMaxEntries, store.ThumbnailCacheMaxEntries);
            Assert.Equal(styled.ThumbnailCacheMaxBytes, store.ThumbnailCacheMaxBytes);
            Assert.Equal(styled.PendingThumbnailMaxEntries, store.PendingThumbnailMaxEntries);
            Assert.Equal(styled.PendingThumbnailMaxBytes, store.PendingThumbnailMaxBytes);
            Assert.Equal(styled.PreviewImageMaxEntries, store.PreviewImageMaxEntries);
            Assert.Equal(styled.PreviewImageMaxBytes, store.PreviewImageMaxBytes);
            Assert.Equal(styled.ShellIconMaxEntries, ShellIconService.CurrentMaxEntries);
            Assert.Equal(styled.ShellIconMaxBytes, ShellIconService.CurrentMaxBytes);
            Assert.Equal(styled.RetainedImageBytes, images.MaxRetainedDecodedBytes);
            Assert.Equal(styled.RetainedEncodedBytes, images.MaxEncodedBytes);
            Assert.Contains(app.Descendants(), e => e.Classes.Contains("hero-visual"));
            Assert.True(store.SetBackdropImage(image));
            Assert.NotNull(store.BackdropSource);
            app.Pump(4);
            Assert.NotNull(app.FindById("bg-backdrop-image"));

            // Fill more preview entries than solid mode allows, then switch: LRU budget shrinks immediately.
            byte[] png = Convert.FromBase64String(TinyPngBase64);
            for (int i = 0; i <= styled.PreviewImageMaxEntries; i++)
            {
                var data = new PreviewData(
                    $@"C:\virtual\solid-preview{i}.png", $"solid-preview{i}.png", PreviewKind.Image, FileKind.Image,
                    png.Length, DateTime.Now, DateTime.Now, ImageBytes: png, PixelWidth: 8, PixelHeight: 8);
                Assert.NotNull(store.PreviewImage(data));
            }
            Assert.Equal(styled.PreviewImageMaxEntries, store.PreviewImageCacheCount);
            Assert.True(store.PreviewImageCacheBytes <= styled.PreviewImageMaxBytes);

            store.SetSolidMode(true);
            app.Pump(4);
            Assert.Equal(solid, store.CurrentMemoryBudget);
            Assert.Equal(solid.ThumbnailCacheMaxEntries, store.ThumbnailCacheMaxEntries);
            Assert.Equal(solid.ShellIconMaxEntries, ShellIconService.CurrentMaxEntries);
            Assert.Equal(solid.ShellIconMaxBytes, ShellIconService.CurrentMaxBytes);
            Assert.True(store.PreviewImageCacheCount <= solid.PreviewImageMaxEntries);
            Assert.True(store.PreviewImageCacheBytes <= solid.PreviewImageMaxBytes);
            Assert.Equal(solid.RetainedImageBytes, images.MaxRetainedDecodedBytes);
            Assert.Equal(solid.RetainedEncodedBytes, images.MaxEncodedBytes);
            Assert.Null(store.BackdropSource);
            Assert.Equal(image, store.BackdropImagePath.Peek());
            Assert.Null(app.FindById("bg-backdrop-image"));
            Assert.Empty(FindByClass(app, "bg-layer").Children);
            Assert.DoesNotContain("has-backdrop", app.RequireById("app-root").ClassName.Split(' '));
            Assert.DoesNotContain(app.Descendants(), e => e.Classes.Contains("hero-visual"));
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);

            // Returning to styled mode restores the budgets and lazily reloads the preserved backdrop.
            store.SetSolidMode(false);
            app.Pump(4);
            Assert.Equal(styled, store.CurrentMemoryBudget);
            Assert.Equal(styled.RetainedImageBytes, images.MaxRetainedDecodedBytes);
            Assert.Equal(styled.RetainedEncodedBytes, images.MaxEncodedBytes);
            Assert.NotNull(store.BackdropSource);
            Assert.NotNull(app.FindById("bg-backdrop-image"));
            Assert.True(FindByClass(app, "bg-layer").Children.Count >= 5);
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }
        finally
        {
            ShellIconService.ConfigureBudget(MemoryBudget.ShellIconMaxEntries, MemoryBudget.ShellIconMaxBytes);
        }
    }

    // ---- Store & ThemeRuntime -------------------------------------------------------------------------

    [Fact]
    public void Store_SetToggleSolidMode_UpdatesStateAndRootScopeClasses()
    {
        using var store = NewStore();
        Assert.True(store.SolidMode.Peek());
        Assert.Contains("solid-mode", ThemeRuntime.RootClass(store).Split(' '));
        Assert.Contains("solid-mode", ThemeRuntime.ScopeClass(store).Split(' '));

        store.SetSolidMode(false);
        Assert.False(store.SolidMode.Peek());
        Assert.DoesNotContain("solid-mode", ThemeRuntime.RootClass(store).Split(' '));
        Assert.DoesNotContain("solid-mode", ThemeRuntime.ScopeClass(store).Split(' '));

        store.ToggleSolidMode();
        Assert.True(store.SolidMode.Peek());
        Assert.Contains("solid-mode", ThemeRuntime.RootClass(store).Split(' '));
        Assert.Contains("solid-mode", ThemeRuntime.ScopeClass(store).Split(' '));

        store.ToggleSolidMode();
        Assert.False(store.SolidMode.Peek());
        Assert.DoesNotContain("solid-mode", ThemeRuntime.RootClass(store));
    }

    [Fact]
    public void ThemeRuntime_SolidMode_AppendsClassOnlyWhenEnabled()
    {
        using var store = NewStore();
        Assert.Equal("app theme-dark accent-aurora preset-classic glass-85 density-comfortable motion solid-mode", ThemeRuntime.RootClass(store));
        Assert.Equal("app-scope theme-dark accent-aurora preset-classic glass-85 density-comfortable solid-mode", ThemeRuntime.ScopeClass(store));

        store.SetSolidMode(false);
        Assert.Equal("app theme-dark accent-aurora preset-classic glass-85 density-comfortable motion", ThemeRuntime.RootClass(store));
        Assert.Equal("app-scope theme-dark accent-aurora preset-classic glass-85 density-comfortable", ThemeRuntime.ScopeClass(store));

        store.SetSolidMode(true);
        Assert.EndsWith(" solid-mode", ThemeRuntime.RootClass(store));
        Assert.EndsWith(" solid-mode", ThemeRuntime.ScopeClass(store));
    }

    [Fact]
    public void Store_SolidMode_CombinesWithThemePresetAccentGlassAndDensity()
    {
        using var store = NewStore();
        store.SetLight(true);
        store.SetThemePreset("forest");
        store.SetAccent("violet");
        store.SetAccentCustom("#FF7A59");
        store.SetGlassOpacity(0.60);
        store.SetDensity("compact");
        store.SetSolidMode(true);

        foreach (string cls in new[] { "app", "theme-light", "accent-violet", "accent-custom", "preset-forest", "glass-60", "density-compact", "solid-mode" })
            Assert.Contains(cls, ThemeRuntime.RootClass(store).Split(' '));
        foreach (string cls in new[] { "app-scope", "theme-light", "accent-violet", "accent-custom", "preset-forest", "glass-60", "density-compact", "solid-mode" })
            Assert.Contains(cls, ThemeRuntime.ScopeClass(store).Split(' '));
    }

    [Fact]
    public void ThemeRuntime_SolidMode_DoesNotChangeDynamicCss()
    {
        using var store = NewStore();
        store.SetThemePreset("minimal");
        store.SetAccentCustom("#FF3366");
        store.SetSolidMode(false);
        store.SetBackdropImage(Path.Combine(Path.GetTempPath(), "awaf-solid-missing.png"));
        string before = ThemeRuntime.BuildDynamicCss(store);
        store.SetSolidMode(true);
        string after = ThemeRuntime.BuildDynamicCss(store);

        Assert.Equal(before, after);
        Assert.DoesNotContain("solid-mode", after);
        Assert.Contains("--accent: #ff3366;", after);
        Assert.Contains(".app.theme-dark.preset-minimal.glass-85", after);
    }

    [Fact]
    public void Store_SolidMode_ExplicitFalsePersistsAcrossReload_AndResetRestoresDefaultOn()
    {
        using var ws = new TempWorkspace("solid-persist");
        string path = SettingsPath(ws);
        using (var store = NewStore(persist: true, settingsPath: path))
        {
            Assert.True(store.SolidMode.Peek());
            store.SetThemePreset("midnight");
            store.SetSolidMode(false);
            Assert.False(store.SolidMode.Peek());
            Assert.DoesNotContain("solid-mode", ThemeRuntime.RootClass(store));
        }

        using (var doc = JsonDocument.Parse(File.ReadAllText(path)))
        {
            Assert.True(doc.RootElement.TryGetProperty("SolidMode", out var solid));
            Assert.False(solid.GetBoolean());
        }

        using var restored = NewStore(persist: true, settingsPath: path);
        Assert.False(restored.SolidMode.Peek());
        Assert.Equal("midnight", restored.ThemePreset.Peek());
        Assert.DoesNotContain("solid-mode", ThemeRuntime.RootClass(restored).Split(' '));
        Assert.DoesNotContain("solid-mode", ThemeRuntime.ScopeClass(restored).Split(' '));

        restored.ResetAppearance();
        Assert.True(restored.SolidMode.Peek());
        Assert.Equal("classic", restored.ThemePreset.Peek());
        Assert.Contains("solid-mode", ThemeRuntime.RootClass(restored).Split(' '));
        Assert.Contains("solid-mode", ThemeRuntime.ScopeClass(restored).Split(' '));

        using var afterReset = NewStore(persist: true, settingsPath: path);
        Assert.True(afterReset.SolidMode.Peek());
        Assert.Equal("classic", afterReset.ThemePreset.Peek());
        Assert.Contains("solid-mode", ThemeRuntime.RootClass(afterReset).Split(' '));
    }

    // ---- Solid mode CSS --------------------------------------------------------------------------------

    [Fact]
    public void SolidMode_Css_DefinesOpaqueDarkAndLightTokens()
    {
        string solid = SolidBlock();
        Assert.Contains(".app.solid-mode.solid-mode.solid-mode.solid-mode.theme-dark", solid);
        Assert.Contains(".app-scope.solid-mode.solid-mode.solid-mode.solid-mode.theme-dark", solid);
        Assert.Contains(".app.solid-mode.solid-mode.solid-mode.solid-mode.theme-light", solid);
        Assert.Contains(".app-scope.solid-mode.solid-mode.solid-mode.solid-mode.theme-light", solid);

        foreach (string token in new[]
        {
            "--solid-window: #1f1f1f;", "--solid-panel: #262626;", "--solid-sidebar: #2b2b2b;", "--solid-header: #272727;",
            "--solid-border: #3a3a3a;", "--solid-hover: #333333;", "--solid-text: #f2f2f2;", "--solid-text-2: #b8b8b8;",
            "--bg: #1f1f1f;", "--panel: #262626;", "--sidebar-bg: #2b2b2b;", "--border: #3a3a3a;",
            "--solid-window: #ffffff;", "--solid-panel: #f9f9f9;", "--solid-sidebar: #f3f3f3;", "--solid-header: #f5f5f5;",
            "--solid-border: #e1e1e1;", "--solid-hover: #eeeeee;", "--solid-text: #1b1b1b;", "--solid-text-2: #5a5a5a;",
            "--bg: #ffffff;", "--panel: #f9f9f9;", "--sidebar-bg: #f3f3f3;", "--border: #e1e1e1;",
        })
            Assert.Contains(token, solid);

        // Opaque selected surfaces and neutral selection tokens replace translucent accent glass.
        Assert.Contains("--sel-bg: #3a3a3a;", solid);
        Assert.Contains("--sel-bg: #e8e8e8;", solid);
        Assert.Contains("--row-selected: #3a3a3a;", solid);
        Assert.Contains("--glow-a: transparent;", solid);
        Assert.Contains("--shadow: none;", solid);
    }

    [Fact]
    public void SolidMode_Css_RemovesBackdropFilterShadowsGradientsAnimationAndLargeRadii()
    {
        string solid = SolidBlock();
        Assert.Contains("backdrop-filter: none !important;", solid);
        Assert.Contains("background-image: none !important;", solid);
        Assert.Contains("box-shadow: none;", solid);
        Assert.Contains("text-shadow: none !important;", solid);
        Assert.Contains("filter: none !important;", solid);
        Assert.Contains("animation: none !important;", solid);
        Assert.Contains("transition: none !important;", solid);
        Assert.Contains("border-radius: 2px;", solid);
        Assert.DoesNotContain("linear-gradient", solid);
        Assert.DoesNotContain("radial-gradient", solid);

        string all = AppStyles.Css;
        Assert.Contains(".app.solid-mode .bg-layer, .app-scope.solid-mode .bg-layer", all);
        Assert.Contains(".app.solid-mode .bg-backdrop, .app-scope.solid-mode .bg-backdrop", all);
        Assert.Contains(".app.solid-mode .hero-visual, .app-scope.solid-mode .hero-visual", all);
    }

    [Fact]
    public void SolidMode_Css_UsesOpaqueOverlayPanelsAndFlatDimBackdrops()
    {
        string solid = SolidBlock();
        Assert.Contains(".cmdk-backdrop.solid-mode", solid);
        Assert.Contains(".settings-backdrop.solid-mode", solid);
        Assert.Contains("background-color: var(--solid-overlay-dim)", solid);
        Assert.Contains(".ctx-backdrop.solid-mode { background-color: transparent; }", solid);
        Assert.Contains(".app.solid-mode .settings-drawer, .app-scope.solid-mode .settings-drawer", solid);
        Assert.Contains("background-color: var(--solid-panel); border-color: var(--solid-border-strong); border-radius: 6px;", solid);
        Assert.Contains(".solid-mode .ql-body { background-color: var(--solid-window); }", solid);
    }

    [Fact]
    public void SolidMode_Css_FlattensChromeAndUsesCompactExplorerRows()
    {
        string solid = SolidBlock();
        Assert.Contains(".app.solid-mode .titlebar, .app-scope.solid-mode .titlebar { background-color: var(--solid-header); border-bottom: 1px solid var(--solid-border); }", solid);
        Assert.Contains(".app.solid-mode .sidebar, .app-scope.solid-mode .sidebar { background-color: var(--solid-sidebar); border-right: 1px solid var(--solid-border); }", solid);
        Assert.Contains(".app.solid-mode .statusbar, .app-scope.solid-mode .statusbar { background-color: var(--solid-header); border-top: 1px solid var(--solid-border);", solid);
        Assert.Contains(".app.solid-mode .file-row, .app-scope.solid-mode .file-row { height: 34px;", solid);
        Assert.Contains(".app.solid-mode .file-card, .app-scope.solid-mode .file-card", solid);
        Assert.Contains("border-radius: 4px;", solid);
        Assert.Contains(".app.solid-mode .search-banner, .app-scope.solid-mode .search-banner", solid);
    }

    [Fact]
    public void SolidMode_Css_ProvidesOpaqueFallbacksForEveryGradientComponent()
    {
        string solid = SolidBlock();
        foreach (string selector in new[]
        {
            ".app.solid-mode .preview-media, .app-scope.solid-mode .preview-media",
            ".app.solid-mode .preview-media-hero, .app-scope.solid-mode .preview-media-hero",
            ".app.solid-mode .preview-archive-head, .app-scope.solid-mode .preview-archive-head",
            ".app.solid-mode .preview-folder-hero, .app-scope.solid-mode .preview-folder-hero",
            ".app.solid-mode .preview-folder-tile, .app-scope.solid-mode .preview-folder-tile",
            ".app.solid-mode .preview-empty-orb, .app-scope.solid-mode .preview-empty-orb",
            ".app.solid-mode .drive-fill, .app-scope.solid-mode .drive-fill",
            ".app.solid-mode .update-progress-fill, .app-scope.solid-mode .update-progress-fill",
            ".app.solid-mode .tc-fill, .app-scope.solid-mode .tc-fill",
            ".app.solid-mode .theme-preview-accent, .app-scope.solid-mode .theme-preview-accent",
            ".solid-mode .theme-preset-swatch.preset-swatch-classic",
            ".solid-mode .theme-accent-swatch-custom .accent-dot",
        })
            Assert.Contains(selector, solid);
        Assert.Contains(".app.solid-mode .btn.primary, .app-scope.solid-mode .btn.primary,", solid);
        Assert.Contains("background-color: var(--accent); background-image: none;", solid);
    }

    [Fact]
    public void SolidMode_Css_DangerSolidButtonsStayRedWithWhiteText()
    {
        string baseRule = CssRule(".btn.danger-solid {");
        Assert.Contains("background-color: #c53030;", baseRule);
        Assert.Contains("border-color: #c53030;", baseRule);
        Assert.Contains("color: #ffffff;", baseRule);

        string solid = SolidBlock();
        string solidRule = CssRule(".app.solid-mode .btn.danger-solid, .app-scope.solid-mode .btn.danger-solid,");
        Assert.Contains("background-color: #c53030;", solidRule);
        Assert.Contains("border-color: #c53030;", solidRule);
        Assert.Contains("color: #ffffff;", solidRule);
        Assert.Contains(".app.solid-mode .btn.danger-solid:hover, .app-scope.solid-mode .btn.danger-solid:hover", solid);
        Assert.Contains(".app.solid-mode .btn.danger-solid.disabled:hover, .app-scope.solid-mode .btn.danger-solid.disabled:hover", solid);

        // The solid-mode override must come after the generic .btn reset that otherwise makes it white-on-white.
        int generic = solid.IndexOf(".app.solid-mode .btn, .app-scope.solid-mode .btn {", StringComparison.Ordinal);
        int dangerSolid = solid.IndexOf(".app.solid-mode .btn.danger-solid, .app-scope.solid-mode .btn.danger-solid,", StringComparison.Ordinal);
        Assert.True(generic >= 0 && dangerSolid > generic);
    }

    // ---- Calm selection CSS ----------------------------------------------------------------------------

    [Fact]
    public void Selection_Css_NeutralTokensExistForDarkAndLight()
    {
        string css = AppStyles.Css;
        Assert.Contains("--sel-bg: rgba(255, 255, 255, 0.09);", css);
        Assert.Contains("--sel-bg: rgba(0, 0, 0, 0.07);", css);
        Assert.Contains("--sel-border: rgba(255, 255, 255, 0.16);", css);
        Assert.Contains("--sel-border: rgba(0, 0, 0, 0.14);", css);
        Assert.Contains("--sel-icon-bg:", css);
        Assert.Contains("--sel-bg: #3a3a3a;", SolidBlock());
        Assert.Contains("--sel-bg: #e8e8e8;", SolidBlock());
    }

    [Fact]
    public void Selection_Css_FileRow_IsCalmNeutralTintWithoutGradientGlowOrStripe()
    {
        AssertCalmSelection(".file-row.is-selected");
        Assert.DoesNotContain("var(--row-selected)", CssRule(".file-row.is-selected"));
    }

    [Fact]
    public void Selection_Css_CardsListAndColumns_AreCalmNeutralTint()
    {
        foreach (string selector in new[]
        {
            ".icon-card.is-selected", ".list-item.is-selected", ".photo-card.is-selected", ".column-row.is-selected",
        })
        {
            AssertCalmSelection(selector);
            Assert.DoesNotContain("var(--row-selected)", CssRule(selector));
        }
        Assert.Contains("color: var(--text-2);", CssRule(".column-row.is-selected .column-row-chevron"));
    }

    [Fact]
    public void Selection_Css_SidebarActiveItems_UseNeutralTintAndThinAccentRail()
    {
        foreach (string selector in new[]
        {
            ".tab-row.is-active", ".side-home.is-active", ".pinned-row.is-active", ".drive-row.is-active", ".library-nav-row.is-active",
        })
            AssertCalmSelection(selector, allowSidebarRail: true);

        AssertCalmSelection(".fav-tile.is-active");
        string tabIcon = CssRule(".tab-row.is-active .tab-icon");
        Assert.Contains("background-color: var(--sel-icon-bg)", tabIcon);
        Assert.Contains("color: var(--accent)", tabIcon);
        Assert.DoesNotContain("accent-ink", tabIcon);
        string driveIcon = CssRule(".drive-row.is-active .drive-icon");
        Assert.Contains("background-color: var(--sel-icon-bg)", driveIcon);
        Assert.DoesNotContain("accent-soft", driveIcon);
    }

    [Fact]
    public void Selection_Css_CommandPaletteAndQuickSearchRows_AreCalm()
    {
        AssertCalmSelection(".quick-search-row.is-active");
        string rule = CssRule(".cmdk-item.is-active, .quick-search-row.is-active");
        Assert.Contains("background-color: var(--sel-bg)", rule);
        Assert.Contains("border-color: var(--sel-border)", rule);
        Assert.DoesNotContain("linear-gradient", rule);
        string icon = CssRule(".cmdk-item.is-active .cmdk-icon");
        Assert.Contains("background-color: var(--sel-icon-bg)", icon);
        Assert.Contains("color: var(--accent)", icon);
        Assert.DoesNotContain("background-color: var(--accent)", icon);
        Assert.DoesNotContain("accent-ink", icon);
    }

    [Fact]
    public void Selection_Css_ThemeStudioActiveStates_AreCalm()
    {
        AssertCalmSelection(".theme-preview-row.is-selected");
        AssertCalmSelection(".theme-preset-card.is-active");
        AssertCalmSelection(".accent-swatch.is-active");
        string line = CssRule(".theme-preview-row.is-selected .theme-preview-line");
        Assert.Contains("background-color: var(--text-2)", line);
        Assert.DoesNotContain("linear-gradient", line);
        Assert.DoesNotContain("background-image", line);
    }

    [Fact]
    public void Selection_Css_MinimalPresetOverridesStayCalmAndDoNotRestoreAccentStripe()
    {
        string minimalFile = CssRule(".app.preset-minimal .file-row.is-selected");
        Assert.Contains("background-color: var(--sel-bg)", minimalFile);
        Assert.Contains("border-color: var(--sel-border)", minimalFile);
        Assert.DoesNotContain("inset 2px 0 0", minimalFile);
        Assert.DoesNotContain("linear-gradient", minimalFile);
        string minimalTab = CssRule(".app.preset-minimal .tab-row.is-active");
        Assert.Contains("background-color: var(--sel-bg)", minimalTab);
        Assert.Contains("box-shadow: inset 2px 0 0 var(--accent)", minimalTab);
    }

    [Fact]
    public void Selection_Css_FocusVisible_RemainsDistinctOutlineWithoutSoftGlow()
    {
        string css = AppStyles.Css;
        Assert.Contains(".file-row:focus-visible", css);
        Assert.Contains(".quick-search-row:focus-visible", css);
        Assert.Contains(".solid-mode-card:focus-visible", css);
        string focus = CssRule(".home-pin-chip:focus-visible, .quick-search-row:focus-visible, .solid-mode-card:focus-visible");
        Assert.Contains("outline: 2px solid var(--accent)", focus);
        Assert.Contains("outline-offset: -2px", focus);
        Assert.Contains("box-shadow: none", focus);
        Assert.DoesNotContain("box-shadow: 0 0 0 2px var(--accent-soft)", css);
        Assert.DoesNotContain("box-shadow: 0 0 0 3px var(--accent-soft)", css);
        // Selection is a neutral tint, keyboard focus is a crisp accent outline, so both stay distinct.
        Assert.DoesNotContain("outline: 2px solid var(--accent)", CssRule(".file-row.is-selected"));
    }

    [Fact]
    public void SolidMode_Css_SelectionOverridesReapplyOpaqueSelectionAndSidebarRail()
    {
        string solid = SolidBlock();
        Assert.Contains(".app.solid-mode .file-row.is-selected, .app-scope.solid-mode .file-row.is-selected", solid);
        Assert.Contains("background-color: var(--sel-bg); border-color: var(--sel-border); box-shadow: none;", solid);
        Assert.Contains(".app.solid-mode .side-home.is-active, .app-scope.solid-mode .side-home.is-active", solid);
        Assert.Contains("background-color: var(--sel-bg); border-color: var(--sel-border); box-shadow: inset 2px 0 0 var(--accent);", solid);
    }

    // ---- Headless UI & rendering ----------------------------------------------------------------------

    [Fact]
    public void Headless_SolidModeToggle_InThemeStudio_UpdatesLiveAndPersists()
    {
        using var ws = new TempWorkspace("solid-ui");
        string path = SettingsPath(ws);
        using (var store = NewStore(persist: true, settingsPath: path))
        using (var app = HeadlessApp.Start(store, 1440, 900))
        {
            store.OpenSettings();
            app.Pump(4);

            var solidCard = app.RequireById("theme-solid-mode");
            var toggle = app.RequireById("set-solid-mode");
            Assert.NotNull(solidCard);
            Assert.NotNull(toggle);
            Assert.Contains("solid-mode-card", toggle.ClassName);
            Assert.True(store.SolidMode.Peek());
            Assert.Equal("true", Attr(toggle, "aria-checked"));
            Assert.Contains("纯色模式 · SOLID", NodeText(toggle));
            Assert.Contains("经典系统文件管理器风格", NodeText(toggle));
            Assert.Contains("纯色模式 · SOLID", NodeText(app.Descendants().First(e => e.Classes.Contains("solid-mode-title"))));
            Assert.Contains("solid-mode", app.RequireById("app-root").ClassName.Split(' '));

            // Default-on solid mode can be toggled off live, then back on and persisted.
            app.Click(toggle);
            app.Pump(4);
            Assert.False(store.SolidMode.Peek());
            var root = app.RequireById("app-root");
            Assert.DoesNotContain("solid-mode", root.ClassName.Split(' '));
            var backdrop = FindByClass(app, "settings-backdrop");
            Assert.DoesNotContain("solid-mode", backdrop.ClassName.Split(' '));
            Assert.DoesNotContain("is-active", app.RequireById("theme-solid-mode").ClassName);
            Assert.DoesNotContain("is-active", app.RequireById("set-solid-mode").ClassName);
            Assert.Equal("false", Attr(app.RequireById("set-solid-mode"), "aria-checked"));
            Assert.NotEqual("SOLID", NodeText(FindByClass(app, "theme-preview-chip")));
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);

            app.Click(toggle);
            app.Pump(4);
            Assert.True(store.SolidMode.Peek());
            Assert.Contains("solid-mode", app.RequireById("app-root").ClassName.Split(' '));
            Assert.Contains("solid-mode", FindByClass(app, "settings-backdrop").ClassName.Split(' '));
            Assert.Contains("is-active", app.RequireById("theme-solid-mode").ClassName);
            Assert.Contains("is-active", app.RequireById("set-solid-mode").ClassName);
            Assert.Equal("true", Attr(app.RequireById("set-solid-mode"), "aria-checked"));
            Assert.Equal("SOLID", NodeText(FindByClass(app, "theme-preview-chip")));
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }

        using (var restored = NewStore(persist: true, settingsPath: path))
        {
            Assert.True(restored.SolidMode.Peek());
            using var app = HeadlessApp.Start(restored, 1440, 900);
            restored.OpenSettings();
            app.Pump(4);
            Assert.Contains("is-active", app.RequireById("theme-solid-mode").ClassName);
            Assert.Contains("is-active", app.RequireById("set-solid-mode").ClassName);
            Assert.Equal("true", Attr(app.RequireById("set-solid-mode"), "aria-checked"));
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);

            // The wrapper works as a click target too and toggles back off live.
            app.Click(app.RequireById("theme-solid-mode"));
            app.Pump(4);
            Assert.False(restored.SolidMode.Peek());
            Assert.DoesNotContain("solid-mode", app.RequireById("app-root").ClassName.Split(' '));
            Assert.Contains("is-active", app.RequireById("theme-preset-classic").ClassName);
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }
    }

    [Fact]
    public void Headless_SolidMode_AppliesOpaqueTokensAndFlatClasses_InDarkAndLight()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, 1440, 900);
        var root = app.RequireById("app-root");

        foreach (bool light in new[] { false, true })
        {
            store.SetLight(light);
            store.SetThemePreset("classic");
            store.SetAccent("violet");
            store.SetGlassOpacity(0.60);
            store.SetSolidMode(true);
            app.Pump(4);

            Assert.Contains("solid-mode", root.ClassName.Split(' '));
            Assert.Equal(light ? "#ffffff" : "#1f1f1f", GetVar(root, "--bg").ToLowerInvariant());
            Assert.Equal(light ? "#f9f9f9" : "#262626", GetVar(root, "--panel").ToLowerInvariant());
            Assert.Equal(light ? "#f3f3f3" : "#2b2b2b", GetVar(root, "--sidebar-bg").ToLowerInvariant());
            Assert.Equal(light ? "#e1e1e1" : "#3a3a3a", GetVar(root, "--border").ToLowerInvariant());
            Assert.Equal(light ? "#e8e8e8" : "#3a3a3a", GetVar(root, "--sel-bg").ToLowerInvariant());
            Assert.Equal(light ? "#1b1b1b" : "#f2f2f2", GetVar(root, "--text").ToLowerInvariant());
            Assert.Equal("none", GetVar(root, "--shadow"));
            Assert.Equal("transparent", GetVar(root, "--glow-a"));
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }
    }

    [Fact]
    public void Headless_SolidMode_WithBackdropHidesAmbientLayerAndStaysZeroDiagnostics()
    {
        using var ws = new TempWorkspace("solid-backdrop");
        string image = ws.WriteBytes("backdrop.png", Convert.FromBase64String(TinyPngBase64));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, 1440, 900);
        store.SetSolidMode(false);
        app.Pump(4);
        Assert.True(store.SetBackdropImage(image));
        app.Pump(4);
        Assert.NotNull(app.FindById("bg-backdrop-image"));
        Assert.NotNull(store.BackdropSource);

        store.SetSolidMode(true);
        app.Pump(4);
        var root = app.RequireById("app-root");
        Assert.Contains("solid-mode", root.ClassName.Split(' '));
        Assert.DoesNotContain("has-backdrop", root.ClassName.Split(' '));
        Assert.Equal(image, store.BackdropImagePath.Peek());
        Assert.Null(store.BackdropSource);
        Assert.Null(app.FindById("bg-backdrop-image"));
        var bgLayer = FindByClass(app, "bg-layer");
        Assert.Equal("None", bgLayer.ComputedStyle!.Display.ToString());
        Assert.Empty(bgLayer.Children);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        store.SetSolidMode(false);
        app.Pump(4);
        Assert.NotEqual("None", FindByClass(app, "bg-layer").ComputedStyle!.Display.ToString());
        Assert.Contains("has-backdrop", app.RequireById("app-root").ClassName.Split(' '));
        Assert.NotNull(store.BackdropSource);
        Assert.NotNull(app.FindById("bg-backdrop-image"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_SolidMode_SettingsUiFitsDrawerAndShowsControls()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, 1440, 900);
        store.SetSolidMode(true);
        store.OpenSettings();
        app.Pump(4);

        var drawer = FindByClass(app, "settings-drawer");
        var scroll = FindByClass(app, "settings-scroll");
        var card = app.RequireById("theme-solid-mode");
        Assert.True(scroll.BoundingRect.Height <= 900);
        Assert.Equal("Auto", scroll.ComputedStyle!.OverflowY.ToString());
        Assert.True(card.BoundingRect.Width > 200, $"solid card too narrow: {card.BoundingRect.Width}");
        Assert.True(card.BoundingRect.X >= drawer.BoundingRect.X - 1);
        Assert.True(card.BoundingRect.X + card.BoundingRect.Width <= drawer.BoundingRect.X + drawer.BoundingRect.Width + 1);
        Assert.True(app.RequireById("set-solid-mode").BoundingRect.Height >= 36);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_SolidMode_OverlaysShareFlatScopeAndRenderZeroDiagnostics()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, 1440, 900);
        store.SetThemePreset("minimal");
        store.SetLight(true);
        store.SetSolidMode(true);
        app.Pump(4);

        void CheckOverlay(string cls, string id, Action open, Action close)
        {
            open();
            app.Pump(4);
            var overlay = FindByClass(app, cls);
            Assert.Contains("solid-mode", overlay.ClassName.Split(' '));
            Assert.NotNull(app.FindById(id) ?? FindByClass(app, id));
            close();
            app.Pump(3);
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }

        CheckOverlay("settings-backdrop", "settings-drawer", store.OpenSettings, store.CloseSettings);
        CheckOverlay("cmdk-backdrop", "cmdk-panel", store.OpenCommandPalette, store.CloseCommandPalette);
        CheckOverlay("cmdk-backdrop", "quick-search-panel", store.OpenQuickSearch, store.CloseQuickSearch);
        CheckOverlay("hist-backdrop", "history-panel", store.OpenHistory, store.CloseHistory);
        CheckOverlay("tc-backdrop", "task-center-panel", store.OpenTaskCenter, store.CloseTaskCenter);
        CheckOverlay("modal-backdrop", "modal", store.OpenAboutDialog, store.CloseDialog);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_SolidMode_CustomAccentStaysMinimalButFocusable_ZeroDiagnostics()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, 1440, 900);
        store.SetSolidMode(true);
        store.SetLight(true);
        Assert.True(store.SetAccentCustom("#FF3366"));
        app.Pump(4);

        var root = app.RequireById("app-root");
        Assert.Contains("solid-mode", root.ClassName.Split(' '));
        Assert.Contains("accent-custom", root.ClassName.Split(' '));
        Assert.Contains("#ff3366", GetVar(root, "--accent").ToLowerInvariant());
        // Solid tokens win over the generated accent sheet so translucent accent-soft glass never leaks.
        Assert.Equal("#e8e8e8", GetVar(root, "--accent-soft").ToLowerInvariant());
        Assert.Equal("transparent", GetVar(root, "--accent-shadow").ToLowerInvariant());

        store.OpenSettings();
        app.Pump(4);
        var overlay = FindByClass(app, "settings-backdrop");
        Assert.Contains("solid-mode", overlay.ClassName.Split(' '));
        Assert.Contains("#ff3366", GetVar(overlay, "--accent").ToLowerInvariant());
        Assert.Contains("SOLID", NodeText(FindByClass(app, "theme-preview-chip")));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
