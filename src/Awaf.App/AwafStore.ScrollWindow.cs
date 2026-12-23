using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Snapshot of the virtualized file-list window for tests and diagnostics.</summary>
public readonly record struct FileWindowState(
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
    public static FileWindowState Empty { get; } = new(0, 0, 0, 1, 0, 0, VirtualWindowMath.DetailsRowStride, 0, false);

    public int End => Start + Count;
    public bool Windowed => Virtualized && Count < Total;
}

/// <summary>
/// Virtual scrolling state for large folders: Details and List render only a bounded row window plus
/// top/bottom spacers that preserve the full scroll range. Icons/Photos/Columns keep their existing paging.
/// </summary>
public sealed partial class AwafStore
{
    readonly ScrollController _fileScrollController = new() { ScrollAnchoring = false };
    UIRoot? _layoutHookedRoot;
    double _fileWindowOffsetY;

    /// <summary>Current virtual window state. FileAreaView tracks this state and rebuilds when it changes.</summary>
    public State<FileWindowState> FileWindow { get; } = new(FileWindowState.Empty);

    /// <summary>Last measured scroll viewport of the file list (used to derive the visible row count and List columns).</summary>
    public State<FileViewportMetrics> FileViewport { get; } = new(FileViewportMetrics.Default);

    /// <summary>Stable scroll controller for the Details/List scroll container (persists across window rebuilds).</summary>
    public ScrollController FileScrollController => _fileScrollController;

    public int WindowStart => FileWindow.Peek().Start;
    public int WindowCount => FileWindow.Peek().Count;
    public int WindowTotal => FileWindow.Peek().Total;
    public int WindowEnd => FileWindow.Peek().End;
    public bool IsFileWindowed => FileWindow.Peek().Windowed;
    public double WindowTopSpacerPx => FileWindow.Peek().TopSpacerPx;
    public double WindowBottomSpacerPx => FileWindow.Peek().BottomSpacerPx;
    public double FileScrollOffsetY => _fileScrollController.OffsetY;
    public double FileScrollViewportWidth => _fileScrollController.ViewportSize.Width;
    public double FileScrollViewportHeight => _fileScrollController.ViewportSize.Height;

    int CurrentRowCount()
    {
        var search = Search.Peek();
        if (search?.Outcome is { } outcome) return outcome.Hits.Count;
        return Listing.Peek().Entries.Count;
    }

    FileViewportMetrics EffectiveFileViewport()
    {
        var viewport = FileViewport.Peek();
        return viewport.IsValid ? viewport : FileViewportMetrics.Default;
    }

    /// <summary>Pure snapshot of the window that should be rendered for the current view/filter/density at a given scroll offset.</summary>
    public FileWindowState ComputeFileWindowSnapshot(int totalRows, double offsetY)
    {
        var mode = ViewMode.Peek();
        if (IsLibraryView && mode == Awaf.App.ViewMode.Columns) mode = Awaf.App.ViewMode.Details;
        bool compact = string.Equals(Density.Peek(), "compact", StringComparison.OrdinalIgnoreCase);
        bool solid = SolidMode.Peek();
        var viewport = EffectiveFileViewport();
        if (mode == Awaf.App.ViewMode.Details)
        {
            var layout = VirtualWindowMath.Compute(
                totalRows,
                offsetY,
                viewport.Height,
                columns: 1,
                rowStride: VirtualWindowMath.DetailsStride(compact, solid),
                itemHeight: VirtualWindowMath.DetailsHeight(compact, solid),
                verticalGap: 0,
                paddingTop: VirtualWindowMath.DetailsTopPadding(compact, solid),
                virtualize: true);
            return ToFileWindowState(layout);
        }
        if (mode == Awaf.App.ViewMode.List)
        {
            int columns = VirtualWindowMath.ListColumnsFor(viewport.Width, compact);
            var layout = VirtualWindowMath.Compute(
                totalRows,
                offsetY,
                viewport.Height,
                columns,
                rowStride: VirtualWindowMath.ListStride(compact),
                itemHeight: VirtualWindowMath.ListHeight(compact),
                verticalGap: VirtualWindowMath.ListGapVertical(compact),
                paddingTop: VirtualWindowMath.ListTopPadding(compact),
                virtualize: true);
            return ToFileWindowState(layout);
        }
        if (mode == Awaf.App.ViewMode.Icons)
        {
            int columns = VirtualWindowMath.IconColumnsFor(viewport.Width, compact);
            var layout = VirtualWindowMath.Compute(
                totalRows,
                offsetY,
                viewport.Height,
                columns,
                rowStride: VirtualWindowMath.IconStride(compact),
                itemHeight: VirtualWindowMath.IconHeight(compact),
                verticalGap: VirtualWindowMath.IconGapVertical(compact),
                paddingTop: VirtualWindowMath.IconTopPadding(compact),
                virtualize: true);
            return ToFileWindowState(layout);
        }
        if (mode == Awaf.App.ViewMode.Photos)
        {
            int columns = VirtualWindowMath.PhotoColumnsFor(viewport.Width, compact);
            var layout = VirtualWindowMath.Compute(
                totalRows,
                offsetY,
                viewport.Height,
                columns,
                rowStride: VirtualWindowMath.PhotoStride(compact),
                itemHeight: VirtualWindowMath.PhotoHeight(compact),
                verticalGap: VirtualWindowMath.PhotoGapVertical(compact),
                paddingTop: VirtualWindowMath.PhotoTopPadding(compact),
                virtualize: true);
            return ToFileWindowState(layout);
        }
        return new FileWindowState(0, 0, Math.Max(0, totalRows), 1, 0, 0,
            VirtualWindowMath.DetailsStride(compact, solid), viewport.Height, false);
    }

    static FileWindowState ToFileWindowState(FileWindowLayout layout) => new(
        layout.Start,
        layout.Count,
        layout.Total,
        layout.Columns,
        layout.TopSpacerPx,
        layout.BottomSpacerPx,
        layout.RowStride,
        layout.ViewportHeight,
        layout.Virtualized);

    /// <summary>Recomputes the rendered window for the current rows at an optional scroll offset without touching the controller.</summary>
    public void RefreshFileScrollWindow(double? offsetY = null)
    {
        if (_disposed) return;
        double offset = offsetY ?? _fileScrollController.OffsetY;
        var state = ComputeFileWindowSnapshot(CurrentRowCount(), offset);
        _fileWindowOffsetY = offset;
        if (state != FileWindow.Peek()) FileWindow.Value = state;
    }

    /// <summary>Resets (or re-clamps) the file list window, optionally jumping the scroll container back to the top.</summary>
    public void ResetFileScrollWindow(bool resetScroll = true)
    {
        if (resetScroll)
        {
            try
            {
                if (_fileScrollController.OffsetX != 0 || _fileScrollController.OffsetY != 0)
                    _fileScrollController.JumpTo(0, 0);
            }
            catch
            {
                // A controller not yet attached to a live element can ignore the jump safely.
            }
            _fileWindowOffsetY = 0;
            RefreshFileScrollWindow(0);
            ResetColumnScrollWindows(resetScroll: true);
            return;
        }
        RefreshFileScrollWindow(_fileScrollController.OffsetY);
        ResetColumnScrollWindows(resetScroll: false);
    }

    /// <summary>Scroll event handler for the Details/List scroll container; updates the window only when it actually changes.</summary>
    public void HandleFileScroll(double offsetY)
    {
        if (_disposed) return;
        // A user/wheel scroll while dragging entries invalidates the stale row hover (the pointer has not moved,
        // so the row under it changed). Auto-scroll steps from UpdateDragPointer re-hit-test right afterwards.
        if (_entryDrag is { HoverKind: EntryDragHover.Row } &&
            Math.Abs(offsetY - _fileWindowOffsetY) > 0.01 && !_dragAutoScrolling &&
            (double.IsNaN(_dragAutoScrollOffsetY) || Math.Abs(offsetY - _dragAutoScrollOffsetY) > 0.5))
        {
            ApplyEntryDragTarget(EntryDragHover.None, null, false, -1, -1, _entryDrag.Copy ? KeyModifiers.Control : KeyModifiers.None);
        }
        _dragAutoScrollOffsetY = double.NaN;
        RefreshFileScrollWindow(offsetY);
    }

    /// <summary>
    /// Deterministic test/diagnostic seam: jumps the file list scroll controller to a vertical offset
    /// (clamped to the current scroll range) and refreshes the window immediately.
    /// </summary>
    public void ScrollFileTo(double offsetY)
    {
        if (_disposed) return;
        var controller = _fileScrollController;
        double max = Math.Max(0, controller.MaxOffset.Y);
        double target = max > 0 ? Math.Clamp(offsetY, 0, max) : Math.Max(0, offsetY);
        controller.JumpTo(0, target);
        RefreshFileScrollWindow(controller.OffsetY);
    }

    /// <summary>Updates the window bounds after layout/viewport changes measured by the scroll controller.</summary>
    public void SyncFileViewportFromController()
    {
        if (_disposed) return;
        var controller = _fileScrollController;
        double width = controller.ViewportSize.Width;
        double height = controller.ViewportSize.Height;
        if (width <= 0.5 || height <= 0.5) return;
        var current = FileViewport.Peek();
        bool viewportChanged = Math.Abs(current.Width - width) > 0.5 || Math.Abs(current.Height - height) > 0.5;
        if (viewportChanged) FileViewport.Value = new FileViewportMetrics(width, height);
        double offset = controller.OffsetY;
        if (viewportChanged || Math.Abs(offset - _fileWindowOffsetY) > 0.01 || FileWindow.Peek().Total != CurrentRowCount())
            RefreshFileScrollWindow(offset);
    }

    void HookRootLayout(UIRoot root)
    {
        if (ReferenceEquals(_layoutHookedRoot, root)) return;
        if (_layoutHookedRoot is not null) _layoutHookedRoot.LayoutCompleted -= OnRootLayoutCompleted;
        _layoutHookedRoot = root;
        root.LayoutCompleted += OnRootLayoutCompleted;
    }

    void UnhookRootLayout()
    {
        if (_layoutHookedRoot is null) return;
        _layoutHookedRoot.LayoutCompleted -= OnRootLayoutCompleted;
        _layoutHookedRoot = null;
    }

    void OnRootLayoutCompleted(UIRoot root)
    {
        if (_disposed) return;
        // Desktop lifetime only: retry the external WM_DROPFILES bridge once the native window handle exists.
        if (_windowDropTarget is null && _window is not null) EnsureExternalDropBridge();
        SyncColumnViewportsFromControllers();
        if (_fileScrollController.Element is null) return;
        SyncFileViewportFromController();
    }

    /// <summary>Scrolls the file list (Details/List) so the row at the full-list index is inside the visible viewport/window.</summary>
    internal void EnsureFileRowVisible(int index, int? totalRows = null)
    {
        if (_disposed || index < 0) return;
        var mode = ViewMode.Peek();
        if (IsLibraryView && mode == Awaf.App.ViewMode.Columns) mode = Awaf.App.ViewMode.Details;
        if (mode == Awaf.App.ViewMode.Columns)
        {
            EnsureColumnRowVisible(0, index, totalRows ?? CurrentRowCount());
            return;
        }
        if (mode is not (Awaf.App.ViewMode.Details or Awaf.App.ViewMode.List or Awaf.App.ViewMode.Icons or Awaf.App.ViewMode.Photos)) return;
        int total = totalRows ?? CurrentRowCount();
        if (total <= 0) return;
        index = Math.Clamp(index, 0, total - 1);

        bool compact = string.Equals(Density.Peek(), "compact", StringComparison.OrdinalIgnoreCase);
        var viewport = EffectiveFileViewport();
        var controller = _fileScrollController;
        double viewportHeight = controller.ViewportSize.Height > 0.5 ? controller.ViewportSize.Height : viewport.Height;
        if (viewportHeight <= 0.5) viewportHeight = FileViewportMetrics.Default.Height;

        int columns;
        double stride;
        double height;
        double paddingTop;
        switch (mode)
        {
            case Awaf.App.ViewMode.List:
                columns = VirtualWindowMath.ListColumnsFor(viewport.Width, compact);
                stride = VirtualWindowMath.ListStride(compact);
                height = VirtualWindowMath.ListHeight(compact);
                paddingTop = VirtualWindowMath.ListTopPadding(compact);
                break;
            case Awaf.App.ViewMode.Icons:
                columns = VirtualWindowMath.IconColumnsFor(viewport.Width, compact);
                stride = VirtualWindowMath.IconStride(compact);
                height = VirtualWindowMath.IconHeight(compact);
                paddingTop = VirtualWindowMath.IconTopPadding(compact);
                break;
            case Awaf.App.ViewMode.Photos:
                columns = VirtualWindowMath.PhotoColumnsFor(viewport.Width, compact);
                stride = VirtualWindowMath.PhotoStride(compact);
                height = VirtualWindowMath.PhotoHeight(compact);
                paddingTop = VirtualWindowMath.PhotoTopPadding(compact);
                break;
            default:
                columns = 1;
                stride = VirtualWindowMath.DetailsStride(compact);
                height = VirtualWindowMath.DetailsHeight(compact);
                paddingTop = VirtualWindowMath.DetailsTopPadding(compact);
                break;
        }

        int line = index / columns;
        double rowTop = paddingTop + line * stride;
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
            controller.JumpTo(0, target);
            RefreshFileScrollWindow(controller.OffsetY);
        }
        else
        {
            RefreshFileScrollWindow(offset);
        }
    }
}
