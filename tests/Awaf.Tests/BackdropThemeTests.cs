using System.Reflection;
using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class BackdropThemeTests
{
    const string TinyPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAYAAADED76LAAAAXElEQVR42hXKMQEDQQgAsJPyUpCCFKQgBSk4acOQLe+9+n0ESdEMy3ufQJAUzbDfhRAIkqIZNi6kQJAUzbB5oQSCpGiGrQstECRFM2xfGIEgKZph58IKBEnRDMsf+pGXwU1D2IUAAAAASUVORK5CYII=";
    const string GrayAlphaPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    static readonly byte[] TinyPng = Convert.FromBase64String(TinyPngBase64);
    static readonly byte[] GrayAlphaPng = Convert.FromBase64String(GrayAlphaPngBase64);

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

    static string NodeText(Element element)
    {
        foreach (string name in new[] { "Text", "Content", "Value", "TextContent" })
        {
            var property = element.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property?.GetValue(element) is string value && value.Length > 0) return value;
        }
        return "";
    }

    static string WriteTinyPng(TempWorkspace ws, string relative = "backdrop.png")
    {
        string path = ws.WriteBytes(relative, TinyPng);
        return Path.GetFullPath(path);
    }

    static byte[] TinyBmp()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            writer.Write((byte)'B');
            writer.Write((byte)'M');
            writer.Write(58);
            writer.Write(0);
            writer.Write(54);
            writer.Write(40);
            writer.Write(1);
            writer.Write(1);
            writer.Write((short)1);
            writer.Write((short)24);
            writer.Write(0);
            writer.Write(4);
            writer.Write(2835);
            writer.Write(2835);
            writer.Write(0);
            writer.Write(0);
            writer.Write(new byte[] { 255, 0, 0, 0 });
        }
        return stream.ToArray();
    }

    // ---- Settings model --------------------------------------------------------------------------------

    [Fact]
    public void Settings_BackdropDefaults_MatchThemeStudio()
    {
        var settings = new AwafSettings();
        Assert.Equal("", settings.BackdropImagePath);
        Assert.Equal(0.28, settings.BackdropOpacity);
        Assert.Equal(0.05, ThemeSettingValues.MinBackdropOpacity);
        Assert.Equal(0.60, ThemeSettingValues.MaxBackdropOpacity);
        Assert.Equal(0.28, ThemeSettingValues.DefaultBackdropOpacity);
    }

    [Fact]
    public void Settings_Normalize_BackdropPath_TrimsQuotesResolvesAndDropsBlankOrMalformed()
    {
        var settings = new AwafSettings { BackdropImagePath = "  \"C:\\Pictures\\backdrop.jpg\"  " };
        settings.Normalize();
        Assert.Equal(@"C:\Pictures\backdrop.jpg", settings.BackdropImagePath);

        settings.BackdropImagePath = "   ";
        settings.Normalize();
        Assert.Equal("", settings.BackdropImagePath);

        settings.BackdropImagePath = "\"~/pictures/wall.png\"";
        settings.Normalize();
        Assert.Equal(Path.GetFullPath(Path.Combine(PathUtil.HomeDirectory, "pictures", "wall.png")), settings.BackdropImagePath);

        settings.BackdropImagePath = "bad\0path.png";
        settings.Normalize();
        Assert.Equal("", settings.BackdropImagePath);

        settings.BackdropImagePath = null!;
        settings.Normalize();
        Assert.Equal("", settings.BackdropImagePath);
    }

    [Fact]
    public void Settings_Normalize_ClampsAndSanitizesBackdropOpacity()
    {
        var settings = new AwafSettings { BackdropOpacity = 0.01 };
        settings.Normalize();
        Assert.Equal(0.05, settings.BackdropOpacity);

        settings.BackdropOpacity = 4.2;
        settings.Normalize();
        Assert.Equal(0.60, settings.BackdropOpacity);

        settings.BackdropOpacity = 0.444;
        settings.Normalize();
        Assert.Equal(0.44, settings.BackdropOpacity);

        settings.BackdropOpacity = double.NaN;
        settings.Normalize();
        Assert.Equal(0.28, settings.BackdropOpacity);

        settings.BackdropOpacity = double.PositiveInfinity;
        settings.Normalize();
        Assert.Equal(0.28, settings.BackdropOpacity);

        Assert.Equal(0.05, ThemeRuntime.NormalizeBackdropOpacity(-10));
        Assert.Equal(0.60, ThemeRuntime.NormalizeBackdropOpacity(10));
        Assert.Equal(0.28, ThemeRuntime.NormalizeBackdropOpacity(double.NaN));
        Assert.Equal(0.45, ThemeRuntime.NormalizeBackdropOpacity(0.45));
    }

    [Fact]
    public void Settings_Clone_CopiesBackdropFields()
    {
        var settings = new AwafSettings { BackdropImagePath = @"C:\Pictures\wall.png", BackdropOpacity = 0.45 };
        var clone = settings.Clone();
        Assert.Equal(@"C:\Pictures\wall.png", clone.BackdropImagePath);
        Assert.Equal(0.45, clone.BackdropOpacity);

        clone.BackdropImagePath = @"C:\Other\other.jpg";
        clone.BackdropOpacity = 0.60;
        Assert.Equal(@"C:\Pictures\wall.png", settings.BackdropImagePath);
        Assert.Equal(0.45, settings.BackdropOpacity);
    }

    [Fact]
    public void Settings_SaveLoad_RoundTripsBackdropFields()
    {
        using var ws = new TempWorkspace("backdrop-settings");
        string path = SettingsPath(ws);
        var settings = new AwafSettings
        {
            BackdropImagePath = @"C:\Pictures\wall.png",
            BackdropOpacity = 0.45,
            ThemePreset = "minimal",
            IsLight = true,
        };
        Assert.True(SettingsStore.Save(settings, path));
        var loaded = SettingsStore.Load(path);
        Assert.Equal(@"C:\Pictures\wall.png", loaded.BackdropImagePath);
        Assert.Equal(0.45, loaded.BackdropOpacity);
        Assert.Equal("minimal", loaded.ThemePreset);
        Assert.True(loaded.IsLight);
    }

    [Fact]
    public void Settings_Load_LegacyJsonWithoutBackdropFields_UsesDefaults()
    {
        using var ws = new TempWorkspace("backdrop-legacy");
        string path = ws.Write("settings.json", """
            {
              "IsLight": true,
              "Accent": "ember",
              "ThemePreset": "forest"
            }
            """);
        var loaded = SettingsStore.Load(path);
        Assert.Equal("", loaded.BackdropImagePath);
        Assert.Equal(0.28, loaded.BackdropOpacity);
        Assert.Equal("forest", loaded.ThemePreset);
        Assert.True(loaded.IsLight);
    }

    // ---- Service ---------------------------------------------------------------------------------------

    [Fact]
    public void BackdropService_SupportsExtensions_GrayscaleAlphaAndCaseInsensitiveNames()
    {
        foreach (string ext in new[] { ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".PNG", ".JpEg" })
            Assert.True(BackdropImageService.IsSupportedExtension("wall" + ext));
        foreach (string name in new[] { "wall.gif", "wall.svg", "wall.txt", "wall", "" })
            Assert.False(BackdropImageService.IsSupportedExtension(name));

        using var ws = new TempWorkspace("backdrop-service");
        string gray = ws.WriteBytes("gray.PNG", GrayAlphaPng);
        string alpha = ws.WriteBytes("alpha.png", TinyPng);
        using var service = new BackdropImageService();
        Assert.True(service.TryLoad(gray, out var grayInfo, out string grayError), grayError);
        Assert.NotNull(grayInfo);
        Assert.Equal(1, grayInfo!.PixelWidth);
        Assert.Equal(1, grayInfo.PixelHeight);
        Assert.NotNull(grayInfo.Source);
        Assert.True(service.HasCached);
        Assert.Equal(1, service.ReadCount);
        Assert.Equal(1, service.DecodeCount);

        Assert.True(service.TryLoad(alpha, out var alphaInfo, out string alphaError), alphaError);
        Assert.Equal(8, alphaInfo!.PixelWidth);
        Assert.Equal(8, alphaInfo.PixelHeight);
        Assert.Equal(2, service.ReadCount);
        Assert.Equal(2, service.DecodeCount);

        service.Clear();
        Assert.False(service.HasCached);
        Assert.Null(service.CurrentSource);

        string bmp = ws.WriteBytes("tiny.bmp", TinyBmp());
        Assert.True(service.TryLoad(bmp, out var bmpInfo, out string bmpError), bmpError);
        Assert.Equal(1, bmpInfo!.PixelWidth);
        Assert.Equal(1, bmpInfo.PixelHeight);
        Assert.NotNull(bmpInfo.Source);
    }

    // ---- Store APIs ------------------------------------------------------------------------------------

    [Fact]
    public void Store_SetBackdropImage_ValidPng_LoadsStatesAndPersistsAcrossRestart()
    {
        using var ws = new TempWorkspace("backdrop-store");
        string settingsPath = SettingsPath(ws);
        string image = WriteTinyPng(ws);
        int version;
        using (var store = NewStore(persist: true, settingsPath: settingsPath))
        {
            store.SetSolidMode(false);
            Assert.False(store.HasBackdrop);
            version = store.BackdropVersion.Peek();
            Assert.True(store.SetBackdropImage("  \"" + image + "\"  ", out string error), error);
            Assert.Equal("", error);
            Assert.Equal(image, store.BackdropImagePath.Peek());
            Assert.Equal(image, store.ThemeBackdropDraft.Peek());
            Assert.NotNull(store.BackdropSource);
            Assert.True(store.HasBackdrop);
            Assert.Equal("", store.BackdropError.Peek());
            Assert.Equal(0.28, store.BackdropOpacity.Peek());
            Assert.True(store.BackdropVersion.Peek() > version);
            Assert.Equal(1, store.BackdropReadCount);
            Assert.Equal(1, store.BackdropDecodeCount);
            store.Persist();
        }

        using (var restored = NewStore(persist: true, settingsPath: settingsPath))
        {
            Assert.Equal(image, restored.BackdropImagePath.Peek());
            Assert.Equal(image, restored.ThemeBackdropDraft.Peek());
            Assert.NotNull(restored.BackdropSource);
            Assert.True(restored.HasBackdrop);
            Assert.Equal("", restored.BackdropError.Peek());
            Assert.Equal(0.28, restored.BackdropOpacity.Peek());
        }
    }

    [Fact]
    public void Store_BackdropCache_ReusesSameFileAndReloadsOnRewriteOrRemoval()
    {
        using var ws = new TempWorkspace("backdrop-cache");
        string image = WriteTinyPng(ws);
        using var store = NewStore();
        store.SetSolidMode(false);
        Assert.True(store.SetBackdropImage(image));
        Assert.Equal(1, store.BackdropReadCount);
        var firstSource = store.BackdropSource;
        int version = store.BackdropVersion.Peek();

        Assert.True(store.SetBackdropImage(image));
        Assert.Equal(1, store.BackdropReadCount);
        Assert.Equal(1, store.BackdropDecodeCount);
        Assert.Same(firstSource, store.BackdropSource);
        Assert.Equal(version, store.BackdropVersion.Peek());
        Assert.False(store.RefreshBackdrop());
        Assert.Equal(1, store.BackdropReadCount);

        // Rewrite with different bytes and bump mtime: next lookup reloads.
        File.WriteAllBytes(image, GrayAlphaPng);
        File.SetLastWriteTimeUtc(image, DateTime.UtcNow.AddSeconds(5));
        Assert.True(store.SetBackdropImage(image, out string error), error);
        Assert.Equal(2, store.BackdropReadCount);
        Assert.NotSame(firstSource, store.BackdropSource);
        Assert.True(store.BackdropVersion.Peek() > version);

        // Same content but a new mtime still invalidates the path+length+mtime key.
        File.WriteAllBytes(image, TinyPng);
        File.SetLastWriteTimeUtc(image, DateTime.UtcNow.AddSeconds(10));
        Assert.True(store.RefreshBackdrop());
        Assert.Equal(3, store.BackdropReadCount);

        // Removing the file at runtime silently clears the backdrop.
        File.Delete(image);
        Assert.True(store.RefreshBackdrop());
        Assert.Equal("", store.BackdropImagePath.Peek());
        Assert.Null(store.BackdropSource);
        Assert.False(store.HasBackdrop);
        Assert.Equal("", store.ThemeBackdropDraft.Peek());
        Assert.Equal("", store.BackdropError.Peek());
        Assert.False(store.RefreshBackdrop());
    }

    [Fact]
    public void Store_SetBackdropImage_InvalidExtension_ClearsExistingBackdropAndReportsError()
    {
        using var ws = new TempWorkspace("backdrop-ext");
        string image = WriteTinyPng(ws);
        string textFile = ws.WriteBytes("not-image.txt", TinyPng);
        using var store = NewStore();
        store.SetSolidMode(false);
        Assert.True(store.SetBackdropImage(image));
        int version = store.BackdropVersion.Peek();

        Assert.False(store.SetBackdropImage(textFile, out string error));
        Assert.Contains("格式", error);
        Assert.Equal("", store.BackdropImagePath.Peek());
        Assert.Null(store.BackdropSource);
        Assert.False(store.HasBackdrop);
        Assert.Equal(error, store.BackdropError.Peek());
        Assert.True(store.BackdropVersion.Peek() > version);
        Assert.Equal(1, store.BackdropReadCount);
    }

    [Fact]
    public void Store_SetBackdropImage_MissingAndDirectoryPaths_ClearBackdropWithFriendlyErrors()
    {
        using var ws = new TempWorkspace("backdrop-missing");
        string image = WriteTinyPng(ws);
        string missing = ws.PathOf("missing.png");
        string directory = ws.Dir("folder.png");
        using var store = NewStore();
        store.SetSolidMode(false);

        Assert.True(store.SetBackdropImage(image));
        Assert.False(store.SetBackdropImage(missing, out string missingError));
        Assert.Contains("不存在", missingError);
        Assert.Equal("", store.BackdropImagePath.Peek());
        Assert.Null(store.BackdropSource);
        Assert.Equal(missingError, store.BackdropError.Peek());

        Assert.True(store.SetBackdropImage(image));
        Assert.False(store.SetBackdropImage(directory, out string directoryError));
        Assert.Contains("文件夹", directoryError);
        Assert.Equal("", store.BackdropImagePath.Peek());
        Assert.Null(store.BackdropSource);
        Assert.Equal(directoryError, store.BackdropError.Peek());

        Assert.True(store.SetBackdropImage(image));
        Assert.False(store.SetBackdropImage("   ", out string blankError));
        Assert.Contains("路径", blankError);
        Assert.Equal("", store.BackdropImagePath.Peek());
        Assert.Null(store.BackdropSource);
    }

    [Fact]
    public void Store_SetBackdropImage_CorruptEmptyAndOversizedFiles_AreRejected()
    {
        using var ws = new TempWorkspace("backdrop-invalid");
        string empty = ws.WriteBytes("empty.png", []);
        string corrupt = ws.Write("corrupt.png", "definitely not a png");
        string truncated = ws.WriteBytes("truncated.png", TinyPng[..28]);
        string oversized = ws.PathOf("oversized.png");
        using (var stream = new FileStream(oversized, FileMode.Create, FileAccess.Write))
            stream.SetLength(BackdropImageService.MaxFileBytes + 1);

        using var store = NewStore();
        foreach (var (path, expected) in new[]
        {
            (empty, "为空"),
            (corrupt, "损坏"),
            (truncated, "损坏"),
            (oversized, "过大"),
        })
        {
            Assert.False(store.SetBackdropImage(path, out string error));
            Assert.False(string.IsNullOrWhiteSpace(error));
            Assert.Contains(expected, error);
            Assert.Equal("", store.BackdropImagePath.Peek());
            Assert.Null(store.BackdropSource);
            Assert.Equal(error, store.BackdropError.Peek());
            Assert.False(store.HasBackdrop);
        }
        Assert.Equal(0, store.BackdropReadCount);
    }

    [Fact]
    public void Store_SetBackdropOpacity_ClampsRoundsAndPersists()
    {
        using var ws = new TempWorkspace("backdrop-opacity");
        string settingsPath = SettingsPath(ws);
        using (var store = NewStore(persist: true, settingsPath: settingsPath))
        {
            store.SetBackdropOpacity(-1);
            Assert.Equal(0.05, store.BackdropOpacity.Peek());
            store.SetBackdropOpacity(9);
            Assert.Equal(0.60, store.BackdropOpacity.Peek());
            store.SetBackdropOpacity(0.444);
            Assert.Equal(0.44, store.BackdropOpacity.Peek());
            store.SetBackdropOpacity(double.NaN);
            Assert.Equal(0.28, store.BackdropOpacity.Peek());
            store.SetBackdropOpacity(0.45);
            Assert.Equal(0.45, store.BackdropOpacity.Peek());
        }
        using var restored = NewStore(persist: true, settingsPath: settingsPath);
        Assert.Equal(0.45, restored.BackdropOpacity.Peek());
    }

    [Fact]
    public void Store_ResetAppearance_ClearsBackdropAndOpacity_PreservesOtherSettings()
    {
        using var ws = new TempWorkspace("backdrop-reset");
        string settingsPath = SettingsPath(ws);
        string image = WriteTinyPng(ws);
        using (var store = NewStore(persist: true, settingsPath: settingsPath))
        {
            store.SetLight(true);
            store.SetAccent("ember");
            store.ToggleHidden();
            store.SetThemePreset("sunset");
            store.SetSolidMode(false);
            store.SetGlassOpacity(0.60);
            store.SetDensity("compact");
            store.SetBackdropOpacity(0.45);
            Assert.True(store.SetBackdropImage(image));
            int version = store.BackdropVersion.Peek();

            store.ResetAppearance();
            Assert.True(store.SolidMode.Peek());
            Assert.Contains("solid-mode", ThemeRuntime.RootClass(store).Split(' '));
            Assert.Equal("", store.BackdropImagePath.Peek());
            Assert.Equal("", store.ThemeBackdropDraft.Peek());
            Assert.Equal("", store.BackdropError.Peek());
            Assert.Null(store.BackdropSource);
            Assert.Equal(0.28, store.BackdropOpacity.Peek());
            Assert.True(store.BackdropVersion.Peek() > version);
            Assert.Equal("classic", store.ThemePreset.Peek());
            Assert.Equal(0.85, store.GlassOpacity.Peek());
            Assert.Equal("comfortable", store.Density.Peek());
            Assert.True(store.IsLight.Peek());
            Assert.Equal("ember", store.Accent.Peek());
            Assert.True(store.ShowHidden.Peek());
            Assert.DoesNotContain("has-backdrop", ThemeRuntime.RootClass(store));
            Assert.DoesNotContain("--backdrop-opacity", ThemeRuntime.BuildDynamicCss(store));
        }

        using var restored = NewStore(persist: true, settingsPath: settingsPath);
        Assert.Equal("", restored.BackdropImagePath.Peek());
        Assert.Equal(0.28, restored.BackdropOpacity.Peek());
        Assert.Null(restored.BackdropSource);
    }

    [Fact]
    public void Store_BackdropStartup_MissingOrCorruptFile_SilentlyFallsBack()
    {
        using var ws = new TempWorkspace("backdrop-startup");
        string missingSettings = SettingsPath(ws);
        SettingsStore.Save(new AwafSettings
        {
            BackdropImagePath = ws.PathOf("missing.png"),
            BackdropOpacity = 0.99,
        }, missingSettings);
        using (var store = NewStore(persist: true, settingsPath: missingSettings))
        {
            Assert.Equal("", store.BackdropImagePath.Peek());
            Assert.Equal("", store.ThemeBackdropDraft.Peek());
            Assert.Equal("", store.BackdropError.Peek());
            Assert.Null(store.BackdropSource);
            Assert.Null(store.Notice.Peek());
            Assert.Equal(0.60, store.BackdropOpacity.Peek());
        }

        string corrupt = ws.Write("corrupt.png", "bad bytes");
        string corruptSettings = ws.Write("corrupt-settings.json", "{}");
        SettingsStore.Save(new AwafSettings { BackdropImagePath = corrupt }, corruptSettings);
        using (var store = NewStore(persist: true, settingsPath: corruptSettings))
        {
            Assert.Equal("", store.BackdropImagePath.Peek());
            Assert.Equal("", store.BackdropError.Peek());
            Assert.Null(store.BackdropSource);
            Assert.Null(store.Notice.Peek());
        }
    }

    [Fact]
    public void Store_Dispose_ReleasesBackdropReferenceAndService()
    {
        using var ws = new TempWorkspace("backdrop-dispose");
        string image = WriteTinyPng(ws);
        var store = NewStore();
        store.SetSolidMode(false);
        Assert.True(store.SetBackdropImage(image));
        Assert.NotNull(store.BackdropSource);
        store.Dispose();
        Assert.Null(store.BackdropSource);
        Assert.False(store.HasBackdrop);
        store.Dispose();
        Assert.False(store.SetBackdropImage(image, out string error));
        Assert.Contains("关闭", error);
    }

    // ---- Rendering tokens & CSS ------------------------------------------------------------------------

    [Fact]
    public void ThemeRuntime_BackdropClassesAndDynamicTokens_UpdateLiveAndClear()
    {
        using var ws = new TempWorkspace("backdrop-theme");
        string image = WriteTinyPng(ws);
        using var store = NewStore();
        store.SetSolidMode(false);
        Assert.DoesNotContain("has-backdrop", ThemeRuntime.RootClass(store));
        Assert.DoesNotContain("--backdrop-opacity", ThemeRuntime.BuildDynamicCss(store));

        Assert.True(store.SetBackdropImage(image));
        string root = ThemeRuntime.RootClass(store);
        string scope = ThemeRuntime.ScopeClass(store);
        Assert.Contains("has-backdrop", root.Split(' '));
        Assert.Contains("backdrop-28", root.Split(' '));
        Assert.Contains("has-backdrop", scope.Split(' '));
        Assert.Contains("backdrop-28", scope.Split(' '));
        string css = ThemeRuntime.BuildDynamicCss(store);
        Assert.Contains(".app.has-backdrop.backdrop-28, .app-scope.has-backdrop.backdrop-28", css);
        Assert.Contains("--backdrop-opacity: 0.28;", css);

        store.SetBackdropOpacity(0.45);
        root = ThemeRuntime.RootClass(store);
        scope = ThemeRuntime.ScopeClass(store);
        Assert.Contains("backdrop-45", root.Split(' '));
        Assert.Contains("backdrop-45", scope.Split(' '));
        Assert.DoesNotContain("backdrop-28", root.Split(' '));
        css = ThemeRuntime.BuildDynamicCss(store);
        Assert.Contains("--backdrop-opacity: 0.45;", css);
        Assert.DoesNotContain("--backdrop-opacity: 0.28;", css);

        store.SetBackdropOpacity(0.60);
        Assert.Contains("--backdrop-opacity: 0.60;", ThemeRuntime.BuildDynamicCss(store));

        store.ClearBackdropImage();
        Assert.DoesNotContain("has-backdrop", ThemeRuntime.RootClass(store));
        Assert.DoesNotContain("has-backdrop", ThemeRuntime.ScopeClass(store));
        Assert.DoesNotContain("--backdrop-opacity", ThemeRuntime.BuildDynamicCss(store));
        Assert.Equal(0.60, store.BackdropOpacity.Peek());

        string styles = AppStyles.Css;
        Assert.Contains(".bg-backdrop { position: absolute;", styles);
        Assert.Contains(".bg-backdrop-image", styles);
        Assert.Contains("object-fit: cover", styles);
        Assert.Contains("opacity: var(--backdrop-opacity)", styles);
        Assert.Contains(".bg-backdrop-dim", styles);
        Assert.Contains(".theme-light .bg-backdrop-dim", styles);
        Assert.Contains(".bg-layer.has-backdrop .bg-glow", styles);
        Assert.Contains(".bg-layer.has-backdrop .bg-grid", styles);
        Assert.Contains(".app.preset-minimal .bg-layer.has-backdrop .bg-glow", styles);
        Assert.Contains(".app.preset-minimal .bg-layer.has-backdrop .bg-grid", styles);
        Assert.Contains(".theme-backdrop-input", styles);
        Assert.Contains(".theme-backdrop-status.is-error", styles);
    }

    // ---- Headless rendering & Theme Studio UI ----------------------------------------------------------

    [Fact]
    public void Headless_Backdrop_DefaultOff_HasNoBackdropNodesAndZeroDiagnostics()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, 1440, 900);
        Assert.Null(app.FindById("bg-backdrop-image"));
        Assert.DoesNotContain("has-backdrop", app.RequireById("app-root").ClassName);
        Assert.Equal(0, app.Descendants().Count(e => e.Classes.Contains("bg-backdrop")));
        var bgLayer = FindByClass(app, "bg-layer");
        Assert.Empty(bgLayer.Children);
        Assert.Contains("solid-mode", app.RequireById("app-root").ClassName.Split(' '));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        store.SetSolidMode(false);
        app.Pump(4);
        Assert.Equal(4, FindByClass(app, "bg-layer").Children.Count);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_Backdrop_RendersBehindContent_WithTokensAndNodePresence()
    {
        using var ws = new TempWorkspace("backdrop-headless");
        string image = WriteTinyPng(ws);
        using var store = NewStore();
        store.SetSolidMode(false);
        using var app = HeadlessApp.Start(store, 1440, 900);
        Assert.True(store.SetBackdropImage(image));
        app.Pump(5);

        var root = app.RequireById("app-root");
        Assert.Contains("has-backdrop", root.ClassName);
        Assert.Contains("backdrop-28", root.ClassName);
        Assert.Equal("0.28", GetVar(root, "--backdrop-opacity"));

        var imageNode = app.RequireById("bg-backdrop-image");
        Assert.Contains("bg-backdrop-image", imageNode.Classes);
        Assert.NotNull(imageNode.Parent);
        Assert.Contains("bg-backdrop", imageNode.Parent!.Classes);
        var bgLayer = FindByClass(app, "bg-layer");
        Assert.Contains("has-backdrop", bgLayer.Classes);
        Assert.Contains("bg-layer", root.Children[0].ClassName);
        Assert.Contains("app-content", root.Children[1].ClassName);
        Assert.True(bgLayer.BoundingRect.Width >= 1439);
        Assert.True(bgLayer.BoundingRect.Height >= 899);
        Assert.True(imageNode.BoundingRect.Width >= 1439, $"backdrop width {imageNode.BoundingRect.Width}");
        Assert.True(imageNode.BoundingRect.Height >= 899, $"backdrop height {imageNode.BoundingRect.Height}");

        // Settings drawer scope also receives backdrop classes/tokens.
        store.OpenSettings();
        app.Pump(4);
        var overlay = FindByClass(app, "settings-backdrop");
        Assert.Contains("has-backdrop", overlay.ClassName);
        Assert.Equal("0.28", GetVar(overlay, "--backdrop-opacity"));
        store.CloseSettings();
        app.Pump(2);

        store.SetBackdropOpacity(0.45);
        app.Pump(4);
        Assert.Contains("backdrop-45", root.ClassName);
        Assert.DoesNotContain("backdrop-28", root.ClassName);
        Assert.Equal("0.45", GetVar(root, "--backdrop-opacity"));
        Assert.Equal("0.45", GetVar(app.RequireById("bg-backdrop-image"), "--backdrop-opacity"));

        store.ClearBackdropImage();
        app.Pump(4);
        Assert.Null(app.FindById("bg-backdrop-image"));
        Assert.DoesNotContain("has-backdrop", root.ClassName);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_Backdrop_DarkLightAndAllPresetsIncludingMinimal_ZeroDiagnostics()
    {
        using var ws = new TempWorkspace("backdrop-presets");
        string image = WriteTinyPng(ws);
        using var store = NewStore();
        store.SetSolidMode(false);
        using var app = HeadlessApp.Start(store, 1440, 900);
        Assert.True(store.SetBackdropImage(image));
        app.Pump(4);

        foreach (bool light in new[] { false, true })
        {
            store.SetLight(light);
            foreach (var preset in ThemeRuntime.Presets)
            {
                store.SetThemePreset(preset.Id);
                app.Pump(3);
                var root = app.RequireById("app-root");
                Assert.Contains("has-backdrop", root.ClassName);
                Assert.Contains("preset-" + preset.Id, root.ClassName);
                Assert.Equal(0.28, double.Parse(GetVar(root, "--backdrop-opacity"), System.Globalization.CultureInfo.InvariantCulture), 3);
                Assert.NotNull(app.FindById("bg-backdrop-image"));
                Assert.Equal(0, app.ErrorCount);
                Assert.Equal(0, app.WarningCount);
            }
        }

        store.SetThemePreset("minimal");
        store.SetLight(true);
        store.SetBackdropOpacity(0.60);
        store.OpenSettings();
        app.Pump(4);
        Assert.NotNull(app.FindById("bg-backdrop-image"));
        Assert.Equal(0.60, double.Parse(GetVar(app.RequireById("app-root"), "--backdrop-opacity"), System.Globalization.CultureInfo.InvariantCulture), 3);
        Assert.Equal(0.60, double.Parse(GetVar(FindByClass(app, "settings-backdrop"), "--backdrop-opacity"), System.Globalization.CultureInfo.InvariantCulture), 3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Headless_SettingsUi_BackdropControls_ApplyOpacityClearAndInvalidFeedback()
    {
        using var ws = new TempWorkspace("backdrop-ui");
        string image = WriteTinyPng(ws);
        string badFile = ws.Write("bad.txt", "not allowed");
        using var store = NewStore();
        store.SetSolidMode(false);
        using var app = HeadlessApp.Start(store, 1440, 900);
        store.OpenSettings();
        app.Pump(4);

        foreach (string id in new[]
        {
            "theme-backdrop-input", "theme-backdrop-apply", "theme-backdrop-clear", "theme-backdrop-status",
            "theme-backdrop-opacity-15", "theme-backdrop-opacity-30", "theme-backdrop-opacity-45", "theme-backdrop-opacity-60",
        })
            Assert.NotNull(app.FindById(id));
        Assert.Equal("未设置", NodeText(app.RequireById("theme-backdrop-status")));
        Assert.Null(app.FindById("bg-backdrop-image"));

        app.Click(app.RequireById("theme-backdrop-opacity-45"));
        app.Pump(4);
        Assert.Equal(0.45, store.BackdropOpacity.Peek());
        Assert.Contains("is-active", app.RequireById("theme-backdrop-opacity-45").ClassName);
        Assert.DoesNotContain("is-active", app.RequireById("theme-backdrop-opacity-30").ClassName);

        var input = app.RequireById("theme-backdrop-input");
        app.Click(input);
        app.SendText(image);
        app.Pump(2);
        app.Click(app.RequireById("theme-backdrop-apply"));
        app.Pump(5);
        Assert.Equal(image, store.BackdropImagePath.Peek());
        Assert.NotNull(app.FindById("bg-backdrop-image"));
        Assert.Contains("--backdrop-opacity: 0.45;", ThemeRuntime.BuildDynamicCss(store));
        Assert.Contains("has-backdrop", app.RequireById("app-root").ClassName);
        Assert.Equal("当前：" + Path.GetFileName(image), NodeText(app.RequireById("theme-backdrop-status")));
        Assert.DoesNotContain("is-error", app.RequireById("theme-backdrop-status").ClassName);
        Assert.Equal("0.45", GetVar(app.RequireById("app-root"), "--backdrop-opacity"));
        Assert.NotNull(app.FindById("theme-preview-backdrop"));

        app.Click(app.RequireById("theme-backdrop-clear"));
        app.Pump(5);
        Assert.Equal("", store.BackdropImagePath.Peek());
        Assert.Null(app.FindById("bg-backdrop-image"));
        Assert.Equal("未设置", NodeText(app.RequireById("theme-backdrop-status")));
        Assert.Equal("", store.ThemeBackdropDraft.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        // Invalid path clears the backdrop, shows inline error and a warning toast.
        app.Click(app.RequireById("theme-backdrop-input"));
        app.SendText(badFile);
        app.Pump(2);
        app.Click(app.RequireById("theme-backdrop-apply"));
        app.Pump(5);
        Assert.Equal("", store.BackdropImagePath.Peek());
        Assert.Null(app.FindById("bg-backdrop-image"));
        Assert.False(string.IsNullOrWhiteSpace(store.BackdropError.Peek()));
        Assert.Contains("is-error", app.RequireById("theme-backdrop-status").ClassName);
        Assert.Contains("格式", NodeText(app.RequireById("theme-backdrop-status")));
        Assert.NotNull(store.Notice.Peek());
        Assert.Equal(NoticeKind.Warning, store.Notice.Peek()!.Kind);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        // Existing controls stay intact alongside the new backdrop block.
        foreach (string id in new[]
        {
            "theme-preview", "theme-preset-classic", "theme-preset-minimal", "theme-accent-custom",
            "theme-glass-85", "theme-density-comfortable", "theme-reset",
        })
            Assert.NotNull(app.FindById(id));
    }

    [Fact]
    public void Headless_SettingsUi_BackdropControls_Fit1440x900DrawerAndResetClearsBackdrop()
    {
        using var ws = new TempWorkspace("backdrop-ui-layout");
        string settingsPath = SettingsPath(ws);
        string image = WriteTinyPng(ws);
        using (var store = NewStore(persist: true, settingsPath: settingsPath, indexDirectory: ws.Dir("profile/index")))
        using (var app = HeadlessApp.Start(store, 1440, 900))
        {
            store.SetSolidMode(false);
            store.OpenSettings();
            app.Pump(4);
            var scroll = FindByClass(app, "settings-scroll");
            var drawer = FindByClass(app, "settings-drawer");
            Assert.True(scroll.BoundingRect.Height <= 900);
            Assert.Equal("Auto", scroll.ComputedStyle!.OverflowY.ToString());

            Assert.True(store.SetBackdropImage(image));
            store.SetBackdropOpacity(0.45);
            app.Pump(5);
            Assert.NotNull(app.FindById("theme-backdrop-input"));
            foreach (string id in new[] { "theme-backdrop-input", "theme-backdrop-apply", "theme-backdrop-clear", "theme-backdrop-status", "theme-backdrop-opacity-15", "theme-backdrop-opacity-30", "theme-backdrop-opacity-45", "theme-backdrop-opacity-60" })
            {
                var control = app.RequireById(id);
                Assert.True(control.BoundingRect.X >= drawer.BoundingRect.X - 1, $"{id} left {control.BoundingRect.X} drawer {drawer.BoundingRect.X}");
                Assert.True(control.BoundingRect.X + control.BoundingRect.Width <= drawer.BoundingRect.X + drawer.BoundingRect.Width + 1, $"{id} overflows drawer");
                Assert.True(control.BoundingRect.Width > 0, $"{id} has zero width");
            }
            Assert.Contains("is-active", app.RequireById("theme-backdrop-opacity-45").ClassName);

            app.Click(app.RequireById("theme-reset"));
            app.Pump(5);
            Assert.Equal("", store.BackdropImagePath.Peek());
            Assert.Equal(0.28, store.BackdropOpacity.Peek());
            Assert.Null(app.FindById("bg-backdrop-image"));
            Assert.Contains("未设置", NodeText(app.RequireById("theme-backdrop-status")));
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }

        using var restored = NewStore(persist: true, settingsPath: settingsPath, indexDirectory: ws.Dir("profile/index"));
        Assert.Equal("", restored.BackdropImagePath.Peek());
        Assert.Equal(0.28, restored.BackdropOpacity.Peek());
    }
}
