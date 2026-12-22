using Awaf.Core;

namespace Awaf.App;

public sealed partial class AwafStore
{
    /// <summary>Toggles real Windows Shell icons for file rows, sidebar places and Home tiles (falls back to glyphs).</summary>
    public bool ToggleShellIcons()
    {
        bool enabled = !UseShellIcons.Peek();
        return SetShellIcons(enabled);
    }

    public bool SetShellIcons(bool enabled)
    {
        if (UseShellIcons.Peek() == enabled) return enabled;
        UseShellIcons.Value = enabled;
        TabsVersion.Value++;
        SidebarVersion.Value++;
        Persist();
        return enabled;
    }
}
