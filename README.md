<p align="center">
  <img src="docs/assets/awaf-icon.png" width="112" alt="Awaf 图标" />
</p>

<h1 align="center">Awaf · Orbit through your files</h1>

<p align="center">
  <b>用 C# 15、.NET 10 与 AwAUI 0.3.16 打造的原生 Windows 文件资源管理器。</b><br/>
  以 <a href="https://github.com/Koimsurai/Arke">Koimsurai/Arke</a> 为产品对标，以本地 <a href="https://github.com/mrsealhh/awam">Awam</a> 的 AwAUI 工程路线为参考，从零实现。
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-v0.15.2%20Echo-5ff2e0?style=flat-square" />
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0b8e90?style=flat-square" />
  <img alt=".NET" src="https://img.shields.io/badge/.NET-10%20%2F%20C%2315-512bd4?style=flat-square" />
  <img alt="AwAUI" src="https://img.shields.io/badge/AwAUI-0.3.16-1b6fc9?style=flat-square" />
  <img alt="license" src="https://img.shields.io/badge/license-MIT-22a06b?style=flat-square" />
  <a href="https://mrsealhh.github.io/awaf/"><img alt="GitHub Pages" src="https://img.shields.io/badge/%E9%A1%B9%E7%9B%AE%E4%B8%BB%E9%A1%B5-GitHub%20Pages-5ff2e0?style=flat-square" /></a>
</p>

![Awaf 深色文件视图](docs/assets/screenshot-files-dark.png)

> 项目主页：[mrsealhh.github.io/awaf](https://mrsealhh.github.io/awaf/) · 仓库：[github.com/mrsealhh/awaf](https://github.com/mrsealhh/awaf) · 发布：[Releases](https://github.com/mrsealhh/awaf/releases) · 反馈：[Issues](https://github.com/mrsealhh/awaf/issues)

## 这是什么

**Awaf** 是一个本地优先的 Windows 文件资源管理器：垂直标签页、面包屑路径栏、详细信息与图标视图、
即时预览窗格、Space 快速查看（Quick Look）、命令面板、自有右键菜单，以及一整套键盘操作。

它不是在 Arke 或 Awam 源码上改出来的分支：

- **产品对标 Arke**：研究其公开 README、功能说明、架构文档与截图，复刻「快速浏览 + 右侧预览 + 垂直标签页 +
  自有右键菜单 + 深浅主题 + 命令面板」的产品形态，并规划逐版本补齐性能与平台能力。
- **工程路线参考 Awam**：沿用 code-first AwAUI 组件树、独立样式表、`State<T>` 响应式 Store、后台 I/O +
  代际作废、无头截图渲染器、xUnit 核心/UI 测试与 `verify.ps1` 质量门禁。
- **不包含二者源码或媒体资源**：Arke 为 AGPL-3.0，Awaf 采用 MIT；图标来自项目提供的
  「未来玻璃感轨道文件夹」素材（[`docs/assets/icon-source.png`](docs/assets/icon-source.png)）。

## 下载

前往 **[Releases](https://github.com/mrsealhh/awaf/releases/latest)** 下载最新版本：

| 平台 / 版本 | 发布文件 | 说明 |
| --- | --- | --- |
| Windows 10 22H2+ / 11 (x64) · 最新 **v0.15.2 Echo** · 安装版 | [`Awaf-Setup.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf-Setup.exe) | Inno Setup 安装器：当前用户安装、开始菜单快捷方式、可选桌面图标、标准卸载；默认目录 `%LocalAppData%\Programs\Awaf`，内置自动更新 |
| Windows 10 22H2+ / 11 (x64) · 最新 **v0.15.2 Echo** · 便携版 | [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf.exe) | NativeAOT 单文件便携版（约 17 MiB），无需安装、无需管理员权限；默认开启纯色模式；全局文件索引由独立低优先级 `--index-worker` 进程承载；支持应用内自动更新 |
| 校验与引导 | [GitHub Pages 主页](https://mrsealhh.github.io/awaf/) · [`SHA256SUMS.txt`](https://github.com/mrsealhh/awaf/releases/latest/download/SHA256SUMS.txt) | 下载 / 安装 / 自动更新 / 校验 FAQ；每个 Release 附带 `SHA256SUMS.txt`（也可用页面下载） |
| Windows x64 · 首个版本 v0.1.0 Orbit | [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/download/v0.1.0/Awaf.exe) | 首个公开基础版（初版发布说明见 [docs/releases/v0.1.0.md](docs/releases/v0.1.0.md)） |
| v0.2.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.2.0) | `Awaf.exe` + 11 张截图 + `LICENSE` + `THIRD-PARTY-NOTICES.md` + `SHA256SUMS.txt`（说明见 [docs/releases/v0.2.0.md](docs/releases/v0.2.0.md)） |
| v0.2.1 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.2.1) | `Awaf.exe`、`Awaf-Setup.exe`、12 张截图、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.2.1.md](docs/releases/v0.2.1.md)） |
| v0.2.2 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.2.2) | `Awaf.exe`、`Awaf-Setup.exe`、13 张截图（含更新中心）、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.2.2.md](docs/releases/v0.2.2.md)） |
| v0.3.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.3.0) | `Awaf.exe`、`Awaf-Setup.exe`、15 张截图（含 Markdown 渲染与语法高亮）、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.3.0.md](docs/releases/v0.3.0.md)） |
| v0.3.1 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.3.1) | `Awaf.exe`、`Awaf-Setup.exe`、15 张截图（含新首页主视觉与导入的快速访问）、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.3.1.md](docs/releases/v0.3.1.md)） |
| v0.3.2 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.3.2) | `Awaf.exe`、`Awaf-Setup.exe`、16 张截图（含标签页右键菜单）、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.3.2.md](docs/releases/v0.3.2.md)） |
| v0.3.3 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.3.3) | `Awaf.exe`、`Awaf-Setup.exe`、18 张截图（含列表视图与照片视图）、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.3.3.md](docs/releases/v0.3.3.md)） |
| v0.4.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.4.0) | `Awaf.exe`、`Awaf-Setup.exe`、20 张截图（含分栏视图与媒体预览）、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.4.0.md](docs/releases/v0.4.0.md)） |
| v0.5.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.5.0) | `Awaf.exe`、`Awaf-Setup.exe`、20 张截图、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.5.0.md](docs/releases/v0.5.0.md)） |
| v0.6.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.6.0) | `Awaf.exe`、`Awaf-Setup.exe`、22 张截图（含主题工作室与操作历史）、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.6.0.md](docs/releases/v0.6.0.md)） |
| v0.7.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.7.0) | `Awaf.exe`、`Awaf-Setup.exe`、25 张截图（含极简主题、全局快速搜索、聚合目录）、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.7.0.md](docs/releases/v0.7.0.md)） |
| v0.8.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.8.0) | `Awaf.exe`、`Awaf-Setup.exe`、28 张截图（含内容搜索、归档浏览、背景图）、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.8.0.md](docs/releases/v0.8.0.md)） |
| v0.9.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.9.0) | `Awaf.exe`、`Awaf-Setup.exe`、28 张截图（Shell 图标 / 当前界面）、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.9.0.md](docs/releases/v0.9.0.md)） |
| v0.10.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.10.0) | `Awaf.exe`、`Awaf-Setup.exe`、28 张截图、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.10.0.md](docs/releases/v0.10.0.md)） |
| v0.11.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.11.0) | `Awaf.exe`、`Awaf-Setup.exe`、28 张截图、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.11.0.md](docs/releases/v0.11.0.md)） |
| v0.11.1 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.11.1) | `Awaf.exe`、`Awaf-Setup.exe`、28 张截图、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.11.1.md](docs/releases/v0.11.1.md)） |
| v0.12.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.12.0) | `Awaf.exe`、`Awaf-Setup.exe`、28 张截图、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.12.0.md](docs/releases/v0.12.0.md)） |
| v0.13.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.13.0) | `Awaf.exe`、`Awaf-Setup.exe`、28 张截图、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.13.0.md](docs/releases/v0.13.0.md)） |
| v0.14.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.14.0) | `Awaf.exe`、`Awaf-Setup.exe`、28 张截图、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.14.0.md](docs/releases/v0.14.0.md)） |
| v0.15.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.15.0) | `Awaf.exe`、`Awaf-Setup.exe`、28 张截图、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.15.0.md](docs/releases/v0.15.0.md)） |
| v0.15.1 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.15.1) | `Awaf.exe`、`Awaf-Setup.exe`、28 张截图、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.15.1.md](docs/releases/v0.15.1.md)） |
| v0.15.2 发布资产 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.15.2) | `Awaf.exe`、`Awaf-Setup.exe`、28 张截图、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.15.2.md](docs/releases/v0.15.2.md)） |

> `Awaf.exe` / `Awaf-Setup.exe` 为未签名构建，Windows SmartScreen 首次运行时可能提示确认；校验值见 Release 页面与 `SHA256SUMS.txt`。

## v0.15.2 · Echo：托盘点击稳定 / 托盘右键菜单可重复打开 / 去外层窗体边框（补丁）

- **托盘左键与双击**：`NIN_SELECT` / `NIN_KEYSELECT` / `WM_LBUTTONUP` / `WM_LBUTTONDBLCLK` 统一走幂等的显示并激活动作，重复通知不再 toggle 导致闪烁或误隐藏；托盘菜单中的显式“显示/隐藏窗口”仍保留切换行为。
- **托盘右键菜单**：修复弹窗 root 覆盖主 `UIRoot` 导致关闭菜单后主 Dispatcher 丢失、再次右键只在托盘线程创建窗口抛异常的问题；`RegisterHost` 仅接受主 root，弹窗 root 被忽略，RuntimeMemory 也只绑定主 host，多次打开/点外关闭/重开稳定。
- **主窗体去外层边框**：修复非最大化时扩展客户区仍保留原生缩放边框留白、看起来像“套了一层外框”的问题；`WM_NCCALCSIZE` 在普通态让客户区铺满整个窗口，保留 DWM 阴影/原生缩放/Aero Snap/标题栏原生命中测试与最大化工作区修正；启动时同步保存的逻辑尺寸，避免窗口越开越大。
- **AwAUI 升级至 0.3.16**：`Directory.Packages.props`、About/设置页版本信息与文档同步升级；侧边栏、首页、关于对话框版本号改为读取程序集动态显示，不再写死旧版本。
- **质量**：1073 / 1073 测试通过（新增 `WindowFrameFixTests` 与托盘回归）；Release 0 警告 0 错误；实测无外层边框、DWM 阴影保留、标题栏/按钮/边缘原生命中码与最大化/还原尺寸稳定。

## v0.15.1 · Echo：原生扩展客户区主窗体 / 独立顶层弹出右键菜单（补丁）

- **原生主窗体能力**：主窗体改用 `ExtendClientArea` 原生扩展客户区，恢复 WS_OVERLAPPEDWINDOW 边框、DWM 窗口阴影、Aero Snap、Aero Shake、标题栏拖动、双击最大化与系统菜单；标题栏交互区（导航/搜索/命令/操作按钮/按钮组）保持可点击，最小化/最大化/关闭按钮走原生命中码，最大化按钮悬停支持 Windows 11 Snap Layouts。
- **独立弹出菜单**：文件/空白/位置/标签页右键菜单改为独立顶层弹窗 HWND，不再内嵌主窗体或被裁剪；按实际条目与紧凑/舒适密度计算高度，支持滚动、工作区翻转与边界夹取、Esc/点外关闭、打开后清除另一菜单状态；菜单位置和归属窗口焦点互不干扰。
- **质量**：1068 / 1068 测试通过（新增 8 项 `MenuPopupTests`）；Release 0 警告 0 错误；实测原生阴影、标题栏命中码、双击/按钮最大化、弹窗尺寸/位置/属性动作/Esc/失活关闭通过。

## v0.15.0 · Echo：独立文件索引进程（--index-worker）/ 增量与 stale-while-revalidate / Quick Search 保留状态

- **独立索引进程**：`Awaf.exe --index-worker` 低优先级后台进程，stdin/stdout JSON 协议（ping/status/search/refresh/trim/shutdown），无端口无网络无 UI；主进程通过 `FileIndexWorkerClient` 懒启动、超时/取消、崩溃重启与自动回退，索引内存不占主进程；启动后延迟预热固定盘；释放内存/托盘 idle 通知 worker trim。
- **随查随用**：已有索引即使超过 TTL 也立即返回快照（后台低优先级增量刷新），只有完全无索引时才等待构建；新增 delta 增删改/重命名与脏目录重扫，FileSystemWatcher 去抖增量刷新、溢出回退全量、失败恢复脏目录；worker 缓存 8 roots / 128MB、300s idle trim。
- **Quick Search 不再重置**：关闭保留上次查询/模式/结果/选中并在重开时恢复+静默刷新；新增清空按钮与 `ClearQuickSearchQuery`/`ClearQuickSearchState`；新增 `索引就绪 / 更新中 / 直接扫描` 状态指示。
- **质量**：1060 / 1060 测试通过；Release 0 警告 0 错误。

## v0.14.0 · Helix：自定义卡片托盘与关闭到托盘 / 用完即释放与托盘 idle 内存回收 / 预览窗格拖拽宽度

- **自定义托盘**：参考 Awam 的卡片式右键菜单（状态头/当前目录/标签数/内存占用 + 显示隐藏、快速搜索、任务中心、历史、释放内存、检查更新、设置、退出），悬停/方向键/Enter/Esc/点外关闭；左键切换显示隐藏、双击显示、动态 tooltip、任务栏重建；`CloseToTray` 默认开启，标题栏关闭隐藏到托盘，托盘退出仍真正退出，单实例互斥与命名管道转发保持。
- **用完即释放**：`ReleaseMemoryNow()` 清空全部临时缓存并强 GC/工作集裁剪；隐藏到托盘时停止监听、取消后台任务、释放背景位图与缓存；恢复时按需重建；关闭重浮层、搜索结束、队列清空后合并调度后台 trim。
- **预览窗格拖拽宽度**：左侧拖拽手柄实时调整，220–640px 动态夹取，宽度持久化，`Esc` 取消恢复；单窗格与双栏活动预览均支持。
- **质量**：1043 / 1043 测试通过；Release 0 警告 0 错误。

## v0.13.0 · Apex：列表缓存丝滑切换 / 深度内存回收 / NativeAOT 体积压缩至 17.26 MB

- **切换丝滑**：16 项 / ~8MB / 30s TTL 有界列表缓存；标签切换、后退/前进/最近目录命中缓存即时渲染无 Loading 闪烁，过期或监听变更后台静默刷新；刷新/文件操作/监听/Trim/Dispose 自动失效。
- **深度内存回收**：FileIndexService 热缓存降至 3 roots / 24 MiB；`TrimMemory`/`TrimNow` 清理缩略图/预览、归档与嵌套归档临时缓存、文件夹大小缓存、操作日志快照、已完成任务闭包、待处理 Shell 图标；最小化释放样式背景位图，导航清理预览/归档缓存。
- **体积压缩**：安全 NativeAOT feature switch + Size 优化 + 296px 内嵌图标，`Awaf.exe` **21.48 MB → 17.26 MB（-19.65%）**，安装包同步缩小至 7.84 MB。
- **质量**：1016 / 1016 测试通过；Release 0 警告 0 错误。

## v0.12.0 · Zenith：纯色默认与有样式内存压榨 / Icons·Photos·Columns 大目录虚拟滚动 / 崩溃安全操作日志

- **纯色模式默认开启**：新用户与旧设置缺省默认纯色模式（显式关闭仍保留），重置外观恢复纯色；纯色下跳过背景图/光晕/网格与 Home OrbitArt 绘制面。
- **有样式模式内存优化**：新增 `MemoryBudgetProfile`（Solid/Styled）动态预算；纯色与有样式均下调 Shell 图标、光栅/字形、保留图片、缩略图/预览缓存，模式切换即时收紧缓存并清理样式专属位图/字形；有样式预算较上一版明显收紧。
- **Icons / Photos / Columns 虚拟滚动**：5000 项下 Icons 仅 105 卡片 / 867 节点，Photos 60 卡片 / 642 节点，Columns 根列 36 行 / 488 节点；缩略图只加载可见窗口。
- **崩溃安全操作日志**：原子 JSON 日志、逐项完成记录、启动恢复提示与一键恢复/丢弃清理 `.part`；恢复复用冲突弹窗并跳过已完成项。
- **质量**：997 / 997 测试通过；Release 0 警告 0 错误。

## v0.11.1 · Atlas：文件夹大小显示 / 右键菜单加宽滚动（补丁）

- **双栏分屏**：`Ctrl+\`、工具栏、命令面板与设置开关；副窗格独立路径/历史/列表/选择/预览/面包屑/刷新/上级；活动窗格路由键盘、Quick Look、属性与文件命令；副窗格专属右键菜单；跨窗格拖放文件夹行/背景/面包屑；设置持久化副窗格位置。
- **外部拖出**：从 Awaf 拖出到桌面/资源管理器，释放于窗口外且无内部目标时触发原生 OLE `DoDragDrop`，`CF_HDROP` + `Preferred DropEffect`（默认移动，Ctrl 复制），NativeAOT 安全手写 COM vtable，虚拟/缺失/根目录/重复项过滤。
- **Shell 集成**：HKCU 当前用户右键菜单“在 Awaf 中打开 / 用 Awaf 打开”（文件夹、文件夹背景、文件），可随时取消注册；实验性可还原默认文件夹/驱动器打开命令，自动备份原值并一键恢复；设置页状态与控制；仅 HKCU、不写 HKLM/HKCR、无需管理员权限。
- **质量**：964 / 964 测试通过（新增双栏 6、拖出 10、Shell 集成 12）；28 张截图与 NativeAOT / 安装器重建。

## v0.10.0 · Nova：原生右键菜单 / 跨分区拖放与覆盖提示 / 纯色模式 / 崩溃恢复 / 启动与内存压榨

- **原生右键功能**：文件/文件夹新增打开方式、粘贴到文件夹、发送到（桌面/文档/下载）、复制为路径（带引号）；背景新增查看/排序/属性；侧边栏收藏、已固定文件夹、驱动器与首页卡片/驱动器支持右键位置菜单。
- **跨分区 / 多视图拖放**：拖放目标覆盖侧边栏收藏/已固定/驱动器、首页快速访问/驱动器/最近文件夹、Columns 分栏行与面板；支持面包屑、侧边栏标签、空白背景、边缘自动滚动与资源管理器 WM_DROPFILES 拖入。
- **覆盖提示**：复制/移动/粘贴/拖拽/外部拖入遇到同名冲突弹出替换/跳过/保留两者（可应用到本次操作后续冲突）；文件原子覆盖、目录合并覆盖，覆盖项不提供撤销。
- **纯色模式与更克制的选中样式**、**崩溃安全会话恢复 + 设置备份/还原**、**延后托盘/单实例管道与异步 Shell 图标**、**RuntimeMemory 内存回收策略**。
- **质量**：936 / 936 测试通过；性能/内存回归测试 65 / 65；28 张截图与 NativeAOT / 安装器重建。

## v0.9.0 · Flux：拖放 / 嵌套归档与文档预览 / Shell 图标与回收站 / 托盘与单实例 / 快捷键重映射

- **拖放 + 标签页拖拽排序**：从 Details（含虚拟滚动）/ List / Icons / Photos 拖动单个或多选项目到文件夹行，默认移动、`Ctrl` 复制；
  走现有可暂停队列 / Task Center / Toast 撤销 / 撤销重做；拒绝拖入自身或子目录、同目录移动为空操作、归档 / 回收站视图保护；
  拖拽幽灵 / 目标高亮 / 放置指示器，Esc / 外部释放 / 导航取消。侧边栏标签页拖动重排，活动标签跟随并持久化会话顺序。
- **归档纵深 + 文档预览**：嵌套归档链（`awaf://archive/<outer>!/<inner.zip>!/<dir>`，运行深度上限 8，嵌套缓存 12 项 / 512 MB，
  单嵌套包 ≤256 MB，面包屑 / 前进后退 / Up / Exit / 标签页 / 会话恢复与只读保护）；`.7z` / `.rar` 通过 Windows 自带 `tar.exe`（bsdtar）
  只读浏览与单条目提取（无 shell、10s 超时、32 MB 输出上限、路径校验、`.part` 原子写入；缺失 / 不支持 / 损坏友好提示，整包解压未开放）；
  **PDF 元数据卡片**（版本 / 页数 / 加密 / 标题作者等，≤128 MB 文件、8 MB 首尾扫描）与 **OOXML 预览**（DOCX 段落前 80 段 / 8k 字、
  XLSX 工作表名 + 首表 8×8 单元格、PPTX 页数 + 前 12 标题；2k 条目 / 8 MB 单条目 / 16 MB 总量，禁止 DTD / 外部实体）。
- **Windows Shell 图标 + 回收站虚拟视图**：`SHGetFileInfoW` + `GetDIBits` 真实图标用于文件行 / 侧边栏 / 驱动器 / 首页瓦片，
  512 项 / 8 MB 有界 LRU + 负缓存，失败回退矢量图标，可设置关闭（默认开）；回收站 `awaf://recycle` 虚拟视图扫描固定盘
  `$Recycle.Bin\<SID>\$I/$R`，侧边栏入口与计数、原位置 / 删除时间 / 大小列、过滤排序、预览 / 属性、**还原 / 永久删除 / 清空**（确认、无撤销）、
  只读保护、历史 / 标签页 / 会话恢复；测试仅清理测试创建的项，不触碰真实用户回收站。
- **托盘 / 单实例 / 窗口会话**：原生 Win32 托盘图标（`Shell_NotifyIconW` v4、`TaskbarCreated` 重建、原生菜单：显示 / 快速搜索 / 任务中心 / 历史 / 检查更新 / 退出，
  左键显示窗口）；可选最小化到托盘；命名管道单实例激活转发路径到已运行窗口（当前用户、无端口、`--new-instance` 旁路、`--mcp` / `--cli` / `--apply-update` 仍旁路）；
  窗口位置 / 尺寸 / 最大化持久化（宽 1120–4096、高 700–4096、标题条可见、支持负坐标多屏）；清除最近位置与文件入口。
- **快捷键重映射 + 可访问性**：36 个核心操作快捷键设置、录制捕获、冲突 / 非法 / 保留键拦截、单项 / 全部重置、持久化；
  F1 帮助 / 快捷键列表 / 工具提示动态标签；固定旧别名（`Ctrl+Shift+P`、`Ctrl+Shift+Z`、`Backspace`）。根 / 搜索 / 列表行 / 标签页 / 状态栏 / 对话框 /
  浮层补充 `role` / `aria-label` / `aria-selected` / `aria-live` 等语义与完整 `focus-visible` 样式。
- **质量**：**782 / 782** 测试通过（v0.8.0 629 + 153 新增：拖放排序 35、归档纵深 / 文档 33、托盘 / 会话 36、Shell / 回收站 18、快捷键 / 可访问性 31）；
  无头场景 **30 深 + 4 浅** 零诊断；28 张截图（Shell 图标默认开启后的当前界面）；实测已发布 v0.8.0 → v0.9.0 自动更新、安装器 0.9.0 静默安装 / 卸载通过；
  NativeAOT 19.67 MB / 安装器 8.27 MB；诚实备注：新增 Shell 图标缓存 / 托盘 / 单实例 / 更多 UI 状态使首页启动约 176–578 ms、3 秒约 91.9–94.7 MB WS / 61.3–65.1 MB 私有
  （v0.8.0 为 153–218 ms、85.4 / 56.0 MB），下一轮将继续回收启动与常驻占用。

## v0.8.0 · Surge：虚拟滚动 / 全文内容搜索与保存筛选 / 归档内浏览 / 工作区背景图 / 内存压榨

- **大目录虚拟滚动**：Details / List 超过 120 项后只渲染可视窗口 + 8 行过扫描（上限 120 行），上下 spacer 保留完整滚动高度；
  10k 行仅 **34 个行节点 / 710 个后代**（旧实现固定构建 400 行）；键盘 Home/End/PageUp/PageDown/Ctrl+A、搜索、聚合库、密度与窗口尺寸变化全部兼容；
  Icons / Photos / Columns 保留原有分页与 `VisibleLimit` 行为。
- **全文内容搜索 + 保存智能筛选**：新增 `ContentSearchService` 有界流式扫描（多词 AND、引号短语、`type:/ext:/size:/modified:` 混合筛选、
  UTF-8 / UTF-16 BOM、跳过二进制 / 媒体 / 归档 / 可执行、行列号 + 约 120 字符摘要高亮；默认 8 MB 文件 / 512 KB 扫描每文件 / 128 MB 总量 / 5 万条目；
  300 小文件约 60 ms）；快速搜索新增“文件名 / 内容”模式切换（`quick-search-mode-btn` / `Ctrl+Tab`、180ms 防抖、过期取消、扫描进度/用时/截断）；
  预设保存 / 应用 / 删除（内联保存栏、最多 20 条）；MCP 第 7 工具 `awaf_search_content` 与 CLI `search-content --root ... --json`。
- **归档内只读浏览**：ZIP / TAR / TAR.GZ / TGZ 可作为虚拟目录进入主文件区，嵌套目录、面包屑、前进后退、标签页 / 会话恢复、过滤排序；
  归档内条目经有界临时缓存（16 项 / 32 MB，预览 ≤32 MB / 打开 ≤256 MB，原子写入、淘汰 / 退出清理）支持预览 / Quick Look / 系统打开；
  整包安全解压到同级唯一文件夹并保留 Toast 撤销；虚拟视图严格只读、地址栏锁定、写操作提示禁用、归档文件字节不变。
- **工作区背景图**：主题工作室新增本地背景图路径 + 15 / 30 / 45 / 60% 透明度、应用 / 清除、状态与缩略图；PNG / JPEG / WebP / BMP ≤16 MB
  （≤16384 px 维度 / 48 MP），完整解码校验、单张缓存按路径+大小+mtime 失效；默认关闭保持既有 DOM；深浅与极简主题带可读性遮罩；
  16 项 / 32 MB 有界缓存、`ResetAppearance` 清除。
- **内存与启动压榨**：`UiIcons` 99 个 SVG 改为线程安全按需 `Lazy` 解析（首次访问分配 812 → 28 KiB）；`FileIndexService` 热缓存新增
  **64 MiB 字节预算**（8 根 + LRU + 跳过过大索引）；缩略图 / 预览预算降至 **32 / 16 / 32 MiB、96 / 48 / 12 项**，缩略图 CTS 惰性创建；
  最小化触发 `TrimMemory()`（图片缓存 + 索引缓存）；离开聚合目录清理 `_libraryOrigins`；监听缓冲 32 → 16 KiB；Shell 地点 / 驱动器 TTL 缓存。
  实测：首页启动到窗口 **153–218 ms**、3 秒后工作集约 **85.4 MB / 私有 56.0 MB**（v0.7 同脚本 88.7 / 61.4 MB）；demo 文件夹约 90.1 / 60.1 → 88.6 / 58.5 MB。
- **质量**：**629 / 629** 测试通过（v0.7 507 + 122 新增：内容搜索 30、互操作 2、背景图 22、虚拟滚动 22、归档浏览 28、内存 18）；
  无头场景 **30 深 + 4 浅** 零诊断；**28 张截图**（新增 `content`、`archivebrowse`、`backdrop`）；实测已发布 v0.7.0 → v0.8.0 自动更新、
  安装器 0.8.0 静默安装 / 卸载、发布二进制 `search-content` 3 条命中与 MCP 7 工具 / `awaf_search_content` 调用通过；热索引 12k **0.407 ms**、
  过滤 **0.24 ms**、20 万条未命中 **1.441 ms**。

## v0.7.0 · Focus：极简主题 / Everything 级检索引擎 / 全局快速搜索与 MCP / 聚合目录 / Quick Look 查找定位

- **极简主题（`minimal` · 极简）**：第六套主题预设，深色石墨墨黑 / 浅色暖纸双主题；去除背景光晕、网格、渐变按钮和彩色洗色，采用中性石墨强调色与低对比装饰，保留清晰焦点环与可读性；
  仍支持显式自定义强调色覆盖；主题工作室 6 卡片直接切换与持久化。
- **Everything 级检索引擎**：`FilenameIndex` 预计算不可变扁平大写字符缓存（连续 `char[]` + 偏移表，`.awafidx` v1 兼容），
  `SearchIndexEngine` 基于 `ReadOnlySpan<char>` 顺序向量化匹配与编译后结构化过滤；12k 热查询 **1.36 → 0.48 ms**、分配 **372 → 138 KB**；
  100k/200k 合成索引扫描型查询提升约 **3–8×**（200k 未命中 9.16 → 1.74 ms、200k CJK 17.9 → 3.68 ms、100k 多词选择性 6.0 → 0.79 ms）；
  缓存约名称字符数的 1.10×（200k 约 8.4 MiB）。
- **全局快速搜索 + 只读 MCP / CLI**：`Ctrl+Shift+S` 快速搜索浮层（固定磁盘或自定义根，索引热缓存、120ms 防抖、过期查询取消、进度/耗时/根状态、
  结果匹配高亮、`↑↓ Enter` 打开 / `Ctrl+Enter` 定位 / `Esc` 关闭）；MCP 新增 `awaf_global_search`（6 个只读工具；`use_index` 只读复用新鲜索引，
  不建不写）；CLI 新增 `--cli [--json] search-all <query> [--root DIR]... [--max N] [--hidden] [--no-index]`。
- **自定义聚合目录**：下载 / 文档 / 图片 / 音乐 / 视频 五类聚合库，每类可启用/停用并配置多来源目录（Windows 已知文件夹默认，规范化去重上限 16）；
  聚合视图递归汇总文件（分类过滤：下载全部、文档文档类、图片图片、音乐音频、视频视频），20k 匹配 / 200k 扫描 / 深度 16 上限，
  `来源位置` 列区分同名文件，预览 / Quick Look / 属性 / 重命名 / 删除 / 复制剪切操作真实路径，虚拟视图写操作安全禁用，监听自动刷新；
  设置 → “聚合目录” 管理来源、添加校验、移除与重置。
- **Quick Look 内容查找定位**：`Ctrl+F` 打开查找栏，匹配计数（`当前/总数` / 无匹配 / 不可搜索），`Enter` / `Shift+Enter` / `F3` / `Shift+F3` 上下跳转，
  `Esc` 先关查找栏再关 Quick Look；纯文本 / 代码逐行高亮、Markdown 渲染块高亮当前命中并通过布局后计算调用 `ScrollController.JumpTo` 滚动定位；
  输入时不会误触发缩放 / 关闭快捷键。
- **质量**：**507 / 507** 测试通过（v0.6.0 389 + 118 新增：极简 6、引擎 19、快速搜索 17、MCP/CLI +8、聚合目录 37、Quick Look 查找 31）；
  无头场景 **27 深 + 4 浅** 零诊断；**25 张截图**；实测已发布 v0.6.0 → v0.7.0 自动更新、`Awaf-Setup.exe` 静默安装 / 卸载与发布二进制
  `--cli search-all` / `--mcp awaf_global_search` 通过；启动到首个窗口 231–324 ms，3 秒后首页工作集约 88.7 MB / 私有 61.4 MB
  （较 v0.6.0 约 +6 MB，来自搜索缓存 / 快速搜索 / 聚合与查找状态；均有界）。

## v0.6.0 · Prism：主题工作室 / 历史与重做 / 格式广度 / 本机只读 MCP 与 CLI

- **主题工作室**：5 套主题预设（极光 / 午夜 / 森境 / 暮霞 / 石墨，深浅主题各有背景、光晕、面板与边框色），
  自定义强调色 `#RRGGBB` 实时生效（动态样式表派生 hover / ink / soft / border / selected / glow 全套 token，根与所有浮层同步），
  玻璃不透明度 60 / 75 / 85 / 100%，界面密度舒适 / 紧凑；实时预览、持久化与一键恢复；主题工作区截图见下。
- **操作历史 + 真重做**：完整重做栈（`Ctrl+Y` / `Ctrl+Shift+Z`）覆盖新建文件夹 / 文件、单个与批量重命名、复制、移动、
  移到回收站（新增可撤销的回收站 `$I/$R` 还原）、解压到子文件夹与压缩归档；`Ctrl+Shift+O` 或状态栏“历史”打开历史面板，
  分栏显示可撤销 / 可重做栈、类型图标、详情、时间与状态；栈上限 24 + 24、历史快照 60 条，冲突 / 源丢失安全失败并保留条目。
- **格式广度**：新增 **TAR / TAR.GZ 压缩创建**（USTAR + PAX 长路径 / Unicode、保留空目录、跳过重解析点、`.part` 原子落盘、
  进度 / 取消 / 暂停队列、唯一命名、Toast 撤销，右键与命令面板入口）；`.tar/.tar.gz/.tgz` 摘要预览；音频 / 视频新增
  **Ogg Vorbis / Opus 与 MKV / WebM** 有界元数据解析（时长、编码、分辨率、采样率、声道、标签）。
- **本机只读 MCP / CLI**：`Awaf.exe --mcp` 通过 stdio JSON-RPC 暴露 5 个只读工具（目录列表、搜索、文件信息、读取文本、归档清单）；
  `--cli [--json] list|search|info|read|archive` 命令行查询；默认关闭、不监听端口、不初始化 UI / 设置、不修改用户文件，
  NativeAOT 单文件直接可用。
- **焦点修复**：根焦点引用统一到 `store.AppRootRef`，关闭对话框 / Quick Look 后的键盘焦点与全局快捷键恢复稳定。
- **质量**：**389 / 389** 测试通过（新增 111：主题 24、历史 / 重做 28、格式 24、MCP/CLI 35）；无头场景 **24 深 + 4 浅** 零诊断；
  22 张截图；NativeAOT 16.33 MB、安装器 7.43 MB；实测已发布 v0.5.0 → v0.6.0 自动更新、`Awaf-Setup.exe` 静默安装 / 卸载、
  发布二进制 `--cli --json list` 与 `--mcp` 握手通过。启动到首个窗口 114–141 ms；3 秒后首页工作集约 82.7 MB / 私有 55.3 MB
  （较 v0.5.0 约 +3.6 MB，用于主题 / 历史 / 格式与互操作层）。

## v0.5.0 · Flow+：智能搜索 / 操作队列 / 归档 / 性能

- **智能搜索与持久化文件名索引**：搜索框支持 `type:` / `ext:` / `size:` / `modified:` 过滤语法（中英文别名、范围、日期与相对天数），
  持久化索引缓存于 `%LOCALAPPDATA%\Awaf\index`（带校验、TTL 重建、坏文件回退）；内存热缓存最多保留 8 个根索引并校验文件戳。
  搜索横幅显示索引进度、`索引命中`、过滤标签与警告。
- **操作队列 + Task Center**：复制 / 移动 / 删除 / 解压 / 压缩进入可暂停队列（`Ctrl+Shift+J` 或状态栏“任务”打开任务中心）；
  支持单任务 / 全部暂停恢复、取消、失败重试、清除已完成与 30 条历史；底层流式复制 / 解压每块检查暂停门，暂停真正停止磁盘写入，
  取消立即唤醒并清理当前 `.part`。
- **归档工作流**：`ZIP / TAR / TAR.GZ / TGZ / GZ` 安全解压 + **压缩为 ZIP**（右键 / 命令面板）；防路径穿越、特殊条目跳过、
  冲突策略、进度 / 取消、Toast 撤销新压缩包。
- **Quick Look 体验**：图片缩放 50%–400%（按钮 / `+` `-` `0`）、复制文本（`Ctrl+C` / `preview-copy-text` / `ql-copy-text`）、
  复制路径、PageUp/Down/Home/End 滚动与关闭后焦点恢复。
- **性能与内存专项（同基准实测）**：`FileSystemEnumerable` 零临时对象枚举让 12k 平铺目录 **42.9 → 27.9 ms**、分配 **-20%**；
  索引热查询 **4.8 → 1.36 ms**、分配 **-85%**；带过滤索引查询 **3.1 → 0.30 ms**、分配 **-99.6%**；缩略图 / 预览图缓存改为
  有界 LRU（解码缩略图 120 项 / 48 MiB、待解码 64 项 / 24 MiB、预览图 16 项 / 64 MiB、失败 512 项），并发读取限制 4，
  支持代际取消与视图切换清理；实测启动到首个窗口约 183 → 176 ms（稳态 170–186 ms 同一量级，无实质回退；首次冷启动约 374 ms）、
  3 秒后首页工作集约 78.3 → 79.1 MB（新增功能带来约 0.8 MB 常驻增量，缩略图 / 预览缓存具备硬上限）。
- **质量**：**278 / 278** 测试通过（较 v0.4.0 新增 119 个）；无头场景 **23 深 + 4 浅** 零诊断；实测已发布 v0.4.0 → v0.5.0
  自动更新、`Awaf-Setup.exe` 静默安装 / 卸载通过。

## v0.4.0 · Flow：分栏视图 / 安全 ZIP 解压 / 媒体元数据

- **Columns 分栏视图（`Ctrl+5`）**：第五种视图。左侧当前文件夹列表 + 右侧逐级展开的子文件夹列（异步加载，最多 5 列、每列
  200 项，带加载 / 空 / 错误 / 截断状态）；可在子列中选中文件预览、右键与空格预览，双击文件夹导航并重置列；支持搜索、
  文件夹视图记忆 / 最近祖先继承与设置五选一默认视图。
- **安全 ZIP 解压**：`ArchiveService` 防 Zip Slip（越界 / 绝对路径 / `..` 条目跳过并报告）、条目数与总大小上限、冲突策略
  （自动重命名 / 覆盖 / 跳过）、进度 / 取消、`.part` 原子落盘与失败清理；右键 ZIP 或命令面板可“解压到子文件夹”
  （刷新并选中新目录，Toast 一键撤销删除）或“解压到当前文件夹”（冲突自动改名）。
- **音频 / 视频元数据预览**：内置无依赖有界解析器支持 WAV / MP3 / FLAC / MP4（含 M4A / M4V / MOV）：时长、分辨率、
  视频 / 音频编码、码率、采样率、声道与标题 / 艺术家 / 专辑 / 年份；预览窗格与 Quick Look 以媒体卡片呈现；不加载媒体正文，
  损坏或不支持容器给出清晰提示。
- **质量**：**159 / 159** 测试通过（新增 10 个解压、10 个媒体、6 个分栏及 1 个无头 ZIP 解压 UI 流程测试）；
  **23 深 + 4 浅** 无头场景零诊断（新增 `columns`、`media` 场景与截图，共 20 张）；实测已发布 v0.3.3 → v0.4.0 自动更新与
  `Awaf-Setup.exe` 静默安装 / 卸载通过。

## v0.3.3 · 列表视图与照片视图

- **列表视图（`Ctrl+3`）**：紧凑多列列表，每行显示类型着色图标、文件名与类型提示（搜索时显示所在位置）；预览窗格
  打开时每行 228 px、自动换行成多列，隐藏预览后可显示更多列；右键、空格、方向键与选中样式和其他视图一致。
- **照片视图（`Ctrl+4`）**：212 px 大卡片 + 148 px 封面缩略图，图片复用既有的有界异步缩略图管线（≤16 MB）并以
  `object-fit: cover` 呈现；文件夹与非图片文件回退为类型图标色块 + 扩展名角标，卡片显示类型与大小；选中时强调色描边。
- **四种视图统一**：工具栏分段按钮（详细信息 / 图标 / 列表 / 照片）、`Ctrl+1..4` 与命令面板均可切换；设置 “默认视图”
  改为四选项分段，`DefaultView` 与按文件夹 `FolderViews` 均支持 `list` / `photos` 并继承最近祖先；详细信息与列表不加载缩略图。
- **质量**：**132 / 132** 测试通过（新增列表 / 照片持久化与真实无头 UI 切换 / 指针选择 / `Ctrl+1`、`Ctrl+4` 流程）；
  **20 深 + 4 浅** 无头场景零诊断（新增 `list`、`photos` 场景与截图）；实测 v0.3.2 → v0.3.3 自动更新与安装器静默安装 / 卸载通过。

## v0.3.2 · 标签页管理

- **标签页右键菜单**：在侧边栏标签上右键，弹出以标签标题为标题的菜单：**重命名标签页… / 复制标签页 / 固定或取消固定 /
  关闭其他标签页 / 关闭标签页**；只有单个标签时“关闭其他标签页”禁用；`Esc`、点击遮罩或执行动作都会关闭，焦点回到工作区。
- **重命名标签页**：提示框预填当前名称，自定义名称去掉首尾空格、限制 48 字符并持久化到 `settings.json`；留空或输入自动
  标题（主页 → “主页”，文件夹 → 文件夹名）可恢复默认标题，修改后侧边栏即时更新并 Toast 确认。
- **复制标签页**：在原标签后插入副本，保留位置、自定义标题与固定状态并切换到副本；原标签不受影响，两者可各自命名 / 固定。
- **命令面板**：新增“重命名当前标签页”“复制当前标签页”“固定 / 取消固定当前标签页”（标题随当前状态变化）与
  “关闭其他标签页”，支持中英文关键字搜索。
- **质量**：**130 / 130** 测试通过（新增 Store 流程测试与无头 UI 右键菜单 → 重命名 → 复制 → 固定 → 关闭 → Esc 测试）；
  **18 深 + 4 浅** 无头场景零诊断（新增 `tabs` 场景与截图）；实测已发布 v0.3.1 经更新助手升级到 v0.3.2 成功，
  `Awaf-Setup.exe` 静默安装 / 卸载复测通过。

## v0.3.1 · 首页主视觉重做与 Windows 快速访问导入

- **首页主视觉重做**：去掉原先手绘的厚重蓝色圆球、文件夹色块与粗白箭头，改为以真实应用图标（内嵌 512 px 素材）为中心的
  悬浮玻璃舞台：细轨道弧线、柔光、两颗四角星与两枚功能胶囊（“实时同步 · 静默刷新”“Markdown · 语法高亮”）。弧线与光点
  配色随深 / 浅主题自适应，浅色下不再出现发白的线条；旧的文件夹绘制代码已移除。
- **导入 Windows 快速访问**：自动读取资源管理器快速访问命名空间（`shell:::{679f85cb-0220-4080-b29b-5540cc05aab6}`）中
  固定的文件夹与文件，按资源管理器顺序排在“收藏”网格前部（桌面 / 下载 / 文档 / 图片保留原有图标与 ID；音乐 / 视频随后）。
  固定文件按类型显示图标，点击会定位到所在文件夹并选中；虚拟项（如“此电脑”）与相对 / 空路径会被忽略。
- **实现方式（NativeAOT 可用）**：`ShellPlaces.QuickAccess.cs` 使用原生 PIDL 遍历（`SHParseDisplayName` → `SHBindToObject`
  → `EnumObjects` → `IEnumIDList::Next` → `ILCombine` + `SHGetNameFromIDList`），通过虚表函数指针调用，不依赖运行时
  COM Interop（NativeAOT 不支持）；结果缓存 60 秒，任何失败都静默回退到原有六个已知文件夹。
- **界面细节**：收藏标签过长时省略并保留完整名称 / 路径提示；首页快速访问只展示前 8 项并提示其余位置在侧边栏收藏与
  `Ctrl+K` 中；命令面板仍保留 `place:downloads` 等原有条目 ID。
- **质量**：**128 / 128** 测试通过（新增快速访问合并顺序、去重、非法路径、文件图标映射与系统读取兜底测试）；
  **17 深 + 4 浅** 无头场景零诊断；NativeAOT 控制台验证可读出 10 个快速访问项并合并为 12 个位置；实测已发布
  v0.3.0 经更新助手升级到 v0.3.1 成功，`Awaf-Setup.exe` 静默安装 / 卸载复测通过。

## v0.3.0 · Lens 预览深度

- **富 Markdown 渲染**：选中 `.md` / `.markdown` / `.mdx` 后不再显示原始文本，而是按文档结构渲染标题（H1–H6）、段落、
  引用、无序 / 有序 / 嵌套 / 任务列表、表格、分隔线与围栏代码块（`` ``` `` / `~~~`，支持语言提示）；行内支持粗体、
  斜体、粗斜体、删除线、行内代码、链接与自动链接、转义字符、图片占位提示；原始 HTML 仅作为纯文本显示，不执行任何内容。
  预览窗格最多渲染 24 个块、代码块 32 行；Quick Look 最多 360 个块、代码块 160 行，超出时给出明确提示。
- **源码 / 配置语法高亮**：新增无外部依赖的分词器，支持 C#、JavaScript、TypeScript、JSON、XML、HTML、CSS、Python、
  PowerShell、SQL、Go、Rust、Java/Kotlin、C/C++、Shell 与 YAML；关键字、类型、字符串、注释、数字、属性、函数与运算符
  使用独立配色（深 / 浅主题各一套）。预览窗格显示前 26 行，Quick Look 显示前 600 行并自动换行、带行号；普通文本保持原样。
  所有分词都保持逐字符原文（拼接 token 等于原始行），多行块注释与 Python 三引号字符串跨行正确着色。
- **按文件夹记忆视图与排序**：每个文件夹记住视图模式（详细信息 / 图标）、排序列（名称 / 修改时间 / 类型 / 大小）与升降序，
  保存于 `settings.json` 的 `FolderViews`（大小写不敏感、键规范化、最多 128 条、加载时清理非法项）。没有单独设置的
  子文件夹沿父级向上继承最近已保存祖先的视图与排序；未命中任何记忆时沿用当前设置。设置 → 浏览 → “文件夹视图记忆”
  显示已记住数量并可“清除记忆”（当前视图不变）。旧版设置文件无痛升级。
- **质量**：**125 / 125** 测试通过（新增 33 个 Markdown / 语法高亮 / 文件夹记忆用例）；无头场景 **17 深 + 4 浅** 零诊断
  （新增 `markdown`、`code` 场景与截图）；实测已发布 v0.2.2 经更新助手升级到 v0.3.0 成功（退出码 0、目标 `0.3.0.0`、
  新进程存活、备份与暂存清理），`Awaf-Setup.exe` 静默安装 / 卸载复测通过。

## v0.2.2 · 自动更新与 GitHub 引导

- **软件更新中心**：启动约 3 秒后自动查询 GitHub Releases 最新稳定版（可关闭，`--no-update-check` 可临时禁用）；
  也可在 **设置 → 软件更新与 GitHub**、**关于**、命令面板（`Ctrl+K` → “检查更新” / “打开发布页面” / “打开项目主页” / “打开 GitHub 仓库”）
  手动检查。发现新版本**不自动安装**：标题栏出现更新按钮，Toast 提示“查看更新”，由用户确认下载。
- **安全下载与校验**：仅从 GitHub HTTPS 资产地址下载 `Awaf.exe` 到 `%LocalAppData%\Awaf\updates\`，流式进度、可取消、
  160 MB 上限；优先读取 Release 资产 `digest`（`sha256:…`），缺失时回退 `SHA256SUMS.txt`，无校验信息或 SHA-256 不一致
  立即删除文件并拒绝更新。GitHub 超时 / 限流 / 返回异常时保持当前版本可用并给出中文说明。
- **一键重启安装与回滚**：已校验的新版本以更新助手模式运行（`--apply-update <旧PID> <目标路径>`），等待旧进程退出后
  备份当前 `Awaf.exe`、替换并复查 SHA-256、启动新版本；若新版本在 2.5 秒宽限期内非零退出或无法启动，自动恢复备份并
  重新启动旧版本。过程写入 `%LocalAppData%\Awaf\update.log`。便携版与默认当前用户安装版可应用内更新；`dotnet run`
  等开发方式仅下载校验并提示手动运行；受保护目录无写权限时保留旧版本。
- **跳过版本**：“跳过此版本”只抑制该版本的启动提示（手动检查仍可安装），可在 Toast / 更新对话框恢复；持久化为
  `SkippedUpdateVersion`。
- **GitHub 页引导**：首页新增“开源协作 · GitHub 发布与引导”条带（项目主页 / Releases / GitHub 仓库）；设置新增
  “软件更新与 GitHub”区块（自动检查开关、版本状态、检查更新 / GitHub Releases / GitHub 主页）；关于新增检查更新、
  GitHub 仓库、项目主页；更新对话框提供打开发布页与 GitHub 主页。所有外链按钮通过默认浏览器打开，且仅允许
  `github.com` 与 `mrsealhh.github.io` 的 HTTPS 地址。
- **GitHub Pages 项目主页**：[mrsealhh.github.io/awaf](https://mrsealhh.github.io/awaf/)（源文件 `docs/index.html`）：
  下载入口、更新流程、截图库、能力总览、带校验值的下载卡片与安装 / 更新 / 校验 FAQ。
- **质量**：**92 / 92** 测试通过（新增 14 个更新相关测试，含真实无头界面打开更新中心 → 假 GitHub 下载 → Ready 流程），
  无头场景 **15 深 + 4 浅** 零诊断（新增 `update` 场景与截图）；用已发布的 v0.2.1 实测升级到 v0.2.2：助手退出码 0、
  目标文件替换为 `0.2.2.0`、备份 / 暂存清理、新进程成功启动；`Awaf-Setup.exe` 静默安装 / 卸载复测通过。

## v0.2.1 · 产品化修订（预览修复 / ZIP / 安装器）

- **修复：首个自动选中项一直显示“正在准备预览…”**。根因不是预览服务本身，而是异步续体线程：真实应用没有 `SynchronizationContext`，
  `Task.Run` 之后的代码在线程池继续执行，`Listing.Value` 的状态写入只是**排入** UI 调度器；在同一段代码里立即调用
  `RefreshPreviewForSelection()` 时，`Listing.Peek()` 还是旧列表，首项选择被过滤成 0 项，预览状态被清空，随后 UI 读到新列表时
  就永远停在“正在准备预览…”。新增 `AwafStore.UiThread.cs`（`RunOnUiAsync` / `AwaitOnUiAsync` / `SwitchToUiThread`），
  所有目录枚举、预览、搜索、哈希、缩略图与文件操作在 await 后都先切回 UI 调度器再读写响应式状态；`E:\` 等磁盘根目录与
  演示目录首项文件夹预览现已即时完成，并增加无头 UI 回归测试。
- **新：ZIP 压缩包摘要预览**。选中 `.zip` 后显示条目数、解压后大小、压缩数据大小、压缩比与条目列表（文件夹 / 类型图标 / 大小）；
  窗格列出前 6 项，Quick Look 可看前 24 项并提示完整条目数；损坏 ZIP 与超过 1 GB 归档给出明确说明，不执行解压，不修改归档。
- **新：产品化分发**。新增 `installer/Awaf.iss`、`scripts/publish-installer.ps1` 与 `Awaf-Setup.exe`：当前用户安装、开始菜单 /
  可选桌面快捷方式、LICENSE 与第三方声明随包、标准卸载；补全 exe 的程序集元数据（Product / Description / Company / Copyright）。
  安装器已实测静默安装与静默卸载，目录无残留。
- **打磨**：文件夹预览说明不再重复条目计数；ZIP 预览元数据补充条目 / 解压后 / 压缩数据；发布/验证脚本与 CI 纳入 `archive` 场景。
- **质量**：**78 / 78** 测试通过（新增首项文件夹预览回归、ZIP 条目与超限测试、ZIP 预览 + Quick Look UI 流程），
  无头场景 **14 深 + 4 浅** 全部零诊断，NativeAOT 与安装器版本信息 `0.2.1.0`。

## v0.2.0 · Pulse 新增

- **实时同步**：`FileSystemWatcher` 监听当前文件夹，320ms 去抖后**静默刷新**——保留当前筛选、搜索、选择、预览与浮层，
  不把用户正在使用的界面重置；状态栏显示“实时同步”指示灯。隐藏 / 系统文件在未开启显示时不会触发刷新；受限目录或
  网络共享监听失败会自动降级为手动 `F5`；自身复制 / 移动任务进行中时延迟刷新，避免列出半成品。
- **批量重命名**：多选后按 `F2`（或右键快捷动作 / 命令面板），使用模板 `{name}`（原名）、`{n}` / `{nn}`（序号，最多 6 位补零）、
  `{ext}`（扩展名）；未写 `{ext}` 时自动保留原扩展名。先整体校验模板、非法字符与目标冲突，再采用
  「原路径 → 临时名 → 目标名」两阶段改名，批次内互换 / 重排安全，任何一步失败自动回滚；成功后 Toast 可一键撤销。
- **质量**：测试增至 **73 / 73**（新增文件监听静默刷新、筛选保留、批量重命名成功 / 冲突 / 回滚保护 / 撤销、真实 `F2` UI 流程），
  无头场景新增批量重命名对话框；`CHANGELOG.md` 记录完整变更。

## v0.2.0 已实现能力（含 v0.1.0 基础）

| 模块 | 能力 |
| --- | --- |
| **浏览** | 真实文件夹读取（后台线程）、面包屑路径栏（点击空白或 `Ctrl+L` 直接编辑）、后退 / 前进 / 上一级、刷新、文件夹优先、自然排序、按名称 / 修改时间 / 类型 / 大小排序、当前位置即时筛选、隐藏文件开关、扩展名显示开关、快捷键打开地址与驱动器 |
| **标签页** | 侧边栏垂直标签页、新建 / 切换 / 关闭、固定、**右键菜单重命名 / 复制 / 固定 / 关闭其他**、关闭最后一个标签时回到主页、会话恢复（标签、自定义标题、活动标签、固定收藏、最近位置、主题、排序、视图、文件夹视图记忆） |
| **首页** | 轨道主题主视觉（真实应用图标 + 细轨道弧线 + 功能胶囊 + 深浅主题自适应）、快速访问（Windows 快速访问置顶 + 已知文件夹，首页展示前 8 项）、最近访问与最近文件、驱动器容量总览、已固定文件夹、快捷键提示 |
| **视图** | 五种视图：详细信息表格、图标网格、**列表视图（紧凑多列）**、**照片视图（大缩略图画廊）**、**Columns 分栏视图（Miller 分栏，逐级展开最多 5 列）**；`Ctrl+1..5`、工具栏与命令面板切换；按文件夹记忆视图 / 排序 / 方向；大目录按 400 项分页并可继续加载 |
| **预览** | 右侧预览窗格：PNG / JPEG / GIF / WebP / BMP / ICO 图片与尺寸、**富 Markdown（标题 / 列表 / 任务 / 引用 / 表格 / 代码块）**、**16 类源码 / 配置语法高亮**、**WAV / MP3 / FLAC / MP4 / Ogg / Opus / MKV / WebM 音视频元数据卡片（时长 / 分辨率 / 编码 / 码率 / 采样率 / 声道 / 标签）**、纯文本、文件夹摘要、**ZIP / TAR / TAR.GZ / TGZ 摘要**、不可预览提示；带类型、大小、时间、位置与链接目标元数据 |
| **Quick Look** | `Space` 打开居中大预览，左右方向键切换，`Enter` 打开，`Space` / `Esc` 关闭；**图片缩放 50%–400%（`+` `-` `0` 与工具栏按钮）**、**复制文本（`Ctrl+C` / 按钮）**、复制路径、PageUp/Down/Home/End 滚动、关闭后自动恢复工作区焦点 |
| **搜索** | 输入即筛选当前文件夹；`Enter` 后台递归搜索子文件夹；**智能过滤语法 `type:` / `ext:` / `size:` / `modified:`**（中英文别名、范围、日期与相对天数）；**持久化文件名索引 + 内存热缓存**（`%LOCALAPPDATA%\Awaf\index`，10 分钟 TTL，坏索引回退直扫）；横幅显示索引构建进度、`索引命中`、过滤标签与警告；结果可预览与右键操作 |
| **实时同步** | 当前文件夹 `FileSystemWatcher` 监听 + 320ms 去抖 + 静默重新枚举；筛选 / 搜索 / 选择 / 预览保留；状态栏“实时同步”指示；隐藏项过滤；受限目录自动降级；自身操作期间延迟刷新 |
| **文件操作** | 新建文件夹 / 文件、单个重命名、**批量重命名模板**、复制 / 剪切 / 粘贴、回收站（可撤销还原）/ 永久删除二次确认；**ZIP / TAR / TAR.GZ / TGZ / GZ 安全解压到子文件夹 / 当前文件夹**（防路径穿越、冲突重命名、进度 / 取消 / 上限）；**压缩为 ZIP / TAR / TAR.GZ**（单选 / 多选，进度 / 取消 / Toast 撤销）；**操作队列**：复制 / 移动 / 删除 / 解压 / 压缩可暂停、恢复、取消、重试，Task Center 历史 30 条与状态栏快速控制；**撤销 / 重做**覆盖新建、重命名、批量重命名、复制、移动、回收站删除、解压子文件夹与压缩归档 |
| **主题工作室** | 6 套主题预设（极光 / 午夜 / 森境 / 暮霞 / 石墨 / **极简**）+ 自定义强调色（`#RRGGBB` 实时派生全套 token）+ 玻璃不透明度 60/75/85/100% + 界面密度舒适 / 紧凑；设置内实时预览、持久化与一键恢复；根与所有浮层 / 弹窗同步生效 |
| **快速搜索** | `Ctrl+Shift+S` 全局快速搜索：默认所有就绪固定磁盘（或自定义根），持久化索引热缓存、120ms 防抖、过期请求取消、建索引进度/耗时/根状态、匹配词高亮；`↑↓ Home/End PageUp/Down` 选择、`Enter` 打开、`Ctrl+Enter` 定位、`Esc` 关闭恢复焦点；命令面板与状态栏入口 |
| **聚合目录** | 下载 / 文档 / 图片 / 音乐 / 视频 五类聚合库；多来源目录可启用/停用/添加/移除/重置；虚拟位置 `awaf://library/<id>` 支持标签页、前进后退与会话恢复；显示 `来源位置`、实时过滤/排序/预览、写操作只读保护、来源目录监听刷新；上限 20k 匹配 / 200k 扫描 / 深度 16，跳过重解析点 |
| **Quick Look 查找** | `Ctrl+F` 查找栏、`当前/总数` 计数、上下跳转（`Enter` / `Shift+Enter` / `F3` / `Shift+F3`）、当前行 / Markdown 块高亮与自动滚动定位；不支持预览类型给出提示；`Esc` 分层关闭 |
| **拖放与标签排序** | 选中文件 / 多选从 Details / List / Icons / Photos 拖到文件夹行：默认移动、`Ctrl` 复制，走队列 / Task Center / 撤销；拒绝自身 / 子目录 / 只读视图；拖拽幽灵与目标高亮；侧边栏标签页拖动重排并持久化 |
| **归档纵深 / 文档预览** | 嵌套 ZIP/TAR 归档链（深度 ≤8）、系统 bsdtar 只读 7z/RAR 浏览、PDF 元数据卡片、DOCX/XLSX/PPTX 摘要与文本预览（全部有界大小 / 条目 / XML 安全限制） |
| **Shell 图标 / 回收站** | 真实 Windows Shell 图标（512 项 / 8 MB LRU、失败回退、可关闭）；回收站虚拟视图 `awaf://recycle`：`$I/$R` 扫描、原位置 / 删除时间列、预览 / 属性、还原 / 永久删除 / 清空、只读保护 |
| **托盘 / 单实例 / 窗口** | 原生托盘菜单、最小化到托盘、单实例命名管道路径转发、窗口位置 / 尺寸 / 最大化持久化与多屏夹取、清除最近记录 |
| **快捷键 / 可访问性** | 36 个核心操作可录制重映射、冲突 / 保留键校验、持久化、重置、动态 F1 / 工具提示；关键控件 role / aria / focus-visible 语义 |
| **虚拟滚动** | Details / List 超过 120 项后窗口化只渲染可视行 + 上下 spacer，10k 行约 34 个行节点；滚动 / 键盘选择 / 自动定位 / 搜索 / 聚合 / 密度 / 尺寸变化兼容；Icons / Photos / Columns 保持原分页 |
| **全文内容搜索** | 快速搜索“文件名 / 内容”模式（`Ctrl+Tab` 切换）：多词 AND、引号短语、`type:/ext:/size:/modified:` 混合筛选、UTF-8 / UTF-16 BOM、行列号与摘要片段高亮；有界扫描（8 MB 文件 / 512 KB 每文件 / 128 MB 总量 / 50k 条目），300 小文件约 60 ms；支持保存 / 应用 / 删除智能搜索预设 |
| **归档内浏览** | 双击或 Enter 进入 ZIP / TAR / TAR.GZ / TGZ 虚拟目录：嵌套目录、面包屑、前进后退、标签页恢复、过滤排序；预览 / Quick Look / 系统打开经 16 项/32 MB 有界临时缓存；整包安全解压；虚拟视图只读保护 |
| **工作区背景图** | 主题工作室输入本地 PNG / JPEG / WebP / BMP（≤16 MB）并选 15/30/45/60% 透明度，应用 / 清除 / 状态提示；单张缓存失效与错误回退，深浅 / 极简主题自动压暗保持可读 |
| **操作历史** | `Ctrl+Shift+O` 或状态栏“历史”按钮打开历史面板：可撤销与可重做栈分区、类型图标、操作详情、时间与状态标签；“撤销 / 重做”按钮、`Ctrl+Z` / `Ctrl+Y` / `Ctrl+Shift+Z`、命令面板动态标签；`Esc` / 点击遮罩关闭并恢复工作区焦点 |
| **本机 MCP / CLI** | `--mcp` stdio JSON-RPC 2.0 只读服务（目录列表、搜索、文件信息、读取文本、归档清单；默认关闭、不监听端口、无网络）；`--cli [--json] list / search / info / read / archive` 命令行查询；不初始化 UI 与设置、不修改用户文件 |
| **任务中心** | `Ctrl+Shift+J` 或状态栏“任务”按钮打开：活动 / 排队任务进度条与暂停 / 恢复 / 取消、全部暂停 / 继续、清除已完成、失败任务重试与历史记录；状态栏显示排队 / 暂停数量 |
| **内存与性能** | 目录枚举与索引构建采用 `FileSystemEnumerable<FileEntry>` 零临时 `FileInfo/DirectoryInfo` 分配；搜索索引热缓存 + 文件戳校验；缩略图有界 LRU（解码 120 项 / 48 MiB、待解码 64 项 / 24 MiB、预览图 16 项 / 64 MiB、失败 512 项），并发读取限 4、代际取消与视图切换清理 |
| **命令面板** | `Ctrl+K` / `Ctrl+Shift+P`：搜索命令、主页、收藏、固定目录、最近位置与驱动器；压缩 / 解压、视图切换、标签页管理等命令；输入即过滤，方向键选择，`Enter` 执行 |
| **自有菜单** | 右键文件 / 多选 / 空白区域：顶部四宫格快捷动作、打开、在新标签页打开、快速查看、**压缩为 ZIP / TAR / TAR.GZ / 解压到子文件夹 / 解压到当前文件夹**、复制完整路径、在资源管理器中显示、固定收藏、属性、移到回收站、永久删除；菜单自动避开窗口边缘 |
| **属性** | 自绘属性对话框：类型、大小、时间、属性、位置、链接目标；文件在后台计算 SHA-256（大于 256 MB 时跳过）；一键复制路径 / 在资源管理器中显示 |
| **外观** | 深色「深海极光」与浅色「晨雾白」、6 套主题预设（极光 / 午夜 / 森境 / 暮霞 / 石墨 / **极简**）、四套预设强调色 + 自定义强调色、玻璃不透明度、舒适 / 紧凑密度、玻璃面板、圆角卡片、减少动效、自定义无边框标题栏与八向拖拽调整窗口 |
| **设置** | 右侧设置抽屉：**主题工作室（6 预设 / 自定义强调色 / 玻璃 / 密度 / 预览 / 重置）**、深浅模式、预设强调色、减少动效、隐藏文件、扩展名、文件夹优先、单击打开、默认视图、**按文件夹视图 / 排序记忆**、**聚合目录（5 类来源 / 启停 / 添加移除 / 重置）**、预览窗格、**启动自动检查更新**、版本状态与 GitHub 引导按钮；设置保存在 `%APPDATA%\Awaf\settings.json`，原子写入，无遥测 |
| **软件更新** | 启动延迟静默检查 + 手动检查（设置 / 关于 / 命令面板）；GitHub Releases 最新稳定版解析；HTTPS 流式下载与进度 / 取消；优先 `digest` 或回退 `SHA256SUMS.txt` 的 SHA-256 强校验；一键重启替换、失败自动恢复备份并重启旧版；跳过指定版本；仅允许 GitHub HTTPS 外链；`--no-update-check` 可临时禁用启动检查 |
| **GitHub 引导** | 首页条带、设置“软件更新与 GitHub”区块、关于按钮、更新中心按钮、命令面板命令与 GitHub Pages 项目主页（下载 / 更新流程 / 截图 / FAQ）；覆盖仓库、Releases、项目主页与问题反馈入口 |
| **安装与分发** | NativeAOT 单文件 `Awaf.exe`（约 19.7 MiB）；Inno Setup 安装器 `Awaf-Setup.exe`（约 8.3 MB，当前用户安装、开始菜单 / 可选桌面图标、卸载）；发布资产含 `SHA256SUMS.txt`、28 张截图、`LICENSE`、`THIRD-PARTY-NOTICES.md`；GitHub Actions CI + Pages |

## 界面预览

| 首页（深色） | 图标视图与真实缩略图 |
| --- | --- |
| ![首页深色](docs/assets/screenshot-home-dark.png) | ![图标视图](docs/assets/screenshot-icons-dark.png) |
| **Quick Look** | **命令面板（Ctrl+K）** |
| ![Quick Look](docs/assets/screenshot-quicklook-dark.png) | ![命令面板](docs/assets/screenshot-command-dark.png) |
| **右键菜单** | **属性与 SHA-256** |
| ![右键菜单](docs/assets/screenshot-context-dark.png) | ![属性](docs/assets/screenshot-properties-dark.png) |
| **浅色主题** | **设置抽屉** |
| ![浅色主题](docs/assets/screenshot-files-light.png) | ![设置](docs/assets/screenshot-settings-dark.png) |
| **批量重命名（v0.2.0）** | **关于 Awaf** |
| ![批量重命名](docs/assets/screenshot-batch-dark.png) | ![关于](docs/assets/screenshot-about-dark.png) |
| **ZIP 摘要预览（v0.2.1）** | **GitHub 开源协作引导（v0.2.2）** |
| ![ZIP 摘要预览](docs/assets/screenshot-archive-dark.png) | ![首页 GitHub 引导](docs/assets/screenshot-home-dark.png) |
| **软件更新中心（v0.2.2）** | **ZIP 摘要预览（v0.2.1）** |
| ![软件更新中心](docs/assets/screenshot-update-dark.png) | ![ZIP 摘要预览](docs/assets/screenshot-archive-dark.png) |
| **富 Markdown 预览（v0.3.0）** | **语法高亮源码预览（v0.3.0）** |
| ![Markdown 渲染](docs/assets/screenshot-markdown-dark.png) | ![C# 语法高亮](docs/assets/screenshot-code-dark.png) |
| **标签页右键菜单（v0.3.2）** | **首页主视觉（v0.3.1）** |
| ![标签页右键菜单](docs/assets/screenshot-tabs-dark.png) | ![首页主视觉](docs/assets/screenshot-home-dark.png) |
| **列表视图（v0.3.3）** | **照片视图（v0.3.3）** |
| ![列表视图](docs/assets/screenshot-list-dark.png) | ![照片视图](docs/assets/screenshot-photos-dark.png) |
| **Columns 分栏视图（v0.4.0）** | **音视频元数据预览（v0.4.0）** |
| ![Columns 分栏视图](docs/assets/screenshot-columns-dark.png) | ![媒体元数据预览](docs/assets/screenshot-media-dark.png) |
| **主题工作室 · 午夜 + 自定义暖橙（v0.6.0）** | **操作历史与重做栈（v0.6.0）** |
| ![主题工作室](docs/assets/screenshot-theme-dark.png) | ![操作历史](docs/assets/screenshot-history-dark.png) |
| **极简主题（v0.7.0）** | **全局快速搜索（v0.7.0）** |
| ![极简主题](docs/assets/screenshot-minimal-dark.png) | ![全局快速搜索](docs/assets/screenshot-quicksearch-dark.png) |
| **自定义聚合目录（v0.7.0）** | **主题工作室（v0.6.0）** |
| ![聚合目录](docs/assets/screenshot-library-dark.png) | ![主题工作室](docs/assets/screenshot-theme-dark.png) |
| **全文内容搜索与保存筛选（v0.8.0）** | **归档内只读浏览（v0.8.0）** |
| ![内容搜索](docs/assets/screenshot-content-dark.png) | ![归档浏览](docs/assets/screenshot-archivebrowse-dark.png) |
| **工作区背景图（v0.8.0）** | **极简主题（v0.7.0）** |
| ![工作区背景图](docs/assets/screenshot-backdrop-dark.png) | ![极简主题](docs/assets/screenshot-minimal-dark.png) |

更多截图见 [`docs/assets/`](docs/assets/)。所有截图均由 `tools/Awaf.Preview` 通过 AwAUI 无头平台 + 软件渲染器
真实渲染生成，不是设计稿；命令 `scripts/capture.ps1` 可重复产出，且对诊断错误与警告零容忍。

## 与 Arke 的对照（诚实版）

Arke 是一个成熟度很高的 Rust + GPUI 项目。Awaf v0.1.0 先做出一个完整、好用、可验证的底座，v0.2.0 再叠加
实时同步与批量重命名——而不是宣称功能数量已经追平。更完整的研究笔记与逐项对照见 [`docs/ARKE_RESEARCH.md`](docs/ARKE_RESEARCH.md)。

| 能力 | Arke | Awaf v0.3.0 | 后续版本 |
| --- | --- | --- | --- |
| 原生自绘界面、无边框窗口 | Rust + GPUI | C# 15 + AwAUI 0.3.16 | 持续跟随 AwAUI 最新版 |
| 侧边栏垂直标签页 | ✅ 固定 / 命名 / 工作区 / 拆分 | ✅ 新建 / 切换 / 关闭 / 固定 / 会话恢复 | v0.3.x 重命名 / 复制 / 分栏与工作区 |
| 详细信息 / 图标视图 | ✅ 含 List、Columns、Photos、分组 | ✅ 详细信息 / 图标（图片真实缩略图）+ **按文件夹视图 / 排序记忆** | v0.3.x 虚拟滚动、List / 分栏 / 照片视图 |
| 右侧预览与 Quick Look | ✅ 图片、RAW、PDF、Office、音视频、压缩包、Markdown 渲染 | ✅ 图片、**富 Markdown**、**16 类语法高亮**、文件夹、**ZIP 摘要**、元数据 | v0.3.x PDF / 媒体 / 归档解压 |
| 搜索 | ✅ 整机索引（NTFS MFT / USN）、筛选语法、内容搜索 | ✅ 当前位置即筛 + 递归文件名搜索（上限 1,000 条） | v0.4 持久化文件名索引、排除目录、内容搜索 |
| 文件操作 | ✅ Shell 引擎、并行复制、暂停 / 恢复、长路径、撤销 / 重做 | ✅ 复制 / 移动 / 新建 / 重命名 / **批量重命名模板** / 回收站 / 永久删除 / 进度 / 取消 / 撤销 | v0.3 操作队列、冲突策略、暂停 / 重做；v0.4 拖放 |
| 右键菜单 | ✅ 自有菜单 + Shell 扩展 + “更多选项” | ✅ 自有菜单（文件 / 多选 / 空白区域 / 批量重命名） | v0.3 集成 Windows Shell 扩展菜单 |
| 主题 | ✅ 浅 / 深 / 深灰、强调色、背景图 | ✅ 深 / 浅、四套强调色、减少动效 | v0.5 背景氛围与主题包 |
| 历史与最近 | ✅ 首页收藏 / 最近 / 驱动器 | ✅ 首页 + 最近位置 / 文件 + 固定收藏 | v0.3 最近访问排序与清理 |
| 自动刷新 | ✅ 文件夹监听 / 索引 | ✅ 当前文件夹 `FileSystemWatcher` 去抖静默刷新 + 状态栏“实时同步” | v0.3 子目录监听、极端规模降级策略 |
| 性能上限 | ✅ 十万级目录虚拟化、百万文件索引 | ⚠️ 大目录分页加载（每页 400 项） | v0.3 虚拟滚动与后台增量枚举；v0.4 索引 |
| 平台集成 | ✅ 默认文件管理器替换、托盘、跳转列表、SFTP / WebDAV / 手机 / 压缩包 | ❌ 仅本地文件系统 | v0.4 拖放 / Shell / 压缩包 / 多窗口 / 远程 |
| 打包与发布 | ✅ 单文件、安装器、自动更新、签名 | ✅ NativeAOT 单文件 + Inno Setup 安装器 + `SHA256SUMS.txt` + **内置 GitHub Releases 自动更新（HTTPS / SHA-256 / 失败回滚）** + GitHub Pages 引导（未签名） | v0.5 签名与更多分发渠道 |

## 快速开始

环境要求：**Windows 10 22H2+ / Windows 11 x64**、**.NET 11 SDK**（使用 C# 15，目标框架 `net10.0-windows`）。
需要 NativeAOT 发布时安装 Visual Studio 2022/2026 的「使用 C++ 的桌面开发」工作负载（MSVC 链接器）。

```powershell
# 运行（默认软件渲染）
dotnet run --project src/Awaf.App -c Release -- "F:\gitlab\awa-fm\demo\Studio"

# 可选参数
#   --gpu         使用 AwAUI D3D11 硬件渲染
#   --software    强制软件渲染（默认）
#   --light / --dark  本次启动覆盖主题（不写回设置）
#   --no-restore  不恢复上次标签页会话
#   --no-update-check  本次启动跳过自动检查更新
#   文件夹或文件路径作为第一个位置参数：直接打开

# 生成演示工作区（合成占位内容，用于截图与本地体验）
python tools\make_demo.py

# 重新生成应用图标（透明 PNG 512 + 多分辨率 ICO）
python tools\make_icons.py

# 构建、测试、无头场景可视化检查
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\verify.ps1

# 仅重新生成 README 截图
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\capture.ps1

# NativeAOT 单文件发布（Release / win-x64；-SizeOptimized 可进一步缩小体积）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-aot.ps1 -SizeOptimized
# 或
dotnet publish src\Awaf.App\Awaf.App.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts\publish-aot

# 构建 Inno Setup 安装器（需要 Inno Setup 6；输出 artifacts\Awaf-Setup.exe）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-installer.ps1 -Version 0.9.0
```

> 自动更新助手：新版本下载并通过 SHA-256 校验后，由「立即重启并安装」以 `Awaf.exe --apply-update <旧PID> <目标路径>`
> 启动；替换日志在 `%LocalAppData%\Awaf\update.log`，备份文件 `Awaf.exe.awaf-backup` 成功后清理。
> 自动检查只访问 `https://api.github.com/repos/mrsealhh/awaf/releases/latest`，不发送本机信息。

> 本机若为 NuGet 配置了 HTTP 代理，可能拖慢内网/外网还原；`scripts/*.ps1` 会在当前进程内清空
> `HTTP_PROXY` / `HTTPS_PROXY` 并设置 `NO_PROXY`，不影响系统设置。

## 工程进展与质量

| 项目 | v0.9.0 状态 |
| --- | --- |
| 目标框架 / 语言 | `net10.0-windows`，C# 15（由 .NET 11 SDK 构建） |
| UI 引擎 | AwAUI **0.2.26**（NuGet 最新稳定版；不使用源码子模块） |
| 自动化测试 | **782 / 782 通过**：v0.8.0 629 + 153 新增——拖放 / 标签排序 35、归档纵深 / 文档 33、托盘 / 会话 36、Shell / 回收站 18、快捷键 / 可访问性 31 |
| 无头可视化 | **30 个深色场景 + 4 个浅色场景**，诊断错误 0、警告 0；28 张截图重新生成（Shell 图标默认开启） |
| 真实窗口与升级 | 用已发布 v0.8.0 实测更新助手升级到 v0.9.0（退出码 0、目标替换为 `0.9.0.0`、新进程存活、备份与暂存清理）；发布二进制 `--cli info` 与 `--mcp` 7 工具握手通过；NativeAOT 托盘 / 单实例烟测通过 |
| 安装器 | Inno Setup 6 `Awaf-Setup.exe`（`0.9.0.0`）编译成功；静默安装到临时目录、校验版本与哈希、静默卸载并确认目录无残留 |
| 拖放 / 归档 / 文档 | 拖到文件夹移动 / Ctrl 复制 + 标签拖拽排序；嵌套归档链深度 8 / 缓存 12 项 512 MB；bsdtar 7z 实测；PDF 元数据与 DOCX/XLSX/PPTX 卡片；回收站 `$I/$R` 还原 / 删除 / 清空 |
| 启动与常驻 | 3 次启动到首个窗口约 176–578 ms、3 秒后首页约 91.9–94.7 MB WS / 61.3–65.1 MB 私有（v0.8.0 153–218 ms、85.4 / 56.0 MB）；Shell 图标 / 托盘 / 单实例 / 新 UI 状态带来回归，下一轮列为优化目标 |
| 警告 / 错误 | Release 构建 0 警告 0 错误；xUnit 测试项目 0 警告 |

> 当前版本仍有的边界：拖放仅内部文件行到文件夹行（无 Explorer/OLE 外部拖放、无面包屑 / 侧边栏 / 空白放置与边缘自动滚动、Columns 不可拖）；标签页重排包括固定 / 自定义标题标签。
> 嵌套归档运行深度 8、嵌套缓存 12 项 / 512 MB、单嵌套包 ≤256 MB，不支持嵌套整包解压；7z/RAR 依赖系统 bsdtar 只读浏览 / 单条目提取，整包解压 / 加密 / 含通配符条目名受限；
> PDF 为有界字节扫描（不解析 xref / 压缩对象流，页数可能为 0、>8 MB 只扫首尾 4 MB），OOXML 为摘要 / 文本预览非版式渲染；Shell 图标仅文件行 / 快速访问 / 驱动器 / 首页瓦片（标签 / 固定项保留矢量图标），
> 首次缺失同步解析在 UI 线程；回收站仅扫描固定盘可访问 SID，其他用户目录跳过，双击直接还原；托盘菜单 / 点击无自动化视觉验证，关闭按钮仍退出，窗口夹取按虚拟屏外接矩形；
> 快捷键覆盖 36 个核心操作，浮层 / 右键 / Quick Look 内部键与旧别名固定，少量静态提示不随重映射；可访问性为元数据 + focus-visible，不是完整读屏验证；
> 启动与常驻较 v0.8.0 有回归；仍无拖放外部集成、标签拆分、Shell 右键扩展、默认文件管理器替换、双语界面、插件提供者与持久化全文索引；安装器与便携版未签名，自动更新仅替换便携 `Awaf.exe` 并需确认。
> 完整清单见 [`ROADMAP.md`](ROADMAP.md)。
>
> 说明：`demo/Studio` 中的 `Interview.mp3` 与 `Product teaser.mp4` 现为真实微型媒体样例（由 `tools/demo_media/` 种子文件提供），
> `Contract (signed).pdf` 仍是占位文件；`.zip` 是真实可解压归档，图片为脚本生成的渐变风景。

## 技术栈与项目结构

`C# 15` · `.NET 10`（SDK 11.0.101）· `AwAUI 0.3.16` · `xUnit 2.9.3` · `NativeAOT` · `System.Text.Json` 源生成

```text
awaf/
├─ src/
│  ├─ Awaf.Core/                 无 UI 依赖的核心层（net10.0，可跨平台复用）
│  │  ├─ FileClassifier.cs       文件类型识别与中文类型名
│  │  ├─ FileSorter.cs           自然排序、列排序、筛选
│  │  ├─ DirectoryLister.cs      异步目录枚举（忽略不可访问项）
│  │  ├─ FileSearchService.cs    递归文件名搜索（BFS，不跟随重解析点）
│  │  ├─ FileOperationService.cs 新建 / 重命名 / 复制 / 移动 / 回收站 / 永久删除 / 进度
│  │  ├─ ArchiveService.cs       ZIP 安全解压（Zip Slip 防护 / 冲突策略 / 上限 / 进度 / 取消）
│  │  ├─ MediaMetadata.cs        WAV / MP3 / FLAC / MP4 有界元数据解析
│  │  ├─ PreviewService.cs       有界文本 / 图片 / 媒体 / 文件夹 / ZIP 摘要预览
│  │  ├─ PathUtil.cs             路径规范化、面包屑、冲突命名、后代判断
│  │  ├─ ShellPlaces.cs          已知文件夹、驱动器与容量
│  │  ├─ ShellPlaces.QuickAccess.cs  Windows 快速访问固定项读取（原生 PIDL 遍历，NativeAOT 可用）
│  │  ├─ NavigationHistory.cs    标签页前进 / 后退栈
│  │  ├─ UpdateService.cs        GitHub Releases 解析、版本比较、SHA-256 校验流式下载、外链白名单
│  │  ├─ UpdateInstaller.cs      更新助手：等待旧进程、备份 / 替换 / 校验、启动失败恢复
│  │  ├─ MarkdownRenderer.cs     Markdown 块 / 行内解析（标题、列表、任务、引用、表格、代码块、转义）
│  │  ├─ SyntaxHighlighter.cs    16 类语言的行级分词与配色标记（无外部依赖）
│  │  └─ AwafSettings.cs         设置模型（含 FolderViewPreference 视图记忆）、源生成 JSON、原子持久化
│  └─ Awaf.App/                  AwAUI 桌面应用（net10.0-windows，WinExe）
│     ├─ Program.cs              组合根、应用生命周期、更新助手入口、错误日志
│     ├─ AwafApp.cs              根组件、背景、标题栏、工作区与 Portal 浮层
│     ├─ AwafStore.cs            响应式状态、设置、标签页、导航、选择、预览、搜索
│     ├─ AwafStore.Update.cs     自动检查、更新中心状态机、下载 / 跳过版本、GitHub 外链打开
│     ├─ AwafStore.UiThread.cs   await 后切回 UI 调度器，修复首项预览卡住等续体竞态
│     ├─ AwafStore.Commands.cs   文件操作、对话框、撤销、属性、右键菜单、后台任务
│     ├─ AwafStore.Archives.cs   ZIP 解压任务、进度 / 取消、子文件夹撤销、Toast
│     ├─ AwafStore.Columns.cs    Columns 分栏视图状态、子目录异步加载、代际取消
│     ├─ AwafStore.Watch.cs      FileSystemWatcher 实时同步、去抖与静默刷新
│     ├─ AwafStore.Palette.cs    命令面板条目构建、过滤与执行
│     ├─ AwafStore.Shortcuts.cs  全局快捷键与列表键盘导航
│     ├─ Chrome.cs               标题栏与侧边栏
│     ├─ Browser.cs              路径栏、文件卡片、详细信息 / 图标 / 列表 / 照片视图路由
│     ├─ ColumnsView.cs          Columns 分栏视图组件（多列水平滚动、状态与选择）
│     ├─ PreviewViews.cs         预览窗格与 Markdown / 媒体等预览渲染
│     ├─ PreviewRichUi.cs        Markdown 文档块渲染与语法高亮代码行（含 Quick Look 大图样式）
│     ├─ HomeView.cs             首页与 DrawingSurface 轨道插画
│     ├─ Overlays.cs             Toast、命令面板、Quick Look、右键菜单
│     ├─ Dialogs.cs              输入 / 确认 / 属性 / 快捷键 / 关于 / 设置抽屉
│     ├─ AppStyles.cs            全局 CSS（主题 token、布局、组件、浮层、动效）
│     ├─ UiIcons.cs              24px 矢量图标集（Lucide 子集 + 自有路径）
│     ├─ ThemeRuntime.cs         主题 / 强调色 class 生成
│     └─ Assets/                 awaf-icon.png / awaf.ico
├─ tests/Awaf.Tests/             xUnit 核心 + Store + 无头 UI 交互测试
├─ tools/Awaf.Preview/           确定性无头截图渲染器（软件渲染）
├─ tools/make_icons.py           从原始素材生成透明 PNG / ICO
├─ tools/make_demo.py            生成合成演示工作区
├─ demo/Studio/                  演示工作区
├─ installer/Awaf.iss            Inno Setup 6 安装器脚本（当前用户安装 / 快捷方式 / 卸载）
├─ docs/                         架构、Arke 研究、路线图、键盘指南、发布说明与 GitHub Pages 主页（index.html）
├─ scripts/                      verify.ps1 / capture.ps1 / publish-aot.ps1 / publish-installer.ps1
└─ Awaf.slnx
```

更详细的数据流、线程模型与扩展点见 [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md)。

## 快捷键速查

| 按键 | 动作 |
| --- | --- |
| `Ctrl + K` / `Ctrl + Shift + P` | 命令面板 |
| `Ctrl + F` | 聚焦搜索框；输入筛选当前文件夹 |
| `Enter`（搜索框） | 递归搜索子文件夹 |
| `Ctrl + L` | 编辑地址栏（支持 `~`、环境变量、相对路径） |
| `Alt + ← / →`、`Alt + ↑`、`Backspace` | 后退 / 前进 / 上一级 |
| `↑ / ↓ / Home / End / PageUp / PageDown` | 移动选择；按住 `Shift` 连选 |
| `Space` | Quick Look 预览；`← / →` 切换，`Enter` 打开，`Esc` 关闭 |
| `F2` / `Delete` / `Shift + Delete` | 重命名（多选时为批量重命名模板）/ 移到回收站 / 永久删除（确认） |
| `Ctrl + C / X / V`、`Ctrl + Z` | 复制 / 剪切 / 粘贴、撤销上一步文件操作 |
| `Ctrl + A`、`Ctrl + D`、`Alt + Enter` | 全选、固定 / 取消固定当前目录、属性 |
| `Ctrl + T / W`、`Ctrl + Tab` | 新建 / 关闭标签页、切换标签页 |
| `Ctrl + 1 / 2 / 3 / 4 / 5` | 详细信息 / 图标 / 列表 / 照片 / Columns 分栏视图 |
| `Ctrl + Shift + H`、`F5`、`F1` | 隐藏文件开关、刷新、快捷键帮助 |

完整列表见 [`docs/KEYBOARD.md`](docs/KEYBOARD.md)，应用内按 `F1` 也能查看。

## 版本路线

版本递进计划见 [`ROADMAP.md`](ROADMAP.md)。已落地 **v0.1.0 Orbit**、**v0.2.0 Pulse**、**v0.2.1**、**v0.2.2**、**v0.3.0–v0.3.3 Lens**、
**v0.4.0 Flow**、**v0.5.0 Flow+**、**v0.6.0 Prism**、**v0.7.0 Focus**、**v0.8.0 Surge** 与
**v0.9.0 Flux**（拖放与标签排序 / 嵌套归档·7z·RAR·PDF·Office / Shell 图标与回收站 / 托盘·单实例·窗口会话 / 快捷键重映射与可访问性）；
下一步推进 **v0.9.x / v1.0**（标签拆分与双栏、外部拖放、Shell 右键扩展、双语与主题布局编辑器、插件提供者、持久化全文 / NTFS USN 索引、启动与内存回收、崩溃恢复与签名发布）。

## 许可与致谢

- 本项目采用 [MIT License](LICENSE)。
- UI 引擎：[AwAUI](https://awaui.com/)（MIT）；图标子集：[Lucide](https://lucide.dev/)（ISC）。
- 产品对标：[Koimsurai/Arke](https://github.com/Koimsurai/Arke)（AGPL-3.0，仅研究公开产品形态与文档，不包含其代码或资源）。
- 工程路线参考：[mrsealhh/awam](https://github.com/mrsealhh/awam)（不包含其源码或资源）。
- 图标素材：项目提供的「未来玻璃感轨道文件夹图标」，原件见 [`docs/assets/icon-source.png`](docs/assets/icon-source.png)。

第三方组件声明见 [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md)。
