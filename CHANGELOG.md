# Changelog

All notable changes to Awaf are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/)
and versions follow [Semantic Versioning](https://semver.org/).

## [0.21.11] - 2026-12-31

**Halo v3 patch: mmap 列式索引 v3 + 并行掩码检索 + 索引目录剪枝 + 快照生命周期回收。**

### Changed

- **索引格式 v3（`FilenameIndexFormat.cs`）**：8 字节对齐 mmap 列式布局；distinct UTF-8 名字池（每条名字只存一次）+ 紧凑文件夹池；每条 26 字节列数据（nameRef/meta/size/精确 modified/created 时间戳）；`TryLoad` 直接零拷贝映射文件，不再反序列化进托管堆；旧 v2 索引自动忽略并重建。
- **快速加载与校验**：`TryLoad` 使用只读 `MemoryMappedFile` 直接映射，CRC32C（SSE4.2/Arm 加速）校验 + 并行结构校验；warm 1M 条目加载约 11 ms p50（旧 164–269 ms 冷加载）。
- **搜索内核重写（`SearchIndexEngine.cs`）**：distinct-name 掩码首遍预筛（42 位字符掩码 + 22 位 lowercase byte-bigram 布隆签名）→ SIMD/UTF-8 无分配匹配 → 按核并行分块小顶堆 Top-K → 仅最终 K 条物化 `SearchHit`/路径；保持全部排序/filter/overlay/截断语义与顺序结果一致；`report` / 中文 / 精确 / 未命中查询 1M 条目 P50 约 8.2 / 6.5 / 2.1 / 1.3 ms，分配约 350–394 KB/op。
- **索引剪枝（`IndexPruneRules.cs`）**：默认跳过 `$Recycle.Bin`、`System Volume Information`、`node_modules`、`.git`、`.hg`、`.svn`、`__pycache__`、`venv`、`target`、`.vs`、`.idea` 等目录内容（目录项本身保留可搜），`bin`/`obj` 仅在父目录存在项目/解决方案文件时跳过；支持 `AWAF_INDEX_PRUNE` 环境变量增删规则；`FilenameIndex.Build`/`RescanDirectories` 与 `NtfsUsnIndex` MFT/USN 增量路径同步应用。
- **快照生命周期与内存回收**：`FilenameIndex` 支持引用计数租约（`Acquire`/`Touch`）与确定性 `Dispose`；`IndexWorkerEngine` 搜索/刷新/持久化全程持租约，替换/淘汰/卸载/Trim 时立即释放旧 mmap 视图与文件句柄；`FileIndexService` 缓存、`LocalTools` 与 `NtfsUsnIndex` 临时 MFT 列表同样在合适时机释放；大构建后主动压缩托管堆。
- **Benchmark**：新增 `tools/Awaf.Bench --index-bench [N]`，实测 1M 条目：构建 787 ms、保存 132 ms、文件 58.0 MB、加载 23.9 ms（warm ~11 ms）、加载后托管堆 0.09 MB；100k 条目加载 8.9 ms、report/cjk P50 3.3 / 2.5 ms。

### Tests

- 索引/搜索/Worker/内存/USN/剪枝定向回归 **296 + 97 项全部通过**（另有 66 项生命周期扩展测试通过）；未运行完整 UI 全量套件。

## [0.21.10] - 2026-12-30

**Halo patch: 修复活跃目录下 overlay 合并导致的内存膨胀（worker 2.5 GB+ → 数百 MB 有界）。**

### Fixed

- **`FilenameIndex.ApplyDelta` 改为直接列式合并**：不再 `MaterializeEntries()` 生成数百万个字符串/`IndexEntry` 对象再重建；按名字字符区间哈希桶匹配 removals/upserts，直接输出新的列数组，仅分配目标快照本身。
- **overlay 合并阈值提高**：从 12,000 条/120 秒提高到 25,000 条/600 秒，避免活跃 git worktree/日志目录下频繁合并整盘快照造成瞬时分配和 GC 堆长期驻留。
- 背景持久化/合并后的堆压缩 + working-set trim 保留，稳定内存目标数百 MB；USN 映射仍按需加载并空闲卸载。
- 相关 IndexWorker/Search/Overlay/Search 测试 **169 / 170 通过**，1 项 watcher 时序测试并行负载下超时、单独重跑通过。

## [0.21.9] - 2026-12-30

**Halo patch: `Awaf.IndexService` high-privilege named-pipe index service + automatic client fallback.**

### Changed

- 新增独立 `src/Awaf.IndexService`（NativeAOT exe，可注册为 Windows 服务 `AwafIndexService`）：
  - 以高权限/服务身份运行 `IndexWorkerEngine`（USN/MFT、常驻紧凑索引、watcher + overlay），默认索引目录 `%ProgramData%\Awaf\index`；
  - 通过命名管道 `\\.\pipe\awaf-index-v1` 提供同一套 newline-JSON 协议，服务跨 UI 重启保留内存索引，普通用户无需管理员权限也能读 MFT/USN；
  - 支持 `--console`（前台调试）与 `--index-dir`；`scripts/install-index-service.ps1` 可注册并启动服务。
- **客户端自动双传输**：设置 → 索引与搜索诊断新增「优先使用后台索引服务（AwafIndexService）」（默认开启）。开启时 `FileIndexWorkerClient` 先尝试连接命名管道；连上后所有搜索/状态/刷新走服务；服务未安装、未启动或断开时自动回退现有 `Awaf.exe --index-worker` 子进程，再失败才 in-process fallback。
- 安装包包含 `Awaf.IndexService.exe`（不自动注册服务，需管理员运行安装脚本或 `sc create`）；服务可长期常驻、跨重启保留索引。
- 验证：命名管道控制台模式 + 客户端搜索 smoke test 通过（`fromIndex=True`、命中临时文件）；IndexWorker/MemoryRelease/Everything 相关 **31 / 31 通过**。

## [0.21.8] - 2026-12-30

**Halo patch: optional Everything engine provider (SDK) with automatic built-in compact-index fallback.**

### Changed

- 设置 → 索引与搜索诊断新增「优先使用 Everything 引擎（需要本机安装 Everything + Everything64.dll）」开关：开启且检测到 Everything SDK 时，全局文件名搜索通过 `Everything_SetSearchW / Everything_QueryW / Everything_GetResultFullPathNameW` 委托给 Everything 服务，Awaf 进程不加载索引；未安装/未运行/查询失败或带 Awaf 专有筛选（type:/ext:/size:/modified:）时自动回退内置紧凑索引。
- DLL 解析顺序：显式 `EverythingDllPath` 设置 → 环境变量 `AWAF_EVERYTHING_DLL` → 应用目录 / tools / Program Files (x86)\Everything。
- 结果会转换为 Awaf 的 `FileEntry` / `QuickSearchHit`（路径、大小、修改/创建时间、隐藏/系统属性、类型分类），并沿用 Awaf 的排序/截断显示；结果按固定盘范围过滤。
- 新增 `EverythingSearchProviderTests`；Everything + QuickSearch 测试通过。

## [0.21.7] - 2026-12-30

**Halo patch: compact columnar FilenameIndex v2 + lazy/idle-unloaded USN maps (数百 MB 级常驻内存).**

### Fixed / Changed

- **FilenameIndex 改为紧凑列式存储**：不再为每条 `IndexEntry` 保存独立对象/字符串；改为名字字符池 + 偏移 + `folderId` + flags/kinds/sizes/modified/created 列数组，去掉重复的规范化大写字符缓冲，搜索直接用大小写不敏感区间匹配。公开 `Entries` 仍按需物化 `IndexEntry`，API/测试行为保持不变。
- **索引持久化 v2**：新格式直接序列化列数组；兼容读取旧版 v1 文件并自动在内存升级，下一次保存写为 v2。
- **USN FileId 映射懒加载 + 空闲卸载**：启动/预热不再反序列化 4 盘 USN 映射；30 秒无变动且 overlay 已合并持久化后释放该根 USN 映射，下次有变化再按需从边车加载，快照与边车保持成对一致。
- **实测**：本机 C/D/E/F 四个固定盘约 460 万条索引快照常驻 GC 堆从约 1.0 GB+ 降到 **约 498 MB**（估算 491 MB）；idle 后 USN 映射卸载，总常驻保持几百 MB 级；F:\ query `feedback_management` 55 ms / 15 hits，零命中 95 ms。
- **测试**：SearchEngine/Search/IndexWorker/QuickSearch/NtfsUsnIndex/Overlay/MemoryFootprint 相关 **205 / 205 通过**；`FilenameIndex.FormatVersion` 更新为 2（兼容读取 v1）。

## [0.21.6] - 2026-12-30

**Halo patch: real-time USN delta overlay (O(delta) updates, no per-event snapshot rebuilds) and overlay-based instant initial catch-up.**

### Fixed / Changed

- **Real-time index updates without snapshot copies**: watcher events on USN roots now trigger a debounced (~250 ms, earliest-deadline so continuous churn cannot starve it) background USN delta job. `NtfsUsnIndex.TryReadIncrementalDeltaInPlace` replays only the journal delta into the existing FileId map and publishes an immutable `FilenameIndexOverlay`; search scans the base snapshot skipping overridden/removed keys and merges overlay entries using the same global Top-K ranking/filters. No 2M-entry snapshot copy or USN dictionary copy per change.
- **Overlay compaction/persistence**: overlays are compacted into a fresh base snapshot when they reach ~12k changes or 120 s, then persisted in the background together with the advanced USN checkpoint (snapshot+sidecar stay consistent; background persistence defers while an overlay is pending). Search stays correct across compaction.
- **Instant initial validation**: first query after loading a persisted snapshot+sidecar uses the same O(delta) overlay catch-up instead of `ApplyDelta` copying millions of entries; zero-hit queries also force an on-demand delta replay. Full rebuilds remain only for truncated/missing indexes or journal wrap/corruption.
- **Watcher resilience**: earliest-deadline timer ensures updates land during continuous git/build churn; watcher errors dispose the faulted watcher so the next commit recreates it.
- **Measured on F:\ (~1.97M entries)**: cold first query 1.8 s (load index+sidecar, overlay catch-up), warm query 17–19 ms; file created under F:\ visible after 900 ms (19 ms query), deleted file gone after 900 ms (19 ms), no snapshot rebuild or persistence in between.
- **Tests**: added `FilenameIndexOverlayTests` (removals/upserts/filters/materialization); IndexWorker/SearchEngine/overlay tests pass; full suite run recorded in release verification.

## [0.21.5] - 2026-12-30

**Halo patch: stop watcher-driven rebuild storms / 3 GB worker heap growth, disable engine IdleTrim in resident mode, and rank search results by global Top-K.**

### Fixed / Changed

- **USN roots no longer rebuild per watcher event**: v0.21.4's resident worker rebuilt 2M-entry snapshots + copied USN dictionaries on nearly every file change (active git worktrees/logs), driving the worker to ~2.9 GB working set / ~3.2 GB private and sustained CPU. Watcher events on USN roots now only set `PendingUsnRefresh` and coalesce a background USN catch-up to at most once per ~30 s per root; queries return immediately from the complete snapshot.
- **Zero-hit catch-up fallback**: if a query returns zero hits while `PendingUsnRefresh` is set, the engine synchronously runs one incremental USN catch-up and re-searches, avoiding false negatives for brand-new/renamed files without stalling normal hits.
- **Resident mode disables engine IdleTrim**: `ApplyIndexResidentPolicy` sets `Worker.IdleTrim = 0` when resident is on (previously the 60 s engine trim cleared all roots/watchers, forcing a reload on the next search), restoring 60 s when off.
- **Bounded worker heap**: after large background persistence/refreshes, compact GC + working-set trim runs at most once per ~45 s when heap > 384 MB; measured transient heap after incremental sync (~2.4 GB) drops back to ~1.8 GB steady for all four drives instead of climbing past 3 GB.
- **Global Top-K ranking**: `SearchIndexEngine` now scans the whole snapshot and keeps the globally best `maxResults` by score (exact > prefix > contains), depth, natural name and deterministic tie-breaks; exact matches later in index order are no longer displaced by the first 200 contains hits. `FileSearchService.SortHits` gained matching tie-breakers; tests updated.
- **Tests**: IndexWorker/SearchEngine/Search/QuickSearch/MemoryRelease **179 / 179** pass; `F:\` ~1.96M entries `feedback_management` 29 ms / 15 hits, `feedback` 34 ms / 200 hits, `f` 143 ms. NativeAOT build 0 warnings / 0 errors; installer/portable `0.21.5.0` built.

## [0.21.4] - 2026-12-30

**Halo patch: resident fast-search index worker, zero synchronous index saves on the query path, O(1) no-change USN catch-up and current-folder search reuse.**

### Fixed / Changed

- **Resident search index setting (default ON)**: 设置 → 索引与搜索诊断 → 「保持搜索索引常驻（极速搜索）」 keeps the isolated index worker alive after Quick Search closes, across routine trims and tray idle; explicit 「释放内存」 still stops it, and the toggle restores use-and-discard + 10 s idle shutdown immediately. Resident cache budget is 8 roots / 1.5 GB so global and folder searches do not evict each other.
- **No index serialization on the query path**: stale/truncated catch-up still runs before answering, but incremental snapshots are now persisted asynchronously with a per-root ~10 s debounce instead of synchronously saving 100+ MB index + USN sidecar (~2.2 s) per search. First builds and truncated rebuilds still persist synchronously once.
- **O(1) no-change catch-up**: `NtfsUsnIndex.TrySyncIncremental` returns a `Touch`ed snapshot sharing entries/normalized-name buffers when `NextUsn` did not advance; `FilenameIndex.ApplyDelta` fast-paths empty deltas. Watch-validated snapshots stay fresh past TTL while the watcher is healthy and get fast incremental dirty-folder merges before queries.
- **Current-folder search reuses the worker**: `CommitSearch` / `RunSearchAsync` now routes Ctrl+F recursive searches through the same resident index worker when available, falling back to `FileIndexService` in test/headless setups.
- **Measured**: on `F:\` (~1.96M entries, USN) repeated warm queries return in **31–38 ms** including 50 results (all 12 `feedback_management.sql` copies), versus 5–18 s per stale search before. First warm-up remains a one-time cost per session.
- **Tests**: added `Engine_WarmRefreshFalseLoadsPersistedSnapshotWithoutRebuild` and `ResidentIndexMode_DefaultKeepsWorkerAcrossRoutineTrim_AndDisablingReleasesIt`; index/memory/search related 80/80 pass; full 1294 run had 1292 pass with two load-sensitive headless UI timing tests that pass individually. Release NativeAOT build 0 warnings / 0 errors; installer/portable `0.21.4.0` verified.

## [0.21.3] - 2026-12-30

**Halo patch: never answer search from a stale or truncated filename index.**

### Fixed

- **Search no longer returns stale / truncated snapshots as final results**: `IndexWorkerEngine` previously served a persisted index immediately with stale-while-revalidate and refreshed in the background. Right after restarting (or when a legacy scan snapshot was cut off), the first query could report "没有找到匹配项" / "索引已截断" for files that already existed on disk (for example `feedback_management.sql` only present in newer worktrees) while Everything finds them via the live MFT. A stale or `Truncated` snapshot now catches up **before** answering: it replays the NTFS USN journal when a valid sidecar exists, otherwise rebuilds via MFT/scan, and only falls back to the old snapshot if the refresh itself fails.
- **Truncated snapshots are never fresh**: `FilenameIndex.IsFresh` now returns `false` when `Truncated` is set, so an incomplete snapshot within the 10-minute TTL is no longer reused without rebuilding, and root status reports it as stale until a complete snapshot replaces it.
- **Tests**: updated stale-while-revalidate expectations to require fresh answers on the first query, added `Engine_FreshTruncatedSnapshotIsRebuiltBeforeSearch`, and verified the spawned worker client path. Full suite **1292 / 1292** pass; Release NativeAOT build (0 warnings/0 errors) and installer `0.21.3.0` verified against a real `F:\` drive (`feedback_management` finds all 10 `feedback_management.sql` hits, index untruncated at ~1.96M entries).

## [0.21.2] - 2026-12-28

**Halo patch: release-after-use memory policy, lazy index worker, settle-triggered coalesced trims, and issue #1–#8 regression confirmation.**

### Fixed / Changed

- **Index worker is strictly use-and-discard**: removed automatic post-first-frame `PrewarmIndexWorker()` so an idle session runs only the main process (no second `Awaf.exe --index-worker`). The worker now starts lazily on the first Quick Search, `CloseQuickSearch()` and every coalesced trim (window deactivation, navigation settle, explicit release, tray idle) call `SuspendIndexWorker()` immediately, `FileIndexWorkerClientOptions.WorkerIdleTimeout` default drops from 60s to 10s, and `PrewarmIndexWorker` (if invoked) suspends the worker after refreshing. Next query lazily respawns from the persisted index.
- **Post-load settle trims**: preview/Quick Look completion, drained folder-size calculations and drained Shell icon queues now schedule a coalesced trim (`SchedulePostUseMemoryTrim`), so the final GC compaction/working-set trim runs after async restore and navigation work has finished instead of before it. Fixed the one-shot startup trim being dropped when `TrimCoalesceMs` matched an earlier trim: it now waits the remaining coalesce window and retries.
- **No folder-size scan/trim feedback loop**: routine `TrimMemory` / `TrimNow` keeps the tiny folder-size result cache; only explicit `ReleaseMemoryNow` and `EnterTrayIdle` clear it. Previously every trim invalidated visible folder sizes, causing rows to rescan huge directories and schedule another trim indefinitely. Routine `TrimMemory` now also calls `SuspendIndexWorker()`.
- **Measured resident memory**: restoring a full session (folder listing, preview, 16 Shell icons, folder-size queue) used to climb to ~77 MB working set / ~88 MB private + ~13 MB worker before settling. After this patch the same restore settles around **28 MB working set / 44 MB private** with no worker process and ~18.5 MB private working set (Task Manager memory column); heap committed stabilises around ~15.5 MB with only two startup trims and no continuous GC churn.
- **#图1 double title bar confirmed fixed**: `MainWindowFrameFix` keeps the non-maximized client rect covering the full window (`WM_NCCALCSIZE` returns full client), so no native caption/native resize-frame strip is rendered above the custom title bar while DWM shadow, native resize, Aero Snap, title-bar drag/double-click and native caption-button hit codes remain. Restored and maximized window verified single custom title bar.
- **Issue regression (#1–#8)**: #1 native chrome + owned popup context/tab menus; #2/#3 tray left/double click idempotent show/activate + repeatable tray right-click menu; #4 UNC/SMB share navigation + home address bar; #5 folder-size calculation toggle + settings search; #6 dual-pane icon flicker fix; #7 external drag-out/Alt shortcut drops; #8 continuous Shift range selection + mouse marquee.
- **Tests**: added `FileIndexWorkerClientOptions_DefaultIdleTimeout_IsAggressive`, `TrimMemory` worker-suspension assertion in the respawn test, and `Store_FolderSizeCache_IsRetainedAcrossRoutineTrimMemory`; updated routine TrimNow folder-size expectation. Full suite **1291 / 1291** pass; Release build 0 warnings / 0 errors; 30 headless screenshots zero diagnostics; installer verification recorded in `docs/releases/v0.21.2.md`.

## [0.21.1] - 2026-12-26

**Halo patch: clickable Settings sheet border/scrollbar, readable Quick Access overflow label, and automatic update prompts with user choice.**

### Fixed / Changed

- **Settings sheet clear of the native resize border**: the Settings drawer now floats 10px inside the window edges (rounded sheet, `settings-drawer` id) instead of sitting flush against them. Windows reports `HTLEFT/HTRIGHT/HTTOP/HTBOTTOM` for the outer ~8px before the AwAUI hit-test callback runs, so the right-edge scrollbar and border were unreachable. The inset keeps the border and scrollbar grab-able while the outer gap still resizes the window. Native window hit testing also now resolves overlay hits as client before consulting the hidden custom title bar, so clicking the Settings header/close button cannot trigger caption drag or maximize/close underneath.
- **Sidebar Quick Access overflow text**: replaced the corrupted literal `?? N ??????? ? ?????` in `side-fav-more` with `还有 N 个快速访问位置 · 在主页查看`; the label renders cleanly when there are more than 8 quick places.
- **Automatic update prompt with explicit choices**: startup check (about 3.2s after launch) now opens the existing update dialog automatically when a newer stable release is available and the version was not skipped, so users choose directly between downloading/installing, skipping this version, or reminding later instead of hunting for an update entry. If another dialog or overlay is open, a toast with a "查看更新" action is shown instead of interrupting it. Background checks repeat every 4 hours while the app is running (cancelled on exit and honoring the auto-check toggle and skipped version). Settings copy updated accordingly.
- **Tests**: added `UiRefinementTests` coverage for the inset Settings sheet, drawer-edge hit target and overlay title-bar hit testing, plus the automatic update prompt UI flow (buttons shown, skip persists, no reopening). Added `UpdateServiceTests` coverage for automatic dialog opening, "later" close, skip behavior, active-dialog and open-overlay fallbacks. Full suite **1289 / 1289** pass; Release build 0 warnings / 0 errors; 30 headless screenshots zero diagnostics; installer 0.21.1 and performance gate (48 metrics) verified.

## [0.21.0] - 2026-12-26

**Halo: UI refinement — topmost opaque notification toasts, categorized Settings navigation, and Quick Access + Recent sidebar shortcuts.**

### Added / Changed

- **Pinned, opaque notification toasts**: Toast portal raised to `ZOrder = 1000` (CSS `.toast-layer { z-index: 1000; }`) so status/error notices render above Settings, dialogs and all other overlays. Dynamic theme `--toast-bg` now always emits an opaque hex color instead of alpha-blended `rgba(...)`; `.toast` enforces `opacity: 1`, `background-image: none` and `backdrop-filter: none`; solid mode remains opaque. Headless hit-testing confirms the toast center resolves to the toast above an open Settings drawer.
- **Categorized Settings with secondary navigation**: Settings drawer widened to 940px with a 208px category rail (`设置分类`) + content panel and category intro cards: 外观与主题 (Theme Studio/backdrop), 浏览与预览 (Browsing/Preview/Dual Pane), 窗口与系统 (Window & Tray/Library/Shell Integration), AI 与 MCP, 索引与诊断, 快捷键与关于 (Shortcuts/Updates/About). `SettingsCategory` remembers the active category across reopen; `OpenSettings(category)` supports direct entries (AI integration palette opens `ai`, library management buttons open `window`). Keyword search remains global across every category, marks the rail `is-searching`, and clicking a category clears search and switches panels. Added 96px bottom scroll padding so final controls stay clear of the toast area.
- **Sidebar Quick Access + Recent**: renamed the Favorites section to 快速访问 and redesigned it as compact 2-column horizontal tiles (8 visible, extra positions link to Home). Added a collapsible 最近访问 section (`SidebarRecentSection` / persisted `recent` section id) interleaving up to 6 recent folders/files with icons, paths, active highlight, right-click place menu, a clear-history button (`side-recent-clear`) and empty state (`side-recent-empty`). Recent file opens now bump `SidebarVersion` so the rail updates immediately; collapse state persists and validates through settings normalization.
- **Tests**: 4 new `UiRefinementTests` cover opaque toast tokens/z-index + hit-testing above Settings, category navigation/search/direct-entry, and sidebar recent/quick layout, interaction, clear and collapse. Existing Settings UI tests updated to select their category. Full suite **1286 / 1286** pass; Release build 0 warnings / 0 errors; 30 headless screenshots zero diagnostics; installer 0.21.0 and performance gate (48 metrics) verified.

## [0.20.3] - 2026-12-26

**Lumen patch: complete external Alt+drag shortcut creation on Desktop/Explorer (#7).**

### Fixed / Changed

- **External Alt+drag shortcut creation on Desktop/Explorer (#7)**: Alt-dragging entries out of Awaf now creates real Windows `.lnk` shortcuts when dropped on Desktop or into Explorer folders. Root cause: Explorer/Desktop reject `DROPEFFECT_LINK` for raw external `CF_HDROP` data objects. External Alt drags now stage real temporary `.lnk` files (via `ShortcutService`) in a unique per-drag temp directory and offer those as normal copy/move items; the shell copies them into the drop target while the original files/folders stay untouched. Internal Alt+drag and normal external drag/copy/move remain unchanged. Staged files are cleaned after 45 s (0 in tests) and stale staging folders are swept on later drags.
- **OLE data object completeness**: `IDataObject::SetData` now accepts and records `CFSTR_PERFORMEDDROPEFFECT` and `CFSTR_LOGICALPERFORMEDDROPEFFECT` (freeing the STGMEDIUM when requested) instead of returning `E_NOTIMPL`, matching shell drop-target expectations.
- **Tests**: 3 new `DragOutTests` cover temporary `.lnk` staging/readback/cleanup/stale sweep, store native staging vs regular path handing, and `SetData` performed effects. A real cross-process Explorer probe dropped two staged shortcuts into an Explorer folder: both `.lnk` files were copied with correct targets, the original file/folder remained intact, and OLE reported `DROPEFFECT_COPY`. Full suite **1282 / 1282** pass; Release build 0 warnings / 0 errors; 30 headless screenshots zero diagnostics; installer 0.20.3 and performance gate (48 metrics) verified.

## [0.20.2] - 2026-12-26

**Lumen patch: hold-to-repeat Shift range multi-selection and Explorer-style mouse marquee selection (#8).**

### Fixed / Changed

- **Continuous Shift keyboard multi-selection (#8)**: selection now tracks a range anchor and an independent active cursor for both primary and secondary panes. Repeated Shift+ArrowUp/Down/PageUp/PageDown key events (including `IsRepeat=true`) keep extending/shrinking the range instead of sticking after one row; non-Shift navigation continues from the active cursor; Home/End, Ctrl-click and selection reconciliation keep anchor/cursor state consistent. Updated the existing PageUp-after-Shift expectation to move from the active cursor.
- **Mouse marquee/rubber-band selection (#8)**: pressing the left button on blank file-area background and dragging draws a fixed click-through `marquee-box` overlay clamped to the scroll viewport, selecting all rendered rows/items whose bounds intersect the rectangle. Works in Details / List / Icons / Photos views (primary and secondary dual panes), supports Ctrl+drag additive union with the pre-drag selection, plain drag replaces selection, suppresses the post-drag synthetic click, and keeps selection/preview/status synchronized. The overlay is an isolated component so pointer moves only rebuild the rectangle, not the file tree.
- **Tests**: 7 new `Issue8SelectionTests` covering repeat Shift arrow/PageUp range growth and shrink, active-cursor navigation, marquee in all four view modes, Ctrl-additive + plain replacement, click suppression expiry, and secondary-pane marquee without touching primary selection; existing virtual-scroll expectation updated. Full suite **1279 / 1279** pass; Release build 0 warnings / 0 errors; 30 headless screenshots zero diagnostics; installer 0.20.2 and performance gate (48 metrics) verified.

## [0.20.1] - 2026-12-25

**Lumen patch: in-app updater resilience when GitHub API is rate-limited or the local/system proxy breaks TLS/downloads.**

### Fixed / Changed

- **Release page fallback (no GitHub API dependency)**: when `/repos/.../releases/latest` returns 403/rate-limit/404/other errors or fails TLS/network, `UpdateService.FetchLatestAsync` falls back to the public `https://github.com/mrsealhh/awaf/releases/latest` redirect, parses the redirected stable tag, and builds deterministic asset URLs (`Awaf.exe` + `SHA256SUMS.txt`) under `/releases/download/<tag>/`. SHA-256 still enforced via asset digest or downloaded `SHA256SUMS.txt`. No draft/prerelease selection; invalid page/tag fails safely.
- **Direct HTTPS retry for broken proxies**: `AwafStore` (production-owned HTTP only; injected test clients stay deterministic) retries update check and asset download once with a no-proxy `HttpClient` (`UpdateService.CreateDirectHttpClient`, `UseProxy=false`) when the proxy-configured client fails with SSL/connection/timeout/download transport errors. This fixes in-app update failures where a local proxy (e.g. `127.0.0.1:7890`) returns TLS EOF for GitHub API or `release-assets.githubusercontent.com` while direct HTTPS works.
- **Tests**: 4 new `UpdateServiceTests` (page-URL parser, API-rate-limit→release-page→SHA256SUMS download fallback, page/API failure, injected proxy-failure→direct retry end-to-end); `UpdateServiceTests` 17 / 17 pass. Real-network probe with broken proxy verified: check sees v0.20.0 and download completes 19,671,552 bytes with SHA-256 verified via direct fallback. Release build 0 warnings / 0 errors; 30 screenshots zero diagnostics; installer 0.20.1 and perf gate (48 metrics) verified. (v0.20.0 full suite was 1268 / 1268; under very high shared-machine load the v0.20.1 full UI suite hit timing timeouts that pass individually and are unrelated to updater changes.)

## [0.20.0] - 2026-12-25

**Lumen milestone (Round 3): dual-pane icon flicker fix (#6), external drag-out to Desktop/Explorer + Alt+drag shortcut creation (#7), Quick Search grouped multi-hit results with saved advanced content presets, and headless GUI performance metrics in the perf gate (four parallel workstreams).**

### Added / Changed

- **Dual-pane icon flicker fix (#6)**: root cause was Shell icon cache pressure in dual pane (72 visible icon keys vs 48/64 entry budgets) causing eviction → `ShellIconVersion++` → full rebuild → resolve/evict loop; failed-key cache also cycled. Fix adds bounded suppressed-key set under cache pressure (render glyph fallback without re-enqueue until navigation/reset/re-enable), separate 2048-entry failed-key cache with overflow suppression, and eviction no longer disposes `ImageSource` still referenced by live nodes. Headless probe: version 737→1100 in 1.2s before vs 28→28 stable after (4477→37 evictions). `DualPaneFlickerTests` cover 72 icon types, async previews, watcher refresh, dark/light/solid zero diagnostics.
- **External drag-out & Alt+drag shortcuts (#7)**: external OLE drag-out now starts on pointer-move while the left button is held (previously started after release, which only worked for in-process targets and spun against cross-process Explorer/Desktop). Real cross-process probe against a temp Explorer folder copied a file successfully with held-button drag. Alt+drag internally creates Windows `.lnk` shortcuts via `ShortcutService` (`IShellLinkW`/`IPersistFile`) across Details/List/Icons/Photos/Columns/dual-pane/sidebar/background targets, with conflict-safe naming (`name - 快捷方式.lnk`), operation queue, select/refresh, and undo/redo; `OperationKind.Shortcut`; drag layer shows “快捷方式”. Alt+external drag offers `DROPEFFECT_LINK` (Windows Explorer rejects external CF_HDROP LINK; documented limitation; source untouched).
- **Quick Search grouped multi-hit + presets**: content mode adds `quick-search-opt-multihit` cycling `每文件:1/2/3/5` (default 1 preserves classic flat rows); >1 renders grouped file cards with file header/count and per-hit line/column/snippet/context, keyboard selection/open/reveal across every hit, dark/light/solid CSS. `SavedSearch` gains additive fields (`ContentRegex`, `ContentCaseSensitive`, `ContentFixed`, `ContentContextLines`, `ContentGlobs`, `ContentMaxHitsPerFile`) with legacy JSON defaults/backward compatibility, normalized globs/context/maxhits, save captures current options, apply restores options + query/mode and triggers search, re-save same `(mode, query)` updates options.
- **Headless GUI performance metrics**: `tools/Awaf.Preview` adds `--metrics <path>` JSON output and `perf-large` scene (10,000 rows via hard links/empty files in temp, auto-cleaned) measuring home/files/large first-frame time, element node counts, 24-step virtual-list scroll P50/P95, visible rows/max nodes, diagnostics. `Awaf.Gate` runs Preview (auto/`--preview`/`--skip-preview`/`--require-preview`), adds 9 GUI metrics to baseline (now 48 total) with health assertions (10k rows, virtualized, bounded visible rows/nodes, advancing scroll window, zero diagnostics). `scripts/perf-gate.ps1` builds Preview by default; `docs/PERFORMANCE.md` updated with v0.19.1 GUI baseline (home ~1502ms/486 nodes, files ~276ms/555 nodes, large 10k first frame ~228ms, scroll P50/P95 ~25.8/57.4ms, visible rows 36, nodes 799) and limitations (headless software rendering, non-GPU window).
- **Quality**: 26 new tests (DualPaneFlicker, DragShortcut, QuickSearchMultiHitPreset, DragOut additions) → full suite **1268 / 1268** pass; Release build 0 warnings / 0 errors; 30 screenshots regenerated zero diagnostics; installer 0.20.0 silent install/uninstall with `rg.exe` verified; performance gate PASS (48 metrics including GUI); clipboard test hardened with retry under OS clipboard contention.

## [0.19.1] - 2026-12-25

**Polaris patch: SMB/UNC navigation & home address bar (#4), folder-size calculation toggle + settings search (#5), merged from remote fix branches.**

### Added / Changed

- **UNC/SMB navigation (#4)**: new `UncPath` parser/normalizer and `NetworkShareService` (`NetShareEnum` level 1) enable browsing a bare server root `\\server` by listing published disk shares (hidden/admin `$` shares hidden unless ShowHidden), with friendly errors for access denied/not found/credentials/RPC/invalid name; UNC support wired into `PathUtil` normalization, parent/display/breadcrumbs, `DirectoryLister.List` and split-pane/navigation validation; server roots treated as roots for write guards. Home view now shows the editable path bar so users can type `\\server\share` or local paths directly; Escape clears the draft and keeps home; toolbar actions remain hidden on home.
- **Folder-size toggle (#5)**: new persisted `ComputeFolderSizes` setting (default true) and Settings → 浏览 toggle (`set-folder-size`); turning it off cancels/clears folder-size cache and in-flight work, shows “—” in size column/tooltip/properties instead of recursively scanning large/network trees; turning on recalculates visible folders.
- **Settings search (#5 + scan follow-up)**: header search box (`settings-search-input`, clear button `settings-search-clear`, empty state `settings-search-empty`) with token AND matching over titles/descriptions; `SettingsQuery` resets when opening/closing settings; filtering now also covers custom sections (Window/Tray, Library, Shell Integration, AI Integration/MCP, Index Diagnostics, Shortcuts) and preserves all rows when a section title itself matches.
- **Quality**: merged both remote fix branches with conflicts resolved; new/updated tests (`UncPathTests`, `FolderSizeTests`, `SettingsStoreTests`, headless home address bar, custom-section settings search); full suite **1242 / 1242** pass; Release build 0 warnings / 0 errors; 30 screenshots regenerated zero diagnostics; installer 0.19.1 silent install/uninstall verified; performance gate PASS.

## [0.19.0] - 2026-12-25

**Polaris milestone: local-only MCP high-risk approval queue, AI integration doctor + backup restore + broker health, index diagnostics with compact USN sidecar v2, and multi-hit content search (four parallel workstreams, Round 2 of v0.18).**

### Added / Changed

- **MCP high-risk approval queue**: new `McpRequireApproval` setting (default off) + settings panel; when enabled, `awaf_delete` (non-dry-run) and `awaf_copy`/`awaf_move` with `conflict=overwrite` are not executed but stored atomically in `%LOCALAPPDATA%\Awaf\agent\approvals.json` (unique id, 32 pending cap, 24h expiry prune). MCP returns structured `blocked/approvalRequired/executed:false/approvalId`; only local Settings UI can approve/reject. Approval re-resolves current policy/client rules/roots/protected paths/permanent-delete/confirm, executes via existing operation service, and appends `local-ui` audit records; pending attempts audited blocked. No MCP approve tool.
- **AI integration doctor & broker health**: `AgentIntegrationService.Diagnose/DiagnoseAll` (Healthy/NotInstalled/NotConfigured/NeedsRepair/StaleExecutable/InvalidConfig/InvalidInstruction/UnmanagedConflict), `Repair` with backup + read-back verification, safe `ListBackups`/`RestoreBackup` (backup-root/original-path validation, pre-restore safety backup, atomic byte-preserving restore). Settings agent cards add diagnose/repair/restore status+actions; new broker health row (`AgentBroker.GetHealth`, lock-file contention probe only — never spawns/connects/kills) shows Running/NotRunning/Disabled/Unknown.
- **Index diagnostics UI + compact USN sidecar v2**: Quick Search adds `quick-search-index-detail`/`quick-search-index-badge` (USN vs scan fallback reason, entries/dirs, truncation, content mode); Settings adds `SettingsIndexSection` (worker transport/PID/fallback, cached budget/memory/index dir, per-root engine/coverage/detail, refresh, admin hint). `UsnState` v2 uses interned folder/extension tables + streaming fast GZip with incremental checksum and bounded decompression; synthetic 1,444,398-entry sidecar **230.4 MiB → 48.2 MiB (-79.1%, 4.8×)**, save ~2.1 s (vs ~2.2 s), load ~1.2 s (vs ~3.4 s), load managed delta ~391 MB (vs ~582 MB); legacy v1 remains readable; corruption/invalid gzip/unknown version safely fall back to rebuild. Default 1 GiB worker cache retained (rationale documented).
- **Multi-hit content search (Core/MCP/CLI)**: `ContentSearchOptions.MaxHitsPerFile` default 1 (clamp 1–20), MCP `max_hits_per_file` and CLI `--max-per-file`; rg and scan share `FindMatches/CreateHit`, emit matches in text order, dedupe identical positions, keep AND/regex/fixed/case/globs/context semantics, overall MaxResults cap unchanged; default 1 output 100% backward compatible.
- **Quality**: 30 new tests → full suite **1224 / 1224** pass; Release build 0 warnings / 0 errors; 30 screenshots regenerated with zero diagnostics; installer 0.19.0 silent install/uninstall with `rg.exe` verified; performance gate PASS; `docs/PROGRESS.md` updated with Round 2 results and Round 3 backlog.

## [0.18.0] - 2026-12-25

**Quasar milestone: full-drive USN/MFT index scale, per-AI MCP permissions with bounded ledger retention, Quick Search content advanced options UI, and an automated performance gate (four parallel workstreams, Round 1 of v0.18).**

### Added / Changed

- **Full-drive search index scale**: `FilenameIndex` defaults raised to 2,500,000 entries / 500,000 directories and 512 MiB payload, USN sidecar cap raised to 512 MiB, worker cache budget raised to 1 GiB; real elevated USN builds verified non-truncated on `C:\` (1,444,398 entries, 367,900 dirs, 30.95 s, 120.7 MB index) and `F:\` (1,833,468 entries, 45.9 s, 116.2 MB), plus `D:\` and `E:\`; USN incremental catch-up tested after full builds. Fixed refresh error propagation when no runtime exists and prevented `EnforceCacheLimitsLocked` from silently evicting the single active root (kept with explicit `LastError` warning when over budget).
- **Per-AI MCP permission profiles**: new normalized/persisted `McpClientPolicies` (pattern wildcard `*`, max 32 rules, deep-cloned) matching `clientInfo.name` first then parent process; exact beats wildcard, longer literal matches beat broader ones, first wins ties. Matching rule overrides allow-write, permanent-delete and (when non-empty) allowed roots; empty rule roots inherit global roots; protected paths/drive roots/limits always enforced. Settings UI adds client rule editor (id/roots/toggles/rows/remove/clear).
- **Bounded audit ledger retention**: `AgentLedger` rotates at 8 MiB keeping `ledger.jsonl.1..3` (cross-process named-mutex guarded, best-effort so audit failure never breaks tools); `AgentActivityService` reads rotated→current within existing bounds, reports truncation, and clear removes rotated files too.
- **Quick Search content advanced UI**: content mode toolbar (`quick-search-content-options`) with regex, case-sensitive, fixed strings, context lines cycle 0–3 and globs input (`*.cs, !bin/**`); options persist across close/reopen/clear, re-run non-empty queries with debounce/generation, display active options/engine and rendered context lines; dark/light/solid styling with headless zero diagnostics.
- **Performance gate & baseline**: new `tools/Awaf.Gate` (39 metrics: 100k/200k synthetic index build/search/memory, 300-file content search via core and packaged CLI, packaged `--mcp --no-broker` startup/handshake/tool/idle WS+private, isolated Broker spawn/handshake/idle exit, exe size), `tools/perf-baseline.json`, `scripts/perf-gate.ps1` (`-Publish`/`-SkipPublish`/`-UpdateBaseline`/`-SkipExe`), `docs/PERFORMANCE.md`; pass/fail and regression failure verified.
- **Progress tracking**: new `docs/PROGRESS.md` tracks completed vs pending capabilities per round.
- **Quality**: 22 new tests → full suite **1194 / 1194** pass; Release build 0 warnings / 0 errors; 30 screenshots regenerated with zero diagnostics; installer 0.18.0 silent install/uninstall with `rg.exe` verified; performance gate PASS on v0.18.0 AOT binary.

## [0.11.1] - 2026-12-23

### Added / Changed

- **Folder size in listings**: Details size column (primary and secondary panes) now shows real recursive folder sizes computed asynchronously off the UI thread (`FolderSizeService` bounded by 200k entries / depth 32, skips reparse points, reports errors), with a 1024-entry LRU-style cache, 2-way concurrency gate, cancellation on navigation, cache invalidation on refresh/mutation, "计算中…" pending state, tooltip, and folder Properties size row.
- **Context menu readability**: widened context menus to 336px card style (`max-width: calc(100vw - 16px)`), explicit thin scrollbar with stable gutter, max-height/vertical scrolling, larger item hit targets and labels; overlay clamping updated for the new width.
- **Tests**: 3 new `FolderSizeTests`; full suite **967 / 967** pass, Release build 0 warnings / 0 errors.

## [0.12.0] - 2026-12-23

**Zenith milestone: solid mode default ON with styled-mode memory squeeze, virtualized Icons/Photos/Columns large-folder rendering, and crash-safe operation journal with resumable copy/move (three parallel workstreams).**

### Added / Changed

- **Solid mode default + styled memory optimization**: `ThemeSettingValues.DefaultSolidMode = true`; fresh/legacy settings default solid mode ON while explicit `SolidMode=false` still restores styled mode; `ResetAppearance` restores solid ON. Added `MemoryBudgetProfile` / `MemoryBudget.Solid` / `MemoryBudget.Styled` / `For(bool)` with lower solid budgets (Shell icons 96/2MB, raster 4MB, glyph 2MB, retained 8/4MB, shape 512, thumbnails 36/12MB, pending 16/4MB, preview 4/8MB) and tighter styled budgets (Shell icons 128/3MB, raster/glyph 6/3MB, retained 12/8MB, shape 768, thumbnails 48/18MB, pending 24/6MB, preview 6/12MB); dynamic `ThumbnailMemoryCache.SetBudget` evicts on shrink; mode switches apply budgets, trim caches and clear retained styled images/text/glyph caches; solid mode skips styled-only backdrop/glow/grid and Home `OrbitArt` drawing surface; Details stride aligned with solid CSS rows.
- **Large-folder virtualization for Icons / Photos / Columns**: Icons/Photos grids and Columns root/child panes render bounded windows with overscan and top/bottom spacers; grid-aware column math, shared scroll controllers, per-pane Columns controllers/windows, keyboard/selection auto-scroll, drag edge auto-scroll, thumbnail requests only for visible cards. 5000-item metrics: Icons 105 cards / 867 nodes, Photos 60 cards / 642 nodes, Columns 36 rows / 488 nodes; Columns child pane 35 rows for 180 entries.
- **Crash-safe operation journal / resumable copy-move**: atomic JSON journals under configurable directory (default `%LOCALAPPDATA%\Awaf\ops`) recording operation/item status, timestamps, total bytes and tracked `.part` temp files; FileOperationService optional journal hooks record per-item completion and mark failed/cancelled; corrupt/unsupported/oversized/unsafe journals ignored; store startup loads pending journals, shows warning notice with resume action, exposes snapshots + `ResumeOperationJournalAsync` (skips completed/already-materialised destinations, cleans `.part`, reuses conflict dialog) + discard cleanup; journaling disabled for `persist:false` unless explicit operations dir.
- **Quality**: **997 / 997** tests pass (967 v0.11.1 + 3 FolderSize already included + 14 operation journal + 16 virtualization/solid/memory adjustments); Release build 0 warnings / 0 errors.

## [0.13.0] - 2026-12-23

**Apex milestone: smooth switching with bounded listing cache, deep runtime memory trim, and NativeAOT size reduction to 17.24 MB (-19.8%) (three parallel workstreams).**

### Added / Changed

- **Smooth folder/tab/back-forward switching**: bounded listing cache (16 entries, ~8 MB estimated byte cap, 30s freshness TTL, 5 min stale retention, LRU) keyed by normalized real folder path + hidden mode; fresh hits render synchronously with no Loading flicker and no second disk enumeration; stale/watcher-dirty entries show cached rows immediately and revalidate silently; virtual views bypass; invalidated on refresh/mutations/watcher/subtree changes; cleared on Dispose/TrimMemory. 15 `ListingCacheTests`.
- **Deep runtime memory trim**: FileIndexService hot cache lowered to 3 roots / 24 MiB; `TrimMemory`/`TrimNow` clears thumbnail/pending/preview caches, archive + nested archive temp caches, folder-size cache + in-flight calculations, pending operation-journal snapshots, completed-task payloads, queued Shell icon work; `TrimNow` always trims Shell icons to active profile and clears process index cache when requested; completed tasks drop `Body` immediately; navigation clears preview-image + archive caches; minimize releases styled backdrop bitmap (lazy reload); dispose clears folder-size/journal state. Diagnostics added.
- **NativeAOT size reduction**: safe runtime feature switches (`DebuggerSupport`, `EventSourceSupport`, `MetricsSupport`, `StartupHookSupport`, `MetadataUpdaterSupport`, `HttpActivityPropagationSupport`, `XmlResolverIsNetworkingEnabledByDefault`, unsafe serialization/UTF7/compat switches, `AutoreleasePoolSupport=false`), `OptimizationPreference=Size` for SizeOptimized publishes, embedded app icon pre-scaled 512px -> 296px (258,924 -> 100,326 bytes) with matching `tools/make_icons.py`. `Awaf.exe` **21,482,496 -> 17,262,080 bytes (-4,220,416 bytes / -19.65%)**.
- **Quality**: **1016 / 1016** tests pass; Release build 0 warnings / 0 errors.

## [0.14.0] - 2026-12-23

**Helix milestone: Awam-inspired custom card tray menu + close-to-tray + single-instance polish, release-after-use / tray-idle aggressive memory release, and draggable preview pane width (three parallel workstreams).**

### Added / Changed

- **Custom card tray + close-to-tray**: new AwAUI card popup (`TrayMenuCard.cs`) with logo/version/tab count/hidden state/current folder/working-set+private memory header and actions (show/hide, quick search, task center, history, release memory, check updates, settings, exit), hover/arrow/Enter/Esc and click-outside close, work-area placement/clamping; left click toggles show/hide, double click restores; dynamic tooltip; TaskbarCreated re-add; native TrackPopupMenu fallback when no custom host. `CloseToTray` defaults true (persisted, Settings toggle); title-bar close hides to tray when tray is working, tray Exit/update/disabled-tray closes still exit; second-instance activation restores hidden window; single-instance mutex + per-user pipe preserved. 51 `TraySessionTests`.
- **Release-after-use + tray idle**: `ReleaseMemoryNow()` cancels pending loads/previews/search/quick-search/Shell icons, clears thumbnails/preview/archive/folder-size/journal-snapshot/listing caches and runs aggressive GC + working-set trim (returns summary/counters); `EnterTrayIdle()`/`LeaveTrayIdle()` stop folder/library watchers, release decoded styled backdrop, clear caches/trim while hidden, then restore backdrop/watcher/preview on show; `HideWindowToTray`/`ShowWindowFromTray` wired to idle hooks; coalesced 800ms post-use trim after closing QuickLook/TaskCenter/History/QuickSearch/CommandPalette/Settings/context menu, search completion, queue drain and recycle operations (deferred while heavy work/overlays active, skipped when tray idle); tray Release Memory calls `ReleaseMemoryNow()`. 49 memory tests.
- **Draggable preview pane width**: preview pane wrapped in resizable shell with left-edge drag handle (`preview-resize-handle` / `secondary-preview-resize-handle`), pointer-capture drag updates width live, clamped 220–640px and dynamically to keep file area floor, persisted `PreviewPaneWidth` in settings, `Esc` cancels and restores pre-drag width; works in single-pane and dual-pane active preview. 4 `PreviewResizeTests`.
- **Quality**: **1043 / 1043** tests pass; Release build 0 warnings / 0 errors.

## [0.15.0] - 2026-12-23

**Echo milestone: isolated background filename-index worker process (`Awaf.exe --index-worker`) with stale-while-revalidate incremental refresh, persistent index served immediately, and Everything-like Quick Search state preservation/index readiness.**

### Added / Changed

- **Isolated index worker**: early `--index-worker` mode runs a low-priority hidden worker process over stdin/stdout newline JSON (`ping` / `status` / `search` / `refresh` / `trim` / `shutdown`), no ports/network/UI; main process uses `FileIndexWorkerClient` (lazy spawn, request ID matching, cancellation/timeouts, crash restart, in-process fallback, dispose kills worker) so persistent index memory/watchers live outside the UI process. `AwafStore` wiring + deferred post-first-frame fixed-drive prewarm; tray idle/release memory forwards `trim` to worker; index worker process id/fallback diagnostics; `--index-worker` help. 11 `IndexWorkerTests` + 2 integration tests.
- **Incremental / stale-while-revalidate index**: existing persisted snapshot for a root is served immediately even when TTL-stale (`FromIndex=true`) while a single low-priority background refresh runs; only missing index waits for initial build. `FilenameIndexDelta` add/update/remove/rename + `ApplyDelta`/`ApplyChanges`/`ApplyRename`; `RescanDirectories` dirty-folder/subtree rescan with parent refresh, caps, immutable replacement; worker FileSystemWatcher dirty-directory incremental background refresh (debounce 250ms, 4096 dirty cap, overflow/missing-root full fallback, canceled/failed dirty restoration); bounded 8 roots / 128 MB worker cache, idle trim 300s, explicit trim GC+working set. No NTFS USN Journal delta yet (watcher dirty-dir fallback is current incremental path).
- **Quick Search UX**: closing preserves last query/mode/results/status/selection, reopening restores immediately and silently refreshes non-empty queries; explicit clear button + `ClearQuickSearchQuery`/`ClearQuickSearchState`; `quick-search-clear`; index readiness indicator (`索引就绪` / `更新中` / `直接扫描`) with indexed-root/entry tooltip. 21 `QuickSearchTests` + 30 content tests.
- **Quality**: **1060 / 1060** tests pass; Release build 0 warnings / 0 errors.

## [0.15.1] - 2026-12-24

**Echo patch: native extended-client-area main window and real top-level popup context/tab menus (fixes issue #1).**

### Fixed / Changed

- **Native main window capabilities**: main window now uses `WindowDecorations.ExtendClientArea` (`WS_OVERLAPPEDWINDOW` with extended client area) plus native `NonClientHitTest`, restoring the DWM window shadow, native resize borders, Aero Snap, Aero Shake, native title-bar drag, double-click maximize and the title-bar system menu. Interactive title-bar clusters (`title-center`, `title-actions`, `title-captions`) stay client; caption buttons map to native minimize/maximize/close hit codes, so the maximize button also gets the Windows 11 Snap Layouts flyout while clicks still route to the existing handlers.
- **True popup context/tab menus**: right-click menus (file/background/place entries and sidebar tab menus) are hosted in a separate owned topmost AwAUI window (`ContextMenuHost` / `ContextMenuWindowRoot`, `Awaf.exe` `AwafStore.ContextMenuHost.cs`) instead of an in-tree portal clipped by the main window. Menu height is measured from the actual items and density (compact/comfortable) with work-area flip/clamp placement, opaque card layout, scrolling for long menus, Escape and click-outside dismissal; opening one menu clears the other; headless preview/tests without a popup host keep the inline overlay.
- **Quality**: **1068 / 1068** tests pass (7 `MenuPopupTests` + 1 hosted-menu overlay test added); Release build 0 warnings / 0 errors; live Windows smoke verified titled-bar hit codes, double-click maximize, custom maximize button, native shadow, popup placement/sizing/actions/Escape/deactivate and no duplicate inline overlay.

## [0.15.2] - 2026-12-24

**Echo patch: stable tray icon clicks and repeatable tray right-click menu (fixes #2, #3), edge-to-edge main window without the outer native frame, and AwAUI 0.3.16.**

### Fixed / Changed

- **Tray left click/double click** (#2): `TrayNotify.Classify` now maps `NIN_SELECT`, `NIN_KEYSELECT`, `WM_LBUTTONUP` and `WM_LBUTTONDBLCLK` to the idempotent `ShowWindow` action instead of toggling; `ShowWindowFromTray` restores/shows and activates/brings-to-front on every repeated version-4 notification without ever hiding or flickering. The tray menu's explicit "显示/隐藏窗口 / 隐藏到托盘" action keeps its toggle behavior.
- **Tray right-click menu reopen** (#3): `AwafStore.RegisterHost` now accepts only the primary main-window `UIRoot` and returns whether it was accepted; popup windows run the same `ConfigureHost` hook, and previously their short-lived root replaced the store's primary root. Closing the popup then cleared `Root.Host` and left `Dispatcher` null, so subsequent tray menu opens ran on the tray thread and failed with `Windows must be created on the UI thread`. Popup roots are now ignored and `RuntimeMemory.AttachHost` also only attaches to the primary host; tray menu display/reopen always marshals through the primary UI dispatcher.
- **No outer native frame around restored windows**: `WindowDecorations.ExtendClientArea` still keeps native `WS_OVERLAPPEDWINDOW` behavior (DWM shadow, native resize, Aero Snap/Shake, `WM_NCHITTEST` caption/caption-button/resize codes and Snap Layouts), but AwAUI's client calculation left the standard resize-frame thickness visible as a desktop strip around the custom chrome. New `MainWindowFrameFix` subclasses the primary window's `WM_NCCALCSIZE` for normal (non-maximized) state and makes the client rect cover the entire window rectangle; maximized windows keep AwAUI's work-area inset calculation. `EnsureMainWindowFrameFix` attaches before the first frame and normalizes the initial outer size to the saved logical placement so repeated launches do not grow the window; on Windows 11 DWM corner rounding is requested explicitly, and the DWM shadow remains.
- **AwAUI 0.3.16**: upgraded package references from 0.2.26 (removed obsolete `UsePlatformDetect()` / `UseDefaultTextEngine()` calls, added a `AppPaths` alias for the new `AwAUI.Platform.AppPaths`). About/settings/footer/home/sidebar version labels now read the live assembly versions (`CurrentVersionText` / `CurrentAwAuiVersionText`) instead of hardcoded `v0.15.0` / `AwAUI 0.2.26` strings.
- **Tests**: 2 new `WindowFrameFixTests` (full-window client rect while attached, native frame restored after dispose, duplicate-attach rejection, headless safety) plus the 3 tray/session regression groups; full suite **1073 / 1073** pass; Release 0 warnings / 0 errors; live smoke verified edge-to-edge chrome with no outer frame, preserved DWM shadow, native hit-test codes (caption / resize / min / max / close), stable maximize/restore sizing and dynamic v0.15.2 version labels.

## [0.17.0] - 2026-12-25

**Vega milestone: fastest local search (NTFS USN/MFT + ripgrep), general MCP file-operation gateway with policy & audit ledger, one-click AI integration, resident Agent Broker and AI activity statistics (seven parallel workstreams).**

### Added / Changed

- **Search core**: NTFS USN/MFT fast path for drive roots with incremental journal catch-up (including explicit `refresh(full:false)` catch-up), persisted journalId/nextUsn checkpoint, directory rename descendant relocation and safe fallback for non-elevated/non-NTFS/subfolders (`--no-usn`, engine status diagnostics); ripgrep backend resolves `AWAF_RG_PATH`/sidecar `rg.exe`/PATH, streams `--json`, supports literal/regex/fixed/case/glob/context/timeout/cancel with process-tree kill, and transparently falls back to `ContentSearchService`; MCP `awaf_search_content` and CLI `search-content` expose `regex`/`fixed_strings`/`case_sensitive`/`globs`/`context_lines`/`timeout_ms` options with `contextBefore`/`contextAfter` result fields and `engine` diagnostics; wired into Quick Search content mode; release/installer bundles optional rg.exe sidecar.
- **MCP write tools + policy + audit**: 14 tools (7 existing read/search + `awaf_create_folder/create_file/write_text/copy/move/rename/delete`), `dry_run`, confirmations, conflict policies, allowed-root/protected-path enforcement, permanent-delete gate, recycle-bin default; default read-only; new settings UI for allow-write/permanent-delete/audit/allowed roots and Persist preservation; metadata-only JSONL ledger at `%LOCALAPPDATA%\Awaf\agent\ledger.jsonl` with clientInfo/parent-process attribution, search queries, target paths, duration/status/blocked/dryRun (no file contents or full args).
- **Resident Agent Broker**: per-user current-user-only named pipe server `--agent-broker` (no TCP/ports/network), shared MCP sessions/hot cache/audit writes, 60s idle exit, singleton guard; per-connection options factory reloads persisted settings so new sessions pick up permission/audit changes without restarting the broker; `--allow-write`/`--no-audit` overrides run directly in-process to guarantee exact session policy; `--mcp` auto-connects/spawns broker and transparently falls back to direct in-process server (`--no-broker`).
- **One-click AI integration**: detects Claude Code / Codex CLI / Cursor / Gemini CLI, backs up then merges JSON `mcpServers.awaf`/managed TOML table, writes Awaf Skill/instruction managed blocks, Settings "AI 集成与 MCP" section + command palette, copy manual snippet, remove only Awaf-managed content.
- **AI activity statistics**: tolerant JSONL aggregation for 24h/7d/30d by client/tool with calls/search/read/write/delete, failures/blocked, bytes, P50/P95, hourly/daily timeline and recent entries; full-window "AI 活动" overlay with sidebar + palette entry, report copy (JSON/CSV), confirm-clear, mutual exclusion with other overlays.
- **Quality**: 63 new tests in this release; full suite **1172 / 1172** pass; Release build 0 warnings / 0 errors; 30 screenshots (including AI integration/MCP settings and AI activity) regenerated with zero diagnostics; real Windows verification: `C:\` USN/MFT full build, NTFS VHD real-USN incremental create / directory rename subtree / delete, rg 15.0.0 sidecar/env/PATH resolution + missing-rg scan fallback + advanced options, MCP 14 tools / write policy / pollution-free audit ledger, broker concurrent clients + idle exit, installer 0.17.0 install/uninstall with rg.exe.

## [0.16.3] - 2026-12-24

**Orion patch: collapsible sidebar sections with persisted state.**

### Added / Changed

- **Collapsible sidebar sections**: favorites, aggregated libraries, pinned folders, drives and tabs headings are now clickable buttons with chevron indicators (`aria-expanded`, tooltips "收起/展开…"). Clicking collapses/expands the body; collapsed favorites skip building the Quick Access tile grid entirely.
- **Persisted state**: new `CollapsedSidebarSections` setting (whitelisted/ordered/normalized, cloned), store APIs `IsSidebarSectionCollapsed` / `ToggleSidebarSection` / `SetSidebarSectionCollapsed` / `ExpandAllSidebarSections`, `SidebarVersion` bumps and settings persistence across restarts.
- **Tests**: added `SidebarCollapseTests` (settings normalization/clone, store toggle + reload persistence, headless clicks for all five sections with aria/class assertions); full suite **1109 / 1109** pass; Release 0 warnings / 0 errors.

## [0.16.2] - 2026-12-24

**Orion patch: Task Center and Operation History now cover the full window as true modal backdrops and can never stack.**

### Fixed

- **Missing full-window mask**: `.tc-backdrop` and `.hist-backdrop` were missing from the shared `position: fixed; inset: 0` overlay rule, so both panels rendered in normal layout flow (stacked vertically) with no complete backdrop. Both are now fixed full-viewport modal masks like the other overlays.
- **Task Center / History stacking**: `OpenTaskCenter()` now closes an open History overlay (History already closed Task Center), so only one modal can be active regardless of entry point (shortcut, status bar, tray menu).
- **Explicit overlay stacking**: all modal backdrops now carry explicit `z-index` values (Settings 20 / Quick Look 40 / Task Center 45 / History 46 / Quick Search 48 / Command 50 / Dialog 65 / Toast 70) so dialogs and conflict prompts always stay clickable above Task Center and History instead of being covered by later DOM portals.
- **Tests**: added `TaskHistoryOverlayTests` (full-viewport bounds, centered panels, mutual exclusion, dialog-above-Task-Center click); the Task Center workflow test now resumes from the overlay button since the full backdrop intentionally blocks the status bar behind it; full suite **1106 / 1106** pass; Release 0 warnings / 0 errors.

## [0.16.1] - 2026-12-24

**Orion patch: readable danger/confirm buttons and long toast messages, native working "Open with" picker.**

### Fixed

- **Danger-solid buttons white-on-white in solid/light mode**: the generic `.app.solid-mode .btn` rule overrode `.btn.danger-solid`'s background with `--solid-control` while keeping white text. Added higher-specificity solid-mode/hover/disabled-hover rules restoring a red background with white text, and darkened the base red for proper contrast. Covers permanent-delete confirmation, conflict "replace file" and every other `.btn.danger-solid` action.
- **Long toast text readability**: toast now wraps long file paths/messages with flexible text sizing (`flex: 1 1 auto; min-width: 0`), `overflow-wrap: anywhere`, larger line height (`19px`), roomier padding, and top-aligned icon/close button so multi-line errors no longer overlap or feel cramped.
- **"Open with" picker did nothing / showed raw error**: replaced `Process.Start` verb `openas` (fails with `ERROR_NO_ASSOCIATION` for files without a default handler) with native `SHOpenWithDialog` (`OAIF_ALLOW_REGISTRATION | OAIF_EXEC`) on a dedicated STA thread, with owner window, cancellation handling, logging and a short Chinese error message instead of raw `Error StartingProcess...` paths.
- **Tests**: added `SolidMode_Css_DangerSolidButtonsStayRedWithWhiteText` and 4 `OpenWithAndToastTests` (missing file, valid launch, concise failure, long-toast bounds) plus clipboard roundtrip retry; full suite **1103 / 1103** pass; Release 0 warnings / 0 errors.

## [0.16.0] - 2026-12-24

**Orion milestone: real system clipboard interop, native Explorer operation parity, and aggressive resident-memory release.**

### Added / Changed

- **System clipboard**: copy/cut/paste writes and reads the real Windows clipboard (`CF_HDROP` + `Preferred DropEffect` + `CF_UNICODETEXT`), interoperating with Explorer and other apps; `WM_CLIPBOARDUPDATE` monitor syncs external file clips and cut visuals; cut paste clears only the matching clipboard snapshot; internal fallback remains on write failure.
- **Native operations**: invert selection / select none across primary, secondary, search and virtual views (`Ctrl+Shift+I`); native "paste shortcut" creating `.lnk` files via manual `IShellLinkW`/`IPersistFile` COM vtables with unique non-overwriting names; grouped background "New" menu.
- **Memory squeeze**: `ConserveMemory=7`, `RetainVM=false`, non-concurrent workstation GC; tighter solid/styled cache budgets; faster startup, coalesced and post-use trims plus release-all path (Shell icons, Shell places, preview payloads, text caches); post-navigation/deactivate trims; index worker idle shutdown (60 s), 4 roots / 64 MB cache, suspended on release/tray idle and lazily respawned.
- **Quality**: **1098 / 1098** tests pass (25 new); Release 0 warnings / 0 errors; 28 headless screenshots zero diagnostics; real clipboard payloads, `WM_CLIPBOARDUPDATE` listener, worker protocol, CLI/MCP and silent installer checks verified.

## [Unreleased]

- v0.17 / v1.0 follow-ups: NTFS USN Journal incremental index, bilingual runtime switch, plugin providers and signing.

## [0.11.0] - 2026-12-23

**Atlas milestone: dual-pane split view, external OLE drag-out to Explorer, and per-user Windows Shell integration (three parallel workstreams).**

### Added

- **Dual-pane split view**: toggleable split mode (`Ctrl+\`, toolbar `tb-dual-pane`, palette `cmd-dual-pane` / `cmd-dual-pane-switch` / `cmd-dual-pane-mirror`, Settings -> 双窗格), persisted setting + secondary pane last folder; independent secondary pane location/history/listing/selection/preview/title/breadcrumbs/refresh/up; active-pane routing for navigation, keyboard, Quick Look, properties and file commands; dedicated secondary row/background context menus; cross-pane drag-drop onto folder rows, background and breadcrumbs; closing split returns safely to single pane. 6 `DualPaneTests`.
- **External Explorer drag-out**: releasing an internal entry drag with no valid internal target and the pointer outside the Awaf window starts a native OLE `DoDragDrop` using `CF_HDROP` and `Preferred DropEffect` (move default, Ctrl copy), NativeAOT-safe manual COM vtables (`IDataObject`, `IEnumFORMATETC`, `IDropSource`), real-path filtering, virtual/missing/drive-root/duplicate rejection, headless/no-HWND no-op, safe failure logging. 10 `DragOutTests`.
- **Windows Shell integration**: opt-in per-user HKCU context-menu verbs (folder, folder background, file) invoking the current Awaf executable; experimental reversible per-user default folder/drive handler with prior-default backup and one-click restore; injectable registry abstraction (`InMemoryRegistryStore` for tests/headless/preview, `Win32RegistryStore` production); Settings -> Windows 集成 status and controls; strictly HKCU, no HKLM/HKCR/admin changes. 12 `ShellIntegrationTests`.

### Quality

- **964 / 964** tests pass (936 v0.10.0 + 6 dual-pane + 10 drag-out + 12 shell integration); Release build 0 warnings / 0 errors.
- NativeAOT `Awaf.exe` and Inno Setup `Awaf-Setup.exe` rebuilt for `0.11.0.0`; CLI/MCP smoke and silent installer install/uninstall verified; 28 screenshots regenerated.

## [0.10.0] - 2026-12-23

**Nova milestone: Explorer-style context menus + overwrite prompts + cross-partition/multi-view drag-drop, solid color mode, crash-safe recovery, and the startup/memory squeeze.**

### Added

- **Explorer-style context menus**: entry menu adds Open with, Send to (Desktop / Documents / Downloads), quoted Copy as path and Paste into folder; background menu adds View, Sort (column + direction) and folder Properties; sidebar/home places and drives now support right-click place menus and drag-drop targets (`AwafStore.NativeActions.cs`).
- **Cross-partition / multi-view drag & drop**: generic `data-drop-path` targets cover sidebar favorites/pinned folders/drives, home quick cards/drives/recent folders/pins, and Columns view rows/panes; pointer hit-testing, highlights and drop execution reuse the existing queue/undo pipeline. Drag-drop expansion also adds breadcrumb ancestors, sidebar tabs, blank background targets, edge auto-scroll and external `WM_DROPFILES` Explorer import (`AwafStore.DragDrop.cs`, `AwafStore.ExternalDrop.cs`, `WindowDropTarget.cs`).
- **Overwrite prompt instead of silent rename**: copy, move, paste, drag-drop and external import now show a Replace / Skip / Keep both conflict dialog (with apply-to-all for the current operation); file replace is atomic via temp+rename, directory replace merges and overwrites conflicting files; overwritten items skip undo to avoid deleting replaced originals (`AwafStore.Conflict.cs`, `FileOperationService`).
- **Solid color mode + calm selection**: flat opaque classic File Explorer appearance with reduced selection emphasis, Settings toggle and `home-solid` preview scene.
- **Crash-safe session recovery + settings backup/restore**: periodic session snapshot, recovery on next launch, atomic settings write + backup/restore and corrupt-settings fallback (`SessionRecoveryStore`, `AwafStore.Recovery.cs`).
- **Startup latency**: tray and single-instance pipe server deferred until after the first frame, Shell icons resolved asynchronously through a bounded loader queue, opt-in `AWAF_STARTUP_TRACE` milestones.
- **Memory trim policy**: `RuntimeMemory` attaches host/store budgets, coalesces minimize/overlay trims, runs one post-first-frame trim and compacts/trims working set; Shell icon cache capped at 192 entries / 4 MiB, renderer caches 8 MiB raster / 4 MiB glyph, retained images 16 MiB, tighter thumbnail/preview/index budgets.

### Quality

- **936 / 936** tests pass (924 existing + 12 new `NativeMenuAndConflictTests`); `StartupPerformanceTests` / `RuntimeMemoryTests` / `MemoryFootprintTests` 65/65 pass.
- Headless `context` and `files` scenes zero diagnostics; **28 screenshots** regenerated for the release.
- NativeAOT `Awaf.exe` and Inno Setup `Awaf-Setup.exe` rebuilt for `0.10.0.0`; published CLI/MCP smoke and silent installer install/uninstall verified.
- Honest note: startup/memory improvement is implemented with deterministic budget/trim regression tests; measured release numbers should be recorded on the release page after a fresh benchmark run.

## [0.9.0] - 2026-12-22

**Flux milestone: internal drag-drop + tab reorder, nested archive chains + 7z/RAR browsing + PDF/OOXML previews, Shell icons + Recycle Bin virtual view, tray/single-instance/window session, remappable shortcuts + accessibility (five parallel workstreams).**

### Added

- **Drag-drop + tab reorder**: row drag arm/threshold/ghost/drop highlight/cancel; move default, Ctrl copy; folder-row targets; validation self/descendant/read-only/same-parent; pausable queue + Task Center + undo/redo; tab drag reorder (`MoveTab`, live insertion, active follow, Esc restore, persisted order). 35 `DragDropTests`.
- **Archive/document depth**: nested `awaf://archive/outer!/inner!/dir` chains (depth 8 runtime, `ArchiveNestedCache` 12 entries/512 MB, inner ≤256 MB), breadcrumbs/back-forward/up/exit/tabs/session/preview/open/read-only guards; 7z/RAR read-only via Windows bsdtar (bounded process, 10s timeout, output caps, single-entry `-xOf` atomic temp extraction, friendly fallback, whole-archive extract disabled); PDF metadata parser + OOXML DOCX/XLSX/PPTX summaries/text previews (`DocumentMetadata`, `PreviewKind.Document`, structured card, caps + DTD/XXE blocked). 33 `DocumentArchiveDepthTests`.
- **Shell icons + Recycle Bin**: `ShellIconService` raw P/Invoke SHGetFileInfo/GetDIBits, 512 entries/8 MB LRU + negatives, fallback glyphs, toggle setting; integrated file rows/sidebar/drives/Home. `awaf://recycle` virtual folder via `RecycleBinService` scanning fixed-drive `$Recycle.Bin\<SID>\$I/$R` metadata/payloads, sidebar/home/badge, origin/deleted/size columns, sort/filter, preview/properties, restore/permanent delete/empty with confirmations, read-only guards, tabs/session. 18 tests.
- **Tray + single instance + window session**: raw Win32 `Shell_NotifyIconW` v4 hidden window/message loop, native menu commands, TaskbarCreated rebuild, minimize-to-tray option, window show/hide helpers; named mutex + per-user `NamedPipeServerStream` single instance forwarding path to first instance in new tab; `WindowPlacementSettings` persistence/clamping; tray/window settings section + clear recent places/files. 36 `TraySessionTests`.
- **Keymap + accessibility**: `Keymap.cs`/`KeymapService.cs`/`AwafStore.Keymap.cs` 36-action catalog with canonical gesture model, validation/reserved keys/fixed aliases, `ShortcutOverrides` settings normalization/conflict resolution, capture flow and Settings shortcuts section, dynamic F1/tooltips; semantic attributes across root/search/file area/rows/tabs/status/toasts/dialogs/overlays/progressbars and expanded focus-visible CSS. 31 tests.

### Quality

- **782 / 782** tests pass (+153 vs v0.8.0); **30 dark + 4 light** scenes zero diagnostics; **28 screenshots** regenerated.
- NativeAOT `Awaf.exe` 20,628,992 bytes (`0.9.0.0`), `Awaf-Setup.exe` 8,673,115 bytes; v0.8.0 → v0.9.0 real upgrade and installer `0.9.0.0` silent install/uninstall verified; published CLI/MCP 7-tool smoke verified.
- Memory/startup note: new Shell icon cache, tray, single-instance pipe and UI state raise startup to ~176–578 ms and 3s home to ~91.9–94.7 MB WS / 61.3–65.1 MB private (v0.8.0 153–218 ms / 85.4 / 56.0 MB) — carried as next optimization target.

## [0.8.0] - 2026-12-22

**Surge milestone: virtualized large-folder rendering, bounded full-text content search + saved filters, read-only archive browsing, workspace backdrop images, and memory/cache squeeze (five parallel workstreams).**

### Added

- **Virtual scrolling (Details/List)**: windowed rendering beyond 120 rows with 8-row overscan, top/bottom spacers, `FileScrollController` + quantized `OnScroll`, viewport/list-column/density sync, full-row keyboard selection auto-scroll, diagnostics/test seam `ScrollFileTo`; 10k rows = 34 row nodes / 710 descendants; Icons/Photos/Columns keep paging. 22 `VirtualScrollTests`.
- **Content search + saved smart filters**: `ContentSearchService` bounded streaming literal/phrase/multi-term AND search over text-like files with mixed `SearchQuery` filters, UTF-8/UTF-16 BOM, line/column/snippet offset, warnings/caps/cancellation (~60 ms for 300 small files); Quick Search filename/content modes (`Ctrl+Tab`, `quick-search-mode-btn`, 180 ms debounce + generation cancel, snippets, 内容 badge); `SavedSearch` settings model + normalization/limits/persistence and inline save bar + preset chips; MCP 7th tool `awaf_search_content` and CLI `search-content <query...> [--root DIR]... [--max N] [--hidden] [--json]`. 30 `ContentSearchTests` + 2 interop tests.
- **Archive browsing**: `awaf://archive/<encoded>!/<inner>` locations, `ArchiveBrowserService`, `ArchiveBrowserCache` (16 entries / 32 MB LRU, SHA-256 archive+entry+mtime key, atomic `.part`, cleanup), `ArchiveService.ExtractEntryAsync`, virtual folder listings/navigation/breadcrumbs/tabs/session restore/filter/sort, read-only preview + Quick Look + shell open from temp cache, whole-archive safe extract, read-only guards/address lock/Columns→Details fallback/watcher disabled, browser banner/UI; 28 `ArchiveBrowsingTests`.
- **Workspace backdrop**: settings `BackdropImagePath`/`BackdropOpacity` (0.05–0.60, default 0.28), `BackdropImageService` (PNG/JPEG/WebP/BMP ≤16 MB, dimension/count bounds, full decode, single-image cache invalidation, dispose), `.bg-layer` image + theme-aware dim overlay, Theme Studio inputs/opacity buttons/status/preview, `ResetAppearance` clears backdrop; 22 `BackdropThemeTests`.

### Changed / Performance & Memory

- **UiIcons**: 99 icons parsed lazily via thread-safe `Lazy<SvgDocument>` (first-access allocation 812 → 28 KiB).
- **Bounded caches**: `FileIndexService` hot cache capped by 8 roots and 64 MiB estimated bytes with byte-aware LRU, skip oversized, diagnostics/trim hooks; thumbnail/preview budgets 32 MiB decoded / 16 MiB pending / 32 MiB preview, 96/48/12 entries, lazy CTS; `TrimMemory` on minimize; library origin strings cleared on exit; watcher buffer 16 KiB; library settings normalized once; `LibraryCatalog` HashSet-free; `ShellPlaces` quick places/drives TTL caches. 18 `MemoryFootprintTests`.
- **Metrics**: 12k warm index 0.407 ms / 138,184 B, filtered 0.24 ms / 8,151 B, 200k unmatched 1.44 ms; home startup 153–218 ms, ~85.4 MB WS / ~56.0 MB private 3 s after start (v0.7 run 88.7 / 61.4 MB; renderer/font variance noted, cache bounds deterministic); fake 24-photo Icons run showed lower medians (noisy).

### Quality

- **629 / 629** tests pass (v0.7 507 + 122); **30 dark + 4 light** scenes zero diagnostics; **28 screenshots**.
- NativeAOT `Awaf.exe` 17,840,640 bytes (`0.8.0.0`), `Awaf-Setup.exe` 7,986,074 bytes; real v0.7.0 → v0.8.0 upgrade and silent installer `0.8.0.0` install/uninstall verified; published `--cli search-content` (3 hits) and MCP 7 tools / `awaf_search_content` verified.

## [0.7.0] - 2026-12-22

**Focus milestone: Minimal neutral theme, Everything-style flat search cache, global Quick Search + read-only MCP/CLI global search, customizable aggregated libraries and Quick Look content find (five parallel workstreams).**

### Added

- **Minimal theme (`minimal` · 极简)**: sixth Theme Studio preset; dark charcoal/ink and light warm-paper surfaces, restrained neutral graphite accent, glows/grid/gradients removed, flat quiet controls, explicit focus-visible ring retained; custom accent still overrides live via dynamic stylesheet; Theme Studio grid expanded to six cards; persisted/normalized with legacy compatibility.
- **Search engine**: `FilenameIndex` builds an immutable flat ordinal-uppercase `char[]` + `int[]` offsets cache for disk snapshots and `FromEntries`; `.awafidx` v1 compatible; new `SearchIndexEngine` uses `ReadOnlySpan<char>` ordinal scan, compiled filters and hit-path reuse; exact semantics preserved. Memory ~1.10× name chars (4.2 MiB at 100k / 8.4 MiB at 200k). Benchmarks: 12k warm 1.36 → 0.48 ms / 372,208 → 138,195 B; filtered 0.30 → 0.20 ms; synthetic 100k/200k scan-heavy queries 3–8× faster. 19 `SearchEngineTests`.
- **Global Quick Search**: `Ctrl+Shift+S` (also palette `cmd-quick-search`, status-bar `quick-search-btn`) modal overlay; defaults to all ready fixed drives or explicit `QuickSearchRoots`; per-root index via `FileIndexService.SearchUsingIndexAsync` with hot cache, 120 ms debounce, generation cancellation, indexing progress/active root/elapsed/root statuses/warnings; up to 200 results (max 500), cross-root dedupe/ranking/highlight; keyboard/mouse activation; Enter opens, Ctrl+Enter reveals, Esc closes/restores focus; modal isolation; new `QuickSearchTests` (17).
- **MCP/CLI global search**: 6th MCP tool `awaf_global_search` (`query`, optional `roots` 1–16, `max_results` 1–500, `include_hidden`, `use_index` default true) uses read-only fresh `FilenameIndex.TryLoad` + `FileSearchService` fallback (never builds/saves); `awaf_search_files` optional `use_index`; `LocalTools.SearchIndexReadOnly` / `SearchGlobal`; CLI `search-all <query> [--root DIR]... [--max N] [--hidden] [--no-index]`; +8 InteropTests (25 total).
- **Customizable aggregated libraries**: five categories `downloads` (all files), `documents` (Document/Markdown/Text/PDF/Spreadsheet/Presentation/Ebook/Config/Code), `pictures` (Image), `music` (Audio), `videos` (Video); `AwafSettings.Libraries` with known-folder defaults, normalize/dedupe/cap 16/clone/persist; `LibraryCatalog`/`LibraryAggregator` recursive multi-source scan (skip reparse, hidden option, max 20k matched / 200k scanned / depth 16, dedupe, per-source statuses/errors, cancellation); store APIs (`OpenLibrary`, add/remove/reset/toggle sources, `ActiveLibraryId`, `LibraryListing`, origin hints), virtual `awaf://library/<id>` locations with tabs/back-forward/session restore; sidebar “聚合” section, banner with manage/refresh/error/truncation, `来源位置` column, real-path preview/rename/delete/copy/cut, read-only guards for virtual writes, Columns→Details degradation, debounced source watchers; `SettingsLibrarySection` appearance/editor with IDs `lib-*`; 37 `AggregateLibraryTests`.
- **Quick Look find**: `Ctrl+F` find bar (`ql-find-*`), `OrdinalIgnoreCase` non-overlapping matches over 96 KB text/code and rendered Markdown text (360 blocks); count/status text, next/prev wrap, Enter/Shift+Enter/F3/Shift+F3, Esc layering; input-focused safe shortcut handling; current line/block highlight (`ql-find-current-line` / `ql-find-current-block`, `has-find-match`), all match lines/blocks weak highlight; `RequestAfterLayout` + `ScrollController.JumpTo` deterministic scrolling with `QuickLookFindScrollOffsetY`; reset on open/close/navigation; unsupported hint; 31 `QuickLookFindTests`.
- **Quick Search title layout fix**: matched-term name segments laid out in a single non-wrapping row with ellipsis after visual screenshot review.

### Quality

- **507 / 507** xUnit tests pass (+118 vs v0.6.0); **27 dark + 4 light** scenes zero diagnostics; **25 screenshots**.
- NativeAOT `Awaf.exe` 17,455,616 bytes (`0.7.0.0`), `Awaf-Setup.exe` 7,880,226 bytes; real v0.6.0 → v0.7.0 upgrade and silent installer `0.7.0.0` install/uninstall verified; published CLI `search-all` (2 hits) and MCP 6-tool / `awaf_global_search` verified.
- Startup 231–324 ms; 3 s home working set ~88.7 MB / private ~61.4 MB (~+6 MB vs v0.6.0 for bounded search cache, quick search, libraries, find state).

## [0.6.0] - 2026-12-22

**Prism milestone: Theme Studio personalization, operation history with true redo & Recycle Bin restore, TAR/TAR.GZ creation + Ogg/Opus/MKV/WebM metadata, and a default-off read-only local MCP/CLI (built via four parallel workstreams).**

### Added

- **Theme Studio**: `ThemePreset` (`classic` / `midnight` / `forest` / `sunset` / `mono`) with dedicated dark/light backdrop, glow, panel, border, sidebar and overlay tokens; `AccentCustom` (`#RRGGBB`, normalized, validated) applied live via AwAUI dynamic stylesheet derived accent tokens shared by root and overlays; `GlassOpacity` (0.60–1.00, UI 60/75/85/100%); `Density` (`comfortable` / `compact`); store APIs `SetThemePreset`, `SetAccentCustom`, `ClearAccentCustom`, `SetGlassOpacity`, `SetDensity`, `ResetAppearance`; Settings UI preview and controls (`theme-*` IDs); settings normalize/clone/persist with legacy defaults.
- **Operation History + true Redo**: redo stack (`Ctrl+Y`, `Ctrl+Shift+Z`) covering new folder/file, single rename, batch rename, copy, move, recycle-bin delete, extract-to-subfolder and ZIP/TAR/TAR.GZ compression; `RecycleBinRestore.RestoreAsync` restores `$I`/`$R` pairs making recycle delete undoable; `HistoryOverlay` (`Ctrl+Shift+O` / palette / status bar) with undoable and redoable sections, icons, details, timestamps, states and empty states; bounds undo 24 / redo 24 / history 60; reentrancy guard; failed undo/redo keeps entries with error toast; palette `cmd-redo`/`cmd-history`, dynamic labels, status-bar redo/history buttons, shortcut help updated.
- **Archive creation breadth**: `ArchiveService.CreateTarAsync`, `CreateTarGzAsync`, `CreateArchiveAsync` (USTAR + PAX long/Unicode paths, nested roots, empty dirs, deterministic ordering, skips reparse points/self, `.part` atomic move, progress/cancel/pause gate); `SuggestArchivePath(parent, baseName, format)`; store `CompressSelectedAsync(format)` / `CompressSelectedAsAsync` / `CompressSelectionToAsync` with task queue TAR/TAR.GZ labels, context menu `ctx-compress-tar` / `ctx-compress-tar-gz`, palette `cmd-compress-tar` / `cmd-compress-tar-gz`, Toast undo; `.tar`/`.tar.gz`/`.tgz` summary preview.
- **Media metadata breadth**: bounded Ogg Vorbis/Opus parser (ID headers, OpusHead/pre-skip, Vorbis comments/OpusTags, granule duration, sample rate/channels/codec/tags/bitrate); Matroska/WebM EBML parser (TimecodeScale/Duration/Title, tracks codec mapping, width/height, sample rate/channels, tags); bounded 8 MB header scan, corrupt/truncated returns null; preview routing/classification updated.
- **Local read-only MCP server & CLI**: `LocalTools` shared bounded tools (`LocalTools.ListDirectory`, `SearchFiles`, `FileInfo`, `ReadText`, `ListArchive`); `LocalMcpServer.Run` newline-delimited JSON-RPC 2.0 stdio (`initialize`, `notifications/initialized`, `ping`, `tools/list`, `tools/call`, error codes, 1 MB line bound) exposing `awaf_list_directory`, `awaf_search_files`, `awaf_file_info`, `awaf_read_text`, `awaf_list_archive`; `LocalCli.RunCli` (`--cli [--json] list|search|info|read|archive`, `--help`, `--limit`, `--max`, `--max-chars`, `--hash`, `--hidden`); `Program.cs` early `--mcp`/`--cli` branches before UI/store/update/settings; no network/ports/user-file writes; NativeAOT-safe manual JSON serialization.
- **ArchiveService listing APIs**: `List`, `ListAsync`, `ArchiveEntryInfo`, `ArchiveListResult` power read-only archive listing/preview (1 GB / 20,000 scanned entries caps).

### Fixed

- Root focus reference unified in `AwafApp` (`store.AppRootRef`), making `FocusListSoon`, dialog-close focus restore, Quick Look focus restoration and global shortcuts reliable after modal dialogs (diagnosed from a parallel UI test flake; `CloseDialog` also schedules focus restore).

### Quality

- **389 / 389** xUnit tests pass: +24 `ThemeStudioTests`, +28 `HistoryRedoTests`, +24 `MoreFormatsTests`, +35 `InteropTests` (plus v0.5.0's 278).
- Headless scenes: **24 dark + 4 light**, zero diagnostics (new `theme`, `history` scenes); **22 screenshots**; Release build 0 warnings / 0 errors.
- Real published v0.5.0 → v0.6.0 upgrade verified (helper exit 0, target `0.6.0.0`, relaunched process alive, backup/staging cleaned); `Awaf-Setup.exe` `0.6.0.0` silent install/uninstall verified with matching hash; published `--cli --json list` and `--mcp` initialize/tools/list smoke-tested.
- Startup/memory (same Python/ctypes script, 3 runs): 114–141 ms to first window; home working set ~82.7 MB / private ~55.3 MB after 3s (~+3.6 MB vs v0.5.0 for Theme Studio, history/redo, format parsers and interop layer). NativeAOT exe 17,120,768 bytes; installer 7,792,212 bytes.
- Version bumped to `0.6.0` (`0.6.0.0`), About/hero labels and preview sample updated, docs/screenshots synced.

## [0.5.0] - 2026-12-22

**Flow+ milestone: smart search with persistent index, pausable operation queue + Task Center, TAR/TGZ/GZ extraction + ZIP creation, Quick Look polish and a measured performance/memory pass (built via four parallel workstreams, then optimized).**

### Added

- **Smart search filters** (`SearchQuery`): `type:` / `ext:` / `size:` / `modified:` filters with Chinese/English aliases, ranges (`1mb..50mb`), comparison operators and relative dates (`<7d`, `today`); malformed known filters are kept as literal terms with a friendly warning; unknown `key:value` stays plain text.
- **Persistent filename index** (`FilenameIndex`, `FileIndexService`): breadth-first index stored atomically under `%LOCALAPPDATA%\Awaf\index` (`idx-<leaf>-<hash>.awafidx`, magic + version + checksum); bounded 200k entries / 50k folders / depth 64; TTL 10 minutes with stale rebuild; corrupt, truncated, version- or root-mismatched files ignored without throwing; fresh index searches bypass disk enumeration and fall back to direct scans on any failure. Search banner shows indexing progress, `索引命中`, filter chips and warnings.
- **Bounded in-memory index hot cache**: up to 8 roots kept hot with on-disk length/mtime stamp validation; repeat searches skip index file reads/deserialization.
- **Pausable operation queue + Task Center**: `OperationPauseGate` (thread-safe `TaskCompletionSource` pause gate, cancellation while paused) and cooperative pause checkpoints in copy/move/delete/extract/compress (streaming 256 KB chunks, partial target cleanup on cancel). Copy, move, delete, extraction and ZIP compression are sequenced through `AwafStore.Queue.cs` with statuses Queued/Running/Paused/Cancelling/Cancelled/Succeeded/Failed, `MaxConcurrentTasks=1`, 30-entry history, per-task pause/resume/cancel, pause-all/resume-all, retry and retry-all-failed, clear finished, and a `TaskCenterOverlay` (`Ctrl+Shift+J` or status-bar task chip) with status pills, percent, errors and history; status bar shows running/paused/queued counts with quick controls.
- **TAR / TAR.GZ / TGZ / GZ extraction**: unified `ArchiveService.IsSupportedArchive` / `DetectFormat` / `ExtractAsync` handles `.zip`, `.tar`, `.tar.gz`, `.tgz`, `.gz` via extension + magic/content sniffing, Zip Slip/path-traversal protection, special-entry and symlink skipping, two-pass TAR validation, CRC/ISIZE gzip checks, size limits, conflict policies, progress, cancellation and `.part` atomic writes.
- **ZIP creation**: `ArchiveService.CreateZipAsync` recursively compresses selected files/folders (preserving root folder names and empty directories, normalizing `/`, skipping reparse points, atomic `.part` then move) with progress/cancellation; store/palette/context-menu entry `压缩为 ZIP` with unique naming, refresh + select new archive and Toast undo deleting the archive.
- **Quick Look enhancements**: image zoom 50%–400% in 25% steps via `+`/`=`/`-`/`0`/`1` and toolbar buttons (`ql-zoom-in`, `ql-zoom-out`, `ql-zoom-reset`, live `ql-zoom-percent`), scrollable panning stage when zoomed; copy preview text (`Ctrl+C`, `preview-copy-text`, `ql-copy-text`, 96 KB cap) and copy path (`ql-copy-path`); PageUp/PageDown/Home/End scrolling; focus restoration to workspace on close; focused Quick Look buttons activate with Enter/Space.

### Changed / Performance & Memory

- **Allocation-light enumeration**: `DirectoryLister.List`, recursive search fallback and filename index build use `System.IO.Enumeration.FileSystemEnumerable<FileEntry>` directly, eliminating per-entry `FileInfo`/`DirectoryInfo` allocations while preserving reparse-point `LinkTarget` resolution.
- **Benchmarks (12,000-file synthetic set, Release, same machine; `tools/Awaf.Bench`)**: flat folder listing 42.91 ms / 5,839,544 B → 27.87 ms / 4,687,448 B (-35% time, -20% allocations); recursive direct search allocations 5.56 MB → 4.40 MB (-21%); cold index build + first search 84.54 ms → 63.98 ms; warm indexed search 4.80 ms / 2,434,582 B → 1.36 ms / 372,208 B (-72% time, -85% allocations); warm filtered indexed search 3.10 ms / 2,070,493 B → 0.30 ms / 8,328 B (-90% time, -99.6% allocations).
- **Bounded thumbnail/preview memory** (`ThumbnailMemoryCache`, `AwafStore.Thumbnails.cs`): decoded thumbnails LRU max 120 entries / 48 MiB (pixel-based estimate via `ImageDimensions.TryRead`), pending raw bytes max 64 entries / 24 MiB, failures max 512, preview images max 16 entries / 64 MiB; thumbnail reads limited to 4 concurrent operations with background raw reads, UI-thread decoding, generation-aware cancellation and stale-result dropping, and cleanup on navigation/view switch/disposal.
- **启动与常驻对照（多轮各 3 次实测）**：到首个窗口 v0.4.0 中位数 183 ms → v0.5.0 稳态 170–186 ms（首次冷启动 374 ms，合计中位 176 ms，同一量级无实质回退）；启动 3 秒后首页工作集约 78.3 → 79.1–79.3 MB、私有内存 51.0 → 51.6–51.9 MB（约 +0.8 MB 常驻增量，来自新增能力；缓存设有硬上限）。
- Version bumped to `0.5.0` (`0.5.0.0`), About/hero labels and preview sample updated, 20 screenshots regenerated.

### Quality

- **278 / 278** tests pass: +68 search/index, +15 operation queue, +15 archive formats, +16 thumbnail memory, +5 Quick Look, plus existing 159.
- Headless scenes: **23 dark + 4 light**, zero diagnostics; real published v0.4.0 → v0.5.0 upgrade (helper exit 0, target `0.5.0.0`, relaunched process alive, backup/staging cleaned) and silent `Awaf-Setup.exe` `0.5.0.0` install/uninstall verified with matching hash.

## [0.4.0] - 2026-12-21

**Flow milestone: Columns view, safe ZIP extraction and audio/video metadata previews (built via three parallel workstreams).**

### Added

- **Columns view** (`ViewMode.Columns`, `Ctrl+5`): Miller-style horizontal pane layout; current folder plus asynchronously
  expanded child folders (max 5 panes, 200 rows per pane, bounded `DirectoryLister.List`), with loading/empty/error/truncation
  states, child-pane selection/preview/context menu/Quick Look, double-click navigation reset, cancellation/generation guards,
  new `ColumnsView` component and `AwafStore.Columns.cs`. Per-folder persistence, `DefaultView`/`FolderViews` `"columns"`,
  palette command, toolbar button, five-way Settings selector, headless `columns` scene/screenshot.
- **Safe ZIP extraction**: `ArchiveService` (Zip Slip protection, 20k entries/4 GB limits, Rename/Overwrite/Skip conflict
  policies, progress, cancellation, atomic `.part` writes, cleanup) plus `AwafStore.Archives.cs` (background task/progress/
  cancel, extract to unique sibling folder with Toast undo, extract here with auto-rename conflicts). Context menu items
  解压到子文件夹 / 解压到当前文件夹 and palette commands `cmd-extract-subfolder` / `cmd-extract-here`.
- **Audio/video metadata preview**: `MediaMetadata` bounded parsers for WAV, MP3 (ID3v2/Xing/VBRI/CBR), FLAC (STREAMINFO +
  Vorbis comments) and MP4/M4A/M4V/MOV (bounded `moov` 4 MB, codecs/dimensions/tags); `PreviewKind.Media` and optional
  `PreviewData.Media`; themed media card in preview pane + Quick Look with duration/resolution/codecs/bitrate/sample
  rate/channels/tags. Real miniature demo MP3/MP4 samples in `tools/demo_media/`; headless `media` scene/screenshot.
- ZIP extraction undo UI flow test; handler `ExtractSelectedArchive`; `package`/`archive` icon keys; `Columns` icon.

### Changed

- Bundle version bumped to `0.4.0` (`0.4.0.0`), About hero tag `v0.4.0 · Flow`, updated About feature grid, installer/scripts
  and update preview defaults. README/CHANGELOG/ROADMAP/ARCHITECTURE/KEYBOARD/ARKE_RESEARCH/docs index and release notes
  updated; screenshot set expanded to 20. `tools/make_demo.py` now seeds real MP3/MP4 from `tools/demo_media/`.

### Quality

- **159 / 159** xUnit tests pass (+27 vs 0.3.3): 10 archive, 10 media, 6 Columns, 1 headless ZIP undo UI flow.
- **23 dark + 4 light** headless scenes with `warnings=0 errors=0`; Release build 0 warnings / 0 errors.
- Real upgrade from v0.3.3 to v0.4.0 verified (helper exit 0, target `0.4.0.0`, relaunched process alive, backup/staging
  cleaned); installer `0.4.0` silent install/uninstall verified with matching hash.
- Assets: `Awaf.exe` 16,151,552 bytes (`0494A6B7…530356`), `Awaf-Setup.exe` 7,535,751 bytes (`FE19E1AD…1B8807`),
  20 screenshots, `LICENSE`, `THIRD-PARTY-NOTICES.md`, `SHA256SUMS.txt` (25 assets total).

## [0.3.3] - 2026-12-21

**Lens views release: compact List view, large-thumbnail Photos gallery and four-view persistence.**

### Added

- **List view** (`ViewMode.List`, `Ctrl+3`): 228 px compact multi-column rows with tinted type icon, name and muted type
  hint (folder hint in search results), link glyph, cut pill and accent selection. Added toolbar button (`view-list`),
  command palette entry, settings option and headless `list` scene (`list-dark.png`).
- **Photos view** (`ViewMode.Photos`, `Ctrl+4`): 212 px cards with 148 px cover thumbnails loaded through the existing
  bounded async thumbnail pipeline (≤16 MB, image formats), glyph + extension badge fallback for folders and other files,
  name + type/size metadata, accent ring selection, cut dimming and photo-side context/Quick Look support. Added toolbar
  button (`view-photos`), palette entry, settings option and headless `photos` scene (`photos-dark.png`).
- `BuildHeader` now has view-specific titles/hints; `AppendFileBody` routes Details / Icons / List / Photos; List and
  Photos support search results and pointer/keyboard selection. `ThumbnailFor` decodes only in Icons and Photos views.
- Settings “默认视图” became a vertical row with four segment options; `DefaultView` and `FolderViewPreference.View` accept
  `details` / `icons` / `list` / `photos` (invalid values normalize to `details`); `Ctrl+1..4`, left/right arrows in all
  non-Details views and folder-memory persistence cover the new modes.

### Quality

- **132 / 132** xUnit tests pass (2 new: List/Photos per-folder persistence + `DefaultView` normalization, and a headless
  UI flow covering four toolbar view buttons, `list-item-*` / `photo-*` rendering, pointer selection with preview updates
  and `Ctrl+1` / `Ctrl+4` shortcuts).
- **20 dark + 4 light** headless scenes with zero diagnostics; `capture.ps1` emits 18 screenshots.
- Real upgrade from published v0.3.2 to v0.3.3 verified (helper exit 0, target `0.3.3.0`, relaunched process alive,
  backup/staging cleaned). Installer `0.3.3` silent install/uninstall verified with matching hash.
- Release assets: `Awaf.exe` 15,953,920 bytes (`AF4AA4E6…6DC221`), `Awaf-Setup.exe` 7,471,387 bytes (`039C83B9…E0544`),
  18 screenshots, `LICENSE`, `THIRD-PARTY-NOTICES.md`, `SHA256SUMS.txt`.

## [0.3.2] - 2026-12-21

**Lens workspace release: tab rename, duplicate, pin/unpin and close-others via a right-click menu and command palette.**

### Added

- **Tab context menu** (`TabMenuState`, `AwafStore.OpenTabMenu` / `CloseTabMenu`, `TabContextMenuOverlay`): right-click a
  sidebar tab (`tab-row-N`) to open a custom menu headed by the tab title with 重命名标签页…, 复制标签页, 固定/取消固定标签页,
  关闭其他标签页 (disabled when only one tab) and 关闭标签页. Theme-scoped, clamped to the viewport; `Esc` (focused backdrop),
  backdrop click or any action closes it and restores workspace focus.
- **Rename tab** (`PromptRenameTab`): prompt prefilled with the current title; names are trimmed, capped at 48 characters and
  saved as `SavedTab.Title`. Empty input or the automatic title clears the custom title; sidebar labels update immediately
  with a confirmation toast.
- **Duplicate tab** (`DuplicateTabAsync`): inserts a copy after the source preserving location, custom title and pinned state,
  activates it and loads the same folder/home. **Close other tabs** (`CloseOtherTabsAsync`) keeps only the chosen tab,
  preserving its title and pin and reloading it.
- Command palette commands `cmd-tab-rename`, `cmd-tab-duplicate`, `cmd-tab-pin` (dynamic label) and `cmd-tab-close-others`.
- New headless `tabs` scene + `tabs-dark.png`, and `tabs` added to `verify.ps1`, `capture.ps1` and CI.

### Changed

- Version bumped to `0.3.2` (assembly, sidebar, hero eyebrow, About, settings card, installer/scripts/update preview).
- Clipboard/Backspace fallback, file and Settings behavior unchanged; `OpenCommandPalette` now closes any open tab menu.
- Sidebar tab rows advertise the context menu in their tooltip.

### Quality

- **130 / 130** xUnit tests pass (2 new: `TabActionsTests` store flow and a real headless UI test right-clicking
  `tab-row-0`, renaming via the prompt, duplicating, pinning, closing the extra tab and dismissing a reopened menu with Esc).
- **18 dark + 4 light** headless scenes with zero diagnostics; Release build 0 warnings / 0 errors.
- Real upgrade from published v0.3.1 to v0.3.2 verified (helper exit 0, target `0.3.2.0`, relaunched process alive, backup and
  staging cleaned). Installer `0.3.2` silent install/uninstall verified with matching hash.
- Release assets: `Awaf.exe` 15,938,560 bytes (`7A29C0AB…ACF8DE`), `Awaf-Setup.exe` 7,470,427 bytes (`A92C9687…B4662`),
  16 screenshots, `LICENSE`, `THIRD-PARTY-NOTICES.md`, `SHA256SUMS.txt`.

## [0.3.1] - 2026-12-21

**Lens polish: rebuilt home hero around the real app icon and imported Windows Explorer Quick Access pins.**

### Changed

- **Home hero** (`HomeView.cs`, `AppStyles.cs`): removed the hand-drawn blue halo, folder tile and white chevron from
  `OrbitArt`; the hero stage now centers the embedded 512 px `AppIcon.Source` with a soft accent glow, three thin
  theme-aware orbital arcs, two sparkles and two feature chips (“实时同步 · 静默刷新”, “Markdown · 语法高亮”).
  Orbit palettes adapt to dark/light themes and light-mode shadows are softened.
- **Windows Quick Access favorites** (`ShellPlaces.QuickAccess.cs`, `ShellPlaces.GetQuickPlaces`): enumerates Explorer's
  Quick Access shell namespace via raw PIDL traversal (`SHParseDisplayName` → `SHBindToObject` → `IShellFolder::EnumObjects`
  → `IEnumIDList::Next` → `ILCombine` + `SHGetNameFromIDList` → `ILFree` / vtable Release), avoiding runtime COM interop
  so it works under NativeAOT. Pinned folders *and files* appear first in the sidebar 收藏 grid in Explorer's order,
  with canonical Desktop/Downloads/Documents/Pictures keeping their ids/icons and deduping by normalized path. Virtual
  entries (e.g. This PC), empty and relative paths are skipped. Pinned files map to file-kind icons/accents and navigate
  to their parent folder with the file selected. Results are cached for 60 seconds; failures fall back silently to the
  six canonical folders.
- Long favorite labels truncate with an ellipsis (full name/path stays in the tooltip); Home shows the first 8 Quick
  Access places with a note that the rest are in the sidebar / `Ctrl+K`. Command palette ids such as `place:downloads`
  are preserved.
- Version bumped to `0.3.1`; installer/scripts and update preview example updated accordingly.

### Quality

- **128 / 128** xUnit tests pass (3 new `QuickAccessTests`: pin-first merge, canonical id/icon preservation, dedupe and
  invalid-path filtering, file-kind icon mapping, empty-pin fallback, live best-effort reader check; command palette
  regression fixed and verified).
- **17 dark + 4 light** headless scenes with zero diagnostics; screenshots refreshed (home/files show the new hero and
  imported favorites).
- NativeAOT probe of `Awaf.Core` read 10 Quick Access pins and merged 12 places on the test machine; published
  `Awaf.exe` 0.3.1 launches normally.
- Real upgrade from published v0.3.0 to v0.3.1 verified (helper exit 0, target `0.3.1.0`, relaunched process alive,
  backup/staging cleaned). Installer `0.3.1` silent install/uninstall verified with matching hash.
- Release assets: `Awaf.exe` 15,917,056 bytes (`A838E0FF…93EA25`), `Awaf-Setup.exe` 7,464,744 bytes (`2F69EC1E…129D8B`),
  15 screenshots, `LICENSE`, `THIRD-PARTY-NOTICES.md`, `SHA256SUMS.txt`.

## [0.3.0] - 2026-12-21

**Lens preview release: rich Markdown rendering, syntax-highlighted source previews and per-folder view/sort memory.**

### Added

- **Rich Markdown preview** (`Awaf.Core/MarkdownRenderer.cs`, `Awaf.App/PreviewRichUi.cs`): `.md` / `.markdown` / `.mdx`
  render as structured documents in the preview pane and Quick Look — ATX headings, paragraphs, blockquotes, horizontal
  rules, nested unordered / ordered / task lists, tables, fenced code blocks with language hints; inline bold, italic,
  bold-italic, strikethrough, inline code, links, autolinks, escapes and image placeholders. Unbalanced markers stay
  literal; raw HTML is shown as plain text. Pane renders up to 24 blocks / 32 fence lines, Quick Look up to 360 blocks /
  160 fence lines, with clip notes.
- **Syntax-highlighted source & config previews** (`Awaf.Core/SyntaxHighlighter.cs`): C#, JavaScript, TypeScript, JSON,
  XML, HTML, CSS, Python, PowerShell, SQL, Go, Rust, Java/Kotlin, C/C++, Shell and YAML. Pane shows 26 lines; Quick Look
  shows up to 600 wrapped lines with line numbers. Tokens cover keywords, types, strings, comments (line, block, Python
  triple quotes), numbers, properties, functions and operators; dark/light token palettes added to `AppStyles.cs`.
  Every tokenizer preserves exact source text.
- **Per-folder view & sort memory** (`FolderViewPreference` / `AwafSettings.FolderViews`, `AwafStore` helpers): remembers
  view mode, sort column and direction per folder (case-insensitive normalized keys, up to 128 entries), inherits the
  nearest saved ancestor for unconfigured descendants, persists to `settings.json`, and exposes Settings → 浏览 →
  文件夹视图记忆 with a "清除记忆" action. Old settings load with an empty map; `Clone()` deep-copies the dictionary.
- New headless scenes `markdown` and `code`, screenshots `markdown-dark.png` / `code-dark.png`, and updated 0.3.0
  screenshots/docs.

### Changed

- Version bumped to `0.3.0` (assembly, sidebar, hero, About, settings card, installer/script defaults, fallback version).
- About dialog feature grid now highlights Markdown rendering + syntax highlighting, view memory + batch rename.
- `scripts/verify.ps1`, `scripts/capture.ps1` and CI scene lists include `markdown` and `code`.

### Quality

- **125 / 125** xUnit tests pass (33 new cases): Markdown block/inline/table/fence/escape/malformed parsing, language
  detection by extension and hint, tokenizer coverage and exact-source invariants for C#, JSON, XML, CSS, Python, SQL,
  PowerShell, multi-line comments, plus folder-memory inheritance / persistence / clearing / normalization / cloning.
- **17 dark + 4 light** headless scenes with zero diagnostics; Release build 0 warnings/0 errors.
- Real upgrade from published v0.2.2 to v0.3.0 verified (helper exit 0, target `0.3.0.0`, relaunched process alive,
  backup/staging cleaned). Installer `0.3.0.0` silent install/uninstall verified.
- Release assets: `Awaf.exe` 15,897,088 bytes (`9F780C65…DAE9BC`), `Awaf-Setup.exe` 7,462,383 bytes (`143226C4…E8592D0`),
  15 screenshots, `LICENSE`, `THIRD-PARTY-NOTICES.md`, `SHA256SUMS.txt`.

## [0.2.2] - 2026-12-21

**Pulse updater release: built-in GitHub Releases auto-update with SHA-256 verification and safe rollback, plus GitHub guidance across the app and a GitHub Pages site.**

### Added

- **Software update center** (`Awaf.Core/UpdateService.cs`, `UpdateInstaller.cs`, `Awaf.App/AwafStore.Update.cs`):
  - Startup check about 3 seconds after launch against GitHub Releases `latest` over HTTPS (`Awaf-Updater/1.0`,
    45 s timeout); drafts and prereleases are rejected. Auto-check can be disabled in settings or with
    `--no-update-check`.
  - Manual checks from Settings → 软件更新与 GitHub, About, and the command palette (check update / open releases /
    open project page / open repository). Update dialog shows version, release date, notes, size, checksum chips,
    loading / up-to-date / available / downloading / verified-ready / error states.
  - Streamed HTTPS download of the portable `Awaf.exe` to `%LocalAppData%\Awaf\updates\Awaf-<version>.exe` with
    `.part` staging, live percentage/byte progress, cancel, 160 MB cap and 64 KB buffer. SHA-256 is taken from the
    release asset `digest` (`sha256:…`) or falls back to `SHA256SUMS.txt`; missing or mismatched checksums delete
    the download and refuse the update. Friendly Chinese errors for timeouts, API rate limits, HTTP failures and
    malformed payloads.
  - Self-replacement helper (`Awaf.exe --apply-update <oldPid> <targetPath>`): waits for the old process, backs up
    `Awaf.exe` to `Awaf.exe.awaf-backup`, swaps with retries and SHA-256 verification, launches the new version,
    rolls back to the backup and relaunches the old version if the new process exits non-zero within 2.5 s or fails
    to start. Logs to `%LocalAppData%\Awaf\update.log`. Dev builds (`dotnet run`, `bin\Debug`, `bin\Release`) never
    self-replace; read-only/protected installs keep the old version.
  - “跳过此版本”: suppresses the startup toast for that release (manual checks still show it) and can be undone;
    persisted as `SkippedUpdateVersion`. External links are restricted to HTTPS on `github.com` and
    `mrsealhh.github.io`.
- **GitHub guidance in-app**: home strip (项目主页 / Releases / GitHub 仓库), Settings section with auto-check toggle
  and update status + buttons, About buttons (检查更新 / GitHub 仓库 / 项目主页), update dialog buttons, palette entries
  and title-bar update indicator; every button opens the default browser.
- **GitHub Pages landing page** (`docs/index.html`): hero downloads, update workflow, screenshot gallery, capabilities,
  download cards with checksums, install/update/verification FAQ.
- New headless `update` scene + screenshot, `README`/`README.en`/release notes updates, `update` added to
  `verify.ps1`, `capture.ps1` and CI scene lists.

### Changed

- Version bumped to `0.2.2` (`Awaf.App.csproj`, sidebar footer, home hero, About, settings about card, installer).
  `IncludeSourceRevisionInInformationalVersion=false` so ProductVersion stays `0.2.2`.
- Settings model gains `AutoCheckUpdates` (default true) and `SkippedUpdateVersion`.
- Installer defaults and scripts now target `0.2.2`; packaged `Awaf.exe` grew to ~15.0 MiB and `Awaf-Setup.exe` to ~7.1 MB.

### Quality

- **92 / 92** xUnit tests pass (14 new update tests): version parsing/comparison, GitHub release JSON (assets, digest,
  notes, draft/prerelease/malformed rejection), SHA256SUMS parsing, allowed-URL filtering, streamed download progress
  and checksum, hash-mismatch cleanup, checksum-file fallback and missing-hash refusal, skip-version persistence,
  replacement/restore rollback primitives, Store check → download → ready + up-to-date/failed states, and a real
  headless UI flow opening the update dialog, downloading from a fake GitHub and reaching Ready.
- **15 dark + 4 light** headless scenes with zero diagnostics; Release build 0 warnings/0 errors.
- Real upgrade test from published v0.2.1 to v0.2.2: helper exit 0, target replaced (`0.2.2.0`), backup/staging
  removed, relaunched process alive. Installer silent install/uninstall re-verified.
- Release assets: `Awaf.exe` 15,710,720 bytes (`01D8C70C…ECE5F`), `Awaf-Setup.exe` 7,411,136 bytes
  (`78912BDA…82BC8`), 13 screenshots, `LICENSE`, `THIRD-PARTY-NOTICES.md`, `SHA256SUMS.txt`.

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

[Unreleased]: https://github.com/mrsealhh/awaf/compare/v0.21.2...HEAD
[0.21.2]: https://github.com/mrsealhh/awaf/releases/tag/v0.21.2
[0.21.1]: https://github.com/mrsealhh/awaf/releases/tag/v0.21.1
[0.21.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.21.0
[0.20.3]: https://github.com/mrsealhh/awaf/releases/tag/v0.20.3
[0.20.2]: https://github.com/mrsealhh/awaf/releases/tag/v0.20.2
[0.20.1]: https://github.com/mrsealhh/awaf/releases/tag/v0.20.1
[0.20.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.20.0
[0.19.1]: https://github.com/mrsealhh/awaf/releases/tag/v0.19.1
[0.19.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.19.0
[0.18.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.18.0
[0.17.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.17.0
[0.16.3]: https://github.com/mrsealhh/awaf/releases/tag/v0.16.3
[0.16.2]: https://github.com/mrsealhh/awaf/releases/tag/v0.16.2
[0.16.1]: https://github.com/mrsealhh/awaf/releases/tag/v0.16.1
[0.16.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.16.0
[0.15.2]: https://github.com/mrsealhh/awaf/releases/tag/v0.15.2
[0.15.1]: https://github.com/mrsealhh/awaf/releases/tag/v0.15.1
[0.15.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.15.0
[0.14.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.14.0
[0.13.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.13.0
[0.12.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.12.0
[0.11.1]: https://github.com/mrsealhh/awaf/releases/tag/v0.11.1
[0.11.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.11.0
[0.10.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.10.0
[0.9.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.9.0
[0.8.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.8.0
[0.7.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.7.0
[0.6.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.6.0
[0.5.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.5.0
[0.4.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.4.0
[0.3.3]: https://github.com/mrsealhh/awaf/releases/tag/v0.3.3
[0.3.2]: https://github.com/mrsealhh/awaf/releases/tag/v0.3.2
[0.3.1]: https://github.com/mrsealhh/awaf/releases/tag/v0.3.1
[0.3.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.3.0
[0.2.2]: https://github.com/mrsealhh/awaf/releases/tag/v0.2.2
[0.2.1]: https://github.com/mrsealhh/awaf/releases/tag/v0.2.1
[0.2.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.2.0
[0.1.0]: https://github.com/mrsealhh/awaf/releases/tag/v0.1.0
