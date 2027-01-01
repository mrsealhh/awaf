using System.Globalization;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.Svg;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Dual-pane / split workspace: the primary workspace on the left and an independent secondary folder pane on the right.
/// Each pane owns its header (title, breadcrumbs, navigation buttons) and file listing; the active pane is highlighted.
/// </summary>
public sealed class DualPaneView : Component
{
    protected override void OnMount()
    {
        base.OnMount();
        if (TryUse<AwafStore>(out var store)) store.EnsureSecondaryLoaded();
    }

    protected override Node Build()
    {
        var store = Use<AwafStore>();
        _ = store.DualPaneEnabled.Value;
        _ = store.ActivePane.Value;
        _ = store.SplitVersion.Value;
        _ = store.ShowPreview.Value;
        _ = store.PreviewPaneWidth.Value;
        var root = new Div { Id = "dual-pane", Class = (ClassValue)"dual-pane" };
        root.Children.Add(BuildPane(store, PaneSide.Primary));
        root.Children.Add(BuildPane(store, PaneSide.Secondary));
        return root;
    }

    static Node BuildPane(AwafStore store, PaneSide side)
    {
        bool primary = side == PaneSide.Primary;
        bool active = store.DualPaneEnabled.Peek() && store.ActivePane.Peek() == side;
        var pane = new Div
        {
            Id = primary ? "pane-left" : "pane-right",
            Class = (ClassValue)store.SplitPaneClass(side),
        };
        pane.Attributes["data-pane"] = primary ? "primary" : "secondary";
        pane.Attributes["role"] = "region";
        pane.Attributes["aria-label"] = primary ? Awaf.Core.Loc.T("左侧窗格") : Awaf.Core.Loc.T("右侧窗格");
        pane.OnPointerDown = e =>
        {
            if (e.Button == PointerButtons.Left) store.ActivatePane(side);
        };
        pane.Children.Add(new SplitPaneHeaderView(side));

        var content = new Div { Class = (ClassValue)"content-split split-pane-content" };
        if (primary)
        {
            if (store.IsHome)
            {
                content.Children.Add(new HomeView());
            }
            else
            {
                content.Children.Add(new FileAreaView());
                if (store.ShowPreview.Value && active) content.Children.Add(PreviewPaneShell.Wrap(store, new PreviewPaneView(), "preview-resize-handle"));
            }
        }
        else
        {
            content.Children.Add(new SecondaryFileAreaView());
            if (store.ShowPreview.Value && active) content.Children.Add(PreviewPaneShell.Wrap(store, new SecondaryPreviewPaneView(), "secondary-preview-resize-handle"));
        }
        pane.Children.Add(content);
        return pane;
    }
}

/// <summary>Compact per-pane header: title badge, back/forward/up/refresh, clickable breadcrumbs and pane controls.</summary>
public sealed class SplitPaneHeaderView : Component
{
    readonly PaneSide _side;

    public SplitPaneHeaderView(PaneSide side) => _side = side;

    protected override Node Build()
    {
        var store = Use<AwafStore>();
        bool primary = _side == PaneSide.Primary;
        _ = store.DualPaneEnabled.Value;
        _ = store.ActivePane.Value;
        _ = store.SplitVersion.Value;
        _ = store.TabsVersion.Value;
        _ = store.Listing.Value;
        _ = store.SecondaryListing.Value;
        _ = store.ShowPreview.Value;
        _ = store.KeymapVersion.Value;
        _ = store.DragVersion.Value;
        _ = store.FolderSizeVersion.Value;

        bool active = store.DualPaneEnabled.Peek() && store.ActivePane.Peek() == _side;
        string prefix = primary ? "pane-left" : "pane-right";
        string location = primary
            ? (store.IsHome ? Locations.Home : store.ActiveTabModel.Location)
            : store.SecondaryLocation;
        string title = primary
            ? (store.IsHome ? Awaf.Core.Loc.T("主页") : store.ActiveTabModel.Title)
            : store.SecondaryTitle;
        bool canBack = primary ? store.CanGoBack : store.SecondaryCanGoBack;
        bool canForward = primary ? store.CanGoForward : store.SecondaryCanGoForward;
        bool canUp = primary ? store.CanGoUp : store.SecondaryCanUp;

        var header = new Div
        {
            Id = prefix + "-header",
            Class = (ClassValue)("toolbar split-pane-header" + (active ? " is-active" : "")),
        };

        var heading = new Div { Class = (ClassValue)"split-pane-heading" };
        heading.Children.Add(new Div
        {
            Class = (ClassValue)"split-pane-badge",
            Children = [new Text(primary ? Awaf.Core.Loc.T("左") : Awaf.Core.Loc.T("右"))],
        });
        var titleText = new Text(title) { Id = prefix + "-title", Class = (ClassValue)"split-pane-title" };
        titleText.Attributes["title"] = location;
        heading.Children.Add(titleText);
        header.Children.Add(heading);

        var nav = new Div { Class = (ClassValue)"split-pane-nav" };
        nav.Children.Add(Ui.IconButton(prefix + "-back", UiIcons.ArrowLeft, Awaf.Core.Loc.T("后退"), e =>
        {
            e.StopPropagation();
            store.ActivatePane(_side);
            if (primary) _ = store.GoBackAsync();
            else _ = store.SecondaryGoBackAsync();
        }, "icon-btn split-nav-btn", disabled: !canBack, size: "15px"));
        nav.Children.Add(Ui.IconButton(prefix + "-forward", UiIcons.ArrowRight, Awaf.Core.Loc.T("前进"), e =>
        {
            e.StopPropagation();
            store.ActivatePane(_side);
            if (primary) _ = store.GoForwardAsync();
            else _ = store.SecondaryGoForwardAsync();
        }, "icon-btn split-nav-btn", disabled: !canForward, size: "15px"));
        nav.Children.Add(Ui.IconButton(prefix + "-up", UiIcons.ArrowUp, Awaf.Core.Loc.T("上一级"), e =>
        {
            e.StopPropagation();
            store.ActivatePane(_side);
            if (primary) _ = store.NavigateUpAsync();
            else _ = store.SecondaryNavigateUpAsync();
        }, "icon-btn split-nav-btn", disabled: !canUp, size: "15px"));
        nav.Children.Add(Ui.IconButton(prefix + "-refresh", UiIcons.Refresh, Awaf.Core.Loc.T("刷新"), e =>
        {
            e.StopPropagation();
            store.ActivatePane(_side);
            if (primary) _ = store.RefreshAsync();
            else _ = store.SecondaryRefreshAsync();
        }, "icon-btn split-nav-btn", size: "14px"));
        header.Children.Add(nav);

        var crumbs = new Div
        {
            Id = prefix + "-crumbs",
            Class = (ClassValue)"breadcrumbs split-breadcrumbs",
        };
        crumbs.Attributes["title"] = location;
        AddBreadcrumbs(store, crumbs, _side, location);
        header.Children.Add(crumbs);

        var actions = new Div { Class = (ClassValue)"toolbar-actions split-pane-actions" };
        actions.Children.Add(Ui.IconButton(prefix + "-preview", UiIcons.PanelRight,
            store.ShowPreview.Peek() ? Awaf.Core.Loc.T("隐藏预览窗格") : Awaf.Core.Loc.T("显示预览窗格"),
            e =>
            {
                e.StopPropagation();
                store.ActivatePane(_side);
                store.TogglePreview();
            },
            store.ShowPreview.Peek() ? "icon-btn tb-icon is-active" : "icon-btn tb-icon",
            size: "15px"));
        if (primary)
        {
            actions.Children.Add(Ui.IconButton("tb-dual-pane", UiIcons.Columns,
                Awaf.Core.Loc.T($"退出双窗格 ({store.EffectiveShortcutDisplay("dual-pane")})"),
                e =>
                {
                    e.StopPropagation();
                    store.SetDualPaneEnabled(false);
                },
                "icon-btn tb-icon is-active",
                size: "15px"));
        }
        else
        {
            actions.Children.Add(Ui.IconButton("pane-right-close", UiIcons.Close,
                Awaf.Core.Loc.T($"关闭右侧窗格，返回单窗格 ({store.EffectiveShortcutDisplay("dual-pane")})"),
                e =>
                {
                    e.StopPropagation();
                    store.SetDualPaneEnabled(false);
                },
                "icon-btn tb-icon split-close-btn",
                size: "14px"));
        }
        header.Children.Add(actions);
        return header;
    }

    static void AddBreadcrumbs(AwafStore store, Div crumbs, PaneSide side, string location)
    {
        bool primary = side == PaneSide.Primary;
        string prefix = primary ? "pane-left" : "pane-right";
        if (Locations.IsHome(location))
        {
            crumbs.Children.Add(Ui.Glyph(UiIcons.Home, "14px", "crumb-home-icon"));
            crumbs.Children.Add(new Text(primary ? Awaf.Core.Loc.T("主页") : Awaf.Core.Loc.T("右侧窗格")) { Class = (ClassValue)"crumb-static is-current" });
            return;
        }
        if (string.IsNullOrWhiteSpace(location))
        {
            crumbs.Children.Add(new Text(Awaf.Core.Loc.T("尚未加载")) { Class = (ClassValue)"crumb-static" });
            return;
        }
        if (Locations.IsRecycle(location) || Locations.TryGetLibraryId(location, out _) || Locations.TryParseArchiveChain(location, out _))
        {
            crumbs.Children.Add(Ui.Glyph(UiIcons.Folder, "14px", "crumb-home-icon"));
            crumbs.Children.Add(new Text(primary ? store.ActiveTabModel.Title : location) { Class = (ClassValue)"crumb-static is-current" });
            return;
        }
        var segments = PathUtil.SplitSegments(location);
        crumbs.Children.Add(Ui.Glyph(UiIcons.Folder, "14px", "crumb-home-icon"));
        for (int i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            if (i > 0) crumbs.Children.Add(Ui.Glyph(UiIcons.ChevronRight, "12px", "crumb-sep"));
            bool current = i == segments.Count - 1;
            string target = seg.Path;
            string cls = "crumb" + (current ? " is-current" : "");
            if (primary) cls += store.CrumbDropClass(i);
            else cls += store.DropZoneClass(target);
            var crumb = new AwAUI.UI.Button
            {
                Id = prefix + "-crumb-" + i.ToString(CultureInfo.InvariantCulture),
                Class = (ClassValue)cls,
                OnClick = e =>
                {
                    e.StopPropagation();
                    if (primary)
                    {
                        store.ActivatePane(PaneSide.Primary);
                        _ = store.NavigateAsync(target);
                    }
                    else
                    {
                        _ = store.NavigateSecondaryAsync(target);
                    }
                },
                Children = [new Text(seg.Label)],
            };
            crumb.Attributes["title"] = seg.Path;
            if (primary) crumb.Attributes["data-crumb-index"] = i.ToString(CultureInfo.InvariantCulture);
            else crumb.Attributes["data-drop-path"] = target;
            crumbs.Children.Add(crumb);
        }
    }
}

/// <summary>Real-folder file listing for the secondary split pane with independent selection, preview and context menu.</summary>
public sealed class SecondaryFileAreaView : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        var listing = store.SecondaryListing.Value;
        _ = store.SplitVersion.Value;
        _ = store.SecondarySelectionVersion.Value;
        _ = store.ShowExtensions.Value;
        _ = store.DragVersion.Value;
        _ = store.ClipboardVersion.Value;
        _ = store.UseShellIcons.Value;
        _ = store.ShellIconVersion.Value;
        _ = store.ShowHidden.Value;
        _ = store.FoldersFirst.Value;
        _ = store.FolderSizeVersion.Value;

        var card = new Div
        {
            Id = "secondary-file-card",
            Class = (ClassValue)("file-card split-file-card" + store.BackgroundDropClassFor(PaneSide.Secondary)),
        };
        card.Attributes["role"] = "region";
        card.Attributes["aria-label"] = Awaf.Core.Loc.T("右侧文件区域");
        card.Attributes["data-drop-background"] = "secondary-file-area";
        card.OnPointerDown = e =>
        {
            if (e.Button == PointerButtons.Right && !AwafStore.IsInteractivePointerTarget(e.Target))
            {
                e.PreventDefault();
                e.StopPropagation();
                store.OpenSecondaryBackgroundContextMenu(e.Position.X, e.Position.Y);
            }
        };
        card.OnClick = e =>
        {
            if (store.ConsumeDragClickSuppression()) { e.StopPropagation(); return; }
            if (AwafStore.HasFileRowTarget(e.Target) || AwafStore.IsInteractivePointerTarget(e.Target)) return;
            store.ActivatePane(PaneSide.Secondary);
            store.ClearSecondarySelection();
        };

        if (listing.Loading)
        {
            card.Children.Add(BuildState(UiIcons.Refresh, Awaf.Core.Loc.T("正在读取右侧文件夹…"), listing.Path, loading: true));
            return card;
        }
        if (!listing.Success)
        {
            card.Children.Add(BuildState(UiIcons.Alert, Awaf.Core.Loc.T("无法访问此文件夹"), (listing.Error ?? "") + "  " + listing.Path, isError: true, actions:
            [
                Ui.Button("secondary-listing-retry", Awaf.Core.Loc.T("重试"), __ => _ = store.SecondaryRefreshAsync(), "btn primary sm"),
                Ui.Button("secondary-listing-up", Awaf.Core.Loc.T("上一级"), __ => _ = store.SecondaryNavigateUpAsync(), "btn sm"),
            ]));
            return card;
        }
        if (listing.AllEntries.Count == 0)
        {
            card.Children.Add(BuildState(UiIcons.FolderOpen, Awaf.Core.Loc.T("此文件夹为空"), Awaf.Core.Loc.T("右侧窗格可独立浏览真实文件夹；可在此新建项目或把左侧文件拖入。"), actions:
            [
                Ui.IconTextButton("secondary-empty-new-folder", UiIcons.FolderPlus, Awaf.Core.Loc.T("新建文件夹"), _ => store.PromptNewFolderSecondary(), "btn primary sm", iconSize: "14px"),
                Ui.IconTextButton("secondary-empty-new-file", UiIcons.FilePlus, Awaf.Core.Loc.T("新建文件"), _ => store.PromptNewFileSecondary(), "btn sm", iconSize: "14px"),
            ]));
            return card;
        }

        var head = new Div { Class = (ClassValue)"file-head split-file-head" };
        head.Children.Add(new Div { Class = (ClassValue)"th static", Children = [new Text(Awaf.Core.Loc.T("名称"))] });
        head.Children.Add(new Div { Class = (ClassValue)"th static", Children = [new Text(Awaf.Core.Loc.T("修改时间"))] });
        head.Children.Add(new Div { Class = (ClassValue)"th static", Children = [new Text(Awaf.Core.Loc.T("类型"))] });
        head.Children.Add(new Div { Class = (ClassValue)"th static align-right", Children = [new Text(Awaf.Core.Loc.T("大小"))] });
        card.Children.Add(head);

        var scroll = new Div
        {
            Id = "secondary-file-scroll",
            Class = (ClassValue)"file-scroll split-file-scroll",
        };
        scroll.Attributes["role"] = "listbox";
        scroll.Attributes["aria-label"] = Awaf.Core.Loc.T("右侧文件列表");
        scroll.Attributes["aria-multiselectable"] = "true";
        scroll.OnPointerDown = e =>
        {
            if (e.Button == PointerButtons.Right)
            {
                if (!ReferenceEquals(e.Target, e.CurrentTarget)) return;
                e.PreventDefault();
                e.StopPropagation();
                store.OpenSecondaryBackgroundContextMenu(e.Position.X, e.Position.Y);
                return;
            }
            if (e.Button == PointerButtons.Left && !AwafStore.HasFileRowTarget(e.Target) && !AwafStore.IsInteractivePointerTarget(e.Target))
                store.ArmMarqueeSelection(e.Position, e.PointerId, e.Modifiers, PaneSide.Secondary, "secondary-file-scroll");
        };
        scroll.OnClick = e =>
        {
            if (store.ConsumeDragClickSuppression()) { e.StopPropagation(); return; }
            if (AwafStore.HasFileRowTarget(e.Target) || AwafStore.IsInteractivePointerTarget(e.Target)) return;
            store.ActivatePane(PaneSide.Secondary);
            store.ClearSecondarySelection();
        };
        for (int i = 0; i < listing.Entries.Count; i++)
            scroll.Children.Add(BuildRow(store, listing.Entries[i], i));
        card.Children.Add(scroll);
        return card;
    }

    static Node BuildRow(AwafStore store, FileEntry entry, int index)
    {
        bool selected = store.IsSecondarySelected(entry.Path);
        bool cut = store.IsCut(entry.Path);
        string display = entry.DisplayName(store.ShowExtensions.Value);
        string cls = Ui.Cx(("file-row", true), ("split-row", true), ("is-selected", selected), ("is-cut", cut)) + store.RowDragClass(entry.Path);

        var nameCell = new Div
        {
            Class = (ClassValue)"cell cell-name",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)("file-icon tone-" + FileVisuals.Tone(entry.Kind)),
                    Children = [ShellIconUi.ForEntry(store, entry, 16, UiIcons.ForKind(entry.Kind), "icon-glyph", large: false, alt: display)],
                },
                new Text(display) { Class = (ClassValue)"file-name" },
            ],
        };
        if (entry.IsReparsePoint) nameCell.Children.Add(Ui.Glyph(UiIcons.Link, "12px", "file-link"));
        if (cut) nameCell.Children.Add(new Text(Awaf.Core.Loc.T("剪切")) { Class = (ClassValue)"cut-pill" });

        var modified = new Div
        {
            Class = (ClassValue)"cell cell-muted cell-date",
            Children = [new Text(entry.Modified == DateTime.MinValue ? "—" : Formatting.RelativeDate(entry.Modified, DateTime.Now))],
        };
        modified.Attributes["title"] = entry.Modified == DateTime.MinValue ? Awaf.Core.Loc.T("修改时间未知") : Formatting.FullDate(entry.Modified);

        var secondarySize = new Div
        {
            Class = (ClassValue)"cell cell-muted cell-size",
            Children = [new Text(store.SizeDisplay(entry))],
        };
        if (entry.IsDirectory)
        {
            string? sizeTip = store.SizeTooltip(entry);
            if (!string.IsNullOrEmpty(sizeTip)) secondarySize.Attributes["title"] = sizeTip;
        }

        var row = new Div
        {
            Id = "secondary-row-" + index,
            Key = "sec:" + entry.Path,
            Class = (ClassValue)cls,
            Children =
            [
                nameCell,
                modified,
                new Div { Class = (ClassValue)"cell cell-muted cell-type", Children = [new Text(entry.TypeName)] },
                secondarySize,
            ],
        };
        row.Attributes["role"] = "option";
        row.Attributes["aria-selected"] = selected ? "true" : "false";
        row.Attributes["aria-label"] = display;
        row.Attributes["title"] = entry.Path;
        row.Attributes["data-row-path"] = entry.Path;
        row.Attributes["data-row-kind"] = entry.IsDirectory ? "folder" : "file";
        row.Attributes["data-pane"] = "secondary";
        row.OnClick = e =>
        {
            e.StopPropagation();
            bool open = store.HandleSecondaryRowClick(entry, index, e.Modifiers);
            if (open) _ = store.OpenSecondaryEntryAsync(entry);
            else store.FocusListSoon();
        };
        row.OnPointerDown = e =>
        {
            if (e.Button == PointerButtons.Right)
            {
                e.PreventDefault();
                e.StopPropagation();
                store.OpenSecondaryRowContextMenu(entry, e.Position.X, e.Position.Y);
                return;
            }
            if (e.Button == PointerButtons.Left && !AwafStore.IsInteractivePointerTarget(e.Target))
                store.ArmSecondaryEntryDrag(entry, e.Position, e.PointerId);
        };
        return row;
    }

    static Node BuildState(SvgDocument icon, string title, string detail, bool loading = false, bool isError = false, Node[]? actions = null)
    {
        var children = new NodeList
        {
            new Div { Class = (ClassValue)("state-icon" + (loading ? " is-loading" : "") + (isError ? " is-error" : "")), Children = [Ui.Glyph(icon, "30px")] },
            new Text(title) { Class = (ClassValue)"state-title" },
            new Text(detail) { Class = (ClassValue)"state-detail" },
        };
        if (actions is { Length: > 0 })
        {
            var row = new Div { Class = (ClassValue)"state-actions" };
            foreach (var action in actions) row.Children.Add(action);
            children.Add(row);
        }
        return new Div { Class = (ClassValue)"file-state", Children = children };
    }
}

/// <summary>Preview pane bound to the secondary pane's independent selection.</summary>
public sealed class SecondaryPreviewPaneView : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        _ = store.SecondarySelectionVersion.Value;
        _ = store.SplitVersion.Value;
        _ = store.ShowPreview.Value;
        var target = store.SecondaryPreview.Value;
        var selected = store.SecondarySelectedEntries();
        bool singleLoaded = selected.Count == 1 && !target.Loading && target.Data is not null &&
            string.Equals(target.Data.Path, selected[0].Path, StringComparison.OrdinalIgnoreCase);
        var loadedData = singleLoaded ? target.Data : null;

        var children = new NodeList
        {
            new Div
            {
                Class = (ClassValue)"preview-head",
                Children =
                [
                    Ui.Glyph(UiIcons.Eye, "14px"),
                    new Text(Awaf.Core.Loc.T("预览")) { Class = (ClassValue)"preview-head-title" },
                    new Text(Awaf.Core.Loc.T("右侧窗格")) { Class = (ClassValue)"split-preview-tag" },
                    new Div { Class = (ClassValue)"flex-spacer" },
                    loadedData is { Kind: PreviewKind.Text } textData
                        ? Ui.IconTextButton("secondary-preview-copy-text", UiIcons.Copy, Awaf.Core.Loc.T("复制文本"), _ => store.CopyPreviewText(textData), "btn preview-copy-text-btn", disabled: string.IsNullOrEmpty(textData.Text), tooltip: PreviewUi.CopyTextTooltip(textData), iconSize: "12px")
                        : null,
                    Ui.IconButton("secondary-preview-close", UiIcons.Close, Awaf.Core.Loc.T("隐藏预览窗格"), _ => store.TogglePreview(), "icon-btn preview-close", size: "14px"),
                ],
            },
        };

        if (selected.Count == 0)
        {
            children.Add(PreviewUi.EmptyState(UiIcons.Eye, Awaf.Core.Loc.T("选择右侧文件以预览"), Awaf.Core.Loc.T("右侧窗格拥有独立选择与预览；点击文件即可预览图片、文本与元数据。")));
        }
        else if (selected.Count > 1)
        {
            var names = new Text(string.Join("、", selected.Take(4).Select(e => e.DisplayName(store.ShowExtensions.Value)))) { Class = (ClassValue)"preview-empty-text" };
            children.Add(new Div
            {
                Class = (ClassValue)"preview-empty",
                Children =
                [
                    new Div { Class = (ClassValue)"preview-empty-orb", Children = [Ui.Glyph(UiIcons.Layers, "28px")] },
                    new Text(Awaf.Core.Loc.T($"已选择 {selected.Count} 项")) { Class = (ClassValue)"preview-empty-title" },
                    names,
                    new Text(Awaf.Core.Loc.T("多选状态不显示单文件预览。")) { Class = (ClassValue)"preview-empty-text" },
                ],
            });
        }
        else if (target.Loading || target.Data is null || !string.Equals(target.Data.Path, selected[0].Path, StringComparison.OrdinalIgnoreCase))
        {
            children.Add(PreviewUi.StateCard(UiIcons.Sparkles, Awaf.Core.Loc.T("正在准备预览…"), selected[0].DisplayName(store.ShowExtensions.Value), loading: true, id: "secondary-preview-loading"));
        }
        else
        {
            children.Add(new Div
            {
                Class = (ClassValue)"preview-scroll",
                Children = [PreviewUi.DataContent(store, target.Data, large: false)],
            });
        }

        return new Div { Id = "secondary-preview-pane", Class = (ClassValue)"preview-pane split-preview-pane", Children = children };
    }
}

/// <summary>Wraps a preview pane with its left-edge drag handle and persisted width shell.</summary>
public static class PreviewPaneShell
{
    public static Node Wrap(AwafStore store, Node pane, string handleId)
    {
        var handle = new Div
        {
            Id = handleId,
            Class = (ClassValue)("preview-resize-handle" + (store.IsResizingPreview ? " is-resizing" : "")),
            OnPointerDown = e =>
            {
                if (e.Button != PointerButtons.Left) return;
                e.PreventDefault();
                e.StopPropagation();
                store.BeginPreviewResize(e.Position.X, e.PointerId);
            },
        };
        handle.Attributes["role"] = "separator";
        handle.Attributes["aria-orientation"] = "vertical";
        handle.Attributes["aria-label"] = Awaf.Core.Loc.T("拖动调整预览窗格宽度");
        handle.Attributes["title"] = Awaf.Core.Loc.T("拖动调整预览窗格宽度");
        return new Div
        {
            Class = (ClassValue)"preview-shell",
            Style = $"width:{store.PreviewPaneWidth.Value.ToString("0", System.Globalization.CultureInfo.InvariantCulture)}px;",
            Children = [handle, pane],
        };
    }
}
