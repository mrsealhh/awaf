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

## Highlights (v0.1.0 · Orbit)

- **Browsing**: real folder enumeration off the UI thread, clickable/editable breadcrumbs, back/forward/up, refresh,
  natural sorting, folders-first, column sorting, instant filtering, hidden files and extension toggles, drive navigation.
- **Tabs & session**: vertical sidebar tabs, pin, new/switch/close, session and preferences restored from
  `%APPDATA%\Awaf\settings.json` (atomic write, local only, no telemetry).
- **Views**: details table and icon grid with real asynchronous image thumbnails and paged loading (400 rows per page).
- **Preview & Quick Look**: bounded text/code/Markdown-source preview, image preview with dimensions, folder summary,
  metadata; `Space` opens a centered Quick Look with previous/next navigation.
- **Search**: live current-folder filter; `Enter` runs a recursive background name search with scan stats.
- **File operations**: new folder/file, rename, copy/cut/paste, Recycle Bin delete, confirmed permanent delete,
  progress/cancel, conflict-safe names (`- Copy`, `(2)`), undo for create/rename/copy/move/permanent delete.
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

## Quality (v0.1.0)

- 66 xUnit tests passing: core, file operations, settings, store flows, and headless UI pointer/keyboard/input flows.
- Headless software-rendered visual checks: 12 dark scenes + 4 light scenes with zero diagnostics.
- Real window launch verified with both software and D3D11 (`--gpu`) renderers; NativeAOT single exe (~12.8 MB) launches.
- Recycle Bin integration manually verified for both files and non-empty folders.

## Documentation

- [Roadmap](ROADMAP.md) — v0.1 → v0.2 Pulse → v0.3 Lens → v0.4 Flow → v0.5 Prism → v1.0
- [Arke research & comparison](docs/ARKE_RESEARCH.md)
- [Architecture](docs/ARCHITECTURE.md)
- [Keyboard guide](docs/KEYBOARD.md)
- [Changelog](CHANGELOG.md) · [Third-party notices](THIRD-PARTY-NOTICES.md)

## License

MIT. AwAUI is MIT; Lucide is ISC. Arke (AGPL-3.0) and Awam are referenced only for public product/engineering research;
no source code, icons or media from them are included. The app icon derives from the project-supplied
"future glass orbit folder" artwork ([source](docs/assets/icon-source.png)).
