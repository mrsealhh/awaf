# Awaf 性能门禁与基准（v0.18）

本文档说明 `tools/Awaf.Gate` 性能门禁、v0.17.0 实测基线、运行与更新方式，以及当前已知限制。
性能门禁用于在每次改动后快速、可重复地检查关键路径是否发生明显回归；它不替代分辨率更高的专项剖析。

## 组成

- `tools/Awaf.Gate/`：控制台工具，在临时目录中生成测试数据并测量 `Awaf.Core` 与打包后的 `Awaf.exe`，测量结束后清理临时目录和本次产生的审计记录。
- `tools/perf-baseline.json`：v0.17.0 实测基线值与每个指标的容差（`maxRatio`、`slack`、`max`、`rationale`）。
- `scripts/perf-gate.ps1`：PowerShell 包装脚本：构建 Release（含 `Awaf.Gate`），可选 `-Publish` 调用 `scripts/publish-aot.ps1 -SizeOptimized` 并复制 `rg.exe`，然后运行 Gate 并以 Gate 的退出码退出。
- 默认报告输出：`artifacts/perf/gate-report.json`（`artifacts/` 已被 `.gitignore` 忽略）。

## 测量指标

### 1. 合成文件名索引 / 内存搜索（100k、200k 条）

在内存中生成 100,000 与 200,000 条确定性的 `IndexEntry`（包含英文、中文、图片/文档扩展名与隐藏/系统标记），使用
`FilenameIndex.FromEntries` + `FileSearchService.SearchIndex`（内部即 `SearchIndexEngine`）测量：

- 索引构建时间：`synthetic_{100k,200k}_index_build_ms`（5 次构建中位数；每次计时前强制 GC）。
- 搜索延迟 P50 / P95（每个查询 101 次，计时前强制 GC，合成阶段临时提高当前进程优先级并在测打包二进制前恢复）：四类查询：
  - `match`：`annual report`（多词常见匹配，结果受 maxResults=1000 截断）；
  - `unmatched`：`zzz-unmatched-token`（扫描全部条目的无命中查询）；
  - `cjk`：`客户名单`（中文词）；
  - `filtered`：`photo type:image ext:png size:>1kb`（智能筛选）。
- 内存估算：
  - `synthetic_*_memory_estimated_bytes`：`FilenameIndex.EstimatedMemoryBytes`；
  - `synthetic_*_memory_cache_bytes`：`FilenameIndex.SearchCacheBytes`（扁平化大写名称缓存）；
  - `synthetic_*_memory_heap_delta_bytes`：`GC.GetTotalMemory(true)` 在 `FromEntries` 前后的差值（含条目数组复制与归一化缓存）。

### 2. 内容搜索（300 个临时文件）

每次运行在临时目录生成 15 个目录 × 20 个文件（共 300 个 `.txt/.md/.cs/.log` 文件）：
其中 30 个文件包含 `needle`，20 个包含中文 `财务报告`，不含额外干扰词。

- `LocalTools.SearchContent` 进程内调用（预热后每查询 15 次）：`content_search_300_{match,cjk}_{p50,p95}_ms`；
- 记录命中数（30 / 20）与后端引擎（`rg` 或回退的 `scan`）；
- 打包后的 `Awaf.exe --cli --json search-content` 端到端往返：`exe_cli_search_content_ms`（3 次中位数，含进程启动与 `rg` 子进程解析）。

### 3. 打包二进制（NativeAOT `Awaf.exe`，存在时测量）

- `exe_size_bytes`：`Awaf.exe` 文件大小。
- 直连 MCP（`--mcp --no-broker`）：
  - `exe_mcp_no_broker_startup_ms`：从启动进程到收到 `initialize` 响应的耗时；
  - `exe_mcp_no_broker_handshake_ms`：从启动进程到 `initialize` + `tools/list` 完成的耗时；
  - `exe_mcp_no_broker_tool_call_ms`：一次 `awaf_list_directory` 调用的增量耗时；
  - `exe_mcp_no_broker_idle_working_set_bytes` / `..._idle_private_bytes`：调用完成并空闲 250ms 后的工作集与私有内存。
- 常驻 Broker（`--mcp --idle-seconds 2`，使用隔离的唯一 `AWAF_AGENT_BROKER_PIPE`）：
  - 确认启动了新的 `Awaf` broker 进程（排除测试前已存在的旧进程，不触碰用户的旧实例）；
  - `exe_mcp_broker_startup_ms` / `..._handshake_ms` / `..._tool_call_ms`：经命名管道代理完成相同握手与一次 `awaf_list_directory` 调用的耗时；
  - `exe_broker_idle_exit_ms`：从关闭 MCP 客户端 stdin 到 broker 进程退出的耗时（`--idle-seconds 2`）；
  - 若 broker 未按预期退出，门禁失败并只清理本次识别到的新 broker PID。

### 4. 安全清理与断言

- 所有语料、临时文件位于 `%TEMP%\awaf-perf-gate-<guid>`，结束（含异常路径）后递归删除。
- 打包二进制测试前对默认审计记录 `%LOCALAPPDATA%\Awaf\agent\ledger.jsonl` 做快照：若原本存在则恢复原内容与时间；若原本不存在则删除本次写入的 ledger 文件（以及本次新建的空目录）。报告会记录 `ledger_record_added` 以确认实际走过了审计写入路径。
- Gate 只管理自己启动的进程：既有 `Awaf` 进程仅用于 PID 快照排除；超时才按本次记录的 PID 清理。
- 内置确定性断言：合成搜索命中数符合预期（unmatched 必须为 0，其余必须 >0）；内容搜索命中数必须为 30 / 20；MCP `initialize`、`tools/list`、`awaf_list_directory` 必须成功且非错误。

## v0.17.0 实测基线

测量对象：主仓库已发布的 v0.17.0 NativeAOT 二进制
`artifacts/publish-aot/Awaf.exe`（文件版本 `0.17.0.0`，19,280,896 字节），配合 `rg.exe`（4,265,472 字节）。
测量机器：Windows 10.0.19045 / x64 / 16 逻辑核心 / .NET 10.0.16（Gate 为 Release 构建）。
基线值来自 `tools/perf-baseline.json`（2026-12-25 测量）；这是共享开发机上的代表性结果，绝对数值会随机器、磁盘缓存与后台负载变化。合成指标在测量期间临时提高当前进程优先级并在启动打包二进制前恢复；打包/CLI/Broker 指标按普通优先级测量，因此共享机负载对两类数值的影响方式不同。

| 指标 | v0.17.0 实测 |
| --- | ---: |
| `synthetic_100k_index_build_ms` | 8.669 ms |
| `synthetic_100k_search_match_p50_ms` / `p95_ms` | 1.083 / 2.604 ms |
| `synthetic_100k_search_unmatched_p50_ms` / `p95_ms` | 0.599 / 1.066 ms |
| `synthetic_100k_search_cjk_p50_ms` / `p95_ms` | 0.915 / 1.279 ms |
| `synthetic_100k_search_filtered_p50_ms` / `p95_ms` | 0.770 / 1.464 ms |
| `synthetic_100k_memory_estimated_bytes` | 17,238,336 B（16.44 MB） |
| `synthetic_100k_memory_cache_bytes` | 4,419,170 B（4.21 MB） |
| `synthetic_100k_memory_heap_delta_bytes` | 10,819,296 B（10.32 MB） |
| `synthetic_200k_index_build_ms` | 19.535 ms |
| `synthetic_200k_search_match_p50_ms` / `p95_ms` | 0.685 / 1.012 ms |
| `synthetic_200k_search_unmatched_p50_ms` / `p95_ms` | 1.462 / 2.762 ms |
| `synthetic_200k_search_cjk_p50_ms` / `p95_ms` | 2.228 / 3.174 ms |
| `synthetic_200k_search_filtered_p50_ms` / `p95_ms` | 1.373 / 1.834 ms |
| `synthetic_200k_memory_estimated_bytes` | 34,476,600 B（32.88 MB） |
| `synthetic_200k_memory_cache_bytes` | 8,838,302 B（8.43 MB） |
| `synthetic_200k_memory_heap_delta_bytes` | 21,638,432 B（20.64 MB） |
| `content_search_300_match_p50_ms` / `p95_ms`（engine=`rg`） | 83.0 / 124.7 ms |
| `content_search_300_cjk_p50_ms` / `p95_ms`（engine=`rg`） | 85.4 / 99.3 ms |
| `exe_size_bytes` | 19,280,896 B（18.39 MB） |
| `exe_cli_search_content_ms`（engine=`rg`，30 hits） | 151.5 ms |
| `exe_mcp_no_broker_startup_ms` / `handshake_ms` | 61.7 / 66.5 ms |
| `exe_mcp_no_broker_tool_call_ms` | 2.987 ms |
| `exe_mcp_no_broker_idle_working_set_bytes` | 31,629,312 B（30.16 MB） |
| `exe_mcp_no_broker_idle_private_bytes` | 14,004,224 B（13.36 MB） |
| `exe_mcp_broker_startup_ms` / `handshake_ms` | 575.6 / 576.4 ms |
| `exe_mcp_broker_tool_call_ms` | 0.620 ms |
| `exe_broker_idle_exit_ms`（`--idle-seconds 2`） | 2028.2 ms |

## 容差与通过规则

`tools/perf-baseline.json` 中每个指标都保存实测值 `value`、单位 `unit`、类别 `category`、容差
`maxRatio` / `slack` / `max` 以及 `rationale`。有效上限为：

```text
limit = min(max, value * maxRatio + slack)
```

当前 `value <= limit` 即通过；超出则失败并打印基线、上限、实测值与容差原因。规则同时保留绝对硬上限 `max` 与相对/绝对噪声容差：

- 二进制大小：允许 8% + 320 KiB（捕获意外依赖膨胀，同时容忍编译器版本漂移）。
- 内存/索引估算：允许 40% + 4 MiB（GC 布局与运行时差异）。
- 合成索引构建：2.5x + 25ms；合成搜索 P50：3.5x + 5ms；P95：4x + 10ms（共享机 CPU 负载与调度抖动实测可达数倍，尤其 1–3ms 的小指标）。
- 内容搜索 P50：2.5x + 100ms；P95：3x + 300ms（`rg` 进程启动、文件系统与杀毒扫描抖动；P95 尾部容易被一次冷启动/杀毒扫描拉高）；CLI 内容搜索往返：2.5x + 150ms。
- 原生进程启动/握手：2.5x + 150ms；Broker 启动/握手含约 400ms 的首次管道连接等待，单独放宽为 3x + 600ms，以覆盖实测出现过的共享机峰值。
- MCP 单次小工具调用：3x + 8ms；Broker 空闲退出：1.5x + 500ms（基准是固定 2s 空闲超时 + 轮询延迟）。
- 新增但基线中不存在的指标在报告中标记为 `new`，不直接导致失败；基线中存在但本次未测到的指标（非 `--skip-exe` 场景）会失败，防止指标被静默删除。

## 运行与更新

从仓库根目录运行（默认构建 Release 解决方案和 `Awaf.Gate`，测量 `artifacts/publish-aot/Awaf.exe` 与同目录/`artifacts/rg.exe` 侧车）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\perf-gate.ps1 -SkipPublish
```

常用参数：

```powershell
# 只运行源码/合成指标，不测打包二进制（无 AOT 产物的工作树也适用）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\perf-gate.ps1 -SkipPublish -SkipExe

# 指定外部已发布 v0.17.0 二进制（例如在 worktree 中对比主仓库产物）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\perf-gate.ps1 -SkipPublish `
  -Exe F:\gitlab\awa-fm\artifacts\publish-aot\Awaf.exe `
  -Rg  F:\gitlab\awa-fm\artifacts\rg.exe

# 先以 SizeOptimized 执行 NativeAOT 发布并复制 rg 侧车，再跑门禁
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\perf-gate.ps1 -Publish

# 通过脚本更新基线（也可直接给 Awaf.Gate 传 --update-baseline）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\perf-gate.ps1 -SkipPublish -UpdateBaseline

# 输出完整 JSON 报告到 stdout（仍会写入 artifacts/perf/gate-report.json）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\perf-gate.ps1 -SkipPublish -Json
```

直接调用 Gate：

```powershell
tools\Awaf.Gate\bin\Release\net10.0\Awaf.Gate.exe --help
tools\Awaf.Gate\bin\Release\net10.0\Awaf.Gate.exe `
  --exe artifacts\publish-aot\Awaf.exe --rg artifacts\rg.exe `
  --baseline tools\perf-baseline.json --report artifacts\perf\gate-report.json
```

参数：

- `--exe <path>`：打包的 `Awaf.exe`，默认 `<repo>/artifacts/publish-aot/Awaf.exe`。
- `--rg <path>`：`rg` 侧车路径；默认依次查找 `artifacts/publish-aot/rg.exe`、`artifacts/rg.exe`、`tools/rg.exe`，再回退 `PATH`。
- `--baseline <path>`：基线 JSON，默认 `tools/perf-baseline.json`。
- `--report <path>`：报告 JSON，默认 `artifacts/perf/gate-report.json`。
- `--update-baseline`：用本次测量值重写基线；保留已有指标的 `maxRatio`/`slack`/`rationale`；`--skip-exe` 时保留既有的 exe 类指标条目，不删除打包指标基线。
- `--skip-exe`：仅测源码/合成/内容搜索，不测打包二进制；报告中的 exe 类指标标记为 `skip`。
- `--json`：stdout 只输出完整 JSON 报告（包含 `passed`、`failures`、`machine`、`info`、`metrics` 以及每项的 `baseline`/`threshold`/`ratio`/`status`/`rationale`）。
- `--root <path>`：指定仓库根目录以解析默认路径。

退出码：`0` 通过（或成功更新基线）；`1` 回归/测量失败/基线缺失；`2` 参数或配置错误。
脚本会自动清理 `HTTP_PROXY`/`HTTPS_PROXY`（与 `scripts/verify.ps1`、`scripts/publish-aot.ps1` 一致），避免本机代理干扰 NuGet 还原。

更新基线的约定：只在确认当前改动是有意为之、且在同一参考机器上复测稳定后执行 `-UpdateBaseline`；更新后检查 `tools/perf-baseline.json` 中每个指标的 `value`、容差与 `rationale`，不要为了通过而盲目放大阈值。若新增指标，Gate 首次测量会在报告中标记 `new`，执行更新后才会纳入基线。

## 已知限制与后续工作

- **尚无 GUI 首帧指标**：Gate 目前只测无窗口路径（Core、CLI、MCP、Broker），不启动交互窗口，因此没有“启动到首帧/窗口就绪”的端到端指标。后续可基于 `StartupTrace` 或 `tools/Awaf.Preview` 增加无头渲染场景（首帧、场景构建、内存）作为单独类别，并明确其与真实 GPU 窗口的差异。
- **合成搜索的机器相关性**：合成指标反映单一进程内的托管索引构建/扫描，已通过计时前强制 GC 降低抖动，但绝对毫秒数仍受 CPU 频率、后台负载与共享 runner 影响；应优先比较同一机器/同一基线的比率与趋势。磁盘大目录枚举、排序与持久化索引冷/热路径仍由 `tools/Awaf.Bench` 的磁盘基准补充覆盖。
- **内容搜索依赖 `rg` 侧车**：有 `rg.exe` 时 `ContentSearchOptions.RipgrepPath` 显式指向它；缺失时自动回退内置 `scan` 引擎。报告 `info.content_search_engine` / `exe_cli_content_engine` 会标明实际引擎；基线按 `rg` 调整，回退 `scan` 可能更慢并触发失败（这本身是有意义的信号）。
- **Broker 延迟含固定等待**：`--mcp` 首次连接在 spawn broker 前有约 400ms 的管道连接等待，broker 启动指标包含该固定开销；`--idle-seconds 2` 的退出指标包含空闲计时与 200ms 级轮询，因此不是纯 CPU 时间。
- **用户设置与审计文件**：打包的 `Awaf.exe --mcp` 会读取用户 `settings.json` 决定是否写审计；Gate 对 `%LOCALAPPDATA%\Awaf\agent\ledger.jsonl` 做快照/恢复，但若测试期间用户正好有其他 Awaf MCP 会话并发写入，恢复可能覆盖并发追加的记录。建议不要在与旧实例高频交互时并行运行 Gate。Gate 不会终止测试前已存在的 Awaf 窗口/进程。
- **平台**：当前基线与 Broker 测试针对 Windows x64（命名管道 Broker 仅 Windows 启用）；其他平台/架构需要各自更新基线。
- **与 Arke / RustFiles 的对比**：本机未安装 Arke 或 RustFiles，Gate 也没有对它们做任何测量，因此这里不提供、也不声称任何跨产品速度结论。`docs/ARKE_RESEARCH.md` 只记录公开产品形态与架构研究。后续若要做迭代对比，可为竞品准备相同的 300 文件语料与 100k/200k 合成文件名集，以同一口径记录数据后再比较，并同时记录各自版本、硬件与缓存状态。
- **报告与基线格式**：报告 JSON 与基线 JSON 使用 LF/UTF-8，数值字段均为原始单位（ms 保留 3 位小数，bytes 为整数）；表格中的 MB/KB 仅为可读性换算。
