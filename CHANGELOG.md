# Changelog

All notable changes to Awaf are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/)
and versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

- v0.2.0 · Pulse work in progress (live folder watching, batch rename).

## [0.1.0] - 2026-12-21

**Orbit — foundation release.**

### Added

- New C# 15 / .NET 10 / AwAUI **0.2.26** Windows desktop repository `awaf`, split into `Awaf.Core`, `Awaf.App`,
  `Awaf.Tests` and `Awaf.Preview`.
- Custom frameless title bar, eight-way resize edges, vertical sidebar tabs (new, close, pin, session restore),
  Home dashboard with a `DrawingSurface` orbit illustration, quick access, recents and drive capacity.
- Real folder browsing: breadcrumb / editable address bar, back / forward / up, refresh, natural sorting,
  folders-first, name / modified / type / size sort, live filter, hidden & system file toggle, extension toggle.
- Details table and icon grid views with asynchronous real image thumbnails and 400-item paging.
- Recursive background filename search with scan statistics, truncation notice and result location hints.
- Right-hand preview pane (inline raster images with dimensions, text / code / Markdown source, folder summary,
  metadata, friendly unsupported states) and Space-triggered Quick Look with previous / next navigation.
- File operations: create folder / file, rename (including case-only), recursive copy, move, conflict-safe
  `- Copy` / `(2)` naming, Recycle Bin deletion, confirmed permanent delete, background task progress with cancel,
  and undo for create / rename / copy / move / permanent delete.
- Command palette (`Ctrl+K` / `Ctrl+Shift+P`) covering commands, places, pinned folders, recent locations and drives.
- Custom right-click menu for files, multi-selection and empty folder space, with quick-action strip and shortcuts.
- Properties dialog with attributes, timestamps, path, link target and background SHA-256; settings drawer with
  theme, four accents, reduce motion, browsing behavior, default view and preview pane; atomic JSON persistence.
- Project icon derived from the supplied "future glass orbit folder" artwork (`tools/make_icons.py`): transparent
  512px PNG + multi-resolution `.ico`.
- Deterministic synthetic demo workspace (`tools/make_demo.py`, `demo/Studio`) and headless screenshot renderer
  (`tools/Awaf.Preview`) covering 12 dark scenes and light-theme variants with zero diagnostic warnings/errors.

### Changed / Fixed during development

- Registered the host dispatcher in `AwafStore.RegisterHost` and delayed the initial load to `Start()` so background
  state writes marshal through the UI thread instead of racing the first frame.
- Added Escape handling inside Portal overlays (settings drawer, modal panels, Quick Look window) because portal
  content lives outside `app-root` and does not bubble key events to the root handler.
- Small-scope polish: compact search placeholder, left-aligned sortable headers, native focus-ring overrides for
  borderless fields, command-palette list height.

### Quality

- 66 xUnit tests passing (core, file operation, settings, store, headless UI pointer/keyboard/input tests).
- Real window launch verified with software rendering and D3D11 (`--gpu`); NativeAOT single-file publish verified
  (about 12.8 MB) and launched successfully.
- Recycle Bin integration verified manually for both a file and a non-empty folder.

### Known limitations (planned for later versions)

- Large folders are paged at 400 rows rather than virtualized; no incremental background enumeration yet.
- No folder watcher / auto-refresh, no persistent filename index, no global search or content search.
- No rich Markdown rendering, syntax highlighting, PDF, Office, audio / video or archive previews.
- No split view, list / columns / photos views, folder-specific view memory, drag & drop, batch rename, redo or
  operation queue.
- No real Windows Shell icons, Shell context-menu extensions, default file-manager replacement, tray, installer or
  auto-update; single window only; Chinese UI only.

[Unreleased]: https://github.com/mrsealhh/awaf/compare/v0.1.0...HEAD
[0.1.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.1.0
