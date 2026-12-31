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
        string displayName = single ? entry.DisplayName(store.ShowExtensions.Value) : Awaf.Core.Loc.T($"{targets.Count} 个项目");
        string subtitle = single
            ? (entry.IsDirectory ? Awaf.Core.Loc.T("右侧窗格 · 文件夹 · ") + Formatting.RelativeDate(entry.Modified, DateTime.Now) : Awaf.Core.Loc.T($"右侧窗格 · {entry.TypeName} · {Formatting.Size(entry.Size)}"))
            : Awaf.Core.Loc.T("右侧窗格 · 已选择 ") + targets.Count + Awaf.Core.Loc.T(" 项");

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
        quick.Children.Add(QuickButton(store, "ctx-q-cut", UiIcons.Scissors, Awaf.Core.Loc.T("剪切"), () => store.CopySecondarySelection(true)));
        quick.Children.Add(QuickButton(store, "ctx-q-copy", UiIcons.Copy, Awaf.Core.Loc.T("复制"), () => store.CopySecondarySelection(false)));
        quick.Children.Add(QuickButton(store, "ctx-q-rename", UiIcons.Pencil, Awaf.Core.Loc.T("重命名"), store.PromptRenameSecondary, disabled: multi || PathUtil.IsDriveRoot(entry.Path)));
        quick.Children.Add(QuickButton(store, "ctx-q-delete", UiIcons.Trash, Awaf.Core.Loc.T("删除"), () => store.DeleteSecondarySelection(false), danger: true));
        items.Add(quick);

        if (single)
        {
            items.Add(Item(store, "ctx-open", entry.IsDirectory ? Awaf.Core.Loc.T("打开文件夹") : Awaf.Core.Loc.T("打开"), UiIcons.FolderOpen, () => _ = store.OpenSecondaryEntryAsync(entry), hint: "Enter"));
            if (entry.IsDirectory)
            {
                items.Add(Item(store, "ctx-open-tab", Awaf.Core.Loc.T("在左侧新标签页中打开"), UiIcons.FolderPlus, () => store.OpenLocationInNewTab(entry.Path)));
                items.Add(Item(store, "ctx-paste-into", Awaf.Core.Loc.T("粘贴到此文件夹"), UiIcons.Clipboard, () => _ = store.PasteIntoFolderAsync(entry.Path), disabled: store.Clipboard is null, hint: "Ctrl+V"));
                items.Add(Item(store, "ctx-paste-shortcut", Awaf.Core.Loc.T("粘贴快捷方式到此文件夹"), UiIcons.Link, () => _ = store.PasteShortcutsIntoFolderAsync(entry.Path), disabled: store.Clipboard is null));
            }
            else
            {
                items.Add(Item(store, "ctx-open-with", Awaf.Core.Loc.T("打开方式..."), UiIcons.ExternalLink, () => store.OpenWithDialog(entry.Path)));
            }
        }
        else
        {
            items.Add(Item(store, "ctx-copy-multi", Awaf.Core.Loc.T($"复制 {targets.Count} 个项目"), UiIcons.Copy, () => store.CopySecondarySelection(false), hint: "Ctrl+C"));
            items.Add(Item(store, "ctx-cut-multi", Awaf.Core.Loc.T($"剪切 {targets.Count} 个项目"), UiIcons.Scissors, () => store.CopySecondarySelection(true), hint: "Ctrl+X"));
        }

        if (single)
        {
            items.Add(Item(store, "ctx-copy-path", Awaf.Core.Loc.T("复制完整路径"), UiIcons.Link, () => store.CopyPathToClipboard(entry.Path)));
            items.Add(Item(store, "ctx-copy-path-quoted", Awaf.Core.Loc.T("复制为路径"), UiIcons.Copy, () => store.CopyQuotedPathToClipboard(entry.Path)));
            items.Add(Item(store, "ctx-explorer", Awaf.Core.Loc.T("在文件资源管理器中显示"), UiIcons.ExternalLink, () => store.RevealInExplorer(entry.Path)));
            if (entry.IsDirectory)
            {
                bool pinned = store.IsPinnedFavorite(entry.Path);
                items.Add(Item(store, "ctx-pin", pinned ? Awaf.Core.Loc.T("从收藏取消固定") : Awaf.Core.Loc.T("固定到收藏"), UiIcons.Star, () =>
                {
                    if (pinned) store.UnpinFavorite(entry.Path); else store.PinFavorite(entry.Path);
                }));
            }
            items.Add(Item(store, "ctx-properties", Awaf.Core.Loc.T("属性"), UiIcons.Info, () => store.ShowProperties(entry), hint: "Alt+Enter"));
        }
        else
        {
            items.Add(Item(store, "ctx-copy-path", Awaf.Core.Loc.T("复制所选路径"), UiIcons.Link, () => store.CopyPathToClipboard(string.Join(Environment.NewLine, targets.Select(t => t.Path)))));
        }
        items.Add(Separator());
        items.Add(Item(store, "ctx-recycle", Awaf.Core.Loc.T("移到回收站"), UiIcons.Trash, () => store.DeleteSecondarySelection(false), hint: "Delete"));
        items.Add(Item(store, "ctx-delete-perm", Awaf.Core.Loc.T("永久删除"), UiIcons.Alert, () => store.DeleteSecondarySelection(true), danger: true, hint: "Shift+Delete"));
    }

    static void BuildSecondaryBackgroundMenu(AwafStore store, NodeList items)
    {
        string folder = store.SecondaryLocation;
        bool ready = !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder);
        items.Add(new Text(Awaf.Core.Loc.T("右侧窗格")) { Class = (ClassValue)"ctx-section" });
        items.Add(new Text(Awaf.Core.Loc.T("新建")) { Class = (ClassValue)"ctx-section" });
        items.Add(Item(store, "sec-bg-new-folder", Awaf.Core.Loc.T("新建文件夹"), UiIcons.FolderPlus, () => store.PromptNewFolderSecondary(), disabled: !ready, hint: "Ctrl+Shift+N"));
        items.Add(Item(store, "sec-bg-new-file", Awaf.Core.Loc.T("新建文件"), UiIcons.FilePlus, () => store.PromptNewFileSecondary(), disabled: !ready));
        items.Add(Item(store, "sec-bg-paste", Awaf.Core.Loc.T("粘贴到右侧窗格"), UiIcons.Clipboard, () => _ = store.PasteIntoFolderAsync(folder), disabled: store.Clipboard is null || !ready, hint: "Ctrl+V"));
        items.Add(Item(store, "sec-bg-paste-shortcut", Awaf.Core.Loc.T("粘贴快捷方式到右侧窗格"), UiIcons.Link, () => _ = store.PasteShortcutsIntoFolderAsync(folder), disabled: store.Clipboard is null || !ready));
        items.Add(Separator());
        items.Add(Item(store, "sec-bg-select-all", Awaf.Core.Loc.T("全选"), UiIcons.CheckCircle, store.SelectSecondaryAll, disabled: !ready, hint: "Ctrl+A"));
        items.Add(Item(store, "bg-invert-selection", Awaf.Core.Loc.T("反向选择"), UiIcons.Layers, store.InvertSelection, disabled: !ready || !store.CanInvertSelection, hint: "Ctrl+Shift+I"));
        items.Add(Item(store, "bg-select-none", Awaf.Core.Loc.T("取消选择"), UiIcons.Close, store.SelectNone, disabled: !ready || !store.CanSelectNone));
        items.Add(Item(store, "sec-bg-refresh", Awaf.Core.Loc.T("刷新右侧窗格"), UiIcons.Refresh, () => _ = store.SecondaryRefreshAsync(), hint: "F5"));
        items.Add(Item(store, "sec-bg-up", Awaf.Core.Loc.T("返回上一级"), UiIcons.ArrowUp, () => _ = store.SecondaryNavigateUpAsync(), disabled: !store.SecondaryCanGoUp));
        items.Add(Separator());
        items.Add(Item(store, "sec-bg-open-left", Awaf.Core.Loc.T("在左侧窗格打开此文件夹"), UiIcons.PanelLeft, () =>
        {
            if (!ready) return;
            store.ActivatePane(PaneSide.Primary);
            _ = store.NavigateAsync(folder);
        }, disabled: !ready));
        items.Add(Item(store, "sec-bg-terminal", Awaf.Core.Loc.T("在终端中打开"), UiIcons.Terminal, () => store.OpenInTerminal(folder), disabled: !ready));
        items.Add(Separator());
        items.Add(Item(store, "sec-bg-close", Awaf.Core.Loc.T("关闭右侧窗格"), UiIcons.Close, () => store.SetDualPaneEnabled(false)));
        items.Add(Separator());
        items.Add(Item(store, "sec-bg-shortcuts", Awaf.Core.Loc.T("键盘快捷键"), UiIcons.Keyboard, store.OpenShortcutsDialog, hint: "F1"));
    }
}
