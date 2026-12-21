namespace Awaf.Core;

/// <summary>Well-known virtual locations used by tabs and navigation history.</summary>
public static class Locations
{
    public const string Home = "awaf://home";

    public static bool IsHome(string? location) =>
        string.IsNullOrEmpty(location) || string.Equals(location, Home, StringComparison.OrdinalIgnoreCase);

    public static string NormalizeLocation(string? location) => IsHome(location) ? Home : location!;
}
