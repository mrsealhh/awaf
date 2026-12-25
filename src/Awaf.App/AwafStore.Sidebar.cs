using Awaf.Core;

namespace Awaf.App;

/// <summary>Sidebar section collapse/expand state (persisted in settings).</summary>
public sealed partial class AwafStore
{
    public const string SidebarFavoritesSection = "favorites";
    public const string SidebarRecentSection = "recent";
    public const string SidebarLibrariesSection = "libraries";
    public const string SidebarPinnedSection = "pinned";
    public const string SidebarDrivesSection = "drives";
    public const string SidebarTabsSection = "tabs";

    /// <summary>True when the named sidebar section is collapsed; unknown ids are always expanded.</summary>
    public bool IsSidebarSectionCollapsed(string? sectionId)
    {
        string? key = AwafSettings.NormalizeSidebarSectionId(sectionId);
        return key is not null && _collapsedSidebarSections.Contains(key);
    }

    /// <summary>Collapses or expands a sidebar section and persists the state. Returns the new collapsed state.</summary>
    public bool SetSidebarSectionCollapsed(string sectionId, bool collapsed)
    {
        string? key = AwafSettings.NormalizeSidebarSectionId(sectionId);
        if (key is null) return false;
        bool changed = collapsed ? _collapsedSidebarSections.Add(key) : _collapsedSidebarSections.Remove(key);
        if (changed)
        {
            SidebarVersion.Value++;
            Persist();
        }
        return _collapsedSidebarSections.Contains(key);
    }

    /// <summary>Toggles a sidebar section's collapsed state, bumps the sidebar revision and persists it.</summary>
    public bool ToggleSidebarSection(string sectionId)
    {
        string? key = AwafSettings.NormalizeSidebarSectionId(sectionId);
        if (key is null) return false;
        bool collapsed = !_collapsedSidebarSections.Contains(key);
        if (collapsed) _collapsedSidebarSections.Add(key);
        else _collapsedSidebarSections.Remove(key);
        SidebarVersion.Value++;
        Persist();
        return collapsed;
    }

    /// <summary>Expands all collapsed sidebar sections.</summary>
    public void ExpandAllSidebarSections()
    {
        if (_collapsedSidebarSections.Count == 0) return;
        _collapsedSidebarSections.Clear();
        SidebarVersion.Value++;
        Persist();
    }
}
