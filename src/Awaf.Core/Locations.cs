namespace Awaf.Core;

/// <summary>Well-known virtual locations used by tabs and navigation history.</summary>
public static class Locations
{
    public const string Home = "awaf://home";
    public const string LibraryPrefix = "awaf://library/";

    public static bool IsHome(string? location) =>
        string.IsNullOrEmpty(location) || string.Equals(location, Home, StringComparison.OrdinalIgnoreCase);

    /// <summary>Stable virtual location for an aggregated library category, e.g. awaf://library/downloads.</summary>
    public static string LibraryLocation(string id) => LibraryPrefix + LibraryCatalog.NormalizeId(id);

    public static bool IsLibraryLocation(string? location) =>
        !string.IsNullOrWhiteSpace(location) && location.Trim().StartsWith(LibraryPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Extracts a known library category id from an aggregated virtual location.</summary>
    public static bool TryGetLibraryId(string? location, out string id)
    {
        id = "";
        if (!IsLibraryLocation(location)) return false;
        string value = location!.Trim();
        string raw = value[LibraryPrefix.Length..].Trim('/');
        if (raw.Length == 0 || raw.Contains('/') || raw.Contains('\\') || raw.Contains('?')) return false;
        if (!LibraryCatalog.IsKnown(raw)) return false;
        id = LibraryCatalog.NormalizeId(raw);
        return true;
    }

    public static bool IsLibrary(string? location) => TryGetLibraryId(location, out _);

    public static string NormalizeLocation(string? location) => IsHome(location) ? Home : location!;
}
