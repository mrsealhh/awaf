# 对标研究：Koimsurai/Arke × Awaf

> 研究日期：2026-12-21。研究对象为公开仓库 `https://github.com/Koimsurai/Arke` 的 `main` 分支
> （浅克隆提交 `0b1fadc`），以及本地 `F:\gitlab\awa-wtm` 的 Awam 工程（AwAUI 0.2.22 源码 + 应用代码）。
> 本文只记录公开产品形态、架构事实与工程方法；**没有复制 Arke 或 Awam 的源码、图标或媒体资源**。

## 1. 研究材料

| 材料 | 用途 |
| --- | --- |
| `README.zh-CN.md` / `README.md` | 产品定位、功能清单、性能数据、隐私与系统更改声明、许可证 |
| `docs/architecture.md` | crate 分层、平台抽象 `Shell` trait、路径模型、GPUI 渲染规则 |
| `docs/features.md` | 浏览、排列、预览、搜索、文件操作、位置、平台集成的完整功能清单 |
| `.github/assets/hero-dark.webp`、`quick-look-dark.webp`、`split-view-dark.webp` | 界面布局、视觉密度、右键菜单、Quick Look、分栏形态 |
| `crates/ui/src`、`crates/app/src` 目录 | 组件与平台边界的存在性确认（未复制实现） |
| 本地 Awam `src/Awam.App`、`src/Awam.Core`、`tools/Awam.Preview`、`tests/Awam.Tests`、`docs/` | AwAUI 工程化路线：组件树、CSS、Store、无头截图、测试与验证脚本 |
| AwAUI 0.2.26 NuGet + 0.2.22 源码 | 组件 / 事件 / 状态 / 主题 / 无头平台 API 核对 |

## 2. Arke 的架构要点（公开文档总结）

1. **按依赖方向拆分 crate**：`arke-formats`、`arke-lang`、`arke-notes` 无内部依赖；`arke-core`（目录模型、排序、
   索引、归档）依赖 formats；`arke-remote`、`arke-platform`、`arke-ui` 位于其上；`arke-app` 汇聚全部能力。
   只有 `arke-app` 与 `arke-ui` 依赖 GPUI，cargo 强制依赖方向。
2. **平台层隔离**：`arke-platform` 按 OS 分模块；应用通过 `Shell` trait 使用文件操作、菜单、位置、图标，
   测试用 fake 替换。Windows 专属代码（卸载器、Shell 扩展宿主、缩略图宿主）不进入共享代码。
3. **路径是三种站点**：本机路径、服务器 / 手机路径、归档内部路径；`site_of` / `off_disk` 强制调用方区分。
4. **渲染纪律**：`render` 不访问系统、不写文件、不复制整个状态；长列表共享 `Arc<[T]>` / 借用；通过修订计数
   判断变更；状态修改集中到带 `cx.notify()` 的方法。
5. **后台优先**：列目录、排序、缩略图、搜索、文件操作、解码器均不占用界面线程；Shell 扩展和部分解码器在独立
   进程运行，避免第三方组件让主程序崩溃。
6. **性能工程**：内置文件名索引（Windows 用 NTFS MFT + USN journal）、并行小文件复制、批量移入回收站、
   归档在旁路副本上修改后原子替换。
7. **组件与设计 token**：统一 `Button / IconButton / Toggle / Switch / Checkbox / Link / Card / MenuRow /
   Dropdown / Dialog / Segmented / Keycap`；状态来自 theme token，不使用 opacity 表达 disabled。

## 3. 产品与交互观察

从公开截图和功能文档提炼出的「Arke 之所以像 Arke」的要素：

| 观察 | 说明 | Awaf 的取舍 |
| --- | --- | --- |
| 无边框、低高度标题栏 | 品牌 + 历史导航 + 居中搜索 + 窗口按钮 | 保留骨架；品牌与窗口按钮自绘，搜索框集成当前文件夹筛选 / 递归搜索，旁边留命令面板入口 |
| 左侧栏：主页 / 收藏九宫格 / 驱动器 / 垂直标签页 | 信息密度高但分区清晰；标签页在侧边栏竖排 | 保留分区与顺序，增加「已固定」自定义收藏；驱动器和标签页显示容量 / 固定状态 |
| 主区：面包屑 + 单行图标工具条 | 浏览动作靠近路径，不抢列表空间 | 保留单行工具条；操作按钮使用自绘矢量图标与提示，窄窗口下压缩搜索框占位符 |
| 详细信息列表 | 列头可排序，选中行为柔和强调色，行高约 36–38px | 采用 38px 行高、自然排序、四列；选中行使用强调色边框 + 左侧 2px 指示条 |
| 右侧预览 | 大图 / 元数据 / 快捷操作，底部有 Open / Quick Look | 右侧 318px 预览窗格：媒体 / 文本 / 文件夹 / 状态卡、身份区、操作按钮、信息区 |
| Quick Look | 居中模态，顶部文件信息与 Open，底部前后切换提示 | Space 打开居中 960×720 模态，支持方向键切换、Enter 打开、Esc / Space 关闭 |
| 自有右键菜单 | 顶部 4 个图标快捷动作，其后分组菜单项带快捷键提示 | 同样采用四宫格快捷动作 + 头卡 + 分组 + 快捷键提示；菜单坐标按视口夹紧 |
| 深色为主、强调色克制 | 深灰底 + 暖橙强调 + 低饱和边框 | 换成与图标一致的深海墨绿底 + 极光青强调，提供四套强调色与浅色主题 |
| 功能可发现性 | 右键、命令面板、状态栏与快捷键提示共同承担 | 状态栏右侧常驻 Space / Ctrl K 提示；首页「快捷开始」卡片；F1 快捷键表 |
| 性能叙事 | README 用大量真实对比数据建立信任 | 不在 v0.1 宣称未实现的性能指标；文档如实标注分页上限、测试数量与未完成能力 |

Awaf 的差异化视觉：围绕项目提供的「未来玻璃感轨道文件夹」图标，建立 **Orbit** 语言——极光青 / 星云蓝 /
暮光紫径向光晕、玻璃面板、圆角卡片、首页用 AwAUI `DrawingSurface` 实时绘制的轨道文件夹插画。

## 4. 从 Awam 借鉴的工程路线

| Awam 做法 | Awaf 落地 |
| --- | --- |
| code-first AwAUI 组件树，`Component` + `State<T>` + `Provide/Use` | `AwafApp` 及 20 余个组件；Store 通过 `Provide(store, ...)` 注入，子组件 `Use<AwafStore>()` 订阅所需状态 |
| 单一全局 CSS（raw string）+ 主题 class + 根级 CSS 变量 | `AppStyles.Css` + `ThemeRuntime`；Portal 根使用 `app-scope` 共享 token |
| `AwamStore` 集中编排异步任务、取消、通知、对话框 | `AwafStore.cs` + `.Commands` / `.Palette` / `.Shortcuts` / `.UiThread` / `.Watch` / `.Update` 六个 partial 文件 |
| 后台 `Task.Run` + 代际号 + `.ConfigureAwait(true)` | 导航、预览、Quick Look、搜索、更新检查 / 下载均带 generation 丢弃过期结果，并在 await 后显式切回 UI 调度器 |
| 无头 Preview 工具（HeadlessPlatform + ManualUIClock + SoftwareRenderBackend + `host.Root.Diagnostic`） | `tools/Awaf.Preview` 支持 23 个场景、主题 / 强调色 / 尺寸参数，诊断非零即失败；v0.2.1 用其复现并验证了首项文件夹预览卡住问题，v0.4.0 新增 `columns` 与 `media` 场景 |
| xUnit 核心 + 无头 UI 测试，`HeadlessSession` 真实 `SendPointer` / `TypeKey` / `SendText` | `HeadlessApp` + 无头 UI 交互测试；同时修复了 Portal 内 Esc 不冒泡、线程调度器跨会话残留两个实际问题 |
| `scripts/verify.ps1` 构建 + 测试 + 截图门禁 | `scripts/verify.ps1`、`scripts/capture.ps1`、`scripts/publish-aot.ps1`、`scripts/publish-installer.ps1` |
| NativeAOT 单文件发布 | Awaf 已验证 `PublishAot=true`，v0.4.0 产物约 15.4 MB，可独立启动并作为更新助手自替换 |

没有照搬的 Awam 部分：Arc 设计系统、托盘 / 桌宠 / 性能图表 / 服务与启动项等任务管理器功能；Awaf 的 `ArcDesign`
只保留了一个轻量 `Ui` 辅助类。

## 5. 能力对照矩阵

状态记号：✅ 已实现并测试；🟡 部分实现或有明确上限；⏳ 已排期；❌ 暂未实现。

| 能力 | Arke | Awaf v0.4.0 | 目标版本 |
| --- | --- | --- | --- |
| 原生自绘、无边框窗口、自绘窗口按钮 | ✅ | ✅ | — |
| 侧边栏垂直标签页 | ✅ 固定 / 命名 / 工作区 / 侧边 / 顶部 / 标题栏 | 🟡 新建 / 切换 / 关闭 / 固定 / 重命名 / 复制 / 关闭其他 / 会话恢复 | v0.3.x 拆分与工作区、拖拽排序 |
| 主页：收藏 / 最近 / 驱动器 | ✅ 可隐藏分区、手机与网络位置 | ✅ 收藏（导入 Windows 快速访问固定文件夹 / 文件）/ 最近位置 / 最近文件 / 驱动器 / 固定收藏 | v0.3.x 清理与排序 |
| 详细信息 / 图标 / List / Columns / Photos | ✅ 全部 | 🟡 Details + Icons + List + **Columns（Miller 分栏）** + Photos（分页 400） | v0.4.x 虚拟滚动 / 分组 / 列宽记忆 |
| 每文件夹记忆视图 / 排序 / 列宽 | ✅ 祖先继承 | 🟡 按文件夹记忆视图 / 排序 / 方向 + 最近祖先继承（列宽 / 分组待补） | v0.3.x 列宽 / 分组 |
| 排序、分组、文件夹优先 | ✅ 多列排序 + 分组 | 🟡 单列排序 + 文件夹优先 | v0.3.x 分组；v0.4 多列 |
| 实时筛选 + 递归文件名搜索 | ✅ 索引 + 筛选语法 + 内容搜索 | 🟡 即筛 + 递归名称搜索（1,000 条 / 50,000 目录上限） | v0.4 索引、排除目录、内容搜索 |
| 右侧预览 | ✅ 图片 / RAW / PDF / Office / 文本 / 代码 / 归档 / 音视频 | 🟡 图片 / 富 Markdown / 16 类语法高亮 / 文件夹 / ZIP 摘要 / **音视频元数据** / 元数据（PDF / Office / 播放 / 归档内浏览待补） | v0.4.x PDF / 媒体封面 / 更多容器 |
| Quick Look | ✅ 含视频 / 音频播放、缩放、复制文本 | 🟡 居中大预览 + 前后切换 + 打开 + 富 Markdown / 高亮代码 / ZIP 摘要 | v0.3.x 缩放 / 复制 / 媒体 |
| 右键菜单 | ✅ 自有菜单 + Shell 扩展 + More options | 🟡 自有菜单（四宫格 + 分组 + 快捷键提示 + 批量重命名入口） | v0.3 Shell 扩展 |
| 文件操作 | ✅ 并行复制、暂停/恢复、撤销/重做、长路径、Shell 引擎 | 🟡 复制 / 移动 / 新建 / 重命名 / **批量重命名** / 回收站 / 永久删除 / 进度 / 取消 / 撤销 / **安全 ZIP 解压** | v0.4.x 队列 / 重做 / 暂停；7z / TAR；拖放与长路径 |
| 自动刷新 | ✅ 监听 / 索引 | 🟡 当前文件夹 `FileSystemWatcher` 去抖静默刷新（单层；受限目录降级 F5） | v0.3 子目录与大规模降级策略 |
| 属性 / 哈希 / 权限 | ✅ 独立窗口、阻断下载标记、所有者等 | 🟡 属性模态 + SHA-256 + 复制路径 / 资源管理器定位 | v0.3 解除锁定 / 权限 |
| 主题 / 强调色 | ✅ 3 主题 + 强调色 + 背景图 | 🟡 2 主题 + 4 强调色 + 减少动效 | v0.5 背景 / 主题包 |
| 布局编辑器、命令面板、可改键 | ✅ | 🟡 命令面板；快捷键固定 | v0.5 布局编辑器与可改键 |
| 归档 / 远程 / 手机 / WSL / OneDrive | ✅ | ❌ | v0.4 归档 / 远程；后续评估 |
| 多窗口 / 托盘 / 系统集成 / 自动更新 | ✅ | 🟡 内置自动更新（GitHub Releases + SHA-256 + 重启替换 / 失败回滚，需确认）；无多窗口 / 托盘 / Shell 扩展 | v0.4 多窗口 / 托盘 / Shell；v0.5 签名与更新渠道 |
| 可访问性 / 多语言 / 屏幕阅读器 | ✅ 多语言 + NVDA 验证 | ❌ 中文单语；已用语义 role 标记部分控件 | v0.5 双语与屏幕阅读器 |
| 发布形态 | 单 exe / 安装器 / 多平台 | 🟡 NativeAOT 单 exe + Inno Setup 安装器 + GitHub Pages 引导（v0.2.2）已发布并验证；内置自动更新可用，仍为未签名构建 | v0.5 Authenticode 签名 / 更多渠道 |

## 6. 复刻策略与边界

1. **先产品形态、后深度能力**：v0.1 完成端到端可用闭环（浏览 → 选择 → 预览 → 文件操作 → 撤销 → 持久化），
   v0.2 在闭环上叠加实时同步（FileSystemWatcher 去抖静默刷新）与批量重命名（模板 + 两阶段 + 回滚 + 撤销），
   确保每个已宣称能力都有测试或截图证据。
2. **性能提升按瓶颈排序**：Arke 的核心壁垒是「永不等待」。Awaf v0.1 先保证所有磁盘 / 解码 I/O 离 UI 线程，
   v0.2 引入实时同步与批量重命名，v0.3 做虚拟滚动、预览深度与分栏，v0.4 做索引、操作队列、平台集成与远程。
3. **Windows 优先、Core 保持可移植**：`Awaf.Core` 目标 `net10.0`；回收站与已知文件夹在 Windows 下调用
   `Microsoft.VisualBasic.FileIO` / `SHGetKnownFolderPath`，其余逻辑可在其他平台复用。
4. **不做的取巧**：不替换 `explorer.exe`、不写全局文件关联、不引入遥测、不内置网页视图或 WebView 组件、
   不复制 Arke 的图标 / 翻译 / 设计 token、不把 Awam 的任务管理器代码搬进文件管理器。
5. **法务边界**：Arke 为 AGPL-3.0-or-later；Awaf 未链接、未修改、未分发 Arke 代码，只依据公开文档与截图进行
   独立实现，采用 MIT。若未来需要引入任何 AGPL 代码或 Arke 资源，必须单独评估并取得许可。

## 7. 后续研究问题

- **虚拟滚动**：AwAUI 没有内建虚拟列表时，用固定行高 + `DrawingSurface` 或窗口化 `Div` 复用哪种更稳？
  需要配合键盘 `ScrollIntoView` 与屏幕阅读器语义（v0.2 保留分页 + 监听；v0.3 处理虚拟化）。
- **FileSystemWatcher 噪声**：Windows 上一次复制 / 解压会产生大量事件；需要用去抖 + 静默刷新（不重置筛选 /
  选择 / 浮层）+ 大目录降级策略；网络盘监听不可靠时退回手动刷新。
- **索引持久化**：本地文件名索引使用 SQLite / 自定义二进制 / 内存映射文件的取舍；NTFS MFT 需要管理员权限，
  普通用户级扫描索引更现实（v0.4）。
- **Shell 图标与扩展**：`SHGetFileInfo` / `IShellItemImageFactory` 的进程外提取，以及 Shell 扩展菜单宿主崩溃隔离
  的进程边界（v0.3 / v0.4）。
- **AOT 与反射**：继续使用 `System.Text.Json` 源生成；任何新库先验证 NativeAOT 兼容与体积增量。
