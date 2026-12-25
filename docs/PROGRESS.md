# Awaf 演进状态 · 已完善能力与待完善能力

> 每轮迭代更新一次。当前基线：**v0.18.0 · Quasar**（2026-12-25，Round 1 完成；上一稳定版 v0.17.0 · Vega / commit `8e3fe09`）。
> 本文只记录“已验证事实”和“明确待办”，未经验证的设想不会标为完成。

## 当前完成度快照（Round 1 后）

| 维度 | 估计完成度 | 说明 |
| --- | ---: | --- |
| v0.18 Round 1 计划（4 条工作流） | 100% | 索引全盘规模、按 AI 权限 + Ledger 轮转、快搜高级选项 UI、性能门禁全部合并并验证 |
| 截至 v0.18 的产品功能广度 | 85% | 浏览/预览/文件操作/搜索/归档/MCP/AI 闭环完整 |
| 对标 Arke 综合成熟度 | 78%–82% | 本地搜索规模 + AI 治理/审计 + 性能门禁进一步缩小差距；远程/归档修改/多语言/性能对照仍落后 |
| v1.0 Stable 门槛 | 68%–72% | 已有性能门禁，但缺签名、完整可访问性/双语、长期稳定性与竞品同机对照 |

## 已完成并验证

### v0.17.0 · Vega
- [x] **NTFS USN/MFT 快速文件名索引**：`C:\` 全量构建、真实 NTFS VHD 上跨进程 checkpoint、新建/目录重命名子树/删除增量验证通过；无权限/非 NTFS/子目录透明回退扫描。
- [x] **ripgrep 全文搜索**：侧车 / `AWAF_RG_PATH` / PATH 解析；缺失回退内置扫描；正则/固定字符串/大小写/glob/上下文/超时/取消；MCP/CLI 暴露高级参数并返回 `contextBefore`/`contextAfter`/`engine`。
- [x] **MCP 文件操作网关（14 工具）**：默认只读；写入/永久删除/允许根目录/受保护路径策略；`dry_run`、确认、冲突策略、回收站默认；AOT 实测通过。
- [x] **元数据审计 Ledger**：`%LOCALAPPDATA%\Awaf\agent\ledger.jsonl`，按 AI 归属、查询/路径/耗时/状态/阻塞/dry-run；不记录正文；`--no-audit` 可关闭。
- [x] **常驻 Agent Broker**：当前用户命名管道、单实例、并发会话、空闲退出、`--no-broker` 回退、按连接重读设置、CLI 策略覆盖旁路。
- [x] **一键 AI 集成**：Claude Code / Codex CLI / Cursor / Gemini CLI；备份、JSON/托管 TOML 合并、Skill/指令块、幂等、只移除托管内容。
- [x] **AI 活动面板**：24h/7d/30d、按 AI 与工具统计、P50/P95、时间线、JSON/CSV 报告、确认清空、侧边栏/命令面板入口。
- [x] **现有系统集成底座**：Shell 注册（右键菜单/默认文件管理器可还原）、外部拖入 `WM_DROPFILES`、拖出 `CF_HDROP`（OLE）、回收站虚拟视图、托盘/单实例；均已有测试。
- [x] **质量与发布**：1172 / 1172 测试；30 张无头截图零诊断；安装器 0.17.0 静默安装/卸载；Release 14 资产已发布。

### v0.18.0 · Quasar · Round 1
- [x] **索引规模与可靠性**（`feat/v018-index-scale` / `fda5799`）：
  - 默认 2,500,000 条目 / 500,000 目录 / 512 MiB payload；USN sidecar 上限 512 MiB；worker 缓存预算 1 GiB。
  - 实测（管理员 + USN，全盘不截断）：`C:\` 1,444,398 条 / 367,900 目录 / 30.95s / 索引 120.7 MB / 估算 287.8 MB；`F:\` 1,833,468 条 / 45.9s / 116.2 MB / 估算 308.5 MB；`D:\` 718,745；`E:\` 341,812。
  - 修复无 runtime 时刷新错误丢失 `lastError`；修复单根被 `EnforceCacheLimitsLocked` 静默淘汰（保留并给出 warning）。
  - 风险：全盘冷构建瞬时工作集约 1.5–1.7 GB；USN sidecar 大卷约 230–250 MB；1 GiB 缓存预算需后续压缩/自适应。
- [x] **按 AI 客户端权限治理 + Ledger 保留**（`feat/v018-ai-governance` / `07d490f`）：
  - `McpClientPolicies`：客户端名/父进程匹配、`*` 通配、精确优先、字面量更具体优先、规则上限 32、归一化/克隆/持久化。
  - 命中规则覆盖写权限/永久删除/允许根目录（空根目录继承全局）；受保护路径/驱动器根/8 MiB 限制始终强制；设置页新增规则编辑面板。
  - Ledger 8 MiB 轮转保留 `.1..3`、跨进程命名互斥、失败不影响工具响应；活动统计跨轮转读取；清空同时删除轮转文件。
- [x] **Quick Search 内容高级选项 UI**（`feat/v018-quicksearch-content` / `3e346ee`）：
  - 内容模式工具栏：正则 / 区分大小写 / 固定字符串 / 上下文 0–3 循环 / glob 输入（`*.cs, !bin/**`），`aria-pressed`、dark/light/solid 样式。
  - 选项变更触发防抖/代际刷新，关闭重开与清空查询后保留；显示当前引擎，结果渲染上下文行。
- [x] **性能门禁与基线**（`feat/v018-perf-gate` / `3d48d6f`）：
  - `tools/Awaf.Gate`（39 指标）+ `tools/perf-baseline.json` + `scripts/perf-gate.ps1` + `docs/PERFORMANCE.md`。
  - 覆盖 100k/200k 合成索引构建/搜索/内存、300 文件内容搜索、AOT `--mcp --no-broker` 启动/握手/工具/空闲内存、隔离 Broker 启动/空闲退出、exe 体积。
  - 已验证 PASS / 故意收紧基线 FAIL / `--skip-exe` PASS；清理临时语料与本次 Ledger 写入。
- [x] **Round 1 集成验证**：全量测试 **1194 / 1194 通过**；Release 构建 0 警告 / 0 错误；30 张无头截图零诊断；安装器 0.18.0 静默安装/卸载含 `rg.exe` 通过；`perf-gate.ps1` 对 v0.18.0 AOT 通过。

## Round 2 · 待启动

| 工作流（建议） | 目标 | 对应短板 |
| --- | --- | --- |
| AI 接入医生与客户端广度 | Windsurf/Cline/Continue/Zed/VS Code Copilot 等适配；配置写入后 MCP 握手自检、状态诊断/修复/卸载；Broker 健康状态（PID/连接/内存/最近调用） | P1 AI 护城河 |
| 高危操作审批与可回滚审计 | 永久删除/覆盖/批量移动审批队列（按 AI/操作/路径+时间窗确认）；Ledger 哈希链/导出脱敏/保留设置界面 | P1 治理深度 |
| 索引内存/磁盘压缩与诊断 UI | 紧凑/增量 sidecar、构建期内存上限与低权限引导、Quick Search 显示覆盖范围/USN/截断/回退原因；无管理员优化体验 | P0 索引风险 |
| 搜索与内容体验 | 按文件分组多命中、可选持久化全文索引；上下文/过滤可保存为预设 | P2 搜索体验 |
| 性能竞品对照 | 同机对照 Arke / Explorer / RustFiles 基准报告（需要安装/可比环境），建立公开可复现实验步骤 | P0 对外宣称 |

## 待完善能力清单（按优先级）

### P0 · 竞争壁垒与可宣称性
- [x] 索引规模：默认全盘不截断（Round 1）
- [x] `maxEntries`/`MaxCachedBytes` 预算联动、缓存淘汰可观测、无静默 missing（Round 1）
- [x] 自动化性能门禁（Round 1）
- [ ] 索引 sidecar/构建内存压缩、无管理员权限体验与 Quick Search 覆盖诊断 UI
- [ ] 与 Arke / Explorer / RustFiles 同机对照基准报告
- [ ] Authenticode 签名、稳定/预览渠道、长时间稳定性与权限变化压测

### P1 · AI 差异化护城河
- [x] 按 AI 客户端权限规则 + Ledger 轮转/保留（Round 1）
- [ ] 高危操作人工审批流与可回滚事务审计
- [ ] 更多 AI 客户端适配、写入后 MCP 握手自检/修复医生、Broker/搜索健康状态
- [ ] Ledger 防篡改哈希链/保留策略设置/按策略脱敏

### P2 · 功能纵深与体验
- [x] Quick Search 内容高级选项 UI（Round 1）
- [ ] 内容搜索结果按文件分组多命中、可选持久化全文索引
- [ ] 归档旁路修改 + 原子替换
- [ ] PDF/Office 渲染级预览、音视频播放
- [ ] 列宽记忆、多列排序、分组、拆分标签、多窗口、布局编辑器、插件式列/预览提供者
- [ ] 双语运行时、完整读屏/NVDA 可访问性审计
- [ ] 远程 / 手机 / WSL / OneDrive / 云占位文件位置
- [ ] 重构超大 Core 文件（`NtfsUsnIndex`/`AgentBroker`/`AgentIntegration`/`AgentActivity`/`RipgrepSearchService`）

## 快速回归命令

```powershell
dotnet build Awaf.slnx -c Release --nologo -v q
dotnet test tests\Awaf.Tests\Awaf.Tests.csproj -c Release --no-build --nologo -v q
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\capture.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\perf-gate.ps1 -SkipPublish
```
