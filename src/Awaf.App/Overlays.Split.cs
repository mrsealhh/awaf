using Awaf.Core;
using AwAUI.Svg;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Secondary-pane context menus for the dual-pane split view.</summary>
public sealed partial class ContextMenuOverlay
{
    static void BuildSecondaryEntryMenu(AwafStore store, ContextMenuState menu, NodeList items)
    {
        var entry = menu.Entry!;
        var targets = menu.Targets;
        bool multi = targets.Count > 1;
        bool single = targets.Count == 1;
        string displayName = single ? entry.DisplayName(store.ShowExtensions.Value) : $"{targets.Count} 个项目";
        string subtitle = single
            ? (entry.IsDirectory ? "右侧窗格 · 文件夹 · " + Formatting.RelativeDate(entry.Modified, DateTime.Now) : $"右侧窗格 · {entry.TypeName} · {Formatting.Size(entry.Size)}")
            : "右侧窗格 · 已选择 " + targets.Count + " 项";

        items.Add(new Div
        {
            Class = (ClassValue)"ctx-head",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)("ctx-head-icon tone-" + FileVisuals.Tone(entry.Kind)),
                    Children = [Ui.Glyph(single ? UiIcons.ForKind(entry.Kind) : UiIcons.Layers, "20px")],
                },
                new Div
                {
                    Class = (ClassValue)"ctx-head-text",
                    Children =
                    [
                        new Text(displayName) { Class = (ClassValue)"ctx-title" },
                        new Text(subtitle) { Class = (ClassValue)"ctx-sub" },
                    ],
                },
            ],
        });

        var quick = new Div { Class = (ClassValue)"ctx-quick" };
        quick.Children.Add(QuickButton(store, "ctx-q-cut", UiIcons.Scissors, "剪切", () => store.CopySecondarySelection(true)));
        quick.Children.Add(QuickButton(store, "ctx-q-copy", UiIcons.Copy, "复制", () => store.CopySecondarySelection(false)));
        quick.Children.Add(QuickButton(store, "ctx-q-rename", UiIcons.Pencil, "重命名", store.PromptRenameSecondary, disabled: multi || PathUtil.IsDriveRoot(entry.Path)));
        quick.Children.Add(QuickButton(store, "ctx-q-delete", UiIcons.Trash, "删除", () => store.DeleteSecondarySelection(false), danger: true));
        items.Add(quick);

        if (single)
        {
            items.Add(Item(store, "ctx-open", entry.IsDirectory ? "打开文件夹" : "打开", UiIcons.FolderOpen, () => _ = store.OpenSecondaryEntryAsync(entry), hint: "Enter"));
            if (entry.IsDirectory)
            {
                items.Add(Item(store, "ctx-open-tab", "在左侧新标签页中打开", UiIcons.FolderPlus, () => store.OpenLocationInNewTab(entry.Path)));
                items.Add(Item(store, "ctx-paste-into", "粘贴到此文件夹", UiIcons.Clipboard, () => _ = store.PasteIntoFolderAsync(entry.Path), disabled: store.Clipboard is null, hint: "Ctrl+V"));
                items.Add(Item(store, "ctx-paste-shortcut", "粘贴快捷方式到此文件夹", UiIcons.Link, () => _ = store.PasteShortcutsIntoFolderAsync(entry.Path), disabled: store.Clipboard is null));
            }
            else
            {
                items.Add(Item(store, "ctx-open-with", "打开方式...", UiIcons.ExternalLink, () => store.OpenWithDialog(entry.Path)));
            }
        }
        else
        {
            items.Add(Item(store, "ctx-copy-multi", $"复制 {targets.Count} 个项目", UiIcons.Copy, () => store.CopySecondarySelection(false), hint: "Ctrl+C"));
            items.Add(Item(store, "ctx-cut-multi", $"剪切 {targets.Count} 个项目", UiIcons.Scissors, () => store.CopySecondarySelection(true), hint: "Ctrl+X"));
        }

        if (single)
        {
            items.Add(Item(store, "ctx-copy-path", "复制完整路径", UiIcons.Link, () => store.CopyPathToClipboard(entry.Path)));
            items.Add(Item(store, "ctx-copy-path-quoted", "复制为路径", UiIcons.Copy, () => store.CopyQuotedPathToClipboard(entry.Path)));
            items.Add(Item(store, "ctx-explorer", "在文件资源管理器中显示", UiIcons.ExternalLink, () => store.RevealInExplorer(entry.Path)));
            if (entry.IsDirectory)
            {
                bool pinned = store.IsPinnedFavorite(entry.Path);
                items.Add(Item(store, "ctx-pin", pinned ? "从收藏取消固定" : "固定到收藏", UiIcons.Star, () =>
                {
                    if (pinned) store.UnpinFavorite(entry.Path); else store.PinFavorite(entry.Path);
                }));
            }
            items.Add(Item(store, "ctx-properties", "属性", UiIcons.Info, () => store.ShowProperties(entry), hint: "Alt+Enter"));
        }
        else
        {
            items.Add(Item(store, "ctx-copy-path", "复制所选路径", UiIcons.Link, () => store.CopyPathToClipboard(string.Join(Environment.NewLine, targets.Select(t => t.Path)))));
        }
        items.Add(Separator());
        items.Add(Item(store, "ctx-recycle", "移到回收站", UiIcons.Trash, () => store.DeleteSecondarySelection(false), hint: "Delete"));
        items.Add(Item(store, "ctx-delete-perm", "永久删除", UiIcons.Alert, () => store.DeleteSecondarySelection(true), danger: true, hint: "Shift+Delete"));
    }

    static void BuildSecondaryBackgroundMenu(AwafStore store, NodeList items)
    {
        string folder = store.SecondaryLocation;
        bool ready = !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder);
        items.Add(new Text("右侧窗格") { Class = (ClassValue)"ctx-section" });
        items.Add(new Text("新建") { Class = (ClassValue)"ctx-section" });
        items.Add(Item(store, "sec-bg-new-folder", "新建文件夹", UiIcons.FolderPlus, () => store.PromptNewFolderSecondary(), disabled: !ready, hint: "Ctrl+Shift+N"));
        items.Add(Item(store, "sec-bg-new-file", "新建文件", UiIcons.FilePlus, () => store.PromptNewFileSecondary(), disabled: !ready));
        items.Add(Item(store, "sec-bg-paste", "粘贴到右侧窗格", UiIcons.Clipboard, () => _ = store.PasteIntoFolderAsync(folder), disabled: store.Clipboard is null || !ready, hint: "Ctrl+V"));
        items.Add(Item(store, "sec-bg-paste-shortcut", "粘贴快捷方式到右侧窗格", UiIcons.Link, () => _ = store.PasteShortcutsIntoFolderAsync(folder), disabled: store.Clipboard is null || !ready));
        items.Add(Separator());
        items.Add(Item(store, "sec-bg-select-all", "全选", UiIcons.CheckCircle, store.SelectSecondaryAll, disabled: !ready, hint: "Ctrl+A"));
        items.Add(Item(store, "bg-invert-selection", "反向选择", UiIcons.Layers, store.InvertSelection, disabled: !ready || !store.CanInvertSelection, hint: "Ctrl+Shift+I"));
        items.Add(Item(store, "bg-select-none", "取消选择", UiIcons.Close, store.SelectNone, disabled: !ready || !store.CanSelectNone));
        items.Add(Item(store, "sec-bg-refresh", "刷新右侧窗格", UiIcons.Refresh, () => _ = store.SecondaryRefreshAsync(), hint: "F5"));
        items.Add(Item(store, "sec-bg-up", "返回上一级", UiIcons.ArrowUp, () => _ = store.SecondaryNavigateUpAsync(), disabled: !store.SecondaryCanGoUp));
        items.Add(Separator());
        items.Add(Item(store, "sec-bg-open-left", "在左侧窗格打开此文件夹", UiIcons.PanelLeft, () =>
        {
            if (!ready) return;
            store.ActivatePane(PaneSide.Primary);
            _ = store.NavigateAsync(folder);
        }, disabled: !ready));
        items.Add(Item(store, "sec-bg-terminal", "在终端中打开", UiIcons.Terminal, () => store.OpenInTerminal(folder), disabled: !ready));
        items.Add(Separator());
        items.Add(Item(store, "sec-bg-close", "关闭右侧窗格", UiIcons.Close, () => store.SetDualPaneEnabled(false)));
        items.Add(Separator());
        items.Add(Item(store, "sec-bg-shortcuts", "键盘快捷键", UiIcons.Keyboard, store.OpenShortcutsDialog, hint: "F1"));
    }
}
