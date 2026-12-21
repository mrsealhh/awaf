<p align="center">
  <img src="docs/assets/awaf-icon.png" width="112" alt="Awaf 图标" />
</p>

<h1 align="center">Awaf · Orbit through your files</h1>

<p align="center">
  <b>用 C# 15、.NET 10 与 AwAUI 0.2.26 打造的原生 Windows 文件资源管理器。</b><br/>
  以 <a href="https://github.com/Koimsurai/Arke">Koimsurai/Arke</a> 为产品对标，以本地 <a href="https://github.com/mrsealhh/awam">Awam</a> 的 AwAUI 工程路线为参考，从零实现。
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-v0.2.1%20Pulse-5ff2e0?style=flat-square" />
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0b8e90?style=flat-square" />
  <img alt=".NET" src="https://img.shields.io/badge/.NET-10%20%2F%20C%2315-512bd4?style=flat-square" />
  <img alt="AwAUI" src="https://img.shields.io/badge/AwAUI-0.2.26-1b6fc9?style=flat-square" />
  <img alt="license" src="https://img.shields.io/badge/license-MIT-22a06b?style=flat-square" />
</p>

![Awaf 深色文件视图](docs/assets/screenshot-files-dark.png)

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
| Windows 10 22H2+ / 11 (x64) · 最新 **v0.2.1 Pulse** · 安装版 | [`Awaf-Setup.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf-Setup.exe) | Inno Setup 安装器（约 6.3 MB）：当前用户安装、开始菜单快捷方式、可选桌面图标、标准卸载；默认目录 `%LocalAppData%\Programs\Awaf` |
| Windows 10 22H2+ / 11 (x64) · 最新 **v0.2.1 Pulse** · 便携版 | [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf.exe) | NativeAOT 单文件便携版（约 12.4 MiB），无需安装、无需管理员权限；默认深色“深海极光”，已保存设置时沿用上次主题 |
| Windows x64 · 首个版本 v0.1.0 Orbit | [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/download/v0.1.0/Awaf.exe) | 首个公开基础版（初版发布说明见 [docs/releases/v0.1.0.md](docs/releases/v0.1.0.md)） |
| v0.2.0 历史版本 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.2.0) | `Awaf.exe` + 11 张截图 + `LICENSE` + `THIRD-PARTY-NOTICES.md` + `SHA256SUMS.txt`（说明见 [docs/releases/v0.2.0.md](docs/releases/v0.2.0.md)） |
| v0.2.1 发布资产 | [Release 页面](https://github.com/mrsealhh/awaf/releases/tag/v0.2.1) | `Awaf.exe`、`Awaf-Setup.exe`、12 张截图、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`SHA256SUMS.txt`（说明见 [docs/releases/v0.2.1.md](docs/releases/v0.2.1.md)） |

> `Awaf.exe` / `Awaf-Setup.exe` 为未签名构建，Windows SmartScreen 首次运行时可能提示确认；校验值见 Release 页面与 `SHA256SUMS.txt`。

## v0.2.1 · 产品化修订（当前最新）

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
| **标签页** | 侧边栏垂直标签页、新建 / 切换 / 关闭、固定标签页、关闭最后一个标签时回到主页、会话恢复（标签、活动标签、固定收藏、最近位置、主题、排序、视图） |
| **首页** | 轨道主题 DrawingSurface 插画、快速访问、最近访问与最近文件、驱动器容量总览、已固定文件夹、快捷键提示 |
| **视图** | 详细信息表格（列头排序）与图标网格；图标视图为受支持的图片异步生成真实缩略图；大目录按 400 项分页并可继续加载 |
| **预览** | 右侧预览窗格：PNG / JPEG / GIF / WebP / BMP / ICO 图片与尺寸、文本 / Markdown 源码 / 配置 / 源代码片段、文件夹摘要、**ZIP 条目 / 解压后大小 / 压缩数据 / 压缩率摘要（前 6 项，Quick Look 前 24 项）**、不可预览格式的清晰提示；带类型、大小、时间、位置与链接目标元数据 |
| **Quick Look** | `Space` 打开居中大预览，左右方向键在相邻项目间切换，`Enter` 用默认应用打开，`Space` / `Esc` 关闭；即使焦点在浮层按钮上也能用 `Esc` 退出 |
| **搜索** | 输入即筛选当前文件夹；`Enter` 在后台递归搜索子文件夹，扫描目录数、耗时、截断状态可见；结果列表显示所在位置，可继续预览与右键操作 |
| **实时同步** | 当前文件夹 `FileSystemWatcher` 监听 + 320ms 去抖 + 静默重新枚举；筛选 / 搜索 / 选择 / 预览保留；状态栏“实时同步”指示；隐藏项过滤；受限目录自动降级；自身操作期间延迟刷新 |
| **文件操作** | 新建文件夹 / 文件、单个重命名、**批量重命名模板（`{name}` `{n}` `{nn}` `{ext}`，两阶段改名 + 冲突校验 + 回滚）**、复制 / 剪切 / 粘贴、移到回收站（Windows Shell 回收站）、永久删除二次确认；复制自动使用 `name - Copy`，移动 / 重命名冲突使用 `name (2)`；后台任务显示进度并可取消；复制 / 移动 / 重命名 / 批量重命名 / 新建 / 永久删除支持撤销 |
| **命令面板** | `Ctrl+K` / `Ctrl+Shift+P`：搜索命令、主页、收藏、固定目录、最近位置与驱动器；输入即过滤，方向键选择，`Enter` 执行 |
| **自有菜单** | 右键文件 / 多选 / 空白区域：顶部四宫格快捷动作（剪切、复制、重命名、删除）、打开、在新标签页打开、快速查看、复制完整路径、在资源管理器中显示、固定收藏、属性、移到回收站、永久删除；菜单自动避开窗口边缘 |
| **属性** | 自绘属性对话框：类型、大小、时间、属性、位置、链接目标；文件在后台计算 SHA-256（大于 256 MB 时跳过）；一键复制路径 / 在资源管理器中显示 |
| **外观** | 深色「深海极光」与浅色「晨雾白」、四套强调色（极光青 / 星云蓝 / 暮光紫 / 熔金橙）、玻璃面板、圆角卡片、减少动效、自定义无边框标题栏与八向拖拽调整窗口 |
| **设置** | 右侧设置抽屉：主题、强调色、减少动效、隐藏文件、扩展名、文件夹优先、单击打开、默认视图、预览窗格；设置保存在 `%APPDATA%\Awaf\settings.json`，原子写入，不联网、无遥测 |
| **安装与分发** | NativeAOT 单文件 `Awaf.exe`（约 12.4 MiB）；Inno Setup 安装器 `Awaf-Setup.exe`（约 6.3 MB，当前用户安装、开始菜单 / 可选桌面图标、卸载）；发布资产含 `SHA256SUMS.txt`、截图、`LICENSE`、`THIRD-PARTY-NOTICES.md` |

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
| **ZIP 摘要预览（v0.2.1）** | **首页（深色）** |
| ![ZIP 摘要预览](docs/assets/screenshot-archive-dark.png) | ![首页深色](docs/assets/screenshot-home-dark.png) |

更多截图见 [`docs/assets/`](docs/assets/)。所有截图均由 `tools/Awaf.Preview` 通过 AwAUI 无头平台 + 软件渲染器
真实渲染生成，不是设计稿；命令 `scripts/capture.ps1` 可重复产出，且对诊断错误与警告零容忍。

## 与 Arke 的对照（诚实版）

Arke 是一个成熟度很高的 Rust + GPUI 项目。Awaf v0.1.0 先做出一个完整、好用、可验证的底座，v0.2.0 再叠加
实时同步与批量重命名——而不是宣称功能数量已经追平。更完整的研究笔记与逐项对照见 [`docs/ARKE_RESEARCH.md`](docs/ARKE_RESEARCH.md)。

| 能力 | Arke | Awaf v0.2.1 | 后续版本 |
| --- | --- | --- | --- |
| 原生自绘界面、无边框窗口 | Rust + GPUI | C# 15 + AwAUI 0.2.26 | 持续跟随 AwAUI 最新版 |
| 侧边栏垂直标签页 | ✅ 固定 / 命名 / 工作区 / 拆分 | ✅ 新建 / 切换 / 关闭 / 固定 / 会话恢复 | v0.3 重命名 / 复制 / 分栏与工作区 |
| 详细信息 / 图标视图 | ✅ 含 List、Columns、Photos、分组 | ✅ 详细信息 / 图标（图片真实缩略图） | v0.3 虚拟滚动、List / 分栏 / 照片视图 |
| 右侧预览与 Quick Look | ✅ 图片、RAW、PDF、Office、音视频、压缩包、Markdown 渲染 | ✅ 图片、文本 / 代码 / Markdown 源码、文件夹、**ZIP 摘要**、元数据 | v0.3 PDF / 媒体 / 富 Markdown / 语法高亮 / 压缩包解压 |
| 搜索 | ✅ 整机索引（NTFS MFT / USN）、筛选语法、内容搜索 | ✅ 当前位置即筛 + 递归文件名搜索（上限 1,000 条） | v0.4 持久化文件名索引、排除目录、内容搜索 |
| 文件操作 | ✅ Shell 引擎、并行复制、暂停 / 恢复、长路径、撤销 / 重做 | ✅ 复制 / 移动 / 新建 / 重命名 / **批量重命名模板** / 回收站 / 永久删除 / 进度 / 取消 / 撤销 | v0.3 操作队列、冲突策略、暂停 / 重做；v0.4 拖放 |
| 右键菜单 | ✅ 自有菜单 + Shell 扩展 + “更多选项” | ✅ 自有菜单（文件 / 多选 / 空白区域 / 批量重命名） | v0.3 集成 Windows Shell 扩展菜单 |
| 主题 | ✅ 浅 / 深 / 深灰、强调色、背景图 | ✅ 深 / 浅、四套强调色、减少动效 | v0.5 背景氛围与主题包 |
| 历史与最近 | ✅ 首页收藏 / 最近 / 驱动器 | ✅ 首页 + 最近位置 / 文件 + 固定收藏 | v0.3 最近访问排序与清理 |
| 自动刷新 | ✅ 文件夹监听 / 索引 | ✅ 当前文件夹 `FileSystemWatcher` 去抖静默刷新 + 状态栏“实时同步” | v0.3 子目录监听、极端规模降级策略 |
| 性能上限 | ✅ 十万级目录虚拟化、百万文件索引 | ⚠️ 大目录分页加载（每页 400 项） | v0.3 虚拟滚动与后台增量枚举；v0.4 索引 |
| 平台集成 | ✅ 默认文件管理器替换、托盘、跳转列表、SFTP / WebDAV / 手机 / 压缩包 | ❌ 仅本地文件系统 | v0.4 拖放 / Shell / 压缩包 / 多窗口 / 远程 |
| 打包与发布 | ✅ 单文件、安装器、自动更新、签名 | ✅ NativeAOT 单文件 + Inno Setup 安装器 + `SHA256SUMS.txt`（未签名、暂无自动更新） | v1.0 签名、自动更新与发布流水线 |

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
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-installer.ps1 -Version 0.2.1
```

> 本机若为 NuGet 配置了 HTTP 代理，可能拖慢内网/外网还原；`scripts/*.ps1` 会在当前进程内清空
> `HTTP_PROXY` / `HTTPS_PROXY` 并设置 `NO_PROXY`，不影响系统设置。

## 工程进展与质量

| 项目 | v0.2.1 状态 |
| --- | --- |
| 目标框架 / 语言 | `net10.0-windows`，C# 15（由 .NET 11 SDK 构建） |
| UI 引擎 | AwAUI **0.2.26**（NuGet 最新稳定版；不使用源码子模块） |
| 自动化测试 | **78 / 78 通过**：核心算法、文件操作、批量重命名、设置、Store 流程、文件监听静默刷新、ZIP 预览、首项文件夹预览回归、无头 UI 真实指针 / 键盘 / 输入事件 |
| 无头可视化 | **14 个深色场景 + 4 个浅色场景**，诊断错误 0、警告 0；`E:\` 根目录首项文件夹预览实测正常显示 |
| 真实窗口 | 已在本机以 `--software` 与 `--gpu` 分别启动并确认窗口存活；NativeAOT 单文件启动验证通过（`-SizeOptimized` 约 12–13 MB） |
| 安装器 | Inno Setup 6 `Awaf-Setup.exe` 编译成功；静默安装到临时目录、校验文件、静默卸载并确认目录无残留 |
| 回收站 | 已用临时文件与文件夹实测：`DeleteToRecycleBinAsync` 成功移入回收站并保留文件夹结构 |
| 警告 / 错误 | Release 构建 0 警告 0 错误；xUnit 测试项目 0 警告 |

> 当前版本仍有的边界：大目录采用每页 400 项分页而非虚拟滚动；无持久化索引、整机搜索或内容搜索；
> 无分栏 / 列表 / 照片视图；ZIP 仅提供摘要列表、不解压不编辑，其他归档与 PDF / Office / 媒体无内嵌预览；
> 无拖放、Shell 扩展菜单、默认文件管理器替换、多窗口或托盘；安装器与便携版均未签名，暂无自动更新；界面仅简体中文。
> 完整清单见 [`ROADMAP.md`](ROADMAP.md)。
>
> 说明：`demo/Studio` 中的 `.pdf` / `.mp3` / `.mp4` 是用于展示类型识别与“不可内嵌预览”提示的合成占位文件，
> 不保证能被对应应用正常打开；`.zip` 是真实可解压归档，图片为脚本生成的渐变风景。

## 技术栈与项目结构

`C# 15` · `.NET 10`（SDK 11.0.101）· `AwAUI 0.2.26` · `xUnit 2.9.3` · `NativeAOT` · `System.Text.Json` 源生成

```text
awaf/
├─ src/
│  ├─ Awaf.Core/                 无 UI 依赖的核心层（net10.0，可跨平台复用）
│  │  ├─ FileClassifier.cs       文件类型识别与中文类型名
│  │  ├─ FileSorter.cs           自然排序、列排序、筛选
│  │  ├─ DirectoryLister.cs      异步目录枚举（忽略不可访问项）
│  │  ├─ FileSearchService.cs    递归文件名搜索（BFS，不跟随重解析点）
│  │  ├─ FileOperationService.cs 新建 / 重命名 / 复制 / 移动 / 回收站 / 永久删除 / 进度
│  │  ├─ PreviewService.cs       有界文本 / 图片 / 文件夹预览与尺寸解析
│  │  ├─ PathUtil.cs             路径规范化、面包屑、冲突命名、后代判断
│  │  ├─ ShellPlaces.cs          已知文件夹、驱动器与容量
│  │  ├─ NavigationHistory.cs    标签页前进 / 后退栈
│  │  └─ AwafSettings.cs         设置模型、源生成 JSON、原子持久化
│  └─ Awaf.App/                  AwAUI 桌面应用（net10.0-windows，WinExe）
│     ├─ Program.cs              组合根、应用生命周期、错误日志
│     ├─ AwafApp.cs              根组件、背景、标题栏、工作区与 Portal 浮层
│     ├─ AwafStore.cs            响应式状态、设置、标签页、导航、选择、预览、搜索
│     ├─ AwafStore.UiThread.cs   await 后切回 UI 调度器，修复首项预览卡住等续体竞态
│     ├─ AwafStore.Commands.cs   文件操作、对话框、撤销、属性、右键菜单、后台任务
│     ├─ AwafStore.Watch.cs      FileSystemWatcher 实时同步、去抖与静默刷新
│     ├─ AwafStore.Palette.cs    命令面板条目构建、过滤与执行
│     ├─ AwafStore.Shortcuts.cs  全局快捷键与列表键盘导航
│     ├─ Chrome.cs               标题栏与侧边栏
│     ├─ Browser.cs              路径栏、文件卡片、表格 / 图标网格
│     ├─ PreviewViews.cs         预览窗格与预览内容渲染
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
├─ docs/                         架构、Arke 研究、路线图、键盘指南、发布说明与截图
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
| `Ctrl + 1 / Ctrl + 2` | 详细信息 / 图标视图 |
| `Ctrl + Shift + H`、`F5`、`F1` | 隐藏文件开关、刷新、快捷键帮助 |

完整列表见 [`docs/KEYBOARD.md`](docs/KEYBOARD.md)，应用内按 `F1` 也能查看。

## 版本路线

版本递进计划见 [`ROADMAP.md`](ROADMAP.md)。已落地 **v0.1.0 Orbit**（基础浏览 / 预览 / 文件操作底座）与
**v0.2.0 Pulse**（实时同步与批量重命名）；下一步 **v0.3.0 Lens** 聚焦虚拟滚动、分栏、列表 / 照片视图与预览深度，
随后是 **v0.4.0 Flow**（索引、操作队列、拖放、Shell 与远程）、**v0.5.0 Prism**（可访问性与主题）、**v1.0.0**。

## 许可与致谢

- 本项目采用 [MIT License](LICENSE)。
- UI 引擎：[AwAUI](https://awaui.com/)（MIT）；图标子集：[Lucide](https://lucide.dev/)（ISC）。
- 产品对标：[Koimsurai/Arke](https://github.com/Koimsurai/Arke)（AGPL-3.0，仅研究公开产品形态与文档，不包含其代码或资源）。
- 工程路线参考：[mrsealhh/awam](https://github.com/mrsealhh/awam)（不包含其源码或资源）。
- 图标素材：项目提供的「未来玻璃感轨道文件夹图标」，原件见 [`docs/assets/icon-source.png`](docs/assets/icon-source.png)。

第三方组件声明见 [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md)。
