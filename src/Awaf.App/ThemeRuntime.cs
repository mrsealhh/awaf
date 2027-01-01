using System.Globalization;
using System.Text;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed record AccentInfo(string Id, string Label, string Color);

public sealed record ThemePresetInfo(string Id, string Label, string Subtitle);

/// <summary>
/// Theme token runtime. Static preset classes live in <see cref="AppStyles.Css"/>; custom accent
/// derivation and glass opacity tokens are generated live into a registered app stylesheet.
/// </summary>
public static class ThemeRuntime
{
    public const string DynamicStyleSheetSource = "awaf-theme";
    public const double MinGlassOpacity = ThemeSettingValues.MinGlassOpacity;
    public const double MaxGlassOpacity = ThemeSettingValues.MaxGlassOpacity;
    public const double DefaultGlassOpacity = ThemeSettingValues.DefaultGlassOpacity;
    public const double MinBackdropOpacity = ThemeSettingValues.MinBackdropOpacity;
    public const double MaxBackdropOpacity = ThemeSettingValues.MaxBackdropOpacity;
    public const double DefaultBackdropOpacity = ThemeSettingValues.DefaultBackdropOpacity;

    public static AccentInfo[] Accents =>
    [
        new("aurora", Awaf.Core.Loc.T("极光青"), "#5ff2e0"),
        new("azure", Awaf.Core.Loc.T("星云蓝"), "#6cb6ff"),
        new("violet", Awaf.Core.Loc.T("暮光紫"), "#b69cff"),
        new("ember", Awaf.Core.Loc.T("熔金橙"), "#ffb45c"),
    ];

    public static ThemePresetInfo[] Presets =>
    [
        new("classic", Awaf.Core.Loc.T("极光"), "CLASSIC"),
        new("midnight", Awaf.Core.Loc.T("午夜"), "MIDNIGHT"),
        new("forest", Awaf.Core.Loc.T("森境"), "FOREST"),
        new("sunset", Awaf.Core.Loc.T("暮霞"), "SUNSET"),
        new("mono", Awaf.Core.Loc.T("石墨"), "MONO"),
        new("minimal", Awaf.Core.Loc.T("极简"), "MINIMAL"),
    ];

    public static string NormalizeAccent(string? accent)
    {
        foreach (var item in Accents)
            if (string.Equals(item.Id, accent, StringComparison.OrdinalIgnoreCase)) return item.Id;
        return "aurora";
    }

    public static string NormalizePreset(string? preset) => ThemeSettingValues.NormalizePreset(preset);

    public static string NormalizeDensity(string? density) => ThemeSettingValues.NormalizeDensity(density);

    public static double NormalizeGlassOpacity(double opacity) => ThemeSettingValues.NormalizeGlassOpacity(opacity);

    public static double NormalizeBackdropOpacity(double opacity) => ThemeSettingValues.NormalizeBackdropOpacity(opacity);

    public static string NormalizeBackdropPath(string? raw) => ThemeSettingValues.NormalizeBackdropPath(raw);

    public static string NormalizeAccentCustom(string? raw) => ThemeSettingValues.NormalizeHexColor(raw);

    public static bool TryNormalizeAccentCustom(string? raw, out string normalized) =>
        ThemeSettingValues.TryNormalizeHexColor(raw, out normalized);

    public static ThemePresetInfo PresetInfo(string? preset)
    {
        string id = NormalizePreset(preset);
        foreach (var item in Presets)
            if (string.Equals(item.Id, id, StringComparison.Ordinal)) return item;
        return Presets[0];
    }

    public static AccentInfo AccentInfo(string? accent)
    {
        string id = NormalizeAccent(accent);
        foreach (var item in Accents)
            if (string.Equals(item.Id, id, StringComparison.Ordinal)) return item;
        return Accents[0];
    }

    public static string GlassClass(double opacity)
    {
        double normalized = NormalizeGlassOpacity(opacity);
        int percent = (int)Math.Round(normalized * 100, MidpointRounding.AwayFromZero);
        return "glass-" + percent.ToString(CultureInfo.InvariantCulture);
    }

    public static string RootClass(AwafStore store)
    {
        bool light = store.IsLight.Value;
        string accent = NormalizeAccent(store.Accent.Value);
        string preset = NormalizePreset(store.ThemePreset.Value);
        string glass = GlassClass(store.GlassOpacity.Value);
        string density = NormalizeDensity(store.Density.Value);
        string motion = store.ReduceMotion.Value ? "reduce-motion" : "motion";
        string custom = NormalizeAccentCustom(store.AccentCustom.Value).Length == 7 ? " accent-custom" : "";
        string backdrop = BackdropClasses(store);
        string solid = store.SolidMode.Value ? " solid-mode" : "";
        return $"app {(light ? "theme-light" : "theme-dark")} accent-{accent}{custom} preset-{preset} {glass} density-{density} {motion}{backdrop}{solid}";
    }

    public static string ScopeClass(AwafStore store)
    {
        bool light = store.IsLight.Value;
        string accent = NormalizeAccent(store.Accent.Value);
        string preset = NormalizePreset(store.ThemePreset.Value);
        string glass = GlassClass(store.GlassOpacity.Value);
        string density = NormalizeDensity(store.Density.Value);
        string custom = NormalizeAccentCustom(store.AccentCustom.Value).Length == 7 ? " accent-custom" : "";
        string backdrop = BackdropClasses(store);
        string solid = store.SolidMode.Value ? " solid-mode" : "";
        return $"app-scope {(light ? "theme-light" : "theme-dark")} accent-{accent}{custom} preset-{preset} {glass} density-{density}{backdrop}{solid}";
    }

    public static string BackdropOpacityClass(double opacity)
    {
        double normalized = NormalizeBackdropOpacity(opacity);
        int percent = (int)Math.Round(normalized * 100, MidpointRounding.AwayFromZero);
        return "backdrop-" + percent.ToString(CultureInfo.InvariantCulture);
    }

    static string BackdropClasses(AwafStore store)
    {
        _ = store.BackdropVersion.Value;
        string path = store.BackdropImagePath.Value;
        double opacity = NormalizeBackdropOpacity(store.BackdropOpacity.Value);
        bool active = store.BackdropSource is not null && !string.IsNullOrEmpty(path);
        return active ? " has-backdrop " + BackdropOpacityClass(opacity) : "";
    }

    /// <summary>Registers or refreshes the live dynamic theme stylesheet. Safe to call on the UI thread whenever appearance changes.</summary>
    public static void ApplyDynamicTheme(AwafStore store)
    {
        AppStyleSheets.RegisterOrUpdate(BuildDynamicCss(store), DynamicStyleSheetSource);
    }

    /// <summary>
    /// Builds the generated token sheet for the current store state: derived custom-accent tokens (dark + light)
    /// and glass opacity tokens for every preset/theme so direct theme switches never rely on stale generation.
    /// </summary>
    public static string BuildDynamicCss(AwafStore store)
    {
        var sb = new StringBuilder();
        sb.AppendLine("/* Awaf Theme Studio dynamic tokens (generated). */");

        string custom = NormalizeAccentCustom(store.AccentCustom.Value);
        if (custom.Length == 7)
        {
            AppendRule(sb,
                ".app.accent-custom.accent-custom.accent-custom.theme-dark, .app-scope.accent-custom.accent-custom.accent-custom.theme-dark",
                BuildAccentTokens(custom, light: false));
            AppendRule(sb,
                ".app.accent-custom.accent-custom.accent-custom.theme-light, .app-scope.accent-custom.accent-custom.accent-custom.theme-light",
                BuildAccentTokens(custom, light: true));
        }

        double opacity = NormalizeGlassOpacity(store.GlassOpacity.Value);
        string glassClass = GlassClass(opacity);
        double t = (opacity - MinGlassOpacity) / (MaxGlassOpacity - MinGlassOpacity);
        foreach (string preset in ThemeSettingValues.PresetIds)
        {
            AppendRule(sb,
                $".app.theme-dark.preset-{preset}.{glassClass}, .app-scope.theme-dark.preset-{preset}.{glassClass}",
                BuildGlassTokens(preset, light: false, t));
            AppendRule(sb,
                $".app.theme-light.preset-{preset}.{glassClass}, .app-scope.theme-light.preset-{preset}.{glassClass}",
                BuildGlassTokens(preset, light: true, t));
        }

        _ = store.BackdropVersion.Value;
        double backdropOpacity = NormalizeBackdropOpacity(store.BackdropOpacity.Value);
        if (store.BackdropSource is not null && store.BackdropImagePath.Value.Length > 0)
        {
            string backdropClass = BackdropOpacityClass(backdropOpacity);
            AppendRule(sb,
                $".app.has-backdrop.{backdropClass}, .app-scope.has-backdrop.{backdropClass}",
                ["--backdrop-opacity: " + backdropOpacity.ToString("0.00", CultureInfo.InvariantCulture) + ";"]);
        }
        return sb.ToString();
    }

    static void AppendRule(StringBuilder sb, string selector, IEnumerable<string> declarations)
    {
        sb.AppendLine(selector + " {");
        foreach (string declaration in declarations)
            sb.Append("    ").AppendLine(declaration);
        sb.AppendLine("}");
    }

    static IEnumerable<string> BuildAccentTokens(string hex, bool light)
    {
        var (r, g, b) = ParseRgb(hex);
        var (h, s, l) = RgbToHsl(r, g, b);

        double secondHue = WrapHue(h + 30.0 / 360.0);
        var (r2, g2, b2) = HslToRgb(secondHue, Math.Clamp(s + 0.04, 0, 1), Math.Clamp(l + (light ? 0.02 : 0.05), 0, 1));
        var (hr, hg, hb) = HslToRgb(h, s, Math.Clamp(l + (light ? -0.08 : 0.10), 0, 1));
        double luminance = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
        string ink = luminance > 0.58 ? "#07120f" : "#ffffff";
        var (r3, g3, b3) = HslToRgb(WrapHue(h + 85.0 / 360.0), Math.Clamp(s + 0.02, 0, 1), Math.Clamp(l + (light ? 0.06 : 0.02), 0, 1));

        yield return "--accent: " + hex + ";";
        yield return "--accent-2: " + Hex(r2, g2, b2) + ";";
        yield return "--accent-hover: " + Hex(hr, hg, hb) + ";";
        yield return "--accent-ink: " + ink + ";";
        yield return "--accent-soft: " + Rgba(r, g, b, light ? 0.10 : 0.12) + ";";
        yield return "--accent-border: " + Rgba(r, g, b, light ? 0.32 : 0.36) + ";";
        yield return "--accent-faint: " + Rgba(r, g, b, light ? 0.025 : 0.035) + ";";
        yield return "--accent-shadow: " + Rgba(r, g, b, light ? 0.18 : 0.22) + ";";
        yield return "--row-selected: " + Rgba(r, g, b, light ? 0.105 : 0.12) + ";";
        yield return "--glow-a: " + Rgba(r, g, b, light ? 0.20 : 0.24) + ";";
        yield return "--glow-b: " + Rgba(r2, g2, b2, light ? 0.16 : 0.18) + ";";
        yield return "--glow-c: " + Rgba(r3, g3, b3, light ? 0.10 : 0.12) + ";";
    }

    static IEnumerable<string> BuildGlassTokens(string preset, bool light, double t)
    {
        var palette = PaletteFor(preset, light);
        double panelAlpha = 0.55 + 0.45 * t;
        double solidAlpha = 0.78 + 0.22 * t;
        double glass1 = light ? 0.50 + 0.22 * t : 0.028 + 0.022 * t;
        double glass2 = light ? 0.82 + 0.14 * t : 0.050 + 0.035 * t;
        double highlight = light ? 0.82 + 0.14 * t : 0.055 + 0.035 * t;
        double sidebarAlpha = light ? 0.20 + 0.20 * t : 0.28 + 0.25 * t;
        double qlAlpha = light ? 0.72 + 0.28 * t : 0.55 + 0.36 * t;
        // Toasts are always opaque so status/error text stays readable over any content or backdrop.
        var toastColor = palette.Toast;

        yield return "--glass-1: " + Rgba(255, 255, 255, glass1) + ";";
        yield return "--glass-2: " + Rgba(255, 255, 255, glass2) + ";";
        yield return "--glass-highlight: " + Rgba(255, 255, 255, highlight) + ";";
        yield return "--panel: " + PaletteRgba(palette.Panel, panelAlpha) + ";";
        yield return "--panel-solid: " + PaletteRgba(palette.Solid, solidAlpha) + ";";
        yield return "--sidebar-bg: " + PaletteRgba(palette.Sidebar, sidebarAlpha) + ";";
        yield return "--ql-bg: " + PaletteRgba(palette.Ql, qlAlpha) + ";";
        yield return "--toast-bg: " + Hex(toastColor.R, toastColor.G, toastColor.B) + ";";
    }

    static string Rgba(int r, int g, int b, double alpha) =>
        $"rgba({r}, {g}, {b}, {alpha.ToString("0.###", CultureInfo.InvariantCulture)})";

    static string PaletteRgba((int R, int G, int B) c, double alpha) => Rgba(c.R, c.G, c.B, alpha);

    static string Hex(int r, int g, int b) =>
        $"#{r:X2}{g:X2}{b:X2}".ToLowerInvariant();

    static (int R, int G, int B) ParseRgb(string hex) => (
        int.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));

    static double WrapHue(double h)
    {
        h %= 1.0;
        if (h < 0) h += 1.0;
        return h;
    }

    static (double H, double S, double L) RgbToHsl(int r, int g, int b)
    {
        double rd = r / 255.0, gd = g / 255.0, bd = b / 255.0;
        double max = Math.Max(rd, Math.Max(gd, bd));
        double min = Math.Min(rd, Math.Min(gd, bd));
        double l = (max + min) / 2.0;
        double h = 0, s = 0;
        if (max != min)
        {
            double d = max - min;
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            if (max == rd) h = (gd - bd) / d + (gd < bd ? 6.0 : 0.0);
            else if (max == gd) h = (bd - rd) / d + 2.0;
            else h = (rd - gd) / d + 4.0;
            h /= 6.0;
        }
        return (h, s, l);
    }

    static (int R, int G, int B) HslToRgb(double h, double s, double l)
    {
        h = WrapHue(h);
        s = Math.Clamp(s, 0, 1);
        l = Math.Clamp(l, 0, 1);
        if (s <= 0)
        {
            int v = (int)Math.Round(l * 255);
            return (v, v, v);
        }
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        double p = 2 * l - q;
        static double HueToRgb(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6.0) return p + (q - p) * 6 * t;
            if (t < 1.0 / 2.0) return q;
            if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6;
            return p;
        }
        int r = (int)Math.Round(HueToRgb(p, q, h + 1.0 / 3.0) * 255);
        int g = (int)Math.Round(HueToRgb(p, q, h) * 255);
        int b = (int)Math.Round(HueToRgb(p, q, h - 1.0 / 3.0) * 255);
        return (Math.Clamp(r, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp(b, 0, 255));
    }

    sealed record SurfacePalette((int R, int G, int B) Panel, (int R, int G, int B) Solid, (int R, int G, int B) Sidebar, (int R, int G, int B) Ql, (int R, int G, int B) Toast);

    static SurfacePalette PaletteFor(string preset, bool light) => (preset, light) switch
    {
        ("midnight", false) => new((7, 12, 26), (9, 15, 32), (3, 7, 18), (3, 7, 16), (10, 16, 32)),
        ("midnight", true) => new((248, 250, 255), (244, 247, 255), (232, 238, 252), (238, 242, 251), (255, 255, 255)),
        ("forest", false) => new((7, 24, 18), (9, 30, 22), (3, 15, 11), (3, 14, 10), (11, 32, 24)),
        ("forest", true) => new((249, 253, 250), (242, 250, 245), (227, 242, 233), (236, 247, 240), (255, 255, 255)),
        ("sunset", false) => new((27, 14, 22), (32, 17, 26), (17, 8, 14), (17, 8, 13), (36, 19, 28)),
        ("sunset", true) => new((255, 250, 247), (253, 245, 240), (248, 235, 229), (250, 240, 235), (255, 255, 255)),
        ("mono", false) => new((18, 19, 21), (22, 23, 25), (13, 14, 15), (12, 13, 14), (25, 26, 28)),
        ("mono", true) => new((252, 252, 253), (248, 248, 249), (240, 241, 243), (246, 246, 248), (255, 255, 255)),
        ("minimal", false) => new((24, 25, 28), (28, 29, 32), (18, 19, 22), (17, 18, 20), (30, 31, 34)),
        ("minimal", true) => new((252, 251, 248), (250, 249, 246), (243, 241, 236), (246, 244, 240), (255, 255, 255)),
        (_, false) => new((8, 22, 29), (10, 26, 34), (4, 14, 19), (3, 11, 16), (12, 32, 41)),
        _ => new((255, 255, 255), (248, 252, 252), (255, 255, 255), (237, 245, 246), (255, 255, 255)),
    };
}
