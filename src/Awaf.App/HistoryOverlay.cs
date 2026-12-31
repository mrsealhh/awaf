using System.Globalization;
using AwAUI.Svg;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Presentation helpers for operation history rows.</summary>
public static class OperationHistoryDisplay
{
    public static string KindLabel(OperationKind kind) => kind switch
    {
        OperationKind.NewFolder => Awaf.Core.Loc.T("新建文件夹"),
        OperationKind.NewFile => Awaf.Core.Loc.T("新建文件"),
        OperationKind.Rename => Awaf.Core.Loc.T("重命名"),
        OperationKind.BatchRename => Awaf.Core.Loc.T("批量重命名"),
        OperationKind.Copy => Awaf.Core.Loc.T("复制"),
        OperationKind.Move => Awaf.Core.Loc.T("移动"),
        OperationKind.RecycleDelete => Awaf.Core.Loc.T("移到回收站"),
        OperationKind.Extract => Awaf.Core.Loc.T("解压"),
        OperationKind.Compress => Awaf.Core.Loc.T("压缩"),
        OperationKind.Shortcut => Awaf.Core.Loc.T("创建快捷方式"),
        _ => Awaf.Core.Loc.T("文件操作"),
    };

    public static SvgDocument KindGlyph(OperationKind kind) => kind switch
    {
        OperationKind.NewFolder => UiIcons.FolderPlus,
        OperationKind.NewFile => UiIcons.FilePlus,
        OperationKind.Rename => UiIcons.Pencil,
        OperationKind.BatchRename => UiIcons.Pencil,
        OperationKind.Copy => UiIcons.Copy,
        OperationKind.Move => UiIcons.ArrowRight,
        OperationKind.RecycleDelete => UiIcons.Trash,
        OperationKind.Extract => UiIcons.FolderOpen,
        OperationKind.Compress => UiIcons.Package,
        OperationKind.Shortcut => UiIcons.ExternalLink,
        _ => UiIcons.History,
    };

    public static string StateLabel(HistoryEntryState state) => state switch
    {
        HistoryEntryState.Undoable => Awaf.Core.Loc.T("可撤销"),
        HistoryEntryState.Redoable => Awaf.Core.Loc.T("可重做"),
        HistoryEntryState.Undone => Awaf.Core.Loc.T("已撤销"),
        HistoryEntryState.Applied => Awaf.Core.Loc.T("已应用"),
        _ => "",
    };

    public static string StateKey(HistoryEntryState state) => state switch
    {
        HistoryEntryState.Undoable => "undoable",
        HistoryEntryState.Redoable => "redoable",
        HistoryEntryState.Undone => "undone",
        _ => "applied",
    };
}

/// <summary>
/// Operation History overlay: the applied (undoable) stack and the undone (redoable) stack, newest first.
/// Opened with Ctrl+Shift+O, the palette or the status bar; supports Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z while open.
/// </summary>
public sealed class HistoryOverlay : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        if (!store.HistoryOpen.Value) return new Div();
        _ = store.HistoryVersion.Value;
        _ = store.UndoVersion.Value;
        _ = store.RedoVersion.Value;
        _ = store.KeymapVersion.Value;

        var entries = store.HistoryEntries;
        var undoEntries = entries.Where(e => e.State == HistoryEntryState.Undoable).ToArray();
        var redoEntries = entries.Where(e => e.State == HistoryEntryState.Redoable).ToArray();
        bool canUndo = store.CanUndo && undoEntries.Length > 0;
        bool canRedo = store.CanRedo && redoEntries.Length > 0;

        string summary = Awaf.Core.Loc.T($"可撤销 {undoEntries.Length} 项 · 可重做 {redoEntries.Length} 项 · 共 {entries.Count} 条历史记录");

        var undoButton = Ui.IconTextButton("history-undo", UiIcons.Undo, Awaf.Core.Loc.T("撤销"),
            e =>
            {
                e.StopPropagation();
                _ = store.UndoAsync();
            },
            "btn sm hist-head-btn", disabled: !canUndo,
            tooltip: canUndo ? Awaf.Core.Loc.T($"撤销：{store.UndoLabel} (Ctrl+Z)") : Awaf.Core.Loc.T("没有可撤销的操作"), iconSize: "12px");
        var redoButton = Ui.IconTextButton("history-redo", UiIcons.Redo, Awaf.Core.Loc.T("重做"),
            e =>
            {
                e.StopPropagation();
                _ = store.RedoAsync();
            },
            "btn sm hist-head-btn", disabled: !canRedo,
            tooltip: canRedo ? Awaf.Core.Loc.T($"重做：{store.RedoLabel} (Ctrl+Y)") : Awaf.Core.Loc.T("没有可重做的操作"), iconSize: "12px");

        var head = new Div
        {
            Class = (ClassValue)"hist-head",
            Children =
            [
                new Div { Class = (ClassValue)"hist-head-icon", Children = [Ui.Glyph(UiIcons.History, "18px")] },
                new Div
                {
                    Class = (ClassValue)"hist-head-text",
                    Children =
                    [
                        new Text(Awaf.Core.Loc.T("操作历史")) { Class = (ClassValue)"hist-title" },
                        new Text(summary) { Class = (ClassValue)"hist-sub", Id = "history-summary" },
                    ],
                },
                new Div { Class = (ClassValue)"flex-spacer" },
                new Div
                {
                    Class = (ClassValue)"hist-head-actions",
                    Children =
                    [
                        undoButton,
                        redoButton,
                        Ui.IconButton("history-close", UiIcons.Close, Awaf.Core.Loc.T("关闭操作历史 (Esc)"), e =>
                        {
                            e.StopPropagation();
                            store.CloseHistory();
                        }, "icon-btn hist-close", size: "15px"),
                    ],
                },
            ],
        };

        var body = new Div { Class = (ClassValue)"hist-body" };
        body.Attributes["role"] = "list";
        body.Children.Add(BuildSection("undo", Awaf.Core.Loc.T("可撤销"), Awaf.Core.Loc.T("应用后尚未撤销的操作 · 最新在前"), "Ctrl+Z", undoEntries, canUndo,
            Awaf.Core.Loc.T("没有可撤销的操作"), Awaf.Core.Loc.T("新建、重命名、复制、移动、压缩、解压或移到回收站后，会在这里留下记录。"), UiIcons.CheckCircle));
        body.Children.Add(BuildSection("redo", Awaf.Core.Loc.T("可重做"), Awaf.Core.Loc.T("已撤销、可重新执行的操作 · 最新在前"), "Ctrl+Y / Ctrl+Shift+Z", redoEntries, canRedo,
            Awaf.Core.Loc.T("没有可重做的操作"), Awaf.Core.Loc.T("按 Ctrl+Z 撤销上一步后，可以在这里按 Ctrl+Y 或 Ctrl+Shift+Z 重新执行。"), UiIcons.Redo));

        var foot = new Div
        {
            Class = (ClassValue)"hist-foot",
            Children =
            [
                new Text(Awaf.Core.Loc.T("Ctrl+Z 撤销 · Ctrl+Y / Ctrl+Shift+Z 重做")) { Class = (ClassValue)"hist-foot-hint hist-foot-key" },
                new Div { Class = (ClassValue)"flex-spacer" },
                new Text(Awaf.Core.Loc.T("执行新的文件操作会清空可重做记录")) { Class = (ClassValue)"hist-foot-hint" },
                new Text(store.EffectiveShortcutDisplay("history") + Awaf.Core.Loc.T(" 打开 / 关闭")) { Class = (ClassValue)"hist-foot-hint" },
                new Text(Awaf.Core.Loc.T("Esc 关闭")) { Class = (ClassValue)"hist-foot-hint hist-foot-key" },
            ],
        };

        var historyPanel = new Div
        {
            Id = "history-panel",
            Class = (ClassValue)"hist-panel",
            OnPointerDown = e => e.StopPropagation(),
            OnClick = e => e.StopPropagation(),
            OnKeyDown = e =>
            {
                // Portal surfaces live outside app-root, so focused History controls need a local key route.
                if (store.HandleShortcut(e))
                {
                    e.PreventDefault();
                    e.StopPropagation();
                }
            },
            Children = [head, body, foot],
        };
        historyPanel.Attributes["role"] = "dialog";
        historyPanel.Attributes["aria-modal"] = "true";
        historyPanel.Attributes["aria-label"] = Awaf.Core.Loc.T("操作历史");
        return new Div
        {
            Id = "history-overlay",
            Class = (ClassValue)(ThemeRuntime.ScopeClass(store) + " overlay-layer hist-backdrop"),
            OnPointerDown = _ => store.CloseHistory(),
            Children = [historyPanel],
        };
    }

    static Node BuildSection(
        string key,
        string title,
        string hint,
        string shortcut,
        IReadOnlyList<OperationHistoryEntry> entries,
        bool enabled,
        string emptyTitle,
        string emptySub,
        SvgDocument emptyIcon)
    {
        var section = new Div
        {
            Id = "history-" + key + "-section",
            Class = (ClassValue)("hist-section hist-section-" + key + (enabled ? "" : " is-empty")),
        };
        var head = new Div
        {
            Class = (ClassValue)"hist-section-head",
            Children =
            [
                new Div { Class = (ClassValue)("hist-section-dot hist-dot-" + key) },
                new Text(title) { Class = (ClassValue)"hist-section-title" },
                new Text(entries.Count.ToString(CultureInfo.InvariantCulture)) { Class = (ClassValue)"hist-section-count", Id = "history-" + key + "-count" },
                new Text(hint) { Class = (ClassValue)"hist-section-hint" },
            ],
        };
        head.Children.Add(new Div { Class = (ClassValue)"flex-spacer" });
        head.Children.Add(new Text(shortcut) { Class = (ClassValue)"hist-section-kbd" });
        section.Children.Add(head);

        if (entries.Count == 0)
        {
            section.Children.Add(new Div
            {
                Id = "history-" + key + "-empty",
                Class = (ClassValue)"hist-empty",
                Children =
                [
                    Ui.Glyph(emptyIcon, "20px", "hist-empty-icon"),
                    new Text(emptyTitle) { Class = (ClassValue)"hist-empty-title" },
                    new Text(emptySub) { Class = (ClassValue)"hist-empty-sub" },
                ],
            });
            return section;
        }

        foreach (var entry in entries) section.Children.Add(BuildRow(entry, key));
        return section;
    }

    static Node BuildRow(OperationHistoryEntry entry, string key)
    {
        string stateLabel = OperationHistoryDisplay.StateLabel(entry.State);
        string kindLabel = OperationHistoryDisplay.KindLabel(entry.Kind);
        string detail = string.IsNullOrWhiteSpace(entry.Detail) ? kindLabel : entry.Detail!;
        string time = entry.Timestamp.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        var row = new Div
        {
            Id = $"history-{key}-row-{entry.Id}",
            Key = $"history-{key}:{entry.Id}",
            Class = (ClassValue)("hist-row hist-row-" + key),
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"hist-row-icon",
                    Children = [Ui.Glyph(OperationHistoryDisplay.KindGlyph(entry.Kind), "15px")],
                },
                new Div
                {
                    Class = (ClassValue)"hist-row-main",
                    Children =
                    [
                        new Div
                        {
                            Class = (ClassValue)"hist-row-top",
                            Children =
                            [
                                new Text(entry.Label) { Class = (ClassValue)"hist-row-title" },
                                new Text(stateLabel) { Class = (ClassValue)("hist-pill hist-pill-" + OperationHistoryDisplay.StateKey(entry.State)) },
                                new Text(kindLabel) { Class = (ClassValue)"hist-row-kind" },
                            ],
                        },
                        new Div
                        {
                            Class = (ClassValue)"hist-row-meta",
                            Children =
                            [
                                new Text(detail) { Class = (ClassValue)"hist-row-detail" },
                                new Text(time) { Class = (ClassValue)"hist-row-time" },
                            ],
                        },
                    ],
                },
            ],
        };
        row.Attributes["title"] = $"{entry.Label}\n{detail}\n{entry.Timestamp:yyyy-MM-dd HH:mm:ss} · {stateLabel}";
        row.Attributes["role"] = "listitem";
        row.Attributes["aria-label"] = entry.Label + " · " + stateLabel;
        return row;
    }
}
