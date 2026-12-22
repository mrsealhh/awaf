namespace Awaf.App;

/// <summary>
/// Single place for the resident-memory budgets enforced by the desktop host. These values trade a small amount of
/// cache headroom (never UI features) for lower steady-state working set and private bytes.
/// </summary>
public static class MemoryBudget
{
    /// <summary>Startup idle delay before the one-shot post-first-frame trim runs.</summary>
    public const int StartupTrimDelayMs = 1600;

    /// <summary>Minimum spacing between coalesced background trims (window minimize, heavy overlays closing, ...).</summary>
    public const int TrimCoalesceMs = 4000;

    /// <summary>Shell icon LRU entry cap (kept well below the historic 512 so big folders cannot retain megabytes).</summary>
    public const int ShellIconMaxEntries = 192;

    /// <summary>Shell icon LRU estimated-byte cap.</summary>
    public const long ShellIconMaxBytes = 4L * 1024 * 1024;

    /// <summary>AwAUI raster image cache budget (default is 64 MB; small rasterized icons need only a few MB).</summary>
    public const long RenderImageCacheBytes = 8L * 1024 * 1024;

    /// <summary>AwAUI glyph cache budget (default is 8 MB; keeps common text glyphs while bounding growth).</summary>
    public const long RenderGlyphCacheBytes = 4L * 1024 * 1024;

    /// <summary>AwAUI retained decoded image cache budget for the window root.</summary>
    public const long RetainedImageBytes = 16L * 1024 * 1024;

    /// <summary>AwAUI encoded/retained source byte cap for the window root.</summary>
    public const long RetainedEncodedBytes = 16L * 1024 * 1024;

    /// <summary>Glyph/line-shape cache entries requested from the default text engine.</summary>
    public const int TextShapeCacheEntries = 1024;
}
