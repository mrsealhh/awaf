using System.Globalization;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Fixed, click-through drag feedback layer. Reads drag structural state (DragVersion) and the pointer
/// position (DragPointer) so only this small component rebuilds while dragging.
/// </summary>
public sealed class DragLayerView : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        _ = store.DragVersion.Value;
        var pointer = store.DragPointer.Value;
        bool draggingEntries = store.IsDraggingEntries;
        bool draggingTabs = store.IsDraggingTabs;
        var layer = new Div
        {
            Id = "drag-layer",
            Class = (ClassValue)"drag-layer",
            Style = draggingEntries || draggingTabs ? "pointer-events:none;" : "display:none;pointer-events:none;",
        };
        if (!draggingEntries && !draggingTabs) return layer;

        string left = (pointer.X + 14).ToString("0.##", CultureInfo.InvariantCulture);
        string top = (pointer.Y + 16).ToString("0.##", CultureInfo.InvariantCulture);
        if (draggingEntries)
        {
            var entries = store.DragEntries;
            bool copy = store.DragCopy;
            bool shortcut = store.DragShortcut;
            bool valid = store.DragTargetPath is not null;
            bool invalid = !valid && store.DragHoverInvalid;
            FileEntry? single = entries.Count == 1 ? entries[0] : null;
            string title = single is not null
                ? single.Name
                : Awaf.Core.Loc.T($"{entries.Count.ToString(CultureInfo.InvariantCulture)} 个项目");
            string ghostClass = "drag-ghost" + ((copy || shortcut) ? " is-copy" : "") + (valid ? " is-valid-target" : invalid ? " is-invalid" : "");
            var ghost = new Div
            {
                Id = "drag-ghost",
                Class = (ClassValue)ghostClass,
                Style = $"left:{left}px;top:{top}px;",
                Children =
                [
                    new Div
                    {
                        Class = (ClassValue)"drag-ghost-head",
                        Children =
                        [
                            new Div
                            {
                                Class = (ClassValue)("drag-ghost-icon tone-" + FileVisuals.Tone(single?.Kind ?? FileKind.Folder)),
                                Children = [Ui.Glyph(UiIcons.ForKind(single?.Kind ?? FileKind.Folder), "15px")],
                            },
                            new Text(title) { Class = (ClassValue)"drag-ghost-title" },
                            new Div
                            {
                                Class = (ClassValue)("drag-ghost-badge" + ((copy || shortcut) ? " is-copy" : "")),
                                Children = [new Text(shortcut ? Awaf.Core.Loc.T("快捷方式") : copy ? Awaf.Core.Loc.T("复制") : Awaf.Core.Loc.T("移动"))],
                            },
                        ],
                    },
                    new Div
                    {
                        Class = (ClassValue)("drop-indicator" + (valid ? " is-target" : invalid ? " is-invalid" : "")),
                        Children = [new Text(store.DragHint)],
                    },
                ],
            };
            layer.Children.Add(ghost);
            return layer;
        }

        // Live tab reorder: ghost chip follows the pointer; the dragged tab row carries is-tab-dragging.
        layer.Children.Add(new Div
        {
            Id = "drag-ghost",
            Class = (ClassValue)"drag-ghost tab-drag-ghost is-valid-target",
            Style = $"left:{left}px;top:{top}px;",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"drag-ghost-head",
                    Children =
                    [
                        new Div
                        {
                            Class = (ClassValue)"drag-ghost-icon tone-teal",
                            Children = [Ui.Glyph(UiIcons.PanelLeft, "15px")],
                        },
                        new Text(store.TabDragTitle) { Class = (ClassValue)"drag-ghost-title" },
                    ],
                },
                new Div
                {
                    Class = (ClassValue)"drop-indicator is-target",
                    Children = [new Text(Awaf.Core.Loc.T("松开以调整标签页顺序"))],
                },
            ],
        });
        return layer;
    }
}
