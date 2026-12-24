namespace Awaf.App;

/// <summary>Resolved cache/image budgets for one appearance mode (solid or styled).</summary>
public readonly record struct MemoryBudgetProfile(
    bool SolidMode,
    int ShellIconMaxEntries,
    long ShellIconMaxBytes,
    long RenderImageCacheBytes,
    long RenderGlyphCacheBytes,
    long RetainedImageBytes,
    long RetainedEncodedBytes,
    int TextShapeCacheEntries,
    int ThumbnailCacheMaxEntries,
    long ThumbnailCacheMaxBytes,
    int PendingThumbnailMaxEntries,
    long PendingThumbnailMaxBytes,
    int PreviewImageMaxEntries,
    long PreviewImageMaxBytes);

/// <summary>
/// Single place for the resident-memory budgets enforced by the desktop host. These values trade a small amount of
/// cache headroom (never UI features) for lower steady-state working set and private bytes. Solid mode (the default)
/// keeps the tightest budgets; styled mode still keeps translucent/backdrop visuals but uses reduced cache caps
/// compared with the historic 64 MB/24 MB budgets.
/// </summary>
public static class MemoryBudget
{
    /// <summary>Startup idle delay before the one-shot post-first-frame trim runs.</summary>
    public const int StartupTrimDelayMs = 900;

    /// <summary>Minimum spacing between coalesced background trims (window minimize, heavy overlays closing, ...).</summary>
    public const int TrimCoalesceMs = 1500;

    /// <summary>Delay before a release-after-use background trim runs once heavy overlays/tasks/search have drained.</summary>
    public const int PostUseTrimDelayMs = 400;

    /// <summary>Shell icon LRU entry cap for solid mode (the default; well below the historic 512).</summary>
    public const int ShellIconMaxEntries = 48;

    /// <summary>Shell icon LRU estimated-byte cap for solid mode.</summary>
    public const long ShellIconMaxBytes = 1L * 1024 * 1024;

    /// <summary>AwAUI raster image cache budget for solid mode (default is 64 MB).</summary>
    public const long RenderImageCacheBytes = 2L * 1024 * 1024;

    /// <summary>AwAUI glyph cache budget for solid mode (default is 8 MB).</summary>
    public const long RenderGlyphCacheBytes = 1L * 1024 * 1024;

    /// <summary>AwAUI retained decoded image cache budget for the window root in solid mode.</summary>
    public const long RetainedImageBytes = 4L * 1024 * 1024;

    /// <summary>AwAUI encoded/retained source byte cap for the window root in solid mode.</summary>
    public const long RetainedEncodedBytes = 2L * 1024 * 1024;

    /// <summary>Glyph/line-shape cache entries requested from the default text engine in solid mode.</summary>
    public const int TextShapeCacheEntries = 256;

    public const int SolidThumbnailCacheMaxEntries = 24;
    public const long SolidThumbnailCacheMaxBytes = 8L * 1024 * 1024;
    public const int SolidPendingThumbnailMaxEntries = 8;
    public const long SolidPendingThumbnailMaxBytes = 2L * 1024 * 1024;
    public const int SolidPreviewImageMaxEntries = 3;
    public const long SolidPreviewImageMaxBytes = 6L * 1024 * 1024;

    /// <summary>Styled-mode caps: lower than the previous budgets while keeping enough headroom for glass and backdrops.</summary>
    public const int StyledShellIconMaxEntries = 64;
    public const long StyledShellIconMaxBytes = 2L * 1024 * 1024;
    public const long StyledRenderImageCacheBytes = 3L * 1024 * 1024;
    public const long StyledRenderGlyphCacheBytes = 2L * 1024 * 1024;
    public const long StyledRetainedImageBytes = 6L * 1024 * 1024;
    public const long StyledRetainedEncodedBytes = 4L * 1024 * 1024;
    public const int StyledTextShapeCacheEntries = 384;
    public const int StyledThumbnailCacheMaxEntries = 32;
    public const long StyledThumbnailCacheMaxBytes = 12L * 1024 * 1024;
    public const int StyledPendingThumbnailMaxEntries = 12;
    public const long StyledPendingThumbnailMaxBytes = 3L * 1024 * 1024;
    public const int StyledPreviewImageMaxEntries = 4;
    public const long StyledPreviewImageMaxBytes = 9L * 1024 * 1024;

    public static MemoryBudgetProfile Solid { get; } = new(
        SolidMode: true,
        ShellIconMaxEntries: ShellIconMaxEntries,
        ShellIconMaxBytes: ShellIconMaxBytes,
        RenderImageCacheBytes: RenderImageCacheBytes,
        RenderGlyphCacheBytes: RenderGlyphCacheBytes,
        RetainedImageBytes: RetainedImageBytes,
        RetainedEncodedBytes: RetainedEncodedBytes,
        TextShapeCacheEntries: TextShapeCacheEntries,
        ThumbnailCacheMaxEntries: SolidThumbnailCacheMaxEntries,
        ThumbnailCacheMaxBytes: SolidThumbnailCacheMaxBytes,
        PendingThumbnailMaxEntries: SolidPendingThumbnailMaxEntries,
        PendingThumbnailMaxBytes: SolidPendingThumbnailMaxBytes,
        PreviewImageMaxEntries: SolidPreviewImageMaxEntries,
        PreviewImageMaxBytes: SolidPreviewImageMaxBytes);

    public static MemoryBudgetProfile Styled { get; } = new(
        SolidMode: false,
        ShellIconMaxEntries: StyledShellIconMaxEntries,
        ShellIconMaxBytes: StyledShellIconMaxBytes,
        RenderImageCacheBytes: StyledRenderImageCacheBytes,
        RenderGlyphCacheBytes: StyledRenderGlyphCacheBytes,
        RetainedImageBytes: StyledRetainedImageBytes,
        RetainedEncodedBytes: StyledRetainedEncodedBytes,
        TextShapeCacheEntries: StyledTextShapeCacheEntries,
        ThumbnailCacheMaxEntries: StyledThumbnailCacheMaxEntries,
        ThumbnailCacheMaxBytes: StyledThumbnailCacheMaxBytes,
        PendingThumbnailMaxEntries: StyledPendingThumbnailMaxEntries,
        PendingThumbnailMaxBytes: StyledPendingThumbnailMaxBytes,
        PreviewImageMaxEntries: StyledPreviewImageMaxEntries,
        PreviewImageMaxBytes: StyledPreviewImageMaxBytes);

    /// <summary>Selects the deterministic budget profile for solid (default) or styled appearance.</summary>
    public static MemoryBudgetProfile For(bool solidMode) => solidMode ? Solid : Styled;
}
