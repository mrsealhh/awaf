<p align="center">
  <img src="docs/assets/awaf-icon.png" width="112" alt="Awaf icon" />
</p>

<h1 align="center">Awaf · Orbit through your files</h1>

<p align="center">
  <b>A native Windows file explorer · file search and operation hub for local AI agents</b><br/>
  C# 15 · .NET 10 · NativeAOT · AwAUI 0.3.16
</p>

<p align="center">
  <a href="README.md">简体中文</a> | <b>English</b>
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-v0.21.11%20Halo%20patch-5ff2e0?style=flat-square" />
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0b8e90?style=flat-square" />
  <img alt="license" src="https://img.shields.io/badge/license-MIT-22a06b?style=flat-square" />
  <a href="https://mrsealhh.github.io/awaf/"><img alt="GitHub Pages" src="https://img.shields.io/badge/project%20site-GitHub%20Pages-5ff2e0?style=flat-square" /></a>
</p>

![Awaf dark file view](docs/assets/screenshot-files-dark.png)

Awaf is a native Windows file explorer and a local file search and operation hub for AI agents. Built with C# 15, .NET 10, NativeAOT and AwAUI, it combines fast local search, a modern file manager and read-only-first MCP tools in one lightweight app.

## Highlights

- **Fast local search**: v3 mmap columnar index (distinct UTF-8 name pool + character/2-gram-bloom mask prefilters + parallel Top-K; ~58 MB for 1M entries, typical queries 2–8 ms, ~0.09 MB managed heap after load), skipping heavy dirs such as `node_modules`, `.git` and project-local `bin`/`obj` by default; plus live NTFS USN/MFT deltas and ripgrep full-text search, with automatic fallback without elevation or on non-NTFS drives.
- **Native Windows file manager**: system clipboard interop, native context menus, `.lnk` shortcuts, drag-out and Alt-drag shortcuts, UNC/SMB browsing, dual-pane layout, marquee multi-select and a crash-resumable operation journal.
- **Modern browsing & preview**: Details/Icons/List/Photos/Columns views, virtualized large folders, real folder sizes, Quick Look plus Markdown/code/media/Office/archive previews.
- **AI file-operation MCP (14 tools)**: search/read plus create, write, copy, move, rename, recycle/permanent delete; read-only by default with per-client write overrides, `dry_run`, conflict policies, high-risk approval queue and metadata-only audit ledger.
- **One-click AI integration**: detects Claude Code, Codex CLI, Cursor and Gemini CLI, writes MCP config plus Awaf Skill/instructions, and supports backups, diagnostics/repair and restore.
- **AI activity statistics**: a resident Agent Broker shares sessions and audit over a current-user named pipe; the panel aggregates 24h/7d/30d calls, writes, blocks, bytes and P50/P95 latency per agent (metadata only).
- **Native feel, low footprint**: DWM shadow, Aero Snap, resizable preview, card tray with close-to-tray, single-instance activation; low-memory solid rendering by default with release-after-use preview caches.
- **Bilingual UI**: follows the Windows display language on first launch and can switch between Simplified Chinese and English in Settings at any time.

## Download

Latest stable **v0.21.11 · Halo patch** (Windows 10 22H2+ / 11 x64):

| Edition | File | Notes |
| --- | --- | --- |
| Installer | [`Awaf-Setup.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf-Setup.exe) | Per-user install, Start Menu shortcut, optional desktop icon, uninstall; bundles `rg.exe` and supports in-app updates |
| Portable | [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf.exe) | Single-file, no install required |
| Checksums | [`SHA256SUMS.txt`](https://github.com/mrsealhh/awaf/releases/latest/download/SHA256SUMS.txt) | SHA-256 checksums for release assets |

> Builds are unsigned, so Windows SmartScreen may prompt on first launch. For other versions, see [GitHub Releases](https://github.com/mrsealhh/awaf/releases).

## Quick start

```powershell
dotnet build Awaf.slnx -c Release
dotnet test tests\Awaf.Tests\Awaf.Tests.csproj -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-aot.ps1 -SizeOptimized
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-installer.ps1 -Version 0.21.11 -SkipPublish
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\perf-gate.ps1 -SkipPublish
```

## Docs

- [CHANGELOG.md](CHANGELOG.md) · [ROADMAP.md](ROADMAP.md) · [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
- [docs/PROGRESS.md](docs/PROGRESS.md) · [docs/PERFORMANCE.md](docs/PERFORMANCE.md) · [Project site](docs/index.html) · [Releases](https://github.com/mrsealhh/awaf/releases)

## License & credits

MIT License. Awaf is an independent implementation: product benchmark [Arke](https://github.com/Koimsurai/Arke) (AGPL-3.0), engineering route informed by [Awam](https://github.com/mrsealhh/awam); no source or media assets from either project are included. Third-party and ripgrep notices are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
