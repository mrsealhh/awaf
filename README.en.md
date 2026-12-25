<p align="center">
  <img src="docs/assets/awaf-icon.png" width="112" alt="Awaf icon" />
</p>

<h1 align="center">Awaf · Orbit through your files</h1>

<p align="center">
  <b>A native Windows file explorer · file search and operation hub for local AI agents</b><br/>
  C# 15 · .NET 10 · NativeAOT · AwAUI 0.3.16
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-v0.21.0%20Halo-5ff2e0?style=flat-square" />
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0b8e90?style=flat-square" />
  <img alt="license" src="https://img.shields.io/badge/license-MIT-22a06b?style=flat-square" />
  <a href="https://mrsealhh.github.io/awaf/"><img alt="GitHub Pages" src="https://img.shields.io/badge/project%20site-GitHub%20Pages-5ff2e0?style=flat-square" /></a>
</p>

![Awaf dark file view](docs/assets/screenshot-files-dark.png)

**Site:** [mrsealhh.github.io/awaf](https://mrsealhh.github.io/awaf/) · **Releases:** [GitHub Releases](https://github.com/mrsealhh/awaf/releases) · **Issues:** [Feedback](https://github.com/mrsealhh/awaf/issues)

## Download

Latest stable **v0.21.0 · Halo** (Windows 10 22H2+ / 11 x64):

| Edition | File | Notes |
| --- | --- | --- |
| Installer | [`Awaf-Setup.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf-Setup.exe) | Per-user install, Start Menu shortcut, optional desktop icon, uninstall; bundles `rg.exe` for fast content search and supports in-app updates |
| Portable | [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf.exe) | NativeAOT single file (~18 MiB), no install or admin rights required |
| Search accelerator | [`rg.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/rg.exe) | Optional ripgrep 15 sidecar placed next to `Awaf.exe`; missing binary automatically falls back to the built-in scanner |
| Checksums | [`SHA256SUMS.txt`](https://github.com/mrsealhh/awaf/releases/latest/download/SHA256SUMS.txt) | SHA-256 for every release asset |

> Builds are unsigned, so Windows SmartScreen may prompt on first launch. Older versions are listed under [Releases](https://github.com/mrsealhh/awaf/releases).

## Highlights

- **Fastest local search**: NTFS USN/MFT full-drive filename index (2.5M entries / 500k directories by default, no truncation on normal local drives; compact compressed sidecar) + ripgrep full-text search with smart filters, regex, fixed strings, case/glob/context options, timeout/cancel, grouped multi-hit per file and saved advanced presets (configurable in Quick Search UI / MCP / CLI); Quick Search and Settings surface USN/scan-fallback/coverage/truncation diagnostics; transparent fallback when elevated access, NTFS or `rg.exe` is unavailable.
- **AI file-operation MCP (14 tools)**: search/read plus create folder/file, write text, copy, move, rename, recycle/permanent delete; read-only by default with per-AI client overrides for write/permanent-delete/allowed roots, protected-path blocks, `dry_run`, confirmations and conflict policies; optional local-only high-risk approval queue (permanent delete/overwrite) and 8 MiB rotated metadata-only ledger.
- **One-click AI integration**: detects Claude Code, Codex CLI, Cursor and Gemini CLI; writes Awaf MCP config + Awaf Skill/instructions with backups, diagnostics/repair/backup restore, manual snippets and clean removal; shows resident Broker health.
- **AI activity statistics**: resident per-user Agent Broker shares sessions and audit over a current-user named pipe; the AI Activity panel aggregates 24h/7d/30d calls by agent, search/read/write/failure/blocked, bytes, P50/P95 and timeline. Ledger stores metadata only, never file contents.
- **Native Windows file manager**: system clipboard copy/cut/paste interop, native context menus, `.lnk` paste shortcut, external drag-out to Desktop/Explorer and Alt+drag shortcut drops including external Alt drag-out creating `.lnk` shortcuts on Desktop/Explorer (undoable), UNC/SMB share browsing (server share enumeration + home address bar), conflict prompts, crash-resumable operation journal, invert selection, hold-to-repeat Shift range multi-selection and Explorer-style mouse marquee drag selection (Details/List/Icons/Photos and both panes), stable dual-pane split, collapsible sidebar sections with Quick Access + Recent shortcuts, categorized Settings with category rail and global search, topmost opaque notifications, and folder-size calculation toggle.
- **Modern browsing & preview**: Details/Icons/List/Photos/Columns, virtualized large folders, real folder sizes, Quick Look and Markdown/code/media/Office/archive previews; low-memory solid mode default, tight caches and release-after-use.
- **Native window feel**: native caption hit-testing, DWM shadow, Aero Snap, resizable preview/panes, custom card tray with close-to-tray, single-instance activation.

## Build & Test

```powershell
dotnet build Awaf.slnx -c Release
dotnet test tests\Awaf.Tests\Awaf.Tests.csproj -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-aot.ps1 -SizeOptimized
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-installer.ps1 -Version 0.21.0 -SkipPublish
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\perf-gate.ps1 -SkipPublish
```

## Docs

- [CHANGELOG.md](CHANGELOG.md) · [ROADMAP.md](ROADMAP.md) · [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) · [docs/PROGRESS.md](docs/PROGRESS.md) · [docs/PERFORMANCE.md](docs/PERFORMANCE.md)
- [Release notes](docs/releases/) · [Project site](docs/index.html)

## License & Boundaries

MIT License. Awaf is an independent implementation: product benchmark [Arke](https://github.com/Koimsurai/Arke) (AGPL-3.0), engineering route informed by [Awam](https://github.com/mrsealhh/awam); no source or media assets from either project. Third-party and ripgrep notices are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
