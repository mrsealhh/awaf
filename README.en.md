<p align="center">
  <img src="docs/assets/awaf-icon.png" width="112" alt="Awaf icon" />
</p>

<h1 align="center">Awaf · Orbit through your files</h1>

<p align="center">
  <b>A native Windows file explorer built with C# 15, .NET 10 and AwAUI 0.3.16.</b><br/>
  Product benchmark: <a href="https://github.com/Koimsurai/Arke">Koimsurai/Arke</a>. Engineering route informed by
  <a href="https://github.com/mrsealhh/awam">Awam</a>. Independent implementation — no Arke/Awam source or assets.
</p>

![Awaf dark file view](docs/assets/screenshot-files-dark.png)

**Project page:** [mrsealhh.github.io/awaf](https://mrsealhh.github.io/awaf/) · **Repository:** [github.com/mrsealhh/awaf](https://github.com/mrsealhh/awaf) · **Releases:** [latest](https://github.com/mrsealhh/awaf/releases/latest) · **Feedback:** [Issues](https://github.com/mrsealhh/awaf/issues)

## Download

Go to **[Releases](https://github.com/mrsealhh/awaf/releases/latest)**:

- **Latest (v0.15.2 Echo)**: [`Awaf-Setup.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf-Setup.exe) installer or [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/latest/download/Awaf.exe) portable NativeAOT single file (~17 MiB) for Windows 10/11 x64. Release notes: [docs/releases/v0.15.2.md](docs/releases/v0.15.2.md).
- **v0.15.1 Echo**: native extended-client-area main window and real top-level popup context/tab menus. Release notes: [docs/releases/v0.15.1.md](docs/releases/v0.15.1.md).
- **v0.15.0 Echo**: isolated background file-index worker process, stale-while-revalidate incremental index, Quick Search state preservation. Release notes: [docs/releases/v0.15.0.md](docs/releases/v0.15.0.md).
- **v0.14.0 Helix**: custom card tray + close-to-tray, release-after-use/tray-idle memory policy, resizable preview pane. Release notes: [docs/releases/v0.14.0.md](docs/releases/v0.14.0.md).
- **v0.12.0 Zenith**: solid mode default ON + styled memory squeeze, virtualized Icons/Photos/Columns, crash-safe operation journal. Release notes: [docs/releases/v0.12.0.md](docs/releases/v0.12.0.md).
- **v0.11.1 Atlas**: folder sizes in listings + wider scrollable card context menus. Release notes: [docs/releases/v0.11.1.md](docs/releases/v0.11.1.md).
- **v0.11.0 Atlas**: dual-pane split view, external OLE drag-out, Windows Shell integration. Release notes: [docs/releases/v0.11.0.md](docs/releases/v0.11.0.md).
- **v0.8.0 Surge**: virtual scrolling, content search + saved filters, archive browsing, workspace backdrop, memory squeeze. Release notes: [docs/releases/v0.8.0.md](docs/releases/v0.8.0.md).
- **v0.7.0 Focus**: Minimal theme, Everything-style search cache, global Quick Search + MCP/CLI search, aggregated libraries, Quick Look find. Release notes: [docs/releases/v0.7.0.md](docs/releases/v0.7.0.md).
- **v0.6.0 Prism**: Theme Studio, operation history/redo, TAR/TAR.GZ creation, Ogg/Opus/MKV/WebM metadata and local read-only MCP/CLI. Release notes: [docs/releases/v0.6.0.md](docs/releases/v0.6.0.md).
- **v0.5.0 Flow+**: smart search/index, pausable queue/Task Center, TAR/GZ + ZIP creation, Quick Look polish and measured performance/memory. Release notes: [docs/releases/v0.5.0.md](docs/releases/v0.5.0.md).
- **v0.4.0 Flow**: Columns view, safe ZIP extraction and media metadata. Release notes: [docs/releases/v0.4.0.md](docs/releases/v0.4.0.md).
- **v0.3.3 Lens**: List & Photos views. Release notes: [docs/releases/v0.3.3.md](docs/releases/v0.3.3.md).
- **v0.3.2 Lens**: tab rename, duplicate, pin and close-others via context menu and palette. Release notes: [docs/releases/v0.3.2.md](docs/releases/v0.3.2.md).
- **v0.3.0 Lens**: rich Markdown rendering, 16-language syntax highlighting and per-folder view/sort memory. Release notes: [docs/releases/v0.3.0.md](docs/releases/v0.3.0.md).
- **v0.2.2 Pulse**: in-app auto-update with SHA-256 verification and rollback, GitHub guidance and Pages site. Release notes: [docs/releases/v0.2.2.md](docs/releases/v0.2.2.md).
- **v0.2.1 Pulse**: preview fix, ZIP preview, first Windows installer. Release notes: [docs/releases/v0.2.1.md](docs/releases/v0.2.1.md).
- **v0.2.0 Pulse**: [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/download/v0.2.0/Awaf.exe) — live sync + batch rename. Release notes: [docs/releases/v0.2.0.md](docs/releases/v0.2.0.md).
- **First release (v0.1.0 Orbit)**: [`Awaf.exe`](https://github.com/mrsealhh/awaf/releases/download/v0.1.0/Awaf.exe) — initial foundation build. Release notes: [docs/releases/v0.1.0.md](docs/releases/v0.1.0.md).
- Release assets follow the Awam convention: canonical `Awaf.exe` + `Awaf-Setup.exe`, 28 screenshots, `LICENSE`, `THIRD-PARTY-NOTICES.md` and `SHA256SUMS.txt` on the latest release; the first release ships a single portable `Awaf.exe`.

## Highlights (v0.15.2 · Echo)

**New in v0.15.2 — stable tray icon clicks, repeatable tray right-click menu, edge-to-edge main window without the outer native frame, and AwAUI upgraded to 0.3.16**

- **Tray left click/double click**: `NIN_SELECT`, `NIN_KEYSELECT`, `WM_LBUTTONUP` and `WM_LBUTTONDBLCLK` all map to the idempotent show/activate action, so duplicate version-4 notifications no longer toggle/flicker/hide; the explicit tray-menu show/hide toggle remains unchanged.
- **Tray right-click menu**: `AwafStore.RegisterHost` now accepts only the primary main-window `UIRoot`; short-lived popup roots no longer replace it (which had cleared `Root.Host` and left `Dispatcher` null after closing a menu, causing reopen to create a window on the tray thread). RuntimeMemory host attachment is also primary-only; repeated open/click-outside/reopen cycles work reliably.
- **No outer frame when restored**: the main window still uses native extended client-area chrome (DWM shadow, native resize, Aero Snap, title-bar hit codes), but normal-state `WM_NCCALCSIZE` now lets the custom chrome fill the entire window rectangle instead of leaving the native resize-frame strip visible around the outside; maximized sizing stays on its work-area calculation and the saved logical window size is stable across restarts.
- **AwAUI 0.3.16**: upgraded from 0.2.26; About/settings version labels now read the live assembly versions instead of hardcoded strings.
- **Tests**: full suite **1073/1073 pass** (added `WindowFrameFixTests`); Release build 0 warnings / 0 errors; live smoke verified edge-to-edge chrome, preserved DWM shadow, native hit-test codes and stable maximize/restore sizing.

## Earlier highlights (v0.15.1 · Echo)

**New in v0.15.1 — native extended-client-area main window and real top-level popup context/tab menus (fixes issue #1)**

- **Native window capabilities**: main window now uses `ExtendClientArea` (`WS_OVERLAPPEDWINDOW` with extended client area) plus native `NonClientHitTest`, restoring DWM shadow, resize borders, Aero Snap, Aero Shake, title-bar drag, double-click maximize and the system menu; interactive title-bar clusters stay client while caption buttons map to native hit codes (Snap Layouts on maximize hover, existing click handlers preserved).
- **True popup menus**: file/background/place/tab context menus now open in a separate owned topmost AwAUI window sized to the measured card (compact/comfortable density aware), with work-area flip/clamp placement, scrolling, Escape/click-outside dismissal and no clipping by the main window; headless preview/tests keep the inline overlay when no popup host is attached.
- **Tests**: 8 new `MenuPopupTests`; full suite **1068/1068 pass**; Release build 0 warnings / 0 errors; live Windows smoke verified shadow, hit codes, double-click/custom maximize, popup actions, Escape and deactivation.

## Earlier highlights (v0.15.0 · Echo)

**New in v0.15.0 — isolated background file-index worker process, stale-while-revalidate incremental index, Quick Search state preservation**

- **Index worker process**: `Awaf.exe --index-worker` low-priority hidden process over stdin/stdout JSON (ping/status/search/refresh/trim/shutdown), no ports/network/UI; main process uses `FileIndexWorkerClient` with lazy spawn/cancellation/timeouts/crash restart/in-process fallback so index memory stays out of the UI process; deferred post-first-frame prewarm; release memory / tray idle send trim.
- **Always-ready index**: stale persisted snapshot answers immediately while a low-priority background refresh runs; only missing index waits for build; delta add/update/remove/rename + dirty-directory rescan; FileSystemWatcher debounced incremental refresh with overflow full fallback and dirty restoration; bounded 8 roots / 128 MB worker cache + idle trim.
- **Quick Search UX**: closing preserves last query/mode/results/selection and reopens with silent refresh; explicit clear button/APIs; index readiness indicator (`索引就绪`/`更新中`/`直接扫描`).
- **Quality**: **1060/1060 tests pass**; Release build 0 warnings / 0 errors.

## Earlier highlights (v0.14.0 · Helix)

**New in v0.14.0 — custom card tray menu + close-to-tray, release-after-use / tray-idle memory release, draggable preview pane width**

- **Custom tray**: AwAUI card popup with status header (version, tab count, folder, memory), hover/keyboard/click-outside close, actions show/hide, quick search, task center, history, release memory, check updates, settings, exit; left-click toggle, double-click restore, dynamic tooltip, TaskbarCreated re-add; `CloseToTray` default on; single-instance mutex + pipe preserved.
- **Release after use**: `ReleaseMemoryNow()` cancels background work, clears caches and runs aggressive GC/working-set trim; `EnterTrayIdle()`/`LeaveTrayIdle()` stop watchers, release backdrop/caches while hidden and restore on show; coalesced post-use trim after overlays/search/queue drain.
- **Preview resize**: left-edge drag handle, 220–640px dynamic clamp, persisted width, Esc cancel; single-pane and dual-pane active preview.
- **Quality**: **1043/1043 tests pass**; Release build 0 warnings / 0 errors.

## Earlier highlights (v0.13.0 · Apex)

**New in v0.13.0 — bounded listing cache for instant folder/tab switching, deep runtime memory trim, NativeAOT size down to 17.26 MB (-19.7%)**

- **Smooth switching**: 16-entry / ~8 MB / 30s TTL listing cache with stale-while-revalidate; tab switch, back/forward and recent folders render cached rows with no Loading flicker, background silent revalidation; invalidated on refresh/mutations/watcher/trim/dispose; virtual views bypass.
- **Deep memory trim**: FileIndexService hot cache 3 roots / 24 MiB; TrimMemory/TrimNow clears thumbnail/preview/archive/folder-size/operation-journal/task payload/shell-icon work; minimize releases styled backdrop bitmap; navigation clears preview/archive caches.
- **Smaller binary**: safe NativeAOT feature switches + Size optimization + 296px embedded icon; `Awaf.exe` 21,482,496 → 17,262,080 bytes (-19.65%); installer shrinks accordingly.
- **Quality**: **1016/1016 tests pass**; Release build 0 warnings / 0 errors.

## Earlier highlights (v0.12.0 · Zenith)

**New in v0.12.0 — solid mode default ON + styled-mode memory squeeze, virtualized Icons/Photos/Columns large folders, crash-safe operation journal with resumable copy/move**

- **Solid default & memory**: fresh/legacy settings default solid ON (explicit false preserved); `MemoryBudgetProfile` Solid/Styled budgets lower shell icon, raster/glyph, retained image, thumbnail/preview caches; mode switches trim caches and clear styled-only assets; solid skips backdrop/glow/grid and Home OrbitArt drawing surface.
- **Large-folder virtualization**: Icons/Photos grids and Columns root/child panes render bounded windows with spacers/overscan; 5000-item metrics: Icons 105 cards / 867 nodes, Photos 60 cards / 642 nodes, Columns 36 rows / 488 nodes; thumbnails only for visible cards; keyboard/drag auto-scroll preserved.
- **Crash-safe operation journal**: atomic JSON journals, per-item status, startup pending-journal detection/notice, resume remaining items (skips completed/already-materialised, cleans `.part`, reuses conflict dialog) or discard cleanup; corrupt/unsafe journals ignored.
- **Quality**: **997/997 tests pass**; Release build 0 warnings / 0 errors.

## Earlier highlights (v0.11.0 · Atlas)

**New in v0.11.0 — dual-pane split view, external OLE drag-out to Explorer, and per-user Windows Shell integration**

- **Dual-pane split view**: `Ctrl+\` / toolbar / palette / Settings toggle; independent secondary pane location, history, listing, selection, preview, breadcrumbs, refresh/up; active-pane routing for keyboard, Quick Look, properties and file commands; dedicated secondary context menus; cross-pane drag-drop; persisted split state and last folder.
- **External drag-out**: release with no internal target outside the Awaf window starts native OLE `DoDragDrop` with `CF_HDROP` + `Preferred DropEffect` (move default, Ctrl copy), NativeAOT-safe manual COM vtables, virtual/missing/root/duplicate filtering.
- **Shell integration**: opt-in HKCU context-menu verbs (folder, folder background, file), experimental reversible per-user default folder/drive handler with backup + restore, injectable registry for tests, Settings status/controls, no HKLM/HKCR/admin changes.
- **Quality**: **964/964 tests pass** (+28: dual-pane 6, drag-out 10, shell integration 12); NativeAOT + installer rebuilt for 0.11.0.0; 28 screenshots.

## Earlier highlights (v0.10.0 · Nova)

**New in v0.10.0 — Explorer-style context menus, cross-partition/multi-view drag-drop with overwrite prompts, solid color mode, crash-safe recovery, startup latency and memory trim policy**

- **Native context menus**: Open with, Send to (Desktop/Documents/Downloads), quoted Copy as path, Paste into folder; background View/Sort/Properties; right-click place menus for sidebar favorites/pinned folders/drives and Home cards/drives.
- **Cross-partition drag-drop + conflict prompt**: drag selected rows to sidebar favorites/pinned folders/drives, Home cards/drives/recent folders and Columns rows/panes; replace/skip/keep-both dialog with apply-to-all, atomic file replace and directory merge; breadcrumbs/tabs/background/auto-scroll + external `WM_DROPFILES` import.
- **Solid mode & recovery**: flat opaque classic File Explorer appearance with calmer selection; crash-safe session snapshots and settings backup/restore.
- **Startup & memory**: tray/single-instance pipe deferred after first frame, async Shell icons, opt-in startup trace; `RuntimeMemory` host/store budgets, post-first-frame trim and tighter bounded caches.
- **Quality**: **936/936 tests pass**; performance/memory suites 65/65; 28 screenshots; NativeAOT + installer rebuilt for 0.10.0.0.

## Earlier highlights (v0.9.0 · Flux)

**New in v0.9.0 — drag & drop, nested archives + PDF/Office previews, Shell icons/recycle bin, tray/single-instance/window session, remappable shortcuts & accessibility**

- **Drag & drop + tab reorder**: drag selected files/folders (Details incl. virtualized rows, List, Icons, Photos) onto folder rows — default move, `Ctrl` copy through the pausable queue/Task Center/undo-redo; self/descendant/read-only guards; ghost, drop highlight, Esc cancel; drag sidebar tabs to reorder with active follow and persisted session order. 35 tests.
- **Archive depth & document previews**: nested archive chains (depth 8, nested cache 12/512 MB, ≤256 MB inner archive, breadcrumbs/back-forward/up/exit/tabs/session restore/read-only guards); 7z/RAR read-only via Windows bsdtar (controlled args, timeout, output caps, `.part` atomic extraction, friendly fallback); PDF metadata card (version/pages/encrypted/title/author/creator/producer/dates) and OOXML summaries/text previews (DOCX paragraphs, XLSX sheets/first 8×8 cells, PPTX slide count/titles) with strict caps and DTD/XXE disabled. 33 tests.
- **Shell icons + Recycle Bin virtual view**: real Windows icons via `SHGetFileInfoW`/`GetDIBits` (512-entry / 8 MB LRU + negative cache, glyph fallback, toggle), file rows/sidebar/drives/Home tiles; `awaf://recycle` virtual folder scanning fixed-drive `$Recycle.Bin\<SID>\$I/$R`, sidebar/home/recycle badge, origin/deleted/size columns, filter/sort, preview/properties, restore/permanent delete/empty with confirmations and read-only guards, safe tests. 18 tests.
- **Tray / single instance / window session**: raw Win32 tray icon with menu (Show, Quick Search, Task Center, History, Check updates, Exit), `TaskbarCreated` recreate, minimize-to-tray option; per-user named-pipe single instance forwarding first path into a new tab, `--new-instance` escape; window position/size/maximized persistence with multi-monitor clamping; clear recent places/files button. 36 tests.
- **Remappable shortcuts + accessibility**: 36 core actions remappable through Settings capture UI, validation/conflicts/reserved keys, persistence, reset one/all, dynamic F1 list/tooltips, fixed legacy aliases; `role`/`aria-label`/`aria-selected`/`aria-live` metadata and focus-visible styles across root/search/lists/tabs/status/dialogs/overlays. 31 tests.
- **Quality**: **782/782 tests pass** (+153: dnd 35, documents/archive depth 33, tray/session 36, shell/recycle 18, keymap/accessibility 31); **30 dark + 4 light** scenes zero diagnostics; 28 screenshots; real v0.8.0 → v0.9.0 upgrade, installer `0.9.0` silent install/uninstall, published CLI/MCP smoke verified. Honest note: startup ~176–578 ms and 3s home ~91.9–94.7 MB WS / 61.3–65.1 MB private (v0.8.0 153–218 ms / 85.4 / 56.0 MB) — Shell icons/tray/single-instance/UI state regression is queued for next optimization.

## Earlier highlights (v0.8.0 · Surge)

**New in v0.8.0 — virtual scrolling, bounded content search + saved filters, archive browsing, backdrop images, memory squeeze**

- **Virtual scrolling**: Details and List window-render large folders (>120 rows) with 8-row overscan, spacers, scroll controller, resize/density/list-column sync and keyboard auto-scroll over full rows; 10k rows render ~34 row nodes / 710 descendants (was 400 nodes + load-more); Icons/Photos/Columns keep paging.
- **Content search + saved smart filters**: `ContentSearchService` bounded streaming literal/phrase/multi-term AND search with mixed `type:/ext:/size:/modified:` filters, UTF-8/UTF-16 BOM, line/column/snippet highlight, caps and cancellation (~60 ms for 300 small files); Quick Search adds filename/content mode toggle (`Ctrl+Tab`, 180 ms debounce, scanned count, snippets, “内容” badge); saved search presets (inline save bar, up to 20, persisted, apply/delete chips); MCP 7th tool `awaf_search_content` and CLI `search-content ... [--root DIR] [--json]`.
- **Read-only archive browsing**: ZIP/TAR/TAR.GZ/TGZ open as virtual folders in the main list with nested navigation, breadcrumbs, back/forward, tabs/session restore, filter/sort; inner text/image/code/Markdown preview + Quick Look via a bounded temp cache (16 entries / 32 MB, preview ≤32 MB, open ≤256 MB, atomic/cleanup), read-only properties, safe whole-archive extract; all mutations guarded; archive bytes untouched.
- **Custom workspace backdrop**: Theme Studio local PNG/JPEG/WebP/BMP path ≤16 MB with 15/30/45/60% opacity, apply/clear/status/preview thumbnail, full decode validation, single-image mtime/size cache and invalidation, theme-aware dim overlay; `ResetAppearance` clears it; default off keeps prior DOM.
- **Memory squeeze**: lazy `Lazy<SvgDocument>` for 99 icons (first-access alloc 812 → 28 KiB); 64 MiB + 8-root byte-aware index cache LRU; thumbnail/preview budgets lowered to 32/16/32 MiB and 96/48/12 entries, lazy thumbnail CTS; `TrimMemory` on minimize; library origin cleanup; 16 KiB watcher buffers; coalesced Quick Places/drives TTL caches. Measured home 153–218 ms startup, ~85.4 MB WS / ~56.0 MB private 3 s after start (v0.7 run: 231–324 ms, 88.7 / 61.4 MB; framework variance noted); warm 12k search 0.407 ms, filtered 0.24 ms, 200k unmatched 1.44 ms.
- **Quality**: **629/629 tests pass** (+122: content 30, interop 2, backdrop 22, virtual scroll 22, archive browse 28, memory 18); **30 dark + 4 light** scenes zero diagnostics; **28 screenshots**; real v0.7.0 → v0.8.0 upgrade, installer `0.8.0` silent install/uninstall, published `--cli search-content` (3 hits) and `--mcp` 7 tools / `awaf_search_content` verified.

## Earlier highlights (v0.7.0 · Focus)

**New in v0.7.0 — Minimal theme, Everything-style search cache, global quick search + MCP/CLI search, customizable libraries, Quick Look find**

- **Minimal theme (`minimal` · 极简)**: sixth Theme Studio preset with neutral charcoal/ink dark and warm-paper light palettes, restrained graphite accent, no decorative glows/grid/gradient fills; explicit custom accent still overrides live; clear focus ring and readability retained; persisted/normalized.
- **Everything-style search engine**: immutable flat ordinal-uppercase name cache (`char[]` + offsets) in `FilenameIndex` with v1 index compatibility and bounded memory (~1.10× name chars; 8.4 MiB at 200k entries); `SearchIndexEngine` scans contiguous spans with compiled structured filters. 12k warm query 1.36 → 0.48 ms / 372 → 138 KB allocations; synthetic 100k/200k scan-heavy queries 3–8× faster (200k unmatched 9.16 → 1.74 ms, 200k CJK 17.9 → 3.68 ms, 100k multi selective 6.0 → 0.79 ms).
- **Global Quick Search + read-only MCP/CLI**: `Ctrl+Shift+S` overlay searches fixed drives (or custom roots) through cached per-root indexes with 120 ms debounce, stale-query cancellation, indexing progress/elapsed/root statuses, matched-term highlighting, `↑↓ Enter` open / `Ctrl+Enter` reveal / `Esc` close; MCP adds 6th tool `awaf_global_search` (read-only fresh index reuse, never builds/saves) and `awaf_search_files` optional `use_index`; CLI adds `search-all <query> [--root DIR]... [--max N] [--hidden] [--no-index]`.
- **Customizable aggregated libraries**: Downloads / Documents / Pictures / Music / Videos libraries with editable multi-source directories (known-folder defaults, dedupe, cap 16), enable toggles and reset; category kind filters (Downloads all, Documents document kinds, Pictures images, Music audio, Videos video); `awaf://library/<id>` virtual views with tabs/back-forward/session restore, origin-location column, real-path preview/rename/delete/copy/cut, read-only guards for virtual writes, debounced source watchers; aggregation caps 20k matched / 200k scanned / depth 16, skips reparse points; Settings → 聚合目录 editor.
- **Quick Look find & positioning**: `Ctrl+F` find bar with current/total count, `Enter` / `Shift+Enter` / `F3` / `Shift+F3` navigation, Esc layering, input-safe shortcuts; highlights current line (text/code) or rendered Markdown block plus all containing lines/blocks, and jumps with deterministic ScrollController offset after layout. Unsupported previews show a friendly hint.
- **Quality**: **507/507 tests pass** (+118: minimal 6, engine 19, quick search 17, interop +8, libraries 37, Quick Look find 31); **27 dark + 4 light** scenes zero diagnostics; **25 screenshots**; Release 0 warnings/errors; v0.6.0 → v0.7.0 real upgrade, installer `0.7.0` silent install/uninstall, published `--cli search-all` and `--mcp awaf_global_search` verified. Startup 231–324 ms; 3s home working set ~88.7 MB / private ~61.4 MB (~+6 MB vs v0.6.0 for bounded search cache, quick search, libraries and find state).

## Earlier highlights (v0.6.0 · Prism)

**New in v0.6.0 — Theme Studio, operation history & true redo, wider formats, local read-only MCP/CLI**

- **Theme Studio**: five distinct theme packs (Classic Aurora / Midnight / Forest / Sunset / Graphite) with dedicated backdrop, glow, panel and border tokens for both dark and light; custom accent `#RRGGBB` applied live through a dynamic stylesheet with derived hover/ink/soft/border/selected/glow tokens shared by root and all overlays; glass opacity 60/75/85/100%; comfortable/compact density; live preview, persistence, reset and legacy settings compatibility.
- **Operation History + true Redo**: redo stack (`Ctrl+Y` / `Ctrl+Shift+Z`) for new folder/file, rename, batch rename, copy, move, recycle-bin delete (now undoable via `$I/$R` restore), extract-to-subfolder and ZIP/TAR/TAR.GZ compression; `Ctrl+Shift+O` opens a modal history panel with separate undoable/redoable sections, kind icons, details, timestamps and states; undo 24 / redo 24 / history 60 bounded, conflict-safe failures keep entries.
- **Format breadth**: create TAR and TAR.GZ (USTAR + PAX long paths, nested roots, empty folders, deterministic ordering, `.part` atomic write, progress/cancel/pause, unique names, Toast undo, context menu & palette); Ogg Vorbis/Opus and Matroska/WebM metadata parsing alongside WAV/MP3/FLAC/MP4; TAR/TAR.GZ/TGZ preview summaries.
- **Local read-only MCP & CLI**: `Awaf.exe --mcp` exposes five stdio JSON-RPC tools (`awaf_list_directory`, `awaf_search_files`, `awaf_file_info`, `awaf_read_text`, `awaf_list_archive`); `--cli [--json] list|search|info|read|archive`; default off, no listening ports, no network, no UI/settings initialization and no user-file writes.
- **Focus fix**: root element now shares `store.AppRootRef`, so dialog close / Quick Look focus restoration and global shortcuts stay reliable.
- **Quality**: **389/389 tests pass** (+111: 24 theme, 28 history/redo, 24 formats, 35 interop), **24 dark + 4 light** scenes with zero diagnostics, 22 screenshots, NativeAOT single exe 16.33 MB / installer 7.43 MB; real published v0.5.0 → v0.6.0 upgrade, installer `0.6.0` silent install/uninstall, published `--cli --json list` and `--mcp` smoke verified. Startup to first window 114–141 ms; 3s home working set ~82.7 MB / private ~55.3 MB (~+3.6 MB vs v0.5.0 for the new theme/history/format/interop capabilities).

## Earlier highlights (v0.5.0 · Flow+)

**New in v0.5.0 — smart search, pausable task queue, archive workflow and measured performance/memory pass**

- **Smart search & persistent filename index**: `type:` / `ext:` / `size:` / `modified:` filters (English/Chinese aliases, ranges, relative days/dates) mixed with keywords; bounded index under `%LOCALAPPDATA%\Awaf\index` (200k entries, 50k folders, 10-minute TTL, checksum, corrupt/mismatched files ignored); in-memory hot LRU for up to 8 roots with on-disk stamp validation; banner shows indexing progress, `索引命中`, filter chips and warnings.
- **Pausable operation queue + Task Center (`Ctrl+Shift+J`)**: copy / move / delete / extract / ZIP compression run through a sequenced queue with true cooperative pause/resume checkpoints (streaming copy 256 KB chunks, partial target cleanup on cancel), cancel, retry, retry-all-failed, bounded 30-entry history, per-task pause/resume/cancel and status-bar quick controls.
- **Archive workflow**: unified `ZIP / TAR / TAR.GZ / TGZ / GZ` extraction with Zip Slip protection, bounded sizes, conflict policies, progress/cancel and atomic writes; **compress to ZIP** from context menu / palette with unique naming, progress, cancel and Toast undo.
- **Quick Look polish**: image zoom 50%–400% (`+` `-` `0` and toolbar, live percent chip, scroll-panning stage), copy preview text (`Ctrl+C` / buttons, 96 KB cap), copy path, PageUp/PageDown/Home/End scrolling and focus restoration on close.
- **Measured performance & memory**: `FileSystemEnumerable<FileEntry>` enumeration cuts 12k flat-folder listing 42.9 → 27.9 ms and allocations 5.84 → 4.69 MB; warm indexed search 4.8 → 1.36 ms (-85% allocations) and filtered indexed search 3.1 → 0.30 ms (-99.6% allocations); thumbnail/preview caches are bounded LRUs (decoded thumbs 120 entries / 48 MiB, pending raw 64 / 24 MiB, preview 16 / 64 MiB, failures 512), max 4 concurrent reads, generation cancellation and view-switch cleanup.
- **Quality**: **278/278 tests pass** (+119 vs v0.4.0), **23 dark + 4 light** scenes with zero diagnostics, 20 screenshots, real published v0.4.0 → v0.5.0 upgrade and installer `0.5.0` silent install/uninstall verified.

## Highlights (v0.4.0 · Flow)

**New in v0.4.0 — Columns, ZIP extraction & media metadata**

- **Columns view (`Ctrl+5`)**: Miller-style horizontal panes — current folder plus asynchronously expanded child folders (up to 5 panes, 200 entries/column) with loading/empty/error/truncation states. Child-column files support selection/preview/context menu/Quick Look; double-click navigates and resets. Persisted per folder and in Settings alongside the other four views.
- **Safe ZIP extraction**: `ArchiveService` blocks Zip Slip, enforces entry/total-size limits, supports Rename/Overwrite/Skip conflicts, progress, cancellation, atomic `.part` writes and cleanup. Context menu / palette offer 解压到子文件夹 (select new folder + Toast undo deletes it) and 解压到当前文件夹 (auto-renamed conflicts).
- **Audio/video metadata preview**: dependency-free bounded parsers for WAV, MP3, FLAC and MP4/M4A/M4V/MOV showing duration, resolution, codecs, bitrate, sample rate, channels and title/artist/album/year in a themed preview card + Quick Look (no payload loaded). Real miniature demo MP3/MP4 samples included.
- **Quality**: **159/159 tests pass** (+27: archive safety/limits/cancel, media parsers/UI, Columns async/selection/caps, ZIP UI undo), **23 dark + 4 light** scenes with zero diagnostics, 20 screenshots, real v0.3.3 → v0.4.0 upgrade and installer verified.

## Highlights (v0.3.3 · Lens)

**In v0.3.3 — List & Photos views**

- **List view (`Ctrl+3`)**: compact multi-column 228 px rows with tinted type icon, display name and muted type hint (or search location); context menu, Quick Look and keyboard navigation behave like other views.
- **Photos view (`Ctrl+4`)**: 212 px cards with 148 px cover thumbnails from the bounded async thumbnail pipeline (≤16 MB images), large tinted glyph + extension badge fallback for folders/non-images, name + type/size metadata and accent-ring selection.
- **Unified switcher**: four toolbar segment buttons, `Ctrl+1..4`, command palette commands, four-option Settings segment, and per-folder `FolderViews` + `DefaultView` support for `details` / `icons` / `list` / `photos` with nearest-ancestor inheritance. **132/132 tests**, 20 dark + 4 light scenes, 18 screenshots; v0.3.2 → v0.3.3 real upgrade and installer verified.

## Highlights (v0.3.2 · Lens)

**In v0.3.2 — tab management**

- **Tab context menu**: right-click a sidebar tab for 重命名标签页… / 复制标签页 / 固定或取消固定 / 关闭其他标签页 / 关闭标签页. Disabled entries grey out; `Esc`, backdrop click or any action closes the menu; focus returns to the workspace.
- **Rename / duplicate**: custom titles persist in `SavedTab.Title` (trimmed, max 48 chars; empty or the automatic title restores the default). Duplicating inserts a copy next to the source with the same location, title and pin, activates it and reloads the folder. The command palette gains rename / duplicate / pin / close-others commands.
- **Quality**: **130/130 tests pass** (store flow + headless UI right-click rename, duplicate, pin, close and Esc), **18 dark + 4 light** scenes with zero diagnostics and a new `tabs` screenshot (16 screenshots total); real v0.3.1 → v0.3.2 upgrade and installer `0.3.2` install/uninstall verified.

## Highlights (v0.3.1 · Lens)

**In v0.3.1 — hero refresh + Windows Quick Access favorites**

- **Home hero rebuilt**: the noisy hand-drawn folder/blue-halo illustration is replaced by a floating glass stage around the real 512 px app icon, with thin theme-aware orbital arcs, soft glow, two sparkles and two feature chips (“实时同步 · 静默刷新”, “Markdown · 语法高亮”).
- **Windows Quick Access imported**: pinned folders *and files* from File Explorer's Quick Access namespace (`shell:::{679f85cb-0220-4080-b29b-5540cc05aab6}`) appear at the front of the sidebar **收藏** grid in Explorer's order, followed by the canonical known folders. Desktop / Downloads / Documents / Pictures keep their canonical ids and icons; pinned files get file-kind icons and open/select in their parent folder; virtual entries such as This PC are skipped. Results are cached for 60 seconds. Implemented with raw shell PIDL traversal and vtable function pointers (no runtime COM interop), verified in a NativeAOT probe.
- **Quality**: **128/128 tests pass** (3 new Quick Access merging/reader tests), 17 dark + 4 light headless scenes with zero diagnostics, real upgrade from v0.3.0 to v0.3.1 and silent installer `0.3.1` install/uninstall verified.

## Highlights (v0.3.0 · Lens)

**In v0.3.0 — preview depth + folder memory**

- **Rich Markdown preview**: `.md` / `.markdown` / `.mdx` files render as structured documents in both the preview pane and Quick Look: ATX headings, paragraphs, blockquotes, horizontal rules, nested unordered/ordered/task lists, tables, fenced code blocks with language hints, plus bold / italic / bold-italic / strikethrough / inline code / links / autolinks / escapes and image placeholders. Raw HTML stays plain text (never executed). Pane renders up to 24 blocks (32 lines per code fence); Quick Look up to 360 blocks (160 fence lines), with explicit clip notes.
- **Syntax-highlighted source and config**: a dependency-free tokenizer covers C#, JavaScript, TypeScript, JSON, XML, HTML, CSS, Python, PowerShell, SQL, Go, Rust, Java/Kotlin, C/C++, Shell and YAML. Keywords, types, strings, comments, numbers, properties, functions and operators use theme-aware palettes (dark + light). Pane shows 26 lines; Quick Look shows up to 600 wrapped lines with line numbers. Multi-line block comments and Python triple-quoted strings persist across lines, and every tokenizer preserves exact source text.
- **Per-folder view & sort memory**: view mode, sort column and direction are saved per folder in `FolderViews` (case-insensitive, normalized, max 128 entries). Unconfigured subfolders inherit the nearest saved ancestor; unmapped folders keep the current preference. Settings → 浏览 shows the count and a "清除记忆" action. Old settings files load cleanly.
- **Quality**: **125/125 tests pass** (33 new Markdown parser / tokenizer / folder-memory cases), **17 dark + 4 light** headless scenes with zero diagnostics (new `markdown` and `code` scenes). Verified a real in-place upgrade from published v0.2.2 to v0.3.0 (helper exit 0, target `0.3.0.0`, relaunched process alive, backup/staging cleaned) and silent installer install/uninstall for `0.3.0.0`.

## Highlights (v0.2.2 · Pulse)

**In v0.2.2 — in-app auto-update + GitHub guide**

- **Software update center**: about 3 seconds after startup Awaf queries GitHub Releases `latest` over HTTPS and only accepts stable releases (draft/prerelease payloads are rejected). An available update never installs itself: the title bar gains an update button and a toast offers "查看更新". Check manually from Settings → 软件更新与 GitHub, About, or the palette (`Ctrl+K` → check update / open releases / open project page / open repository). Startup auto-check can be disabled in settings or for one run with `--no-update-check`.
- **Verified downloads**: `Awaf.exe` streams over HTTPS into `%LocalAppData%\Awaf\updates\` with live progress, cancel support and a 160 MB cap. The expected SHA-256 is taken from the GitHub asset `digest` (`sha256:…`) or `SHA256SUMS.txt`; missing checksums or mismatches delete the file and refuse the update. GitHub timeouts and rate limits surface friendly Chinese messages and leave the current version untouched.
- **Safe restart & rollback**: the verified new binary runs as an update helper (`--apply-update <oldPid> <targetPath>`), waits for the old window to exit, backs up `Awaf.exe` to `Awaf.exe.awaf-backup`, swaps the binary with retries and SHA-256 verification, then launches it. If the new process exits non-zero within 2.5 seconds or fails to launch, the backup is restored and the old version relaunched. Logs: `%LocalAppData%\Awaf\update.log`.
- **Skip a version**: "跳过此版本" suppresses the startup toast for that release (manual checks still show it) and can be undone; persisted as `SkippedUpdateVersion`.
- **GitHub guidance everywhere**: home has an "开源协作 · GitHub 发布与引导" strip (project page / Releases / repository), settings has an update & GitHub section, About has check-update / repository / project-page buttons, and the update dialog links to the release page and GitHub home. Buttons open the default browser and external URLs are restricted to HTTPS on `github.com` / `mrsealhh.github.io`.
- **GitHub Pages landing page**: [mrsealhh.github.io/awaf](https://mrsealhh.github.io/awaf/) (`docs/index.html`) with downloads, update flow, screenshots, FAQ and checksum guidance.
- **Quality**: **92/92 tests pass** (14 new update tests including a real headless UI flow from opening the update center through downloading from a fake GitHub to the verified Ready state), **15 dark + 4 light** headless scenes with zero diagnostics (new `update` scene). Verified a real upgrade from the published v0.2.1 binary to v0.2.2 (helper exit 0, target replaced with `0.2.2.0`, new process alive, backup/staging cleaned), plus silent installer install/uninstall.

**v0.2.1 — preview fix, ZIP preview, installer**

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
| **Software update center (v0.2.2)** | **ZIP archive preview (v0.2.1)** |
| ![Update center](docs/assets/screenshot-update-dark.png) | ![ZIP preview](docs/assets/screenshot-archive-dark.png) |
| **Rich Markdown preview (v0.3.0)** | **Syntax-highlighted code (v0.3.0)** |
| ![Markdown preview](docs/assets/screenshot-markdown-dark.png) | ![C# syntax highlighting](docs/assets/screenshot-code-dark.png) |
| **Theme Studio (v0.6.0)** | **Operation History & Redo (v0.6.0)** |
| ![Theme Studio](docs/assets/screenshot-theme-dark.png) | ![Operation history](docs/assets/screenshot-history-dark.png) |
| **Minimal theme (v0.7.0)** | **Global Quick Search (v0.7.0)** |
| ![Minimal theme](docs/assets/screenshot-minimal-dark.png) | ![Quick Search](docs/assets/screenshot-quicksearch-dark.png) |
| **Custom aggregated libraries (v0.7.0)** | **Theme Studio (v0.6.0)** |
| ![Aggregated library](docs/assets/screenshot-library-dark.png) | ![Theme Studio](docs/assets/screenshot-theme-dark.png) |
| **Content search (v0.8.0)** | **Archive browsing (v0.8.0)** |
| ![Content search](docs/assets/screenshot-content-dark.png) | ![Archive browsing](docs/assets/screenshot-archivebrowse-dark.png) |
| **Workspace backdrop (v0.8.0)** | **Virtualized list (v0.8.0)** |
| ![Workspace backdrop](docs/assets/screenshot-backdrop-dark.png) | ![Minimal theme](docs/assets/screenshot-minimal-dark.png) |

## Build & run

Requires **.NET 11 SDK** (C# 15, targets `net10.0-windows`) on Windows 10/11 x64. NativeAOT requires MSVC build tools.

```powershell
dotnet run --project src\Awaf.App -c Release -- "F:\gitlab\awa-fm\demo\Studio"
# optional flags: --gpu, --software, --light, --dark, --no-restore, --no-update-check

python tools\make_demo.py            # synthetic demo workspace
python tools\make_icons.py           # transparent PNG + multi-size ICO from the supplied artwork
powershell -File scripts\verify.ps1  # build + xUnit tests + headless visual checks
powershell -File scripts\capture.ps1 # regenerate README screenshots
powershell -File scripts\publish-aot.ps1
powershell -File scripts\publish-installer.ps1 -Version 0.9.0

# local read-only CLI (no window, no settings writes) / MCP stdio server (default off)
.\.\artifacts\publish-aot\Awaf.exe --cli --json list demo\Studio --limit 5
.\.\artifacts\publish-aot\Awaf.exe --cli --json search-all notes --root demo\Studio --max 20
.\.\artifacts\publish-aot\Awaf.exe --mcp   # newline-delimited JSON-RPC 2.0 over stdin/stdout
```

## Quality (v0.9.0)

- 782 xUnit tests passing: drag-drop/tab reorder 35, archive depth/document previews 33, tray/session 36, Shell icons/Recycle Bin 18, keymap/accessibility 31, plus all earlier 629.
- Headless scenes: 30 dark + 4 light, zero diagnostics; 28 screenshots regenerated; Release build 0 warnings / 0 errors.
- NativeAOT `Awaf.exe` 20,628,992 bytes (~19.7 MB), Inno Setup `Awaf-Setup.exe` 8,673,115 bytes (~8.3 MB); real v0.8.0 → v0.9.0 upgrade, installer `0.9.0` silent install/uninstall, published CLI/MCP smoke verified.
- Honest startup/memory note: added Shell icon cache, tray hidden window/icon, single-instance pipe and UI state; measured ~176–578 ms startup and ~91.9–94.7 MB WS / 61.3–65.1 MB private at 3s (v0.8.0: 153–218 ms, 85.4 / 56.0 MB). Next release targets startup/resident recovery.

## Documentation

- [Roadmap](ROADMAP.md) — v0.1 Orbit → v0.2 Pulse → v0.2.1 product fix/installer → v0.2.2 updater/GitHub guide → v0.3.0 Lens preview depth → v0.3.1 hero + Quick Access → v0.3.2 tabs → v0.3.3 List/Photos → v0.4.0 Flow: Columns, ZIP extraction, media metadata → v0.5.0 Flow+: smart search/index, operation queue/Task Center, TAR/GZ + ZIP creation, Quick Look polish, measured performance/memory → v0.6.0 Prism: Theme Studio, history/redo, wider formats, local read-only MCP/CLI → v0.7.0 Focus: Minimal theme, search cache, global Quick Search + MCP/CLI, aggregated libraries, Quick Look find → v0.8.0 Surge: virtual scrolling, content search, archive browsing, backdrop, memory squeeze → v0.9.0 Flux: drag & drop + tab reorder, nested archives + 7z/RAR + PDF/Office previews, Shell icons/Recycle Bin, tray/single-instance/window session, remappable shortcuts + accessibility (current) → v0.9.x/v1.0 split tabs/dual-pane, external drag & drop, Shell extensions, bilingual UI, plugins, persistent full-text/NTFS USN index, startup recovery, signing → v1.0
- [Project page](https://mrsealhh.github.io/awaf/) · [Arke research & comparison](docs/ARKE_RESEARCH.md)
- [Architecture](docs/ARCHITECTURE.md)
- [Keyboard guide](docs/KEYBOARD.md)
- [Changelog](CHANGELOG.md) · [Third-party notices](THIRD-PARTY-NOTICES.md)

## License

MIT. AwAUI is MIT; Lucide is ISC. Arke (AGPL-3.0) and Awam are referenced only for public product/engineering research;
no source code, icons or media from them are included. The app icon derives from the project-supplied
"future glass orbit folder" artwork ([source](docs/assets/icon-source.png)).
