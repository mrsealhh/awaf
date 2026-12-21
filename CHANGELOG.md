# Changelog

All notable changes to Awaf are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/)
and versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

- v0.3.0 · Lens work in progress (virtual scrolling, split view, richer previews).

## [0.2.1] - 2026-12-21

**Pulse product-polish release: preview fix, ZIP preview, Windows installer.**

### Fixed

- **Initial auto-selected folder preview stuck on "正在准备预览…"**: background continuations without a
  `SynchronizationContext` read reactive state before dispatcher-queued updates landed (selection vs. old empty
  listing), clearing the preview target. Added `AwafStore.UiThread.cs` with `SwitchToUiThread` / `RunOnUiAsync` /
  `AwaitOnUiAsync`; navigation, preview, Quick Look, search, thumbnails, hashing and file operations now resume on the
  owning UI dispatcher before reading or writing reactive state. Regression test added; `E:\` root verified.

### Added

- **ZIP archive summary preview**: `.zip` files show entry count, uncompressed/compressed totals, ratio and an entry
  list (first 6 in the pane, 24 in Quick Look) with a new `PreviewKind.Archive`; corrupt ZIPs and >1 GB archives are
  handled with friendly states; non-ZIP archives explain the limitation. Metadata rows for 条目 / 解压后 / 压缩数据.
- **Windows installer**: `installer/Awaf.iss` + `scripts/publish-installer.ps1` produce `Awaf-Setup.exe` via Inno Setup 6
  (per-user install by default, Start Menu, optional desktop icon, bundled LICENSE/notices, uninstaller). Silent
  install/uninstall verified end-to-end.
- Full executable metadata (`AssemblyTitle`, `Product`, `Description`, `Company`, `Authors`, `Copyright`).
- New headless `archive` scene, README screenshot, release notes for `v0.2.1`.

### Changed

- Version labels bumped to `0.2.1`; folder preview metadata no longer duplicates the child count; ZIP preview header
  text shortened; capture/verify/CI scene lists include `archive`.
- Docs updated across README (zh/en), ROADMAP, ARCHITECTURE, ARKE_RESEARCH, releases and CHANGELOG.

### Quality

- **78 / 78 tests pass** (5 new tests: first-folder preview regression, ZIP totals/entries, corrupt/non-ZIP handling,
  ZIP bounded listing, ZIP preview + Quick Look UI flow); Release build 0 warnings/errors.
- 14 dark + 4 light headless scenes, zero diagnostics; real window launch on software and D3D11 re-verified.
- NativeAOT `Awaf.exe` 12,975,104 bytes; `Awaf-Setup.exe` 6,614,929 bytes; checksums in `SHA256SUMS.txt` and release notes.

## [0.2.0] - 2026-12-21

**Pulse — live folder watching and batch rename.**

### Added

- **Live folder sync** (`AwafStore.Watch.cs`): `FileSystemWatcher` on the active folder with a 320 ms debounce and a
  quiet reload pipeline that preserves filter, search, selection, preview pane, Quick Look and open overlays.
  Status bar shows a "实时同步" chip with green pulse dot. Hidden/system changes are ignored unless hidden files are
  shown; watcher setup failures degrade silently to manual `F5`; reloads wait for Awaf's own copy/delete tasks and
  re-check once after a modal dialog closes. Selected files rewritten in place refresh their preview.
- **Batch rename** (`FileOperationService.RenameBatchAsync` + prompt): template tokens `{name}`, `{n}` /
  `{nn}`… zero-padded counters, `{ext}`; extensions are preserved automatically unless `{ext}` appears. All names
  are validated before touching disk (unknown/unbalanced tokens, invalid names, duplicates and collisions with
  unselected entries). Renames run in two phases (`source → temp → final`) so swaps and reorders inside the batch
  are safe; any failure rolls back. `F2`, the context-menu quick action, a dedicated multi-selection menu item and
  the command palette all open the batch prompt; success pushes an undo entry and a Toast "撤销" action.
- `tools/Awaf.Preview` scene `batch` (multi-selection batch rename dialog) and README screenshot.
- Tests for template rendering, explicit `{ext}`, invalid templates, collision rollback, Store prompt + undo,
  watcher add/delete quiet refresh with filter preservation, and real `Ctrl+A → F2 → confirm → toast undo` UI flow.

### Changed

- Version bumped to `0.2.0` in assembly metadata, sidebar footer, Home hero, About dialog, command palette copy
  and Settings about card. About now describes live sync and batch rename.
- `F2` shortcut help and command palette entry renamed to "重命名 / 批量重命名".
- `scripts/capture.ps1`, `scripts/verify.ps1` and CI include the new `batch` scene (13 dark + 4 light scenes).
- Docs updated for v0.2.0 across README (zh/en), ROADMAP, ARCHITECTURE, ARKE_RESEARCH, KEYBOARD and CHANGELOG.
- Release assets follow Awam's conventions: canonical portable `Awaf.exe`, screenshots, `LICENSE`,
  `THIRD-PARTY-NOTICES.md` and `SHA256SUMS.txt`; release notes archived under `docs/releases/`.

### Quality

- **73 / 73** xUnit tests passing, zero warnings.
- Real window launch re-verified on software and D3D11 renderers; NativeAOT single-file publish re-verified.
- Deferred to v0.3.0: virtual scrolling and background incremental enumeration (paging remains 400 rows per page).
  Deferred to v0.4.0: persistent filename index, content search and operation queue. Folder watching is intentionally
  non-recursive (the current folder only).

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

[Unreleased]: https://github.com/mrsealhh/awaf/compare/v0.2.1...HEAD
[0.2.1]: https://github.com/mrsealhh/awaf/releases/tag/v0.2.1
[0.2.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.2.0
[0.1.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.1.0
