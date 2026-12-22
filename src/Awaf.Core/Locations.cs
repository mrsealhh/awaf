namespace Awaf.Core;

/// <summary>Well-known virtual locations used by tabs and navigation history.</summary>
public static class Locations
{
    public const string Home = "awaf://home";
    public const string LibraryPrefix = "awaf://library/";
    public const string ArchivePrefix = "awaf://archive/";
    private const string ArchiveSeparator = "!/";
    public const string Recycle = "awaf://recycle";
    public const string RecycleItemPrefix = "awaf://recycle/";

    public static bool IsHome(string? location) =>
        string.IsNullOrEmpty(location) || string.Equals(location, Home, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for the Recycle Bin virtual folder itself (not its virtual item paths).</summary>
    public static bool IsRecycle(string? location) =>
        !string.IsNullOrWhiteSpace(location) &&
        string.Equals(location.Trim().TrimEnd('/'), Recycle, StringComparison.OrdinalIgnoreCase);

    /// <summary>Stable virtual item path for a Recycle Bin entry, keyed by its $R payload path.</summary>
    public static string RecycleItemLocation(string payloadPath) =>
        RecycleItemPrefix + Uri.EscapeDataString(payloadPath ?? "");

    /// <summary>Parses a virtual Recycle Bin item path back into the absolute $R payload path.</summary>
    public static bool TryParseRecycleItemLocation(string? location, out string payloadPath)
    {
        payloadPath = "";
        if (string.IsNullOrWhiteSpace(location)) return false;
        string value = location.Trim();
        if (!value.StartsWith(RecycleItemPrefix, StringComparison.OrdinalIgnoreCase)) return false;
        string encoded = value[RecycleItemPrefix.Length..];
        if (encoded.Length == 0 || encoded.IndexOf('/') >= 0 || encoded.IndexOf('\\') >= 0 || encoded.IndexOf('?') >= 0) return false;
        string decoded;
        try { decoded = Uri.UnescapeDataString(encoded); }
        catch { return false; }
        if (decoded.Length == 0 || decoded.IndexOf('\0') >= 0 || !Path.IsPathFullyQualified(decoded)) return false;
        payloadPath = decoded;
        return true;
    }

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

    /// <summary>
    /// Stable virtual location for browsing inside an archive, e.g.
    /// awaf://archive/C%3A%5Cdata%5Cbundle.zip!/docs. The archive path and every inner directory
    /// segment are percent-encoded (including '!') so spaces, CJK text and '!' never break parsing.
    /// </summary>
    public static string ArchiveLocation(string archivePath, string? innerDirectory = null)
    {
        string archive = archivePath ?? "";
        if (!string.IsNullOrWhiteSpace(archive))
        {
            try { archive = PathUtil.NormalizeOrThrow(archive); }
            catch { archive = archive.Trim(); }
        }
        string inner = NormalizeArchiveInnerPath(innerDirectory);
        string encodedArchive = EncodeArchivePart(archive);
        if (inner.Length == 0) return ArchivePrefix + encodedArchive + ArchiveSeparator;
        string[] segments = inner.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var encodedInner = new string[segments.Length];
        for (int i = 0; i < segments.Length; i++) encodedInner[i] = EncodeArchivePart(segments[i]);
        return ArchivePrefix + encodedArchive + ArchiveSeparator + string.Join('/', encodedInner);
    }

    /// <summary>True when <paramref name="location"/> is a well-formed archive virtual location.</summary>
    public static bool IsArchive(string? location) => TryParseArchiveLocation(location, out _, out _);

    /// <summary>
    /// Parses an archive virtual location back into the normalized real archive path and the
    /// decoded inner directory ('/'-joined, empty for the archive root). Malformed input returns false.
    /// </summary>
    public static bool TryParseArchiveLocation(string? location, out string archivePath, out string innerDirectory)
    {
        archivePath = "";
        innerDirectory = "";
        if (string.IsNullOrWhiteSpace(location)) return false;
        string value = location.Trim();
        if (!value.StartsWith(ArchivePrefix, StringComparison.OrdinalIgnoreCase)) return false;
        string rest = value[ArchivePrefix.Length..];
        int separator = rest.IndexOf(ArchiveSeparator, StringComparison.Ordinal);
        if (separator <= 0) return false;
        string encodedArchive = rest[..separator];
        string encodedInner = rest[(separator + ArchiveSeparator.Length)..];
        if (!TryDecodePart(encodedArchive, out string decodedArchive)) return false;
        if (string.IsNullOrWhiteSpace(decodedArchive) || decodedArchive.IndexOf('\0') >= 0) return false;
        if (!Path.IsPathFullyQualified(decodedArchive) && !Path.IsPathFullyQualified(decodedArchive.Replace('/', '\\'))) return false;
        if (!PathUtil.TryNormalize(decodedArchive, null, out string normalized, out _)) return false;

        var segments = new List<string>();
        if (encodedInner.Length > 0)
        {
            foreach (string rawSegment in encodedInner.Split('/'))
            {
                if (rawSegment.Length == 0) return false;
                if (!TryDecodePart(rawSegment, out string segment)) return false;
                if (segment.Length == 0 || segment == "." || segment == "..") return false;
                if (segment.IndexOf('/') >= 0 || segment.IndexOf('\\') >= 0 || segment.IndexOf('\0') >= 0) return false;
                segments.Add(segment);
            }
        }
        archivePath = normalized;
        innerDirectory = string.Join('/', segments);
        return true;
    }

    static bool TryDecodePart(string encoded, out string decoded)
    {
        decoded = "";
        for (int i = 0; i < encoded.Length; i++)
        {
            if (encoded[i] != '%') continue;
            if (i + 2 >= encoded.Length || !IsHex(encoded[i + 1]) || !IsHex(encoded[i + 2])) return false;
            i += 2;
        }
        try { decoded = Uri.UnescapeDataString(encoded); }
        catch { return false; }
        return true;
    }

    static bool IsHex(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';

    static string EncodeArchivePart(string value)
    {
        string encoded;
        try { encoded = Uri.EscapeDataString(value); }
        catch { encoded = value; }
        return encoded.Replace("!", "%21", StringComparison.Ordinal);
    }

    static string NormalizeArchiveInnerPath(string? innerDirectory)
    {
        if (string.IsNullOrWhiteSpace(innerDirectory)) return "";
        string raw = innerDirectory.Replace('\\', '/');
        var parts = new List<string>();
        foreach (string part in raw.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                continue;
            }
            parts.Add(part);
        }
        return string.Join('/', parts);
    }

    public static string NormalizeLocation(string? location) =>
        IsHome(location) ? Home : IsRecycle(location) ? Recycle : location!;
}
