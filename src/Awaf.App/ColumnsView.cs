using Awaf.Core;
using AwAUI.Platform;
using AwAUI.Svg;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Miller-style Columns view: the current folder occupies column-0 and each selected directory opens
/// a child pane to the right. All persistent state and I/O live in <see cref="AwafStore"/>.
/// </summary>
public sealed class ColumnsView : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        _ = store.Listing.Value;
        _ = store.Search.Value;
        _ = store.Columns.Value;
        _ = store.SelectionVersion.Value;
        _ = store.ShowExtensions.Value;
        _ = store.ClipboardVersion.Value;
        _ = store.VisibleLimit.Value;
        _ = store.Filter.Value;
        _ = store.SortColumn.Value;
        _ = store.SortDescending.Value;
        _ = store.ShowHidden.Value;
        _ = store.FoldersFirst.Value;
        _ = store.DragVersion.Value;
        _ = store.Density.Value;
        _ = store.ColumnWindowVersion.Value;

        var rows = store.CurrentRows;
        int total = rows.Count;
        var rootWindow = store.GetColumnWindow(0);
        bool rootWindowed = rootWindow.Virtualized && rootWindow.Count < total && total > 0;
        int start = rootWindowed ? Math.Clamp(rootWindow.Start, 0, Math.Max(0, total - 1)) : 0;
        int count = rootWindowed ? Math.Min(rootWindow.Count, total - start) : total;
        bool search = store.Search.Value is not null;
        var columns = store.Columns.Value;
        string? rootTrail = !search && columns.Panes.Count > 0 ? columns.Panes[0].Path : null;

        var strip = new Div { Class = (ClassValue)"columns-strip" };

        var root = new Div { Id = "column-0", Class = (ClassValue)("column-pane is-root" + store.DropZoneClass(store.CurrentFolder)) };
        root.Attributes["role"] = "listbox";
        root.Attributes["aria-label"] = Awaf.Core.Loc.T("文件列表");
        root.Attributes["aria-multiselectable"] = "true";
        if (!string.IsNullOrEmpty(store.CurrentFolder)) root.Attributes["data-drop-path"] = store.CurrentFolder;
        var rootScroll = new Div
        {
            Key = "column-scroll-0",
            Class = (ClassValue)"column-scroll",
            ScrollController = store.ColumnScrollController(0),
            OnScroll = e => store.HandleColumnScroll(0, e.Offset.Y),
        };
        rootScroll.Attributes["role"] = "presentation";
        if (rootWindowed) rootScroll.Children.Add(BuildColumnSpacer("column-0-window-top", rootWindow.TopSpacerPx));
        for (int i = start; i < start + count; i++)
            rootScroll.Children.Add(BuildRow(store, rows[i], i, columnIndex: 0, rootTrail));
        if (rootWindowed) rootScroll.Children.Add(BuildColumnSpacer("column-0-window-bottom", rootWindow.BottomSpacerPx));
        root.Children.Add(rootScroll);
        strip.Children.Add(root);

        if (!search)
        {
            var panes = columns.Panes;
            for (int p = 0; p < panes.Count; p++)
            {
                int columnIndex = p + 1;
                string? nextTrail = p + 1 < panes.Count ? panes[p + 1].Path : null;
                strip.Children.Add(BuildChildPane(store, panes[p], columnIndex, nextTrail));
            }
            if (columns.AtCap) strip.Children.Add(BuildCapNote());
        }

        var outer = new Div
        {
            Class = (ClassValue)"columns-scroll",
            Children = [strip],
            OnClick = e =>
            {
                if (!ReferenceEquals(e.Target, e.CurrentTarget)) return;
                store.ClearSelection();
            },
            OnPointerDown = e =>
            {
                if (e.Button != PointerButtons.Right) return;
                if (!ReferenceEquals(e.Target, e.CurrentTarget)) return;
                e.PreventDefault();
                e.StopPropagation();
                store.OpenBackgroundContextMenu(e.Position.X, e.Position.Y);
            },
        };
        outer.Attributes["data-drop-background"] = "columns";
        return outer;
    }

    static Div BuildChildPane(AwafStore store, ColumnPane pane, int columnIndex, string? nextTrail)
    {
        string name = PathUtil.GetDisplayName(pane.Path);
        string countText = pane.Loading
            ? Awaf.Core.Loc.T("读取中")
            : pane.Error is not null
                ? Awaf.Core.Loc.T("不可用")
                : pane.TotalCount > pane.Entries.Count
                    ? $"{Formatting.Count(pane.Entries.Count)}/{Formatting.Count(pane.TotalCount)}"
                    : Awaf.Core.Loc.T($"{Formatting.Count(pane.Entries.Count)} 项");

        var head = new Div
        {
            Class = (ClassValue)"column-pane-head",
            Children =
            [
                Ui.Glyph(UiIcons.FolderOpen, "13px", "column-pane-head-icon"),
                new Text(name) { Class = (ClassValue)"column-pane-title" },
                new Text(countText) { Class = (ClassValue)"column-pane-count" },
            ],
        };
        head.Attributes["title"] = pane.Path;

        string cls = Ui.Cx(("column-pane", true), ("is-child", true), ("is-loading", pane.Loading), ("is-error", pane.Error is not null)) + store.DropZoneClass(pane.Path);
        var div = new Div
        {
            Id = "column-" + columnIndex,
            Key = "col:" + columnIndex + ":" + pane.Path,
            Class = (ClassValue)cls,
            Children = [head],
        };
        div.Attributes["data-drop-path"] = pane.Path;

        if (pane.Loading)
        {
            div.Children.Add(BuildPaneState($"column-{columnIndex}-loading", UiIcons.Refresh, Awaf.Core.Loc.T("正在读取文件夹…"), null, loading: true));
        }
        else if (pane.Error is not null)
        {
            div.Children.Add(BuildPaneState($"column-{columnIndex}-error", UiIcons.Alert, Awaf.Core.Loc.T("无法访问此文件夹"), pane.Error, error: true));
        }
        else if (pane.Entries.Count == 0)
        {
            div.Children.Add(BuildPaneState($"column-{columnIndex}-empty", UiIcons.FolderOpen, Awaf.Core.Loc.T("此文件夹为空"), Awaf.Core.Loc.T("没有可显示的项目")));
        }
        else
        {
            int paneTotal = pane.Entries.Count;
            var paneWindow = store.GetColumnWindow(columnIndex);
            bool paneWindowed = paneWindow.Virtualized && paneWindow.Count < paneTotal && paneTotal > 0;
            int paneStart = paneWindowed ? Math.Clamp(paneWindow.Start, 0, Math.Max(0, paneTotal - 1)) : 0;
            int paneCount = paneWindowed ? Math.Min(paneWindow.Count, paneTotal - paneStart) : paneTotal;
            var scroll = new Div
            {
                Key = "column-scroll-" + columnIndex + ":" + pane.Path,
                Class = (ClassValue)"column-scroll",
                ScrollController = store.ColumnScrollController(columnIndex),
                OnScroll = e => store.HandleColumnScroll(columnIndex, e.Offset.Y),
            };
            scroll.Attributes["role"] = "listbox";
            scroll.Attributes["aria-label"] = name;
            scroll.Attributes["aria-multiselectable"] = "true";
            if (paneWindowed) scroll.Children.Add(BuildColumnSpacer($"column-{columnIndex}-window-top", paneWindow.TopSpacerPx));
            for (int i = paneStart; i < paneStart + paneCount; i++)
                scroll.Children.Add(BuildRow(store, pane.Entries[i], i, columnIndex, nextTrail));
            if (paneWindowed) scroll.Children.Add(BuildColumnSpacer($"column-{columnIndex}-window-bottom", paneWindow.BottomSpacerPx));
            if (pane.Truncated)
            {
                scroll.Children.Add(new Div
                {
                    Id = $"column-{columnIndex}-truncated",
                    Class = (ClassValue)"column-truncated",
                    Children = [new Text(Awaf.Core.Loc.T($"仅显示前 {Formatting.Count(pane.Entries.Count)} 项，共 {Formatting.Count(pane.TotalCount)} 项"))],
                });
            }
            div.Children.Add(scroll);
        }

        return div;
    }

    static Div BuildColumnSpacer(string id, double height) => new()
    {
        Id = id,
        Class = (ClassValue)"file-window-spacer column-window-spacer",
        Style = VirtualWindowMath.PixelStyle(height),
    };

    static Div BuildRow(AwafStore store, FileEntry entry, int rowIndex, int columnIndex, string? trailPath)
    {
        bool selected = store.IsSelected(entry.Path);
        bool cut = store.IsCut(entry.Path);
        bool trail = !selected && entry.IsDirectory && !string.IsNullOrEmpty(trailPath) &&
            string.Equals(entry.Path, trailPath, StringComparison.OrdinalIgnoreCase);
        string cls = Ui.Cx(("column-row", true), ("is-selected", selected), ("is-cut", cut), ("is-trail", trail)) + store.RowDragClass(entry.Path);
        string display = entry.DisplayName(store.ShowExtensions.Value);

        var children = new NodeList
        {
            new Div
            {
                Class = (ClassValue)("column-row-icon tone-" + FileVisuals.Tone(entry.Kind)),
                Children = [Ui.Glyph(UiIcons.ForKind(entry.Kind), "13px")],
            },
            new Text(display) { Class = (ClassValue)"column-row-name" },
        };
        if (entry.IsReparsePoint) children.Add(Ui.Glyph(UiIcons.Link, "11px", "column-row-link"));
        if (cut) children.Add(new Text(Awaf.Core.Loc.T("剪切")) { Class = (ClassValue)"cut-pill" });
        if (entry.IsDirectory) children.Add(Ui.Glyph(UiIcons.ChevronRight, "12px", "column-row-chevron"));

        var row = new Div
        {
            Id = $"column-{columnIndex}-row-{rowIndex}",
            Key = "colrow:" + columnIndex + ":" + entry.Path,
            Class = (ClassValue)cls,
            Children = children,
        };
        row.Attributes["role"] = "option";
        row.Attributes["aria-selected"] = selected ? "true" : "false";
        row.Attributes["aria-label"] = display;
        row.Attributes["data-path"] = entry.Path;
        row.Attributes["data-row-path"] = entry.Path;
        row.Attributes["data-row-kind"] = entry.IsDirectory ? "folder" : "file";
        row.Attributes["title"] = entry.Path + (string.IsNullOrEmpty(entry.LinkTarget) ? "" : "\n→ " + entry.LinkTarget);

        row.OnClick = e =>
        {
            e.StopPropagation();
            if (store.ConsumeDragClickSuppression()) return;
            bool open = store.HandleColumnRowClick(entry, columnIndex, rowIndex, e.Modifiers);
            if (open) _ = store.OpenEntryAsync(entry);
            else store.FocusListSoon();
        };
        row.OnPointerDown = e =>
        {
            if (e.Button == PointerButtons.Right)
            {
                e.PreventDefault();
                e.StopPropagation();
                store.OpenRowContextMenu(entry, e.Position.X, e.Position.Y);
                return;
            }
            if (e.Button == PointerButtons.Left && !AwafStore.IsInteractivePointerTarget(e.Target))
            {
                if ((e.Modifiers & (KeyModifiers.Control | KeyModifiers.Shift)) == 0)
                    store.SelectForDrag(entry);
                store.ArmEntryDrag(entry, e.Position, e.PointerId);
            }
        };
        return row;
    }

    static Div BuildPaneState(string id, SvgDocument icon, string title, string? detail, bool loading = false, bool error = false)
    {
        var children = new NodeList();
        if (loading)
        {
            children.Add(new Div { Class = (ClassValue)"column-spinner" });
            if (!string.IsNullOrEmpty(title)) children.Add(new Text(title) { Class = (ClassValue)"column-state-title" });
        }
        else
        {
            children.Add(new Div
            {
                Class = (ClassValue)("column-state-icon" + (error ? " is-error" : "")),
                Children = [Ui.Glyph(icon, "17px")],
            });
            children.Add(new Text(title) { Class = (ClassValue)"column-state-title" });
            if (!string.IsNullOrEmpty(detail)) children.Add(new Text(detail!) { Class = (ClassValue)"column-state-detail" });
        }
        return new Div { Id = id, Class = (ClassValue)"column-state", Children = children };
    }

    static Div BuildCapNote()
    {
        return new Div
        {
            Id = "columns-cap",
            Class = (ClassValue)"column-cap",
            Children =
            [
                new Div { Class = (ClassValue)"column-cap-icon", Children = [Ui.Glyph(UiIcons.Columns, "18px")] },
                new Text(Awaf.Core.Loc.T("已显示 5 列")) { Class = (ClassValue)"column-cap-title" },
                new Text(Awaf.Core.Loc.T("列数已达上限；双击文件夹可在当前标签页继续浏览。")) { Class = (ClassValue)"column-cap-detail" },
            ],
        };
    }
}
