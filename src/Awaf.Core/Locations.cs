namespace Awaf.Core;

/// <summary>
/// Parsed archive virtual location: the real outer archive, zero or more nested archive entry paths
/// inside the previous archive (e.g. "folder/inner.zip"), and the inner directory of the deepest archive.
/// </summary>
public sealed record ArchiveLocationChain(
    string OuterArchivePath,
    IReadOnlyList<string> NestedArchivePaths,
    string InnerDirectory)
{
    public int NestedDepth => NestedArchivePaths.Count;
    public bool IsNested => NestedArchivePaths.Count > 0;
}

/// <summary>Well-known virtual locations used by tabs and navigation history.</summary>
public static class Locations
{
    public const string Home = "awaf://home";
    public const string LibraryPrefix = "awaf://library/";
    public const string ArchivePrefix = "awaf://archive/";
    private const string ArchiveSeparator = "!/";
    public const string Recycle = "awaf://recycle";
    public const string RecycleItemPrefix = "awaf://recycle/";
    /// <summary>Maximum number of nested archive links accepted by the location parser (runtime cap is lower).</summary>
    public const int MaxArchiveChainLinks = 32;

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
        string archive = NormalizeArchivePath(archivePath);
        string inner = NormalizeArchiveInnerPath(innerDirectory);
        string encodedArchive = EncodeArchivePart(archive);
        if (inner.Length == 0) return ArchivePrefix + encodedArchive + ArchiveSeparator;
        string[] segments = inner.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var encodedInner = new string[segments.Length];
        for (int i = 0; i < segments.Length; i++) encodedInner[i] = EncodeArchivePart(segments[i]);
        return ArchivePrefix + encodedArchive + ArchiveSeparator + string.Join('/', encodedInner);
    }

    /// <summary>Creates a normalized archive chain (outer archive, nested archive entries and inner directory).</summary>
    public static ArchiveLocationChain CreateArchiveChain(string archivePath, IEnumerable<string>? nestedArchivePaths = null, string? innerDirectory = null)
    {
        var nested = new List<string>();
        if (nestedArchivePaths is not null)
        {
            foreach (string link in nestedArchivePaths)
            {
                string normalized = NormalizeArchiveInnerPath(link);
                if (normalized.Length > 0) nested.Add(normalized);
            }
        }
        return new ArchiveLocationChain(archivePath ?? "", nested.ToArray(), NormalizeArchiveInnerPath(innerDirectory));
    }

    /// <summary>
    /// Stable virtual location for a nested archive chain, e.g.
    /// awaf://archive/&lt;enc-outer&gt;!/&lt;enc-inner.zip&gt;!/&lt;enc-folder&gt;.
    /// Every archive path / nested archive entry is one percent-encoded segment (including '!') and the
    /// final part holds the '/'-separated inner directory segments of the deepest archive.
    /// </summary>
    public static string ArchiveLocation(ArchiveLocationChain chain)
    {
        ArgumentNullException.ThrowIfNull(chain);
        string archive = NormalizeArchivePath(chain.OuterArchivePath);
        var builder = new System.Text.StringBuilder();
        builder.Append(ArchivePrefix).Append(EncodeArchivePart(archive)).Append(ArchiveSeparator);
        foreach (string link in chain.NestedArchivePaths)
        {
            string normalizedLink = NormalizeArchiveInnerPath(link);
            if (normalizedLink.Length == 0) continue;
            builder.Append(EncodeArchivePart(normalizedLink)).Append(ArchiveSeparator);
        }
        string inner = NormalizeArchiveInnerPath(chain.InnerDirectory);
        if (inner.Length > 0)
        {
            string[] segments = inner.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segments.Length; i++)
            {
                if (i > 0) builder.Append('/');
                builder.Append(EncodeArchivePart(segments[i]));
            }
        }
        return builder.ToString();
    }

    static string NormalizeArchivePath(string? archivePath)
    {
        string archive = archivePath ?? "";
        if (!string.IsNullOrWhiteSpace(archive))
        {
            try { archive = PathUtil.NormalizeOrThrow(archive); }
            catch { archive = archive.Trim(); }
        }
        return archive;
    }

    /// <summary>True when <paramref name="location"/> is a well-formed archive virtual location (single or nested).</summary>
    public static bool IsArchive(string? location) => TryParseArchiveChain(location, out _);

    /// <summary>
    /// Parses a virtual archive location into its full chain (including nested archive entries).
    /// Malformed input returns false. Single-level v0.8 locations produce an empty nested list.
    /// </summary>
    public static bool TryParseArchiveChain(string? location, out ArchiveLocationChain chain)
    {
        chain = new ArchiveLocationChain("", [], "");
        if (string.IsNullOrWhiteSpace(location)) return false;
        string value = location.Trim();
        if (!value.StartsWith(ArchivePrefix, StringComparison.OrdinalIgnoreCase)) return false;
        string rest = value[ArchivePrefix.Length..];
        string[] rawParts = rest.Split(ArchiveSeparator, StringSplitOptions.None);
        if (rawParts.Length < 2) return false;
        if (rawParts.Length - 2 > MaxArchiveChainLinks) return false;
        if (!TryDecodePart(rawParts[0], out string decodedArchive)) return false;
        if (string.IsNullOrWhiteSpace(decodedArchive) || decodedArchive.IndexOf('\0') >= 0) return false;
        if (!Path.IsPathFullyQualified(decodedArchive) && !Path.IsPathFullyQualified(decodedArchive.Replace('/', '\\'))) return false;
        if (!PathUtil.TryNormalize(decodedArchive, null, out string normalized, out _)) return false;

        var nested = new List<string>();
        for (int i = 1; i < rawParts.Length - 1; i++)
        {
            if (!TryDecodePart(rawParts[i], out string decodedLink)) return false;
            if (string.IsNullOrWhiteSpace(decodedLink) || decodedLink.IndexOf('\0') >= 0) return false;
            if (decodedLink.IndexOf('\\') >= 0 || decodedLink.StartsWith('/') || decodedLink.EndsWith('/') || decodedLink.Contains("//", StringComparison.Ordinal)) return false;
            if (!ArchiveBrowserService.TryNormalizeEntryPath(decodedLink, out string[] linkSegments) || linkSegments.Length == 0) return false;
            string normalizedLink = string.Join('/', linkSegments);
            if (!string.Equals(normalizedLink, decodedLink, StringComparison.Ordinal)) return false;
            nested.Add(normalizedLink);
        }

        var segments = new List<string>();
        string encodedInner = rawParts[^1];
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
        chain = new ArchiveLocationChain(normalized, nested.ToArray(), string.Join('/', segments));
        return true;
    }

    /// <summary>
    /// Parses an archive virtual location back into the normalized real archive path and the
    /// decoded inner directory ('/'-joined, empty for the archive root). For nested locations the
    /// outer archive path and deepest inner directory are returned; use <see cref="TryParseArchiveChain"/>
    /// when the nested archive chain matters. Malformed input returns false.
    /// </summary>
    public static bool TryParseArchiveLocation(string? location, out string archivePath, out string innerDirectory)
    {
        if (!TryParseArchiveChain(location, out ArchiveLocationChain chain))
        {
            archivePath = "";
            innerDirectory = "";
            return false;
        }
        archivePath = chain.OuterArchivePath;
        innerDirectory = chain.InnerDirectory;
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
