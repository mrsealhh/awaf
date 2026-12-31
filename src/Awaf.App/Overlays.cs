using System.Globalization;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;
using AwAUI.Svg;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Bottom-center toast with optional undo action.</summary>
public sealed class ToastView : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        var notice = store.Notice.Value;
        if (notice is null) return new Div();
        var (icon, tone) = notice.Kind switch
        {
            NoticeKind.Success => (UiIcons.CheckCircle, "success"),
            NoticeKind.Warning => (UiIcons.Alert, "warning"),
            NoticeKind.Error => (UiIcons.AlertCircle, "error"),
            _ => (UiIcons.InfoCircle, "info"),
        };
        var children = new NodeList
        {
            Ui.Glyph(icon, "17px", "toast-icon"),
            new Text(notice.Text) { Class = (ClassValue)"toast-text" },
        };
        if (notice.ActionLabel is not null && notice.Action is not null)
        {
            var action = notice.Action;
            children.Add(Ui.Button("toast-action", notice.ActionLabel, _ =>
            {
                store.DismissNotice();
                action();
            }, "btn sm toast-action-btn"));
        }
        children.Add(Ui.IconButton("toast-close", UiIcons.Close, Awaf.Core.Loc.T("关闭提示"), _ => store.DismissNotice(), "icon-btn toast-close", size: "12px"));
        var toast = new Div
        {
            Id = "toast",
            Class = (ClassValue)("toast tone-" + tone),
            Children = children,
        };
        toast.Attributes["role"] = "status";
        toast.Attributes["aria-live"] = "polite";
        toast.Attributes["aria-atomic"] = "true";
        var layer = new Div
        {
            Class = (ClassValue)"toast-layer",
            Children = [toast],
        };
        layer.Attributes["role"] = "status";
        layer.Attributes["aria-live"] = "polite";
        return layer;
    }
}

/// <summary>Ctrl+K command palette with fuzzy substring matching across commands, places and drives.</summary>
public sealed class CommandPaletteOverlay : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        string query = store.CommandQuery.Value;
        int selectedIndex = store.CommandIndex.Value;
        _ = store.CommandVersion.Value;
        _ = store.KeymapVersion.Value;
        var items = store.BuildPaletteItems(query);
        if (items.Count > 0) selectedIndex = Math.Clamp(selectedIndex, 0, items.Count - 1);

        var commandInput = new Input
        {
            Id = "cmdk-input",
            Ref = store.CommandInputRef,
            Class = (ClassValue)"cmdk-input",
            Value = query,
            Placeholder = Awaf.Core.Loc.T("输入命令、位置或驱动器…"),
            OnInput = e => store.SetCommandQuery(e.Value),
            OnSubmit = _ => store.ExecuteSelectedPaletteItem(),
            OnKeyDown = e =>
            {
                if (store.HandleCommandKeyDown(e))
                {
                    e.PreventDefault();
                    e.StopPropagation();
                }
            },
        };
        commandInput.Attributes["role"] = "combobox";
        commandInput.Attributes["aria-label"] = Awaf.Core.Loc.T("命令面板搜索");
        commandInput.Attributes["aria-expanded"] = "true";
        commandInput.Attributes["aria-controls"] = "cmdk-list";
        commandInput.Attributes["aria-autocomplete"] = "list";
        var panelChildren = new NodeList
        {
            new Div
            {
                Class = (ClassValue)"cmdk-head",
                Children =
                [
                    Ui.Glyph(UiIcons.Search, "18px", "cmdk-search-icon"),
                    commandInput,
                    new Div { Class = (ClassValue)"search-kbd", Children = [new Text("ESC")] },
                ],
            },
        };

        var list = new Div { Id = "cmdk-list", Class = (ClassValue)"cmdk-list" };
        list.Attributes["role"] = "listbox";
        list.Attributes["aria-label"] = Awaf.Core.Loc.T("命令与位置");
        var commandListBox = list;
        if (items.Count == 0)
        {
            list.Children.Add(new Div
            {
                Class = (ClassValue)"cmdk-empty",
                Children =
                [
                    Ui.Glyph(UiIcons.Search, "24px", "cmdk-empty-icon"),
                    new Text(Awaf.Core.Loc.T($"没有找到与 “{query}” 匹配的命令或位置")) { Class = (ClassValue)"cmdk-empty-title" },
                    new Text(Awaf.Core.Loc.T("试试“新建”“搜索”“标签页”“下载”或输入盘符 C:")) { Class = (ClassValue)"cmdk-empty-sub" },
                ],
            });
        }
        else
        {
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                int captured = i;
                bool active = i == selectedIndex;
                var row = new Div
                {
                    Id = "cmdk-item-" + i,
                    Key = "cmdk:" + item.Id,
                    Class = (ClassValue)("cmdk-item" + (active ? " is-active" : "")),
                    OnClick = _ => store.ExecutePaletteItem(item),
                    OnPointerMove = _ =>
                    {
                        if (store.CommandIndex.Peek() != captured) store.SetCommandIndex(captured);
                    },
                    Children =
                    [
                        new Div { Class = (ClassValue)"cmdk-icon", Children = [Ui.Glyph(UiIcons.ForKey(item.IconKey), "15px")] },
                        new Div
                        {
                            Class = (ClassValue)"cmdk-item-text",
                            Children =
                            [
                                new Text(item.Title) { Class = (ClassValue)"cmdk-item-title" },
                                new Text(item.Subtitle) { Class = (ClassValue)"cmdk-item-sub" },
                            ],
                        },
                        new Text(item.Category) { Class = (ClassValue)"cmdk-item-cat" },
                        item.Shortcut.Length > 0 ? new Div { Class = (ClassValue)"cmdk-shortcut", Children = [new Text(item.Shortcut)] } : null,
                    ],
                };
                row.Attributes["role"] = "option";
                row.Attributes["aria-selected"] = active ? "true" : "false";
                row.Attributes["aria-label"] = item.Title;
                list.Children.Add(row);
            }
        }
        panelChildren.Add(list);
        panelChildren.Add(new Div
        {
            Class = (ClassValue)"cmdk-foot",
            Children =
            [
                new Div { Class = (ClassValue)"cmdk-foot-hint", Children = [new Text("↑↓"), new Text(Awaf.Core.Loc.T("选择"))] },
                new Div { Class = (ClassValue)"cmdk-foot-hint", Children = [new Text("↵"), new Text(Awaf.Core.Loc.T("打开"))] },
                new Div { Class = (ClassValue)"cmdk-foot-hint", Children = [new Text("esc"), new Text(Awaf.Core.Loc.T("关闭"))] },
                new Div { Class = (ClassValue)"flex-spacer" },
                new Text(items.Count == 0 ? Awaf.Core.Loc.T("0 项") : $"{Math.Min(selectedIndex + 1, items.Count)} / {items.Count}") { Class = (ClassValue)"cmdk-foot-count" },
            ],
        });

        var panel = new Div
        {
            Class = (ClassValue)"cmdk-panel",
            OnPointerDown = e => e.StopPropagation(),
            OnClick = e => e.StopPropagation(),
            Children = panelChildren,
        };
        panel.Attributes["role"] = "dialog";
        panel.Attributes["aria-modal"] = "true";
        panel.Attributes["aria-label"] = Awaf.Core.Loc.T("命令面板");
        return new Div
        {
            Class = (ClassValue)(ThemeRuntime.ScopeClass(store) + " overlay-layer cmdk-backdrop"),
            OnPointerDown = _ => store.CloseCommandPalette(),
            Children = [panel],
        };
    }
}

/// <summary>Space-triggered Quick Look modal with large preview and previous/next navigation.</summary>
public sealed class QuickLookOverlay : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        if (!store.QuickLookOpen.Value) return new Div();
        _ = store.SelectionVersion.Value;
        _ = store.TabsVersion.Value;
        _ = store.QuickLookFindOpen.Value;
        _ = store.QuickLookFindQuery.Value;
        _ = store.QuickLookFindMatchCount.Value;
        _ = store.QuickLookFindActiveIndex.Value;
        _ = store.QuickLookFindSupported.Value;
        _ = store.QuickLookFindMessage.Value;
        int zoom = store.QuickLookZoomPercent.Value;
        var target = store.QuickLook.Value;
        var rows = store.CurrentRows;
        var data = target.Data;
        bool loaded = !target.Loading && data is not null && string.Equals(data.Path, target.Path, StringComparison.OrdinalIgnoreCase);

        string name = loaded ? data!.Name : Path.GetFileName(target.Path);
        if (string.IsNullOrEmpty(name)) name = "Quick Look";
        var kind = loaded ? data!.FileKind : (FileClassifier.IsPreviewableRasterImage(name) ? FileKind.Image : FileClassifier.Classify(name, false));
        string meta = loaded
            ? $"{FileClassifier.TypeName(data!.FileKind, Path.GetExtension(data.Path), data.Kind == PreviewKind.Folder)} · {(data.Kind == PreviewKind.Folder ? Awaf.Core.Loc.T($"{data.ChildCount} 个项目") : Formatting.Size(data.Size))}" +
              (data.Modified == DateTime.MinValue ? Awaf.Core.Loc.T(" · 只读") : $" · {Formatting.RelativeDate(data.Modified, DateTime.Now)}")
            : Awaf.Core.Loc.T("正在准备预览…");

        Action open = () =>
        {
            if (!loaded) return;
            if (data!.Kind == PreviewKind.Folder) { store.CloseQuickLook(); _ = store.NavigateAsync(data.Path); }
            else _ = store.ActivateQuickLookAsync();
        };

        bool imageTarget = loaded && data!.Kind == PreviewKind.Image && data.ImageBytes is { Length: > 0 };
        bool textTarget = loaded && data!.Kind == PreviewKind.Text;
        bool canCopyText = textTarget && !string.IsNullOrEmpty(data!.Text);

        var headText = new Div
        {
            Class = (ClassValue)"ql-head-text",
            Children =
            [
                new Text(name) { Class = (ClassValue)"ql-title" },
                new Text(meta) { Class = (ClassValue)"ql-meta" },
            ],
        };
        headText.Attributes["title"] = target.Path;

        var actions = new Div { Class = (ClassValue)"ql-head-actions" };
        if (imageTarget)
        {
            var chip = new Div
            {
                Id = "ql-zoom-percent",
                Class = (ClassValue)"ql-zoom-chip",
                Children = [new Text(zoom.ToString(CultureInfo.InvariantCulture) + "%")],
            };
            chip.Attributes["title"] = Awaf.Core.Loc.T("当前缩放比例（0 重置 / 适应窗口）");
            actions.Children.Add(new Div
            {
                Class = (ClassValue)"ql-zoom",
                Children =
                [
                    Ui.IconButton("ql-zoom-out", UiIcons.Minus, Awaf.Core.Loc.T("缩小 (-)"), _ => store.ZoomQuickLookOut(), "icon-btn ql-zoom-btn", disabled: zoom <= AwafStore.QuickLookZoomMin, size: "13px"),
                    chip,
                    Ui.IconButton("ql-zoom-in", UiIcons.Plus, Awaf.Core.Loc.T("放大 (+ / =)"), _ => store.ZoomQuickLookIn(), "icon-btn ql-zoom-btn", disabled: zoom >= AwafStore.QuickLookZoomMax, size: "13px"),
                    Ui.Button("ql-zoom-reset", Awaf.Core.Loc.T("适应"), _ => store.ZoomQuickLookReset(), "btn sm ql-zoom-reset", disabled: zoom == AwafStore.QuickLookZoomDefault, tooltip: Awaf.Core.Loc.T("重置缩放 / 适应窗口 (0)")),
                ],
            });
        }
        if (textTarget)
            actions.Children.Add(Ui.IconTextButton("ql-copy-text", UiIcons.Copy, Awaf.Core.Loc.T("复制文本"), _ => store.CopyPreviewText(data), "btn sm ql-action ql-copy-text", disabled: !canCopyText, tooltip: PreviewUi.CopyTextTooltip(data!), iconSize: "13px"));
        var findToggle = Ui.IconTextButton("ql-find-toggle", UiIcons.Search, Awaf.Core.Loc.T("查找"), _ => store.ToggleQuickLookFind(), "btn sm ql-action ql-find-toggle" + (store.QuickLookFindOpen.Value ? " is-active" : ""), tooltip: Awaf.Core.Loc.T("在预览中查找 (Ctrl+F)"), iconSize: "13px");
        findToggle.Ref = store.QuickLookFindToggleRef;
        if (store.QuickLookFindOpen.Value) findToggle.Attributes["aria-pressed"] = "true";
        actions.Children.Add(findToggle);
        actions.Children.Add(Ui.IconButton("ql-copy-path", UiIcons.Copy, Awaf.Core.Loc.T("复制完整路径"), _ => store.CopyPathToClipboard(target.Path), "icon-btn ql-action ql-copy-path", disabled: string.IsNullOrEmpty(target.Path), size: "14px"));
        actions.Children.Add(Ui.IconTextButton("ql-open", UiIcons.ExternalLink, Awaf.Core.Loc.T("打开"), _ => open(), "btn primary sm ql-open", disabled: !loaded, iconSize: "13px"));
        actions.Children.Add(Ui.IconButton("ql-close", UiIcons.Close, Awaf.Core.Loc.T("关闭 Quick Look (Esc)"), _ => store.CloseQuickLook(), "icon-btn ql-close", size: "15px"));

        var header = new Div
        {
            Class = (ClassValue)"ql-head",
            Children =
            [
                new Div { Class = (ClassValue)("ql-icon tone-" + FileVisuals.Tone(kind)), Children = [Ui.Glyph(UiIcons.ForKind(kind), "20px")] },
                headText,
                actions,
            ],
        };

        Div? findBar = null;
        if (store.QuickLookFindOpen.Value)
        {
            bool findSupported = store.QuickLookFindSupported.Value;
            int findCount = store.QuickLookFindMatchCount.Value;
            string findMessage = store.QuickLookFindMessage.Value;
            var countChildren = new NodeList
            {
                new Text(store.QuickLookFindStatusText),
            };
            var findInput = new Input
            {
                Id = "ql-find-input",
                Ref = store.QuickLookFindInputRef,
                Class = (ClassValue)"ql-find-input",
                Value = store.QuickLookFindQuery.Value,
                Placeholder = Awaf.Core.Loc.T("在预览中查找…"),
                OnInput = e => store.SetQuickLookFindQuery(e.Value),
                OnKeyDown = e =>
                {
                    if (store.HandleQuickLookFindInputKey(e))
                    {
                        e.PreventDefault();
                        e.StopPropagation();
                    }
                },
            };
            findInput.Attributes["role"] = "searchbox";
            findInput.Attributes["aria-label"] = Awaf.Core.Loc.T("在预览中查找");
            var barChildren = new NodeList
            {
                Ui.Glyph(UiIcons.Search, "14px", "ql-find-icon"),
                findInput,
                new Div { Id = "ql-find-count", Class = (ClassValue)"ql-find-count", Children = countChildren },
            };
            if (findMessage.Length > 0)
                barChildren.Add(new Text(findMessage) { Id = "ql-find-message", Class = (ClassValue)"ql-find-message" });
            barChildren.Add(new Div { Class = (ClassValue)"flex-spacer" });
            barChildren.Add(Ui.IconButton("ql-find-prev", UiIcons.ChevronUp, Awaf.Core.Loc.T("上一个匹配 (Shift+Enter / Shift+F3)"), _ => store.QuickLookFindPrevious(), "icon-btn ql-find-btn", disabled: !findSupported || findCount == 0, size: "13px"));
            barChildren.Add(Ui.IconButton("ql-find-next", UiIcons.ChevronDown, Awaf.Core.Loc.T("下一个匹配 (Enter / F3)"), _ => store.QuickLookFindNext(), "icon-btn ql-find-btn", disabled: !findSupported || findCount == 0, size: "13px"));
            barChildren.Add(Ui.IconButton("ql-find-close", UiIcons.Close, Awaf.Core.Loc.T("关闭查找 (Esc)"), _ => store.CloseQuickLookFind(), "icon-btn ql-find-btn", size: "13px"));
            findBar = new Div
            {
                Id = "ql-find-bar",
                Class = (ClassValue)"ql-find-bar",
                Children = barChildren,
            };
        }

        Node body;
        if (!loaded)
        {
            body = new Div { Class = (ClassValue)"ql-body ql-loading", Children = [PreviewUi.StateCard(UiIcons.Sparkles, Awaf.Core.Loc.T("正在准备预览…"), name, loading: true)] };
        }
        else if (data!.Kind is PreviewKind.Unsupported or PreviewKind.Error)
        {
            body = new Div { Class = (ClassValue)"ql-body ql-centered", Children = [PreviewUi.DataContent(store, data, large: true, zoomPercent: zoom)] };
        }
        else
        {
            body = new Div
            {
                Class = (ClassValue)"ql-body",
                Children =
                [
                    new Div
                    {
                        Ref = store.QuickLookScrollRef,
                        Class = (ClassValue)"ql-scroll",
                        Children = [PreviewUi.DataContent(store, data, large: true, zoomPercent: zoom)],
                    },
                ],
            };
        }

        int index = target.Path.Length > 0 ? IndexOf(rows, target.Path) : -1;
        string counter = rows.Count > 0 ? $"{Math.Max(1, index + 1)} / {rows.Count}" : "";

        var hints = new Div { Class = (ClassValue)"ql-hints" };
        string[] hintParts = imageTarget
            ? [Awaf.Core.Loc.T("← → 切换"), "·", Awaf.Core.Loc.T("+ / - 缩放"), "·", Awaf.Core.Loc.T("0 重置"), "·", Awaf.Core.Loc.T("Ctrl+F 查找"), "·", Awaf.Core.Loc.T("Space / Esc 关闭")]
            : textTarget
                ? [Awaf.Core.Loc.T("← → 切换"), "·", Awaf.Core.Loc.T("Ctrl+F 查找"), "·", Awaf.Core.Loc.T("Ctrl+C 复制"), "·", Awaf.Core.Loc.T("PgUp / PgDn 滚动"), "·", Awaf.Core.Loc.T("Space / Esc 关闭")]
                : [Awaf.Core.Loc.T("← → 切换"), "·", Awaf.Core.Loc.T("Enter 打开"), "·", Awaf.Core.Loc.T("Ctrl+F 查找"), "·", Awaf.Core.Loc.T("Space / Esc 关闭")];
        foreach (string part in hintParts) hints.Children.Add(new Text(part));

        var footer = new Div
        {
            Class = (ClassValue)"ql-foot",
            Children =
            [
                Ui.IconButton("ql-prev", UiIcons.ChevronLeft, Awaf.Core.Loc.T("上一个 (←)"), _ => store.QuickLookStep(-1), "icon-btn ql-nav", disabled: rows.Count <= 1, size: "15px"),
                Ui.IconButton("ql-next", UiIcons.ChevronRight, Awaf.Core.Loc.T("下一个 (→)"), _ => store.QuickLookStep(1), "icon-btn ql-nav", disabled: rows.Count <= 1, size: "15px"),
                new Text(counter) { Class = (ClassValue)"ql-counter" },
                new Div { Class = (ClassValue)"flex-spacer" },
                hints,
            ],
        };

        var qlWindow = new Div
        {
            Class = (ClassValue)"ql-window",
            OnPointerDown = e => e.StopPropagation(),
            OnClick = e => e.StopPropagation(),
            OnKeyDown = e =>
            {
                // Portal surfaces live outside app-root, so focused Quick Look buttons need this local escape hatch.
                if (store.HandleShortcut(e))
                {
                    e.PreventDefault();
                    e.StopPropagation();
                }
            },
            Children = findBar is null ? [header, body, footer] : [header, findBar, body, footer],
        };
        qlWindow.Attributes["role"] = "dialog";
        qlWindow.Attributes["aria-modal"] = "true";
        qlWindow.Attributes["aria-label"] = Awaf.Core.Loc.T("Quick Look 快速预览");
        return new Div
        {
            Class = (ClassValue)(ThemeRuntime.ScopeClass(store) + " overlay-layer ql-backdrop"),
            OnPointerDown = e =>
            {
                if (ReferenceEquals(e.Target, e.CurrentTarget)) store.CloseQuickLook();
            },
            Children = [qlWindow],
        };
    }

    static int IndexOf(IReadOnlyList<FileEntry> rows, string path)
    {
        for (int i = 0; i < rows.Count; i++)
            if (string.Equals(rows[i].Path, path, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}

/// <summary>Custom right-click menu for files, multi-selection and empty folder space.</summary>
public sealed partial class ContextMenuOverlay : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        var menu = store.ContextMenu.Value;
        if (menu is null) return new Div();
        var viewport = Root?.ViewportSize ?? new Size(1440, 900);

        var items = BuildMenuItems(store, menu, out int estimatedHeight);
        double x = Math.Clamp(menu.X, 8, Math.Max(8, viewport.Width - 344));
        double y = Math.Clamp(menu.Y, 8, Math.Max(8, viewport.Height - estimatedHeight));

        var menuPanel = BuildMenuPanel(store, menu, popup: false, items, x, y);
        return new Div
        {
            Class = (ClassValue)(ThemeRuntime.ScopeClass(store) + " overlay-layer ctx-backdrop"),
            OnPointerDown = _ => store.CloseContextMenu(),
            OnClick = _ => store.CloseContextMenu(),
            Children = [menuPanel],
        };
    }

    internal static NodeList BuildMenuItems(AwafStore store, ContextMenuState menu, out int estimatedHeight)
    {
        var items = new NodeList();
        if (menu.IsPlace)
        {
            BuildPlaceMenu(store, menu, items);
            estimatedHeight = 520;
        }
        else if (menu.Pane == PaneSide.Secondary)
        {
            if (menu.OnEmpty) BuildSecondaryBackgroundMenu(store, items);
            else BuildSecondaryEntryMenu(store, menu, items);
            estimatedHeight = 560;
        }
        else if (menu.OnEmpty)
        {
            BuildBackgroundMenu(store, items);
            estimatedHeight = 620;
        }
        else
        {
            BuildEntryMenu(store, menu, items);
            estimatedHeight = 640;
        }
        return items;
    }

    internal static Div BuildMenuPanel(AwafStore store, ContextMenuState menu, bool popup, NodeList items, double x = 0, double y = 0)
    {
        var menuPanel = new Div
        {
            Class = (ClassValue)(popup ? "ctx-menu ctx-menu-popup" : "ctx-menu"),
            Style = popup ? "" : $"left:{x.ToString("0", CultureInfo.InvariantCulture)}px;top:{y.ToString("0", CultureInfo.InvariantCulture)}px;",
            OnPointerDown = e => e.StopPropagation(),
            OnClick = e => e.StopPropagation(),
            Children = items,
        };
        menuPanel.Attributes["role"] = "menu";
        menuPanel.Attributes["aria-label"] = menu.OnEmpty ? Awaf.Core.Loc.T("背景菜单") : Awaf.Core.Loc.T("文件菜单");
        return menuPanel;
    }

    internal static double MeasureMenuHeight(AwafStore store, NodeList items)
    {
        bool compact = string.Equals(store.Density.Peek(), "compact", StringComparison.OrdinalIgnoreCase);
        double itemHeight = compact ? 28 : 34;
        double height = 18; // 8px container padding on both sides + 1px border
        int count = 0;
        foreach (var node in items)
        {
            if (node is Div div)
            {
                string cls = div.Class.Text ?? "";
                if (cls.Contains("ctx-head", StringComparison.Ordinal)) height += 60;
                else if (cls.Contains("ctx-quick", StringComparison.Ordinal)) height += compact ? 84 : 88;
                else if (cls.Contains("ctx-sep", StringComparison.Ordinal)) height += 9;
                else if (cls.Contains("ctx-item", StringComparison.Ordinal)) height += itemHeight;
                else height += 34;
            }
            else
            {
                height += 28;
            }
            count++;
        }
        if (count > 1) height += (count - 1) * 2;
        return Math.Ceiling(height);
    }

    static void BuildPlaceMenu(AwafStore store, ContextMenuState menu, NodeList items)
    {
        string path = menu.PlacePath!;
        string name = PathUtil.GetDisplayName(path);
        bool isDrive = PathUtil.IsDriveRoot(path);
        bool exists = Directory.Exists(path);
        bool pinned = store.IsPinnedFavorite(path);
        string subtitle = isDrive ? Awaf.Core.Loc.T("驱动器 · ") + path : Awaf.Core.Loc.T("文件夹 · ") + path;
        if (isDrive)
        {
            var drive = ShellPlaces.GetDrives().FirstOrDefault(d => string.Equals(Path.TrimEndingDirectorySeparator(d.RootPath), Path.TrimEndingDirectorySeparator(path), StringComparison.OrdinalIgnoreCase));
            if (drive is not null) subtitle = $"{drive.DriveTypeLabel} · {drive.CapacityText}";
        }
        items.Add(new Div
        {
            Class = (ClassValue)"ctx-head",
            Children =
            [
                new Div { Class = (ClassValue)("ctx-head-icon tone-" + (isDrive ? "azure" : "teal")), Children = [Ui.Glyph(isDrive ? UiIcons.HardDrive : UiIcons.Folder, "20px")] },
                new Div
                {
                    Class = (ClassValue)"ctx-head-text",
                    Children =
                    [
                        new Text(name) { Class = (ClassValue)"ctx-title" },
                        new Text(subtitle) { Class = (ClassValue)"ctx-sub" },
                    ],
                },
            ],
        });
        var quick = new Div { Class = (ClassValue)"ctx-quick" };
        quick.Children.Add(QuickButton(store, "place-q-open", UiIcons.FolderOpen, Awaf.Core.Loc.T("打开"), () => _ = store.NavigateAsync(path), disabled: !exists));
        quick.Children.Add(QuickButton(store, "place-q-tab", UiIcons.FolderPlus, Awaf.Core.Loc.T("新标签页"), () => store.OpenLocationInNewTab(path), disabled: !exists));
        quick.Children.Add(QuickButton(store, "place-q-paste", UiIcons.Clipboard, Awaf.Core.Loc.T("粘贴到此"), () => _ = store.PasteIntoFolderAsync(path), disabled: store.Clipboard is null || !exists));
        quick.Children.Add(QuickButton(store, "place-q-properties", UiIcons.Info, Awaf.Core.Loc.T("属性"), () => store.ShowPathProperties(path), disabled: !exists));
        items.Add(quick);

        items.Add(Item(store, "place-open", Awaf.Core.Loc.T("打开"), UiIcons.FolderOpen, () => _ = store.NavigateAsync(path), disabled: !exists));
        items.Add(Item(store, "place-open-tab", Awaf.Core.Loc.T("在新标签页中打开"), UiIcons.FolderPlus, () => store.OpenLocationInNewTab(path), disabled: !exists));
        items.Add(Item(store, "place-paste", Awaf.Core.Loc.T("粘贴到此处"), UiIcons.Clipboard, () => _ = store.PasteIntoFolderAsync(path), disabled: store.Clipboard is null || !exists, hint: "Ctrl+V"));
        items.Add(Item(store, "place-paste-shortcut", Awaf.Core.Loc.T("粘贴快捷方式到此处"), UiIcons.Link, () => _ = store.PasteShortcutsIntoFolderAsync(path), disabled: store.Clipboard is null || !exists));
        items.Add(Item(store, "place-terminal", Awaf.Core.Loc.T("在终端中打开"), UiIcons.Terminal, () => store.OpenInTerminal(path), disabled: !exists));
        items.Add(Separator());
        items.Add(Item(store, "place-pin", pinned ? Awaf.Core.Loc.T("从收藏取消固定") : Awaf.Core.Loc.T("固定到收藏"), pinned ? UiIcons.StarFilled : UiIcons.Star, () =>
        {
            if (pinned) store.UnpinFavorite(path); else store.PinFavorite(path);
        }));
        items.Add(Item(store, "place-copy-path", Awaf.Core.Loc.T("复制完整路径"), UiIcons.Link, () => store.CopyPathToClipboard(path)));
        items.Add(Item(store, "place-copy-path-quoted", Awaf.Core.Loc.T("复制为路径"), UiIcons.Copy, () => store.CopyQuotedPathToClipboard(path)));
        items.Add(Item(store, "place-explorer", Awaf.Core.Loc.T("在文件资源管理器中显示"), UiIcons.ExternalLink, () => store.RevealInExplorer(path), disabled: !exists));
        items.Add(Item(store, "place-properties", Awaf.Core.Loc.T("属性"), UiIcons.Info, () => store.ShowPathProperties(path), disabled: !exists, hint: "Alt+Enter"));
    }

    static void BuildBackgroundMenu(AwafStore store, NodeList items)
    {
        // ---- v0.9 Recycle Bin virtual view ----
        if (store.IsRecycleView)
        {
            int recycleCount = store.RecycleCount;
            int recycleSelected = store.SelectedRecycleEntries().Count;
            items.Add(new Text(Awaf.Core.Loc.T("回收站（虚拟视图）")) { Class = (ClassValue)"ctx-section" });
            items.Add(Item(store, "bg-select-all", Awaf.Core.Loc.T("全选"), UiIcons.CheckCircle, store.SelectAll, hint: "Ctrl+A"));
            items.Add(Item(store, "bg-invert-selection", Awaf.Core.Loc.T("反向选择"), UiIcons.Layers, store.InvertSelection, disabled: !store.CanInvertSelection, hint: "Ctrl+Shift+I"));
            items.Add(Item(store, "bg-select-none", Awaf.Core.Loc.T("取消选择"), UiIcons.Close, store.SelectNone, disabled: !store.CanSelectNone));
            items.Add(Item(store, "bg-refresh", Awaf.Core.Loc.T("刷新回收站"), UiIcons.Refresh, () => _ = store.RefreshAsync(), hint: "F5"));
            items.Add(Separator());
            items.Add(Item(store, "recycle-bg-restore", Awaf.Core.Loc.T("还原所选"), UiIcons.RotateCcw, store.RestoreSelectedRecycle, disabled: recycleSelected == 0));
            items.Add(Item(store, "recycle-bg-delete", Awaf.Core.Loc.T("永久删除所选"), UiIcons.Alert, store.DeleteSelectedRecyclePermanently, danger: true, disabled: recycleSelected == 0));
            items.Add(Item(store, "recycle-bg-empty", Awaf.Core.Loc.T("清空回收站"), UiIcons.Trash, store.EmptyRecycleBin, danger: true, disabled: recycleCount == 0));
            items.Add(Separator());
            items.Add(Item(store, "bg-shortcuts", Awaf.Core.Loc.T("键盘快捷键"), UiIcons.Keyboard, store.OpenShortcutsDialog, hint: "F1"));
            return;
        }
        // ---- v0.8 archive browsing: read-only archive background menu ----
        if (store.IsArchiveView)
        {
            items.Add(new Text(Awaf.Core.Loc.T("归档（只读虚拟视图）")) { Class = (ClassValue)"ctx-section" });
            items.Add(Item(store, "bg-select-all", Awaf.Core.Loc.T("全选"), UiIcons.CheckCircle, store.SelectAll, hint: "Ctrl+A"));
            items.Add(Item(store, "bg-invert-selection", Awaf.Core.Loc.T("反向选择"), UiIcons.Layers, store.InvertSelection, disabled: !store.CanInvertSelection, hint: "Ctrl+Shift+I"));
            items.Add(Item(store, "bg-select-none", Awaf.Core.Loc.T("取消选择"), UiIcons.Close, store.SelectNone, disabled: !store.CanSelectNone));
            items.Add(Item(store, "bg-refresh", Awaf.Core.Loc.T("刷新归档"), UiIcons.Refresh, () => _ = store.RefreshAsync(), hint: "F5"));
            items.Add(Item(store, "bg-hidden", store.ShowHidden.Peek() ? Awaf.Core.Loc.T("隐藏隐藏文件") : Awaf.Core.Loc.T("显示隐藏文件"), UiIcons.EyeOff, store.ToggleHidden));
            items.Add(Item(store, "bg-ext", store.ShowExtensions.Peek() ? Awaf.Core.Loc.T("隐藏文件扩展名") : Awaf.Core.Loc.T("显示文件扩展名"), UiIcons.FileText, store.ToggleShowExtensions));
            items.Add(Separator());
            items.Add(Item(store, "bg-new-folder", Awaf.Core.Loc.T("新建文件夹（归档视图只读）"), UiIcons.FolderPlus, store.PromptNewFolder, disabled: true));
            items.Add(Item(store, "bg-paste", Awaf.Core.Loc.T("粘贴（归档视图只读）"), UiIcons.Clipboard, () => _ = store.PasteAsync(), disabled: true));
            items.Add(Separator());
            items.Add(Item(store, "archive-bg-extract", Awaf.Core.Loc.T("解压到子文件夹"), UiIcons.FolderPlus, () => _ = store.ExtractBrowsedArchiveToSubfolderAsync()));
            items.Add(Item(store, "archive-bg-exit", Awaf.Core.Loc.T("退出归档"), UiIcons.CornerDownLeft, () => _ = store.ExitArchiveAsync()));
            items.Add(Separator());
            items.Add(Item(store, "bg-shortcuts", Awaf.Core.Loc.T("键盘快捷键"), UiIcons.Keyboard, store.OpenShortcutsDialog, hint: "F1"));
            return;
        }
        bool searching = store.Search.Peek() is not null;
        if (searching)
        {
            items.Add(new Text(Awaf.Core.Loc.T("搜索结果")) { Class = (ClassValue)"ctx-section" });
            items.Add(Item(store, "bg-clear-search", Awaf.Core.Loc.T("清除搜索"), UiIcons.Close, store.ClearSearch));
            items.Add(Item(store, "bg-select-all", Awaf.Core.Loc.T("全选结果"), UiIcons.CheckCircle, store.SelectAll));
            items.Add(Item(store, "bg-invert-selection", Awaf.Core.Loc.T("反向选择"), UiIcons.Layers, store.InvertSelection, disabled: !store.CanInvertSelection, hint: "Ctrl+Shift+I"));
            items.Add(Item(store, "bg-select-none", Awaf.Core.Loc.T("取消选择"), UiIcons.Close, store.SelectNone, disabled: !store.CanSelectNone));
            items.Add(Separator());
            items.Add(Item(store, "bg-refresh", Awaf.Core.Loc.T("刷新"), UiIcons.Refresh, () => _ = store.RefreshAsync(), hint: "F5"));
            items.Add(Item(store, "bg-hidden", store.ShowHidden.Peek() ? Awaf.Core.Loc.T("隐藏隐藏文件") : Awaf.Core.Loc.T("显示隐藏文件"), UiIcons.EyeOff, store.ToggleHidden));
            items.Add(Item(store, "bg-terminal", Awaf.Core.Loc.T("在终端中打开"), UiIcons.Terminal, () => store.OpenInTerminal()));
            return;
        }
        if (store.ActiveLibraryId is not null)
        {
            items.Add(new Text(Awaf.Core.Loc.T("聚合视图（只读虚拟列表）")) { Class = (ClassValue)"ctx-section" });
            items.Add(Item(store, "bg-select-all", Awaf.Core.Loc.T("全选"), UiIcons.CheckCircle, store.SelectAll, hint: "Ctrl+A"));
            items.Add(Item(store, "bg-invert-selection", Awaf.Core.Loc.T("反向选择"), UiIcons.Layers, store.InvertSelection, disabled: !store.CanInvertSelection, hint: "Ctrl+Shift+I"));
            items.Add(Item(store, "bg-select-none", Awaf.Core.Loc.T("取消选择"), UiIcons.Close, store.SelectNone, disabled: !store.CanSelectNone));
            items.Add(Item(store, "bg-refresh", Awaf.Core.Loc.T("刷新聚合"), UiIcons.Refresh, () => _ = store.RefreshAsync(), hint: "F5"));
            items.Add(Item(store, "bg-hidden", store.ShowHidden.Peek() ? Awaf.Core.Loc.T("隐藏隐藏文件") : Awaf.Core.Loc.T("显示隐藏文件"), UiIcons.EyeOff, store.ToggleHidden));
            items.Add(Item(store, "bg-ext", store.ShowExtensions.Peek() ? Awaf.Core.Loc.T("隐藏文件扩展名") : Awaf.Core.Loc.T("显示文件扩展名"), UiIcons.FileText, store.ToggleShowExtensions));
            items.Add(Separator());
            items.Add(Item(store, "bg-new-folder", Awaf.Core.Loc.T("新建文件夹（聚合视图只读）"), UiIcons.FolderPlus, store.PromptNewFolder, disabled: true));
            items.Add(Item(store, "bg-paste", Awaf.Core.Loc.T("粘贴（聚合视图只读）"), UiIcons.Clipboard, () => _ = store.PasteAsync(), disabled: true));
            items.Add(Separator());
            items.Add(Item(store, "bg-library-manage", Awaf.Core.Loc.T("管理聚合来源…"), UiIcons.Sliders, store.OpenSettings));
            items.Add(Item(store, "bg-shortcuts", Awaf.Core.Loc.T("键盘快捷键"), UiIcons.Keyboard, store.OpenShortcutsDialog, hint: "F1"));
            return;
        }
        string folder = store.CurrentFolder;
        // View and sort live at the top (like Explorer); the "新建" group keeps new/paste actions together.
        items.Add(new Text(Awaf.Core.Loc.T("查看")) { Class = (ClassValue)"ctx-section" });
        items.Add(Item(store, "bg-view-details", Awaf.Core.Loc.T("详细信息"), UiIcons.List, () => store.SetViewMode(ViewMode.Details), hint: store.ViewMode.Value == ViewMode.Details ? Awaf.Core.Loc.T("当前") : null));
        items.Add(Item(store, "bg-view-icons", Awaf.Core.Loc.T("图标"), UiIcons.Grid, () => store.SetViewMode(ViewMode.Icons), hint: store.ViewMode.Value == ViewMode.Icons ? Awaf.Core.Loc.T("当前") : null));
        items.Add(Item(store, "bg-view-list", Awaf.Core.Loc.T("列表"), UiIcons.PanelLeft, () => store.SetViewMode(ViewMode.List), hint: store.ViewMode.Value == ViewMode.List ? Awaf.Core.Loc.T("当前") : null));
        items.Add(Item(store, "bg-view-photos", Awaf.Core.Loc.T("照片"), UiIcons.Image, () => store.SetViewMode(ViewMode.Photos), hint: store.ViewMode.Value == ViewMode.Photos ? Awaf.Core.Loc.T("当前") : null));
        items.Add(Item(store, "bg-view-columns", Awaf.Core.Loc.T("分栏"), UiIcons.Columns, () => store.SetViewMode(ViewMode.Columns), hint: store.ViewMode.Value == ViewMode.Columns ? Awaf.Core.Loc.T("当前") : null));
        items.Add(Item(store, "bg-sort-name", Awaf.Core.Loc.T("名称"), UiIcons.SortAsc, () => store.SetSort(Awaf.Core.SortColumn.Name, false), hint: store.SortColumn.Value == Awaf.Core.SortColumn.Name ? Awaf.Core.Loc.T("当前") : null));
        items.Add(Item(store, "bg-sort-modified", Awaf.Core.Loc.T("修改时间"), UiIcons.Clock, () => store.SetSort(Awaf.Core.SortColumn.Modified, false), hint: store.SortColumn.Value == Awaf.Core.SortColumn.Modified ? Awaf.Core.Loc.T("当前") : null));
        items.Add(Item(store, "bg-sort-type", Awaf.Core.Loc.T("类型"), UiIcons.Layers, () => store.SetSort(Awaf.Core.SortColumn.Type, false), hint: store.SortColumn.Value == Awaf.Core.SortColumn.Type ? Awaf.Core.Loc.T("当前") : null));
        items.Add(Item(store, "bg-sort-size", Awaf.Core.Loc.T("大小"), UiIcons.HardDrive, () => store.SetSort(Awaf.Core.SortColumn.Size, false), hint: store.SortColumn.Value == Awaf.Core.SortColumn.Size ? Awaf.Core.Loc.T("当前") : null));
        items.Add(Item(store, "bg-sort-toggle", store.SortDescending.Value ? Awaf.Core.Loc.T("切换为升序") : Awaf.Core.Loc.T("切换为降序"), store.SortDescending.Value ? UiIcons.SortAsc : UiIcons.SortDesc, () => store.SetSort(store.SortColumn.Value, !store.SortDescending.Value)));
        items.Add(Separator());
        items.Add(new Text(Awaf.Core.Loc.T("新建")) { Class = (ClassValue)"ctx-section" });
        items.Add(Item(store, "bg-new-folder", Awaf.Core.Loc.T("新建文件夹"), UiIcons.FolderPlus, store.PromptNewFolder, hint: "Ctrl+Shift+N"));
        items.Add(Item(store, "bg-new-file", Awaf.Core.Loc.T("新建文件"), UiIcons.FilePlus, store.PromptNewFile));
        items.Add(Item(store, "bg-paste", Awaf.Core.Loc.T("粘贴"), UiIcons.Clipboard, () => _ = store.PasteAsync(), disabled: store.Clipboard is null, hint: "Ctrl+V"));
        items.Add(Item(store, "bg-paste-shortcut", Awaf.Core.Loc.T("粘贴快捷方式"), UiIcons.Link, () => _ = store.PasteShortcutsHereAsync(), disabled: store.Clipboard is null));
        items.Add(Separator());
        items.Add(Item(store, "bg-select-all", Awaf.Core.Loc.T("全选"), UiIcons.CheckCircle, store.SelectAll, hint: "Ctrl+A"));
        items.Add(Item(store, "bg-invert-selection", Awaf.Core.Loc.T("反向选择"), UiIcons.Layers, store.InvertSelection, disabled: !store.CanInvertSelection, hint: "Ctrl+Shift+I"));
        items.Add(Item(store, "bg-select-none", Awaf.Core.Loc.T("取消选择"), UiIcons.Close, store.SelectNone, disabled: !store.CanSelectNone));
        items.Add(Item(store, "bg-refresh", Awaf.Core.Loc.T("刷新"), UiIcons.Refresh, () => _ = store.RefreshAsync(), hint: "F5"));
        items.Add(Separator());
        items.Add(Item(store, "bg-hidden", store.ShowHidden.Peek() ? Awaf.Core.Loc.T("隐藏隐藏文件") : Awaf.Core.Loc.T("显示隐藏文件"), UiIcons.EyeOff, store.ToggleHidden));
        items.Add(Item(store, "bg-ext", store.ShowExtensions.Peek() ? Awaf.Core.Loc.T("隐藏文件扩展名") : Awaf.Core.Loc.T("显示文件扩展名"), UiIcons.FileText, store.ToggleShowExtensions));
        items.Add(Item(store, "bg-folders", store.FoldersFirst.Peek() ? Awaf.Core.Loc.T("取消文件夹优先") : Awaf.Core.Loc.T("文件夹优先"), UiIcons.Folder, store.ToggleFoldersFirst));
        items.Add(Separator());
        bool pinned = store.IsHome || store.IsPinnedFavorite(folder);
        items.Add(Item(store, "bg-pin", store.IsHome ? Awaf.Core.Loc.T("固定到收藏") : pinned ? Awaf.Core.Loc.T("从收藏取消固定") : Awaf.Core.Loc.T("固定当前文件夹到收藏"), UiIcons.Star, store.TogglePinCurrentFolder, disabled: store.IsHome, hint: "Ctrl+D"));
        items.Add(Item(store, "bg-terminal", Awaf.Core.Loc.T("在终端中打开"), UiIcons.Terminal, () => store.OpenInTerminal(), disabled: store.IsHome));
        items.Add(Separator());
        items.Add(Item(store, "bg-properties", Awaf.Core.Loc.T("属性"), UiIcons.Info, store.ShowCurrentFolderProperties, disabled: store.IsHome, hint: "Alt+Enter"));
        items.Add(Separator());
        items.Add(Item(store, "bg-shortcuts", Awaf.Core.Loc.T("键盘快捷键"), UiIcons.Keyboard, store.OpenShortcutsDialog, hint: "F1"));
    }

    static void BuildArchiveEntryMenu(AwafStore store, ContextMenuState menu, NodeList items)
    {
        var entry = menu.Entry!;
        var targets = menu.Targets;
        bool single = targets.Count == 1;
        string displayName = single ? entry.DisplayName(store.ShowExtensions.Value) : Awaf.Core.Loc.T($"{targets.Count} 个项目");
        string subtitle = single
            ? (entry.IsDirectory ? Awaf.Core.Loc.T("归档内文件夹 · 只读") : Awaf.Core.Loc.T($"{entry.TypeName} · {Formatting.Size(entry.Size)} · 只读"))
            : Awaf.Core.Loc.T("已选择 ") + targets.Count + Awaf.Core.Loc.T(" 项");
        items.Add(new Div
        {
            Class = (ClassValue)"ctx-head",
            Children =
            [
                new Div { Class = (ClassValue)("ctx-head-icon tone-" + FileVisuals.Tone(entry.Kind)), Children = [Ui.Glyph(single ? UiIcons.ForKind(entry.Kind) : UiIcons.Layers, "20px")] },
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
        quick.Children.Add(QuickButton(store, "ctx-q-cut", UiIcons.Scissors, Awaf.Core.Loc.T("剪切"), () => store.CopySelection(true), disabled: true));
        quick.Children.Add(QuickButton(store, "ctx-q-copy", UiIcons.Copy, Awaf.Core.Loc.T("复制"), () => store.CopySelection(false), disabled: true));
        quick.Children.Add(QuickButton(store, "ctx-q-rename", UiIcons.Pencil, Awaf.Core.Loc.T("重命名"), store.PromptRename, disabled: true));
        quick.Children.Add(QuickButton(store, "ctx-q-delete", UiIcons.Trash, Awaf.Core.Loc.T("删除"), () => store.DeleteSelection(false), danger: true, disabled: true));
        items.Add(quick);

        if (single)
        {
            items.Add(Item(store, "archive-open", entry.IsDirectory ? Awaf.Core.Loc.T("打开文件夹") : Awaf.Core.Loc.T("打开"), UiIcons.FolderOpen, () => _ = store.OpenEntryAsync(entry), hint: "Enter"));
            if (entry.IsDirectory)
                items.Add(Item(store, "ctx-open-tab", Awaf.Core.Loc.T("在新标签页中打开"), UiIcons.FolderPlus, () => _ = store.OpenEntryInNewTabAsync(entry)));
            items.Add(Item(store, "archive-quicklook", Awaf.Core.Loc.T("快速查看"), UiIcons.Eye, store.OpenQuickLook, hint: "Space"));
            items.Add(Item(store, "ctx-properties", Awaf.Core.Loc.T("属性"), UiIcons.Info, () => store.ShowProperties(entry), hint: "Alt+Enter"));
        }
        else
        {
            items.Add(Item(store, "archive-open", Awaf.Core.Loc.T($"打开 {targets.Count} 个项目中的第一个"), UiIcons.FolderOpen, () => _ = store.OpenEntryAsync(entry), hint: "Enter"));
        }
        items.Add(Item(store, "ctx-copy-path", entry.IsDirectory ? Awaf.Core.Loc.T("复制虚拟路径") : Awaf.Core.Loc.T("复制完整路径"), UiIcons.Link, () => store.CopyPathToClipboard(entry.Path)));
        items.Add(Separator());
        items.Add(Item(store, "archive-exit", Awaf.Core.Loc.T("退出归档"), UiIcons.CornerDownLeft, () => _ = store.ExitArchiveAsync()));
        items.Add(Item(store, "ctx-recycle", Awaf.Core.Loc.T("移到回收站（归档只读）"), UiIcons.Trash, () => store.DeleteSelection(false), disabled: true, hint: Awaf.Core.Loc.T("只读")));
        items.Add(Item(store, "ctx-delete-perm", Awaf.Core.Loc.T("永久删除（归档只读）"), UiIcons.Alert, () => store.DeleteSelection(true), danger: true, disabled: true, hint: Awaf.Core.Loc.T("只读")));
    }

    static void BuildRecycleEntryMenu(AwafStore store, ContextMenuState menu, NodeList items)
    {
        var entry = menu.Entry!;
        var targets = menu.Targets;
        var recycleTargets = store.SelectedRecycleEntries();
        bool single = targets.Count == 1;
        RecycleEntry? recycleEntry = single ? store.RecycleEntryForPath(entry.Path) : null;
        bool canRestore = recycleTargets.Count > 0;
        string displayName = single ? entry.DisplayName(store.ShowExtensions.Value) : Awaf.Core.Loc.T($"{targets.Count} 个项目");
        string subtitle = single && recycleEntry is not null
            ? Awaf.Core.Loc.T($"{recycleEntry.StatusLabel} · 删除于 {(recycleEntry.DeletedAt == DateTime.MinValue ? Awaf.Core.Loc.T("未知") : Formatting.RelativeDate(recycleEntry.DeletedAt, DateTime.Now))}")
            : Awaf.Core.Loc.T("已选择 ") + targets.Count + Awaf.Core.Loc.T(" 项");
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
        quick.Children.Add(QuickButton(store, "ctx-q-restore", UiIcons.RotateCcw, Awaf.Core.Loc.T("还原"), store.RestoreSelectedRecycle, disabled: !canRestore));
        quick.Children.Add(QuickButton(store, "ctx-q-delete", UiIcons.Alert, Awaf.Core.Loc.T("永久删除"), store.DeleteSelectedRecyclePermanently, danger: true, disabled: !canRestore));
        quick.Children.Add(QuickButton(store, "ctx-q-copy", UiIcons.Copy, Awaf.Core.Loc.T("复制原位置"), () =>
        {
            string path = recycleEntry?.OriginalPath ?? "";
            if (path.Length > 0) store.CopyPathToClipboard(path);
        }, disabled: recycleEntry is null || recycleEntry.OriginalPath.Length == 0));
        quick.Children.Add(QuickButton(store, "ctx-q-properties", UiIcons.Info, Awaf.Core.Loc.T("属性"), () => store.ShowProperties(entry), disabled: !single));
        items.Add(quick);

        items.Add(Item(store, "ctx-recycle-restore", Awaf.Core.Loc.T("还原"), UiIcons.RotateCcw, store.RestoreSelectedRecycle, disabled: !canRestore));
        items.Add(Item(store, "ctx-recycle-delete-perm", Awaf.Core.Loc.T("永久删除"), UiIcons.Alert, store.DeleteSelectedRecyclePermanently, danger: true, disabled: !canRestore, hint: "Delete"));
        items.Add(Separator());
        if (single && recycleEntry is not null)
        {
            items.Add(Item(store, "ctx-recycle-copy-path", Awaf.Core.Loc.T("复制原位置路径"), UiIcons.Link, () => store.CopyPathToClipboard(recycleEntry.OriginalPath), disabled: recycleEntry.OriginalPath.Length == 0));
            items.Add(Item(store, "ctx-properties", Awaf.Core.Loc.T("属性"), UiIcons.Info, () => store.ShowProperties(entry), hint: "Alt+Enter"));
            items.Add(Separator());
        }
        items.Add(Item(store, "ctx-recycle-empty", Awaf.Core.Loc.T("清空回收站"), UiIcons.Trash, store.EmptyRecycleBin, danger: true, disabled: store.RecycleCount == 0));
    }

    static void BuildEntryMenu(AwafStore store, ContextMenuState menu, NodeList items)
    {
        var entry = menu.Entry!;
        var targets = menu.Targets;
        if (store.IsRecycleView)
        {
            BuildRecycleEntryMenu(store, menu, items);
            return;
        }
        // ---- v0.8 archive browsing: tailored read-only archive entry menu ----
        if (store.IsArchiveView)
        {
            BuildArchiveEntryMenu(store, menu, items);
            return;
        }
        bool multi = targets.Count > 1;
        bool single = targets.Count == 1;
        bool library = store.ActiveLibraryId is not null;
        string displayName = targets.Count == 1 ? entry.DisplayName(store.ShowExtensions.Value) : Awaf.Core.Loc.T($"{targets.Count} 个项目");
        string subtitle = targets.Count == 1
            ? (entry.IsDirectory ? Awaf.Core.Loc.T("文件夹 · ") + Formatting.RelativeDate(entry.Modified, DateTime.Now) : $"{entry.TypeName} · {Formatting.Size(entry.Size)}")
            : Awaf.Core.Loc.T("已选择 ") + targets.Count + Awaf.Core.Loc.T(" 项");

        items.Add(new Div
        {
            Class = (ClassValue)"ctx-head",
            Children =
            [
                new Div { Class = (ClassValue)("ctx-head-icon tone-" + FileVisuals.Tone(entry.Kind)), Children = [Ui.Glyph(single ? UiIcons.ForKind(entry.Kind) : UiIcons.Layers, "20px")] },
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

        // Quick action strip (Arke-style)
        var quick = new Div { Class = (ClassValue)"ctx-quick" };
        quick.Children.Add(QuickButton(store, "ctx-q-cut", UiIcons.Scissors, Awaf.Core.Loc.T("剪切"), () => store.CopySelection(true)));
        quick.Children.Add(QuickButton(store, "ctx-q-copy", UiIcons.Copy, Awaf.Core.Loc.T("复制"), () => store.CopySelection(false)));
        quick.Children.Add(QuickButton(store, "ctx-q-rename", UiIcons.Pencil, Awaf.Core.Loc.T("重命名"), store.PromptRename, disabled: PathUtil.IsDriveRoot(entry.Path)));
        quick.Children.Add(QuickButton(store, "ctx-q-delete", UiIcons.Trash, Awaf.Core.Loc.T("删除"), () => store.DeleteSelection(false), danger: true));
        items.Add(quick);

        if (single)
        {
            items.Add(Item(store, "ctx-open", entry.IsDirectory ? Awaf.Core.Loc.T("打开") : Awaf.Core.Loc.T("打开"), UiIcons.FolderOpen, () => _ = store.OpenEntryAsync(entry), hint: "Enter"));
            if (entry.IsDirectory)
                items.Add(Item(store, "ctx-open-tab", Awaf.Core.Loc.T("在新标签页中打开"), UiIcons.FolderPlus, () => _ = store.OpenEntryInNewTabAsync(entry)));
            if (!entry.IsDirectory && !library)
                items.Add(Item(store, "ctx-open-with", Awaf.Core.Loc.T("打开方式..."), UiIcons.ExternalLink, () => store.OpenWithDialog(entry.Path)));
            if (entry.IsDirectory)
            {
                items.Add(Item(store, "ctx-paste-into", Awaf.Core.Loc.T("粘贴到文件夹"), UiIcons.Clipboard, () => _ = store.PasteIntoFolderAsync(entry.Path), disabled: store.Clipboard is null, hint: "Ctrl+V"));
                items.Add(Item(store, "ctx-paste-shortcut", Awaf.Core.Loc.T("粘贴快捷方式到此文件夹"), UiIcons.Link, () => _ = store.PasteShortcutsIntoFolderAsync(entry.Path), disabled: store.Clipboard is null));
            }
            items.Add(Item(store, "ctx-quicklook", Awaf.Core.Loc.T("快速查看"), UiIcons.Eye, store.OpenQuickLook, hint: "Space"));
            if (library)
                items.Add(Item(store, "ctx-open-location", Awaf.Core.Loc.T("打开所在文件夹"), UiIcons.FolderOpen, () =>
                {
                    string? parent = Path.GetDirectoryName(entry.Path);
                    if (!string.IsNullOrEmpty(parent)) _ = store.NavigateAsync(parent, true, false, entry.Path);
                }));
            if (store.Search.Peek() is not null)
                items.Add(Item(store, "ctx-reveal-location", Awaf.Core.Loc.T("打开所在位置"), UiIcons.Orbit, () =>
                {
                    string? parent = Path.GetDirectoryName(entry.Path);
                    if (!string.IsNullOrEmpty(parent)) _ = store.NavigateAsync(parent, true, false, entry.Path);
                }));
            if (store.CanExtractArchive(entry))
            {
                items.Add(Item(store, "ctx-extract-subfolder", library ? Awaf.Core.Loc.T("解压到子文件夹（聚合视图只读）") : Awaf.Core.Loc.T("解压到子文件夹"), UiIcons.FolderPlus, () => _ = store.ExtractArchiveToSubfolderAsync(entry), disabled: library, hint: library ? Awaf.Core.Loc.T("只读") : null));
                items.Add(Item(store, "ctx-extract-here", library ? Awaf.Core.Loc.T("解压到当前文件夹（聚合视图只读）") : Awaf.Core.Loc.T("解压到当前文件夹"), UiIcons.Package, () => _ = store.ExtractArchiveHereAsync(entry), disabled: library, hint: library ? Awaf.Core.Loc.T("只读") : null));
            }
        }
        else
        {
            items.Add(Item(store, "ctx-copy-multi", Awaf.Core.Loc.T($"复制 {targets.Count} 个项目"), UiIcons.Copy, () => store.CopySelection(false), hint: "Ctrl+C"));
            items.Add(Item(store, "ctx-cut-multi", Awaf.Core.Loc.T($"剪切 {targets.Count} 个项目"), UiIcons.Scissors, () => store.CopySelection(true), hint: "Ctrl+X"));
            items.Add(Item(store, "ctx-batch-rename", Awaf.Core.Loc.T("批量重命名…"), UiIcons.Pencil, store.PromptRename, hint: "F2"));
        }
        if (targets.Count > 0 && (library || store.CanCompressSelection(targets)))
        {
            string? compressHint = library ? Awaf.Core.Loc.T("只读") : null;
            items.Add(Item(store, "ctx-compress-zip", library ? Awaf.Core.Loc.T("压缩为 ZIP（聚合视图只读）") : targets.Count == 1 ? Awaf.Core.Loc.T("压缩为 ZIP") : Awaf.Core.Loc.T($"压缩 {targets.Count} 项为 ZIP"), UiIcons.Package, () => _ = store.CompressSelectionToZipAsync(targets), disabled: library, hint: compressHint));
            items.Add(Item(store, "ctx-compress-tar", library ? Awaf.Core.Loc.T("压缩为 TAR（聚合视图只读）") : targets.Count == 1 ? Awaf.Core.Loc.T("压缩为 TAR") : Awaf.Core.Loc.T($"压缩 {targets.Count} 项为 TAR"), UiIcons.Package, () => _ = store.CompressSelectionToAsync(targets, ArchiveFormat.Tar), disabled: library, hint: compressHint));
            items.Add(Item(store, "ctx-compress-tar-gz", library ? Awaf.Core.Loc.T("压缩为 TAR.GZ（聚合视图只读）") : targets.Count == 1 ? Awaf.Core.Loc.T("压缩为 TAR.GZ") : Awaf.Core.Loc.T($"压缩 {targets.Count} 项为 TAR.GZ"), UiIcons.Package, () => _ = store.CompressSelectionToAsync(targets, ArchiveFormat.TarGz), disabled: library, hint: compressHint));
        }
        items.Add(Separator());
        if (!library && !store.IsRecycleView && !store.IsArchiveView)
        {
            items.Add(new Text(Awaf.Core.Loc.T("发送到")) { Class = (ClassValue)"ctx-section" });
            items.Add(Item(store, "ctx-send-desktop", Awaf.Core.Loc.T("桌面"), UiIcons.Desktop, () => _ = store.SendSelectedToDesktopAsync()));
            items.Add(Item(store, "ctx-send-documents", Awaf.Core.Loc.T("文档"), UiIcons.FileText, () => _ = store.SendSelectedToDocumentsAsync()));
            items.Add(Item(store, "ctx-send-downloads", Awaf.Core.Loc.T("下载"), UiIcons.Download, () => _ = store.SendSelectedToDownloadsAsync()));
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
            items.Add(Item(store, "ctx-copy-path", Awaf.Core.Loc.T("复制完整路径"), UiIcons.Link, () => store.CopySelectedPathsToClipboard()));
            items.Add(Item(store, "ctx-copy-path-quoted", Awaf.Core.Loc.T("复制为路径"), UiIcons.Copy, () => store.CopySelectedPathsToClipboard(quoted: true)));
        }
        items.Add(Separator());
        items.Add(Item(store, "ctx-recycle", Awaf.Core.Loc.T("移到回收站"), UiIcons.Trash, () => store.DeleteSelection(false), hint: "Delete"));
        items.Add(Item(store, "ctx-delete-perm", Awaf.Core.Loc.T("永久删除"), UiIcons.Alert, () => store.DeleteSelection(true), danger: true, hint: "Shift+Delete"));
    }

    static Node QuickButton(AwafStore store, string id, SvgDocument icon, string label, Action action, bool danger = false, bool disabled = false)
    {
        var button = new AwAUI.UI.Button
        {
            Id = id,
            Class = (ClassValue)("ctx-quick-btn" + (danger ? " danger" : "") + (disabled ? " disabled" : "")),
            Disabled = disabled,
            OnClick = disabled ? null : _ =>
            {
                store.CloseContextMenu();
                action();
            },
            Children =
            [
                new Div { Class = (ClassValue)"ctx-quick-icon", Children = [Ui.Glyph(icon, "16px")] },
                new Text(label) { Class = (ClassValue)"ctx-quick-label" },
            ],
        };
        button.Attributes["aria-label"] = label;
        return button;
    }

    static Node Item(AwafStore store, string id, string label, SvgDocument icon, Action action, bool danger = false, bool disabled = false, string? hint = null)
    {
        var children = new NodeList
        {
            new Div { Class = (ClassValue)"ctx-icon", Children = [Ui.Glyph(icon, "14px")] },
            new Text(label) { Class = (ClassValue)"ctx-label" },
        };
        if (hint is not null) children.Add(new Text(hint) { Class = (ClassValue)"ctx-hint" });
        string cls = "ctx-item" + (danger ? " danger" : "") + (disabled ? " disabled" : "");
        var item = new Div
        {
            Id = id,
            Class = (ClassValue)cls,
            OnClick = disabled ? null : _ =>
            {
                store.CloseContextMenu();
                action();
            },
            Children = children,
        };
        item.Attributes["role"] = "menuitem";
        if (disabled) item.Attributes["aria-disabled"] = "true";
        return item;
    }

    static Node Separator() => new Div { Class = (ClassValue)"ctx-sep" };
}

/// <summary>Custom right-click menu for sidebar tabs: rename, duplicate, pin, isolate or close.</summary>
public sealed class TabContextMenuOverlay : Component
{
    readonly Ref<Element> _rootRef = new();

    protected override void OnMount()
    {
        base.OnMount();
        if (TryUse<AwafStore>(out var store)) store.FocusLater(_rootRef);
    }

    protected override Node Build()
    {
        var store = Use<AwafStore>();
        var menu = store.TabMenu.Value;
        if (menu is null) return new Div();
        int index = menu.TabIndex;
        if (index < 0 || index >= store.Tabs.Count) return new Div();
        var viewport = Root?.ViewportSize ?? new Size(1440, 900);
        double x = Math.Clamp(menu.X, 8, Math.Max(8, viewport.Width - 344));
        double y = Math.Clamp(menu.Y, 8, Math.Max(8, viewport.Height - 248));
        var items = BuildTabMenuItems(store, menu);
        var tabMenuPanel = BuildTabMenuPanel(store, menu, popup: false, items, x, y);
        return new Div
        {
            Ref = _rootRef,
            TabIndex = 0,
            Class = (ClassValue)(ThemeRuntime.ScopeClass(store) + " overlay-layer ctx-backdrop"),
            OnPointerDown = _ => store.CloseTabMenu(),
            OnClick = _ => store.CloseTabMenu(),
            OnKeyDown = e =>
            {
                if (!e.Key.Equals("Escape", StringComparison.OrdinalIgnoreCase)) return;
                e.PreventDefault();
                e.StopPropagation();
                store.CloseTabMenu();
            },
            Children = [tabMenuPanel],
        };
    }

    internal static NodeList BuildTabMenuItems(AwafStore store, TabMenuState menu)
    {
        var items = new NodeList();
        int index = menu.TabIndex;
        if (index < 0 || index >= store.Tabs.Count) return items;
        var tab = store.Tabs[index];
        items.Add(new Text(tab.Title) { Class = (ClassValue)"ctx-section" });
        items.Add(TabItem(store, "tab-menu-rename", Awaf.Core.Loc.T("重命名标签页…"), UiIcons.Pencil, () => store.PromptRenameTab(index)));
        items.Add(TabItem(store, "tab-menu-duplicate", Awaf.Core.Loc.T("复制标签页"), UiIcons.Copy, () => _ = store.DuplicateTabAsync(index)));
        items.Add(TabItem(store, "tab-menu-pin", tab.Pinned ? Awaf.Core.Loc.T("取消固定标签页") : Awaf.Core.Loc.T("固定标签页"), tab.Pinned ? UiIcons.Pin : UiIcons.PinFilled, () => store.TogglePinTab(index)));
        items.Add(Separator());
        items.Add(TabItem(store, "tab-menu-close-others", Awaf.Core.Loc.T("关闭其他标签页"), UiIcons.Close, () => _ = store.CloseOtherTabsAsync(index), disabled: store.Tabs.Count <= 1));
        items.Add(TabItem(store, "tab-menu-close", Awaf.Core.Loc.T("关闭标签页"), UiIcons.Trash, () => _ = store.CloseTabAsync(index), danger: true));
        return items;
    }

    internal static Div BuildTabMenuPanel(AwafStore store, TabMenuState menu, bool popup, NodeList items, double x = 0, double y = 0)
    {
        var tabMenuPanel = new Div
        {
            Class = (ClassValue)("ctx-menu ctx-tab-menu" + (popup ? " ctx-menu-popup" : "")),
            Style = popup ? "" : $"left:{x.ToString("0", CultureInfo.InvariantCulture)}px;top:{y.ToString("0", CultureInfo.InvariantCulture)}px;",
            OnPointerDown = e => e.StopPropagation(),
            OnClick = e => e.StopPropagation(),
            Children = items,
        };
        tabMenuPanel.Attributes["role"] = "menu";
        tabMenuPanel.Attributes["aria-label"] = Awaf.Core.Loc.T("标签页菜单");
        return tabMenuPanel;
    }

    static Node TabItem(AwafStore store, string id, string label, SvgDocument icon, Action action, bool danger = false, bool disabled = false)
    {
        var item = new Div
        {
            Id = id,
            Class = (ClassValue)("ctx-item" + (danger ? " danger" : "") + (disabled ? " disabled" : "")),
            OnClick = disabled ? null : _ =>
            {
                store.CloseTabMenu();
                action();
            },
            Children =
            [
                new Div { Class = (ClassValue)"ctx-icon", Children = [Ui.Glyph(icon, "14px")] },
                new Text(label) { Class = (ClassValue)"ctx-label" },
            ],
        };
        item.Attributes["role"] = "menuitem";
        if (disabled) item.Attributes["aria-disabled"] = "true";
        return item;
    }

    static Node Separator() => new Div { Class = (ClassValue)"ctx-sep" };
}
