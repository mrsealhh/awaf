<p align="center">
  <img src="docs/assets/awaf-icon.png" width="112" alt="Awaf 图标" />
</p>

<h1 align="center">Awaf · Orbit through your files</h1>

<p align="center">
  <b>原生 Windows 文件资源管理器 · 面向本机 AI 的文件搜索与操作底座</b><br/>
  C# 15 · .NET 10 · NativeAOT · AwAUI 0.3.16
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-v0.21.0%20Halo-5ff2e0?style=flat-square" />
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0b8e90?style=flat-square" />
  <img alt="license" src="https://img.shields.io/badge/license-MIT-22a06b?style=flat-square" />
  <a href="https://mrsealhh.github.io/awaf/"><img alt="GitHub Pages" src="https://img.shields.io/badge/%E9%A1%B9%E7%9B%AE%E4%B8%BB%E9%A1%B5-GitHub%20Pages-5ff2e0?style=flat-square" /></a>
</p>

![Awaf 深色文件视图](docs/assets/screenshot-files-dark.png)

**项目主页**：[mrsealhh.github.io/awaf](https://mrsealhh.github.io/awaf/) · **发布**：[Releases](https://github.com/mrsealhh/awaf/releases) · **反馈**：[Issues](https://github.com/mrsealhh/awaf/issues)

## 下载

最新稳定版 **v0.21.0 · Halo**（Windows 10 22H2+ / 11 x64）：

| 版本 | 文件 | 说明 |
| --- | --- | --- |
| 安装版 | [`Awaf-Setup.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf-Setup.exe) | 当前用户安装、开始菜单快捷方式、可选桌面图标、标准卸载，内置 `rg.exe` 内容搜索加速与自动更新 |
| 便携版 | [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf.exe) | NativeAOT 单文件（约 18 MiB），无需安装、无需管理员权限 |
| 搜索加速 | [`rg.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/rg.exe) | 可选 ripgrep 15 侧车，放在 `Awaf.exe` 同目录启用最快全文搜索；缺失时自动回退内置扫描 |
| 校验 | [`SHA256SUMS.txt`](https://github.com/mrsealhh/awaf/releases/latest/download/SHA256SUMS.txt) | 全部发布资产的 SHA-256 校验值 |

> 构建未签名，首次运行可能出现 Windows SmartScreen 提示；历史版本见 [Releases](https://github.com/mrsealhh/awaf/releases)。

## 核心能力

- **最快本地搜索**：NTFS USN/MFT 全盘文件名索引（默认支持 250 万条目 / 50 万目录，不截断常规本地盘；紧凑压缩 sidecar）+ ripgrep 全文搜索，支持智能筛选、正则、固定字符串、大小写、glob、上下文、超时取消、每文件多命中分组展示与高级预设保存（Quick Search UI / MCP / CLI 均可配置）；Quick Search 与设置页展示 USN/扫描回退/覆盖范围/截断诊断；无提权/非 NTFS/未带 `rg.exe` 时自动回退。
- **AI 文件操作 MCP（14 工具）**：搜索/读取之外，提供新建、写入、复制、移动、重命名、回收站/永久删除；默认只读，写入需开启权限，支持按 AI 客户端覆盖写权限/永久删除/允许根目录、受保护路径拒绝、`dry_run`、确认、冲突策略；可选高危操作人工审批队列（永久删除/覆盖仅在本地设置页批准后执行）与 8 MiB Ledger 轮转审计。
- **一键 AI 接入**：检测 Claude Code、Codex CLI、Cursor、Gemini CLI，一键写入 Awaf MCP 配置与 Awaf Skill/指令；修改前自动备份，可随时诊断/修复/恢复备份/移除或复制手动配置；显示常驻 Broker 运行健康状态。
- **AI 活动统计**：独立 Agent Broker 命名管道常驻进程共享会话与审计；「AI 活动」面板按 AI 区分 24h/7d/30d 的搜索、读取、写入、失败/拦截、字节、P50/P95、时间线，元数据 Ledger 不记录文件正文。
- **原生 Windows 文件管理器**：系统剪贴板复制/剪切/粘贴互通、原生右键菜单、`.lnk` 快捷方式、外部拖放到桌面/Explorer 与 Alt 拖放创建快捷方式（含外部 Alt 拖出到桌面/Explorer 生成 `.lnk`，可撤销）、UNC/SMB 共享浏览（含服务器共享枚举与主页地址栏）、冲突提示、崩溃恢复操作日志、反向选择、Shift 连续范围多选与鼠标框选（详情/列表/图标/照片与双窗格）、稳定双栏分屏、可折叠侧边栏（快速访问 + 最近访问历史快捷入口）、分类设置页与置顶不透明提醒、设置搜索与文件夹大小计算开关。
- **现代浏览与预览**：详细信息/图标/列表/照片/分栏视图、大目录虚拟滚动、文件夹真实大小、Quick Look、Markdown/代码/媒体/Office/归档预览；低内存纯色默认、缓存预算与用完即放。
- **原生窗体与托盘**：原生标题栏命中、DWM 阴影、Aero Snap、可拖拽预览与分栏，自定义卡片托盘与关闭到托盘，单实例激活。

## 构建与测试

```powershell
dotnet build Awaf.slnx -c Release
dotnet test tests\Awaf.Tests\Awaf.Tests.csproj -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-aot.ps1 -SizeOptimized
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-installer.ps1 -Version 0.21.0 -SkipPublish
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\perf-gate.ps1 -SkipPublish
```

## 文档

- [CHANGELOG.md](CHANGELOG.md) · [ROADMAP.md](ROADMAP.md) · [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) · [docs/PROGRESS.md](docs/PROGRESS.md) · [docs/PERFORMANCE.md](docs/PERFORMANCE.md)
- [发布说明](docs/releases/) · [项目主页](docs/index.html)

## 许可与边界

MIT License。Awaf 为独立实现：产品对标 [Arke](https://github.com/Koimsurai/Arke)（AGPL-3.0），工程路线参考 [Awam](https://github.com/mrsealhh/awam)，不包含二者源码或媒体资源。第三方组件与 ripgrep 许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
