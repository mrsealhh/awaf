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

/// <summary>
/// Internal drag &amp; drop productization (v0.9): dragging selected file rows onto folder rows (move by default,
/// Ctrl = copy) through the existing operation queue/undo stack, plus vertical sidebar tab drag reorder.
/// Pointer events are wired by the root view; all state is observable for tests through the public properties below.
/// </summary>
public sealed partial class AwafStore
{
    /// <summary>Pointer travel (px) required before a pressed selected row turns into an entry drag.</summary>
    public const double EntryDragThresholdPx = 6.0;
    /// <summary>Pointer travel (px) required before a pressed sidebar tab turns into a tab reorder drag.</summary>
    public const double TabDragThresholdPx = 5.0;

    sealed class PendingEntryDrag(FileEntry entry, Point start, long pointerId)
    {
        public FileEntry Entry { get; } = entry;
        public Point Start { get; } = start;
        public long PointerId { get; } = pointerId;
    }

    sealed class EntryDragSession
    {
        public required FileEntry Anchor { get; init; }
        public required Point Start { get; init; }
        public required IReadOnlyList<FileEntry> Entries { get; init; }
        public required HashSet<string> PathSet { get; init; }
        public long PointerId { get; init; }
        public bool Copy { get; set; }
        public string? HoverPath { get; set; }
        public bool HoverIsFolder { get; set; }
        public string? TargetPath { get; set; }
        public EntryDropBlock Block { get; set; } = EntryDropBlock.NoTarget;
        public string Hint { get; set; } = "";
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
    /// <summary>Valid folder row currently under the pointer, or null.</summary>
    public string? DragTargetPath => _entryDrag?.TargetPath;
    /// <summary>Row under the pointer while dragging (valid folder row, invalid folder row or file row), or null.</summary>
    public string? DragHoverPath => _entryDrag?.HoverPath;
    public EntryDropBlock DragBlock => _entryDrag?.Block ?? EntryDropBlock.NoTarget;
    public bool DragTargetValid => _entryDrag?.TargetPath is not null;
    public string DragHint => _entryDrag?.Hint ?? (_tabDrag is not null ? "松开以调整标签页顺序" : "");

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

    /// <summary>Arms an entry drag on pointer-down of an already-selected row; movement beyond the threshold starts it.</summary>
    public void ArmEntryDrag(FileEntry entry, Point start, long pointerId = 0)
    {
        if (_disposed) return;
        _pendingEntryDrag = null;
        if (IsArchiveView || IsLibraryView) return;
        if (!IsSelected(entry.Path)) return;
        if (_entryDrag is not null || _tabDrag is not null) CancelDragInternal(suppressClick: false);
        _pendingEntryDrag = new PendingEntryDrag(entry, start, pointerId);
    }

    /// <summary>Starts dragging the current selection immediately (used after the movement threshold and by tests).</summary>
    public bool BeginEntryDrag(FileEntry entry, Point start, KeyModifiers modifiers = KeyModifiers.None) =>
        BeginEntryDragCore(entry, start, modifiers, 0);

    bool BeginEntryDragCore(FileEntry entry, Point start, KeyModifiers modifiers, long pointerId)
    {
        if (_disposed || IsArchiveView || IsLibraryView) return false;
        _pendingEntryDrag = null;
        if (!IsSelected(entry.Path)) return false;
        var entries = SelectedEntries();
        if (entries.Count == 0) return false;
        if (_tabDrag is not null) CancelDragInternal(suppressClick: false);
        _pendingTabDrag = null;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in entries) set.Add(item.Path);
        bool copy = (modifiers & KeyModifiers.Control) != 0;
        var session = new EntryDragSession
        {
            Anchor = entry,
            Start = start,
            Entries = entries,
            PathSet = set,
            PointerId = pointerId,
            Copy = copy,
        };
        session.Hint = EntryIdleHint(copy);
        _entryDrag = session;
        DragPointer.Value = start;
        if (pointerId != 0) CapturePointer(pointerId);
        CloseContextMenu();
        if (TabMenu.Peek() is not null) TabMenu.Value = null;
        DragVersion.Value++;
        return true;
    }

    /// <summary>
    /// Updates pointer coordinates and modifiers for the active drag. During an entry drag the row under the
    /// pointer is resolved from the live UI tree (hit test + <c>data-row-path</c> attributes); when no UI is
    /// attached use <see cref="UpdateEntryDragTarget"/> instead.
    /// </summary>
    public bool UpdateDragPointer(Point position, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed) return false;
        if (_entryDrag is not null)
        {
            DragPointer.Value = position;
            var row = HitTestRow(position);
            return row is { } hit
                ? UpdateEntryDragTargetCore(hit.Path, hit.IsFolder, modifiers)
                : UpdateEntryDragTargetCore(null, false, modifiers);
        }
        if (_tabDrag is not null)
        {
            DragPointer.Value = position;
            return UpdateTabDragGeometry(position);
        }
        return false;
    }

    /// <summary>DOM-independent target resolution for an active entry drag (valid folder row, invalid row, or null background).</summary>
    public bool UpdateEntryDragTarget(string? hoverRowPath, bool hoverIsFolder, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed) return false;
        return UpdateEntryDragTargetCore(hoverRowPath, hoverIsFolder, modifiers);
    }

    bool UpdateEntryDragTargetCore(string? hoverRowPath, bool hoverIsFolder, KeyModifiers modifiers)
    {
        var drag = _entryDrag;
        if (drag is null) return false;
        bool copy = (modifiers & KeyModifiers.Control) != 0;
        string? hover = string.IsNullOrEmpty(hoverRowPath) ? null : hoverRowPath;
        bool hoverFolder = hover is not null && hoverIsFolder;
        if (string.Equals(hover, drag.HoverPath, StringComparison.OrdinalIgnoreCase) &&
            drag.HoverIsFolder == hoverFolder && drag.Copy == copy)
            return drag.TargetPath is not null;

        DropCheck check;
        if (hover is null)
            check = new DropCheck(false, null, EntryDropBlock.NoTarget, EntryIdleHint(copy), null);
        else if (!hoverFolder)
            check = new DropCheck(false, null, EntryDropBlock.NotFolder, "只能拖放到文件夹上", null);
        else if (IsArchiveView)
            check = new DropCheck(false, null, EntryDropBlock.ReadOnlyView, "归档视图只读，无法拖放；请退出归档后再操作。", null);
        else if (IsLibraryView)
            check = new DropCheck(false, null, EntryDropBlock.ReadOnlyView, "聚合视图只读，请打开目标来源文件夹后再拖放。", null);
        else
            check = ValidateDropTarget(drag.Entries, hover, copy);

        bool changed = drag.Copy != copy ||
                       drag.TargetPath != (check.Allowed ? check.TargetPath : null) ||
                       drag.Block != check.Block ||
                       !string.Equals(drag.HoverPath, hover, StringComparison.OrdinalIgnoreCase) ||
                       drag.HoverIsFolder != hoverFolder ||
                       !string.Equals(drag.Hint, check.Message, StringComparison.Ordinal);
        drag.Copy = copy;
        drag.HoverPath = hover;
        drag.HoverIsFolder = hoverFolder;
        drag.TargetPath = check.Allowed ? check.TargetPath : null;
        drag.Block = check.Block;
        drag.Hint = check.Message;
        if (changed) DragVersion.Value++;
        return check.Allowed;
    }

    /// <summary>Pointer-up for the active drag: drops a valid target, explains an invalid row, or cancels silently.</summary>
    public async Task<bool> CompleteDropAsync()
    {
        if (_disposed) return false;
        if (_tabDrag is not null) return CompleteTabDrag();
        _pendingEntryDrag = null;
        _pendingTabDrag = null;
        var drag = _entryDrag;
        if (drag is null) return false;
        string? target = drag.TargetPath;
        string? hover = drag.HoverPath;
        EntryDropBlock block = drag.Block;
        string hint = drag.Hint;
        bool copy = drag.Copy;
        var entries = drag.Entries;
        EndEntryDragSession(suppressClick: true);
        if (target is not null)
            return await DropEntriesOnFolderAsync(entries, target, copy).ConfigureAwait(true);
        if (hover is not null)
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
    /// Self/descendant drops and same-folder moves are rejected with a notice before anything is queued.
    /// Read-only archive views are blocked; real paths coming from aggregate library rows are allowed.
    /// </summary>
    public async Task<bool> DropEntriesOnFolderAsync(IReadOnlyList<FileEntry> entries, string targetFolder, bool copy)
    {
        if (_disposed) return false;
        if (IsArchiveView)
        {
            Notify("归档视图是只读虚拟位置，无法拖放文件；请退出归档后在真实文件夹中操作。", NoticeKind.Info);
            return false;
        }
        var check = ValidateDropTarget(entries, targetFolder, copy);
        if (!check.Allowed)
        {
            NoticeKind kind = check.Block is EntryDropBlock.MissingTarget or EntryDropBlock.MissingSource or EntryDropBlock.InvalidSource
                ? NoticeKind.Error
                : NoticeKind.Info;
            Notify(check.Message, kind);
            return false;
        }
        string[] sources = check.Sources!;
        string dest = check.TargetPath!;
        string verb = copy ? "复制" : "移动";
        string folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(dest));
        if (folderName.Length == 0) folderName = dest;
        string detail = sources.Length == 1
            ? $"{Path.GetFileName(Path.TrimEndingDirectorySeparator(sources[0]))} → {folderName}"
            : $"{sources.Length.ToString(CultureInfo.InvariantCulture)} 项 → {folderName}";
        OperationOutcome? outcome = null;
        await EnqueueOperationAsync(
            "正在" + verb,
            detail,
            verb,
            async (task, ct, progress) =>
            {
                outcome = await RunDropAsync(sources, dest, copy, task, ct, progress).ConfigureAwait(false);
                return outcome;
            },
            indeterminate: true).ConfigureAwait(true);
        return outcome?.Succeeded == true;
    }

    async Task<OperationOutcome> RunDropAsync(
        string[] sources, string dest, bool copy, TaskState task, CancellationToken ct, IProgress<FileOperationProgress> progress)
    {
        FileOperationResult result;
        try
        {
            result = copy
                ? await AwaitOnUiAsync(_ops.CopyAsync(sources, dest, progress, ct, task.Gate))
                : await AwaitOnUiAsync(_ops.MoveAsync(sources, dest, progress, ct, task.Gate));
        }
        catch (OperationCanceledException)
        {
            Notify("操作已取消。", NoticeKind.Info);
            return OperationOutcome.Cancel();
        }
        catch (Exception ex)
        {
            Notify("操作失败：" + ex.Message, NoticeKind.Error);
            return OperationOutcome.Failure("操作失败：" + ex.Message, [ex.Message]);
        }

        string verb = copy ? "复制" : "移动";
        string? select = result.Items.Count > 0 ? result.Items[0].Destination : null;
        if (!IsHome) await RefreshSelectingAsync(select);

        if (result.Items.Count > 0)
        {
            var items = result.Items.ToArray();
            string destDir = Path.GetDirectoryName(items[0].Destination) ?? "";
            string detail = items.Length == 1 ? items[0].Destination : $"{items.Length.ToString(CultureInfo.InvariantCulture)} 项 → {destDir}";
            UndoEntry undo = copy
                ? new UndoEntry(verb + " " + items.Length.ToString(CultureInfo.InvariantCulture) + " 项", () => UndoDeleteCreatedAsync(items.Select(i => i.Destination).ToArray()))
                {
                    Kind = OperationKind.Copy,
                    Detail = detail,
                    Redo = () => RedoCopyItemsAsync(items),
                }
                : new UndoEntry(verb + " " + items.Length.ToString(CultureInfo.InvariantCulture) + " 项", () => UndoMoveItemsAsync(items))
                {
                    Kind = OperationKind.Move,
                    Detail = detail,
                    Redo = () => RedoMoveItemsAsync(items),
                };
            PushUndo(undo);
            if (result.Errors.Count > 0)
                Notify($"已{verb} {items.Length} 项，{result.Errors.Count} 项未完成：{result.Errors[0]}", NoticeKind.Warning, "撤销", () => _ = UndoAsync());
            else
                Notify($"已{verb} {items.Length} 项", NoticeKind.Success, "撤销", () => _ = UndoAsync());
        }
        else if (result.Errors.Count > 0)
        {
            Notify("操作未完成：" + result.Errors[0], NoticeKind.Error);
        }

        if (result.Errors.Count > 0)
        {
            string summary = result.Items.Count > 0
                ? $"已{verb} {result.Items.Count} 项，{result.Errors.Count} 项未完成"
                : "操作未完成：" + result.Errors[0];
            return OperationOutcome.Failure(summary, result.Errors, result.Items.Count, sources.Length);
        }
        if (result.Items.Count > 0)
            return OperationOutcome.Success($"已{verb} {result.Items.Count} 项", result.Items.Count, sources.Length);
        return OperationOutcome.Success(copy ? "没有可复制的项目" : "没有可移动的项目", 0, sources.Length);
    }

    DropCheck ValidateDropTarget(IReadOnlyList<FileEntry> entries, string? targetFolder, bool copy)
    {
        if (entries.Count == 0)
            return new DropCheck(false, null, EntryDropBlock.InvalidSource, "没有可拖放的项目。", null);
        if (string.IsNullOrWhiteSpace(targetFolder) || IsVirtualLocation(targetFolder))
            return new DropCheck(false, null, EntryDropBlock.MissingTarget, "目标文件夹不存在。", null);
        string target;
        try { target = PathUtil.NormalizeOrThrow(targetFolder); }
        catch { return new DropCheck(false, null, EntryDropBlock.MissingTarget, "目标文件夹无效。", null); }
        if (!Directory.Exists(target))
            return new DropCheck(false, null, EntryDropBlock.MissingTarget, "目标文件夹不存在。", null);

        var sources = new List<string>(entries.Count);
        foreach (var entry in entries)
        {
            string raw = entry.Path ?? "";
            if (raw.Length == 0 || IsVirtualLocation(raw))
                return new DropCheck(false, null, EntryDropBlock.InvalidSource, $"无法拖放虚拟位置“{entry.Name}”。", null);
            if (!PathUtil.TryNormalize(raw, null, out string src, out string error))
                return new DropCheck(false, null, EntryDropBlock.InvalidSource, $"源项目路径无效：{error}", null);
            bool isDir = Directory.Exists(src);
            if (!isDir && !File.Exists(src))
                return new DropCheck(false, null, EntryDropBlock.MissingSource, $"找不到“{entry.Name}”。", null);
            if (PathUtil.IsDriveRoot(src))
                return new DropCheck(false, null, EntryDropBlock.InvalidSource, "无法移动或复制驱动器。", null);
            if (isDir && PathUtil.IsSameOrDescendant(target, src))
                return new DropCheck(false, null, EntryDropBlock.SelfOrDescendant,
                    copy ? $"不能将“{entry.Name}”复制到它自身或子文件夹中。" : $"不能将“{entry.Name}”移动到它自身或子文件夹中。", null);
            if (!copy && SameParent(src, target)) continue; // moving within the same folder is a no-op for this item
            sources.Add(src);
        }
        if (sources.Count == 0)
            return new DropCheck(false, null, EntryDropBlock.SameFolderNoop, "项目已在该文件夹中，无需移动。", null);

        string verb = copy ? "复制" : "移动";
        string folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(target));
        if (folderName.Length == 0) folderName = target;
        string count = sources.Count.ToString(CultureInfo.InvariantCulture);
        string message = sources.Count == entries.Count
            ? $"松开以{verb} {count} 项到“{folderName}”"
            : $"松开以{verb} {count} 项到“{folderName}”（{entries.Count - sources.Count} 项已在该文件夹中）";
        return new DropCheck(true, target, EntryDropBlock.None, message, sources.ToArray());
    }

    static bool IsVirtualLocation(string path) =>
        Locations.IsHome(path) || Locations.TryGetLibraryId(path, out _) || Locations.TryParseArchiveLocation(path, out _, out _);

    static bool SameParent(string normalizedSource, string normalizedTarget)
    {
        string? parent = Path.GetDirectoryName(normalizedSource);
        if (string.IsNullOrEmpty(parent)) return false;
        return string.Equals(Path.TrimEndingDirectorySeparator(parent), Path.TrimEndingDirectorySeparator(normalizedTarget), StringComparison.OrdinalIgnoreCase);
    }

    static string EntryIdleHint(bool copy) =>
        copy ? "拖到文件夹上以复制（松开 Ctrl 改为移动）" : "拖到文件夹上以移动（按住 Ctrl 复制，Esc 取消）";

    void EndEntryDragSession(bool suppressClick)
    {
        _entryDrag = null;
        ReleaseCapturedPointer();
        DragPointer.Value = default;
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
            Notify("已调整标签页顺序", NoticeKind.Success);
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
        bool leftDown = (buttons & PointerButtons.Left) != 0;
        if (_pendingEntryDrag is { } pendingEntry)
        {
            if (!leftDown) { _pendingEntryDrag = null; return; }
            if (Math.Max(Math.Abs(position.X - pendingEntry.Start.X), Math.Abs(position.Y - pendingEntry.Start.Y)) < EntryDragThresholdPx) return;
            _pendingEntryDrag = null;
            if (!BeginEntryDragCore(pendingEntry.Entry, pendingEntry.Start, modifiers, pendingEntry.PointerId)) return;
            UpdateDragPointer(position, modifiers);
            return;
        }
        if (_entryDrag is not null)
        {
            if (!leftDown) { CancelDragInternal(suppressClick: false); return; }
            UpdateDragPointer(position, modifiers);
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

    (string Path, bool IsFolder)? HitTestRow(Point position)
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
                return (path, string.Equals(cur.GetAttribute("data-row-kind"), "folder", StringComparison.OrdinalIgnoreCase));
            if (cur.Id == "app-root") break;
        }
        return null;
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
