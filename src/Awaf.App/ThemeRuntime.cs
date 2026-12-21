namespace Awaf.App;

public sealed record AccentInfo(string Id, string Label, string Color);

public static class ThemeRuntime
{
    public static readonly AccentInfo[] Accents =
    [
        new("aurora", "极光青", "#5ff2e0"),
        new("azure", "星云蓝", "#6cb6ff"),
        new("violet", "暮光紫", "#b69cff"),
        new("ember", "熔金橙", "#ffb45c"),
    ];

    public static string NormalizeAccent(string? accent)
    {
        foreach (var item in Accents)
            if (string.Equals(item.Id, accent, StringComparison.OrdinalIgnoreCase)) return item.Id;
        return "aurora";
    }

    public static string RootClass(AwafStore store)
    {
        bool light = store.IsLight.Value;
        string accent = NormalizeAccent(store.Accent.Value);
        string motion = store.ReduceMotion.Value ? "reduce-motion" : "motion";
        return $"app {(light ? "theme-light" : "theme-dark")} accent-{accent} {motion}";
    }

    public static string ScopeClass(AwafStore store)
    {
        bool light = store.IsLight.Value;
        string accent = NormalizeAccent(store.Accent.Value);
        return $"app-scope {(light ? "theme-light" : "theme-dark")} accent-{accent}";
    }
}
