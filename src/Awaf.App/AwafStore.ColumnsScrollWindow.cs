using AwAUI.UI;

namespace Awaf.App;

/// <summary>Snapshot of one vertical window in Miller-style Columns view (root column 0 or a child pane).</summary>
public readonly record struct ColumnWindowState(
    int ColumnIndex,
    string Path,
    int Start,
    int Count,
    int Total,
    double TopSpacerPx,
    double BottomSpacerPx,
    double RowStride,
    double ViewportHeight,
    bool Virtualized)
{
    public int End => Start + Count;
    public bool Windowed => Virtualized && Count < Total;

    public static ColumnWindowState Empty(int columnIndex, bool compact = false) => new(
        columnIndex, "", 0, 0, 0, 0, 0, VirtualWindowMath.ColumnStride(compact), 0, false);
}

/// <summary>
/// Per-pane virtual scrolling for Columns view. The root column and every child pane render a bounded
/// row window plus top/bottom spacers while keeping the full scroll extent and keyboard auto-scroll.
/// </summary>
public sealed partial class AwafStore
{
    readonly ScrollController[] _columnScrollControllers = CreateColumnScrollControllers();
    readonly string[] _columnScrollPaths = new string[MaxColumns];
    readonly double[] _columnScrollViewportHeights = new double[MaxColumns];
    readonly ColumnWindowState[] _columnWindows = CreateEmptyColumnWindows();

    static ScrollController[] CreateColumnScrollControllers()
    {
        var controllers = new ScrollController[MaxColumns];
        for (int i = 0; i < controllers.Length; i++)
            controllers[i] = new ScrollController { ScrollAnchoring = false };
        return controllers;
    }

    static ColumnWindowState[] CreateEmptyColumnWindows()
    {
        var windows = new ColumnWindowState[MaxColumns];
        for (int i = 0; i < windows.Length; i++) windows[i] = ColumnWindowState.Empty(i);
        return windows;
    }

    /// <summary>Bumped whenever any columns pane window (origin/count/spacers) changes.</summary>
    public State<int> ColumnWindowVersion { get; } = new(0);

    public ScrollController ColumnScrollController(int columnIndex) =>
        _columnScrollControllers[Math.Clamp(columnIndex, 0, MaxColumns - 1)];

    public double ColumnScrollOffsetY(int columnIndex) => ColumnScrollController(columnIndex).OffsetY;
    public double ColumnScrollViewportHeight(int columnIndex) => ColumnScrollController(columnIndex).ViewportSize.Height;
    public bool IsColumnWindowed(int columnIndex) => GetColumnWindow(columnIndex).Windowed;
    public double ColumnWindowTopSpacerPx(int columnIndex) => GetColumnWindow(columnIndex).TopSpacerPx;
    public double ColumnWindowBottomSpacerPx(int columnIndex) => GetColumnWindow(columnIndex).BottomSpacerPx;

    (string Path, int Total) ColumnDataFor(int columnIndex)
    {
        if (columnIndex <= 0)
        {
            var search = Search.Peek();
            string path = search is not null
                ? "search:" + search.Root + ":" + search.Query
                : ActiveTabModel.Location;
            return (path, CurrentRows.Count);
        }
        var panes = Columns.Peek().Panes;
        int paneIndex = columnIndex - 1;
        if (paneIndex < 0 || paneIndex >= panes.Count) return ("", 0);
        var pane = panes[paneIndex];
        if (pane.Loading || pane.Error is not null) return (pane.Path, 0);
        return (pane.Path, pane.Entries.Count);
    }

    void EnsureColumnScrollPath(int columnIndex, string path)
    {
        path ??= "";
        if (string.Equals(_columnScrollPaths[columnIndex], path, StringComparison.OrdinalIgnoreCase)) return;
        _columnScrollPaths[columnIndex] = path;
        var controller = _columnScrollControllers[columnIndex];
        try
        {
            if (controller.OffsetX != 0 || controller.OffsetY != 0) controller.JumpTo(0, 0);
        }
        catch
        {
            // A controller not yet attached to a live element can ignore the jump safely.
        }
    }

    ColumnWindowState ComputeColumnWindowLayout(int columnIndex, string path, int total, double offsetY)
    {
        bool compact = string.Equals(Density.Peek(), "compact", StringComparison.OrdinalIgnoreCase);
        var controller = _columnScrollControllers[columnIndex];
        double viewportHeight = controller.ViewportSize.Height;
        if (viewportHeight <= 0.5) viewportHeight = EffectiveFileViewport().Height;
        if (viewportHeight <= 0.5) viewportHeight = FileViewportMetrics.Default.Height;
        var layout = VirtualWindowMath.Compute(
            total,
            offsetY,
            viewportHeight,
            columns: 1,
            rowStride: VirtualWindowMath.ColumnStride(compact),
            itemHeight: VirtualWindowMath.ColumnHeight(compact),
            verticalGap: 0,
            paddingTop: VirtualWindowMath.ColumnPaddingTop,
            virtualize: true);
        return new ColumnWindowState(
            columnIndex,
            path ?? "",
            layout.Start,
            layout.Count,
            layout.Total,
            layout.TopSpacerPx,
            layout.BottomSpacerPx,
            layout.RowStride,
            layout.ViewportHeight,
            layout.Virtualized);
    }

    /// <summary>Pure snapshot of a column pane window at the controller's current vertical offset.</summary>
    public ColumnWindowState ResolveColumnWindow(int columnIndex, int total, string path)
    {
        int index = Math.Clamp(columnIndex, 0, MaxColumns - 1);
        EnsureColumnScrollPath(index, path);
        var snapshot = ComputeColumnWindowLayout(index, path, total, _columnScrollControllers[index].OffsetY);
        _columnWindows[index] = snapshot;
        return snapshot;
    }

    /// <summary>Current window state of the root column (0) or a loaded child pane (1..MaxColumns-1).</summary>
    public ColumnWindowState GetColumnWindow(int columnIndex)
    {
        int index = Math.Clamp(columnIndex, 0, MaxColumns - 1);
        var (path, total) = ColumnDataFor(index);
        if (total <= 0 && string.IsNullOrEmpty(path)) return ColumnWindowState.Empty(index);
        return ResolveColumnWindow(index, total, path);
    }

    /// <summary>Scroll event handler for a columns pane container.</summary>
    public void HandleColumnScroll(int columnIndex, double offsetY)
    {
        if (_disposed) return;
        int index = Math.Clamp(columnIndex, 0, MaxColumns - 1);
        var (path, total) = ColumnDataFor(index);
        EnsureColumnScrollPath(index, path);
        var snapshot = ComputeColumnWindowLayout(index, path, total, offsetY);
        if (snapshot == _columnWindows[index]) return;
        _columnWindows[index] = snapshot;
        ColumnWindowVersion.Value++;
    }

    /// <summary>Deterministic test/diagnostic seam: jumps a columns pane to a vertical offset and refreshes its window.</summary>
    public void ScrollColumnTo(int columnIndex, double offsetY)
    {
        if (_disposed) return;
        int index = Math.Clamp(columnIndex, 0, MaxColumns - 1);
        var controller = _columnScrollControllers[index];
        double max = Math.Max(0, controller.MaxOffset.Y);
        double target = max > 0 ? Math.Clamp(offsetY, 0, max) : Math.Max(0, offsetY);
        try { controller.JumpTo(0, target); }
        catch { }
        var (path, total) = ColumnDataFor(index);
        EnsureColumnScrollPath(index, path);
        var snapshot = ComputeColumnWindowLayout(index, path, total, controller.OffsetY);
        if (snapshot == _columnWindows[index]) return;
        _columnWindows[index] = snapshot;
        ColumnWindowVersion.Value++;
    }

    /// <summary>Resets (or re-clamps) every column pane window, optionally jumping panes back to the top.</summary>
    public void ResetColumnScrollWindows(bool resetScroll = true)
    {
        if (_disposed) return;
        bool changed = false;
        for (int index = 0; index < MaxColumns; index++)
        {
            var controller = _columnScrollControllers[index];
            if (resetScroll)
            {
                try
                {
                    if (controller.OffsetX != 0 || controller.OffsetY != 0) controller.JumpTo(0, 0);
                }
                catch
                {
                    // Not attached yet.
                }
            }
            var (path, total) = ColumnDataFor(index);
            if (string.IsNullOrEmpty(path))
            {
                _columnScrollPaths[index] = "";
            }
            else
            {
                EnsureColumnScrollPath(index, path);
            }
            double offset = resetScroll ? 0 : controller.OffsetY;
            var snapshot = ComputeColumnWindowLayout(index, path, total, offset);
            if (snapshot == _columnWindows[index]) continue;
            _columnWindows[index] = snapshot;
            changed = true;
        }
        if (changed) ColumnWindowVersion.Value++;
    }

    void SyncColumnViewportsFromControllers()
    {
        if (_disposed) return;
        if (ViewMode.Peek() != Awaf.App.ViewMode.Columns || IsHome) return;
        bool changed = false;
        for (int index = 0; index < MaxColumns; index++)
        {
            var controller = _columnScrollControllers[index];
            if (controller.Element is null) continue;
            double height = controller.ViewportSize.Height;
            if (height <= 0.5) continue;
            if (Math.Abs(_columnScrollViewportHeights[index] - height) > 0.5)
                _columnScrollViewportHeights[index] = height;
            var (path, total) = ColumnDataFor(index);
            EnsureColumnScrollPath(index, path);
            var snapshot = ComputeColumnWindowLayout(index, path, total, controller.OffsetY);
            if (snapshot == _columnWindows[index]) continue;
            _columnWindows[index] = snapshot;
            changed = true;
        }
        if (changed) ColumnWindowVersion.Value++;
    }

    /// <summary>Scrolls a columns pane so the row at the full-list index is inside the visible viewport/window.</summary>
    public void EnsureColumnRowVisible(int columnIndex, int rowIndex, int? totalRows = null)
    {
        if (_disposed || rowIndex < 0) return;
        int index = Math.Clamp(columnIndex, 0, MaxColumns - 1);
        var (path, currentTotal) = ColumnDataFor(index);
        int total = totalRows ?? currentTotal;
        if (total <= 0) return;
        rowIndex = Math.Clamp(rowIndex, 0, total - 1);
        EnsureColumnScrollPath(index, path);

        bool compact = string.Equals(Density.Peek(), "compact", StringComparison.OrdinalIgnoreCase);
        var controller = _columnScrollControllers[index];
        double viewportHeight = controller.ViewportSize.Height > 0.5 ? controller.ViewportSize.Height : EffectiveFileViewport().Height;
        if (viewportHeight <= 0.5) viewportHeight = FileViewportMetrics.Default.Height;
        double stride = VirtualWindowMath.ColumnStride(compact);
        double height = VirtualWindowMath.ColumnHeight(compact);
        double paddingTop = VirtualWindowMath.ColumnPaddingTop;
        double rowTop = paddingTop + rowIndex * stride;
        double rowBottom = rowTop + height;
        double offset = controller.OffsetY;
        double target = offset;
        if (rowTop < offset) target = Math.Max(0, rowTop - paddingTop);
        else if (rowBottom > offset + viewportHeight) target = rowBottom - viewportHeight;
        if (Math.Abs(target - offset) >= 0.5)
        {
            double max = Math.Max(0, controller.MaxOffset.Y);
            if (controller.ViewportSize.Height > 0.5) target = Math.Clamp(target, 0, max);
            else target = Math.Max(0, target);
            try { controller.JumpTo(0, target); }
            catch { }
            offset = controller.OffsetY;
        }
        var snapshot = ComputeColumnWindowLayout(index, path, total, offset);
        if (snapshot == _columnWindows[index]) return;
        _columnWindows[index] = snapshot;
        ColumnWindowVersion.Value++;
    }
}
