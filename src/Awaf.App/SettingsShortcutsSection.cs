using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;
using CoreKeyGesture = Awaf.Core.KeyGesture;

namespace Awaf.App;

public sealed partial class SettingsOverlay
{
    static Node BuildShortcutsSection(AwafStore store)
    {
        _ = store.KeymapVersion.Value;
        _ = store.KeymapCapturingAction.Value;
        _ = store.KeymapStatus.Value;
        _ = store.KeymapStatusIsError.Value;
        string? capturingId = store.KeymapCapturingAction.Value;
        bool statusIsError = store.KeymapStatusIsError.Value;

        var section = new Div
        {
            Id = "settings-shortcuts-section",
            Class = (ClassValue)("set-section keymap-section" + (capturingId is null ? "" : " keymap-capturing")),
        };
        var head = new Div
        {
            Class = (ClassValue)"set-section-head keymap-head",
            Children =
            [
                new Text(Awaf.Core.Loc.T("快捷键")) { Class = (ClassValue)"set-section-title" },
                new Text("KEYBOARD SHORTCUTS") { Class = (ClassValue)"set-section-tag" },
                new Div { Class = (ClassValue)"flex-spacer" },
                Ui.Button("keymap-reset-all", Awaf.Core.Loc.T("全部重置"), e =>
                {
                    e.StopPropagation();
                    store.ResetAllShortcuts();
                }, "btn sm keymap-reset-all", disabled: !store.HasShortcutOverrides, tooltip: Awaf.Core.Loc.T("恢复所有可重映射快捷键的默认按键")),
            ],
        };
        section.Children.Add(head);
        section.Children.Add(new Text(Awaf.Core.Loc.T("点击按键胶囊后按下新的组合键；Esc 取消。支持 Ctrl / Alt / Shift 搭配字母、数字、标点，以及 F1–F12、Delete、Space。Enter、Esc、方向键等保留键仅用于编辑或浮层操作，不参与全局重映射。"))
        {
            Class = (ClassValue)"set-desc keymap-desc",
        });

        string statusText = store.KeymapStatus.Value;
        if (statusText.Length == 0 && capturingId is not null && ShortcutCatalog.TryGet(capturingId, out var capturingAction))
            statusText = Awaf.Core.Loc.T($"正在录制「{capturingAction.Label}」：请按下新快捷键… (Esc 取消)");
        if (statusText.Length == 0) statusText = Awaf.Core.Loc.T("点击按键胶囊即可重新录制；修改会立即保存。");
        var status = new Text(statusText)
        {
            Id = "keymap-status",
            Class = (ClassValue)("keymap-status" + (statusIsError ? " is-error" : "")),
        };
        status.Attributes["role"] = "status";
        status.Attributes["aria-live"] = "polite";
        status.Attributes["aria-label"] = Awaf.Core.Loc.T("快捷键状态");
        section.Children.Add(status);

        foreach (var group in ShortcutCatalog.Groups)
        {
            var actions = new List<ShortcutAction>();
            foreach (var action in ShortcutCatalog.Actions)
                if (action.Group == group) actions.Add(action);
            if (actions.Count == 0) continue;

            var groupBlock = new Div
            {
                Id = "keymap-group-" + group.ToString().ToLowerInvariant(),
                Class = (ClassValue)"keymap-group",
            };
            groupBlock.Children.Add(new Div
            {
                Class = (ClassValue)"keymap-group-head",
                Children =
                [
                    new Text(ShortcutCatalog.GroupLabel(group)) { Class = (ClassValue)"keymap-group-title" },
                    new Text(ShortcutCatalog.GroupTag(group)) { Class = (ClassValue)"keymap-group-tag" },
                ],
            });
            var grid = new Div { Class = (ClassValue)"keymap-group-rows" };
            foreach (var action in actions) grid.Children.Add(BuildShortcutRow(store, action));
            groupBlock.Children.Add(grid);
            section.Children.Add(groupBlock);
        }
        return section;
    }

    static Node BuildShortcutRow(AwafStore store, ShortcutAction action)
    {
        bool capturing = string.Equals(store.KeymapCapturingAction.Value, action.Id, StringComparison.OrdinalIgnoreCase);
        bool custom = store.IsShortcutOverridden(action.Id);
        string display = store.EffectiveShortcutDisplay(action.Id);
        string defaultDisplay = CoreKeyGesture.FormatDisplay(action.DefaultGesture);

        var labelColumn = new Div { Class = (ClassValue)"keymap-label-col" };
        labelColumn.Children.Add(new Text(action.Label) { Class = (ClassValue)"keymap-label" });
        if (custom)
            labelColumn.Children.Add(new Text(Awaf.Core.Loc.T("默认 ") + defaultDisplay) { Class = (ClassValue)"keymap-default-hint" });

        string aliasHint = "";
        foreach (string alias in action.FixedAliases)
        {
            string aliasDisplay = CoreKeyGesture.TryNormalize(alias, out string aliasNormalized, out _)
                ? CoreKeyGesture.FormatDisplay(aliasNormalized)
                : alias;
            aliasHint += (aliasHint.Length > 0 ? " / " : "") + aliasDisplay;
        }
        string tooltip = capturing
            ? Awaf.Core.Loc.T($"正在录制「{action.Label}」：请按下新快捷键，Esc 取消")
            : Awaf.Core.Loc.T($"录制「{action.Label}」快捷键，当前 {display}") + (aliasHint.Length > 0 ? Awaf.Core.Loc.T("；固定别名 ") + aliasHint : "");

        var record = Ui.Button("keymap-record-" + action.Id, capturing ? Awaf.Core.Loc.T("请按下新快捷键… (Esc 取消)") : display, e =>
        {
            e.StopPropagation();
            store.BeginShortcutCapture(action.Id);
        }, "btn sm keymap-pill" + (capturing ? " is-capturing" : "") + (custom ? " is-custom" : ""), tooltip: tooltip);
        record.Attributes["aria-label"] = capturing
            ? Awaf.Core.Loc.T($"正在录制「{action.Label}」：请按下新快捷键，Esc 取消")
            : Awaf.Core.Loc.T($"录制快捷键「{action.Label}」，当前 {display}");
        record.Attributes["aria-pressed"] = capturing ? "true" : "false";
        record.Attributes["aria-keyshortcuts"] = store.EffectiveShortcut(action.Id);

        var reset = Ui.IconButton("keymap-reset-" + action.Id, UiIcons.RotateCcw, Awaf.Core.Loc.T($"恢复默认 ({defaultDisplay})"), e =>
        {
            e.StopPropagation();
            store.ResetShortcut(action.Id);
        }, "icon-btn keymap-reset", size: "12px");

        var row = new Div
        {
            Id = "keymap-row-" + action.Id,
            Class = (ClassValue)("keymap-row" + (capturing ? " is-capturing keymap-capturing" : "") + (custom ? " is-custom" : "")),
            Children =
            [
                labelColumn,
                new Div { Class = (ClassValue)"flex-spacer" },
                record,
                reset,
            ],
        };
        row.Attributes["role"] = "group";
        row.Attributes["aria-label"] = action.Label + "：" + display;
        return row;
    }
}
