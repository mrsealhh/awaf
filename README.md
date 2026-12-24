<p align="center">
  <img src="docs/assets/awaf-icon.png" width="112" alt="Awaf 图标" />
</p>

<h1 align="center">Awaf · Orbit through your files</h1>

<p align="center">
  <b>原生 Windows 文件资源管理器</b><br/>
  C# 15 · .NET 10 · NativeAOT · AwAUI 0.3.16
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-v0.16.3%20Orion-5ff2e0?style=flat-square" />
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0b8e90?style=flat-square" />
  <img alt="license" src="https://img.shields.io/badge/license-MIT-22a06b?style=flat-square" />
  <a href="https://mrsealhh.github.io/awaf/"><img alt="GitHub Pages" src="https://img.shields.io/badge/%E9%A1%B9%E7%9B%AE%E4%B8%BB%E9%A1%B5-GitHub%20Pages-5ff2e0?style=flat-square" /></a>
</p>

![Awaf 深色文件视图](docs/assets/screenshot-files-dark.png)

**项目主页**：[mrsealhh.github.io/awaf](https://mrsealhh.github.io/awaf/) · **发布**：[Releases](https://github.com/mrsealhh/awaf/releases) · **反馈**：[Issues](https://github.com/mrsealhh/awaf/issues)

## 下载

最新稳定版 **v0.16.3 · Orion**（Windows 10 22H2+ / 11 x64）：

| 版本 | 文件 | 说明 |
| --- | --- | --- |
| 安装版 | [`Awaf-Setup.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf-Setup.exe) | 当前用户安装、开始菜单快捷方式、可选桌面图标、标准卸载，支持应用内自动更新 |
| 便携版 | [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf.exe) | NativeAOT 单文件（约 17 MiB），无需安装、无需管理员权限 |
| 校验 | [`SHA256SUMS.txt`](https://github.com/mrsealhh/awaf/releases/latest/download/SHA256SUMS.txt) | 全部发布资产的 SHA-256 校验值 |

> 构建未签名，首次运行可能出现 Windows SmartScreen 提示；历史版本见 [Releases](https://github.com/mrsealhh/awaf/releases)。

## 核心能力

- **真正的系统级文件操作**：与资源管理器互通的系统剪贴板（复制/剪切/粘贴、`CF_HDROP` + 拖放效果）、原生右键菜单、反向选择、`.lnk` 粘贴快捷方式、冲突提示（替换/跳过/保留两者）与崩溃可恢复操作日志。
- **现代多视图浏览**：详细信息 / 图标 / 列表 / 照片 / 分栏视图、双窗格分屏、垂直标签页、可折叠侧边栏分区（收藏 / 聚合 / 已固定 / 驱动器 / 标签页）、文件夹真实大小、有界列表缓存即时切换、大目录虚拟滚动。
- **快速预览与搜索**：Quick Look、Markdown / 代码高亮 / 音视频 / Office / 归档预览；全局文件名与内容搜索，索引由独立 `--index-worker` 进程承载。
- **低占用与用完即放**：纯色模式默认开启，紧凑缓存预算，操作后自动回收内存，索引进程空闲退出，托盘隐藏时释放后台资源。
- **原生窗体体验**：原生标题栏命中、DWM 阴影、Aero Snap、可拖拽预览与分栏，自定义卡片托盘与关闭到托盘，单实例运行。

## 构建与测试

```powershell
dotnet build Awaf.slnx -c Release
dotnet test tests\Awaf.Tests\Awaf.Tests.csproj -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-aot.ps1 -SizeOptimized
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-installer.ps1 -Version 0.16.3 -SkipPublish
```

## 文档

- [CHANGELOG.md](CHANGELOG.md) · [ROADMAP.md](ROADMAP.md) · [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
- [发布说明](docs/releases/) · [项目主页](docs/index.html)

## 许可与边界

MIT License。Awaf 为独立实现：产品对标 [Arke](https://github.com/Koimsurai/Arke)（AGPL-3.0），工程路线参考 [Awam](https://github.com/mrsealhh/awam)，不包含二者源码或媒体资源。第三方组件许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
