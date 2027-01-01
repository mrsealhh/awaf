using System.Globalization;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Frameless title bar: brand, history controls, centered search / command entry, and caption buttons.</summary>
public sealed class TitleBarView : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        _ = store.TabsVersion.Value;
        _ = store.KeymapVersion.Value;
        int activeTab = store.ActiveTab.Value;
        _ = activeTab;
        bool maximized = store.IsMaximized.Value;
        string query = store.Filter.Value;
        bool isHome = store.IsHome;
        string title = store.ActiveTabModel.Title;

        void Drag(PointerEvent e)
        {
            if (e.Button == PointerButtons.Left) store.BeginDragMove();
        }

        var brand = new Div
        {
            Class = (ClassValue)"title-brand",
            OnPointerDown = Drag,
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"title-logo",
                    Children = [new Image { Source = AppIcon.Source, Width = 24, Height = 24, Alt = "Awaf" }],
                },
                new Text("Awaf") { Class = (ClassValue)"title-name" },
                new Text("ORBIT") { Class = (ClassValue)"title-pill" },
            ],
        };

        var nav = new Div
        {
            Class = (ClassValue)"title-nav",
            Children =
            [
                Ui.IconButton("nav-back", UiIcons.ArrowLeft, Awaf.Core.Loc.T($"后退 ({store.EffectiveShortcutDisplay("back")})"), __ => _ = store.GoBackAsync(), "icon-btn title-icon", !store.CanGoBack),
                Ui.IconButton("nav-forward", UiIcons.ArrowRight, Awaf.Core.Loc.T($"前进 ({store.EffectiveShortcutDisplay("forward")})"), __ => _ = store.GoForwardAsync(), "icon-btn title-icon", !store.CanGoForward),
                Ui.IconButton("nav-up", UiIcons.ArrowUp, Awaf.Core.Loc.T($"上一级 ({store.EffectiveShortcutDisplay("up")})"), __ => _ = store.NavigateUpAsync(), "icon-btn title-icon", !store.CanGoUp),
                Ui.IconButton("nav-refresh", UiIcons.Refresh, Awaf.Core.Loc.T($"刷新 ({store.EffectiveShortcutDisplay("refresh")})"), __ => _ = store.RefreshAsync(), "icon-btn title-icon"),
            ],
        };

        var searchChildren = new NodeList
        {
            new Icon(UiIcons.Search) { Size = "15px", Class = (ClassValue)"search-icon" },
        };
        var searchInput = new Input
        {
            Id = "search-input",
            Ref = store.SearchInputRef,
            Class = (ClassValue)"search-input",
            Value = query,
            Placeholder = isHome ? Awaf.Core.Loc.T("搜索个人文件夹…") : Awaf.Core.Loc.T($"在 {title} 中搜索…"),
            OnInput = e => store.SetFilter(e.Value),
            OnSubmit = _ => store.CommitSearch(),
            OnKeyDown = e =>
            {
                if (e.Key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
                {
                    e.PreventDefault();
                    e.StopPropagation();
                    store.ClearFilter();
                    store.FocusListSoon();
                }
            },
        };
        searchInput.Attributes["role"] = "searchbox";
        searchInput.Attributes["aria-label"] = Awaf.Core.Loc.T($"搜索当前文件夹（{store.EffectiveShortcutDisplay("focus-search")}），Enter 递归搜索");
        searchInput.Attributes["title"] = Awaf.Core.Loc.T($"输入即筛选当前文件夹（{store.EffectiveShortcutDisplay("focus-search")}）；按 Enter 递归搜索子文件夹并加速索引。支持过滤：type:image / ext:png / size:>10mb / modified:<7d");
        searchChildren.Add(searchInput);
        if (query.Length > 0)
        {
            searchChildren.Add(Ui.IconButton("search-clear", UiIcons.Close, Awaf.Core.Loc.T("清除搜索 (Esc)"), _ =>
            {
                store.ClearFilter();
                store.FocusListSoon();
            }, "icon-btn search-clear", size: "13px"));
        }
        else
        {
            searchChildren.Add(new Div { Class = (ClassValue)"search-kbd", Children = [new Text(store.EffectiveShortcutCompact("focus-search"))] });
        }
        var search = new Div
        {
            Class = (ClassValue)"search-box",
            Children = searchChildren,
        };

        var paletteButton = Ui.IconTextButton("open-command", UiIcons.Command, store.EffectiveShortcutCompact("palette"), _ => store.OpenCommandPalette(), "cmdk-trigger", tooltip: Awaf.Core.Loc.T($"命令面板 ({store.EffectiveShortcutDisplay("palette")})"), iconSize: "14px");

        var center = new Div
        {
            Id = "title-center",
            Class = (ClassValue)"title-center",
            Children = [nav, search, paletteButton],
        };

        var dragFlex = new Div { Class = (ClassValue)"title-drag-flex", OnPointerDown = Drag };

        var updateSnap = store.Update.Value;
        var actionChildren = new NodeList();
        if (updateSnap.Phase is UpdatePhase.Available or UpdatePhase.Ready)
        {
            string version = updateSnap.Latest?.VersionText ?? "";
            actionChildren.Add(Ui.IconButton("title-update", UiIcons.Download, Awaf.Core.Loc.T($"发现新版本 v{version}，点击查看更新"), _ => store.OpenUpdateDialog(), "icon-btn title-icon has-update"));
        }
        actionChildren.Add(Ui.IconButton("title-theme", store.IsLight.Value ? UiIcons.Moon : UiIcons.Sun,
            store.IsLight.Value ? Awaf.Core.Loc.T("切换到深色主题") : Awaf.Core.Loc.T("切换到浅色主题"), _ => store.ToggleTheme(), "icon-btn title-icon"));
        actionChildren.Add(Ui.IconButton("title-settings", UiIcons.Settings, Awaf.Core.Loc.T("设置"), _ => store.OpenSettings(), "icon-btn title-icon"));
        var actions = new Div { Id = "title-actions", Class = (ClassValue)"title-actions", Children = actionChildren };

        var captionChildren = new NodeList
        {
            Ui.IconButton("win-min", UiIcons.Minus, Awaf.Core.Loc.T("最小化"), _ => store.MinimizeWindow(), "caption-btn", size: "14px"),
            Ui.IconButton("win-max", maximized ? UiIcons.Restore : UiIcons.Maximize, maximized ? Awaf.Core.Loc.T("还原") : Awaf.Core.Loc.T("最大化"), _ => store.ToggleMaximizeWindow(), "caption-btn", size: "13px"),
            Ui.IconButton("win-close", UiIcons.Close, Awaf.Core.Loc.T("关闭"), _ => store.RequestWindowClose(), "caption-btn close", size: "14px"),
        };
        var captions = new Div { Id = "title-captions", Class = (ClassValue)"title-captions", Children = captionChildren };

        return new Div
        {
            Id = "titlebar",
            Class = (ClassValue)"titlebar",
            Children = [brand, center, dragFlex, actions, captions],
        };
    }
}

/// <summary>Left rail: Home, quick access favorites, pinned folders, drives with capacity, vertical tabs and settings.</summary>
public sealed class SidebarView : Component
{
    static bool SamePath(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        try { return string.Equals(Path.TrimEndingDirectorySeparator(PathUtil.NormalizeOrThrow(a)), Path.TrimEndingDirectorySeparator(PathUtil.NormalizeOrThrow(b)), StringComparison.OrdinalIgnoreCase); }
        catch { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }

    sealed record SidebarRecentItem(string Path, bool IsFile, string Name, string Meta, FileKind Kind);

    static List<SidebarRecentItem> BuildRecentItems(AwafStore store)
    {
        const int maxItems = 6;
        var result = new List<SidebarRecentItem>(maxItems);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int locationIndex = 0, fileIndex = 0;
        while (result.Count < maxItems)
        {
            bool added = false;
            while (locationIndex < store.RecentLocations.Count)
            {
                string path = store.RecentLocations[locationIndex++];
                if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path) || !seen.Add(path)) continue;
                string name = PathUtil.GetDisplayName(path);
                string meta = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)) ?? path;
                result.Add(new SidebarRecentItem(path, false, name, meta, FileKind.Folder));
                added = true;
                break;
            }
            if (result.Count >= maxItems) break;
            while (fileIndex < store.RecentFiles.Count)
            {
                string path = store.RecentFiles[fileIndex++];
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) || !seen.Add(path)) continue;
                string name = Path.GetFileName(path);
                var kind = FileClassifier.Classify(name, false);
                result.Add(new SidebarRecentItem(path, true, name, Path.GetDirectoryName(path) ?? "", kind));
                added = true;
                break;
            }
            if (!added) break;
        }
        return result;
    }

    static Div BuildSideHeading(AwafStore store, string sectionId, string title, string? tag = null, string? count = null, Node? trailing = null)
    {
        bool collapsed = store.IsSidebarSectionCollapsed(sectionId);
        var toggleChildren = new NodeList
        {
            Ui.Glyph(collapsed ? UiIcons.ChevronRight : UiIcons.ChevronDown, "12px", "side-heading-chevron"),
            new Text(title) { Class = (ClassValue)"side-heading-title" },
        };
        if (!string.IsNullOrEmpty(count))
            toggleChildren.Add(new Text(count!) { Class = (ClassValue)"side-heading-count" });
        else if (!string.IsNullOrEmpty(tag))
            toggleChildren.Add(new Text(tag!) { Class = (ClassValue)"side-heading-tag" });
        string action = (collapsed ? Awaf.Core.Loc.T("展开") : Awaf.Core.Loc.T("收起")) + title;
        var toggle = new AwAUI.UI.Button
        {
            Id = "side-toggle-" + sectionId,
            Class = (ClassValue)"side-heading-toggle",
            OnClick = _ => store.ToggleSidebarSection(sectionId),
            Children = toggleChildren,
        };
        toggle.Attributes["aria-expanded"] = collapsed ? "false" : "true";
        toggle.Attributes["aria-label"] = action;
        toggle.Attributes["title"] = action;
        toggle.Attributes["data-side-section"] = sectionId;
        toggle.Attributes["data-side-collapsed"] = collapsed ? "true" : "false";
        var row = new Div { Class = (ClassValue)"side-heading-row" };
        row.Children.Add(toggle);
        if (trailing is not null) row.Children.Add(trailing);
        return row;
    }

    protected override Node Build()
    {
        var store = Use<AwafStore>();
        _ = store.SidebarVersion.Value;
        _ = store.TabsVersion.Value;
        _ = store.DragVersion.Value;
        _ = store.ActiveTab.Value;
        _ = store.KeymapVersion.Value;
        _ = store.IsLight.Value;
        _ = store.LibraryVersion.Value;
        _ = store.UseShellIcons.Value;
        _ = store.ShellIconVersion.Value;
        _ = store.RecycleListing.Value;
        _ = store.RecentVersion.Value;
        string current = store.ActiveTabModel.Location;
        bool isHome = store.IsHome;
        bool isRecycle = store.IsRecycleView;
        int recycleCount = store.RecycleListing.Peek()?.Entries.Count ?? 0;

        var scroll = new Div { Class = (ClassValue)"sidebar-scroll" };

        // Home
        var home = new AwAUI.UI.Button
        {
            Id = "side-home",
            Class = (ClassValue)("side-home" + (isHome ? " is-active" : "")),
            OnClick = __ => _ = store.NavigateAsync(Locations.Home),
            Children =
            [
                new Div { Class = (ClassValue)"home-orb", Children = [Ui.Glyph(UiIcons.Home, "16px")] },
                new Div
                {
                    Class = (ClassValue)"side-home-text",
                    Children =
                    [
                        new Text(Awaf.Core.Loc.T("主页")) { Class = (ClassValue)"side-home-title" },
                        new Text(Awaf.Core.Loc.T("快速访问与最近位置")) { Class = (ClassValue)"side-home-sub" },
                    ],
                },
                Ui.Glyph(UiIcons.ChevronRight, "14px", "side-home-arrow"),
            ],
        };
        home.Attributes["title"] = Awaf.Core.Loc.T("主页");
        home.Attributes["aria-label"] = Awaf.Core.Loc.T("主页");
        home.Attributes["aria-current"] = isHome ? "page" : "false";
        scroll.Children.Add(home);

        // Recycle Bin virtual location
        var recycleChildren = new NodeList
        {
            new Div { Class = (ClassValue)"home-orb recycle-orb", Children = [Ui.Glyph(UiIcons.Trash, "16px")] },
            new Div
            {
                Class = (ClassValue)"side-home-text",
                Children =
                [
                    new Text(Awaf.Core.Loc.T("回收站")) { Class = (ClassValue)"side-home-title" },
                    new Text(recycleCount > 0 ? Awaf.Core.Loc.T($"{recycleCount} 个项目 · 可还原到原位置") : Awaf.Core.Loc.T("还原已删除的项目")) { Class = (ClassValue)"side-home-sub", Id = "recycle-nav-meta" },
                ],
            },
        };
        if (recycleCount > 0)
        {
            recycleChildren.Add(new Div
            {
                Id = "recycle-nav-badge",
                Class = (ClassValue)"side-heading-count",
                Children = [new Text(recycleCount.ToString(CultureInfo.InvariantCulture))],
            });
        }
        recycleChildren.Add(Ui.Glyph(UiIcons.ChevronRight, "14px", "side-home-arrow"));
        var recycle = new AwAUI.UI.Button
        {
            Id = "nav-recycle-bin",
            Class = (ClassValue)("side-home side-recycle" + (isRecycle ? " is-active" : "")),
            OnClick = __ => _ = store.NavigateAsync(Locations.Recycle),
            Children = recycleChildren,
        };
        recycle.Attributes["title"] = Awaf.Core.Loc.T("回收站 · 直接读取 Windows $Recycle.Bin，可还原到原位置或永久删除");
        recycle.Attributes["aria-label"] = Awaf.Core.Loc.T("回收站");
        scroll.Children.Add(recycle);

        // Favorites
        bool favoritesCollapsed = store.IsSidebarSectionCollapsed(AwafStore.SidebarFavoritesSection);
        var favoritesSection = new Div
        {
            Id = "side-section-favorites",
            Class = (ClassValue)("side-section side-favorites" + (favoritesCollapsed ? " is-collapsed" : "")),
        };
        favoritesSection.Children.Add(BuildSideHeading(store, AwafStore.SidebarFavoritesSection, Awaf.Core.Loc.T("快速访问"), tag: "QUICK ACCESS"));
        if (!favoritesCollapsed)
        {
            var favGrid = new Div { Class = (ClassValue)"fav-grid" };
            var quickPlaces = ShellPlaces.GetQuickPlaces();
            foreach (var place in quickPlaces.Take(8))
            {
                bool active = !isHome && SamePath(current, place.Path);
                var tile = new AwAUI.UI.Button
                {
                    Id = "fav-" + place.Id,
                    Class = (ClassValue)("fav-tile" + (active ? " is-active" : "") + store.DropZoneClass(place.Path)),
                    OnClick = __ =>
                    {
                        if (store.ConsumeDragClickSuppression()) return;
                        _ = store.NavigateAsync(place.Path);
                    },
                    OnPointerDown = e =>
                    {
                        if (e.Button != PointerButtons.Right) return;
                        e.PreventDefault();
                        e.StopPropagation();
                        store.OpenPlaceContextMenu(place.Path, e.Position.X, e.Position.Y);
                    },
                    Children =
                    [
                        new Div
                        {
                            Class = (ClassValue)("fav-icon tone-" + place.AccentKey),
                            Children = [ShellIconUi.ForPath(store, place.Path, 18, UiIcons.ForKey(place.IconKey), alt: place.Label)],
                        },
                        new Text(place.Label) { Class = (ClassValue)"fav-label" },
                    ],
                };
                tile.Attributes["title"] = place.Label + "\n" + place.Path;
                tile.Attributes["aria-label"] = place.Label;
                tile.Attributes["aria-pressed"] = active ? "true" : "false";
                tile.Attributes["data-drop-path"] = place.Path;
                favGrid.Children.Add(tile);
            }
            favoritesSection.Children.Add(favGrid);
            if (quickPlaces.Count > 8)
            {
                favoritesSection.Children.Add(new AwAUI.UI.Button
                {
                    Id = "side-fav-more",
                    Class = (ClassValue)"side-show-more",
                    OnClick = __ => _ = store.NavigateAsync(Locations.Home),
                    Children = [new Text(Awaf.Core.Loc.T($"还有 {quickPlaces.Count - 8} 个快速访问位置 · 在主页查看"))],
                });
            }
        }
        scroll.Children.Add(favoritesSection);

        // Recent locations and files: compact history shortcuts in the rail
        bool recentCollapsed = store.IsSidebarSectionCollapsed(AwafStore.SidebarRecentSection);
        var recentItems = BuildRecentItems(store);
        var recentSection = new Div
        {
            Id = "side-section-recent",
            Class = (ClassValue)("side-section side-recent" + (recentCollapsed ? " is-collapsed" : "")),
        };
        var clearRecent = Ui.IconButton("side-recent-clear", UiIcons.Trash, Awaf.Core.Loc.T("清除最近访问记录"), e =>
        {
            e.StopPropagation();
            store.ClearRecentPlacesAndFiles();
        }, "icon-btn side-heading-action", disabled: recentItems.Count == 0, size: "12px");
        recentSection.Children.Add(BuildSideHeading(store, AwafStore.SidebarRecentSection, Awaf.Core.Loc.T("最近访问"), count: recentItems.Count.ToString(CultureInfo.InvariantCulture), trailing: clearRecent));
        if (!recentCollapsed)
        {
            if (recentItems.Count == 0)
            {
                recentSection.Children.Add(new Div
                {
                    Id = "side-recent-empty",
                    Class = (ClassValue)"side-recent-empty",
                    Children = [Ui.Glyph(UiIcons.Clock, "13px"), new Text(Awaf.Core.Loc.T("打开文件或文件夹后，这里会显示最近访问记录"))],
                });
            }
            else
            {
                var recentList = new Div { Id = "side-recent-list", Class = (ClassValue)"side-recent-list" };
                for (int i = 0; i < recentItems.Count; i++)
                {
                    var item = recentItems[i];
                    bool recentActive = !item.IsFile && !isHome && SamePath(current, item.Path);
                    string capturedPath = item.Path;
                    bool capturedIsFile = item.IsFile;
                    var row = new Div
                    {
                        Id = "side-recent-" + i.ToString(CultureInfo.InvariantCulture),
                        Class = (ClassValue)("side-recent-row" + (recentActive ? " is-active" : "")),
                        OnClick = __ =>
                        {
                            if (store.ConsumeDragClickSuppression()) return;
                            if (capturedIsFile) _ = store.OpenFileWithShellAsync(capturedPath);
                            else _ = store.NavigateAsync(capturedPath);
                        },
                        OnPointerDown = e =>
                        {
                            if (e.Button != PointerButtons.Right) return;
                            e.PreventDefault();
                            e.StopPropagation();
                            store.OpenPlaceContextMenu(capturedPath, e.Position.X, e.Position.Y);
                        },
                        Children =
                        [
                            new Div
                            {
                                Class = (ClassValue)("side-recent-icon tone-" + FileVisuals.Tone(item.Kind)),
                                Children = [ShellIconUi.ForPath(store, capturedPath, 15, UiIcons.ForKind(item.Kind), alt: item.Name)],
                            },
                            new Div
                            {
                                Class = (ClassValue)"side-recent-text",
                                Children =
                                [
                                    new Text(item.Name) { Class = (ClassValue)"side-recent-name" },
                                    new Text(item.Meta) { Class = (ClassValue)"side-recent-path" },
                                ],
                            },
                            Ui.Glyph(capturedIsFile ? UiIcons.ExternalLink : UiIcons.ChevronRight, "12px", "side-recent-arrow"),
                        ],
                    };
                    row.Attributes["title"] = capturedPath + (capturedIsFile ? Awaf.Core.Loc.T("\n最近打开的文件") : Awaf.Core.Loc.T("\n最近访问的文件夹"));
                    row.Attributes["role"] = "button";
                    row.Attributes["aria-label"] = item.Name;
                    if (!capturedIsFile) row.Attributes["data-drop-path"] = capturedPath;
                    recentList.Children.Add(row);
                }
                recentSection.Children.Add(recentList);
            }
        }
        scroll.Children.Add(recentSection);

        // Aggregated libraries (enabled categories only; editable in Settings -> 聚合目录)
        var enabledLibraries = store.LibraryCollections.Where(l => l.Enabled).ToArray();
        if (enabledLibraries.Length > 0)
        {
            bool librariesCollapsed = store.IsSidebarSectionCollapsed(AwafStore.SidebarLibrariesSection);
            var librarySection = new Div
            {
                Id = "side-section-libraries",
                Class = (ClassValue)("side-section side-libraries" + (librariesCollapsed ? " is-collapsed" : "")),
            };
            librarySection.Children.Add(BuildSideHeading(store, AwafStore.SidebarLibrariesSection, Awaf.Core.Loc.T("聚合"), tag: "LIBRARIES"));
            var libraryList = new Div { Class = (ClassValue)"library-nav-list" };
            foreach (var library in enabledLibraries)
            {
                string libraryId = library.Id;
                bool activeLibrary = string.Equals(store.ActiveLibraryId, libraryId, StringComparison.OrdinalIgnoreCase);
                var libraryRow = new AwAUI.UI.Button
                {
                    Id = "library-nav-" + libraryId,
                    Class = (ClassValue)("library-nav-row" + (activeLibrary ? " is-active" : "")),
                    OnClick = __ => _ = store.OpenLibrary(libraryId),
                    Children =
                    [
                        new Div
                        {
                            Class = (ClassValue)("library-nav-icon tone-" + LibraryCatalog.Tone(libraryId)),
                            Children = [Ui.Glyph(UiIcons.ForKey(LibraryCatalog.IconKey(libraryId)), "15px")],
                        },
                        new Div
                        {
                            Class = (ClassValue)"library-nav-text",
                            Children =
                            [
                                new Text(Awaf.Core.LibraryCatalog.DisplayName(library)) { Class = (ClassValue)"library-nav-name" },
                                new Text(Awaf.Core.Loc.T($"{library.Directories.Count} 个来源")) { Class = (ClassValue)"library-nav-meta" },
                            ],
                        },
                        Ui.Glyph(UiIcons.ChevronRight, "12px", "library-nav-arrow"),
                    ],
                };
                string libraryName = Awaf.Core.LibraryCatalog.DisplayName(library);
                libraryRow.Attributes["title"] = Awaf.Core.Loc.T($"{libraryName} · 聚合视图（{library.Directories.Count} 个来源）\n") + string.Join("\n", library.Directories);
                libraryRow.Attributes["aria-label"] = libraryName + Awaf.Core.Loc.T(" 聚合视图");
                libraryRow.Attributes["aria-pressed"] = activeLibrary ? "true" : "false";
                libraryList.Children.Add(libraryRow);
            }
            if (!librariesCollapsed) librarySection.Children.Add(libraryList);
            scroll.Children.Add(librarySection);
        }

        if (store.PinnedFavorites.Count > 0)
        {
            bool pinnedCollapsed = store.IsSidebarSectionCollapsed(AwafStore.SidebarPinnedSection);
            var pinned = new Div
            {
                Id = "side-section-pinned",
                Class = (ClassValue)("side-section side-pinned" + (pinnedCollapsed ? " is-collapsed" : "")),
            };
            pinned.Children.Add(BuildSideHeading(store, AwafStore.SidebarPinnedSection, Awaf.Core.Loc.T("已固定"), count: store.PinnedFavorites.Count.ToString(CultureInfo.InvariantCulture)));
            if (!pinnedCollapsed)
            {
                foreach (string path in store.PinnedFavorites.ToArray())
                {
                    bool active = !isHome && SamePath(current, path);
                    var unpin = Ui.IconButton("unpin:" + path, UiIcons.Close, Awaf.Core.Loc.T("取消固定"), e =>
                    {
                        e.StopPropagation();
                        store.UnpinFavorite(path);
                    }, "icon-btn unpin-btn", size: "12px");
                    var row = new Div
                    {
                        Class = (ClassValue)("pinned-row" + (active ? " is-active" : "") + store.DropZoneClass(path)),
                        OnClick = __ =>
                        {
                            if (store.ConsumeDragClickSuppression()) return;
                            _ = store.NavigateAsync(path);
                        },
                        OnPointerDown = e =>
                        {
                            if (e.Button != PointerButtons.Right) return;
                            e.PreventDefault();
                            e.StopPropagation();
                            store.OpenPlaceContextMenu(path, e.Position.X, e.Position.Y);
                        },
                        Children =
                        [
                            Ui.Glyph(UiIcons.StarFilled, "13px", "pinned-icon"),
                            new Text(PathUtil.GetDisplayName(path)) { Class = (ClassValue)"pinned-name" },
                            unpin,
                        ],
                    };
                    row.Attributes["title"] = path;
                    row.Attributes["data-drop-path"] = path;
                    pinned.Children.Add(row);
                }
            }
            scroll.Children.Add(pinned);
        }

        // Drives
        bool drivesCollapsed = store.IsSidebarSectionCollapsed(AwafStore.SidebarDrivesSection);
        var drives = new Div
        {
            Id = "side-section-drives",
            Class = (ClassValue)("side-section side-drives" + (drivesCollapsed ? " is-collapsed" : "")),
        };
        var driveList = ShellPlaces.GetDrives();
        drives.Children.Add(BuildSideHeading(store, AwafStore.SidebarDrivesSection, Awaf.Core.Loc.T("驱动器"), count: driveList.Count.ToString(CultureInfo.InvariantCulture)));
        if (!drivesCollapsed)
        {
            if (driveList.Count == 0)
            {
                drives.Children.Add(new Text(Awaf.Core.Loc.T("未检测到就绪的驱动器")) { Class = (ClassValue)"side-empty" });
            }
            foreach (var drive in driveList)
            {
                bool active = !isHome && SamePath(current, drive.RootPath);
                int pct = (int)Math.Round(drive.UsedFraction * 100);
                var row = new Div
                {
                    Class = (ClassValue)("drive-row" + (active ? " is-active" : "") + store.DropZoneClass(drive.RootPath)),
                    OnClick = __ =>
                    {
                        if (store.ConsumeDragClickSuppression()) return;
                        _ = store.NavigateAsync(drive.RootPath);
                    },
                    OnPointerDown = e =>
                    {
                        if (e.Button != PointerButtons.Right) return;
                        e.PreventDefault();
                        e.StopPropagation();
                        store.OpenPlaceContextMenu(drive.RootPath, e.Position.X, e.Position.Y);
                    },
                    Children =
                    [
                        new Div { Class = (ClassValue)"drive-icon", Children = [ShellIconUi.ForPath(store, drive.RootPath, 16, UiIcons.HardDrive, alt: drive.DisplayName)] },
                        new Div
                        {
                            Class = (ClassValue)"drive-body",
                            Children =
                            [
                                new Div
                                {
                                    Class = (ClassValue)"drive-top",
                                    Children =
                                    [
                                        new Text(drive.DisplayName) { Class = (ClassValue)"drive-name" },
                                        new Text(drive.IsRemovable ? "USB" : drive.Format) { Class = (ClassValue)"drive-tag" },
                                    ],
                                },
                                new Div
                                {
                                    Class = (ClassValue)"drive-meter",
                                    Children = [new Div { Class = (ClassValue)("drive-fill" + (pct >= 88 ? " is-full" : "")), Style = $"width:{Math.Clamp(pct, 2, 100)}%;" }],
                                },
                                new Text(drive.CapacityText) { Class = (ClassValue)"drive-meta" },
                            ],
                        },
                    ],
                };
                row.Attributes["title"] = drive.DisplayName + " · " + drive.CapacityText + Awaf.Core.Loc.T("\n右键：打开 / 粘贴 / 属性 · 拖入文件可移动或复制");
                row.Attributes["role"] = "button";
                row.Attributes["aria-label"] = drive.DisplayName + "，" + drive.CapacityText;
                row.Attributes["data-drop-path"] = drive.RootPath;
                if (active) row.Attributes["aria-current"] = "page";
                drives.Children.Add(row);
            }
        }
        scroll.Children.Add(drives);

        // Tabs
        bool tabsCollapsed = store.IsSidebarSectionCollapsed(AwafStore.SidebarTabsSection);
        var tabsSection = new Div
        {
            Id = "side-section-tabs",
            Class = (ClassValue)("side-section side-tabs" + (tabsCollapsed ? " is-collapsed" : "")),
        };
        var tabAddButton = Ui.IconButton("tab-add", UiIcons.Plus, Awaf.Core.Loc.T($"新建标签页 ({store.EffectiveShortcutDisplay("new-tab")})"), __ => _ = store.NewTabAsync(), "icon-btn side-add", size: "14px");
        tabsSection.Children.Add(BuildSideHeading(store, AwafStore.SidebarTabsSection, Awaf.Core.Loc.T("标签页"), count: store.Tabs.Count.ToString(CultureInfo.InvariantCulture), trailing: tabAddButton));
        var tabList = new Div { Class = (ClassValue)"tabs-list" };
        tabList.Attributes["role"] = "tablist";
        tabList.Attributes["aria-label"] = Awaf.Core.Loc.T("标签页");
        tabList.Attributes["aria-orientation"] = "vertical";
        int tabIndex = 0;
        foreach (var tab in store.Tabs.ToArray())
        {
            int captured = tabIndex++;
            bool active = captured == store.ActiveTab.Peek();
            bool tabDragging = store.IsDraggingTabs && store.TabDragIndex == captured;
            var rowChildren = new NodeList
            {
                new Div
                {
                    Class = (ClassValue)("tab-icon" + (tab.IsHome ? " is-home" : "")),
                    Children = [Ui.Glyph(UiIcons.ForKey(tab.IconKey), "14px")],
                },
                new Div
                {
                    Class = (ClassValue)"tab-text",
                    Children =
                    [
                        new Text(tab.Title) { Class = (ClassValue)"tab-title" },
                    ],
                },
            };
            if (tab.Pinned)
                rowChildren.Add(Ui.Glyph(UiIcons.PinFilled, "12px", "tab-pin"));
            else
                rowChildren.Add(Ui.IconButton("tab-close-" + captured, UiIcons.Close, Awaf.Core.Loc.T("关闭标签页"), e =>
                {
                    e.StopPropagation();
                    _ = store.CloseTabAsync(captured);
                }, "icon-btn tab-close", size: "12px"));
            var row = new Div
            {
                Id = "tab-row-" + captured,
                Class = (ClassValue)("tab-row" + (active ? " is-active" : "") + (tab.Pinned ? " is-pinned" : "") + (tabDragging ? " is-tab-dragging" : "") + store.TabDropClass(captured)),
                OnClick = __ =>
                {
                    if (store.ConsumeDragClickSuppression()) return;
                    _ = store.SwitchTabAsync(captured);
                },
                OnPointerDown = e =>
                {
                    if (e.Button == PointerButtons.Right)
                    {
                        e.PreventDefault();
                        e.StopPropagation();
                        store.OpenTabMenu(captured, e.Position.X, e.Position.Y);
                        return;
                    }
                    if (e.Button == PointerButtons.Left && !AwafStore.IsInteractivePointerTarget(e.Target))
                        store.ArmTabDrag(captured, e.Position, e.PointerId);
                },
                Children = rowChildren,
            };
            row.Attributes["title"] = tab.PathHint + Awaf.Core.Loc.T("\n左键拖动调整顺序 · 拖入文件到该文件夹 · 右键：重命名 / 复制 / 固定 / 关闭");
            row.Attributes["role"] = "tab";
            row.Attributes["aria-selected"] = active ? "true" : "false";
            row.Attributes["aria-label"] = tab.Title;
            row.Attributes["data-drop-tab-index"] = captured.ToString(CultureInfo.InvariantCulture);
            row.TabIndex = 0;
            tabList.Children.Add(row);
        }
        if (!tabsCollapsed) tabsSection.Children.Add(tabList);
        scroll.Children.Add(tabsSection);

        var footer = new Div
        {
            Class = (ClassValue)"sidebar-foot",
            Children =
            [
                Ui.IconTextButton("side-settings", UiIcons.Settings, Awaf.Core.Loc.T("设置"), _ => store.OpenSettings(), "btn ghost side-settings", tooltip: Awaf.Core.Loc.T($"设置 ({store.EffectiveShortcutDisplay("settings")})"), iconSize: "15px"),
                Ui.IconButton("side-agent-activity", UiIcons.Sparkles, Awaf.Core.Loc.T("AI 活动"), _ => store.OpenAgentActivity(), "icon-btn side-agent-activity", size: "15px"),
                new Div { Class = (ClassValue)"flex-spacer" },
                new Text("v" + AwafStore.CurrentVersionText) { Class = (ClassValue)"side-version" },
            ],
        };

        return new Div { Class = (ClassValue)"sidebar", Children = [scroll, footer] };
    }
}
