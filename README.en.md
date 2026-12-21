<p align="center">
  <img src="docs/assets/awaf-icon.png" width="112" alt="Awaf icon" />
</p>

<h1 align="center">Awaf · Orbit through your files</h1>

<p align="center">
  <b>A native Windows file explorer built with C# 15, .NET 10 and AwAUI 0.2.26.</b><br/>
  Product benchmark: <a href="https://github.com/Koimsurai/Arke">Koimsurai/Arke</a>. Engineering route informed by
  <a href="https://github.com/mrsealhh/awam">Awam</a>. Independent implementation — no Arke/Awam source or assets.
</p>

![Awaf dark file view](docs/assets/screenshot-files-dark.png)

## Download

Go to **[Releases](https://github.com/mrsealhh/awaf/releases/latest)**:

- **Latest (v0.2.1 Pulse)**: [`Awaf-Setup.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf-Setup.exe) installer (~6.3 MB, per-user install, Start Menu, optional desktop icon, uninstall) or [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf.exe) portable NativeAOT single file for Windows 10/11 x64. Release notes: [docs/releases/v0.2.1.md](docs/releases/v0.2.1.md).
- **v0.2.0 Pulse**: [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/download/v0.2.0/Awaf.exe) — live sync + batch rename. Release notes: [docs/releases/v0.2.0.md](docs/releases/v0.2.0.md).
- **First release (v0.1.0 Orbit)**: [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/download/v0.1.0/Awaf.exe) — initial foundation build. Release notes: [docs/releases/v0.1.0.md](docs/releases/v0.1.0.md).
- Release assets follow the Awam convention: canonical `Awaf.exe` + `Awaf-Setup.exe`, screenshots, `LICENSE`, `THIRD-PARTY-NOTICES.md` and `SHA256SUMS.txt` on the latest release; the first release ships a single portable `Awaf.exe`.

## Highlights (v0.2.1 · Pulse)

**New in v0.2.1 — product polish**

- **Fixed**: the first auto-selected folder could stay on "正在准备预览…" forever. Background continuations in production resumed on the thread pool and read stale reactive state before the listing update was dispatched. `AwafStore.UiThread.cs` now awaits a dispatcher switch after background work (`RunOnUiAsync` / `AwaitOnUiAsync`), so navigation, previews, search, thumbnails, hashing and file operations always commit and read state on the UI thread. Covered by a headless regression test and verified on `E:\`.
- **ZIP archive preview**: selecting a `.zip` shows entry count, uncompressed/compressed totals, compression ratio and an entry list (pane: first 6; Quick Look: first 24). Corrupt or >1 GB archives show clear messages; archives are only read, never extracted or modified.
- **Product distribution**: Inno Setup installer (`installer/Awaf.iss`, `scripts/publish-installer.ps1`, `Awaf-Setup.exe`), full executable metadata, installer assets on the release, silent install/uninstall verified.
- **Quality**: 78/78 tests passing, 14 dark + 4 light headless scenes with zero diagnostics.

**v0.2.0 — Pulse (live sync + batch rename)**

- **Live folder sync**: a `FileSystemWatcher` watches the active folder and performs a debounced (320 ms) *quiet reload*
  that preserves the current filter, search, selection, preview and overlays. A "实时同步" indicator appears in the
  status bar; hidden/system entries are ignored unless enabled; restricted shares fall back to manual `F5`; reloads are
  deferred while Awaf's own file tasks are running.
- **Batch rename**: select multiple items and press `F2` (also available from the context menu and palette). Templates
  support `{name}`, `{n}` / `{nn}` zero-padded counters and `{ext}`; extensions are preserved automatically unless
  `{ext}` is present. Names are validated up front, then renamed in two phases (source → temporary → final) so
  reordering inside a batch is safe; failures roll back and successful batches can be undone from the toast.
- **Quality**: 73 tests passing, including watcher quiet-refresh/filter-preservation and real keyboard/UI batch rename
  flows; 13 dark + 4 light headless visual scenes with zero diagnostics.

**v0.1.0 foundation**

- **Browsing**: real folder enumeration off the UI thread, clickable/editable breadcrumbs, back/forward/up, refresh,
  natural sorting, folders-first, column sorting, instant filtering, hidden files and extension toggles, drive navigation.
- **Tabs & session**: vertical sidebar tabs, pin, new/switch/close, session and preferences restored from
  `%APPDATA%\Awaf\settings.json` (atomic write, local only, no telemetry).
- **Views**: details table and icon grid with real asynchronous image thumbnails and paged loading (400 rows per page).
- **Preview & Quick Look**: bounded text/code/Markdown-source preview, image preview with dimensions, folder summary,
  metadata; `Space` opens a centered Quick Look with previous/next navigation.
- **Search**: live current-folder filter; `Enter` runs a recursive background name search with scan stats.
- **File operations**: new folder/file, rename, batch rename, copy/cut/paste, Recycle Bin delete, confirmed permanent
  delete, progress/cancel, conflict-safe names (`- Copy`, `(2)`), undo for create/rename/batch rename/copy/move/permanent delete.
- **Command palette & custom menus**: `Ctrl+K` palette for commands, places and drives; custom right-click menu for files,
  multi-selection and empty folder space; properties dialog with SHA-256.
- **Appearance**: dark "Abyssal Aurora" and light "Morning Mist" themes, four accents, glass panels, custom frameless
  chrome, reduce-motion, all drawn by AwAUI.

## Screenshots

| Home (dark) | Icons with thumbnails |
| --- | --- |
| ![Home](docs/assets/screenshot-home-dark.png) | ![Icons](docs/assets/screenshot-icons-dark.png) |
| **Quick Look** | **Command palette** |
| ![Quick Look](docs/assets/screenshot-quicklook-dark.png) | ![Command palette](docs/assets/screenshot-command-dark.png) |
| **Context menu** | **Light theme** |
| ![Context menu](docs/assets/screenshot-context-dark.png) | ![Light theme](docs/assets/screenshot-files-light.png) |
| **Batch rename (v0.2.0)** | **About** |
| ![Batch rename](docs/assets/screenshot-batch-dark.png) | ![About](docs/assets/screenshot-about-dark.png) |

## Build & run

Requires **.NET 11 SDK** (C# 15, targets `net10.0-windows`) on Windows 10/11 x64. NativeAOT requires MSVC build tools.

```powershell
dotnet run --project src\Awaf.App -c Release -- "F:\gitlab\awa-fm\demo\Studio"
# optional flags: --gpu, --software, --light, --dark, --no-restore

python tools\make_demo.py            # synthetic demo workspace
python tools\make_icons.py           # transparent PNG + multi-size ICO from the supplied artwork
powershell -File scripts\verify.ps1  # build + xUnit tests + headless visual checks
powershell -File scripts\capture.ps1 # regenerate README screenshots
powershell -File scripts\publish-aot.ps1
```

## Quality (v0.2.1)

- 78 xUnit tests passing: core, file operations (batch rename conflicts/rollback, ZIP preview), settings, store flows,
  live folder watching with filter preservation, initial-folder preview regression, and headless UI pointer/keyboard/input flows.
- Headless software-rendered visual checks: 14 dark scenes + 4 light scenes with zero diagnostics.
- Real window launch verified with both software and D3D11 (`--gpu`) renderers; NativeAOT single exe (~12.4 MiB) launches.
- Installer verified end-to-end: silent per-user install, bundled LICENSE/notices present, silent uninstall with no leftovers.
- Recycle Bin integration manually verified for both files and non-empty folders.

## Documentation

- [Roadmap](ROADMAP.md) — v0.1 Orbit → v0.2 Pulse → v0.2.1 product fix/installer (current) → v0.3 Lens → v0.4 Flow → v0.5 Prism → v1.0
- [Arke research & comparison](docs/ARKE_RESEARCH.md)
- [Architecture](docs/ARCHITECTURE.md)
- [Keyboard guide](docs/KEYBOARD.md)
- [Changelog](CHANGELOG.md) · [Third-party notices](THIRD-PARTY-NOTICES.md)

## License

MIT. AwAUI is MIT; Lucide is ISC. Arke (AGPL-3.0) and Awam are referenced only for public product/engineering research;
no source code, icons or media from them are included. The app icon derives from the project-supplied
"future glass orbit folder" artwork ([source](docs/assets/icon-source.png)).
