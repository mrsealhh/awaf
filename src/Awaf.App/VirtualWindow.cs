using System.Globalization;

namespace Awaf.App;

/// <summary>Viewport measurements of the file list scroll container (CSS pixels).</summary>
public readonly record struct FileViewportMetrics(double Width, double Height)
{
    public static FileViewportMetrics Default { get; } = new(960, 720);

    public bool IsValid => Width > 0.5 && Height > 0.5;
}

/// <summary>Snapshot of the rendered file-list window used for virtualized Details/List views.</summary>
public readonly record struct FileWindowLayout(
    int Start,
    int Count,
    int Total,
    int Columns,
    double TopSpacerPx,
    double BottomSpacerPx,
    double RowStride,
    double ViewportHeight,
    bool Virtualized)
{
    public int End => Start + Count;
    public bool Windowed => Virtualized && Count < Total;
}

/// <summary>
/// Pure row-window calculation for large folders. Kept free of UI state so the math can be tested
/// deterministically and reused by both Details (single column) and List (multi-column flow) views.
/// </summary>
public static class VirtualWindowMath
{
    public const int OverscanRows = 8;
    public const int WindowCapItems = 120;
    public const int VirtualizeThreshold = 120;

    // Details rows: height 38px + 2px bottom margin = 40px stride; compact 30 + 1 = 31px.
    // Solid mode uses compact classic rows: height 34px + 1px bottom margin = 35px stride (compact stays 31px).
    public const double DetailsRowHeight = 38;
    public const double DetailsRowHeightCompact = 30;
    public const double DetailsRowStride = 40;
    public const double DetailsRowStrideCompact = 31;
    public const double DetailsPaddingTop = 3;
    public const double DetailsPaddingTopCompact = 2;
    public const double SolidDetailsRowHeight = 34;
    public const double SolidDetailsRowStride = 35;
    public const double SolidDetailsPaddingTop = 2;
    public const double DetailsPaddingBottom = 7;
    public const double DetailsPaddingBottomCompact = 5;

    // List items: width 228px + 6px column gap; height 32px + 2px row gap; compact 214/5, 27/1.
    public const double ListItemWidth = 228;
    public const double ListItemWidthCompact = 214;
    public const double ListItemHeight = 32;
    public const double ListItemHeightCompact = 27;
    public const double ListRowStride = 34;
    public const double ListRowStrideCompact = 28;
    public const double ListGapX = 6;
    public const double ListGapXCompact = 5;
    public const double ListGapY = 2;
    public const double ListGapYCompact = 1;
    public const double ListPaddingX = 12;
    public const double ListPaddingXCompact = 10;
    public const double ListPaddingTop = 12;
    public const double ListPaddingTopCompact = 9;

    public static double DetailsStride(bool compact, bool solid = false) =>
        compact ? DetailsRowStrideCompact : solid ? SolidDetailsRowStride : DetailsRowStride;
    public static double DetailsHeight(bool compact, bool solid = false) =>
        compact ? DetailsRowHeightCompact : solid ? SolidDetailsRowHeight : DetailsRowHeight;
    public static double DetailsTopPadding(bool compact, bool solid = false) =>
        compact ? DetailsPaddingTopCompact : solid ? SolidDetailsPaddingTop : DetailsPaddingTop;
    public static double DetailsBottomPadding(bool compact) =>
        compact ? DetailsPaddingBottomCompact : DetailsPaddingBottom;

    public static double ListStride(bool compact) => compact ? ListRowStrideCompact : ListRowStride;
    public static double ListHeight(bool compact) => compact ? ListItemHeightCompact : ListItemHeight;
    public static double ListGapVertical(bool compact) => compact ? ListGapYCompact : ListGapY;
    public static double ListTopPadding(bool compact) => (compact ? ListPaddingTopCompact : ListPaddingTop) + (compact ? 2 : 3);
    public static double ListHorizontalPadding(bool compact) => compact ? ListPaddingXCompact : ListPaddingX;

    /// <summary>Column count produced by the wrapping .list-grid CSS at the given scroll viewport width.</summary>
    public static int ListColumnsFor(double viewportWidth, bool compact)
    {
        double itemWidth = compact ? ListItemWidthCompact : ListItemWidth;
        double gapX = compact ? ListGapXCompact : ListGapX;
        double padding = ListHorizontalPadding(compact) * 2;
        double usable = Math.Max(itemWidth, viewportWidth - padding);
        int columns = (int)Math.Floor((usable + gapX) / (itemWidth + gapX));
        return Math.Max(1, columns);
    }

    /// <summary>
    /// Computes the visible item window plus overscan for a uniform row (Details) or wrapping item grid (List).
    /// Top/bottom spacer pixel heights preserve the full scroll extent; for gap-based grid layouts the spacer is
    /// reduced by the vertical gap so the rendered flow height exactly equals the unvirtualized height.
    /// </summary>
    public static FileWindowLayout Compute(
        int totalItems,
        double scrollOffsetY,
        double viewportHeight,
        int columns,
        double rowStride,
        double itemHeight,
        double verticalGap,
        double paddingTop,
        bool virtualize,
        int overscanRows = OverscanRows,
        int windowCapItems = WindowCapItems)
    {
        columns = Math.Max(1, columns);
        if (rowStride <= 0.5) rowStride = Math.Max(1, itemHeight + verticalGap);
        if (totalItems <= 0)
            return new FileWindowLayout(0, 0, 0, columns, 0, 0, rowStride, Math.Max(0, viewportHeight), virtualize);

        if (!virtualize || totalItems <= VirtualizeThreshold)
            return new FileWindowLayout(0, totalItems, totalItems, columns, 0, 0, rowStride, Math.Max(0, viewportHeight), virtualize);

        int totalLines = (totalItems + columns - 1) / columns;
        double vh = viewportHeight > 0.5 ? viewportHeight : FileViewportMetrics.Default.Height;
        int visibleLines = Math.Max(1, (int)Math.Ceiling(vh / rowStride));
        int desiredLines = visibleLines + Math.Max(0, overscanRows) * 2;
        int capLines = Math.Max(visibleLines, Math.Max(1, windowCapItems) / columns);
        int windowLines = Math.Max(1, Math.Min(totalLines, Math.Min(desiredLines, capLines)));

        double adjustedOffset = Math.Max(0, scrollOffsetY - paddingTop);
        int firstVisibleLine = (int)Math.Floor(adjustedOffset / rowStride);
        firstVisibleLine = Math.Clamp(firstVisibleLine, 0, totalLines - 1);

        int maxStartLine = Math.Max(0, totalLines - windowLines);
        int rawStart = Math.Max(0, firstVisibleLine - Math.Max(0, overscanRows));
        int startLine = rawStart;
        if (rawStart > 0 && overscanRows > 0)
        {
            // Quantize the window origin to overscan-sized chunks so pixel scrolling does not rebuild per row.
            int quantum = Math.Max(1, overscanRows);
            startLine = (rawStart / quantum) * quantum;
        }
        startLine = Math.Clamp(startLine, 0, maxStartLine);

        int endLine = startLine + windowLines;
        int startItem = startLine * columns;
        int endItem = Math.Min(totalItems, endLine * columns);
        int skippedTopLines = startLine;
        int skippedBottomLines = Math.Max(0, totalLines - endLine);
        double gapAdjust = verticalGap > 0 ? verticalGap : 0;
        double topPx = skippedTopLines > 0 ? Math.Max(0, skippedTopLines * rowStride - gapAdjust) : 0;
        double bottomPx = skippedBottomLines > 0 ? Math.Max(0, skippedBottomLines * rowStride - gapAdjust) : 0;
        return new FileWindowLayout(startItem, Math.Max(0, endItem - startItem), totalItems, columns, topPx, bottomPx, rowStride, vh, true);
    }

    /// <summary>Formats a CSS pixel height with invariant culture.</summary>
    public static string PixelStyle(double px)
    {
        double rounded = Math.Max(0, Math.Round(px));
        return "height:" + rounded.ToString("0", CultureInfo.InvariantCulture) + "px;";
    }
}
