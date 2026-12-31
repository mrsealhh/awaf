using Awaf.Core;

namespace Awaf.App;

public sealed partial class AwafStore
{
    public void OpenCommandPalette()
    {
        if (CommandOpen.Peek()) return;
        if (AgentActivityOpen.Peek()) CloseAgentActivity();
        CloseContextMenu();
        CloseTabMenu();
        CommandQuery.Value = "";
        CommandIndex.Value = 0;
        CommandOpen.Value = true;
        CommandVersion.Value++;
        FocusLater(CommandInputRef);
    }

    public void CloseCommandPalette()
    {
        if (!CommandOpen.Peek()) return;
        CommandOpen.Value = false;
        CommandQuery.Value = "";
        CommandVersion.Value++;
        FocusLater(AppRootRef);
        SchedulePostUseMemoryTrim();
    }

    public void SetCommandQuery(string value)
    {
        CommandQuery.Value = value ?? "";
        CommandIndex.Value = 0;
        CommandVersion.Value++;
        _ = BuildPaletteItems(CommandQuery.Peek());
    }

    public void MoveCommandSelection(int delta)
    {
        var items = BuildPaletteItems(CommandQuery.Peek());
        if (items.Count == 0) return;
        int index = Math.Clamp(CommandIndex.Peek(), 0, items.Count - 1);
        index = (index + delta + items.Count) % items.Count;
        CommandIndex.Value = index;
        CommandVersion.Value++;
    }

    public void SetCommandIndex(int index)
    {
        var items = BuildPaletteItems(CommandQuery.Peek());
        if (items.Count == 0) return;
        CommandIndex.Value = Math.Clamp(index, 0, items.Count - 1);
        CommandVersion.Value++;
    }

    public PaletteItem? ExecuteSelectedPaletteItem()
    {
        var items = BuildPaletteItems(CommandQuery.Peek());
        if (items.Count == 0) return null;
        var item = items[Math.Clamp(CommandIndex.Peek(), 0, items.Count - 1)];
        ExecutePaletteItem(item);
        return item;
    }

    public void ExecutePaletteItem(PaletteItem item)
    {
        CloseCommandPalette();
        item.Run();
    }

    public bool HandleCommandKeyDown(AwAUI.UI.KeyEvent e)
    {
        string key = e.Key;
        if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase)) { CloseCommandPalette(); return true; }
        if (key.Equals("ArrowDown", StringComparison.OrdinalIgnoreCase)) { MoveCommandSelection(1); return true; }
        if (key.Equals("ArrowUp", StringComparison.OrdinalIgnoreCase)) { MoveCommandSelection(-1); return true; }
        if (key.Equals("PageDown", StringComparison.OrdinalIgnoreCase)) { MoveCommandSelection(6); return true; }
        if (key.Equals("PageUp", StringComparison.OrdinalIgnoreCase)) { MoveCommandSelection(-6); return true; }
        if (key.Equals("Enter", StringComparison.OrdinalIgnoreCase)) { ExecuteSelectedPaletteItem(); return true; }
        return false;
    }

    public List<PaletteItem> BuildPaletteItems(string query)
    {
        var all = new List<PaletteItem>(64);

        void Add(string id, string title, string subtitle, string icon, string category, string shortcut, string keywords, Action run)
        {
            all.Add(new PaletteItem(id, title, subtitle, icon, category, shortcut, () =>
            {
                CloseCommandPalette();
                run();
            }, keywords));
        }

        // Places first: navigation is the most frequent palette intent.
        Add("place-home", Awaf.Core.Loc.T("主页"), Awaf.Core.Loc.T("快速访问、最近位置与驱动器"), "home", Awaf.Core.Loc.T("位置"), "", Awaf.Core.Loc.T("home 主页 开始"), () => _ = NavigateAsync(Locations.Home));
        foreach (string pinned in _pinnedFavorites)
        {
            string path = pinned;
            string name = PathUtil.GetDisplayName(path);
            Add("place-pin:" + path, name, path, ShellPlaces.IconKeyForPath(path), Awaf.Core.Loc.T("位置 · 已固定"), "", Awaf.Core.Loc.T("pinned favorite 收藏 固定"), () => _ = NavigateAsync(path));
        }
        foreach (var place in ShellPlaces.GetQuickPlaces())
        {
            string path = place.Path;
            Add("place:" + place.Id, place.Label, path, place.IconKey, Awaf.Core.Loc.T("位置"), "", place.Label + " " + place.Id + " quick access", () => _ = NavigateAsync(path));
        }
        int recentCount = 0;
        foreach (string recent in _recentLocations)
        {
            if (recentCount >= 5) break;
            if (!Directory.Exists(recent)) continue;
            string path = recent;
            if (string.Equals(path, PathUtil.HomeDirectory, StringComparison.OrdinalIgnoreCase) && _recentLocations.IndexOf(path) == 0)
                Add("place-user", Awaf.Core.Loc.T("个人文件夹"), path, "user", Awaf.Core.Loc.T("位置"), "", Awaf.Core.Loc.T("home user profile 用户 主目录"), () => _ = NavigateAsync(path));
            else
                Add("place-recent:" + path, PathUtil.GetDisplayName(path), path, ShellPlaces.IconKeyForPath(path), Awaf.Core.Loc.T("最近访问"), "", Awaf.Core.Loc.T("recent 最近"), () => _ = NavigateAsync(path));
            recentCount++;
        }
        int driveCount = 0;
        foreach (var drive in ShellPlaces.GetDrives())
        {
            if (driveCount++ >= 4) break;
            string path = drive.RootPath;
            Add("place-drive:" + path, drive.DisplayName, $"{(drive.Format.Length > 0 ? drive.Format + " · " : "")}{drive.CapacityText}", "drive", Awaf.Core.Loc.T("驱动器"), "", Awaf.Core.Loc.T("drive disk 磁盘 驱动器 ") + path, () => _ = NavigateAsync(path));
        }

        // Commands
        Add("cmd-new-tab", Awaf.Core.Loc.T("新建标签页"), Awaf.Core.Loc.T("打开一个新的主页标签"), "folder-plus", Awaf.Core.Loc.T("操作"), EffectiveShortcut("new-tab"), Awaf.Core.Loc.T("new tab 新建 标签"), () => _ = NewTabAsync());
        Add("cmd-tab-rename", Awaf.Core.Loc.T("重命名当前标签页"), Awaf.Core.Loc.T("为当前标签页设置自定义名称；留空恢复自动标题"), "extensions", Awaf.Core.Loc.T("标签页"), "", Awaf.Core.Loc.T("tab rename 标签 重命名 自定义标题"), () => PromptRenameTab(ActiveTab.Peek()));
        Add("cmd-tab-duplicate", Awaf.Core.Loc.T("复制当前标签页"), Awaf.Core.Loc.T("在当前标签页旁创建一个相同位置的副本"), "layers", Awaf.Core.Loc.T("标签页"), "", Awaf.Core.Loc.T("tab duplicate clone copy 复制 标签页"), () => _ = DuplicateTabAsync(ActiveTab.Peek()));
        Add("cmd-tab-pin", TogglePinTabLabel(), Awaf.Core.Loc.T("固定或取消固定当前标签页"), "pin", Awaf.Core.Loc.T("标签页"), "", Awaf.Core.Loc.T("tab pin unpin 固定 取消固定 标签页"), () => TogglePinTab(ActiveTab.Peek()));
        Add("cmd-tab-close-others", Awaf.Core.Loc.T("关闭其他标签页"), Awaf.Core.Loc.T("只保留当前标签页"), "close", Awaf.Core.Loc.T("标签页"), "", Awaf.Core.Loc.T("tab close others 关闭 其他 标签页"), () => _ = CloseOtherTabsAsync(ActiveTab.Peek()));
        Add("cmd-new-folder", Awaf.Core.Loc.T("新建文件夹"), Awaf.Core.Loc.T("在当前文件夹中创建文件夹"), "folder-plus", Awaf.Core.Loc.T("文件"), EffectiveShortcut("new-folder"), Awaf.Core.Loc.T("new folder mkdir 新建 文件夹"), PromptNewFolder);
        Add("cmd-new-file", Awaf.Core.Loc.T("新建文件"), Awaf.Core.Loc.T("创建空白文本文件"), "file-plus", Awaf.Core.Loc.T("文件"), "", Awaf.Core.Loc.T("new file touch 新建 文件"), PromptNewFile);
        Add("cmd-search", Awaf.Core.Loc.T("搜索当前文件夹"), Awaf.Core.Loc.T("输入关键字筛选，按 Enter 递归搜索子文件夹"), "search", Awaf.Core.Loc.T("导航"), EffectiveShortcut("focus-search"), Awaf.Core.Loc.T("search find 搜索 查找"), FocusSearch);
        Add("cmd-quick-search", Awaf.Core.Loc.T("快速搜索"), Awaf.Core.Loc.T("跨固定磁盘全局搜索文件名，支持 type:/ext:/size:/modified: 智能筛选与持久化索引"), "search", Awaf.Core.Loc.T("导航"), EffectiveShortcut("quick-search"), Awaf.Core.Loc.T("quick search global everything 快速搜索 全局搜索 全盘搜索 查找 搜索"), OpenQuickSearch);
        Add("cmd-address", Awaf.Core.Loc.T("编辑地址栏"), Awaf.Core.Loc.T("输入路径、环境变量或 ~ 快速跳转"), "link", Awaf.Core.Loc.T("导航"), EffectiveShortcut("address"), Awaf.Core.Loc.T("address path go 地址 路径 跳转"), BeginEditAddress);
        Add("cmd-refresh", Awaf.Core.Loc.T("刷新"), Awaf.Core.Loc.T("重新读取当前文件夹"), "refresh", Awaf.Core.Loc.T("导航"), EffectiveShortcut("refresh"), Awaf.Core.Loc.T("refresh reload 刷新"), () => _ = RefreshAsync());
        Add("cmd-back", Awaf.Core.Loc.T("后退"), Awaf.Core.Loc.T("回到上一个访问位置"), "arrow-left", Awaf.Core.Loc.T("导航"), EffectiveShortcut("back"), Awaf.Core.Loc.T("back 后退"), () => _ = GoBackAsync());
        Add("cmd-forward", Awaf.Core.Loc.T("前进"), Awaf.Core.Loc.T("前往下一个访问位置"), "arrow-right", Awaf.Core.Loc.T("导航"), EffectiveShortcut("forward"), Awaf.Core.Loc.T("forward 前进"), () => _ = GoForwardAsync());
        Add("cmd-up", Awaf.Core.Loc.T("上一级"), Awaf.Core.Loc.T("返回父文件夹"), "arrow-up", Awaf.Core.Loc.T("导航"), EffectiveShortcut("up"), Awaf.Core.Loc.T("up parent 上一级 父目录"), () => _ = NavigateUpAsync());
        Add("cmd-undo", CanUndo ? Awaf.Core.Loc.T("撤销：") + UndoLabel : Awaf.Core.Loc.T("撤销"), CanUndo ? Awaf.Core.Loc.T("撤销上一步文件操作") : Awaf.Core.Loc.T("没有可撤销的操作"), "undo", Awaf.Core.Loc.T("文件"), EffectiveShortcut("undo"), Awaf.Core.Loc.T("undo 撤销 上一步"), () => { if (CanUndo) _ = UndoAsync(); });
        Add("cmd-redo", CanRedo ? Awaf.Core.Loc.T("重做：") + RedoLabel : Awaf.Core.Loc.T("重做"), CanRedo ? Awaf.Core.Loc.T("重做上一步已撤销的文件操作") : Awaf.Core.Loc.T("没有可重做的操作"), "redo", Awaf.Core.Loc.T("文件"), EffectiveShortcut("redo"), Awaf.Core.Loc.T("redo 重做 已撤销"), () => { if (CanRedo) _ = RedoAsync(); });
        Add("cmd-history", Awaf.Core.Loc.T("操作历史"), Awaf.Core.Loc.T($"{_undoStack.Count} 项可撤销 · {_redoStack.Count} 项可重做 · 时间线"), "history", Awaf.Core.Loc.T("文件"), EffectiveShortcut("history"), Awaf.Core.Loc.T("history 操作历史 撤销 重做 记录 时间线"), OpenHistory);
        Add("cmd-agent-activity", Awaf.Core.Loc.T("AI 活动"), Awaf.Core.Loc.T("查看本机 AI 的搜索与文件操作统计（按 AI 区分）"), "sparkles", Awaf.Core.Loc.T("应用"), "", Awaf.Core.Loc.T("ai activity stats mcp 活动 统计 审计 调用 agent 记录"), OpenAgentActivity);
        Add("cmd-copy", Awaf.Core.Loc.T("复制所选项目"), Awaf.Core.Loc.T("复制到系统剪贴板"), "copy", Awaf.Core.Loc.T("文件"), EffectiveShortcut("copy"), Awaf.Core.Loc.T("copy 复制"), () => CopySelection(false));
        Add("cmd-cut", Awaf.Core.Loc.T("剪切所选项目"), Awaf.Core.Loc.T("移动到系统剪贴板"), "scissors", Awaf.Core.Loc.T("文件"), EffectiveShortcut("cut"), Awaf.Core.Loc.T("cut 剪切 移动"), () => CopySelection(true));
        Add("cmd-paste", Awaf.Core.Loc.T("粘贴"), Awaf.Core.Loc.T("从系统剪贴板粘贴到当前文件夹"), "clipboard", Awaf.Core.Loc.T("文件"), EffectiveShortcut("paste"), Awaf.Core.Loc.T("paste 粘贴"), () => _ = PasteAsync());
        Add("cmd-paste-shortcut", Awaf.Core.Loc.T("粘贴快捷方式"), Awaf.Core.Loc.T("为剪贴板中的项目在当前文件夹创建 Windows .lnk 快捷方式"), "link", Awaf.Core.Loc.T("文件"), "", Awaf.Core.Loc.T("paste shortcut lnk 粘贴 快捷方式 链接"), () => _ = PasteShortcutsHereAsync());
        Add("cmd-invert-selection", Awaf.Core.Loc.T("反向选择"), Awaf.Core.Loc.T("选中当前列表中尚未选中的项目"), "layers", Awaf.Core.Loc.T("文件"), EffectiveShortcut("invert-selection"), Awaf.Core.Loc.T("invert selection 反向选择 反选"), InvertSelection);
        Add("cmd-select-none", Awaf.Core.Loc.T("取消选择"), Awaf.Core.Loc.T("清除当前列表中的全部选择"), "close", Awaf.Core.Loc.T("文件"), "", Awaf.Core.Loc.T("select none clear 取消选择 清除选择"), SelectNone);
        Add("cmd-rename", Awaf.Core.Loc.T("重命名 / 批量重命名"), Awaf.Core.Loc.T("单个项目直接改名；多选时按 {name}_{n} 等模板批量重命名"), "pencil", Awaf.Core.Loc.T("文件"), EffectiveShortcut("rename"), Awaf.Core.Loc.T("rename batch 重命名 批量"), PromptRename);
        Add("cmd-delete", Awaf.Core.Loc.T("移到回收站"), Awaf.Core.Loc.T("把所选项目安全删除"), "trash", Awaf.Core.Loc.T("文件"), EffectiveShortcut("delete"), Awaf.Core.Loc.T("delete recycle 删除 回收站"), () => DeleteSelection(false));
        Add("cmd-open-recycle", Awaf.Core.Loc.T("打开回收站"), Awaf.Core.Loc.T("查看已删除项目并还原到原位置"), "trash", Awaf.Core.Loc.T("位置"), "", Awaf.Core.Loc.T("recycle bin trash 回收站 已删除 还原"), () => _ = NavigateAsync(Locations.Recycle));
        Add("cmd-recycle-restore", Awaf.Core.Loc.T("还原所选项目（回收站）"), Awaf.Core.Loc.T("把回收站中选中的项目还原到原位置"), "undo", Awaf.Core.Loc.T("回收站"), "", Awaf.Core.Loc.T("recycle restore 回收站 还原 恢复"), () => _ = RestoreSelectedRecycleAsync());
        Add("cmd-recycle-delete", Awaf.Core.Loc.T("永久删除所选项目（回收站）"), Awaf.Core.Loc.T("仅回收站视图可用；删除 $I/$R 记录且不可撤销"), "trash", Awaf.Core.Loc.T("回收站"), "", Awaf.Core.Loc.T("recycle delete permanent 回收站 永久删除"), () => { if (IsRecycleView) DeleteSelectedRecyclePermanently(); else Notify(Awaf.Core.Loc.T("请先打开回收站并选择要永久删除的项目。"), NoticeKind.Info); });
        Add("cmd-recycle-empty", Awaf.Core.Loc.T("清空回收站"), Awaf.Core.Loc.T("永久删除回收站中的所有项目（不可撤销）"), "trash", Awaf.Core.Loc.T("回收站"), "", Awaf.Core.Loc.T("empty recycle bin 清空 回收站 永久删除"), () => { if (IsRecycleView) EmptyRecycleBin(); else Notify(Awaf.Core.Loc.T("请先打开回收站，再执行清空回收站。"), NoticeKind.Info); });
        Add("cmd-properties", Awaf.Core.Loc.T("属性"), Awaf.Core.Loc.T("查看大小、时间、路径与 SHA-256"), "info", Awaf.Core.Loc.T("文件"), EffectiveShortcut("properties"), Awaf.Core.Loc.T("properties info 属性 信息"), ShowSelectedProperties);
        Add("cmd-compress-zip", Awaf.Core.Loc.T("压缩为 ZIP"), Awaf.Core.Loc.T("把所选文件 / 文件夹压缩为当前目录下的 ZIP（进度、取消、可撤销）"), "package", Awaf.Core.Loc.T("文件"), "", Awaf.Core.Loc.T("compress archive zip create 压缩 打包 归档 zip"), () => CompressSelected());
        Add("cmd-compress-tar", Awaf.Core.Loc.T("压缩为 TAR"), Awaf.Core.Loc.T("把所选文件 / 文件夹打包为当前目录下的 TAR（进度、取消、可撤销）"), "package", Awaf.Core.Loc.T("文件"), "", Awaf.Core.Loc.T("compress archive tar create 压缩 打包 归档 tar"), () => _ = CompressSelectedAsAsync(ArchiveFormat.Tar));
        Add("cmd-compress-tar-gz", Awaf.Core.Loc.T("压缩为 TAR.GZ"), Awaf.Core.Loc.T("把所选文件 / 文件夹压缩为当前目录下的 TAR.GZ / TGZ（进度、取消、可撤销）"), "package", Awaf.Core.Loc.T("文件"), "", Awaf.Core.Loc.T("compress archive tar.gz tgz gzip create 压缩 打包 归档 tar.gz tgz"), () => _ = CompressSelectedAsAsync(ArchiveFormat.TarGz));
        Add("cmd-extract-subfolder", Awaf.Core.Loc.T("解压到子文件夹"), Awaf.Core.Loc.T("将所选压缩包（ZIP / TAR / TAR.GZ / TGZ / GZ）解压到同目录子文件夹，可撤销"), "package", Awaf.Core.Loc.T("文件"), "", Awaf.Core.Loc.T("extract unzip tar gzip archive 解压 压缩包 子文件夹"), () => ExtractSelectedArchive(true));
        Add("cmd-extract-here", Awaf.Core.Loc.T("解压到当前文件夹"), Awaf.Core.Loc.T("将所选压缩包直接解压到所在文件夹（冲突文件自动重命名）"), "archive", Awaf.Core.Loc.T("文件"), "", Awaf.Core.Loc.T("extract unzip tar gzip archive 解压 压缩包 当前文件夹"), () => ExtractSelectedArchive(false));
        Add("cmd-copy-path", Awaf.Core.Loc.T("复制完整路径"), Awaf.Core.Loc.T("把所选项目的完整路径复制到剪贴板"), "link", Awaf.Core.Loc.T("文件"), "", Awaf.Core.Loc.T("copy path 路径"), () => { var s = SelectedEntries(); if (s.Count > 0) CopyPathToClipboard(s[0].Path); });
        Add("cmd-quicklook", Awaf.Core.Loc.T("快速预览"), Awaf.Core.Loc.T("用 Quick Look 预览所选项目"), "eye", Awaf.Core.Loc.T("视图"), EffectiveShortcut("quick-look"), Awaf.Core.Loc.T("quick look preview 预览 快速查看"), OpenQuickLook);
        Add("cmd-preview", Awaf.Core.Loc.T("切换预览窗格"), ShowPreview.Peek() ? Awaf.Core.Loc.T("当前：显示") : Awaf.Core.Loc.T("当前：隐藏"), "panels", Awaf.Core.Loc.T("视图"), "", Awaf.Core.Loc.T("preview pane 预览 窗格"), TogglePreview);
        Add("cmd-view-details", Awaf.Core.Loc.T("详细信息视图"), Awaf.Core.Loc.T("以表格显示文件名、时间、类型与大小"), "list", Awaf.Core.Loc.T("视图"), EffectiveShortcut("view-details"), Awaf.Core.Loc.T("details table 详细 列表 视图"), () => SetViewMode(Awaf.App.ViewMode.Details));
        Add("cmd-view-icons", Awaf.Core.Loc.T("图标视图"), Awaf.Core.Loc.T("以中等图标网格显示，图片文件展示缩略图"), "grid", Awaf.Core.Loc.T("视图"), EffectiveShortcut("view-icons"), Awaf.Core.Loc.T("icons grid 图标 网格 缩略图 视图"), () => SetViewMode(Awaf.App.ViewMode.Icons));
        Add("cmd-view-list", Awaf.Core.Loc.T("列表视图"), Awaf.Core.Loc.T("紧凑的多列名称列表，适合快速浏览大量项目"), "panels", Awaf.Core.Loc.T("视图"), EffectiveShortcut("view-list"), Awaf.Core.Loc.T("list compact columns 列表 紧凑 多列 视图"), () => SetViewMode(Awaf.App.ViewMode.List));
        Add("cmd-view-photos", Awaf.Core.Loc.T("照片视图"), Awaf.Core.Loc.T("大缩略图网格，以照片墙展示图片与文件夹"), "image", Awaf.Core.Loc.T("视图"), EffectiveShortcut("view-photos"), Awaf.Core.Loc.T("photos gallery thumbnails 照片 图片 画廊 缩略图 视图"), () => SetViewMode(Awaf.App.ViewMode.Photos));
        Add("cmd-view-columns", Awaf.Core.Loc.T("分栏视图"), Awaf.Core.Loc.T("以多列方式逐级展开子文件夹，像 Finder 一样浏览目录树"), "columns", Awaf.Core.Loc.T("视图"), EffectiveShortcut("view-columns"), Awaf.Core.Loc.T("columns miller finder panes 分栏 列 多列 逐级 视图"), () => SetViewMode(Awaf.App.ViewMode.Columns));
        Add("cmd-dual-pane", DualPaneEnabled.Peek() ? Awaf.Core.Loc.T("退出双窗格") : Awaf.Core.Loc.T("开启双窗格（左右分栏）"), DualPaneEnabled.Peek() ? Awaf.Core.Loc.T("当前：已开启 · 右侧窗格独立浏览") : Awaf.Core.Loc.T("左右并排显示两个文件窗格，可独立导航并跨窗格拖放"), "columns", Awaf.Core.Loc.T("视图"), EffectiveShortcut("dual-pane"), Awaf.Core.Loc.T("dual pane split view 双窗格 分栏 左右 并排 拆分"), ToggleDualPane);
        Add("cmd-dual-pane-switch", Awaf.Core.Loc.T("切换活动窗格"), DualPaneEnabled.Peek() ? (ActivePane.Peek() == PaneSide.Secondary ? Awaf.Core.Loc.T("当前：右侧窗格") : Awaf.Core.Loc.T("当前：左侧窗格")) : Awaf.Core.Loc.T("需先开启双窗格"), "panels", Awaf.Core.Loc.T("视图"), "", Awaf.Core.Loc.T("switch active pane dual split 双窗格 活动 窗格 切换 左右"), ToggleActivePane);
        Add("cmd-dual-pane-mirror", Awaf.Core.Loc.T("在另一窗格打开当前文件夹"), Awaf.Core.Loc.T("把当前活动窗格的真实文件夹同步到另一侧窗格"), "panels", Awaf.Core.Loc.T("视图"), "", Awaf.Core.Loc.T("dual pane mirror sync other 双窗格 同步 另一侧 打开"), MirrorActivePaneToOther);
        Add("cmd-sort-name", Awaf.Core.Loc.T("按名称排序"), Awaf.Core.Loc.T("切换名称升序/降序"), "sort", Awaf.Core.Loc.T("视图"), "", Awaf.Core.Loc.T("sort name 排序 名称"), () => SetSort(Awaf.Core.SortColumn.Name));
        Add("cmd-sort-modified", Awaf.Core.Loc.T("按修改时间排序"), Awaf.Core.Loc.T("切换修改时间升序/降序"), "clock", Awaf.Core.Loc.T("视图"), "", Awaf.Core.Loc.T("sort modified date time 排序 修改 时间"), () => SetSort(Awaf.Core.SortColumn.Modified));
        Add("cmd-sort-type", Awaf.Core.Loc.T("按类型排序"), Awaf.Core.Loc.T("切换类型升序/降序"), "layers", Awaf.Core.Loc.T("视图"), "", Awaf.Core.Loc.T("sort type kind 排序 类型"), () => SetSort(Awaf.Core.SortColumn.Type));
        Add("cmd-sort-size", Awaf.Core.Loc.T("按大小排序"), Awaf.Core.Loc.T("切换大小升序/降序"), "hard-drive", Awaf.Core.Loc.T("视图"), "", Awaf.Core.Loc.T("sort size 排序 大小"), () => SetSort(Awaf.Core.SortColumn.Size));
        Add("cmd-folders-first", Awaf.Core.Loc.T("文件夹优先"), FoldersFirst.Peek() ? Awaf.Core.Loc.T("当前：开启") : Awaf.Core.Loc.T("当前：关闭"), "folder", Awaf.Core.Loc.T("视图"), "", Awaf.Core.Loc.T("folders first 文件夹 优先"), ToggleFoldersFirst);
        Add("cmd-hidden", Awaf.Core.Loc.T("显示隐藏文件"), ShowHidden.Peek() ? Awaf.Core.Loc.T("当前：显示") : Awaf.Core.Loc.T("当前：隐藏"), "hidden", Awaf.Core.Loc.T("视图"), EffectiveShortcut("toggle-hidden"), Awaf.Core.Loc.T("hidden system files 隐藏 文件"), ToggleHidden);
        Add("cmd-extensions", Awaf.Core.Loc.T("显示文件扩展名"), ShowExtensions.Peek() ? Awaf.Core.Loc.T("当前：显示") : Awaf.Core.Loc.T("当前：隐藏"), "extensions", Awaf.Core.Loc.T("视图"), "", Awaf.Core.Loc.T("extension 扩展名 后缀"), ToggleShowExtensions);
        Add("cmd-pin", IsHome ? Awaf.Core.Loc.T("固定到收藏") : IsPinnedFavorite(ActiveTabModel.Location) ? Awaf.Core.Loc.T("从收藏取消固定") : Awaf.Core.Loc.T("固定当前文件夹到收藏"), Awaf.Core.Loc.T("把常用目录放进侧边栏"), "star", Awaf.Core.Loc.T("位置"), EffectiveShortcut("pin-folder"), Awaf.Core.Loc.T("pin favorite 收藏 固定"), TogglePinCurrentFolder);
        Add("cmd-terminal", Awaf.Core.Loc.T("在终端中打开"), IsHome ? Awaf.Core.Loc.T("需要先打开一个文件夹") : CurrentFolder, "terminal", Awaf.Core.Loc.T("工具"), "", Awaf.Core.Loc.T("terminal powershell 终端 命令行"), () => OpenInTerminal());
        Add("cmd-theme", IsLight.Peek() ? Awaf.Core.Loc.T("切换到深色主题") : Awaf.Core.Loc.T("切换到浅色主题"), Awaf.Core.Loc.T("在深海极光与晨雾白之间切换"), "theme", Awaf.Core.Loc.T("外观"), "", Awaf.Core.Loc.T("theme dark light 主题 深色 浅色"), ToggleTheme);
        Add("cmd-settings", Awaf.Core.Loc.T("设置"), Awaf.Core.Loc.T("外观、浏览、预览、更新与关于"), "settings", Awaf.Core.Loc.T("应用"), EffectiveShortcut("settings"), Awaf.Core.Loc.T("settings preferences 设置 偏好"), OpenSettings);
        Add("cmd-ai-integration", Awaf.Core.Loc.T("AI 集成与 MCP"), Awaf.Core.Loc.T("一键为 Claude Code、Codex CLI、Cursor、Gemini CLI 配置 Awaf 本地 MCP 与 Skill"), "command", Awaf.Core.Loc.T("应用"), "", Awaf.Core.Loc.T("ai mcp skill claude codex cursor gemini 集成 配置 设置"), () => { RefreshAgentIntegrations(); OpenSettings("ai"); });
        Add("cmd-check-update", Awaf.Core.Loc.T("检查更新"), Awaf.Core.Loc.T($"当前 v{CurrentVersionText} · 从 GitHub Releases 获取最新版本并校验 SHA-256"), "download", Awaf.Core.Loc.T("应用"), "", Awaf.Core.Loc.T("update upgrade github release 更新 升级 自动更新"), OpenUpdateDialog);
        Add("cmd-github-releases", Awaf.Core.Loc.T("打开发布页面（GitHub Releases）"), Awaf.Core.Loc.T("查看全部版本、便携版 / 安装版、更新日志与 SHA256SUMS"), "github", Awaf.Core.Loc.T("帮助"), "", Awaf.Core.Loc.T("github release download update 发布 下载 校验"), OpenGitHubReleases);
        Add("cmd-github-pages", Awaf.Core.Loc.T("打开项目主页（GitHub Pages）"), UpdateService.PagesUrl, "globe", Awaf.Core.Loc.T("帮助"), "", Awaf.Core.Loc.T("github pages homepage 主页 引导 下载 安装"), OpenGitHubPage);
        Add("cmd-github-repo", Awaf.Core.Loc.T("打开 GitHub 仓库"), UpdateService.RepositoryUrl, "github", Awaf.Core.Loc.T("帮助"), "", Awaf.Core.Loc.T("github source code issues 仓库 源码 反馈"), OpenGitHubRepository);
        Add("cmd-shortcuts", Awaf.Core.Loc.T("键盘快捷键"), Awaf.Core.Loc.T("查看完整快捷键列表"), "keyboard", Awaf.Core.Loc.T("帮助"), EffectiveShortcut("help"), Awaf.Core.Loc.T("keyboard shortcuts 快捷键 帮助"), OpenShortcutsDialog);
        Add("cmd-about", Awaf.Core.Loc.T("关于 Awaf"), Awaf.Core.Loc.T("版本信息与技术栈"), "orbit", Awaf.Core.Loc.T("帮助"), "", Awaf.Core.Loc.T("about version 关于 版本 信息"), OpenAboutDialog);

        string[] tokens = FileSorter.SplitFilter(query);
        if (tokens.Length == 0) return all;

        var ranked = new List<(PaletteItem Item, int Score, int Order)>();
        for (int i = 0; i < all.Count; i++)
        {
            var item = all[i];
            string haystack = $"{item.Title} {item.Subtitle} {item.Category} {item.Keywords} {item.Shortcut}";
            bool matches = true;
            for (int t = 0; t < tokens.Length; t++)
                if (haystack.IndexOf(tokens[t], StringComparison.OrdinalIgnoreCase) < 0) { matches = false; break; }
            if (!matches) continue;
            string titleAndKeys = $"{item.Title} {item.Keywords}";
            int score = titleAndKeys.StartsWith(tokens[0], StringComparison.OrdinalIgnoreCase) ? 0
                : item.Title.IndexOf(tokens[0], StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 2;
            ranked.Add((item, score, i));
        }
        ranked.Sort((a, b) => { int c = a.Score.CompareTo(b.Score); return c != 0 ? c : a.Order.CompareTo(b.Order); });
        return ranked.Select(r => r.Item).ToList();
    }
}
