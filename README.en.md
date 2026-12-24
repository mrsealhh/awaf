<p align="center">
  <img src="docs/assets/awaf-icon.png" width="112" alt="Awaf icon" />
</p>

<h1 align="center">Awaf · Orbit through your files</h1>

<p align="center">
  <b>A native Windows file explorer</b><br/>
  C# 15 · .NET 10 · NativeAOT · AwAUI 0.3.16
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-v0.16.3%20Orion-5ff2e0?style=flat-square" />
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0b8e90?style=flat-square" />
  <img alt="license" src="https://img.shields.io/badge/license-MIT-22a06b?style=flat-square" />
  <a href="https://mrsealhh.github.io/awaf/"><img alt="GitHub Pages" src="https://img.shields.io/badge/project%20site-GitHub%20Pages-5ff2e0?style=flat-square" /></a>
</p>

![Awaf dark file view](docs/assets/screenshot-files-dark.png)

**Site:** [mrsealhh.github.io/awaf](https://mrsealhh.github.io/awaf/) · **Releases:** [GitHub Releases](https://github.com/mrsealhh/awaf/releases) · **Issues:** [Feedback](https://github.com/mrsealhh/awaf/issues)

## Download

Latest stable **v0.16.3 · Orion** (Windows 10 22H2+ / 11 x64):

| Edition | File | Notes |
| --- | --- | --- |
| Installer | [`Awaf-Setup.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf-Setup.exe) | Per-user install, Start Menu shortcut, optional desktop icon, uninstall, in-app updates |
| Portable | [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf.exe) | NativeAOT single file (~17 MiB), no install or admin rights required |
| Checksums | [`SHA256SUMS.txt`](https://github.com/mrsealhh/awaf/releases/latest/download/SHA256SUMS.txt) | SHA-256 for every release asset |

> Builds are unsigned, so Windows SmartScreen may prompt on first launch. Older versions are listed under [Releases](https://github.com/mrsealhh/awaf/releases).

## Highlights

- **Real system-level file operations**: system clipboard interop with Explorer (copy/cut/paste via `CF_HDROP` + drop effects), native context menus, invert selection, `.lnk` paste shortcut, replace/skip/keep-both conflict prompts, and crash-resumable operation journal.
- **Modern browsing**: Details / Icons / List / Photos / Columns views, dual-pane split, vertical tabs, collapsible sidebar sections (favorites / libraries / pinned / drives / tabs), real folder sizes, instant cached listing switches, virtualized large folders.
- **Fast preview and search**: Quick Look, Markdown / syntax / media / Office / archive previews; global filename and content search with an isolated `--index-worker` process.
- **Low footprint**: solid mode by default, tight cache budgets, release-after-use trims, idle index-worker shutdown, and resource release when hidden to tray.
- **Native Windows feel**: native caption hit-testing, DWM shadow, Aero Snap, resizable preview and panes, custom card tray with close-to-tray, single-instance activation.

## Build & Test

```powershell
dotnet build Awaf.slnx -c Release
dotnet test tests\Awaf.Tests\Awaf.Tests.csproj -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-aot.ps1 -SizeOptimized
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-installer.ps1 -Version 0.16.3 -SkipPublish
```

## Docs

- [CHANGELOG.md](CHANGELOG.md) · [ROADMAP.md](ROADMAP.md) · [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
- [Release notes](docs/releases/) · [Project site](docs/index.html)

## License & Boundaries

MIT License. Awaf is an independent implementation: product benchmark [Arke](https://github.com/Koimsurai/Arke) (AGPL-3.0), engineering route informed by [Awam](https://github.com/mrsealhh/awam); no source or media assets from either project. Third-party notices are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
