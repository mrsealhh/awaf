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
        Add("place-home", "主页", "快速访问、最近位置与驱动器", "home", "位置", "", "home 主页 开始", () => _ = NavigateAsync(Locations.Home));
        foreach (string pinned in _pinnedFavorites)
        {
            string path = pinned;
            string name = PathUtil.GetDisplayName(path);
            Add("place-pin:" + path, name, path, ShellPlaces.IconKeyForPath(path), "位置 · 已固定", "", "pinned favorite 收藏 固定", () => _ = NavigateAsync(path));
        }
        foreach (var place in ShellPlaces.GetQuickPlaces())
        {
            string path = place.Path;
            Add("place:" + place.Id, place.Label, path, place.IconKey, "位置", "", place.Label + " " + place.Id + " quick access", () => _ = NavigateAsync(path));
        }
        int recentCount = 0;
        foreach (string recent in _recentLocations)
        {
            if (recentCount >= 5) break;
            if (!Directory.Exists(recent)) continue;
            string path = recent;
            if (string.Equals(path, PathUtil.HomeDirectory, StringComparison.OrdinalIgnoreCase) && _recentLocations.IndexOf(path) == 0)
                Add("place-user", "个人文件夹", path, "user", "位置", "", "home user profile 用户 主目录", () => _ = NavigateAsync(path));
            else
                Add("place-recent:" + path, PathUtil.GetDisplayName(path), path, ShellPlaces.IconKeyForPath(path), "最近访问", "", "recent 最近", () => _ = NavigateAsync(path));
            recentCount++;
        }
        int driveCount = 0;
        foreach (var drive in ShellPlaces.GetDrives())
        {
            if (driveCount++ >= 4) break;
            string path = drive.RootPath;
            Add("place-drive:" + path, drive.DisplayName, $"{(drive.Format.Length > 0 ? drive.Format + " · " : "")}{drive.CapacityText}", "drive", "驱动器", "", "drive disk 磁盘 驱动器 " + path, () => _ = NavigateAsync(path));
        }

        // Commands
        Add("cmd-new-tab", "新建标签页", "打开一个新的主页标签", "folder-plus", "操作", EffectiveShortcut("new-tab"), "new tab 新建 标签", () => _ = NewTabAsync());
        Add("cmd-tab-rename", "重命名当前标签页", "为当前标签页设置自定义名称；留空恢复自动标题", "extensions", "标签页", "", "tab rename 标签 重命名 自定义标题", () => PromptRenameTab(ActiveTab.Peek()));
        Add("cmd-tab-duplicate", "复制当前标签页", "在当前标签页旁创建一个相同位置的副本", "layers", "标签页", "", "tab duplicate clone copy 复制 标签页", () => _ = DuplicateTabAsync(ActiveTab.Peek()));
        Add("cmd-tab-pin", TogglePinTabLabel(), "固定或取消固定当前标签页", "pin", "标签页", "", "tab pin unpin 固定 取消固定 标签页", () => TogglePinTab(ActiveTab.Peek()));
        Add("cmd-tab-close-others", "关闭其他标签页", "只保留当前标签页", "close", "标签页", "", "tab close others 关闭 其他 标签页", () => _ = CloseOtherTabsAsync(ActiveTab.Peek()));
        Add("cmd-new-folder", "新建文件夹", "在当前文件夹中创建文件夹", "folder-plus", "文件", EffectiveShortcut("new-folder"), "new folder mkdir 新建 文件夹", PromptNewFolder);
        Add("cmd-new-file", "新建文件", "创建空白文本文件", "file-plus", "文件", "", "new file touch 新建 文件", PromptNewFile);
        Add("cmd-search", "搜索当前文件夹", "输入关键字筛选，按 Enter 递归搜索子文件夹", "search", "导航", EffectiveShortcut("focus-search"), "search find 搜索 查找", FocusSearch);
        Add("cmd-quick-search", "快速搜索", "跨固定磁盘全局搜索文件名，支持 type:/ext:/size:/modified: 智能筛选与持久化索引", "search", "导航", EffectiveShortcut("quick-search"), "quick search global everything 快速搜索 全局搜索 全盘搜索 查找 搜索", OpenQuickSearch);
        Add("cmd-address", "编辑地址栏", "输入路径、环境变量或 ~ 快速跳转", "link", "导航", EffectiveShortcut("address"), "address path go 地址 路径 跳转", BeginEditAddress);
        Add("cmd-refresh", "刷新", "重新读取当前文件夹", "refresh", "导航", EffectiveShortcut("refresh"), "refresh reload 刷新", () => _ = RefreshAsync());
        Add("cmd-back", "后退", "回到上一个访问位置", "arrow-left", "导航", EffectiveShortcut("back"), "back 后退", () => _ = GoBackAsync());
        Add("cmd-forward", "前进", "前往下一个访问位置", "arrow-right", "导航", EffectiveShortcut("forward"), "forward 前进", () => _ = GoForwardAsync());
        Add("cmd-up", "上一级", "返回父文件夹", "arrow-up", "导航", EffectiveShortcut("up"), "up parent 上一级 父目录", () => _ = NavigateUpAsync());
        Add("cmd-undo", CanUndo ? "撤销：" + UndoLabel : "撤销", CanUndo ? "撤销上一步文件操作" : "没有可撤销的操作", "undo", "文件", EffectiveShortcut("undo"), "undo 撤销 上一步", () => { if (CanUndo) _ = UndoAsync(); });
        Add("cmd-redo", CanRedo ? "重做：" + RedoLabel : "重做", CanRedo ? "重做上一步已撤销的文件操作" : "没有可重做的操作", "redo", "文件", EffectiveShortcut("redo"), "redo 重做 已撤销", () => { if (CanRedo) _ = RedoAsync(); });
        Add("cmd-history", "操作历史", $"{_undoStack.Count} 项可撤销 · {_redoStack.Count} 项可重做 · 时间线", "history", "文件", EffectiveShortcut("history"), "history 操作历史 撤销 重做 记录 时间线", OpenHistory);
        Add("cmd-agent-activity", "AI 活动", "查看本机 AI 的搜索与文件操作统计（按 AI 区分）", "sparkles", "应用", "", "ai activity stats mcp 活动 统计 审计 调用 agent 记录", OpenAgentActivity);
        Add("cmd-copy", "复制所选项目", "复制到系统剪贴板", "copy", "文件", EffectiveShortcut("copy"), "copy 复制", () => CopySelection(false));
        Add("cmd-cut", "剪切所选项目", "移动到系统剪贴板", "scissors", "文件", EffectiveShortcut("cut"), "cut 剪切 移动", () => CopySelection(true));
        Add("cmd-paste", "粘贴", "从系统剪贴板粘贴到当前文件夹", "clipboard", "文件", EffectiveShortcut("paste"), "paste 粘贴", () => _ = PasteAsync());
        Add("cmd-paste-shortcut", "粘贴快捷方式", "为剪贴板中的项目在当前文件夹创建 Windows .lnk 快捷方式", "link", "文件", "", "paste shortcut lnk 粘贴 快捷方式 链接", () => _ = PasteShortcutsHereAsync());
        Add("cmd-invert-selection", "反向选择", "选中当前列表中尚未选中的项目", "layers", "文件", EffectiveShortcut("invert-selection"), "invert selection 反向选择 反选", InvertSelection);
        Add("cmd-select-none", "取消选择", "清除当前列表中的全部选择", "close", "文件", "", "select none clear 取消选择 清除选择", SelectNone);
        Add("cmd-rename", "重命名 / 批量重命名", "单个项目直接改名；多选时按 {name}_{n} 等模板批量重命名", "pencil", "文件", EffectiveShortcut("rename"), "rename batch 重命名 批量", PromptRename);
        Add("cmd-delete", "移到回收站", "把所选项目安全删除", "trash", "文件", EffectiveShortcut("delete"), "delete recycle 删除 回收站", () => DeleteSelection(false));
        Add("cmd-open-recycle", "打开回收站", "查看已删除项目并还原到原位置", "trash", "位置", "", "recycle bin trash 回收站 已删除 还原", () => _ = NavigateAsync(Locations.Recycle));
        Add("cmd-recycle-restore", "还原所选项目（回收站）", "把回收站中选中的项目还原到原位置", "undo", "回收站", "", "recycle restore 回收站 还原 恢复", () => _ = RestoreSelectedRecycleAsync());
        Add("cmd-recycle-delete", "永久删除所选项目（回收站）", "仅回收站视图可用；删除 $I/$R 记录且不可撤销", "trash", "回收站", "", "recycle delete permanent 回收站 永久删除", () => { if (IsRecycleView) DeleteSelectedRecyclePermanently(); else Notify("请先打开回收站并选择要永久删除的项目。", NoticeKind.Info); });
        Add("cmd-recycle-empty", "清空回收站", "永久删除回收站中的所有项目（不可撤销）", "trash", "回收站", "", "empty recycle bin 清空 回收站 永久删除", () => { if (IsRecycleView) EmptyRecycleBin(); else Notify("请先打开回收站，再执行清空回收站。", NoticeKind.Info); });
        Add("cmd-properties", "属性", "查看大小、时间、路径与 SHA-256", "info", "文件", EffectiveShortcut("properties"), "properties info 属性 信息", ShowSelectedProperties);
        Add("cmd-compress-zip", "压缩为 ZIP", "把所选文件 / 文件夹压缩为当前目录下的 ZIP（进度、取消、可撤销）", "package", "文件", "", "compress archive zip create 压缩 打包 归档 zip", () => CompressSelected());
        Add("cmd-compress-tar", "压缩为 TAR", "把所选文件 / 文件夹打包为当前目录下的 TAR（进度、取消、可撤销）", "package", "文件", "", "compress archive tar create 压缩 打包 归档 tar", () => _ = CompressSelectedAsAsync(ArchiveFormat.Tar));
        Add("cmd-compress-tar-gz", "压缩为 TAR.GZ", "把所选文件 / 文件夹压缩为当前目录下的 TAR.GZ / TGZ（进度、取消、可撤销）", "package", "文件", "", "compress archive tar.gz tgz gzip create 压缩 打包 归档 tar.gz tgz", () => _ = CompressSelectedAsAsync(ArchiveFormat.TarGz));
        Add("cmd-extract-subfolder", "解压到子文件夹", "将所选压缩包（ZIP / TAR / TAR.GZ / TGZ / GZ）解压到同目录子文件夹，可撤销", "package", "文件", "", "extract unzip tar gzip archive 解压 压缩包 子文件夹", () => ExtractSelectedArchive(true));
        Add("cmd-extract-here", "解压到当前文件夹", "将所选压缩包直接解压到所在文件夹（冲突文件自动重命名）", "archive", "文件", "", "extract unzip tar gzip archive 解压 压缩包 当前文件夹", () => ExtractSelectedArchive(false));
        Add("cmd-copy-path", "复制完整路径", "把所选项目的完整路径复制到剪贴板", "link", "文件", "", "copy path 路径", () => { var s = SelectedEntries(); if (s.Count > 0) CopyPathToClipboard(s[0].Path); });
        Add("cmd-quicklook", "快速预览", "用 Quick Look 预览所选项目", "eye", "视图", EffectiveShortcut("quick-look"), "quick look preview 预览 快速查看", OpenQuickLook);
        Add("cmd-preview", "切换预览窗格", ShowPreview.Peek() ? "当前：显示" : "当前：隐藏", "panels", "视图", "", "preview pane 预览 窗格", TogglePreview);
        Add("cmd-view-details", "详细信息视图", "以表格显示文件名、时间、类型与大小", "list", "视图", EffectiveShortcut("view-details"), "details table 详细 列表 视图", () => SetViewMode(Awaf.App.ViewMode.Details));
        Add("cmd-view-icons", "图标视图", "以中等图标网格显示，图片文件展示缩略图", "grid", "视图", EffectiveShortcut("view-icons"), "icons grid 图标 网格 缩略图 视图", () => SetViewMode(Awaf.App.ViewMode.Icons));
        Add("cmd-view-list", "列表视图", "紧凑的多列名称列表，适合快速浏览大量项目", "panels", "视图", EffectiveShortcut("view-list"), "list compact columns 列表 紧凑 多列 视图", () => SetViewMode(Awaf.App.ViewMode.List));
        Add("cmd-view-photos", "照片视图", "大缩略图网格，以照片墙展示图片与文件夹", "image", "视图", EffectiveShortcut("view-photos"), "photos gallery thumbnails 照片 图片 画廊 缩略图 视图", () => SetViewMode(Awaf.App.ViewMode.Photos));
        Add("cmd-view-columns", "分栏视图", "以多列方式逐级展开子文件夹，像 Finder 一样浏览目录树", "columns", "视图", EffectiveShortcut("view-columns"), "columns miller finder panes 分栏 列 多列 逐级 视图", () => SetViewMode(Awaf.App.ViewMode.Columns));
        Add("cmd-dual-pane", DualPaneEnabled.Peek() ? "退出双窗格" : "开启双窗格（左右分栏）", DualPaneEnabled.Peek() ? "当前：已开启 · 右侧窗格独立浏览" : "左右并排显示两个文件窗格，可独立导航并跨窗格拖放", "columns", "视图", EffectiveShortcut("dual-pane"), "dual pane split view 双窗格 分栏 左右 并排 拆分", ToggleDualPane);
        Add("cmd-dual-pane-switch", "切换活动窗格", DualPaneEnabled.Peek() ? (ActivePane.Peek() == PaneSide.Secondary ? "当前：右侧窗格" : "当前：左侧窗格") : "需先开启双窗格", "panels", "视图", "", "switch active pane dual split 双窗格 活动 窗格 切换 左右", ToggleActivePane);
        Add("cmd-dual-pane-mirror", "在另一窗格打开当前文件夹", "把当前活动窗格的真实文件夹同步到另一侧窗格", "panels", "视图", "", "dual pane mirror sync other 双窗格 同步 另一侧 打开", MirrorActivePaneToOther);
        Add("cmd-sort-name", "按名称排序", "切换名称升序/降序", "sort", "视图", "", "sort name 排序 名称", () => SetSort(Awaf.Core.SortColumn.Name));
        Add("cmd-sort-modified", "按修改时间排序", "切换修改时间升序/降序", "clock", "视图", "", "sort modified date time 排序 修改 时间", () => SetSort(Awaf.Core.SortColumn.Modified));
        Add("cmd-sort-type", "按类型排序", "切换类型升序/降序", "layers", "视图", "", "sort type kind 排序 类型", () => SetSort(Awaf.Core.SortColumn.Type));
        Add("cmd-sort-size", "按大小排序", "切换大小升序/降序", "hard-drive", "视图", "", "sort size 排序 大小", () => SetSort(Awaf.Core.SortColumn.Size));
        Add("cmd-folders-first", "文件夹优先", FoldersFirst.Peek() ? "当前：开启" : "当前：关闭", "folder", "视图", "", "folders first 文件夹 优先", ToggleFoldersFirst);
        Add("cmd-hidden", "显示隐藏文件", ShowHidden.Peek() ? "当前：显示" : "当前：隐藏", "hidden", "视图", EffectiveShortcut("toggle-hidden"), "hidden system files 隐藏 文件", ToggleHidden);
        Add("cmd-extensions", "显示文件扩展名", ShowExtensions.Peek() ? "当前：显示" : "当前：隐藏", "extensions", "视图", "", "extension 扩展名 后缀", ToggleShowExtensions);
        Add("cmd-pin", IsHome ? "固定到收藏" : IsPinnedFavorite(ActiveTabModel.Location) ? "从收藏取消固定" : "固定当前文件夹到收藏", "把常用目录放进侧边栏", "star", "位置", EffectiveShortcut("pin-folder"), "pin favorite 收藏 固定", TogglePinCurrentFolder);
        Add("cmd-terminal", "在终端中打开", IsHome ? "需要先打开一个文件夹" : CurrentFolder, "terminal", "工具", "", "terminal powershell 终端 命令行", () => OpenInTerminal());
        Add("cmd-theme", IsLight.Peek() ? "切换到深色主题" : "切换到浅色主题", "在深海极光与晨雾白之间切换", "theme", "外观", "", "theme dark light 主题 深色 浅色", ToggleTheme);
        Add("cmd-settings", "设置", "外观、浏览、预览、更新与关于", "settings", "应用", EffectiveShortcut("settings"), "settings preferences 设置 偏好", OpenSettings);
        Add("cmd-ai-integration", "AI 集成与 MCP", "一键为 Claude Code、Codex CLI、Cursor、Gemini CLI 配置 Awaf 本地 MCP 与 Skill", "command", "应用", "", "ai mcp skill claude codex cursor gemini 集成 配置 设置", () => { RefreshAgentIntegrations(); OpenSettings("ai"); });
        Add("cmd-check-update", "检查更新", $"当前 v{CurrentVersionText} · 从 GitHub Releases 获取最新版本并校验 SHA-256", "download", "应用", "", "update upgrade github release 更新 升级 自动更新", OpenUpdateDialog);
        Add("cmd-github-releases", "打开发布页面（GitHub Releases）", "查看全部版本、便携版 / 安装版、更新日志与 SHA256SUMS", "github", "帮助", "", "github release download update 发布 下载 校验", OpenGitHubReleases);
        Add("cmd-github-pages", "打开项目主页（GitHub Pages）", UpdateService.PagesUrl, "globe", "帮助", "", "github pages homepage 主页 引导 下载 安装", OpenGitHubPage);
        Add("cmd-github-repo", "打开 GitHub 仓库", UpdateService.RepositoryUrl, "github", "帮助", "", "github source code issues 仓库 源码 反馈", OpenGitHubRepository);
        Add("cmd-shortcuts", "键盘快捷键", "查看完整快捷键列表", "keyboard", "帮助", EffectiveShortcut("help"), "keyboard shortcuts 快捷键 帮助", OpenShortcutsDialog);
        Add("cmd-about", "关于 Awaf", "版本信息与技术栈", "orbit", "帮助", "", "about version 关于 版本 信息", OpenAboutDialog);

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
