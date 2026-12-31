using System.Globalization;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

public static class FileVisuals
{
    public static string Tone(FileKind kind) => kind switch
    {
        FileKind.Folder => "teal",
        FileKind.Code => "azure",
        FileKind.Config => "slate",
        FileKind.Text or FileKind.Markdown => "sky",
        FileKind.Pdf => "coral",
        FileKind.Document => "blue",
        FileKind.Spreadsheet => "mint",
        FileKind.Presentation => "orange",
        FileKind.Image or FileKind.Vector => "violet",
        FileKind.Video => "rose",
        FileKind.Audio => "mint",
        FileKind.Archive => "amber",
        FileKind.Executable => "indigo",
        FileKind.Shortcut => "cyan",
        FileKind.Font => "amber",
        FileKind.Database => "indigo",
        FileKind.Design => "pink",
        FileKind.Ebook => "amber",
        _ => "slate",
    };

    public static string SortLabel(SortColumn column) => column switch
    {
        SortColumn.Modified => Awaf.Core.Loc.T("修改时间"),
        SortColumn.Type => Awaf.Core.Loc.T("类型"),
        SortColumn.Size => Awaf.Core.Loc.T("大小"),
        _ => Awaf.Core.Loc.T("名称"),
    };
}

/// <summary>Main workspace column: path bar, file area with optional preview, and status row.</summary>
public sealed class MainAreaView : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        _ = store.ActiveTab.Value;
        _ = store.TabsVersion.Value;
        _ = store.DualPaneEnabled.Value;
        _ = store.ActivePane.Value;
        if (store.DualPaneEnabled.Value)
        {
            return new Div
            {
                Class = (ClassValue)"main-area is-split",
                Children = [new DualPaneView(), new StatusBarView()],
            };
        }
        bool home = store.IsHome;
        bool preview = store.ShowPreview.Value;
        _ = store.PreviewPaneWidth.Value;

        Node body;
        if (home)
        {
            body = new HomeView();
        }
        else
        {
            var split = new Div { Class = (ClassValue)"content-split", Children = [new FileAreaView()] };
            if (preview) split.Children.Add(PreviewPaneShell.Wrap(store, new PreviewPaneView(), "preview-resize-handle"));
            body = split;
        }

        var areaChildren = new NodeList();
        areaChildren.Add(new PathBarView());
        areaChildren.Add(body);
        areaChildren.Add(new StatusBarView());

        return new Div { Class = (ClassValue)"main-area", Children = areaChildren };
    }
}

/// <summary>Breadcrumb / editable address row plus compact file action buttons.</summary>
public sealed class PathBarView : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        _ = store.TabsVersion.Value;
        _ = store.ActiveTab.Value;
        _ = store.Listing.Value;
        _ = store.SelectionVersion.Value;
        _ = store.ClipboardVersion.Value;
        _ = store.ViewMode.Value;
        _ = store.ShowPreview.Value;
        _ = store.SortColumn.Value;
        _ = store.SortDescending.Value;
        _ = store.AddressEditing.Value;
        _ = store.KeymapVersion.Value;
        _ = store.DragVersion.Value;
        _ = store.DualPaneEnabled.Value;

        var bar = new Div { Class = (ClassValue)"toolbar" };
        string? activeLibrary = store.ActiveLibraryId;
        bool archiveView = store.IsArchiveView;
        bool recycleView = store.IsRecycleView;
        bool homeView = store.IsHome;
        if (activeLibrary is not null)
        {
            var library = store.GetLibrary(activeLibrary);
            string libraryLabel = library?.Name ?? LibraryCatalog.LabelFor(activeLibrary);
            var libraryCrumbs = new Div
            {
                Id = "library-crumbs",
                Class = (ClassValue)"breadcrumbs library-crumbs",
                Children =
                [
                    Ui.Glyph(UiIcons.Layers, "15px", "crumb-home-icon"),
                    new Text(Awaf.Core.Loc.T("聚合")) { Class = (ClassValue)"crumb-static" },
                    Ui.Glyph(UiIcons.ChevronRight, "12px", "crumb-sep"),
                    new Text(libraryLabel) { Class = (ClassValue)"crumb-static is-current" },
                    new Div { Class = (ClassValue)"library-readonly-tag", Children = [new Text(Awaf.Core.Loc.T("虚拟视图 · 只读"))] },
                    new Div { Class = (ClassValue)"flex-spacer" },
                    Ui.IconTextButton("library-crumb-manage", UiIcons.Sliders, Awaf.Core.Loc.T("管理来源"), _ => store.OpenSettings("window"), "btn sm library-manage-top", tooltip: Awaf.Core.Loc.T("设置 → 聚合目录"), iconSize: "13px"),
                ],
            };
            libraryCrumbs.Attributes["title"] = Awaf.Core.Loc.T("聚合视图的位置是虚拟路径，可通过“管理来源”调整来源文件夹");
            bar.Children.Add(libraryCrumbs);
        }
        // ---- v0.9 Recycle Bin virtual location: read-only path crumbs with restore guidance ----
        else if (recycleView)
        {
            var recycleCrumbs = new Div
            {
                Id = "recycle-crumbs",
                Class = (ClassValue)"breadcrumbs library-crumbs recycle-crumbs",
                Children =
                [
                    Ui.Glyph(UiIcons.Trash, "15px", "crumb-home-icon"),
                    new Text(Awaf.Core.Loc.T("回收站")) { Class = (ClassValue)"crumb-static is-current" },
                    new Div { Class = (ClassValue)"library-readonly-tag recycle-readonly-tag", Children = [new Text(Awaf.Core.Loc.T("虚拟视图 · 可还原"))] },
                    new Div { Class = (ClassValue)"flex-spacer" },
                    Ui.IconButton("address-edit", UiIcons.Lock, Awaf.Core.Loc.T("回收站是虚拟位置，不可直接编辑"), e =>
                    {
                        e.StopPropagation();
                        store.BeginEditAddress();
                    }, "icon-btn crumb-edit", size: "13px"),
                ],
            };
            recycleCrumbs.Attributes["title"] = Awaf.Core.Loc.T("回收站直接读取 Windows $Recycle.Bin 的 $I/$R 记录；可还原选中项目到原位置或永久删除");
            bar.Children.Add(recycleCrumbs);
        }
        // ---- v0.8 archive browsing: virtual archive breadcrumbs (read-only) ----
        else if (archiveView)
        {
            var archiveCrumbChildren = new NodeList
            {
                Ui.Glyph(UiIcons.Package, "15px", "crumb-home-icon"),
            };
            var archiveSegments = PathUtil.SplitSegments(store.ActiveTabModel.Location);
            for (int i = 0; i < archiveSegments.Count; i++)
            {
                var archiveSeg = archiveSegments[i];
                if (i > 0) archiveCrumbChildren.Add(Ui.Glyph(UiIcons.ChevronRight, "12px", "crumb-sep"));
                string archiveTarget = archiveSeg.Path;
                var archiveCrumb = new AwAUI.UI.Button
                {
                    Class = (ClassValue)("crumb" + (i == archiveSegments.Count - 1 ? " is-current" : "")),
                    OnClick = e =>
                    {
                        e.StopPropagation();
                        _ = store.NavigateAsync(archiveTarget);
                    },
                    Children = [new Text(archiveSeg.Label)],
                };
                archiveCrumb.Attributes["title"] = archiveSeg.Path;
                archiveCrumbChildren.Add(archiveCrumb);
            }
            archiveCrumbChildren.Add(new Div { Class = (ClassValue)"library-readonly-tag archive-readonly-tag", Children = [new Text(Awaf.Core.Loc.T("归档 · 只读"))] });
            archiveCrumbChildren.Add(new Div { Class = (ClassValue)"flex-spacer" });
            archiveCrumbChildren.Add(Ui.IconButton("address-edit", UiIcons.Lock, Awaf.Core.Loc.T("归档视图的位置是虚拟路径，不可直接编辑"), e =>
            {
                e.StopPropagation();
                store.BeginEditAddress();
            }, "icon-btn crumb-edit", size: "13px"));
            var archiveCrumbs = new Div
            {
                Id = "archive-crumbs",
                Class = (ClassValue)"breadcrumbs library-crumbs archive-crumbs",
                Children = archiveCrumbChildren,
            };
            archiveCrumbs.Attributes["title"] = Awaf.Core.Loc.T("归档视图的位置是虚拟路径；点击面包屑可在归档目录与真实文件夹之间跳转");
            bar.Children.Add(archiveCrumbs);
        }
        else if (store.AddressEditing.Value || homeView)
        {
            var addressInput = new Input
            {
                Id = "address-input",
                Ref = store.AddressInputRef,
                Class = (ClassValue)"address-input",
                Value = store.AddressDraft.Value,
                Placeholder = homeView ? Awaf.Core.Loc.T(@"输入路径跳转，例如 \\server\share 或 C:\Users") : Awaf.Core.Loc.T(@"输入路径，例如 C:\Users、\\server\share 或 ~\Documents"),
                OnInput = e => store.AddressDraft.Value = e.Value,
                OnSubmit = __ => _ = store.SubmitAddressAsync(),
                OnKeyDown = e =>
                {
                    if (e.Key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
                    {
                        e.PreventDefault();
                        e.StopPropagation();
                        store.CancelEditAddress();
                        store.FocusListSoon();
                    }
                },
            };
            addressInput.Attributes["role"] = "textbox";
            addressInput.Attributes["aria-label"] = Awaf.Core.Loc.T("地址栏");
            bar.Children.Add(new Div
            {
                Class = (ClassValue)"address-wrap",
                Children =
                [
                    Ui.Glyph(UiIcons.Link, "15px", "address-icon"),
                    addressInput,
                    Ui.Button("address-go", Awaf.Core.Loc.T("转到"), __ => _ = store.SubmitAddressAsync(), "btn primary sm"),
                ],
            });
        }
        else
        {
            var crumbs = new Div { Class = (ClassValue)"breadcrumbs", OnClick = _ => store.BeginEditAddress() };
            crumbs.Attributes["title"] = Awaf.Core.Loc.T($"点击编辑地址栏 ({store.EffectiveShortcutDisplay("address")})");
            string path = store.ActiveTabModel.Location;
            var segments = PathUtil.SplitSegments(path);
            crumbs.Children.Add(Ui.Glyph(UiIcons.Home, "14px", "crumb-home-icon"));
            for (int i = 0; i < segments.Count; i++)
            {
                var seg = segments[i];
                if (i > 0) crumbs.Children.Add(Ui.Glyph(UiIcons.ChevronRight, "12px", "crumb-sep"));
                string target = seg.Path;
                var crumb = new AwAUI.UI.Button
                {
                    Class = (ClassValue)("crumb" + (i == segments.Count - 1 ? " is-current" : "") + store.CrumbDropClass(i)),
                    OnClick = e =>
                    {
                        e.StopPropagation();
                        // A drop released on a breadcrumb must not navigate; the synthesized click is swallowed once.
                        if (store.ConsumeDragClickSuppression()) return;
                        _ = store.NavigateAsync(target);
                    },
                    Children = [new Text(seg.Label)],
                };
                crumb.Attributes["title"] = seg.Path;
                crumb.Attributes["data-crumb-index"] = i.ToString(CultureInfo.InvariantCulture);
                crumbs.Children.Add(crumb);
            }
            crumbs.Children.Add(new Div { Class = (ClassValue)"flex-spacer" });
            crumbs.Children.Add(Ui.IconButton("address-edit", UiIcons.Pencil, Awaf.Core.Loc.T($"编辑地址栏 ({store.EffectiveShortcutDisplay("address")})"), e =>
            {
                e.StopPropagation();
                store.BeginEditAddress();
            }, "icon-btn crumb-edit", size: "13px"));
            bar.Children.Add(crumbs);
        }

        if (homeView) return bar;

        int selectedCount = store.SelectionCount;
        bool hasSelection = selectedCount > 0;
        bool hasClipboard = store.Clipboard is not null;
        bool isLibrary = activeLibrary is not null;
        // ---- v0.8 archive browsing: archive virtual view is strictly read-only ----
        bool isArchive = archiveView;
        bool isRecycle = recycleView;
        bool readOnlyVirtual = isLibrary || isArchive || isRecycle;

        var actions = new Div { Class = (ClassValue)"toolbar-actions" };
        actions.Children.Add(Ui.IconTextButton("tb-new-folder", UiIcons.FolderPlus, Awaf.Core.Loc.T("新建"), _ => store.PromptNewFolder(), "btn tb-new", disabled: readOnlyVirtual, tooltip: isRecycle ? Awaf.Core.Loc.T("回收站视图无法新建文件夹；请先还原项目或返回文件夹") : isArchive ? Awaf.Core.Loc.T("归档视图只读，无法新建文件夹；请退出归档") : isLibrary ? Awaf.Core.Loc.T("聚合视图只读，无法新建文件夹；请打开来源文件夹") : Awaf.Core.Loc.T($"新建文件夹 ({store.EffectiveShortcutDisplay("new-folder")})"), iconSize: "15px"));
        actions.Children.Add(new Div { Class = (ClassValue)"toolbar-sep" });
        actions.Children.Add(Ui.IconButton("tb-cut", UiIcons.Scissors, isRecycle ? Awaf.Core.Loc.T("回收站视图无法剪切") : isArchive ? Awaf.Core.Loc.T("归档视图只读，无法剪切") : Awaf.Core.Loc.T($"剪切 ({store.EffectiveShortcutDisplay("cut")})"), _ => store.CopySelection(true), "icon-btn tb-icon", !hasSelection || isArchive || isRecycle));
        actions.Children.Add(Ui.IconButton("tb-copy", UiIcons.Copy, isRecycle ? Awaf.Core.Loc.T("回收站视图无法复制") : isArchive ? Awaf.Core.Loc.T("归档视图只读，无法复制") : Awaf.Core.Loc.T($"复制 ({store.EffectiveShortcutDisplay("copy")})"), _ => store.CopySelection(false), "icon-btn tb-icon", !hasSelection || isArchive || isRecycle));
        actions.Children.Add(Ui.IconButton("tb-paste", UiIcons.Clipboard, isRecycle ? Awaf.Core.Loc.T("回收站视图无法粘贴；请先还原项目或返回文件夹") : isArchive ? Awaf.Core.Loc.T("归档视图只读，无法粘贴；请退出归档") : isLibrary ? Awaf.Core.Loc.T("聚合视图只读，无法粘贴；请打开目标来源文件夹") : Awaf.Core.Loc.T($"粘贴 ({store.EffectiveShortcutDisplay("paste")})"), __ => _ = store.PasteAsync(), "icon-btn tb-icon", !hasClipboard || readOnlyVirtual));
        actions.Children.Add(Ui.IconButton("tb-rename", UiIcons.Pencil, isRecycle ? Awaf.Core.Loc.T("回收站视图无法重命名；请先还原项目") : isArchive ? Awaf.Core.Loc.T("归档视图只读，无法重命名") : Awaf.Core.Loc.T($"重命名 ({store.EffectiveShortcutDisplay("rename")})"), _ => store.PromptRename(), "icon-btn tb-icon", selectedCount != 1 || isArchive || isRecycle));
        actions.Children.Add(Ui.IconButton("tb-delete", isRecycle ? UiIcons.Alert : UiIcons.Trash, isRecycle ? Awaf.Core.Loc.T("永久删除所选项目（不可撤销）") : isArchive ? Awaf.Core.Loc.T("归档视图只读，无法删除") : Awaf.Core.Loc.T($"移到回收站 ({store.EffectiveShortcutDisplay("delete")})"), _ => store.DeleteSelection(false), "icon-btn tb-icon danger-hover", !hasSelection || isArchive));
        actions.Children.Add(new Div { Class = (ClassValue)"toolbar-sep" });

        string sortName = FileVisuals.SortLabel(store.SortColumn.Value);
        string sortTip = Awaf.Core.Loc.T($"排序：{sortName}（{(store.SortDescending.Value ? Awaf.Core.Loc.T("降序") : Awaf.Core.Loc.T("升序"))}）· 点击切换");
        actions.Children.Add(Ui.IconButton("tb-sort", store.SortDescending.Value ? UiIcons.SortDesc : UiIcons.SortAsc, sortTip, _ => store.CycleSortColumn(), "icon-btn tb-icon", size: "17px"));

        var viewSeg = new Div { Class = (ClassValue)"seg view-seg" };
        viewSeg.Children.Add(Ui.IconButton("view-details", UiIcons.List, Awaf.Core.Loc.T($"详细信息视图 ({store.EffectiveShortcutDisplay("view-details")})"), _ => store.SetViewMode(ViewMode.Details),
            store.ViewMode.Value == ViewMode.Details ? "seg-btn is-active" : "seg-btn", size: "15px"));
        viewSeg.Children.Add(Ui.IconButton("view-icons", UiIcons.Grid, Awaf.Core.Loc.T($"图标视图 ({store.EffectiveShortcutDisplay("view-icons")})"), _ => store.SetViewMode(ViewMode.Icons),
            store.ViewMode.Value == ViewMode.Icons ? "seg-btn is-active" : "seg-btn", size: "15px"));
        viewSeg.Children.Add(Ui.IconButton("view-list", UiIcons.PanelLeft, Awaf.Core.Loc.T($"列表视图 ({store.EffectiveShortcutDisplay("view-list")})"), _ => store.SetViewMode(ViewMode.List),
            store.ViewMode.Value == ViewMode.List ? "seg-btn is-active" : "seg-btn", size: "15px"));
        viewSeg.Children.Add(Ui.IconButton("view-photos", UiIcons.Image, Awaf.Core.Loc.T($"照片视图 ({store.EffectiveShortcutDisplay("view-photos")})"), _ => store.SetViewMode(ViewMode.Photos),
            store.ViewMode.Value == ViewMode.Photos ? "seg-btn is-active" : "seg-btn", size: "15px"));
        viewSeg.Children.Add(Ui.IconButton("view-columns", UiIcons.Columns, isRecycle ? Awaf.Core.Loc.T("回收站视图不支持分栏视图；请切换到详细信息/列表视图") : isArchive ? Awaf.Core.Loc.T("归档视图不支持分栏视图；请切换到详细信息/列表视图") : isLibrary ? Awaf.Core.Loc.T("聚合视图不支持分栏视图；请切换到详细信息/列表视图") : Awaf.Core.Loc.T($"分栏视图 ({store.EffectiveShortcutDisplay("view-columns")})"), _ => store.SetViewMode(ViewMode.Columns),
            store.ViewMode.Value == ViewMode.Columns ? "seg-btn is-active" : "seg-btn", disabled: readOnlyVirtual, size: "15px"));
        actions.Children.Add(viewSeg);
        actions.Children.Add(Ui.IconButton("tb-preview", UiIcons.PanelRight, store.ShowPreview.Value ? Awaf.Core.Loc.T("隐藏预览窗格") : Awaf.Core.Loc.T("显示预览窗格"), _ => store.TogglePreview(),
            store.ShowPreview.Value ? "icon-btn tb-icon is-active" : "icon-btn tb-icon", size: "16px"));
        actions.Children.Add(Ui.IconButton("tb-dual-pane", UiIcons.Columns, Awaf.Core.Loc.T($"开启双窗格 ({store.EffectiveShortcutDisplay("dual-pane")})"), _ => store.ToggleDualPane(),
            "icon-btn tb-icon", size: "16px"));
        bar.Children.Add(actions);

        return bar;
    }
}

/// <summary>The file table / icon grid card. Reads listing, search, selection and view state independently of the chrome.</summary>
public sealed class FileAreaView : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        var listing = store.Listing.Value;
        var search = store.Search.Value;
        _ = store.DragVersion.Value;
        _ = store.ViewMode.Value;
        _ = store.SelectionVersion.Value;
        _ = store.SortColumn.Value;
        _ = store.SortDescending.Value;
        _ = store.Filter.Value;
        _ = store.ThumbnailVersion.Value;
        _ = store.VisibleLimit.Value;
        _ = store.FileWindow.Value;
        _ = store.FileViewport.Value;
        _ = store.Density.Value;
        _ = store.ClipboardVersion.Value;
        _ = store.RecycleListing.Value;
        _ = store.UseShellIcons.Value;
        _ = store.ShellIconVersion.Value;
        _ = store.FolderSizeVersion.Value;

        var card = new Div { Class = (ClassValue)("file-card" + store.BackgroundDropClass) };
        card.Attributes["role"] = "region";
        card.Attributes["aria-label"] = Awaf.Core.Loc.T("文件区域");
        // Blank file-area background is a drop zone for the current real folder (rows/crumbs/tabs win by nesting).
        card.Attributes["data-drop-background"] = "file-area";
        bool isSearch = search is not null;
        bool isLibrary = store.ActiveLibraryId is not null;
        // ---- v0.8 archive browsing ----
        bool isArchive = store.IsArchiveView;
        bool isRecycle = store.IsRecycleView;

        if (isLibrary) card.Children.Add(LibraryUi.BuildBanner(store));
        else if (isRecycle) card.Children.Add(RecycleUi.BuildBanner(store));
        else if (isArchive) card.Children.Add(ArchiveUi.BuildBanner(store));
        else if (isSearch) card.Children.Add(BuildSearchBanner(store, search!));

        if (isSearch)
        {
            if (search!.Running)
            {
                card.Children.Add(BuildState(UiIcons.Search, Awaf.Core.Loc.T("正在搜索子文件夹…"), Awaf.Core.Loc.T("正在 “") + search.Root + Awaf.Core.Loc.T("” 中查找名称包含 “") + search.Query + Awaf.Core.Loc.T("” 的项目。"), loading: true));
                return card;
            }
            var outcome = search.Outcome;
            if (outcome is null || outcome.Hits.Count == 0)
            {
                card.Children.Add(BuildState(UiIcons.Search, Awaf.Core.Loc.T("没有找到匹配的项目"), Awaf.Core.Loc.T("尝试更短的关键字，或打开“显示隐藏文件”后再搜索。"), actions:
                [
                    Ui.Button("search-empty-clear", Awaf.Core.Loc.T("清除搜索"), _ => store.ClearSearch(), "btn primary sm"),
                    Ui.Button("search-empty-files", Awaf.Core.Loc.T("在子文件夹中搜索"), __ => store.CommitSearch(), "btn sm"),
                ]));
                return card;
            }
            var searchEntries = new List<FileEntry>(outcome.Hits.Count);
            foreach (var hit in outcome.Hits) searchEntries.Add(hit.Entry);
            AppendFileBody(store, card, searchEntries, search: true);
            return card;
        }

        if (listing.Loading)
        {
            if (isRecycle)
                card.Children.Add(BuildState(UiIcons.Trash, Awaf.Core.Loc.T("正在读取回收站…"), Awaf.Core.Loc.T("正在扫描 $Recycle.Bin 的 $I/$R 记录…"), loading: true));
            else if (isArchive)
                card.Children.Add(BuildState(UiIcons.Package, Awaf.Core.Loc.T("正在读取归档…"), listing.Path, loading: true));
            else if (isLibrary)
                card.Children.Add(BuildState(UiIcons.Layers, Awaf.Core.Loc.T("正在聚合来源文件夹…"), Awaf.Core.Loc.T($"正在扫描 {store.LibraryListing.Value?.SourceCount ?? 0} 个来源"), loading: true));
            else
                card.Children.Add(BuildState(UiIcons.Refresh, Awaf.Core.Loc.T("正在读取文件夹…"), listing.Path, loading: true));
            return card;
        }
        if (!listing.Success)
        {
            if (isRecycle)
            {
                card.Children.Add(BuildState(UiIcons.Alert, Awaf.Core.Loc.T("无法读取回收站"), listing.Error ?? "", actions:
                [
                    Ui.Button("listing-retry", Awaf.Core.Loc.T("重试"), __ => _ = store.RefreshAsync(), "btn primary sm"),
                    Ui.Button("listing-home", Awaf.Core.Loc.T("返回主页"), __ => _ = store.NavigateAsync(Locations.Home), "btn sm"),
                ], isError: true));
                return card;
            }
            // ---- v0.8 archive browsing: friendly archive error state ----
            if (isArchive)
            {
                card.Children.Add(BuildState(UiIcons.Alert, Awaf.Core.Loc.T("无法读取归档"), (listing.Error ?? "") + "  " + (store.ActiveArchivePath ?? listing.Path), actions:
                [
                    Ui.Button("listing-retry", Awaf.Core.Loc.T("重试"), __ => _ = store.RefreshAsync(), "btn primary sm"),
                    Ui.Button("archive-state-exit", Awaf.Core.Loc.T("退出归档"), __ => { _ = store.ExitArchiveAsync(); }, "btn sm"),
                ], isError: true));
                return card;
            }
            if (isLibrary)
            {
                card.Children.Add(BuildState(UiIcons.Alert, Awaf.Core.Loc.T("无法聚合此目录"), (listing.Error ?? "") + "  " + string.Join("；", store.LibraryListing.Value?.Sources ?? []), actions:
                [
                    Ui.Button("listing-retry", Awaf.Core.Loc.T("重试"), __ => _ = store.RefreshAsync(), "btn primary sm"),
                    Ui.IconTextButton("library-empty-manage", UiIcons.Sliders, Awaf.Core.Loc.T("管理来源"), _ => store.OpenSettings("window"), "btn sm", iconSize: "13px"),
                ], isError: true));
                return card;
            }
            card.Children.Add(BuildState(UiIcons.Alert, Awaf.Core.Loc.T("无法访问此文件夹"), listing.Error + "  " + listing.Path, actions:
            [
                Ui.Button("listing-retry", Awaf.Core.Loc.T("重试"), __ => _ = store.RefreshAsync(), "btn primary sm"),
                Ui.Button("listing-home", Awaf.Core.Loc.T("返回主页"), __ => _ = store.NavigateAsync(Locations.Home), "btn sm"),
            ], isError: true));
            return card;
        }
        if (listing.AllEntries.Count == 0)
        {
            if (isRecycle)
            {
                card.Children.Add(BuildState(UiIcons.Trash, Awaf.Core.Loc.T("回收站为空"), Awaf.Core.Loc.T("删除到回收站的文件会出现在这里，可随时还原到原位置。"), actions:
                [
                    Ui.IconTextButton("recycle-empty-refresh", UiIcons.Refresh, Awaf.Core.Loc.T("刷新回收站"), __ => _ = store.RefreshAsync(), "btn primary sm", iconSize: "14px"),
                ]));
                return card;
            }
            // ---- v0.8 archive browsing: empty archive directory ----
            if (isArchive)
            {
                card.Children.Add(BuildState(UiIcons.Package, Awaf.Core.Loc.T("此归档目录为空"), Awaf.Core.Loc.T("归档内没有可显示的文件或文件夹。可解压整个归档，或退出归档查看压缩包。"), actions:
                [
                    Ui.IconTextButton("archive-state-extract", UiIcons.FolderPlus, Awaf.Core.Loc.T("解压到子文件夹"), __ => { _ = store.ExtractBrowsedArchiveToSubfolderAsync(); }, "btn primary sm", iconSize: "14px"),
                    Ui.Button("archive-state-exit", Awaf.Core.Loc.T("退出归档"), __ => { _ = store.ExitArchiveAsync(); }, "btn sm"),
                ]));
                return card;
            }
            if (isLibrary)
            {
                card.Children.Add(BuildState(UiIcons.Layers, Awaf.Core.Loc.T("暂无可聚合的文件"), Awaf.Core.Loc.T("来源文件夹中没有符合当前分类的文件，或来源暂时不可用。可打开“管理来源”添加其他来源文件夹。"), actions:
                [
                    Ui.IconTextButton("library-empty-manage", UiIcons.Sliders, Awaf.Core.Loc.T("管理来源"), _ => store.OpenSettings("window"), "btn primary sm", iconSize: "14px"),
                    Ui.IconTextButton("library-empty-refresh", UiIcons.Refresh, Awaf.Core.Loc.T("刷新"), __ => _ = store.RefreshAsync(), "btn sm", iconSize: "14px"),
                ]));
                return card;
            }
            card.Children.Add(BuildState(UiIcons.FolderOpen, Awaf.Core.Loc.T("此文件夹为空"), Awaf.Core.Loc.T("拖入文件，或在这里新建一个文件夹开始整理。"), actions:
            [
                Ui.IconTextButton("empty-new-folder", UiIcons.FolderPlus, Awaf.Core.Loc.T("新建文件夹"), _ => store.PromptNewFolder(), "btn primary sm", iconSize: "14px"),
                Ui.IconTextButton("empty-new-file", UiIcons.FilePlus, Awaf.Core.Loc.T("新建文件"), _ => store.PromptNewFile(), "btn sm", iconSize: "14px"),
            ]));
            return card;
        }
        if (listing.Entries.Count == 0)
        {
            if (isRecycle)
            {
                card.Children.Add(BuildState(UiIcons.Search, Awaf.Core.Loc.T("没有匹配的项目"), Awaf.Core.Loc.T($"回收站中没有名称或原位置包含 “{store.Filter.Value}” 的项目。"), actions:
                [
                    Ui.Button("filter-clear", Awaf.Core.Loc.T("清除筛选"), _ => store.ClearFilter(), "btn primary sm"),
                ]));
                return card;
            }
            // ---- v0.8 archive browsing: filtered-out archive rows ----
            if (isArchive)
            {
                card.Children.Add(BuildState(UiIcons.Search, Awaf.Core.Loc.T("没有匹配的项目"), Awaf.Core.Loc.T($"归档目录中没有名称包含 “{store.Filter.Value}” 的项目。可清除筛选或退出归档。"), actions:
                [
                    Ui.Button("filter-clear", Awaf.Core.Loc.T("清除筛选"), _ => store.ClearFilter(), "btn primary sm"),
                    Ui.Button("archive-state-exit", Awaf.Core.Loc.T("退出归档"), __ => { _ = store.ExitArchiveAsync(); }, "btn sm"),
                ]));
                return card;
            }
            if (isLibrary)
            {
                card.Children.Add(BuildState(UiIcons.Search, Awaf.Core.Loc.T("没有匹配的项目"), Awaf.Core.Loc.T($"聚合结果中没有名称包含 “{store.Filter.Value}” 的文件。可清除筛选，或打开“管理来源”添加其他来源文件夹。"), actions:
                [
                    Ui.Button("filter-clear", Awaf.Core.Loc.T("清除筛选"), _ => store.ClearFilter(), "btn primary sm"),
                    Ui.IconTextButton("library-empty-manage", UiIcons.Sliders, Awaf.Core.Loc.T("管理来源"), _ => store.OpenSettings("window"), "btn sm", iconSize: "13px"),
                ]));
                return card;
            }
            card.Children.Add(BuildState(UiIcons.Search, Awaf.Core.Loc.T("没有匹配的项目"), Awaf.Core.Loc.T($"当前文件夹中没有名称包含 “{store.Filter.Value}” 的项目。按 Enter 可递归搜索子文件夹。"), actions:
            [
                Ui.Button("filter-clear", Awaf.Core.Loc.T("清除筛选"), _ => store.ClearFilter(), "btn primary sm"),
                Ui.Button("filter-deep-search", Awaf.Core.Loc.T("搜索子文件夹"), _ => store.CommitSearch(), "btn sm"),
            ]));
            return card;
        }

        AppendFileBody(store, card, listing.Entries, search: false);
        return card;
    }

    static Node BuildSearchBanner(AwafStore store, SearchState search)
    {
        var outcome = search.Outcome;
        string title = search.Running ? Awaf.Core.Loc.T($"正在搜索 “{search.Query}”…") : Awaf.Core.Loc.T($"搜索 “{search.Query}” · {(outcome is null ? 0 : outcome.Hits.Count)} 个结果");
        if (search.Running && search.BuildingIndex) title = Awaf.Core.Loc.T($"正在建立索引 “{search.Query}”…");
        string detail;
        if (search.Running)
        {
            detail = search.BuildingIndex
                ? Awaf.Core.Loc.T($"已索引 {Formatting.Count(search.IndexedEntries)} 项 · 扫描 {Formatting.Count(search.IndexedDirectories)} 个文件夹")
                : Awaf.Core.Loc.T("在 ") + search.Root + Awaf.Core.Loc.T(" 及其子文件夹中查找");
        }
        else if (outcome is not null)
        {
            detail = (outcome.FromIndex ? Awaf.Core.Loc.T("索引命中 · ") : "") +
                     Awaf.Core.Loc.T($"扫描 {Formatting.Count(outcome.DirectoriesScanned)} 个文件夹 · 用时 {Formatting.Duration(outcome.Elapsed)}");
            if (outcome.Truncated) detail += Awaf.Core.Loc.T(" · 结果已截断，请输入更精确的关键字");
            if (!string.IsNullOrEmpty(outcome.Error)) detail += " · " + outcome.Error;
        }
        else detail = "";

        var textColumn = new Div { Class = (ClassValue)"search-banner-text" };
        textColumn.Children.Add(new Text(title) { Class = (ClassValue)"search-banner-title" });
        textColumn.Children.Add(new Text(detail) { Class = (ClassValue)"search-banner-sub" });
        if (!search.Running && outcome is not null)
        {
            if (outcome.FilterLabels is { Count: > 0 } labels)
            {
                var chips = new Div { Id = "search-filter-chips", Class = (ClassValue)"search-banner-chips" };
                foreach (string label in labels)
                    chips.Children.Add(new Text(label) { Class = (ClassValue)"search-chip" });
                textColumn.Children.Add(chips);
            }
            if (outcome.Warnings is { Count: > 0 } warnings)
                textColumn.Children.Add(new Text(string.Join(" ", warnings)) { Id = "search-warning", Class = (ClassValue)"search-banner-warning" });
        }

        return new Div
        {
            Id = "search-banner",
            Class = (ClassValue)"search-banner",
            Children =
            [
                new Div { Class = (ClassValue)"search-banner-icon", Children = [Ui.Glyph(UiIcons.Search, "16px")] },
                textColumn,
                new Div { Class = (ClassValue)"flex-spacer" },
                Ui.Button("search-clear-btn", Awaf.Core.Loc.T("清除搜索 (Esc)"), _ => store.ClearSearch(), "btn sm"),
            ],
        };
    }

    static Node BuildState(AwAUI.Svg.SvgDocument icon, string title, string detail, bool loading = false, bool isError = false, Node[]? actions = null)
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

    void AppendFileBody(AwafStore store, Div card, IReadOnlyList<FileEntry> rows, bool search)
    {
        var mode = store.ViewMode.Value;
        bool isLibrary = store.ActiveLibraryId is not null;
        // ---- v0.8 archive browsing: Columns is unsupported in virtual archive views too ----
        bool isArchiveView = store.IsArchiveView;
        bool isRecycleView = store.IsRecycleView;
        if ((isLibrary || isArchiveView || isRecycleView) && mode == ViewMode.Columns) mode = ViewMode.Details;
        card.Children.Add(BuildHeader(store, search, mode));
        if (mode == ViewMode.Details)
        {
            AppendDetails(store, card, rows, search);
            return;
        }
        if (mode == ViewMode.List)
        {
            AppendListGrid(store, card, rows, search);
            return;
        }
        if (mode == ViewMode.Icons) AppendIconGrid(store, card, rows, search);
        else if (mode == ViewMode.Photos) AppendPhotoGrid(store, card, rows, search);
        else if (mode == ViewMode.Columns) card.Children.Add(new ColumnsView());
    }

    static FileWindowState ResolveFileWindow(AwafStore store, IReadOnlyList<FileEntry> rows)
    {
        if (rows.Count <= VirtualWindowMath.VirtualizeThreshold)
            return new FileWindowState(0, rows.Count, rows.Count, 1, 0, 0, store.FileWindow.Peek().RowStride, store.FileViewport.Peek().Height, false);
        var window = store.FileWindow.Peek();
        if (!window.Virtualized || window.Total != rows.Count || window.Count <= 0)
            window = store.ComputeFileWindowSnapshot(rows.Count, store.FileScrollOffsetY);
        return window;
    }

    static Div BuildWindowSpacer(string id, double height, bool list)
    {
        string style = VirtualWindowMath.PixelStyle(height);
        if (list && Math.Round(Math.Max(0, height)) <= 0) style += "display:none;";
        return new Div
        {
            Id = id,
            Class = (ClassValue)(list ? "file-window-spacer list-window-spacer" : "file-window-spacer"),
            Style = style,
        };
    }

    static Node BuildHeader(AwafStore store, bool search, ViewMode mode)
    {
        if (mode != ViewMode.Details)
        {
            string title = search ? Awaf.Core.Loc.T("搜索结果") : mode switch
            {
                ViewMode.Icons => Awaf.Core.Loc.T("图标视图"),
                ViewMode.List => Awaf.Core.Loc.T("列表视图"),
                ViewMode.Photos => Awaf.Core.Loc.T("照片视图"),
                ViewMode.Columns => Awaf.Core.Loc.T("分栏视图"),
                _ => Awaf.Core.Loc.T("文件视图"),
            };
            string hint = search ? Awaf.Core.Loc.T("双击打开 · 右键更多操作") : mode switch
            {
                ViewMode.List => Awaf.Core.Loc.T("紧凑多列 · 方向键切换 · 空格快速预览"),
                ViewMode.Photos => Awaf.Core.Loc.T("照片墙缩略图 · 双击打开 · 空格快速预览"),
                ViewMode.Columns => Awaf.Core.Loc.T("单击文件夹展开子列 · 双击打开 · 空格快速预览"),
                _ => Awaf.Core.Loc.T("双击打开 · 单击选中 · 空格快速预览"),
            };
            return new Div
            {
                Class = (ClassValue)("icons-head view-head tone-head-" + mode.ToString().ToLowerInvariant()),
                Children =
                [
                    new Text(title) { Class = (ClassValue)"icons-head-title" },
                    new Div { Class = (ClassValue)"flex-spacer" },
                    new Text(hint) { Class = (ClassValue)"icons-head-hint" },
                ],
            };
        }

        bool library = !search && store.ActiveLibraryId is not null;
        bool recycle = !search && store.IsRecycleView;
        var head = new Div { Class = (ClassValue)("file-head" + (search ? " is-search" : library ? " is-library" : recycle ? " is-recycle" : "")) };
        if (search)
        {
            head.Children.Add(new Div { Class = (ClassValue)"th static", Children = [new Text(Awaf.Core.Loc.T("名称"))] });
            head.Children.Add(new Div { Class = (ClassValue)"th static", Children = [new Text(Awaf.Core.Loc.T("所在位置"))] });
            head.Children.Add(new Div { Class = (ClassValue)"th static", Children = [new Text(Awaf.Core.Loc.T("修改时间"))] });
            head.Children.Add(new Div { Class = (ClassValue)"th static align-right", Children = [new Text(Awaf.Core.Loc.T("大小"))] });
            return head;
        }
        if (recycle)
        {
            head.Children.Add(SortHeader(store, SortColumn.Name, Awaf.Core.Loc.T("名称"), ""));
            head.Children.Add(SortHeader(store, SortColumn.Type, Awaf.Core.Loc.T("原位置"), ""));
            head.Children.Add(SortHeader(store, SortColumn.Modified, Awaf.Core.Loc.T("删除时间"), ""));
            head.Children.Add(SortHeader(store, SortColumn.Size, Awaf.Core.Loc.T("大小"), "align-right"));
            return head;
        }
        if (library)
        {
            head.Children.Add(SortHeader(store, SortColumn.Name, Awaf.Core.Loc.T("名称"), ""));
            head.Children.Add(new Div { Class = (ClassValue)"th static", Children = [new Text(Awaf.Core.Loc.T("来源位置"))] });
            head.Children.Add(SortHeader(store, SortColumn.Modified, Awaf.Core.Loc.T("修改时间"), ""));
            head.Children.Add(SortHeader(store, SortColumn.Type, Awaf.Core.Loc.T("类型"), ""));
            head.Children.Add(SortHeader(store, SortColumn.Size, Awaf.Core.Loc.T("大小"), "align-right"));
            return head;
        }
        head.Children.Add(SortHeader(store, SortColumn.Name, Awaf.Core.Loc.T("名称"), ""));
        head.Children.Add(SortHeader(store, SortColumn.Modified, Awaf.Core.Loc.T("修改时间"), ""));
        head.Children.Add(SortHeader(store, SortColumn.Type, Awaf.Core.Loc.T("类型"), ""));
        head.Children.Add(SortHeader(store, SortColumn.Size, Awaf.Core.Loc.T("大小"), "align-right"));
        return head;
    }

    static Node SortHeader(AwafStore store, SortColumn column, string label, string extraClass)
    {
        bool active = store.SortColumn.Value == column;
        bool desc = store.SortDescending.Value;
        var children = new NodeList { new Text(label) };
        if (active) children.Add(Ui.Glyph(desc ? UiIcons.ChevronDown : UiIcons.ChevronUp, "12px", "th-sort-icon"));
        var button = new AwAUI.UI.Button
        {
            Class = (ClassValue)("th" + (extraClass.Length > 0 ? " " + extraClass : "") + (active ? " is-active" : "")),
            OnClick = _ => store.SetSort(column, active ? !desc : false),
            Children = children,
        };
        button.Attributes["aria-label"] = Awaf.Core.Loc.T($"按{label}排序");
        button.Attributes["title"] = active ? Awaf.Core.Loc.T($"按{label}排序（当前{(desc ? Awaf.Core.Loc.T("降序") : Awaf.Core.Loc.T("升序"))}，点击切换）") : Awaf.Core.Loc.T($"按{label}排序");
        return button;
    }

    static void AppendDetails(AwafStore store, Div card, IReadOnlyList<FileEntry> rows, bool search)
    {
        var window = ResolveFileWindow(store, rows);
        bool windowed = window.Virtualized && window.Count < rows.Count;
        int start = windowed ? Math.Clamp(window.Start, 0, Math.Max(0, rows.Count - 1)) : 0;
        int count = windowed ? Math.Min(window.Count, rows.Count - start) : rows.Count;
        var scroll = new Div
        {
            Id = "file-scroll",
            Key = "file-scroll",
            Class = (ClassValue)"file-scroll",
            ScrollController = store.FileScrollController,
            OnScroll = e => store.HandleFileScroll(e.Offset.Y),
        };
        scroll.Attributes["role"] = "listbox";
        scroll.Attributes["aria-label"] = Awaf.Core.Loc.T("文件列表");
        scroll.Attributes["aria-multiselectable"] = "true";
        AttachBackgroundHandlers(store, scroll);
        if (windowed) scroll.Children.Add(BuildWindowSpacer("file-window-top", window.TopSpacerPx, list: false));
        for (int i = start; i < start + count; i++)
            scroll.Children.Add(BuildDetailRow(store, rows[i], i, search));
        if (windowed) scroll.Children.Add(BuildWindowSpacer("file-window-bottom", window.BottomSpacerPx, list: false));
        card.Children.Add(scroll);
    }

    static void AppendIconGrid(AwafStore store, Div card, IReadOnlyList<FileEntry> rows, bool search)
    {
        var window = ResolveFileWindow(store, rows);
        bool windowed = window.Virtualized && window.Count < rows.Count && rows.Count > 0;
        int start = windowed ? Math.Clamp(window.Start, 0, Math.Max(0, rows.Count - 1)) : 0;
        int count = windowed ? Math.Min(window.Count, rows.Count - start) : rows.Count;
        var scroll = new Div
        {
            Id = "file-scroll",
            Key = "file-scroll",
            Class = (ClassValue)"file-scroll icons-scroll",
            ScrollController = store.FileScrollController,
            OnScroll = e => store.HandleFileScroll(e.Offset.Y),
        };
        AttachBackgroundHandlers(store, scroll);
        var grid = new Div { Class = (ClassValue)"icon-grid" };
        grid.Attributes["role"] = "listbox";
        grid.Attributes["aria-label"] = Awaf.Core.Loc.T("文件图标列表");
        grid.Attributes["aria-multiselectable"] = "true";
        if (windowed) grid.Children.Add(BuildWindowSpacer("file-window-top", window.TopSpacerPx, list: true));
        for (int i = start; i < start + count; i++)
            grid.Children.Add(BuildIconCard(store, rows[i], i, search));
        if (windowed) grid.Children.Add(BuildWindowSpacer("file-window-bottom", window.BottomSpacerPx, list: true));
        scroll.Children.Add(grid);
        card.Children.Add(scroll);
    }

    static void AppendListGrid(AwafStore store, Div card, IReadOnlyList<FileEntry> rows, bool search)
    {
        var window = ResolveFileWindow(store, rows);
        bool windowed = window.Virtualized && window.Count < rows.Count;
        int start = windowed ? Math.Clamp(window.Start, 0, Math.Max(0, rows.Count - 1)) : 0;
        int count = windowed ? Math.Min(window.Count, rows.Count - start) : rows.Count;
        var scroll = new Div
        {
            Id = "file-scroll",
            Key = "file-scroll",
            Class = (ClassValue)"file-scroll list-scroll",
            ScrollController = store.FileScrollController,
            OnScroll = e => store.HandleFileScroll(e.Offset.Y),
        };
        AttachBackgroundHandlers(store, scroll);
        var grid = new Div { Class = (ClassValue)"list-grid" };
        grid.Attributes["role"] = "listbox";
        grid.Attributes["aria-label"] = Awaf.Core.Loc.T("文件列表");
        grid.Attributes["aria-multiselectable"] = "true";
        if (windowed) grid.Children.Add(BuildWindowSpacer("file-window-top", window.TopSpacerPx, list: true));
        for (int i = start; i < start + count; i++)
            grid.Children.Add(BuildListItem(store, rows[i], i, search));
        if (windowed) grid.Children.Add(BuildWindowSpacer("file-window-bottom", window.BottomSpacerPx, list: true));
        scroll.Children.Add(grid);
        card.Children.Add(scroll);
    }

    static void AppendPhotoGrid(AwafStore store, Div card, IReadOnlyList<FileEntry> rows, bool search)
    {
        var window = ResolveFileWindow(store, rows);
        bool windowed = window.Virtualized && window.Count < rows.Count && rows.Count > 0;
        int start = windowed ? Math.Clamp(window.Start, 0, Math.Max(0, rows.Count - 1)) : 0;
        int count = windowed ? Math.Min(window.Count, rows.Count - start) : rows.Count;
        var scroll = new Div
        {
            Id = "file-scroll",
            Key = "file-scroll",
            Class = (ClassValue)"file-scroll photos-scroll",
            ScrollController = store.FileScrollController,
            OnScroll = e => store.HandleFileScroll(e.Offset.Y),
        };
        AttachBackgroundHandlers(store, scroll);
        var grid = new Div { Class = (ClassValue)"photo-grid" };
        grid.Attributes["role"] = "listbox";
        grid.Attributes["aria-label"] = Awaf.Core.Loc.T("照片列表");
        grid.Attributes["aria-multiselectable"] = "true";
        if (windowed) grid.Children.Add(BuildWindowSpacer("file-window-top", window.TopSpacerPx, list: true));
        for (int i = start; i < start + count; i++)
            grid.Children.Add(BuildPhotoCard(store, rows[i], i, search));
        if (windowed) grid.Children.Add(BuildWindowSpacer("file-window-bottom", window.BottomSpacerPx, list: true));
        scroll.Children.Add(grid);
        card.Children.Add(scroll);
    }

    static void AttachBackgroundHandlers(AwafStore store, Div scroll)
    {
        scroll.OnPointerDown = e =>
        {
            if (e.Button == PointerButtons.Right)
            {
                if (!ReferenceEquals(e.Target, e.CurrentTarget)) return;
                e.PreventDefault();
                e.StopPropagation();
                store.OpenBackgroundContextMenu(e.Position.X, e.Position.Y);
                return;
            }
            if (e.Button == PointerButtons.Left && !AwafStore.HasFileRowTarget(e.Target) && !AwafStore.IsInteractivePointerTarget(e.Target))
                store.ArmMarqueeSelection(e.Position, e.PointerId, e.Modifiers, PaneSide.Primary, "file-scroll");
        };
        scroll.OnClick = e =>
        {
            if (store.ConsumeDragClickSuppression()) { e.StopPropagation(); return; }
            if (AwafStore.HasFileRowTarget(e.Target) || AwafStore.IsInteractivePointerTarget(e.Target)) return;
            store.ActivatePane(PaneSide.Primary);
            store.ClearSelection();
        };
    }

    static void AttachRowHandlers(AwafStore store, ElementNode row, FileEntry entry, int index)
    {
        row.Attributes["data-row-path"] = entry.Path;
        row.Attributes["data-row-kind"] = entry.IsDirectory ? "folder" : "file";
        row.OnClick = e =>
        {
            e.StopPropagation();
            bool open = store.HandleRowClick(entry, index, e.Modifiers);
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
                if (store.DualPaneEnabled.Peek()) store.ActivatePane(PaneSide.Primary);
                store.ArmEntryDrag(entry, e.Position, e.PointerId);
            }
        };
    }

    static Div BuildDetailRow(AwafStore store, FileEntry entry, int index, bool search)
    {
        var now = DateTime.Now;
        bool selected = store.IsSelected(entry.Path);
        bool cut = store.IsCut(entry.Path);
        bool library = !search && store.ActiveLibraryId is not null;
bool recycle = !search && store.IsRecycleView;
RecycleEntry? recycleEntry = recycle ? store.RecycleEntryForPath(entry.Path) : null;
string cls = Ui.Cx(("file-row", true), ("is-search", search), ("is-library", library), ("is-recycle", recycle), ("is-selected", selected), ("is-cut", cut)) + store.RowDragClass(entry.Path);
        string display = entry.DisplayName(store.ShowExtensions.Value);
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

        var children = new NodeList { nameCell };
        if (search)
        {
            string hint = store.SearchFolderHint(entry.Path);
            children.Add(new Div { Class = (ClassValue)"cell cell-muted cell-location", Children = [new Text(hint.Length > 0 ? hint : Awaf.Core.Loc.T("当前文件夹"))] });
        }
        else if (library)
        {
            string origin = store.LibraryOriginHint(entry.Path);
            var location = new Div
            {
                Class = (ClassValue)"cell cell-muted cell-location",
                Children = [new Text(origin.Length > 0 ? origin : Awaf.Core.Loc.T("来源文件夹"))],
            };
            location.Attributes["title"] = entry.Path;
            children.Add(location);
        }
        else if (recycleEntry is not null)
        {
            var location = new Div
            {
                Class = (ClassValue)"cell cell-muted cell-location recycle-origin",
                Children = [new Text(recycleEntry.OriginalPath)],
            };
            location.Attributes["title"] = recycleEntry.OriginalPath;
            children.Add(location);
        }
        DateTime when = recycleEntry?.DeletedAt ?? entry.Modified;
        var modified = new Div
        {
            Class = (ClassValue)"cell cell-muted cell-date",
            Children = [new Text(when == DateTime.MinValue ? "—" : recycle ? Formatting.FullDate(when) : Formatting.RelativeDate(when, now))],
        };
        modified.Attributes["title"] = when == DateTime.MinValue ? (recycle ? Awaf.Core.Loc.T("删除时间未知") : Awaf.Core.Loc.T("修改时间未知")) : Formatting.FullDate(when);
        children.Add(modified);
        if (!search && !recycle)
            children.Add(new Div { Class = (ClassValue)"cell cell-muted cell-type", Children = [new Text(entry.TypeName)] });
        long size = recycleEntry?.Size ?? entry.Size;
        string sizeText = recycleEntry is not null ? Formatting.Size(size) : store.SizeDisplay(entry);
        var sizeCell = new Div
        {
            Class = (ClassValue)"cell cell-muted cell-size",
            Children = [new Text(sizeText)],
        };
        if (recycleEntry is null && entry.IsDirectory)
        {
            string? sizeTip = store.SizeTooltip(entry);
            if (!string.IsNullOrEmpty(sizeTip)) sizeCell.Attributes["title"] = sizeTip;
        }
        children.Add(sizeCell);

        var row = new Div
        {
            Id = "row-" + index,
            Key = (search ? "s:" : library ? "lib:" : recycle ? "rec:" : "f:") + entry.Path,
            Class = (ClassValue)cls,
            Children = children,
        };
        row.Attributes["role"] = "option";
        row.Attributes["aria-selected"] = selected ? "true" : "false";
        row.Attributes["role"] = "option";
        row.Attributes["aria-selected"] = selected ? "true" : "false";
        row.Attributes["aria-label"] = display;
        row.Attributes["title"] = (recycleEntry?.OriginalPath ?? entry.Path) + (string.IsNullOrEmpty(entry.LinkTarget) ? "" : "\n↳ " + entry.LinkTarget);
        AttachRowHandlers(store, row, entry, index);
        return row;
    }

    static Div BuildIconCard(AwafStore store, FileEntry entry, int index, bool search)
    {
        bool selected = store.IsSelected(entry.Path);
        bool cut = store.IsCut(entry.Path);
        bool library = !search && store.ActiveLibraryId is not null;
bool recycle = !search && store.IsRecycleView;
string cls = Ui.Cx(("icon-card", true), ("is-selected", selected), ("is-cut", cut), ("is-recycle", recycle)) + store.RowDragClass(entry.Path);        string display = entry.DisplayName(store.ShowExtensions.Value);
        var thumb = new Div { Class = (ClassValue)("icon-thumb tone-" + FileVisuals.Tone(entry.Kind)) };
        var image = recycle || entry.IsDirectory ? null : store.ThumbnailFor(entry);
        if (image is not null && !entry.IsDirectory)
        {
            thumb.Class = (ClassValue)"icon-thumb has-image";
            thumb.Children.Add(new Image { Source = image, Width = 68, Height = 68, Alt = display, Class = (ClassValue)"icon-image" });
        }
        else
        {
            var shellSource = ShellIconUi.TryForEntry(store, entry, large: true);
            if (shellSource is not null)
            {
                thumb.Children.Add(new Image { Source = shellSource, Width = 32, Height = 32, Alt = display, Class = (ClassValue)"shell-icon" });
            }
            else
            {
                thumb.Children.Add(Ui.Glyph(UiIcons.ForKind(entry.Kind), "38px", "icon-glyph"));
                if (!entry.IsDirectory && entry.Extension is { Length: > 1 })
                {
                    string label = entry.Extension.TrimStart('.').ToUpperInvariant();
                    if (label.Length > 4) label = label[..4];
                    thumb.Children.Add(new Text(label) { Class = (ClassValue)"icon-ext" });
                }
            }
        }
        string iconMeta = search ? store.SearchFolderHint(entry.Path)
            : library ? OriginMeta(store, entry)
            : recycle ? RecycleOrigin(store, entry)
            : entry.TypeName;
        var children = new NodeList
        {
            thumb,
            new Text(display) { Class = (ClassValue)"icon-name" },
            new Text(iconMeta) { Class = (ClassValue)"icon-meta" },
        };
        if (cut) children.Add(new Text(Awaf.Core.Loc.T("剪切")) { Class = (ClassValue)"cut-pill icon-cut" });
        var card = new Div
        {
            Id = "icon-" + index,
            Key = (search ? "si:" : library ? "sli:" : recycle ? "sri:" : "fi:") + entry.Path,
            Class = (ClassValue)cls,
            Children = children,
        };
        card.Attributes["role"] = "option";
        card.Attributes["aria-selected"] = selected ? "true" : "false";
        card.Attributes["role"] = "option";
        card.Attributes["aria-selected"] = selected ? "true" : "false";
        card.Attributes["aria-label"] = display;
        card.Attributes["title"] = recycle ? RecycleOrigin(store, entry) : entry.Path;
        AttachRowHandlers(store, card, entry, index);
        return card;
    }

    static Div BuildListItem(AwafStore store, FileEntry entry, int index, bool search)
    {
        bool selected = store.IsSelected(entry.Path);
        bool cut = store.IsCut(entry.Path);
        bool library = !search && store.ActiveLibraryId is not null;
bool recycle = !search && store.IsRecycleView;
string cls = Ui.Cx(("list-item", true), ("is-selected", selected), ("is-cut", cut), ("is-recycle", recycle)) + store.RowDragClass(entry.Path);        string display = entry.DisplayName(store.ShowExtensions.Value);
        string meta = search ? store.SearchFolderHint(entry.Path)
            : library ? OriginMeta(store, entry)
            : recycle ? RecycleOrigin(store, entry)
            : entry.IsDirectory ? Awaf.Core.Loc.T("文件夹") : entry.TypeName;
        var children = new NodeList
        {
            new Div
            {
                Class = (ClassValue)("list-icon tone-" + FileVisuals.Tone(entry.Kind)),
                Children = [ShellIconUi.ForEntry(store, entry, 15, UiIcons.ForKind(entry.Kind), large: false, alt: display)],
            },
            new Text(display) { Class = (ClassValue)"list-name" },
            new Text(meta) { Class = (ClassValue)"list-meta" },
        };
        if (entry.IsReparsePoint) children.Add(Ui.Glyph(UiIcons.Link, "11px", "list-link"));
        if (cut) children.Add(new Text(Awaf.Core.Loc.T("剪切")) { Class = (ClassValue)"cut-pill" });
        var item = new Div
        {
            Id = "list-item-" + index,
            Key = (search ? "sl:" : recycle ? "rl:" : "fl:") + entry.Path,
            Class = (ClassValue)cls,
            Children = children,
        };
        item.Attributes["role"] = "option";
        item.Attributes["aria-selected"] = selected ? "true" : "false";
        item.Attributes["role"] = "option";
        item.Attributes["aria-selected"] = selected ? "true" : "false";
        item.Attributes["aria-label"] = display;
        item.Attributes["title"] = (recycle ? RecycleOrigin(store, entry) : entry.Path) + (string.IsNullOrEmpty(entry.LinkTarget) ? "" : "\n↳ " + entry.LinkTarget);
        AttachRowHandlers(store, item, entry, index);
        return item;
    }

    static string RecycleOrigin(AwafStore store, FileEntry entry) =>
        store.RecycleEntryForPath(entry.Path)?.OriginalPath ?? "";

    static string OriginMeta(AwafStore store, FileEntry entry)
    {
        string origin = store.LibraryOriginHint(entry.Path);
        return origin.Length > 0 ? origin : entry.TypeName;
    }

    static Div BuildPhotoCard(AwafStore store, FileEntry entry, int index, bool search)
    {
        bool selected = store.IsSelected(entry.Path);
        bool cut = store.IsCut(entry.Path);
        bool library = !search && store.ActiveLibraryId is not null;
bool recycle = !search && store.IsRecycleView;
string cls = Ui.Cx(("photo-card", true), ("is-selected", selected), ("is-cut", cut), ("is-recycle", recycle)) + store.RowDragClass(entry.Path);        string display = entry.DisplayName(store.ShowExtensions.Value);
        var thumb = new Div { Class = (ClassValue)("photo-thumb tone-" + FileVisuals.Tone(entry.Kind)) };
        var image = entry.IsDirectory || recycle ? null : store.ThumbnailFor(entry);
        if (image is not null)
        {
            thumb.Class = (ClassValue)"photo-thumb has-image";
            thumb.Children.Add(new Image { Source = image, Width = 196, Height = 146, Alt = display, Class = (ClassValue)"photo-image" });
        }
        else
        {
            var shellSource = ShellIconUi.TryForEntry(store, entry, large: true);
            if (shellSource is not null)
            {
                thumb.Children.Add(new Image { Source = shellSource, Width = 48, Height = 48, Alt = display, Class = (ClassValue)"shell-icon" });
            }
            else
            {
                thumb.Children.Add(Ui.Glyph(UiIcons.ForKind(entry.Kind), "44px", "photo-glyph"));
                if (!entry.IsDirectory && entry.Extension is { Length: > 1 })
                {
                    string label = entry.Extension.TrimStart('.').ToUpperInvariant();
                    if (label.Length > 4) label = label[..4];
                    thumb.Children.Add(new Text(label) { Class = (ClassValue)"photo-ext" });
                }
            }
        }
        RecycleEntry? recycleEntry = recycle ? store.RecycleEntryForPath(entry.Path) : null;
        string meta = search ? store.SearchFolderHint(entry.Path)
            : library ? $"{OriginMeta(store, entry)} · {Formatting.Size(entry.Size)}"
            : recycleEntry is not null ? $"{recycleEntry.OriginalPath} · {Formatting.Size(recycleEntry.Size)}"
            : entry.IsDirectory ? Awaf.Core.Loc.T("文件夹") : $"{entry.TypeName} · {Formatting.Size(entry.Size)}";
        var children = new NodeList
        {
            thumb,
            new Text(display) { Class = (ClassValue)"photo-name" },
            new Text(meta) { Class = (ClassValue)"photo-meta" },
        };
        if (cut) children.Add(new Text(Awaf.Core.Loc.T("剪切")) { Class = (ClassValue)"cut-pill photo-cut" });
        var card = new Div
        {
            Id = "photo-" + index,
            Key = (search ? "sp:" : recycle ? "rp:" : "fp:") + entry.Path,
            Class = (ClassValue)cls,
            Children = children,
        };
        card.Attributes["role"] = "option";
        card.Attributes["aria-selected"] = selected ? "true" : "false";
        card.Attributes["role"] = "option";
        card.Attributes["aria-selected"] = selected ? "true" : "false";
        card.Attributes["aria-label"] = display;
        card.Attributes["title"] = (recycle ? RecycleOrigin(store, entry) : entry.Path) + (string.IsNullOrEmpty(entry.LinkTarget) ? "" : "\n↳ " + entry.LinkTarget);
        AttachRowHandlers(store, card, entry, index);
        return card;
    }
}
