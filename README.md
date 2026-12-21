<p align="center">
  <img src="docs/assets/awaf-icon.png" width="112" alt="Awaf 图标" />
</p>

<h1 align="center">Awaf · Orbit through your files</h1>

<p align="center">
  <b>用 C# 15、.NET 10 与 AwAUI 0.2.26 打造的原生 Windows 文件资源管理器。</b><br/>
  以 <a href="https://github.com/Koimsurai/Arke">Koimsurai/Arke</a> 为产品对标，以本地 <a href="https://github.com/mrsealhh/awam">Awam</a> 的 AwAUI 工程路线为参考，从零实现。
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-v0.1.0%20Orbit-5ff2e0?style=flat-square" />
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

## v0.1.0 · Orbit 已实现

| 模块 | 能力 |
| --- | --- |
| **浏览** | 真实文件夹读取（后台线程）、面包屑路径栏（点击空白或 `Ctrl+L` 直接编辑）、后退 / 前进 / 上一级、刷新、文件夹优先、自然排序、按名称 / 修改时间 / 类型 / 大小排序、当前位置即时筛选、隐藏文件开关、扩展名显示开关、快捷键打开地址与驱动器 |
| **标签页** | 侧边栏垂直标签页、新建 / 切换 / 关闭、固定标签页、关闭最后一个标签时回到主页、会话恢复（标签、活动标签、固定收藏、最近位置、主题、排序、视图） |
| **首页** | 轨道主题 DrawingSurface 插画、快速访问、最近访问与最近文件、驱动器容量总览、已固定文件夹、快捷键提示 |
| **视图** | 详细信息表格（列头排序）与图标网格；图标视图为受支持的图片异步生成真实缩略图；大目录按 400 项分页并可继续加载 |
| **预览** | 右侧预览窗格：PNG / JPEG / GIF / WebP / BMP / ICO 图片与尺寸、文本 / Markdown 源码 / 配置 / 源代码片段、文件夹摘要、不可预览格式的清晰提示；带类型、大小、时间、位置与链接目标元数据 |
| **Quick Look** | `Space` 打开居中大预览，左右方向键在相邻项目间切换，`Enter` 用默认应用打开，`Space` / `Esc` 关闭；即使焦点在浮层按钮上也能用 `Esc` 退出 |
| **搜索** | 输入即筛选当前文件夹；`Enter` 在后台递归搜索子文件夹，扫描目录数、耗时、截断状态可见；结果列表显示所在位置，可继续预览与右键操作 |
| **文件操作** | 新建文件夹 / 文件、重命名、复制 / 剪切 / 粘贴、移到回收站（Windows Shell 回收站）、永久删除二次确认；复制自动使用 `name - Copy`，移动 / 重命名冲突使用 `name (2)`；后台任务显示进度并可取消；复制 / 移动 / 重命名 / 新建 / 永久删除支持撤销 |
| **命令面板** | `Ctrl+K` / `Ctrl+Shift+P`：搜索命令、主页、收藏、固定目录、最近位置与驱动器；输入即过滤，方向键选择，`Enter` 执行 |
| **自有菜单** | 右键文件 / 多选 / 空白区域：顶部四宫格快捷动作（剪切、复制、重命名、删除）、打开、在新标签页打开、快速查看、复制完整路径、在资源管理器中显示、固定收藏、属性、移到回收站、永久删除；菜单自动避开窗口边缘 |
| **属性** | 自绘属性对话框：类型、大小、时间、属性、位置、链接目标；文件在后台计算 SHA-256（大于 256 MB 时跳过）；一键复制路径 / 在资源管理器中显示 |
| **外观** | 深色「深海极光」与浅色「晨雾白」、四套强调色（极光青 / 星云蓝 / 暮光紫 / 熔金橙）、玻璃面板、圆角卡片、减少动效、自定义无边框标题栏与八向拖拽调整窗口 |
| **设置** | 右侧设置抽屉：主题、强调色、减少动效、隐藏文件、扩展名、文件夹优先、单击打开、默认视图、预览窗格；设置保存在 `%APPDATA%\Awaf\settings.json`，原子写入，不联网、无遥测 |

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

更多截图见 [`docs/assets/`](docs/assets/)。所有截图均由 `tools/Awaf.Preview` 通过 AwAUI 无头平台 + 软件渲染器
真实渲染生成，不是设计稿；命令 `scripts/capture.ps1` 可重复产出，且对诊断错误与警告零容忍。

## 与 Arke 的对照（诚实版）

Arke 是一个成熟度很高的 Rust + GPUI 项目。v0.1.0 的目标是**先做出一个完整、好用、可验证的底座**，
而不是宣称功能数量已经追平。更完整的研究笔记与逐项对照见 [`docs/ARKE_RESEARCH.md`](docs/ARKE_RESEARCH.md)。

| 能力 | Arke | Awaf v0.1.0 | 后续版本 |
| --- | --- | --- | --- |
| 原生自绘界面、无边框窗口 | Rust + GPUI | C# 15 + AwAUI 0.2.26 | 持续跟随 AwAUI 最新版 |
| 侧边栏垂直标签页 | ✅ 固定 / 命名 / 工作区 / 拆分 | ✅ 新建 / 切换 / 关闭 / 固定 / 会话恢复 | v0.2 重命名与复制标签页；v0.3 分栏与工作区 |
| 详细信息 / 图标视图 | ✅ 含 List、Columns、Photos、分组 | ✅ 详细信息 / 图标（图片真实缩略图） | v0.2 虚拟列表；v0.3 List / 分栏 / 照片视图 |
| 右侧预览与 Quick Look | ✅ 图片、RAW、PDF、Office、音视频、压缩包、Markdown 渲染 | ✅ 图片、文本 / 代码 / Markdown 源码、文件夹、元数据 | v0.3 PDF / 媒体 / 富 Markdown / 语法高亮 |
| 搜索 | ✅ 整机索引（NTFS MFT / USN）、筛选语法、内容搜索 | ✅ 当前位置即筛 + 递归文件名搜索（上限 1,000 条） | v0.2 持久化文件名索引、排除目录、防抖历史；v0.4 内容搜索 |
| 文件操作 | ✅ Shell 引擎、并行复制、暂停 / 恢复、长路径、撤销 / 重做 | ✅ 复制 / 移动 / 新建 / 重命名 / 回收站 / 永久删除 / 进度 / 取消 / 撤销 | v0.2 批量重命名、操作队列、冲突策略；v0.3 重做与暂停 |
| 右键菜单 | ✅ 自有菜单 + Shell 扩展 + “更多选项” | ✅ 自有菜单（文件 / 多选 / 空白区域） | v0.3 集成 Windows Shell 扩展菜单 |
| 主题 | ✅ 浅 / 深 / 深灰、强调色、背景图 | ✅ 深 / 浅、四套强调色、减少动效 | v0.2 背景氛围自定义；v0.5 主题包 |
| 历史与最近 | ✅ 首页收藏 / 最近 / 驱动器 | ✅ 首页 + 最近位置 / 文件 + 固定收藏 | v0.2 最近访问排序与清理 |
| 自动刷新 | ✅ 文件夹监听 / 索引 | ⏳ 手动刷新（F5） | **v0.2 FileSystemWatcher 实时同步** |
| 性能上限 | ✅ 十万级目录虚拟化、百万文件索引 | ⚠️ 大目录分页加载（每页 400 项） | v0.2 虚拟滚动与后台增量枚举 |
| 平台集成 | ✅ 默认文件管理器替换、托盘、跳转列表、SFTP / WebDAV / 手机 / 压缩包 | ❌ 仅本地文件系统 | v0.4 拖放 / Shell / 压缩包 / 多窗口 / 远程 |
| 打包与发布 | ✅ 单文件、安装器、自动更新、签名 | ✅ NativeAOT 单文件可发布（约 12.8 MB） | v0.2 安装器与发布脚本；v1.0 签名更新 |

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

# NativeAOT 单文件发布（Release / win-x64）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-aot.ps1
# 或
dotnet publish src\Awaf.App\Awaf.App.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts\publish-aot
```

> 本机若为 NuGet 配置了 HTTP 代理，可能拖慢内网/外网还原；`scripts/*.ps1` 会在当前进程内清空
> `HTTP_PROXY` / `HTTPS_PROXY` 并设置 `NO_PROXY`，不影响系统设置。

## 工程进展与质量

| 项目 | v0.1.0 状态 |
| --- | --- |
| 目标框架 / 语言 | `net10.0-windows`，C# 15（由 .NET 11 SDK 构建） |
| UI 引擎 | AwAUI **0.2.26**（NuGet 最新稳定版；不使用源码子模块） |
| 自动化测试 | **66 / 66 通过**：核心算法、文件操作、设置、Store 流程、无头 UI 真实指针 / 键盘 / 输入事件 |
| 无头可视化 | 12 个深色场景 + 4 个浅色场景，诊断错误 0、警告 0 |
| 真实窗口 | 已在本机以 `--software` 与 `--gpu` 分别启动并确认窗口存活；NativeAOT 单文件（12.8 MB）启动验证通过 |
| 回收站 | 已用临时文件与文件夹实测：`DeleteToRecycleBinAsync` 成功移入回收站并保留文件夹结构 |
| 警告 / 错误 | Release 构建 0 警告 0 错误；xUnit 测试项目 0 警告 |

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
│     ├─ Program.cs              组合根、单实例应用生命周期、错误日志
│     ├─ AwafApp.cs              根组件、背景、标题栏、工作区与 Portal 浮层
│     ├─ AwafStore*.cs           响应式状态、导航、文件操作、命令面板、快捷键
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
├─ docs/                         架构、Arke 研究、路线图、键盘指南与截图
├─ scripts/                      verify.ps1 / capture.ps1 / publish-aot.ps1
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
| `F2` / `Delete` / `Shift + Delete` | 重命名 / 移到回收站 / 永久删除（确认） |
| `Ctrl + C / X / V`、`Ctrl + Z` | 复制 / 剪切 / 粘贴、撤销上一步文件操作 |
| `Ctrl + A`、`Ctrl + D`、`Alt + Enter` | 全选、固定 / 取消固定当前目录、属性 |
| `Ctrl + T / W`、`Ctrl + Tab` | 新建 / 关闭标签页、切换标签页 |
| `Ctrl + 1 / Ctrl + 2` | 详细信息 / 图标视图 |
| `Ctrl + Shift + H`、`F5`、`F1` | 隐藏文件开关、刷新、快捷键帮助 |

完整列表见 [`docs/KEYBOARD.md`](docs/KEYBOARD.md)，应用内按 `F1` 也能查看。

## 版本路线

版本递进计划见 [`ROADMAP.md`](ROADMAP.md)。当前已落地 **v0.1.0 Orbit**，下一步 **v0.2.0 Pulse** 聚焦实时同步
（文件系统监听）、批量重命名、虚拟滚动与文件名索引，随后是 **v0.3.0 Lens**（预览与分栏）、
**v0.4.0 Flow**（平台与远程）、**v0.5.0 Prism**（可访问性与主题）、**v1.0.0**。

## 许可与致谢

- 本项目采用 [MIT License](LICENSE)。
- UI 引擎：[AwAUI](https://awaui.com/)（MIT）；图标子集：[Lucide](https://lucide.dev/)（ISC）。
- 产品对标：[Koimsurai/Arke](https://github.com/Koimsurai/Arke)（AGPL-3.0，仅研究公开产品形态与文档，不包含其代码或资源）。
- 工程路线参考：[mrsealhh/awam](https://github.com/mrsealhh/awam)（不包含其源码或资源）。
- 图标素材：项目提供的「未来玻璃感轨道文件夹图标」，原件见 [`docs/assets/icon-source.png`](docs/assets/icon-source.png)。

第三方组件声明见 [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md)。
