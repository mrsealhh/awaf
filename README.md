<p align="center">
  <img src="docs/assets/awaf-icon.png" width="112" alt="Awaf 图标" />
</p>

<h1 align="center">Awaf · Orbit through your files</h1>

<p align="center">
  <b>原生 Windows 文件资源管理器 · 面向本机 AI 的文件搜索与操作底座</b><br/>
  C# 15 · .NET 10 · NativeAOT · AwAUI 0.3.16
</p>

<p align="center">
  <b>简体中文</b> | <a href="README.en.md">English</a>
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-v0.21.11%20Halo%20patch-5ff2e0?style=flat-square" />
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0b8e90?style=flat-square" />
  <img alt="license" src="https://img.shields.io/badge/license-MIT-22a06b?style=flat-square" />
  <a href="https://mrsealhh.github.io/awaf/"><img alt="GitHub Pages" src="https://img.shields.io/badge/%E9%A1%B9%E7%9B%AE%E4%B8%BB%E9%A1%B5-GitHub%20Pages-5ff2e0?style=flat-square" /></a>
</p>

![Awaf 深色文件视图](docs/assets/screenshot-files-dark.png)

Awaf 是面向 Windows 的原生文件资源管理器，也是本地 AI 的文件搜索与操作底座。它用 C# 15 / .NET 10 / NativeAOT 与 AwAUI 构建，把极速本地搜索、现代文件管理和只读优先的 MCP 工具整合进一个轻量应用。

## 核心亮点

- **极速本地搜索**：v3 mmap 列式索引（distinct UTF-8 名字池 + 字符/布隆掩码预筛 + 并行 Top-K；100 万条目约 58 MB、常见查询约 2–8 ms、加载后托管堆约 0.09 MB），默认跳过 `node_modules`/`.git`/项目旁 `bin`·`obj` 等重型目录；加上 NTFS USN/MFT 实时增量与 ripgrep 全文搜索，无提权或非 NTFS 时自动回退。
- **原生 Windows 文件管理器**：系统剪贴板互通、原生右键菜单、`.lnk`、拖放与 Alt 拖放快捷方式、UNC/SMB 浏览、双窗格、多选框选与崩溃可恢复操作日志。
- **现代浏览与预览**：详情/图标/列表/照片/分栏视图、大目录虚拟滚动、真实文件夹大小、Quick Look 及 Markdown/代码/媒体/Office/归档预览。
- **AI 文件操作 MCP（14 工具）**：搜索/读取，以及新建、写入、复制、移动、重命名、回收站/永久删除；默认只读，写权限按 AI 客户端开启，支持 `dry_run`、冲突策略、高危审批队列与元数据审计。
- **一键 AI 接入**：自动检测 Claude Code、Codex CLI、Cursor、Gemini CLI，写入 MCP 配置与 Awaf Skill/指令，支持备份、诊断修复与恢复。
- **AI 活动统计**：常驻 Agent Broker 通过当前用户命名管道共享会话与审计；面板按 AI 汇总 24h/7d/30d 的调用、写入、拦截、字节与 P50/P95 延迟（只记录元数据）。
- **原生质感与低占用**：DWM 阴影、Aero Snap、可拖拽预览、卡片托盘与关闭到托盘、单实例激活；默认低内存纯色渲染，缓存用完即放。
- **双语界面**：界面默认跟随 Windows 显示语言，可在设置中随时切换简体中文 / English。

## 下载

最新稳定版 **v0.21.11 · Halo patch**（Windows 10 22H2+ / 11 x64）：

| 版本 | 文件 | 说明 |
| --- | --- | --- |
| 安装版 | [`Awaf-Setup.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf-Setup.exe) | 当前用户安装、开始菜单快捷方式、可选桌面图标、标准卸载；内置 `rg.exe` 与自动更新 |
| 便携版 | [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf.exe) | 单文件免安装，适合直接运行或自行放置 |
| 校验文件 | [`SHA256SUMS.txt`](https://github.com/mrsealhh/awaf/releases/latest/download/SHA256SUMS.txt) | 发布资产的 SHA-256 校验值 |

> 构建未签名，首次运行可能出现 Windows SmartScreen 提示。其他版本请查看 [GitHub Releases](https://github.com/mrsealhh/awaf/releases)。

## 快速开始

```powershell
dotnet build Awaf.slnx -c Release
dotnet test tests\Awaf.Tests\Awaf.Tests.csproj -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-aot.ps1 -SizeOptimized
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-installer.ps1 -Version 0.21.11 -SkipPublish
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\perf-gate.ps1 -SkipPublish
```

## 文档

- [CHANGELOG.md](CHANGELOG.md) · [ROADMAP.md](ROADMAP.md) · [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
- [docs/PROGRESS.md](docs/PROGRESS.md) · [docs/PERFORMANCE.md](docs/PERFORMANCE.md) · [项目主页](docs/index.html) · [Releases](https://github.com/mrsealhh/awaf/releases)

## 许可与致谢

MIT License。Awaf 为独立实现：产品对标 [Arke](https://github.com/Koimsurai/Arke)（AGPL-3.0），工程路线参考 [Awam](https://github.com/mrsealhh/awam)，不包含二者源码或媒体资源。第三方组件与 ripgrep 许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
