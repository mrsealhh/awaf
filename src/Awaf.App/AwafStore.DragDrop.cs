using System.Globalization;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Why a folder row is (or is not) a valid drop target for an internal entry drag.</summary>
public enum EntryDropBlock
{
    None,
    NoTarget,
    NotFolder,
    ReadOnlyView,
    MissingTarget,
    MissingSource,
    InvalidSource,
    SelfOrDescendant,
    SameFolderNoop,
}

/// <summary>Kind of valid drop target currently under the pointer for an internal entry drag.</summary>
public enum DragTargetKind
{
    None,
    FolderRow,
    Breadcrumb,
    SidebarTab,
    Background,
    DropPath,
}

/// <summary>
/// Internal drag &amp; drop productization (v0.9, expanded in v0.10): dragging selected file rows onto folder rows,
/// breadcrumb ancestor segments, sidebar tabs (that tab's real folder) or the blank file-area background
/// (move by default, Ctrl = copy) through the existing operation queue/undo stack, plus sidebar tab reorder.
/// Pointer events are wired by the root view; all state is observable for tests through the public properties below.
/// Virtual locations (home / library / archive / recycle) are never valid drop targets.
/// </summary>
public sealed partial class AwafStore
{
    /// <summary>Pointer travel (px) required before a pressed selected row turns into an entry drag.</summary>
    public const double EntryDragThresholdPx = 6.0;
    /// <summary>Pointer travel (px) required before a pressed sidebar tab turns into a tab reorder drag.</summary>
    public const double TabDragThresholdPx = 5.0;
    /// <summary>Distance (px) from the file list top/bottom edge where an entry drag auto-scrolls.</summary>
    public const double DragAutoScrollEdgePx = 44.0;
    /// <summary>Maximum scroll step (px) applied per pointer-move auto-scroll tick.</summary>
    public const double DragAutoScrollMaxStepPx = 72.0;

    enum EntryDragHover { None, Row, Crumb, Tab, Background, Path }

    sealed class PendingEntryDrag(FileEntry entry, Point start, long pointerId, PaneSide pane = PaneSide.Primary)
    {
        public FileEntry Entry { get; } = entry;
        public Point Start { get; } = start;
        public long PointerId { get; } = pointerId;
        public PaneSide Pane { get; } = pane;
    }

    sealed class EntryDragSession
    {
        public required FileEntry Anchor { get; init; }
        public required Point Start { get; init; }
        public required IReadOnlyList<FileEntry> Entries { get; init; }
        public required HashSet<string> PathSet { get; init; }
        public PaneSide SourcePane { get; init; } = PaneSide.Primary;
        public long PointerId { get; init; }
        public bool Copy { get; set; }
        public bool Shortcut { get; set; }
        public string? HoverPath { get; set; }
        public bool HoverIsFolder { get; set; }
        public string? HoverDropPath { get; set; }
        public EntryDragHover HoverKind { get; set; } = EntryDragHover.None;
        public PaneSide HoverBackgroundPane { get; set; } = PaneSide.Primary;
        public int HoverCrumbIndex { get; set; } = -1;
        public int HoverTabIndex { get; set; } = -1;
        public DragTargetKind TargetKind { get; set; } = DragTargetKind.None;
        public string? TargetPath { get; set; }
        public int TargetTabIndex { get; set; } = -1;
        public int TargetCrumbIndex { get; set; } = -1;
        public EntryDropBlock Block { get; set; } = EntryDropBlock.NoTarget;
        public string Hint { get; set; } = "";
        public bool HasHover => HoverKind != EntryDragHover.None;
    }

    sealed class PendingTabDrag(int index, Point start, long pointerId)
    {
        public int Index { get; } = index;
        public Point Start { get; } = start;
        public long PointerId { get; } = pointerId;
    }

    sealed class TabDragSession
    {
        public required WorkspaceTab Tab { get; init; }
        public required WorkspaceTab[] OriginalOrder { get; init; }
        public required int OriginalActive { get; init; }
        public required Point Start { get; init; }
        public long PointerId { get; init; }
        public (int Index, double CenterY)[] SlotCenters { get; set; } = [];
        public double SlotMinX { get; set; }
        public double SlotMaxX { get; set; }
        public bool Outside { get; set; }
        public string Title { get; init; } = "";
    }

    sealed record DropCheck(bool Allowed, string? TargetPath, EntryDropBlock Block, string Message, string[]? Sources);

    PendingEntryDrag? _pendingEntryDrag;
    EntryDragSession? _entryDrag;
    PendingTabDrag? _pendingTabDrag;
    TabDragSession? _tabDrag;
    long _capturedPointerId;
    bool _suppressClickAfterDrag;
    bool _dragAutoScrolling;
    double _dragAutoScrollOffsetY = double.NaN;
    // Inactive tabs that received an entry drop: the selection to apply after their listing reloads on switch.
    readonly Dictionary<WorkspaceTab, string?> _pendingTabSelect = new(ReferenceEqualityComparer.Instance);

    /// <summary>Pointer position of the active drag; only the fixed drag overlay reads this on every move.</summary>
    public State<Point> DragPointer { get; } = new(default(Point));
    /// <summary>Bumped when drag structure, hover/target or modifiers change (not on every pointer move).</summary>
    public State<int> DragVersion { get; } = new(0);

    // ---- Entry drag state ------------------------------------------------------------------------------

    public bool IsDraggingEntries => _entryDrag is not null;
    public bool IsDraggingTabs => _tabDrag is not null;
    public bool IsDragging => _entryDrag is not null || _tabDrag is not null;
    public bool HasPendingDrag => _pendingEntryDrag is not null || _pendingTabDrag is not null;
    public IReadOnlyList<FileEntry> DragEntries => _entryDrag?.Entries ?? [];
    public bool DragCopy => _entryDrag?.Copy ?? false;
    /// <summary>True while Alt is held for the active entry drag (drop creates Windows .lnk shortcuts).</summary>
    public bool DragShortcut => _entryDrag?.Shortcut ?? false;
    /// <summary>Valid folder row currently under the pointer, or null.</summary>
    public string? DragTargetPath => _entryDrag?.TargetPath;
    /// <summary>Row under the pointer while dragging (valid folder row, invalid folder row or file row), or null.</summary>
    public string? DragHoverPath => _entryDrag?.HoverKind == EntryDragHover.Row ? _entryDrag.HoverPath : null;
    /// <summary>Generic drop zone (sidebar drive/favorite, home card, column pane) under the pointer, or null.</summary>
    public string? DragHoverDropPath => _entryDrag?.HoverKind == EntryDragHover.Path ? _entryDrag.HoverDropPath : null;
    /// <summary>Kind of the valid drop target under the pointer, or None.</summary>
    public DragTargetKind DragTargetKind => _entryDrag?.TargetKind ?? DragTargetKind.None;
    /// <summary>Target sidebar tab index when <see cref="DragTargetKind"/> is SidebarTab; otherwise -1.</summary>
    public int DragTargetTabIndex => _entryDrag?.TargetKind == DragTargetKind.SidebarTab ? _entryDrag.TargetTabIndex : -1;
    /// <summary>Target breadcrumb segment index when <see cref="DragTargetKind"/> is Breadcrumb; otherwise -1.</summary>
    public int DragTargetCrumbIndex => _entryDrag?.TargetKind == DragTargetKind.Breadcrumb ? _entryDrag.TargetCrumbIndex : -1;
    /// <summary>Breadcrumb segment currently hovered (valid or invalid) during an entry drag, or -1.</summary>
    public int DragHoverCrumbIndex => _entryDrag?.HoverKind == EntryDragHover.Crumb ? _entryDrag.HoverCrumbIndex : -1;
    /// <summary>Sidebar tab currently hovered (valid or invalid) during an entry drag, or -1.</summary>
    public int DragHoverTabIndex => _entryDrag?.HoverKind == EntryDragHover.Tab ? _entryDrag.HoverTabIndex : -1;
    /// <summary>True while the blank file-area background is hovered by an entry drag.</summary>
    public bool DragHoverBackground => _entryDrag?.HoverKind == EntryDragHover.Background;
    /// <summary>True when the pointer is over a hover element that cannot accept the current drop (row / crumb / tab / background).</summary>
    public bool DragHoverInvalid => _entryDrag is { TargetKind: DragTargetKind.None, HasHover: true };
    public EntryDropBlock DragBlock => _entryDrag?.Block ?? EntryDropBlock.NoTarget;
    public bool DragTargetValid => _entryDrag?.TargetPath is not null;
    public string DragHint => _entryDrag?.Hint ?? (_tabDrag is not null ? Awaf.Core.Loc.T("松开以调整标签页顺序") : "");
    /// <summary>Number of auto-scroll steps performed during the current/last entry drag (diagnostic + tests).</summary>
    public int DragAutoScrollCount { get; private set; }

    /// <summary>Current index of the tab being dragged, or -1.</summary>
    public int TabDragIndex => _tabDrag is null ? -1 : _tabs.IndexOf(_tabDrag.Tab);
    public string TabDragTitle => _tabDrag?.Title ?? "";

    /// <summary>Extra class names applied to a file row element for the current drag (source / valid target / invalid target).</summary>
    public string RowDragClass(string path)
    {
        var drag = _entryDrag;
        if (drag is null) return "";
        string cls = "";
        if (drag.PathSet.Contains(path)) cls += " is-drag-source";
        if (drag.TargetPath is not null && string.Equals(drag.TargetPath, path, StringComparison.OrdinalIgnoreCase))
            cls += " is-drop-target";
        else if (drag.HoverPath is not null && string.Equals(drag.HoverPath, path, StringComparison.OrdinalIgnoreCase))
            cls += " is-drop-invalid";
        return cls;
    }

    /// <summary>Extra class names for a real breadcrumb segment element during an entry drag (valid target / invalid hover).</summary>
    public string CrumbDropClass(int index)
    {
        var drag = _entryDrag;
        if (drag is null) return "";
        if (drag.TargetKind == DragTargetKind.Breadcrumb && drag.TargetCrumbIndex == index) return " is-drop-target";
        if (drag.HoverKind == EntryDragHover.Crumb && drag.HoverCrumbIndex == index) return " is-drop-invalid";
        return "";
    }

    /// <summary>Extra class names for a sidebar tab row while an entry drag hovers it (valid target / invalid hover).</summary>
    public string TabDropClass(int tabIndex)
    {
        var drag = _entryDrag;
        if (drag is null) return "";
        if (drag.TargetKind == DragTargetKind.SidebarTab && drag.TargetTabIndex == tabIndex) return " is-drop-target";
        if (drag.HoverKind == EntryDragHover.Tab && drag.HoverTabIndex == tabIndex) return " is-drop-invalid";
        return "";
    }

    /// <summary>Extra class names for a generic drop zone (drive/place/home card/column pane) during an entry drag.</summary>
    public string DropZoneClass(string path)
    {
        var drag = _entryDrag;
        if (drag is null || string.IsNullOrEmpty(path)) return "";
        if (drag.TargetKind == DragTargetKind.DropPath && SameNormalizedPath(drag.TargetPath ?? "", path)) return " is-drop-target";
        if (drag.HoverKind == EntryDragHover.Path && SameNormalizedPath(drag.HoverDropPath ?? "", path)) return " is-drop-invalid";
        return "";
    }

    /// <summary>Extra class names for the file-area background while an entry drag hovers blank space.</summary>
    public string BackgroundDropClass => BackgroundDropClassFor(PaneSide.Primary);

    /// <summary>True while a click synthesized at the end of a drag must be swallowed (row click / tab click consume it).</summary>
    public bool ConsumeDragClickSuppression()
    {
        if (!_suppressClickAfterDrag) return false;
        _suppressClickAfterDrag = false;
        return true;
    }

    /// <summary>Called from the root pointer-down capture phase: clears stale click suppression and any stale drag session.</summary>
    public void NotePointerDownCapture()
    {
        if (_disposed) return;
        _suppressClickAfterDrag = false;
        CancelMarqueeForPointerDown();
        _pendingEntryDrag = null;
        _pendingTabDrag = null;
        if (_entryDrag is not null || _tabDrag is not null) CancelDragInternal(suppressClick: false);
    }

    /// <summary>True when the pointer-down target is (or is inside) a button/input so row press must not arm a drag.</summary>
    public static bool IsInteractivePointerTarget(Element? target)
    {
        for (var cur = target; cur is not null; cur = cur.Parent)
        {
            string tag = cur.Tag ?? "";
            if (tag.Equals("button", StringComparison.OrdinalIgnoreCase) ||
                tag.Equals("input", StringComparison.OrdinalIgnoreCase) ||
                tag.Equals("textarea", StringComparison.OrdinalIgnoreCase) ||
                tag.Equals("select", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // ---- Pointer entry points (root view wires these) --------------------------------------------------

    /// <summary>Selects a row for a drag without changing the Columns view panes (used before <see cref="ArmEntryDrag"/>).</summary>
    public void SelectForDrag(FileEntry entry)
    {
        if (_disposed || string.IsNullOrEmpty(entry.Path)) return;
        if (_selected.Count == 1 && _selected.Contains(entry.Path)) return;
        _selected.Clear();
        _selected.Add(entry.Path);
        _selectionAnchor = entry.Path;
        _selectionAnchorIndex = IndexOfRow(CurrentRows, entry.Path);
        _selectionCursorIndex = _selectionAnchorIndex;
        SelectionVersion.Value++;
        RefreshPreviewForSelection();
        if (QuickLookOpen.Peek())
        {
            var selected = SelectedEntries();
            if (selected.Count == 1) _ = LoadQuickAsync(selected[0].Path);
            else CloseQuickLook();
        }
    }

    /// <summary>Arms an entry drag on pointer-down of an already-selected row; movement beyond the threshold starts it.</summary>
    public void ArmEntryDrag(FileEntry entry, Point start, long pointerId = 0) =>
        ArmPaneEntryDrag(PaneSide.Primary, entry, start, pointerId);

    /// <summary>Arms an entry drag from the secondary pane selection.</summary>
    public void ArmSecondaryEntryDrag(FileEntry entry, Point start, long pointerId = 0) =>
        ArmPaneEntryDrag(PaneSide.Secondary, entry, start, pointerId);

    void ArmPaneEntryDrag(PaneSide pane, FileEntry entry, Point start, long pointerId)
    {
        if (_disposed) return;
        _pendingEntryDrag = null;
        if (pane == PaneSide.Primary && (IsArchiveView || IsLibraryView)) return;
        if (pane == PaneSide.Secondary && !DualPaneEnabled.Peek()) return;
        if (!IsPaneSelected(pane, entry.Path)) return;
        if (_entryDrag is not null || _tabDrag is not null) CancelDragInternal(suppressClick: false);
        _pendingEntryDrag = new PendingEntryDrag(entry, start, pointerId, pane);
    }

    bool IsPaneSelected(PaneSide pane, string path) =>
        pane == PaneSide.Secondary ? _secondarySelected.Contains(path) : _selected.Contains(path);

    IReadOnlyList<FileEntry> SelectedEntriesForPane(PaneSide pane) =>
        pane == PaneSide.Secondary ? SecondarySelectedEntries() : SelectedEntries();

    /// <summary>Starts dragging the current selection immediately (used after the movement threshold and by tests).</summary>
    public bool BeginEntryDrag(FileEntry entry, Point start, KeyModifiers modifiers = KeyModifiers.None) =>
        BeginEntryDragCore(entry, start, modifiers, 0, PaneSide.Primary);

    /// <summary>Starts dragging the current secondary-pane selection immediately.</summary>
    public bool BeginSecondaryEntryDrag(FileEntry entry, Point start, KeyModifiers modifiers = KeyModifiers.None) =>
        BeginEntryDragCore(entry, start, modifiers, 0, PaneSide.Secondary);

    bool BeginEntryDragCore(FileEntry entry, Point start, KeyModifiers modifiers, long pointerId, PaneSide sourcePane = PaneSide.Primary)
    {
        if (_disposed) return false;
        if (sourcePane == PaneSide.Primary && (IsArchiveView || IsLibraryView)) return false;
        if (sourcePane == PaneSide.Secondary && !DualPaneEnabled.Peek()) return false;
        _pendingEntryDrag = null;
        if (!IsPaneSelected(sourcePane, entry.Path)) return false;
        var entries = SelectedEntriesForPane(sourcePane);
        if (entries.Count == 0) return false;
        if (_tabDrag is not null) CancelDragInternal(suppressClick: false);
        _pendingTabDrag = null;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in entries) set.Add(item.Path);
        bool shortcut = (modifiers & KeyModifiers.Alt) != 0;
        bool copy = !shortcut && (modifiers & KeyModifiers.Control) != 0;
        var session = new EntryDragSession
        {
            Anchor = entry,
            Start = start,
            Entries = entries,
            PathSet = set,
            SourcePane = sourcePane,
            PointerId = pointerId,
            Copy = copy,
            Shortcut = shortcut,
        };
        session.Hint = EntryIdleHint(copy, shortcut);
        _entryDrag = session;
        DragAutoScrollCount = 0;
        _dragAutoScrollOffsetY = double.NaN;
        DragPointer.Value = start;
        if (pointerId != 0) CapturePointer(pointerId);
        CloseContextMenu();
        if (TabMenu.Peek() is not null) TabMenu.Value = null;
        DragVersion.Value++;
        return true;
    }

    /// <summary>
    /// Updates pointer coordinates and modifiers for the active drag. During an entry drag the drop target under the
    /// pointer is resolved from the live UI tree (hit test + <c>data-row-path</c> / <c>data-crumb-index</c> /
    /// <c>data-drop-tab-index</c> / <c>data-drop-background</c> attributes); when no UI is attached use the
    /// DOM-independent <c>UpdateEntryDrag*</c> methods instead. Near the top/bottom edge of a Details/List file
    /// list the view auto-scrolls one bounded step so far-away rows can be reached without dropping the drag.
    /// </summary>
    public bool UpdateDragPointer(Point position, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed) return false;
        if (_entryDrag is not null)
        {
            DragPointer.Value = position;
            AutoScrollForDrag(position);
            var hit = HitTestDropTarget(position);
            return ApplyEntryDragTarget(hit.Hover, hit.RowPath, hit.IsFolder, hit.Index, hit.Index, modifiers, hit.DropPath, hit.Pane);
        }
        if (_tabDrag is not null)
        {
            DragPointer.Value = position;
            return UpdateTabDragGeometry(position);
        }
        return false;
    }

    /// <summary>DOM-independent target resolution for an active entry drag over a file/folder row; null clears the hover (no target).</summary>
    public bool UpdateEntryDragTarget(string? hoverRowPath, bool hoverIsFolder, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed) return false;
        if (string.IsNullOrEmpty(hoverRowPath))
            return ApplyEntryDragTarget(EntryDragHover.None, null, false, -1, -1, modifiers);
        return ApplyEntryDragTarget(EntryDragHover.Row, hoverRowPath, hoverIsFolder, -1, -1, modifiers);
    }

    /// <summary>DOM-independent target resolution for an active entry drag hovering a real breadcrumb segment of the current path.</summary>
    public bool UpdateEntryDragCrumb(int crumbIndex, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed) return false;
        return ApplyEntryDragTarget(EntryDragHover.Crumb, null, false, crumbIndex, -1, modifiers);
    }

    /// <summary>DOM-independent target resolution for an active entry drag hovering a sidebar tab (that tab's real folder).</summary>
    public bool UpdateEntryDragTab(int tabIndex, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed) return false;
        return ApplyEntryDragTarget(EntryDragHover.Tab, null, false, -1, tabIndex, modifiers);
    }

    /// <summary>DOM-independent target resolution for an active entry drag hovering the blank file-area background (current real folder).</summary>
    public bool UpdateEntryDragBackground(KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed) return false;
        return ApplyEntryDragTarget(EntryDragHover.Background, null, false, -1, -1, modifiers, null, PaneSide.Primary);
    }

    /// <summary>DOM-independent target resolution for an active entry drag hovering the secondary pane's blank background.</summary>
    public bool UpdateEntryDragSecondaryBackground(KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed) return false;
        return ApplyEntryDragTarget(EntryDragHover.Background, null, false, -1, -1, modifiers, null, PaneSide.Secondary);
    }

    /// <summary>DOM-independent target resolution for an active entry drag hovering a real folder drop zone (sidebar place/drive, home card, column pane).</summary>
    public bool UpdateEntryDragPath(string? targetPath, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed) return false;
        if (string.IsNullOrEmpty(targetPath))
            return ApplyEntryDragTarget(EntryDragHover.None, null, false, -1, -1, modifiers);
        return ApplyEntryDragTarget(EntryDragHover.Path, null, false, -1, -1, modifiers, targetPath);
    }

    bool ApplyEntryDragTarget(EntryDragHover hoverKind, string? rowPath, bool rowIsFolder, int crumbIndex, int tabIndex, KeyModifiers modifiers, string? dropPath = null, PaneSide backgroundPane = PaneSide.Primary)
    {
        var drag = _entryDrag;
        if (drag is null) return false;
        // Out-of-range breadcrumb/tab indices are not hovers at all (UI only tags existing elements).
        if (hoverKind == EntryDragHover.Crumb && (crumbIndex < 0 || crumbIndex >= PathUtil.SplitSegments(ActiveTabModel.Location).Count))
        {
            hoverKind = EntryDragHover.None;
            crumbIndex = -1;
        }
        if (hoverKind == EntryDragHover.Tab && (tabIndex < 0 || tabIndex >= _tabs.Count))
        {
            hoverKind = EntryDragHover.None;
            tabIndex = -1;
        }
        bool shortcut = (modifiers & KeyModifiers.Alt) != 0;
        bool copy = !shortcut && (modifiers & KeyModifiers.Control) != 0;
        string? hover = hoverKind == EntryDragHover.Row && !string.IsNullOrEmpty(rowPath) ? rowPath : null;
        bool hoverFolder = hover is not null && rowIsFolder;
        int hoverCrumb = hoverKind == EntryDragHover.Crumb ? crumbIndex : -1;
        int hoverTab = hoverKind == EntryDragHover.Tab ? tabIndex : -1;
        string? hoverDrop = hoverKind == EntryDragHover.Path && !string.IsNullOrWhiteSpace(dropPath) ? dropPath : null;
        if (drag.HoverKind == hoverKind && drag.Copy == copy && drag.Shortcut == shortcut &&
            string.Equals(drag.HoverPath, hover, StringComparison.OrdinalIgnoreCase) &&
            drag.HoverIsFolder == hoverFolder && drag.HoverCrumbIndex == hoverCrumb && drag.HoverTabIndex == hoverTab &&
            drag.HoverBackgroundPane == (hoverKind == EntryDragHover.Background ? backgroundPane : PaneSide.Primary) &&
            string.Equals(drag.HoverDropPath, hoverDrop, StringComparison.OrdinalIgnoreCase))
            return drag.TargetPath is not null;

        DropCheck check;
        DragTargetKind kind = DragTargetKind.None;
        string? targetPath = null;
        int targetTab = -1;
        int targetCrumb = -1;
        switch (hoverKind)
        {
            case EntryDragHover.Row:
                if (hover is null)
                    check = new DropCheck(false, null, EntryDropBlock.NoTarget, EntryIdleHint(copy, shortcut), null);
                else if (!hoverFolder)
                    check = new DropCheck(false, null, EntryDropBlock.NotFolder, Awaf.Core.Loc.T("只能拖放到文件夹上"), null);
                else if (IsArchiveView)
                    check = new DropCheck(false, null, EntryDropBlock.ReadOnlyView, Awaf.Core.Loc.T("归档视图只读，无法拖放；请退出归档后再操作。"), null);
                else if (IsLibraryView)
                    check = new DropCheck(false, null, EntryDropBlock.ReadOnlyView, Awaf.Core.Loc.T("聚合视图只读，请打开目标来源文件夹后再拖放。"), null);
                else
                {
                    check = ValidateDropTarget(drag.Entries, hover, copy, shortcut);
                    if (check.Allowed) { kind = DragTargetKind.FolderRow; targetPath = check.TargetPath; }
                }
                break;
            case EntryDragHover.Crumb:
                if (IsHome || IsLibraryView || IsArchiveView || IsRecycleView)
                {
                    check = new DropCheck(false, null, EntryDropBlock.ReadOnlyView, Awaf.Core.Loc.T("当前视图是虚拟位置，无法拖放到面包屑。"), null);
                    break;
                }
                var crumbs = PathUtil.SplitSegments(ActiveTabModel.Location);
                if (hoverCrumb < 0 || hoverCrumb >= crumbs.Count)
                {
                    check = new DropCheck(false, null, EntryDropBlock.NoTarget, EntryIdleHint(copy, shortcut), null);
                    break;
                }
                check = ValidateDropTarget(drag.Entries, crumbs[hoverCrumb].Path, copy, shortcut);
                if (check.Allowed) { kind = DragTargetKind.Breadcrumb; targetPath = check.TargetPath; targetCrumb = hoverCrumb; }
                break;
            case EntryDragHover.Tab:
                if (hoverTab < 0 || hoverTab >= _tabs.Count)
                {
                    check = new DropCheck(false, null, EntryDropBlock.NoTarget, EntryIdleHint(copy, shortcut), null);
                    break;
                }
                var tab = _tabs[hoverTab];
                if (IsVirtualLocation(tab.Location))
                {
                    check = new DropCheck(false, null, EntryDropBlock.ReadOnlyView, Awaf.Core.Loc.T($"标签页“{tab.Title}”是虚拟位置，无法作为拖放目标。"), null);
                    break;
                }
                check = ValidateDropTarget(drag.Entries, tab.Location, copy, shortcut);
                if (check.Allowed)
                {
                    kind = DragTargetKind.SidebarTab;
                    targetPath = check.TargetPath;
                    targetTab = hoverTab;
                    check = check with { Message = TabDropHint(tab, check, drag.Entries.Count, copy, shortcut) };
                }
                break;
            case EntryDragHover.Background:
                if (backgroundPane == PaneSide.Secondary)
                {
                    string secondaryFolder = SecondaryLocation;
                    if (string.IsNullOrWhiteSpace(secondaryFolder) || IsVirtualLocation(secondaryFolder) || !Directory.Exists(secondaryFolder))
                    {
                        check = new DropCheck(false, null, EntryDropBlock.ReadOnlyView, Awaf.Core.Loc.T("右侧窗格当前文件夹不可用，无法拖放到这里。"), null);
                        break;
                    }
                    check = ValidateDropTarget(drag.Entries, secondaryFolder, copy, shortcut);
                    if (check.Allowed) { kind = DragTargetKind.Background; targetPath = check.TargetPath; }
                    break;
                }
                if (IsHome || IsLibraryView || IsArchiveView || IsRecycleView || CurrentFolder.Length == 0)
                {
                    string message = IsArchiveView ? Awaf.Core.Loc.T("归档视图只读，无法拖放到这里。")
                        : IsLibraryView ? Awaf.Core.Loc.T("聚合视图只读，无法拖放到这里。")
                        : IsRecycleView ? Awaf.Core.Loc.T("回收站是虚拟位置，无法拖放到这里。")
                        : Awaf.Core.Loc.T("当前视图是虚拟位置，无法拖放到这里。");
                    check = new DropCheck(false, null, EntryDropBlock.ReadOnlyView, message, null);
                    break;
                }
                check = ValidateDropTarget(drag.Entries, CurrentFolder, copy, shortcut);
                if (check.Allowed) { kind = DragTargetKind.Background; targetPath = check.TargetPath; }
                break;
            case EntryDragHover.Path:
                if (hoverDrop is null)
                {
                    check = new DropCheck(false, null, EntryDropBlock.NoTarget, EntryIdleHint(copy, shortcut), null);
                    break;
                }
                check = ValidateDropTarget(drag.Entries, hoverDrop, copy, shortcut);
                if (check.Allowed) { kind = DragTargetKind.DropPath; targetPath = check.TargetPath; }
                break;
            default:
                check = new DropCheck(false, null, EntryDropBlock.NoTarget, EntryIdleHint(copy, shortcut), null);
                break;
        }

        bool changed = drag.Copy != copy ||
                       drag.Shortcut != shortcut ||
                       drag.HoverKind != hoverKind ||
                       drag.TargetKind != kind ||
                       !string.Equals(drag.TargetPath, targetPath, StringComparison.OrdinalIgnoreCase) ||
                       drag.TargetTabIndex != targetTab ||
                       drag.TargetCrumbIndex != targetCrumb ||
                       drag.Block != check.Block ||
                       drag.HoverBackgroundPane != (hoverKind == EntryDragHover.Background ? backgroundPane : PaneSide.Primary) ||
                       !string.Equals(drag.HoverPath, hover, StringComparison.OrdinalIgnoreCase) ||
                       drag.HoverIsFolder != hoverFolder ||
                       drag.HoverCrumbIndex != hoverCrumb ||
                       drag.HoverTabIndex != hoverTab ||
                       !string.Equals(drag.HoverDropPath, hoverDrop, StringComparison.OrdinalIgnoreCase) ||
                       !string.Equals(drag.Hint, check.Message, StringComparison.Ordinal);
        drag.Copy = copy;
        drag.Shortcut = shortcut;
        drag.HoverKind = hoverKind;
        drag.HoverPath = hover;
        drag.HoverIsFolder = hoverFolder;
        drag.HoverCrumbIndex = hoverCrumb;
        drag.HoverTabIndex = hoverTab;
        drag.HoverBackgroundPane = hoverKind == EntryDragHover.Background ? backgroundPane : PaneSide.Primary;
        drag.HoverDropPath = hoverDrop;
        drag.TargetKind = kind;
        drag.TargetPath = targetPath;
        drag.TargetTabIndex = targetTab;
        drag.TargetCrumbIndex = targetCrumb;
        drag.Block = check.Block;
        drag.Hint = check.Message;
        if (changed) DragVersion.Value++;
        return targetPath is not null;
    }

    static string TabDropHint(WorkspaceTab tab, DropCheck check, int entryCount, bool copy, bool shortcut = false)
    {
        string verb = shortcut ? Awaf.Core.Loc.T("创建快捷方式") : copy ? Awaf.Core.Loc.T("复制") : Awaf.Core.Loc.T("移动");
        int count = check.Sources?.Length ?? 0;
        string text = shortcut
            ? Awaf.Core.Loc.T($"松开以在标签页“{tab.Title}”中创建快捷方式 {count} 项")
            : Awaf.Core.Loc.T($"松开以{verb} {count} 项到标签页“{tab.Title}”");
        if (!shortcut && count < entryCount) text += Awaf.Core.Loc.T($"（{entryCount - count} 项已在该文件夹中）");
        return text;
    }

    /// <summary>Bounded auto-scroll step while an entry drag hovers the top/bottom edge of a virtualized Details/List/Icons/Photos file list.</summary>
    public bool AutoScrollForDrag(Point position)
    {
        if (_disposed || _entryDrag is null) return false;
        var mode = ViewMode.Peek();
        if (mode is not (Awaf.App.ViewMode.Details or Awaf.App.ViewMode.List or Awaf.App.ViewMode.Icons or Awaf.App.ViewMode.Photos)) return false;
        var controller = _fileScrollController;
        var element = controller.Element;
        if (element is null) return false;
        double max = Math.Max(0, controller.MaxOffset.Y);
        if (max <= 0.5) return false;
        var rect = element.BoundingRect;
        if (rect.Width <= 0.5 || rect.Height <= 0.5) return false;
        if (position.X < rect.X || position.X > rect.X + rect.Width) return false;
        if (position.Y < rect.Y || position.Y > rect.Y + rect.Height) return false;
        double edge = Math.Min(DragAutoScrollEdgePx, rect.Height * 0.25);
        if (edge <= 0.5) return false;
        double topDist = position.Y - rect.Y;
        double bottomDist = rect.Y + rect.Height - position.Y;
        double direction;
        if (topDist < edge) direction = -1;
        else if (bottomDist < edge) direction = 1;
        else return false;
        double closeness = direction < 0 ? 1 - Math.Max(0, topDist) / edge : 1 - Math.Max(0, bottomDist) / edge;
        double step = Math.Max(12, DragAutoScrollMaxStepPx * Math.Clamp(closeness, 0.25, 1));
        double current = controller.OffsetY;
        double target = Math.Clamp(current + direction * step, 0, max);
        if (Math.Abs(target - current) < 0.5) return false;
        _dragAutoScrolling = true;
        try { controller.JumpTo(0, target); }
        catch { return false; }
        finally { _dragAutoScrolling = false; }
        _dragAutoScrollOffsetY = controller.OffsetY;
        RefreshFileScrollWindow(controller.OffsetY);
        DragAutoScrollCount++;
        return true;
    }

    /// <summary>Pointer-up for the active drag: drops a valid target, explains an invalid hover, or cancels silently.</summary>
    public async Task<bool> CompleteDropAsync()
    {
        if (_disposed) return false;
        if (_tabDrag is not null) return CompleteTabDrag();
        _pendingEntryDrag = null;
        _pendingTabDrag = null;
        var drag = _entryDrag;
        if (drag is null) return false;
        string? target = drag.TargetPath;
        DragTargetKind targetKind = drag.TargetKind;
        int targetTab = drag.TargetTabIndex;
        bool hadHover = drag.HasHover;
        EntryDropBlock block = drag.Block;
        string hint = drag.Hint;
        bool copy = drag.Copy;
        bool shortcut = drag.Shortcut;
        var entries = drag.Entries;
        Point releasePoint = DragPointer.Peek();
        EndEntryDragSession(suppressClick: true);
        if (target is not null)
        {
            if (targetKind == DragTargetKind.SidebarTab)
                return await DropEntriesOnTabAsync(entries, targetTab, copy, shortcut).ConfigureAwait(true);
            return await DropEntriesOnFolderAsync(entries, target, copy, shortcut).ConfigureAwait(true);
        }
        // Real drags start OLE on pointer-move while the button is still held (TryStartExternalDragOutFromMove).
        // The release-time fallback is kept only for the starter test seam / synthetic pointer-up flows; starting
        // OLE after button release stalls cross-process targets such as Explorer/desktop.
        if (ExternalDragOutStarter is not null && TryStartExternalDragOut(entries, copy, releasePoint, shortcut)) return false;
        if (hadHover && hint.Length > 0)
        {
            NoticeKind kind = block is EntryDropBlock.NotFolder or EntryDropBlock.SameFolderNoop or EntryDropBlock.ReadOnlyView
                ? NoticeKind.Info
                : NoticeKind.Warning;
            Notify(hint, kind);
        }
        return false;
    }

    // ---- Drop execution (validated + queued + undoable) ------------------------------------------------

    /// <summary>
    /// Validates and executes dropping <paramref name="entries"/> into a real <paramref name="targetFolder"/>.
    /// Default is move; <paramref name="copy"/> true copies (existing names get the " - Copy" suffix, moves use "(2)").
    /// <paramref name="shortcut"/> true (Alt) creates Windows .lnk shortcuts instead (unique non-overwriting names).
    /// Self/descendant drops and same-folder moves are rejected with a notice before anything is queued.
    /// Read-only archive views are blocked; real paths coming from aggregate library rows are allowed.
    /// </summary>
    public async Task<bool> DropEntriesOnFolderAsync(IReadOnlyList<FileEntry> entries, string targetFolder, bool copy, bool shortcut = false)
    {
        if (_disposed) return false;
        if (IsArchiveView)
        {
            Notify(Awaf.Core.Loc.T("归档视图是只读虚拟位置，无法拖放文件；请退出归档后在真实文件夹中操作。"), NoticeKind.Info);
            return false;
        }
        var check = ValidateDropTarget(entries, targetFolder, copy, shortcut);
        if (!check.Allowed)
        {
            Notify(check.Message, NoticeKindForBlock(check.Block));
            return false;
        }
        return await ExecuteEntryDropAsync(entries, check, copy, targetTabIndex: -1, shortcut).ConfigureAwait(true);
    }

    /// <summary>
    /// Validates and executes dropping <paramref name="entries"/> into the real folder shown by sidebar tab
    /// <paramref name="tabIndex"/> (move by default, Ctrl = copy, Alt = create shortcut). Virtual tabs
    /// (home/library/archive/recycle) and same-folder moves are rejected with a notice. The active tab is not
    /// switched; an inactive target tab is marked to refresh and select the dropped item when the user switches to it.
    /// </summary>
    public async Task<bool> DropEntriesOnTabAsync(IReadOnlyList<FileEntry> entries, int tabIndex, bool copy, bool shortcut = false)
    {
        if (_disposed) return false;
        if (tabIndex < 0 || tabIndex >= _tabs.Count)
        {
            Notify(Awaf.Core.Loc.T("目标标签页不存在。"), NoticeKind.Info);
            return false;
        }
        var tab = _tabs[tabIndex];
        if (IsVirtualLocation(tab.Location))
        {
            Notify(Awaf.Core.Loc.T($"标签页“{tab.Title}”是虚拟位置，无法作为拖放目标。"), NoticeKind.Info);
            return false;
        }
        var check = ValidateDropTarget(entries, tab.Location, copy, shortcut);
        if (!check.Allowed)
        {
            Notify(check.Message, NoticeKindForBlock(check.Block));
            return false;
        }
        return await ExecuteEntryDropAsync(entries, check, copy, tabIndex, shortcut).ConfigureAwait(true);
    }

    static NoticeKind NoticeKindForBlock(EntryDropBlock block) =>
        block is EntryDropBlock.MissingTarget or EntryDropBlock.MissingSource or EntryDropBlock.InvalidSource
            ? NoticeKind.Error
            : NoticeKind.Info;

    async Task<bool> ExecuteEntryDropAsync(IReadOnlyList<FileEntry> entries, DropCheck check, bool copy, int targetTabIndex, bool shortcut = false)
    {
        string[] sources = check.Sources!;
        string dest = check.TargetPath!;
        string verb = shortcut ? Awaf.Core.Loc.T("创建快捷方式") : copy ? Awaf.Core.Loc.T("复制") : Awaf.Core.Loc.T("移动");
        string folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(dest));
        if (folderName.Length == 0) folderName = dest;
        string detail = sources.Length == 1
            ? $"{Path.GetFileName(Path.TrimEndingDirectorySeparator(sources[0]))} → {folderName}"
            : Awaf.Core.Loc.T($"{sources.Length.ToString(CultureInfo.InvariantCulture)} 项 → {folderName}");
        if (shortcut)
        {
            OperationOutcome? shortcutOutcome = null;
            await EnqueueOperationAsync(
                Awaf.Core.Loc.T("正在创建快捷方式"),
                detail,
                Awaf.Core.Loc.T("快捷方式"),
                async (task, ct, progress) =>
                {
                    shortcutOutcome = await RunShortcutDropAsync(sources, dest, targetTabIndex, task, ct, progress).ConfigureAwait(false);
                    return shortcutOutcome;
                },
                indeterminate: true).ConfigureAwait(true);
            return shortcutOutcome?.Succeeded == true;
        }
        OperationOutcome? outcome = null;
        await EnqueueOperationAsync(
            Awaf.Core.Loc.T("正在") + verb,
            detail,
            verb,
            async (task, ct, progress) =>
            {
                outcome = await RunDropAsync(sources, dest, copy, targetTabIndex, task, ct, progress).ConfigureAwait(false);
                return outcome;
            },
            indeterminate: true).ConfigureAwait(true);
        return outcome?.Succeeded == true;
    }

    async Task<OperationOutcome> RunDropAsync(
        string[] sources, string dest, bool copy, int targetTabIndex, TaskState task, CancellationToken ct, IProgress<FileOperationProgress> progress)
    {
        FileOperationResult result;
        var session = new ConflictSession();
        var resolver = CreateConflictResolver(session);
        try
        {
            result = copy
                ? await AwaitOnUiAsync(_ops.CopyAsync(sources, dest, progress, ct, task.Gate, resolver))
                : await AwaitOnUiAsync(_ops.MoveAsync(sources, dest, progress, ct, task.Gate, resolver));
        }
        catch (OperationCanceledException)
        {
            Notify(Awaf.Core.Loc.T("操作已取消。"), NoticeKind.Info);
            return OperationOutcome.Cancel();
        }
        catch (Exception ex)
        {
            Notify(Awaf.Core.Loc.T("操作失败：") + ex.Message, NoticeKind.Error);
            return OperationOutcome.Failure(Awaf.Core.Loc.T("操作失败：") + ex.Message, [ex.Message]);
        }

        string verb = copy ? Awaf.Core.Loc.T("复制") : Awaf.Core.Loc.T("移动");
        string extra = result.Skipped > 0 ? Awaf.Core.Loc.T($"，已跳过 {result.Skipped} 项") : "";
        string? select = result.Items.Count > 0 ? result.Items[0].Destination : null;
        await AfterDropRefreshAsync(select, dest, targetTabIndex, copy, sources).ConfigureAwait(true);

        if (result.Items.Count > 0)
        {
            var items = result.Items.ToArray();
            bool overwritten = items.Any(i => i.Overwritten);
            string destDir = Path.GetDirectoryName(items[0].Destination) ?? "";
            string detail = items.Length == 1 ? items[0].Destination : Awaf.Core.Loc.T($"{items.Length.ToString(CultureInfo.InvariantCulture)} 项 → {destDir}");
            if (!overwritten)
            {
                UndoEntry undo = copy
                    ? new UndoEntry(verb + " " + items.Length.ToString(CultureInfo.InvariantCulture) + Awaf.Core.Loc.T(" 项"), () => UndoDeleteCreatedAsync(items.Select(i => i.Destination).ToArray()))
                    {
                        Kind = OperationKind.Copy,
                        Detail = detail,
                        Redo = () => RedoCopyItemsAsync(items),
                    }
                    : new UndoEntry(verb + " " + items.Length.ToString(CultureInfo.InvariantCulture) + Awaf.Core.Loc.T(" 项"), () => UndoMoveItemsAsync(items))
                    {
                        Kind = OperationKind.Move,
                        Detail = detail,
                        Redo = () => RedoMoveItemsAsync(items),
                    };
                PushUndo(undo);
            }
            if (result.Errors.Count > 0)
                Notify(Awaf.Core.Loc.T($"已{verb} {items.Length} 项{extra}，{result.Errors.Count} 项未完成：{result.Errors[0]}"), NoticeKind.Warning, overwritten ? null : Awaf.Core.Loc.T("撤销"), overwritten ? null : () => _ = UndoAsync());
            else if (overwritten)
                Notify(Awaf.Core.Loc.T($"已{verb} {items.Length} 项{extra}（含覆盖，覆盖项无法撤销）"), NoticeKind.Success);
            else
                Notify(Awaf.Core.Loc.T($"已{verb} {items.Length} 项{extra}"), NoticeKind.Success, Awaf.Core.Loc.T("撤销"), () => _ = UndoAsync());
        }
        else if (result.Skipped > 0)
        {
            Notify(Awaf.Core.Loc.T($"已跳过 {result.Skipped} 项同名项目"), NoticeKind.Info);
        }
        else if (result.Errors.Count > 0)
        {
            Notify(Awaf.Core.Loc.T("操作未完成：") + result.Errors[0], NoticeKind.Error);
        }

        if (result.Errors.Count > 0)
        {
            string summary = result.Items.Count > 0
                ? Awaf.Core.Loc.T($"已{verb} {result.Items.Count} 项{extra}，{result.Errors.Count} 项未完成")
                : Awaf.Core.Loc.T("操作未完成：") + result.Errors[0];
            return OperationOutcome.Failure(summary, result.Errors, result.Items.Count, sources.Length);
        }
        if (result.Items.Count > 0)
            return OperationOutcome.Success(Awaf.Core.Loc.T($"已{verb} {result.Items.Count} 项{extra}"), result.Items.Count, sources.Length);
        if (result.Skipped > 0)
            return OperationOutcome.Success(Awaf.Core.Loc.T($"已跳过 {result.Skipped} 项"), 0, sources.Length);
        return OperationOutcome.Success(copy ? Awaf.Core.Loc.T("没有可复制的项目") : Awaf.Core.Loc.T("没有可移动的项目"), 0, sources.Length);
    }

    /// <summary>
    /// Refreshes whichever live view the drop affects: the active folder when it is the target (or when a move
    /// removed entries from it), and records the dropped selection for an inactive target tab so switching to
    /// that tab reloads from disk and selects the dropped item.
    /// </summary>
    async Task AfterDropRefreshAsync(string? select, string targetDir, int targetTabIndex, bool copy, string[] sources)
    {
        if (_disposed) return;
        InvalidateListingCacheForFolder(targetDir);
        if (!copy) InvalidateListingCacheForItems(sources);
        string? current = CurrentFolder;
        bool currentIsReal = current.Length > 0 && !IsVirtualLocation(current);
        bool targetIsCurrent = currentIsReal && SameNormalizedPath(current, targetDir);
        bool sourceInCurrent = false;
        if (currentIsReal && !targetIsCurrent && !copy)
        {
            foreach (string src in sources)
            {
                if (SameNormalizedPath(Path.GetDirectoryName(src) ?? "", current)) { sourceInCurrent = true; break; }
            }
        }
        if (targetIsCurrent)
            await RefreshPrimarySelectingAsync(select).ConfigureAwait(true);
        else if (sourceInCurrent)
            await RefreshPrimarySelectingAsync(null).ConfigureAwait(true);
        await RefreshSecondaryAfterDropAsync(select, targetDir, copy, sources).ConfigureAwait(true);

        int active = ActiveTab.Peek();
        if (targetTabIndex >= 0 && targetTabIndex < _tabs.Count && targetTabIndex != active)
            _pendingTabSelect[_tabs[targetTabIndex]] = select;
        else if (targetTabIndex < 0 && !targetIsCurrent)
        {
            for (int i = 0; i < _tabs.Count; i++)
            {
                if (i == active) continue;
                var tab = _tabs[i];
                if (IsVirtualLocation(tab.Location)) continue;
                if (SameNormalizedPath(tab.Location, targetDir)) _pendingTabSelect[tab] = select;
            }
        }
        if (!targetIsCurrent && !sourceInCurrent) TabsVersion.Value++;
    }

    static bool SameNormalizedPath(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            string na = PathUtil.NormalizeOrThrow(a);
            string nb = PathUtil.NormalizeOrThrow(b);
            return string.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Selection to apply after the inactive tab reloads on switch (null when nothing is pending).</summary>
    public string? PendingTabDropSelection(int tabIndex) =>
        tabIndex >= 0 && tabIndex < _tabs.Count && _pendingTabSelect.TryGetValue(_tabs[tabIndex], out string? select) ? select : null;

    /// <summary>True when an inactive tab has a pending post-drop refresh/selection.</summary>
    public bool HasPendingTabDrop(int tabIndex) =>
        tabIndex >= 0 && tabIndex < _tabs.Count && _pendingTabSelect.ContainsKey(_tabs[tabIndex]);

    string? ConsumePendingTabSelection(WorkspaceTab tab)
    {
        if (_pendingTabSelect.TryGetValue(tab, out string? select))
        {
            _pendingTabSelect.Remove(tab);
            return select;
        }
        return null;
    }

    void ClearPendingTabDrop(WorkspaceTab tab) => _pendingTabSelect.Remove(tab);

    DropCheck ValidateDropTarget(IReadOnlyList<FileEntry> entries, string? targetFolder, bool copy, bool shortcut = false)
    {
        if (entries.Count == 0)
            return new DropCheck(false, null, EntryDropBlock.InvalidSource, Awaf.Core.Loc.T("没有可拖放的项目。"), null);
        if (string.IsNullOrWhiteSpace(targetFolder) || IsVirtualLocation(targetFolder))
            return new DropCheck(false, null, EntryDropBlock.MissingTarget, Awaf.Core.Loc.T("目标文件夹不存在。"), null);
        string target;
        try { target = PathUtil.NormalizeOrThrow(targetFolder); }
        catch { return new DropCheck(false, null, EntryDropBlock.MissingTarget, Awaf.Core.Loc.T("目标文件夹无效。"), null); }
        if (!Directory.Exists(target))
            return new DropCheck(false, null, EntryDropBlock.MissingTarget, Awaf.Core.Loc.T("目标文件夹不存在。"), null);

        var sources = new List<string>(entries.Count);
        foreach (var entry in entries)
        {
            string raw = entry.Path ?? "";
            if (raw.Length == 0 || IsVirtualLocation(raw))
                return new DropCheck(false, null, EntryDropBlock.InvalidSource, Awaf.Core.Loc.T($"无法拖放虚拟位置“{entry.Name}”。"), null);
            if (!PathUtil.TryNormalize(raw, null, out string src, out string error))
                return new DropCheck(false, null, EntryDropBlock.InvalidSource, Awaf.Core.Loc.T($"源项目路径无效：{error}"), null);
            bool isDir = Directory.Exists(src);
            if (!isDir && !File.Exists(src))
                return new DropCheck(false, null, EntryDropBlock.MissingSource, Awaf.Core.Loc.T($"找不到“{entry.Name}”。"), null);
            if (PathUtil.IsDriveRoot(src))
                return new DropCheck(false, null, EntryDropBlock.InvalidSource,
                    shortcut ? Awaf.Core.Loc.T("无法为驱动器创建快捷方式。") : Awaf.Core.Loc.T("无法移动或复制驱动器。"), null);
            if (isDir && PathUtil.IsSameOrDescendant(target, src))
                return new DropCheck(false, null, EntryDropBlock.SelfOrDescendant,
                    shortcut ? Awaf.Core.Loc.T($"不能在“{entry.Name}”自身或子文件夹中创建快捷方式。")
                    : copy ? Awaf.Core.Loc.T($"不能将“{entry.Name}”复制到它自身或子文件夹中。")
                    : Awaf.Core.Loc.T($"不能将“{entry.Name}”移动到它自身或子文件夹中。"), null);
            if (!copy && !shortcut && SameParent(src, target)) continue; // moving within the same folder is a no-op for this item
            sources.Add(src);
        }
        if (sources.Count == 0)
            return new DropCheck(false, null, EntryDropBlock.SameFolderNoop, Awaf.Core.Loc.T("项目已在该文件夹中，无需移动。"), null);

        string verb = shortcut ? Awaf.Core.Loc.T("创建快捷方式") : copy ? Awaf.Core.Loc.T("复制") : Awaf.Core.Loc.T("移动");
        string folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(target));
        if (folderName.Length == 0) folderName = target;
        string count = sources.Count.ToString(CultureInfo.InvariantCulture);
        string message = sources.Count == entries.Count
            ? Awaf.Core.Loc.T($"松开以{verb} {count} 项到“{folderName}”")
            : Awaf.Core.Loc.T($"松开以{verb} {count} 项到“{folderName}”（{entries.Count - sources.Count} 项已在该文件夹中）");
        return new DropCheck(true, target, EntryDropBlock.None, message, sources.ToArray());
    }

    static bool IsVirtualLocation(string path) =>
        Locations.IsHome(path) || Locations.IsRecycle(path) || Locations.TryGetLibraryId(path, out _) || Locations.TryParseArchiveLocation(path, out _, out _);

    static bool SameParent(string normalizedSource, string normalizedTarget)
    {
        string? parent = Path.GetDirectoryName(normalizedSource);
        if (string.IsNullOrEmpty(parent)) return false;
        return string.Equals(Path.TrimEndingDirectorySeparator(parent), Path.TrimEndingDirectorySeparator(normalizedTarget), StringComparison.OrdinalIgnoreCase);
    }

    static string EntryIdleHint(bool copy, bool shortcut = false) =>
        shortcut ? Awaf.Core.Loc.T("拖到文件夹上以创建快捷方式（松开 Alt 取消）")
        : copy ? Awaf.Core.Loc.T("拖到文件夹上以复制（Alt 创建快捷方式，松开 Ctrl 改为移动）")
        : Awaf.Core.Loc.T("拖到文件夹上以移动（Ctrl 复制，Alt 创建快捷方式，Esc 取消）");

    void EndEntryDragSession(bool suppressClick)
    {
        _entryDrag = null;
        ReleaseCapturedPointer();
        DragPointer.Value = default;
        _dragAutoScrollOffsetY = double.NaN;
        if (suppressClick) _suppressClickAfterDrag = true;
        DragVersion.Value++;
    }

    // ---- Tab drag reorder --------------------------------------------------------------------------------

    /// <summary>Reorders tabs (same list including pinned tabs); the active index follows the active tab.</summary>
    public bool MoveTab(int from, int to)
    {
        if (_disposed) return false;
        if (_tabDrag is not null) return UpdateTabDrag(to);
        if (!ReorderTabCore(from, to)) return false;
        TabsVersion.Value++;
        SidebarVersion.Value++;
        Persist();
        return true;
    }

    /// <summary>Arms a tab reorder drag on pointer-down of a sidebar tab row; movement beyond the threshold starts it.</summary>
    public void ArmTabDrag(int index, Point start, long pointerId = 0)
    {
        if (_disposed) return;
        _pendingTabDrag = null;
        if (index < 0 || index >= _tabs.Count) return;
        if (_entryDrag is not null) CancelDragInternal(suppressClick: false);
        _pendingTabDrag = new PendingTabDrag(index, start, pointerId);
    }

    /// <summary>Starts a tab reorder drag immediately (used after the movement threshold and by tests).</summary>
    public bool BeginTabDrag(int index, Point start) => BeginTabDragCore(index, start, 0);

    bool BeginTabDragCore(int index, Point start, long pointerId)
    {
        if (_disposed || index < 0 || index >= _tabs.Count) return false;
        _pendingTabDrag = null;
        if (_entryDrag is not null) CancelDragInternal(suppressClick: false);
        var tab = _tabs[index];
        var slots = ResolveTabSlotCenters(out double minX, out double maxX);
        _tabDrag = new TabDragSession
        {
            Tab = tab,
            OriginalOrder = _tabs.ToArray(),
            OriginalActive = Math.Clamp(ActiveTab.Peek(), 0, Math.Max(0, _tabs.Count - 1)),
            Start = start,
            PointerId = pointerId,
            SlotCenters = slots,
            SlotMinX = minX,
            SlotMaxX = maxX,
            Title = tab.Title,
        };
        DragPointer.Value = start;
        if (pointerId != 0) CapturePointer(pointerId);
        CloseContextMenu();
        if (TabMenu.Peek() is not null) TabMenu.Value = null;
        DragVersion.Value++;
        return true;
    }

    /// <summary>Moves the dragged tab to an explicit slot index (0-based, clamped). Returns true when the order changed.</summary>
    public bool UpdateTabDrag(int targetIndex)
    {
        var drag = _tabDrag;
        if (_disposed || drag is null) return false;
        drag.Outside = false;
        int current = _tabs.IndexOf(drag.Tab);
        if (current < 0) return false;
        targetIndex = Math.Clamp(targetIndex, 0, _tabs.Count - 1);
        if (targetIndex == current || !ReorderTabCore(current, targetIndex)) return false;
        TabsVersion.Value++;
        SidebarVersion.Value++;
        return true;
    }

    /// <summary>Resolves the target tab slot from pointer Y against the captured sidebar tab slot centers.</summary>
    public bool UpdateTabDrag(Point position, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed || _tabDrag is null) return false;
        DragPointer.Value = position;
        return UpdateTabDragGeometry(position);
    }

    bool UpdateTabDragGeometry(Point position)
    {
        var drag = _tabDrag;
        if (drag is null) return false;
        var slots = drag.SlotCenters;
        if (slots.Length == 0)
        {
            slots = ResolveTabSlotCenters(out double minX, out double maxX);
            if (slots.Length > 0)
            {
                drag.SlotCenters = slots;
                drag.SlotMinX = minX;
                drag.SlotMaxX = maxX;
            }
        }
        if (slots.Length == 0) return false;
        // Releasing horizontally outside the sidebar lets the tab fall back to its original order.
        if (position.X < drag.SlotMinX - 32 || position.X > drag.SlotMaxX + 32)
        {
            if (!drag.Outside)
            {
                drag.Outside = true;
                RestoreTabOrderCore(drag);
                TabsVersion.Value++;
                SidebarVersion.Value++;
            }
            return false;
        }
        drag.Outside = false;
        int target = 0;
        for (int i = 0; i < slots.Length; i++)
            if (position.Y >= slots[i].CenterY) target = i;
        return UpdateTabDrag(target);
    }

    /// <summary>Commits the reorder (persisting saved tab order); returns true when the order actually changed.</summary>
    public bool CompleteTabDrag()
    {
        _pendingTabDrag = null;
        var drag = _tabDrag;
        if (drag is null || _disposed) return false;
        bool changed = false;
        for (int i = 0; i < _tabs.Count && i < drag.OriginalOrder.Length; i++)
        {
            if (!ReferenceEquals(_tabs[i], drag.OriginalOrder[i])) { changed = true; break; }
        }
        _tabDrag = null;
        ReleaseCapturedPointer();
        DragPointer.Value = default;
        _suppressClickAfterDrag = true;
        DragVersion.Value++;
        TabsVersion.Value++;
        SidebarVersion.Value++;
        if (changed)
        {
            Persist();
            Notify(Awaf.Core.Loc.T("已调整标签页顺序"), NoticeKind.Success);
        }
        return changed;
    }

    /// <summary>Cancels an active tab drag (Esc / pointer cancel), restoring the original order and active index.</summary>
    public bool CancelTabDrag()
    {
        if (_pendingTabDrag is not null)
        {
            _pendingTabDrag = null;
            return true;
        }
        if (_tabDrag is null) return false;
        CancelDragInternal(suppressClick: true);
        return true;
    }

    /// <summary>
    /// Cancels any pending or active entry/tab drag cleanly (Esc, pointer cancel, navigation, view change, dispose).
    /// Returns true when there was something to cancel; active drags also swallow the click synthesized on release.
    /// </summary>
    public bool CancelDrag() => CancelDragInternal(suppressClick: true);

    bool CancelDragInternal(bool suppressClick)
    {
        bool hadActive = _entryDrag is not null || _tabDrag is not null;
        bool hadPending = _pendingEntryDrag is not null || _pendingTabDrag is not null;
        _pendingEntryDrag = null;
        _pendingTabDrag = null;
        if (_entryDrag is not null)
        {
            _entryDrag = null;
            ReleaseCapturedPointer();
            DragPointer.Value = default;
            DragVersion.Value++;
        }
        if (_tabDrag is not null)
        {
            var drag = _tabDrag;
            _tabDrag = null;
            RestoreTabOrderCore(drag);
            ReleaseCapturedPointer();
            DragPointer.Value = default;
            DragVersion.Value++;
            TabsVersion.Value++;
            SidebarVersion.Value++;
        }
        if (hadActive && suppressClick) _suppressClickAfterDrag = true;
        return hadActive || hadPending;
    }

    void RestoreTabOrderCore(TabDragSession drag)
    {
        _tabs.Clear();
        _tabs.AddRange(drag.OriginalOrder);
        ActiveTab.Value = Math.Clamp(drag.OriginalActive, 0, Math.Max(0, _tabs.Count - 1));
    }

    bool ReorderTabCore(int from, int to)
    {
        if (from < 0 || from >= _tabs.Count || to < 0 || to >= _tabs.Count || from == to) return false;
        int activeIndex = Math.Clamp(ActiveTab.Peek(), 0, _tabs.Count - 1);
        var activeTab = _tabs[activeIndex];
        var moving = _tabs[from];
        _tabs.RemoveAt(from);
        _tabs.Insert(to, moving);
        int newActive = _tabs.IndexOf(activeTab);
        ActiveTab.Value = newActive < 0 ? Math.Clamp(to, 0, _tabs.Count - 1) : newActive;
        return true;
    }

    // ---- Pointer routing ---------------------------------------------------------------------------------

    /// <summary>Root pointer-move handler: starts pending drags after the threshold and updates hover targets.</summary>
    public void HandlePointerMove(Point position, PointerButtons buttons, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed) return;
        if (HandleMarqueePointerMove(position, buttons, modifiers)) return;
        bool leftDown = (buttons & PointerButtons.Left) != 0;
        if (_pendingEntryDrag is { } pendingEntry)
        {
            if (!leftDown) { _pendingEntryDrag = null; return; }
            if (Math.Max(Math.Abs(position.X - pendingEntry.Start.X), Math.Abs(position.Y - pendingEntry.Start.Y)) < EntryDragThresholdPx) return;
            _pendingEntryDrag = null;
            if (!BeginEntryDragCore(pendingEntry.Entry, pendingEntry.Start, modifiers, pendingEntry.PointerId, pendingEntry.Pane)) return;
            UpdateDragPointer(position, modifiers);
            TryStartExternalDragOutFromMove(position);
            return;
        }
        if (_entryDrag is not null)
        {
            if (!leftDown) { CancelDragInternal(suppressClick: false); return; }
            UpdateDragPointer(position, modifiers);
            TryStartExternalDragOutFromMove(position);
            return;
        }
        if (_pendingTabDrag is { } pendingTab)
        {
            if (!leftDown) { _pendingTabDrag = null; return; }
            if (Math.Max(Math.Abs(position.X - pendingTab.Start.X), Math.Abs(position.Y - pendingTab.Start.Y)) < TabDragThresholdPx) return;
            _pendingTabDrag = null;
            if (!BeginTabDragCore(pendingTab.Index, pendingTab.Start, pendingTab.PointerId)) return;
            UpdateDragPointer(position, modifiers);
            return;
        }
        if (_tabDrag is not null)
        {
            if (!leftDown) { CancelDragInternal(suppressClick: false); return; }
            UpdateDragPointer(position, modifiers);
        }
    }

    /// <summary>Root pointer-up handler: drops a valid target, cancels on empty space, or lets a plain click through.</summary>
    public async Task<bool> HandlePointerUpAsync(long pointerId, Point position, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed) return false;
        if (HandleMarqueePointerUp(pointerId, position, modifiers)) return true;
        _pendingEntryDrag = null;
        _pendingTabDrag = null;
        if (_entryDrag is not null)
        {
            UpdateDragPointer(position, modifiers);
            return await CompleteDropAsync().ConfigureAwait(true);
        }
        if (_tabDrag is not null)
        {
            UpdateDragPointer(position, modifiers);
            return CompleteTabDrag();
        }
        return false;
    }

    readonly record struct DropHit(EntryDragHover Hover, string? RowPath = null, bool IsFolder = false, int Index = -1, string? DropPath = null, PaneSide Pane = PaneSide.Primary);

    DropHit HitTestDropTarget(Point position)
    {
        Element? element;
        try
        {
            var root = _uiRoot;
            element = root?.Input?.HitTester is { } hitTester ? hitTester.HitTest(position) : null;
        }
        catch { element = null; }
        for (var cur = element; cur is not null; cur = cur.Parent)
        {
            string? path = cur.GetAttribute("data-row-path");
            if (!string.IsNullOrEmpty(path))
                return new DropHit(EntryDragHover.Row, path, string.Equals(cur.GetAttribute("data-row-kind"), "folder", StringComparison.OrdinalIgnoreCase));
            string? crumb = cur.GetAttribute("data-crumb-index");
            if (!string.IsNullOrEmpty(crumb) && int.TryParse(crumb, NumberStyles.Integer, CultureInfo.InvariantCulture, out int crumbIndex))
                return new DropHit(EntryDragHover.Crumb, Index: crumbIndex);
            string? tab = cur.GetAttribute("data-drop-tab-index");
            if (!string.IsNullOrEmpty(tab) && int.TryParse(tab, NumberStyles.Integer, CultureInfo.InvariantCulture, out int tabIndex))
                return new DropHit(EntryDragHover.Tab, Index: tabIndex);
            string? dropPath = cur.GetAttribute("data-drop-path");
            if (!string.IsNullOrEmpty(dropPath))
                return new DropHit(EntryDragHover.Path, DropPath: dropPath);
            string? background = cur.GetAttribute("data-drop-background");
            if (background is not null)
            {
                PaneSide backgroundPane = background.StartsWith("secondary", StringComparison.OrdinalIgnoreCase)
                    ? PaneSide.Secondary
                    : PaneSide.Primary;
                return new DropHit(EntryDragHover.Background, Pane: backgroundPane);
            }
            if (cur.Id == "app-root") break;
        }
        return new DropHit(EntryDragHover.None);
    }

    (int Index, double CenterY)[] ResolveTabSlotCenters(out double minX, out double maxX)
    {
        minX = 0;
        maxX = 0;
        int count = _tabs.Count;
        if (count == 0 || _uiRoot is null) return [];
        var list = new (int, double)[count];
        double lo = double.MaxValue;
        double hi = double.MinValue;
        for (int i = 0; i < count; i++)
        {
            var el = FindElementById(_uiRoot.RootElement, "tab-row-" + i.ToString(CultureInfo.InvariantCulture));
            if (el is null) return [];
            var rect = el.BoundingRect;
            list[i] = (i, rect.Center.Y);
            lo = Math.Min(lo, rect.X);
            hi = Math.Max(hi, rect.X + rect.Width);
        }
        minX = lo;
        maxX = hi;
        return list;
    }

    static Element? FindElementById(Element? root, string id)
    {
        if (root is null) return null;
        var stack = new Stack<Element>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            if (string.Equals(element.Id, id, StringComparison.Ordinal)) return element;
            for (int i = element.Children.Count - 1; i >= 0; i--) stack.Push(element.Children[i]);
        }
        return null;
    }

    void CapturePointer(long pointerId)
    {
        try
        {
            var root = AppRootRef.Current;
            if (root is null) return;
            root.SetPointerCapture(pointerId);
            _capturedPointerId = pointerId;
        }
        catch
        {
            _capturedPointerId = 0;
        }
    }

    void ReleaseCapturedPointer()
    {
        long pointerId = _capturedPointerId;
        _capturedPointerId = 0;
        if (pointerId == 0) return;
        try { AppRootRef.Current?.ReleasePointerCapture(pointerId); } catch { }
    }
}
