# Awaf 架构说明

本文说明 Awaf 的分层、状态流、线程模型、关键流程与扩展点。对应代码版本 v0.2.1；目录与文件在仓库根目录
`src/Awaf.Core`、`src/Awaf.App`、`tools/Awaf.Preview`、`tests/Awaf.Tests`。

## 1. 分层与依赖方向

```text
Awaf.App (WinExe, net10.0-windows) ──► Awaf.Core (net10.0)
   │
   ├─ AwAUI.UI / CSS / Graphics / Text / Render / Win32 / RHI.D3D11 / Themes.Fluent / Icons.Lucide   (NuGet 0.2.26)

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
| `PreviewService.cs` | 有界预览：图片字节 + 尺寸、文本解码与截断、文件夹子项计数、ZIP 条目 / 字节统计 / 条目列表、不可预览说明 | 文本最多 96 KB、图片最多 32 MB；ZIP 仅只读摘要，最多列出前 24 项，>1 GB 或损坏时给出说明；二进制判定；UTF-8/UTF-16/拉丁回退；不抛出 IO 异常 |
| `PathUtil.cs` | 路径规范化（引号、环境变量、`~`、相对路径、正反斜杠）、面包屑拆分、后代判断、唯一命名 | `C:\Data` 与 `C:\Database` 不误判为后代；根目录末字符保留 |
| `ShellPlaces.cs` | 已知文件夹（含 `SHGetKnownFolderPath` 读取下载目录）、驱动器与容量 | 驱动器枚举失败不影响其余盘；容量读取异常降级为 0 |
| `NavigationHistory.cs` | 每个标签页独立的前进/后退栈 | 新导航丢弃前进项；重复导航到当前位置不产生重复项 |
| `AwafSettings.cs` | 设置 POCO、`System.Text.Json` 源生成上下文、原子写入 | 损坏 JSON 回退默认值；列表数量归一化；临时文件写完后 `File.Move(overwrite)` |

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
5. 每个异步域带单调递增的 generation（`_navGeneration`、`_previewGeneration`、`_quickGeneration`、`_searchGeneration`），
   结果回来时若代际已过期直接丢弃。
6. 关闭时 `ClosingRequested` 持久化设置；`OnExit` 取消所有 CTS、释放监听与缓存。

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
  双击打开、键盘导航、Space 预览、Ctrl+K 命令、右键属性、Toolbar 新建 + 输入框 + Toast 撤销、批量重命名
  `Ctrl+A → F2 → 模板 → 确认 → Toast 撤销`、文件监听外部新增 / 删除静默刷新与筛选保留、设置抽屉、搜索框筛选 +
  递归搜索 + 清除。
- `tools/Awaf.Preview`：`--scene home|files|icons|search|quicklook|settings|command|context|prompt|batch|archive|properties|about|shortcuts`
  与 `--theme light|dark --accent ... --out ...`，任一错误或警告都会返回非零退出码。

## 12. 扩展点

| 目标 | 位置 | 建议 |
| --- | --- | --- |
| 新文件类型 / 图标 | `FileClassifier.s_imageExtensions`、`UiIcons.ForKind`、`FileVisuals.Tone` | 同时补类型名测试与无头截图 |
| 新视图模式 | `ViewMode`、`FileAreaView.Append*`、`PathBarView` 分段按钮、设置抽屉 | 保持 400 项分页，或在 v0.3 换成虚拟列表 |
| 新命令 | `AwafStore.Palette.BuildPaletteItems` + 快捷键映射 + `ShortcutList` | 同步更新 README / KEYBOARD 与 UI 测试 |
| 新预览格式 | `PreviewService.Load`、`PreviewData`、`PreviewUi.Hero` | 先做大小上限与取消，再接入解析器；ZIP 摘要（v0.2.1）可作模板：只读、有界条目列表、友好失败状态 |
| 安装器 / 发布 | `installer/Awaf.iss`、`scripts/publish-*.ps1` | 安装器只打包 `Awaf.exe` + 许可证/声明；新运行时文件需同步 `[Files]` 与 `[Icons]` |
| 新持久化选项 | `AwafSettings`、`ApplySettings`、`Persist`、`SettingsOverlay` | 更新 `SettingsStoreTests` 往返断言与 `Normalize` |
| 子目录 / 大规模监听（v0.3） | `AwafStore.Watch.cs` | 当前仅监听活动文件夹一层；递归监听需先做规模上限、目录过滤与降级策略，继续走静默刷新，勿调用 `ResetTransientForNavigation` |
| 批量改名规则（后续） | `FileOperationService.RenameBatchCore` | 保持“先全量校验、再两阶段改名、失败回滚”的顺序；新变量需同时扩展 `TryValidateTemplate` / `ExpandTemplate` 与测试 |
