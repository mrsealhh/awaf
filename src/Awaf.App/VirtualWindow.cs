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

    // Icons cards: width 134px + 6px gap; height 150px + 6px row gap; compact 118/4, 132/4.
    public const double IconItemWidth = 134;
    public const double IconItemWidthCompact = 118;
    public const double IconItemHeight = 150;
    public const double IconItemHeightCompact = 132;
    public const double IconGap = 6;
    public const double IconGapCompact = 4;
    public const double IconPaddingX = 12;
    public const double IconPaddingXCompact = 9;
    public const double IconPaddingTop = 12;
    public const double IconPaddingTopCompact = 9;

    // Photo cards: width 212px + 10px gap; height 212px + 10px row gap; compact 186/7, 184/7.
    public const double PhotoItemWidth = 212;
    public const double PhotoItemWidthCompact = 186;
    public const double PhotoItemHeight = 212;
    public const double PhotoItemHeightCompact = 184;
    public const double PhotoGap = 10;
    public const double PhotoGapCompact = 7;
    public const double PhotoPaddingX = 14;
    public const double PhotoPaddingXCompact = 10;
    public const double PhotoPaddingTop = 14;
    public const double PhotoPaddingTopCompact = 10;

    // Columns view rows: height 34px + 1px bottom margin = 35px; compact 28px + 0 = 28px.
    public const double ColumnRowHeight = 34;
    public const double ColumnRowHeightCompact = 28;
    public const double ColumnRowStride = 35;
    public const double ColumnRowStrideCompact = 28;
    public const double ColumnPaddingTop = 5;
    public const double ColumnPaddingBottom = 8;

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

    public static double IconStride(bool compact) => compact ? IconItemHeightCompact + IconGapCompact : IconItemHeight + IconGap;
    public static double IconHeight(bool compact) => compact ? IconItemHeightCompact : IconItemHeight;
    public static double IconGapVertical(bool compact) => compact ? IconGapCompact : IconGap;
    public static double IconTopPadding(bool compact) => (compact ? IconPaddingTopCompact : IconPaddingTop) + (compact ? 2 : 3);
    public static double IconHorizontalPadding(bool compact) => compact ? IconPaddingXCompact : IconPaddingX;

    public static double PhotoStride(bool compact) => compact ? PhotoItemHeightCompact + PhotoGapCompact : PhotoItemHeight + PhotoGap;
    public static double PhotoHeight(bool compact) => compact ? PhotoItemHeightCompact : PhotoItemHeight;
    public static double PhotoGapVertical(bool compact) => compact ? PhotoGapCompact : PhotoGap;
    public static double PhotoTopPadding(bool compact) => (compact ? PhotoPaddingTopCompact : PhotoPaddingTop) + (compact ? 2 : 3);
    public static double PhotoHorizontalPadding(bool compact) => compact ? PhotoPaddingXCompact : PhotoPaddingX;

    public static double ColumnStride(bool compact) => compact ? ColumnRowStrideCompact : ColumnRowStride;
    public static double ColumnHeight(bool compact) => compact ? ColumnRowHeightCompact : ColumnRowHeight;

    static int GridColumnsFor(double viewportWidth, double itemWidth, double gapX, double horizontalPadding)
    {
        double padding = horizontalPadding * 2;
        double usable = Math.Max(itemWidth, viewportWidth - padding);
        int columns = (int)Math.Floor((usable + gapX) / (itemWidth + gapX));
        return Math.Max(1, columns);
    }

    /// <summary>Column count produced by the wrapping .list-grid CSS at the given scroll viewport width.</summary>
    public static int ListColumnsFor(double viewportWidth, bool compact) =>
        GridColumnsFor(viewportWidth,
            compact ? ListItemWidthCompact : ListItemWidth,
            compact ? ListGapXCompact : ListGapX,
            ListHorizontalPadding(compact));

    /// <summary>Column count produced by the wrapping .icon-grid CSS at the given scroll viewport width.</summary>
    public static int IconColumnsFor(double viewportWidth, bool compact) =>
        GridColumnsFor(viewportWidth,
            compact ? IconItemWidthCompact : IconItemWidth,
            compact ? IconGapCompact : IconGap,
            IconHorizontalPadding(compact));

    /// <summary>Column count produced by the wrapping .photo-grid CSS at the given scroll viewport width.</summary>
    public static int PhotoColumnsFor(double viewportWidth, bool compact) =>
        GridColumnsFor(viewportWidth,
            compact ? PhotoItemWidthCompact : PhotoItemWidth,
            compact ? PhotoGapCompact : PhotoGap,
            PhotoHorizontalPadding(compact));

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

        // Even with a narrow window cap (many grid columns on an ultrawide viewport) the rendered
        // lines must cover every line intersecting the viewport, not just the quantized origin.
        int lastVisibleLine = Math.Min(totalLines - 1,
            Math.Max(firstVisibleLine, (int)Math.Floor((adjustedOffset + vh - 0.01) / rowStride)));
        int neededLines = lastVisibleLine + 1 - startLine;
        if (neededLines > windowLines) windowLines = Math.Min(totalLines - startLine, neededLines);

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
