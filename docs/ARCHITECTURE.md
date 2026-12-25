# Awaf 架构说明

本文说明 Awaf 的分层、状态流、线程模型、关键流程与扩展点。对应代码版本 v0.20.0；目录与文件在仓库根目录
`src/Awaf.Core`、`src/Awaf.App`、`tools/Awaf.Preview`、`tests/Awaf.Tests`。

## 1. 分层与依赖方向

```text
Awaf.App (WinExe, net10.0-windows) ──► Awaf.Core (net10.0)
   │
   ├─ AwAUI.UI / CSS / Graphics / Text / Render / Win32 / RHI.D3D11 / Themes.Fluent / Icons.Lucide   (NuGet 0.3.16)

Awaf.Preview (Exe) ──► Awaf.App ──► AwAUI.Headless + SoftwareRenderBackend
Awaf.Tests   (xUnit) ─► Awaf.Core + Awaf.App + AwAUI.Headless + SoftwareRenderBackend
```

- **Awaf.Core 不引用任何 UI 程序集**：文件分类、排序、目录枚举、搜索、预览读取、文件操作、设置持久化均可用
  纯 .NET 测试覆盖，也为未来跨平台或 CLI 复用留出空间。
- **Awaf.App 只做组合与呈现**：AwAUI 组件树、样式表、Store（响应式状态 + 命令编排）、窗口与生命周期。
- **Awaf.Preview / Awaf.Tests 复用同一套 App**：不是 Mock 页面，渲染和交互测试运行的是真实 `AwafApp` 与 `AwafStore`。

## 2. Core 模块

| 文件 | 职责 | 关键不变量 |
| --- | --- | --- |
| `FileClassifier.cs` | 扩展名 → `FileKind`；中文类型名；显示名（可隐藏扩展名） | 文件夹恒为 `Folder`；快捷方式始终显示扩展名；可缩略图格式白名单与内嵌图片解码能力一致 |
| `FileSorter.cs` | 筛选、文件夹优先、按名称 / 修改时间 / 类型 / 大小排序、升降序 | 名称使用自然排序；文件夹优先在升降序下都保持文件夹在前 |
| `DirectoryLister.cs` | 枚举一个目录并构造不可变 `DirectoryListing` | 不跟随重解析点；`IgnoreInaccessible=true`；错误转为中文友好消息而不抛出 |
| `FileSearchService.cs` | 以 BFS 递归搜索文件名，多关键字 AND，评分排序，限制结果与目录数 | 不进入重解析点目录；跳过隐藏/系统项（除非 ShowHidden）；可取消 |
| `FileOperationService.cs` | 新建文件夹/文件、重命名（含仅大小写变化）、批量重命名、复制、移动、回收站、永久删除、进度与取消 | 复制冲突用 `- Copy`；移动/重命名冲突用 `(2)`；复制/移动禁止进入自身子树；跨卷移动回退为复制后删除，复制阶段出错不删除源；批量重命名先整体校验（模板变量 / 非法名称 / 批次重复 / 与未选中项冲突），再两阶段改名（源→临时→目标），任一步失败回滚 |
| `MarkdownRenderer.cs` | Markdown 块 / 行内解析：标题、段落、引用、列表、任务项、表格、分隔线、围栏代码块、链接 / 转义 | 纯函数无正则回溯；原始 HTML 仅作为纯文本；未闭合围栏保留至结尾；畸形/不平衡标记保持字面量；不抛异常 |
| `SyntaxHighlighter.cs` | 16 类语言检测（扩展名 / 围栏提示）与行级分词；返回 `HighlightedLine` + `CodeToken` | 逐字符保持原文（拼接 token 等于原行）；多行块注释 / `<!-- -->` / Python 三引号跨行状态；未知语言回退 Plain；不抛异常 |
| `ArchiveService.cs` | 安全 ZIP 解压：Zip Slip 防护、条目 / 总字节上限、冲突策略（Rename / Overwrite / Skip）、`.part` 原子写入、进度 / 取消 | 仅接受落到目标目录内的条目；20k 条目 / 4 GB 默认上限；取消与失败清理临时文件并保留已完成文件；不依赖第三方库 |
| `MediaMetadata.cs` | 有界解析 WAV / MP3 / FLAC / MP4(M4A/M4V/MOV)：时长 / 分辨率 / 编解码 / 码率 / 采样率 / 声道 / 标题艺术家专辑年份 | 仅读头与上限 4 MB 的 `moov`；IO/解析异常吞掉返回 null；不读媒体正文；`PreviewKind.Media` 承载 |
| `PreviewService.cs` | 有界预览：图片字节 + 尺寸、文本解码与截断、文件夹子项计数、ZIP 条目 / 字节统计 / 条目列表、媒体元数据、不可预览说明 | 文本最多 96 KB、图片最多 32 MB；ZIP 仅只读摘要，最多列出前 24 项，>1 GB 或损坏时给出说明；二进制判定；UTF-8/UTF-16/拉丁回退；不抛出 IO 异常 |
| `PathUtil.cs` | 路径规范化（引号、环境变量、`~`、相对路径、正反斜杠）、面包屑拆分、后代判断、唯一命名 | `C:\Data` 与 `C:\Database` 不误判为后代；根目录末字符保留 |
| `ShellPlaces.cs` | 已知文件夹（含 `SHGetKnownFolderPath` 读取下载目录）、驱动器与容量、快速访问合并 | 驱动器枚举失败不影响其余盘；容量读取异常降级为 0；快速访问按 Windows 固定顺序在前、按规范化路径去重、已知文件夹保留原 ID / 图标 |
| `ShellPlaces.QuickAccess.cs` | 读取资源管理器快速访问固定项（文件夹 + 文件）；60 秒内存缓存 | 通过 `SHParseDisplayName` / `SHBindToObject` / `IShellFolder` / `IEnumIDList` 虚表函数指针原生遍历（无运行时 COM Interop，兼容 NativeAOT）；过滤 `::{GUID}` 虚拟项与相对路径；失败静默回退空列表 |
| `NavigationHistory.cs` | 每个标签页独立的前进/后退栈 | 新导航丢弃前进项；重复导航到当前位置不产生重复项 |
| `UpdateService.cs` | GitHub Releases 解析、SemVer 比较、SHA-256 提取与 HTTPS 流式下载、外链白名单 | 只接受稳定版；仅 `github.com` / `mrsealhh.github.io` HTTPS；资产 ≤160 MB；无摘要或摘要不匹配即删除下载文件并拒绝更新；下载用 `.part` 临时文件 |
| `UpdateInstaller.cs` | 更新助手（`--apply-update <pid> <target>`）、替换 `/` 备份 / 恢复 | 仅替换名为 `Awaf.exe` 且不在 `bin\Debug` / `bin\Release` 下的程序；先备份 → 带重试移动 → SHA-256 复验；新进程 2.5 秒内非零退出或启动失败则恢复备份并重启旧版；日志写 `%LocalAppData%\Awaf\update.log` |
| `AwafSettings.cs` | 设置 POCO（含 `FolderViewPreference` / `FolderViews`）、`System.Text.Json` 源生成上下文、原子写入 | 损坏 JSON 回退默认值；列表数量归一化；临时文件写完后 `File.Move(overwrite)`；含 `AutoCheckUpdates` 与 `SkippedUpdateVersion`；文件夹视图键规范化 / 大小写不敏感 / 上限 128 条，`Clone()` 深拷贝 |

## 3. App 与组件树

```text
AwafApp (Provide store; root focus; keydown)
├─ bg-layer (glow-a/b/c, grid)
├─ app-content
│  ├─ TitleBarView          品牌 / 后退 / 前进 / 上级 / 刷新 / 搜索框 / 命令入口 / 主题 / 设置 / 窗口按钮
│  ├─ workspace
│  │  ├─ SidebarView        主页、收藏九宫格、已固定、驱动器容量、垂直标签页、设置入口
│  │  └─ MainAreaView
│  │     ├─ PathBarView     （仅文件夹）面包屑或地址输入 + 新建/剪切/复制/粘贴/重命名/删除/排序/视图/预览
│  │     ├─ HomeView        （主页）或 content-split [FileAreaView, PreviewPaneView]
│  │     │  ├─ FileAreaView   状态 / 搜索横幅 / 表头或图标头 / 行或卡片 / 加载更多
│  │     │  └─ PreviewPaneView
│  │     └─ StatusBarView   项数 / 筛选 / 选择统计、剪贴板或撤销、后台任务、快捷键提示
│  └─ resize-edge × 8
└─ Portal 浮层（ZOrder）：右键菜单、设置抽屉、对话框、Quick Look、命令面板、Toast
```

**组件粒度与重绘范围**

- 根组件只读取结构性状态（浮层开关、通知、主题）来拼装 Portal；文件列表状态变化只重建 `FileAreaView`，
  选择变化只重建行、预览与状态栏；`TitleBarView` 只在标签、主题、筛选文本变化时重建。
- 列表行 / 图标卡片以路径设置 `Key`，筛选或重排时优先复用；行显式 `flex-shrink: 0`，滚动容器负责溢出滚动。
- 当前版本分页渲染 400 项（`VisibleLimit`），避免一次性构建巨大节点树；虚拟滚动列入 v0.3.0。
- 首页主视觉（`HomeView.HeroVisual`）：`.hero-visual` 绝对定位在右侧 310 px 区域，依次为 `.hero-glow` 径向柔光、`OrbitArt`
  DrawingSurface（仅 3 条细椭圆轨道 + 2 个光点 + 2 颗四角星，按 `store.IsLight` 切换深 / 浅配色）、真实内嵌图标
  `AppIcon.Source`（148 px，圆角 36）与两枚玻璃胶囊（实时同步状态、Markdown / 语法高亮）。不再绘制旧的手工文件夹色块。
- 更新相关 UI：`TitleBarView` 在 `Update.Phase` 为 `Available` / `Ready` 时显示更新按钮；`HomeView` 底部有 GitHub 引导条带；
  `SettingsOverlay` 有“软件更新与 GitHub”区块；`About` 与 `UpdateDialogView` 提供检查更新、打开发布页 / 仓库 / 主页按钮。

## 4. 主题与 CSS

- `AppStyles.Css` 是一张全局样式表；`.app` 与 `.app-scope` 共享全部颜色/圆角/阴影 token。
- `ThemeRuntime.RootClass(store)` 生成 `app theme-dark|light accent-aurora|azure|violet|ember motion|reduce-motion`；
  Portal 内容位于独立覆盖层、不在 `.app` 子树中，因此每个浮层根节点带 `app-scope` + 对应主题/强调色 class。
- 四种强调色各自定义 `--accent`、`--accent-2`、`--accent-soft`、`--accent-border`、`--accent-shadow`、`--row-selected`、
  `--glow-a/b/c`；浅色主题有单独的低饱和度 accent 与深色文字版本。
- 图标色块使用 `.tone-*`（teal / sky / azure / blue / mint / amber / violet / rose / orange / coral / slate / indigo / cyan / pink）。
- 玻璃面板使用半透明 `--panel` + `backdrop-filter: blur(...) saturate(...)`（AwAUI 0.2.19+ 支持）。
- 无边框持久化输入框（搜索、地址、命令面板）显式覆盖 Fluent 默认 focus 外观，避免蓝色矩形描边破坏自绘容器。

## 5. 线程模型与生命周期（重要）

AwAUI 的 `State<T>` 在**构造时**捕获当前线程调度器（`Reactive.CurrentThreadDispatcher ?? Reactive.DefaultDispatcher`），
写入时若调度器不匹配则 `Post` 到 UI 线程。Awaf 的处理顺序：

1. `new AwafStore(persist, restoreSession, initialLocation, autoLoad: true)` 在 UI 线程、宿主挂载前创建；
   此时只读取设置并建立标签页，**不启动加载**。
2. `SingleViewApplicationLifetime.Attach` / 桌面窗口创建宿主，`AwafApp.OnMount` 调用 `store.RegisterHost(Root)`：
   - 把 `Reactive.CurrentThreadDispatcher` 与 `Reactive.DefaultDispatcher` 指向当前宿主的 `UIHost.Dispatcher`；
   - 之后后台线程写入 Store 状态都会封送到该宿主线程。
3. `OnMount` 随即调用 `store.Start()`，才真正开始初始标签路径的加载。
4. **后台 await 后显式切回 UI 调度器（v0.2.1 修复）**：AwAUI 桌面宿主不安装 `SynchronizationContext`，
   `await Task.Run(...).ConfigureAwait(true)` 之后代码会在线程池继续执行；此时写 `State<T>` 只是 `Post` 到 UI
   调度器，立即读 `Peek()` 仍是旧值。`AwafStore.UiThread.cs` 提供自定义 awaitable `SwitchToUiThread()` 与
   `RunOnUiAsync` / `AwaitOnUiAsync`（兼容无宿主的纯 Store 测试）：目录枚举、预览、Quick Look、搜索、缩略图、
   哈希与全部文件操作在后台任务完成后先回到宿主 Dispatcher，再读写响应式状态、启动后续流程。
   典型修复场景：首屏自动选中文件夹时，`Listing.Value` 与 `_selected` 已同步可见，`RefreshPreviewForSelection()`
   不会再把选择过滤为空而永久停在“正在准备预览…”。
5. 每个异步域带单调递增的 generation（`_navGeneration`、`_previewGeneration`、`_quickGeneration`、`_searchGeneration`、
   `_updateGeneration`），结果回来时若代际已过期直接丢弃。更新检查 / 下载同样在 await 后 `SwitchToUiThread()`，
   再提交 `Update` 快照；下载进度通过 `IProgress<UpdateDownloadProgress>` 封送到响应式状态。
6. 关闭时 `ClosingRequested` 持久化设置；`OnExit` 取消所有 CTS（含更新下载）、释放监听、HTTP 客户端与缓存。
   更新助手模式在 `Program.Main` 最前分流，不初始化 UI 宿主。

> 无头测试中 `SingleViewApplicationLifetime` 释放后不会自动清空线程局部调度器；`HeadlessApp` 在每次会话前后清空
> `Reactive.CurrentThreadDispatcher` / `DefaultDispatcher`，确保每个测试的 Store 都绑定到新的 Headless 宿主。

## 6. 导航与列表状态

`NavigateAsync(location, addToHistory, forceReload, selectPath, notifyOnError)`：

1. 规范化路径；如果是文件则记下 `selectPath` 并跳到父目录；不存在则通知并返回。
2. 同一位置且未强制刷新时保持现状；否则把位置压入当前标签页 `NavigationHistory`。
3. `ResetTransientForNavigation()`：取消搜索、清空筛选与搜索框、退出地址编辑、关闭右键菜单与 Quick Look、
   清空选择与缩略图缓存（不改剪贴板）。
4. `LoadLocationAsync`：取消上一次加载，`Listing = Loading`；`Task.Run(DirectoryLister.List)`；返回时校验代际。
5. 成功后写入 `ListingState`，调用 `UpdateWatcher(result.Path)` 开始监听当前文件夹，更新最近位置，选择 `selectPath`
   或第一项，触发预览加载，持久化，请求焦点回到根。加载开始前会先停止旧监听。
6. 主页由 `LoadActiveTabAsync` 单独处理：不枚举磁盘，停止监听，清空列表与预览。

`RecomputeListingEntries()` 在筛选 / 排序变化时只对 `ListingState.AllEntries` 重新排序过滤，不重新访问磁盘；
若选择项被过滤掉则触发预览 / Quick Look 更新。

## 7. 预览与 Quick Look

- 预览窗格与 Quick Look 各自持有 `PreviewTargetState(Data, Loading, Path)` 与独立 CTS/代际。
- 单选变化触发 `RefreshPreviewForSelection()`：多选、未显示预览或主页时清空；单选时后台 `PreviewService.Load`。
- 图片字节在 `AwafStore.PreviewImage(data)` 中按路径缓存为 `ImageSource`（最多 24 项），避免每次 Build 重新解码。
- Quick Look 打开时独立加载；`QuickLookStep(±1)` 先改变选择（同步刷新预览与状态栏），再加载 Quick Look 目标。
- 图标视图缩略图：在 Build 中调用 `ThumbnailFor(entry)`；仅对受支持图片、大小 ≤ 16 MB 异步读取字节并触发
  `ThumbnailVersion`，字节在 UI 线程构建为 `ImageSource` 缓存。

## 7.1 富 Markdown 与语法高亮预览（v0.3.0）

- `PreviewUi.BuildTextHero` 按文件类型分流：Markdown 扩展名 → `BuildMarkdownCard`；`SyntaxHighlighter.DetectLanguage(path)` 非
  Plain → `BuildCodeCard`；其余保持纯文本卡片。预览窗格与 Quick Look 共用 `DataContent`，因此自动共享两种呈现。
- `BuildMarkdownCard` 在 UI 构建阶段同步解析（96 KB 上限内的纯 CPU 解析，微秒级）`MarkdownDocument.Parse(text)`，最多渲染
  24 块（窗格）/ 360 块（Quick Look），每个代码块内最多 32 / 160 行；超出或源文件被截断时追加 `preview-text-fade` 提示。
- 行内样式使用 AwAUI 的 `Span`（而不是 `Text`）作为 inline 节点，配合 `.md-run { display:inline; white-space:pre-wrap }`
  保留空格、中文与混合粗体 / 斜体 / 行内代码的连续排版；`Text` 节点会把空白 token 折叠并破坏行内流，因此代码 token
  同样使用 `Span`（`.tok`）。
- 代码行结构：`code-line`（flex）→ `code-ln` 行号 + `code-src`（`Div`）内若干带 `tok-*` class 的 `Span`。`.preview-data.is-large`
  下 `code-src` 使用 `pre-wrap` 自动换行并放大字号；窗格保持 `pre` 单行裁剪，超长内容引导至 Quick Look。
- 合法语言提示映射到 `CodeLanguage`（未知 / `mermaid` 等回退 Plain）；高亮 token 配色由主题变量 `--tok-*` 控制，
  `.app.theme-light` 单独覆盖。

## 8. 文件操作、任务与撤销

- `FileOperationService` 返回 `FileOperationResult(Items, Errors)`；复制用两阶段计划（先收集全部工作项与总字节数，
  再执行）以驱动进度条。进度以 `IProgress<FileOperationProgress>` 节流（80ms 或每 24 项）。
- `AwafStore` 为每次粘贴 / 删除创建 `TaskState`，状态栏显示第一个活动任务、进度条与取消按钮。
- 撤销栈 `List<UndoEntry>`（最多 24 项）保存标签与异步撤销闭包：
  - 新建 / 复制 → 永久删除创建的顶层目标；
  - 重命名 → 把新路径改回旧名；
  - 批量重命名 → 逐个把目标改回各自的原名，部分失败时汇总错误；
  - 移动 → 把每个目标移动回原父目录；
  - 回收站删除不可撤销（与系统行为一致）；永久删除需二次确认且不进入撤销栈。
- 撤销失败（项目已被外部移动 / 占用）会通过 Toast 报告原因，不破坏剩余状态。
- 批量重命名模板：`{name}` 原名（文件不含扩展名，文件夹为全名）、`{n}` / `{nn}`…（按选择顺序从 1 递增，变量中 `n`
  的个数即补零宽度，最多 6 位）、`{ext}` 扩展名（不含点）。模板未出现 `{ext}` 时，文件自动追加原扩展名；模板至少需要
  `{name}` 或序号变量。Store 在成功后刷新并选中第一个目标、压入撤销条目并弹出带“撤销”动作的 Toast。
- `PromptRename()` 在单选时走单文件对话框，在多选时打开批量模板对话框；右键菜单顶部四宫格与多选菜单项共用同一入口。

## 8.1 实时同步（v0.2.0）

`AwafStore.Watch.cs` 负责当前文件夹监听：

1. `UpdateWatcher(folder)` 仅在宿主已注册（`_uiRoot != null`）且目录存在时创建 `FileSystemWatcher`；否则关闭监听，
   因此纯 Store 单元测试不会创建后台监听器。
2. `NotifyFilter` 覆盖文件名 / 目录名 / 最后写入 / 大小 / 创建时间 / 属性，`IncludeSubdirectories=false`，
   `InternalBufferSize=32KB`。`Created` / `Deleted` / `Changed` 在未显示隐藏文件时忽略隐藏 / 系统项；`Renamed` 与
   `Error` 直接排期刷新。
3. `ScheduleWatchRefresh()` 递增 `_watchPending`、取消旧去抖 CTS，延迟 320ms 后把 `RefreshFromWatcherAsync` 投递
   到当前宿主 Dispatcher（`Root.Host.Dispatcher ?? Reactive.CurrentThreadDispatcher ?? Reactive.DefaultDispatcher`）。
4. `RefreshFromWatcherAsync()`：
   - 主页或无监听时直接返回；自身文件任务进行中或列表正在加载时重新排期；模态框打开时返回并在 `CloseDialog()`
     时补排一次检查。
   - `++_navGeneration` 并取消当前加载，后台 `DirectoryLister.List` 重新枚举；返回后再次校验代际、当前标签页与路径。
   - 不调用 `ResetTransientForNavigation()`：保留筛选 / 搜索 / 命令面板 / Quick Look / 预览窗格 / 对话框。
     搜索结果激活时只替换 `ListingState`，屏幕仍显示搜索结果；否则按当前筛选与排序重新计算 `Entries`。
   - 移除已不可见的选中项；若选择被清空则选中第一项。单选仍有效且预览开启时刷新预览；Quick Look 打开时随选择
     更新而重载。
5. `Watching` 状态驱动状态栏 `watch-chip`；离开文件夹、进入主页、切换标签页或释放 Store 时停止监听并释放去抖 CTS。

## 8.2 自动更新与 GitHub 引导（v0.2.2）

- **启动检查**：`AwafStore.Start()` 在 `checkUpdatesOnStart && AutoCheckUpdates` 时调度 `DelayedStartupUpdateCheckAsync`：
  延迟 3.2 秒 → `SwitchToUiThread` → 再次检查开关 → `CheckForUpdatesAsync(userInitiated: false)`。仅当发现更新、
  版本未被跳过、没有其他更新对话框且未在安装中时发 Toast（动作“查看更新”）。用户在设置中重新开启开关时同样走
  `CheckAndNotifyAsync`。
- **状态机**：`UpdateSnapshot(Phase, Latest, Progress, BytesReceived, BytesTotal, Message, CheckedAt, DownloadPath, ExpectedSha256, Error)`；
  `UpdatePhase = Idle | Checking | UpToDate | Available | Downloading | Ready | Failed`。`Failed` 状态保留 `Latest`，
  但 UI 仅在其版本高于当前版本（`UpdateService.IsNewer`）时提供“重试下载”，否则只给“重新检查”，避免重复下载当前版本。
- **检查**：`UpdateService.FetchLatestAsync` 请求 `https://api.github.com/repos/mrsealhh/awaf/releases/latest`，
  `ParseLatestRelease` 拒绝 draft / prerelease / 无法解析的 tag；资产列表读取 `name`、`size`、`browser_download_url` 与
  可选 `digest: sha256:…`。403 且 `X-RateLimit-Remaining=0` 返回限流说明；超时（45 秒）与其他 HTTP 错误返回中文消息，
  不影响当前版本。`Update` 仅在测试或显式注入时使用 `HttpClient`，否则懒创建并由 Store 释放。
- **下载与校验**：`DownloadPortableAssetAsync` 只取 `Awaf.exe`，要求 HTTPS 且大小 ≤160 MB。若资产无摘要，则读取
  `SHA256SUMS.txt` 并解析 64 位十六进制哈希；都没有就直接失败。流式写入 `Awaf-<版本>.exe.part`，每 64 KB 报告进度，
  完成后计算全文件 SHA-256；不匹配或不足 64 位则删除 `.part` 并失败；成功 `File.Move` 为最终文件。取消 / 任一异常
  在 `finally` 清理 `.part`。
- **安装**：`InstallUpdateAndRestart` 复验本地文件哈希，启动下载文件（作为助手）并传入 `--apply-update <当前PID> <目标路径>`，
  然后关闭窗口。`Program.Main` 在创建任何 UI 前识别该模式并调用 `UpdateInstaller.RunApplyUpdate`：等待旧进程退出
  （20 秒）→ `ReplaceExecutable`（备份 → 重试替换 → SHA-256 复验）→ 启动目标并观察 2.5 秒；非零提前退出或启动异常时
  `TryRestoreBackup` 并重新启动旧版本。开发构建（`ResolveSelfUpdateTarget` 返回 null）只下载校验，不替换。
- **GitHub 引导**：`OpenExternalUrl` 用 `UpdateService.IsAllowedExternalUrl` 限制为 `https://github.com/**` 或
  `https://mrsealhh.github.io/**`，经 `Process.Start(UseShellExecute = true)` 打开默认浏览器；被拒绝的链接给出提示。
  首页条带、设置区块、关于、更新中心、命令面板均调用这些方法，不依赖用户手动复制 URL。

## 8.3 文件夹视图与排序记忆（v0.3.0）

- `AwafStore` 持有 `Dictionary<string, FolderViewPreference> _folderViews`（`StringComparer.OrdinalIgnoreCase`），启动时从
  `AwafSettings.FolderViews` 深拷贝载入，`Persist()` 写回。键经 `AwafSettings.NormalizeFolderKey` 规范化：`Path.GetFullPath`
  后去掉末尾分隔符，但保留 `C:\` 这类根路径。
- `LoadLocationAsync` 在枚举前调用 `ApplyFolderViewPreference(location)`：精确键 → 逐级父目录（最多 48 层）→ 命中即设置
  `ViewMode` / `SortColumn` / `SortDescending`；未命中时保持当前状态。因此在同一文件夹内切换排序无需重新枚举，而进入
  已记录文件夹时以保存的排序列出。
- `SetViewMode` / `SetSort` 在文件夹内修改后调用 `RememberCurrentFolderView()` 写入当前文件夹的精确条目（而不是写入祖先
  键），并递增 `FolderViewsVersion` 供设置抽屉刷新；`ClearFolderViews()` 清空字典、持久化并 Toast，不改变当前视图。
- 设置 → 浏览中的“文件夹视图记忆”行显示 `FolderViewCount`；为 0 时“清除记忆”按钮禁用。磁盘设置损坏 / 条目非法由
  `AwafSettings.Normalize` 兜底（视图仅接受 `details` / `icons`，排序列仅接受四个枚举名，超出 128 条丢弃较旧项）。

## 8.4 Windows 快速访问导入（v0.3.1）

- `ShellPlaces.GetQuickPlaces()` 先生成六个已知文件夹默认项，再与 `GetWindowsQuickAccessPins()` 交给
  `BuildQuickPlaces(defaults, pins)` 合并：Windows 固定项按 Explorer 返回顺序排在前面；若固定项路径与默认项相同
  （桌面 / 下载 / 文档 / 图片），沿用默认项的 `Id`、标签与图标（保留 `place:downloads` 等命令面板 ID）；其余默认项
  按原顺序补在末尾（音乐 / 视频）。
- 读取端 `ReadWindowsQuickAccessPins()` 在 Windows 上通过 P/Invoke 获取 Quick Access 命名空间 PIDL
  （`shell:::{679f85cb-0220-4080-b29b-5540cc05aab6}`），`SHBindToObject` 获取 `IShellFolder`，`EnumObjects(FOLDERS|NONFOLDERS)`
  拿到 `IEnumIDList`，`Next` 逐项读取后用 `ILCombine` + `SHGetNameFromIDList(SIGDN_FILESYSPATH / SIGDN_NORMALDISPLAY)`
  解析路径与显示名；仅保留完全限定文件系统路径，跳过“此电脑”等虚拟项。所有 COM 对象通过虚表槽位（Release=2、
  EnumObjects=4、Next=3）以 `delegate* unmanaged[Stdcall]` 调用并释放，避免 NativeAOT 不支持的运行时 COM Interop。
- 结果在 `s_quickAccessGate` 下缓存 60 秒；`InvalidateWindowsQuickAccessCache()` 供测试 / 显式刷新使用。空结果或异常
  不缓存失败细节，回退到默认项。`NormalizeQuickPath` 要求 `Path.IsPathFullyQualified` 且非 `::` 前缀后再 `GetFullPath`
  + 去尾部分隔符，因此相对路径与空路径被丢弃。
- 纯合并逻辑 `BuildQuickPlaces` 被 `QuickAccessTests` 覆盖；`SystemQuickAccessReader_IsBestEffortAndReturnsUniqueRootedPaths`
  对真实读取做非侵入式兜底检查；AOT 探针控制台已验证原生遍历在 NativeAOT 产物中可用。

## 8.5 标签页管理（v0.3.2）

- `AwafStore` 的标签页模型 `WorkspaceTab(History, Pinned, CustomTitle)` 已支持自定义标题；v0.3.2 增加 `TabMenuState(Index, X, Y)`
  与 `State<TabMenuState?> TabMenu`。`Chrome.SidebarView` 在 `tab-row-N` 的 `OnPointerDown` 中识别右键并调用 `OpenTabMenu`。
- `TabContextMenuOverlay`（Portal ZOrder 11）按当前主题 / 强调色渲染菜单，使用 `Root.ViewportSize` 夹紧坐标；根节点
  `TabIndex = 0` 并在 `OnMount` 通过 `FocusLater` 获取焦点，使 `Esc` 在浮层内可靠关闭。`HandleShortcut` 同时保留
  `TabMenu` 的 `Esc` 兜底；关闭时恢复工作区焦点。
- `PromptRenameTab(index)` 复用 `OpenPrompt`：名称去首尾空格、最多 48 字符；留空或等于自动标题（主页 → “主页”，文件夹 →
  `PathUtil.GetDisplayName`）时清空 `CustomTitle`，并递增 `TabsVersion` / `SidebarVersion` 后持久化。
- `DuplicateTabAsync(index)` 在源标签后插入具有相同 `Location` / `Pinned` / `CustomTitle` 的 `WorkspaceTab`，切换并重新加载；
  `CloseOtherTabsAsync(keepIndex)` 仅保留目标标签后重新加载；`TogglePinTab` 保持既有行为，命令面板命令复用这些方法。
- `TabContextMenuOverlay` 的菜单项为 `tab-menu-rename` / `tab-menu-duplicate` / `tab-menu-pin` / `tab-menu-close-others` /
  `tab-menu-close`（只有一个标签时关闭其他禁用）；点击后先 `CloseTabMenu()` 再执行动作。

## 8.6 列表视图与照片视图（v0.3.3）

- `ViewMode` 扩展为 `Details | Icons | List | Photos`；`AwafStore` 用 `ViewModeKey` / `ParseViewMode` 在 `DefaultView` 与
  `FolderViewPreference.View` 中持久化 `details` / `icons` / `list` / `photos`，`AwafSettings.Normalize` 仅接受这四个值。
- `Browser.AppendFileBody` 按视图分流：`AppendDetails`（表格）、`AppendIconGrid`（图标）、`AppendListGrid`（`list-grid` +
  `list-item-N`，228 px 紧凑多列行）与 `AppendPhotoGrid`（`photo-grid` + `photo-N`，212 px 卡片、148 px 缩略图）。
  `BuildHeader` 为非详细信息视图输出视图专属标题与提示；搜索命中时仍复用同一行 / 卡片 ID 规则。
- 缩略图只会在 Icons / Photos 视图触发：`ThumbnailFor` 在 Details / List 直接返回 null；照片卡片继续使用 16 MB 上限、
  24 项缓存的异步缩略图管线，非图片 / 文件夹回退为类型着色图标 + 扩展名角标。`AttachRowHandlers` 为列表项与照片卡片统一
  绑定双击 / 单击打开、选中与右键菜单。
- 工具栏 `view-details/icons/list/photos`、设置四段 `set-view-*`、命令面板 `cmd-view-*`、`Ctrl+1..4` 与方向键（非
  Details 视图允许 Left/Right ±1）共同切换视图；Settings “默认视图”为垂直行以容纳四个分段选项。

## 9. 命令面板与快捷键

- `AwafStore.Palette.cs` 每次构建“位置 + 命令”列表（主页、固定收藏、快速访问、最近 5 个位置、驱动器、命令），
  按用户输入做多关键字 AND 过滤与标题前缀评分；`PaletteItem.Run` 在执行前自动关闭面板。
- `HandleShortcut(KeyEvent)` 顺序：命令面板 → Quick Look → 对话框 → 设置 → 右键菜单 → 文本输入中 →
  功能键 / Alt 导航 / Ctrl 快捷键 / 方向与空格 / 列表导航。
- 由于 Portal 浮层不在 `app-root` 子树，焦点在浮层按钮上时按键不会冒泡到根；设置抽屉、模态面板、Quick Look 窗口
  各自挂接 `OnKeyDown` 处理 `Esc`（Quick Look 完整复用快捷键逻辑）。命令面板输入框直接处理上下 / 回车 / Esc。

## 10. 右键菜单、属性与设置

- `ContextMenuState` 记录锚点、目标条目与是否空白区域；`ContextMenuOverlay` 根据视口宽高夹紧坐标，菜单本身
  `max-height: calc(100vh - 16px)` 可滚动。
- 属性对话框读取实时 `DirectoryLister.FromPath`（而不是缓存的条目），文件哈希在后台计算并写入 `HashState`；
  对话框关闭或切换路径时结果被忽略。
- 设置抽屉直接修改 `AwafStore` 的 State；每个 setter 调用 `Persist()` 原子写入 JSON。

## 11. 测试与可视化门禁

- `tests/Awaf.Tests/CoreTests.cs`：分类、格式化、自然排序、路径、历史、排序筛选、目录枚举、预览与图片尺寸。
- `FileOperationServiceTests.cs`：新建、重命名（含大小写）、递归复制、冲突命名、取消、移动、永久删除只读树；
  批量重命名模板 / 显式 `{ext}` / 非法模板与外部冲突保护（不改动任何文件、不残留临时条目）。
- `SettingsStoreTests.cs`：完整往返、损坏 JSON 回退、归一化、深拷贝。
- `CoreTests.cs` 新增 ZIP 摘要：条目 / 解压字节 / 压缩字节统计、损坏 ZIP、非 ZIP 归档与 40 条目截断为 24 项。
- `AwafStoreTests.cs`：导航 / 历史、筛选排序、搜索、标签页、复制/剪切粘贴与撤销、对话框新建/重命名、批量重命名与撤销 /
  非法模板保护、永久删除确认、持久化与会话恢复、命令面板、Quick Look。
- `UiTests.cs` + `HeadlessApp.cs`：真实 `AwafDesktopApplication` 在 `HeadlessPlatform` + `SoftwareRenderBackend` 上运行；
  通过 `SendPointer` / `TypeKey` / `SendText` 驱动真实组件事件，覆盖首项文件夹预览回归、ZIP 摘要预览 + Quick Look、
  更新中心（假 GitHub 检查 → 点击下载 → Ready 状态与对话框关闭）、双击打开、键盘导航、Space 预览、Ctrl+K 命令、右键属性、Toolbar 新建 + 输入框 + Toast 撤销、批量重命名
  `Ctrl+A → F2 → 模板 → 确认 → Toast 撤销`、文件监听外部新增 / 删除静默刷新与筛选保留、设置抽屉、搜索框筛选 +
  递归搜索 + 清除。
- `UpdateServiceTests.cs`：版本解析与比较、GitHub Release JSON 解析 / 拒绝 draft、prerelease、畸形标签、SHA256SUMS 解析、
  外链白名单、流式下载进度与校验、哈希不匹配清理、SUMS 回退与缺失哈希拒绝、跳过版本持久化往返、替换与恢复备份、
  Store 检查 → 下载 → Ready、已是最新 / 失败状态、以及无头 UI 更新中心完整流程。
- `MarkdownHighlightTests.cs`（v0.3.0，33 个用例）：Markdown 标题 / 段落 / 行内样式 / 嵌套列表 / 任务 / 引用 / 表格 / 分隔线 /
  围栏代码块 / 转义 / 畸形输入；语言检测（扩展名与提示）；C# / JSON / XML / CSS / Python / SQL / PowerShell / 多行注释
  分词与原文保持；空文本 / 尾随换行边界。
- `FolderViewMemoryTests.cs`（v0.3.0，3 个用例）：按文件夹记忆与最近祖先继承、子目录覆盖、持久化重载、清除记忆不改当前
  视图、设置归一化（非法键 / 视图 / 排序、128 条上限）与 `Clone()` 深拷贝。
- `QuickAccessTests.cs`（v0.3.1，3 个用例）：Windows 快速访问固定项置顶合并、已知文件夹保留 ID / 图标、去重（含尾随分隔符）、
  虚拟项 / 空路径 / 相对路径过滤、文件类型图标映射、无固定项时默认顺序，以及系统读取器与 `GetQuickPlaces()` 的兜底检查。
- `TabActionsTests.cs`（v0.3.2）：标签页重命名持久化 / 留空恢复默认、复制标签隔离、固定标签标题切换、关闭其他标签保留目标、
  右键菜单状态生命周期；`UiTests.cs` 增加真实无头 UI 右键标签菜单 → 重命名 → 复制 → 固定 → 关闭 → `Esc` 关闭全流程。
- `SearchTests.cs`（v0.5.0，68 个用例）：搜索过滤语法解析（type / ext / size / modified、范围、相对日期、中文别名与畸形回退）、
  `FilenameIndex` 构建 / 保存加载 / 校验 / 损坏截断回退、`FileIndexService` TTL 重建、内存热缓存与结果排序。
- `OperationQueueTests.cs`（v0.5.0，15 个用例）：`OperationPauseGate` 暂停恢复与取消安全、复制 / 解压暂停边界与取消清理、
  顺序队列、单任务 / 全部暂停恢复取消、重试、历史上限与 Task Center 无头 UI。
- `ArchiveFormatsTests.cs`（v0.5.0，15 个用例）：TAR / TAR.GZ / TGZ / GZ 构建与解压、格式识别、路径穿越防护与 ZIP 压缩创建。
- `ThumbnailMemoryTests.cs`（v0.5.0，16 个用例）：LRU 条目 / 字节预算、像素估算、缩略图与预览图缓存上限、并发限制与代际取消。
- `QuickLookEnhancementsTests.cs`（v0.5.0，5 个用例）：缩放 50%–400%、文本复制上限、滚动与焦点恢复。
- `ThemeStudioTests.cs`（v0.6.0，24 个用例）：主题预设 / 自定义强调色 / 玻璃不透明度 / 密度的规范化与持久化、动态样式表 token
  派生与根 / 浮层实时更新、设置抽屉主题工作室真实交互与旧设置兼容。
- `HistoryRedoTests.cs`（v0.6.0，28 个用例）：撤销 / 重做栈（新建 / 重命名 / 批量重命名 / 复制 / 移动 / 回收站还原 / 解压 / 压缩）、
  失败回滚、栈与快照上限、重入保护、历史面板无头交互、焦点与快捷键、命令面板入口。
- `MoreFormatsTests.cs`（v0.6.0，24 个用例）：TAR / TAR.GZ 创建（USTAR/PAX、长路径、Unicode、空目录、取消清理、队列暂停、Toast 撤销）、
  Ogg Vorbis/Opus 与 Matroska/WebM 元数据解析（截断 / 损坏 / 边界）、PreviewService 路由与摘要预览。
- `InteropTests.cs`（v0.6.0，35 个用例）：MCP stdio JSON-RPC 握手 / tools/list / 五个只读工具 / 错误码 / 行长度上限 / EOF；
  CLI 全部子命令 human 与 `--json` 输出、边界上限、只读与无索引写入验证。
- `ThemeStudioTests.cs`（v0.7.0 新增 6 个，共 30 个）：极简预设注册 / 规范化 / 持久化、根与浮层 class、中性色与去装饰 CSS、深浅主题渲染、
  自定义强调色覆盖、主题工作室 6 卡片布局与点击切换。
- `SearchEngineTests.cs`（v0.7.0，19 个用例）：扁平大写名称缓存 + `SearchIndexEngine` 与暴力参考实现随机等价、Unicode 大小写边界、CJK / 标点 /
  多词 / 过滤 / 隐藏项 / 截断 / 确定性排序 / 并发安全 / 取消、索引快照复制校验与 v1 存取兼容。
- `QuickSearchTests.cs`（v0.7.0，17 个用例）：全局快速搜索开关、快捷键 / 命令面板入口、索引与多根命中、防抖与过期查询取消、
  键盘选择 / 打开 / 定位、索引状态/耗时、空结果与不可用根、焦点恢复、无头暗亮零诊断。
- `AggregateLibraryTests.cs`（v0.7.0，37 个用例）：聚合分类默认 / 规范化 / 去重 / 上限 / 兼容 / 克隆 / 持久化；多来源聚合、分类过滤、隐藏项、
  缺失与受限来源、重解析点、截断与取消；虚拟位置导航 / 标签页 / 会话恢复 / 预览 / 真实路径操作 / 只读写保护 / 监听刷新；设置界面添加 / 移除 / 启停 / 重置。
- `QuickLookFindTests.cs`（v0.7.0，31 个用例）：纯文本 / 代码 / Markdown 匹配计算（大小写、CJK、非重叠、空值、边界）、上下跳转与循环、
  Ctrl+F / Enter / Shift+Enter / F3 / Esc 分层与输入安全、当前行 / 块高亮、长内容滚动偏移、不支持类型提示、打开关闭 / 导航重置、暗亮零诊断。
- `ContentSearchTests.cs`（v0.8.0，30 个用例）：多词 AND / 引号短语 / 混合筛选、行列与片段偏移、UTF-8/UTF-16 BOM、二进制/扩展名/隐藏/重解析跳过、
  每文件/总量/条目/深度/结果上限与取消、多根与警告、300 小文件性能、保存预设规范化/上限/持久化/应用删除、快速搜索内容模式 UI 与内联保存栏。
- `BackdropThemeTests.cs`（v0.8.0，22 个用例）：设置默认/夹取/旧 JSON / 克隆 / 持久化、PNG/JPEG/WebP/BMP 完整解码与灰度 alpha、单图缓存失效、
  缺失/损坏/过大/扩展名/重解析拒绝、`ResetAppearance` 清除、启动静默回退、动态 token 与默认关闭 DOM、全部主题深浅零诊断、设置界面应用 / 清除 / 提示。
- `VirtualScrollTests.cs`（v0.8.0，22 个用例）：窗口数学（起止/过扫描/夹取/列数/间距）、10k 行 Details 仅 34 行节点 / 710 后代、Home/End/PageDown/Ctrl+A、
  滚动跳转、过滤 / 排序 / 搜索 / 聚合 / 密度 / 尺寸变化、Icons/Photos/Columns 回归与性能。
- `ArchiveBrowsingTests.cs`（v0.8.0，28 个用例）：`awaf://archive` 编解码、ZIP/TAR/TAR.GZ/TGZ 嵌套目录列表与导航/历史/标签页恢复、缺失/损坏/超大友好错误、
  归档内文本/图片/媒体预览与 Quick Look、临时缓存边界/原子/清理、单项提取安全与上限、整体解压与只读保护、归档字节不变、零诊断。
- `MemoryFootprintTests.cs`（v0.8.0，18 个用例）：图标惰性解析、索引缓存 8 根 + 64 MiB LRU / 跳过过大 / Trim、缩略图预算与惰性 CTS / 在途加载裁剪、
  ShellPlaces 并发缓存、watcher / library origin 清理、设置与库规范化幂等。
- `DragDropTests.cs`（v0.9.0，35 个用例）：拖拽状态机 / 阈值 / 取消 / 点击抑制、文件夹行拖放移动 / Ctrl 复制、队列 / 撤销 / 重做 / 冲突 /
  自身与子目录校验、归档 / 聚合保护、标签页拖拽重排 / 活动标签 / 会话持久化 / 取消、真实无头指针流程。
- `DocumentArchiveDepthTests.cs`（v0.9.0，33 个用例）：嵌套归档位置链编码 / 深度 / 路径穿越、zip-in-zip / tar-in-zip / tar.gz-in-zip 浏览与预览 /
  缓存 LRU / 清理、7z/RAR bsdtar 条件测试 / 友好回退、PDF 元数据 / 页数 / 加密 / 截断、DOCX/XLSX/PPTX 摘要 / 文本 / 上限 / DTD、PreviewKind.Document 暗亮零诊断。
- `TraySessionTests.cs`（v0.9.0，36 个用例）：托盘菜单动作 / 最小化到托盘 / TaskbarCreated、单实例协议读写 / 管道 / 等待与退出、窗口位置夹取 /
  多屏 / 持久化 / 恢复、最近记录清理、设置 / 无头 UI 零诊断。
- `ShellIconTests.cs`（6 个）与 `RecycleBinTests.cs`（12 个）：Shell 图标缓存 / LRU / 字节上限 / 真实 Windows 解析与句柄泄漏烟测 / 回退 / 设置；
  回收站 `$I/$R` 解析 / 排序过滤 / 还原 / 永久删除 / 清空 / 会话恢复 / 只读保护 / 无头 UI。
- `KeymapAccessibilityTests.cs`（v0.9.0，31 个用例）：手势规范化 / 允许与保留键、覆盖规范化 / 冲突 / 持久化 / 重置、重映射触发与旧键失效 / 别名、
  录制捕获 / Esc / 冲突 / 重置 UI、动态 F1 列表 / 工具提示、aria / role / selected 元数据与 focus-visible、暗亮零诊断。
- `ArchiveExtractionTests.cs`（v0.4.0，10 个用例）：正常嵌套解压 / 进度、Zip Slip、冲突 Rename / Overwrite / Skip、损坏 / 空归档 / 上限、
  取消、目标目录唯一化、Store `CanExtractArchive` / 子文件夹解压撤销 / 当前目录解压。
- `MediaMetadataTests.cs`（v0.4.0，10 个用例）：合成 WAV / MP3（Xing + CBR）/ FLAC / MP4 元数据解析、畸形 / 截断 / 取消边界、
  `PreviewService` 媒体路由与无头媒体卡片 / Quick Look 渲染。
- `ColumnsViewTests.cs`（v0.4.0，6 个用例）：嵌套子列加载、子列选择 / 关闭、视图切换 / 导航 / 搜索取消、不可访问目录恢复、列数
  与每列 200 项上限；`UiTests.cs` 新增分栏工具栏 / `Ctrl+5` / 子列选择预览与 ZIP 解压撤销 UI 流程。
- `tools/Awaf.Preview`：`--scene home|files|icons|list|photos|columns|search|quicklook|settings|minimal|quicksearch|library|content|archivebrowse|backdrop|theme|history|command|context|prompt|batch|archive|markdown|code|media|tabs|update|properties|about|shortcuts`
  与 `--theme light|dark --accent ... --out ...`，任一错误或警告都会返回非零退出码。

## 12. 扩展点

| 目标 | 位置 | 建议 |
| --- | --- | --- |
| 新文件类型 / 图标 | `FileClassifier.s_imageExtensions`、`UiIcons.ForKind`、`FileVisuals.Tone` | 同时补类型名测试与无头截图 |
| 新视图模式 | `ViewMode`、`FileAreaView.Append*`、`PathBarView` 分段按钮、设置抽屉 | 保持 400 项分页，或在 v0.3 换成虚拟列表 |
| 新命令 | `AwafStore.Palette.BuildPaletteItems` + 快捷键映射 + `ShortcutList` | 同步更新 README / KEYBOARD 与 UI 测试 |
| 新预览格式 | `PreviewService.Load`、`PreviewData`、`PreviewUi.Hero` | 先做大小上限与取消，再接入解析器；ZIP 摘要（v0.2.1）可作模板：只读、有界条目列表、友好失败状态 |
| 安装器 / 发布 | `installer/Awaf.iss`、`scripts/publish-*.ps1` | 安装器只打包 `Awaf.exe` + 许可证/声明；新运行时文件需同步 `[Files]` 与 `[Icons]` |
| 更新通道 / 更多资产 | `UpdateService.cs`、`AwafStore.Update.cs`、`Program.cs` | 当前仅取最新稳定版与 `Awaf.exe`；扩展渠道或安装版更新时保持 HTTPS、白名单、SHA-256 强制校验与失败回滚不变，并补 Release JSON 与下载测试 |
| GitHub 引导页 | `docs/index.html`、`HomeView.cs`、`Dialogs.cs`、`Chrome.cs` | Pages 源文件在 `docs/`；应用内链接只能经 `OpenExternalUrl` 白名单，版本与测试数需随 Release 更新 |
| 新持久化选项 | `AwafSettings`、`ApplySettings`、`Persist`、`SettingsOverlay` | 更新 `SettingsStoreTests` 往返断言与 `Normalize` |
| 首页主视觉 / 快速访问 | `HomeView.HeroVisual`、`HomeView.OrbitArt`、`ShellPlaces.GetQuickPlaces` | 主视觉使用内嵌 `AppIcon.Source` + `DrawingSurface` 细轨道；快速访问来自原生 Shell 遍历，保持原始 ID（`desktop` / `downloads` 等）以兼容命令面板与测试 |
| 子目录 / 大规模监听（v0.3） | `AwafStore.Watch.cs` | 当前仅监听活动文件夹一层；递归监听需先做规模上限、目录过滤与降级策略，继续走静默刷新，勿调用 `ResetTransientForNavigation` |
| ZIP 解压（v0.4.0） | `ArchiveService.cs` + `AwafStore.Archives.cs` | 新 UI 入口直接调用 `ExtractArchiveToSubfolderAsync` / `ExtractArchiveHereAsync`；保持 Zip Slip 防护、临时文件清理与子文件夹撤销；新归档格式独立服务 |
| Columns 分栏视图（v0.4.0） | `ColumnsView.cs` / `AwafStore.Columns.cs` | 子列通过 `DirectoryLister.List` 异步加载并校验代际；`MaxColumns=5`、`MaxColumnItems=200`；勿在 Build 中做 I/O |
| 媒体元数据（v0.4.0） | `MediaMetadata.cs`、`PreviewService.cs`、`PreviewUi.Hero` | 只读头 / 有界数据，失败返回 null；新增容器需补解析测试与 `PreviewKind.Media` 卡片 |
| 智能搜索 / 索引（v0.5.0） | `SearchQuery.cs`、`FilenameIndex.cs`、`FileIndexService.cs`、`FileSearchService.cs` | 过滤字段与别名集中在 `SearchQuery`；索引写入先落临时文件再原子替换；`FileIndexService` 内存热缓存最多 8 根并校验长度 / mtime，失败一律回退直扫 |
| 操作队列（v0.5.0） | `PausableGate.cs`、`AwafStore.Queue.cs`、`TaskCenterOverlay.cs` | 新文件操作接 `EnqueueOperationAsync` 并每块调用 `gate.Wait` / `Checkpoint`；取消前清理 `.part`；历史与活动任务有界，队列默认顺序执行 |
| 归档格式（v0.5.0） | `ArchiveService.cs`、`AwafStore.Archives.cs` | 解压统一走 `ExtractAsync`（支持 TAR/GZ + 失败回退），创建走 `CreateZipAsync`；路径穿越防护与 `.part` 原子落盘不可绕过；新格式需补 `ArchiveFormatsTests` |
| 缩略图 / 预览内存（v0.5.0） | `ThumbnailMemoryCache.cs`、`AwafStore.Thumbnails.cs` | 缓存上限与 LRU 集中管理；原始字节后台读取、UI 线程解码；通过代际号与取消令牌丢弃过期结果；不要恢复无界字典 |
| Theme Studio（v0.6.0） | `ThemeRuntime.cs`、`AppStyles.cs`、`AwafSettings.cs`、`SettingsOverlay` | 新预设 / 密度写 CSS 类，自定义强调色走 `AppStyleSheets.RegisterOrUpdate` 动态表；根与 `.app-scope` 共用 token；新增字段必须进 `Normalize` / `Clone` 与 `ThemeStudioTests` |
| 操作历史 / 重做（v0.6.0） | `AwafStore.History.cs`、`HistoryOverlay.cs`、`RecycleBinRestore.cs`、`Models.cs` | 新操作通过 `PushUndo(new UndoEntry(...){ Kind, Detail, Redo })` 注册可逆动作；重做在 `_historyBusy` 下运行并自行处理冲突回滚；不要绕过上限或清空逻辑 |
| 本机 MCP / CLI（v0.6.0） | `LocalTools.cs`、`LocalMcpServer.cs`、`LocalCli.cs`、`Program.cs` | 只读、有限额、NativeAOT 手写 JSON；`Program` 在 UI / Store / 更新初始化前处理 `--mcp` / `--cli`；禁止加入网络监听或用户文件写操作 |
| 媒体扩展（v0.6.0） | `MediaMetadata.OggMatroska.cs`、`ArchiveService.TarCreation.cs` | 解析器为 partial、有界头扫描（8 MB）且损坏返回 null；TAR 采用 USTAR + PAX，`.part` 原子写入；新增格式需补 `MoreFormatsTests` |
| 检索引擎（v0.7.0） | `SearchIndexEngine.cs`、`FilenameIndex.cs`、`FileSearchService.cs` | `FilenameIndex.SearchCacheBytes` 约 1.10× 名称字符，随快照不可变；`SearchIndexEngine` 使用 Span 顺序扫描与编译过滤，修改语义必须同步 `SearchEngineTests` 随机等价校验与 `tools/Awaf.Bench` |
| 快速搜索（v0.7.0） | `AwafStore.QuickSearch.cs`、`QuickSearchOverlay.cs`、`LocalTools.cs`、`LocalMcpServer.cs`、`LocalCli.cs` | 根默认就绪固定磁盘、可用 `SetQuickSearchRoots` 覆盖；120ms 防抖 + 代际取消；MCP/CLI 只读复用新鲜索引（`TryLoad` 不写），新增工具保持手写 NativeAOT JSON 与 1MB 行限制 |
| 聚合目录（v0.7.0） | `LibraryCatalog.cs`、`LibraryAggregator.cs`、`AwafStore.Library.cs`、`SettingsLibrarySection.cs`、`LibraryViews.cs` | 虚拟位置 `awaf://library/<id>` 严格只读守卫，聚合上限 20k 匹配 / 200k 扫描 / 深度 16 并跳过重解析点；新增分类 / 过滤规则同步 Catalog 与测试；来源监听离开视图必须停止 |
| Quick Look 查找（v0.7.0） | `AwafStore.QuickLookFind.cs`、`Overlays.cs`、`PreviewViews.cs`、`PreviewRichUi.cs` | 搜索范围与复制文本一致（最多 96KB / 前 360 Markdown 块）；输入聚焦时不得触发缩放 / 翻页；滚动定位用布局后 `RequestAfterLayout` + `ScrollController.JumpTo`，测试断言 `QuickLookFindScrollOffsetY` |
| 极简主题（v0.7.0） | `ThemeRuntime.cs`、`AppStyles.cs` | 中性强调色仅在 `.preset-minimal:not(.accent-custom)` 生效，自定义强调色动态表覆盖；去除装饰层在极简作用域内完成，勿影响其他五个预设 |
| 虚拟滚动（v0.8.0） | `VirtualWindow.cs`、`AwafStore.ScrollWindow.cs`、`Browser.cs` | Details/List >120 行走窗口 + 上下 spacer（`file-window-top/bottom`）；`FileScrollController` + `ScrollAnchoring=false`；窗口按 8 行量化，键盘 / 过滤 / 排序 / 搜索 / 聚合变化必须重置或 `EnsureFileRowVisible`；Icons/Photos/Columns 保持原 `VisibleLimit` 分页 |
| 内容搜索 / 保存预设（v0.8.0） | `ContentSearchService.cs`、`AwafStore.QuickSearch.cs`、`QuickSearchOverlay.cs`、`AwafSettings.SavedSearches`、`LocalTools/LocalMcpServer/LocalCli` | 有界流式读取（512 KB 每文件 / 8 MB 文件 / 128 MB 总量 / 50k 条目 / 2 并发）；快速搜索内容模式 180ms 防抖 + 代次取消；预设上限 20；MCP 共 7 个只读工具，`awaf_search_content` 不写索引/文件 |
| 归档浏览（v0.8.0） | `ArchiveBrowserService.cs`、`ArchiveBrowserCache.cs`、`ArchiveService.Entry.cs`、`AwafStore.ArchiveBrowser.cs`、`ArchiveBrowserUi.cs` | 位置 `awaf://archive/<enc>!/<inner>`；列表复用 `ArchiveService.List` 限制（1 GB / 20k 条目）；临时缓存 16 项 / 32 MB LRU、预览 ≤32 MB / 打开 ≤256 MB、`.part` 原子；虚拟归档严格只读且不递归嵌套归档 |
| 工作区背景图（v0.8.0） | `BackdropImageService.cs`、`AwafStore.Backdrop.cs`、`SettingsBackdropSection.cs`、`AwafApp.cs`、`ThemeRuntime.cs` | 单张本地栅格图片 ≤16 MB / ≤16384px / ≤48MP 完整解码；缓存键路径 + 长度 + mtime；默认关闭不生成 `#bg-backdrop-image`；`ResetAppearance` 清除路径并重置 0.28 |
| 内存预算（v0.8.0） | `UiIcons.cs`、`FileIndexService.cs`、`ThumbnailMemoryCache`、`AwafStore.Thumbnails.cs`、`ShellPlaces.cs` | 图标全部 `Lazy<SvgDocument>`（线程安全）；索引热缓存 8 根 + 64 MiB 字节 LRU；缩略图预算 32/16/32 MiB、96/48/12 项；最小化调用 `TrimMemory`；新增静态/每 Store 缓存必须设上限或清理钩子 |
| 拖放 / 标签排序（v0.9.0） | `AwafStore.DragDrop.cs`、`DragLayerView.cs`、`Browser.cs`、`Chrome.cs` | 拖动从已选行 / 标签页超过阈值开始；落点只接受真实文件夹行；执行走 `EnqueueOperationAsync` 并注册可逆 UndoEntry；Esc 由 App 根处理，保持 Shortcuts.cs 键位系统解耦 |
| 嵌套归档 / 文档（v0.9.0） | `ArchiveNestedCache.cs`、`ArchiveService.SystemTool.cs`、`DocumentMetadata.cs`、`DocumentPreviewUi.cs` | 位置链每段整体 percent-encode；嵌套缓存 12 项 / 512 MB、单包 ≤256 MB；bsdtar 以 `ArgumentList` 受控调用 10s 超时 / 32 MB 输出；PDF 8 MB 扫描、OOXML 2k 条目 / 8 MB 条目 / 16 MB 总量且禁止 DTD/外部实体 |
| Shell / 回收站（v0.9.0） | `ShellIcons.cs`、`RecycleBinService.cs`、`AwafStore.RecycleBin.cs`、`RecycleBinUi.cs` | 图标经 `SHGetFileInfoW`/`GetDIBits` 转换并释放全部句柄，缓存 512 项 / 8 MB + 负缓存；回收站只扫固定盘 `$Recycle.Bin` 当前用户可访问 SID，`$I/$R` 配对校验后再删除，测试绝不清理真实用户回收站 |
| 托盘 / 单实例 / 窗口（v0.9.0） | `TrayIconService.cs`、`SingleInstance.cs`、`WindowPlacement.cs`、`AwafStore.Tray.cs`、`SettingsWindowSection.cs` | 托盘独立 STA 隐藏顶层窗口接收 `TaskbarCreated` / `Shell_NotifyIconW` v4；单实例仅当前用户命名管道、消息 ≤16 KB、4s 重试，`--apply-update/--mcp/--cli` 旁路，`--new-instance` 强制新实例；窗口位置像素夹取在虚拟屏外接矩形内 |
| 快捷键 / 可访问性（v0.9.0） | `Keymap.cs`、`KeymapService.cs`、`AwafStore.Keymap.cs`、`SettingsShortcutsSection.cs` | 36 个核心动作一个主手势 + 固定旧别名；覆盖规范化保持无冲突（覆盖优先于默认、保留键 / 其他操作冲突丢弃）；录制捕获在全局快捷键分发前拦截；新增交互控件需加 role / aria 属性与 focus-visible 规则 |
| 批量改名规则（后续） | `FileOperationService.RenameBatchCore` | 保持“先全量校验、再两阶段改名、失败回滚”的顺序；新变量需同时扩展 `TryValidateTemplate` / `ExpandTemplate` 与测试 |
