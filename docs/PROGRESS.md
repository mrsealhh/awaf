# Awaf 演进状态 · 已完善能力与待完善能力

> 每轮迭代更新一次。当前基线：**v0.21.2 · Halo patch**（2026-12-28，内存用完即弃/索引 worker 释放/异步 trim 收尾/双标题栏与 issue 回归）。
> 本文只记录“已验证事实”和“明确待办”，未经验证的设想不会标为完成。

## 当前完成度快照（v0.21.2）

| 维度 | 估计完成度 | 说明 |
| --- | ---: | --- |
| v0.18 Round 1 计划（索引规模 / AI 治理 / 快搜 UI / 性能门禁） | 100% | 已发布 v0.18.0 |
| Round 2 计划（审批 / AI 医生 / 索引诊断 + sidecar / 多命中） | 100% | 已发布 v0.19.0 |
| 截至 v0.19 的产品功能广度 | 约 88% | 浏览/预览/文件操作/搜索/归档/MCP/AI 治理闭环完整 |
| 对标 Arke 综合成熟度 | 约 82%–85% | 本地搜索规模/诊断、AI 治理/审计/恢复、性能门禁已形成差异化；远程/归档修改/多语言/可访问性/竞品同机对照仍落后 |
| v1.0 Stable 门槛 | 约 72%–75% | 缺签名、完整读屏/双语、长期稳定性与竞品对照、外部系统纵深 |

## 已完成并验证

### v0.21.2 · Halo patch（内存收紧 / worker 用完即弃 / #图1 双标题栏确认）
- [x] **启动不拉起索引 worker**：移除首帧自动预热；空闲仅主进程；首次 Quick Search 懒启动 worker，关闭 Quick Search 或合并回收立即终止 worker；默认空闲超时 60s → 10s。
- [x] **异步收尾后合并 trim**：预览/Quick Look、文件夹大小队列、Shell 图标队列排空后合并调度 trim；修复启动 trim 因 coalesce 被跳过不重试；常规 trim 保留文件夹大小缓存，避免清缓存→重扫大目录→再 trim 回环。
- [x] **内存实测**：恢复会话稳定后主进程 WS ≈28 MB、private ≈44 MB、无 worker 子进程，私有工作集约 18.5 MB；旧版恢复态 ≈77 MB WS / 88 MB private + worker ≈13 MB。
- [x] **#图1 双标题栏确认**：普通态 `WM_NCCALCSIZE` 客户区铺满窗口（无外层框），DWM 阴影/缩放/Aero Snap/标题栏命中全部保留；恢复/最大化均只有一条自定义标题栏。
- [x] **issue #1–#8 回归**：对应测试与真实窗口验证通过；全套测试与安装器/打包验证记录见 `docs/releases/v0.21.2.md`。

### v0.21.1 · Halo patch（边界/文案/自动更新修复）
- [x] **设置页边框与滚动条可点击**：设置抽屉从窗口边缘内缩 10px 并圆角浮动（`settings-drawer` id），使滚动条与边框避开 Windows 原生约 8px 的 resize 命中带；`ResolveMainWindowHitTest` 先判定 overlay 命中并返回 Client，避免隐藏标题栏的拖拽/最大化/关闭按钮抢占设置页头部点击。
- [x] **快速访问溢出文案修复**：`side-fav-more` 乱码字面量改为「还有 N 个快速访问位置 · 在主页查看」。
- [x] **自动检测更新并主动提示**：启动约 3.2 秒检查到新版本且未跳过时自动打开更新弹窗，用户可直接选择下载并安装 / 跳过此版本 / 稍后；若已有对话框或设置等浮层打开则降级为 Toast 不打断；运行期间每 4 小时后台复检并在退出时取消；设置页文案同步更新。
- [x] **验证**：新增 `UiRefinementTests`（设置抽屉内缩/边缘命中/标题栏 overlay 命中、自动更新弹窗与跳过持久化）与 `UpdateServiceTests`（自动弹窗、稍后关闭、跳过、活动对话框/浮层降级）；全量测试 **1289 / 1289 通过**；Release 0 警告 / 0 错误；30 张截图零诊断；`perf-gate.ps1` PASS；安装器 0.21.1 静默安装/卸载通过。

### v0.21.0 · Halo（界面体验精修）
- [x] **提醒置顶且背景不透明**：Toast Portal `ZOrder=1000`（CSS `z-index:1000`）置于设置/对话框/浮层之上；`ThemeRuntime` 动态主题 `--toast-bg` 改为始终不透明十六进制色，`.toast` 保持 `opacity:1` 且禁用背景图/模糊；设置打开时 Toast 中心仍可命中 `toast`。
- [x] **设置页分类二级导航**：抽屉宽度 940px，左侧 208px 分类栏（外观与主题 / 浏览与预览 / 窗口与系统 / AI 与 MCP / 索引与诊断 / 快捷键与关于）+ 分类说明卡；`SettingsCategory` 记忆当前分类，`OpenSettings(category)` 支持 AI 集成、聚合目录等直达入口；搜索仍跨全部分类并显示 `is-searching` 提示；底部滚动留白 96px 避免 Toast 遮挡尾部按钮。
- [x] **左侧栏快速访问 + 最近访问**：收藏更名快速访问并改为 2 列紧凑横向卡片（最多展示 8 个，其余引导至主页）；新增可折叠「最近访问」区块（`SidebarRecentSection` / 持久化 `recent` 折叠 id），展示最近文件夹与文件（最多 6 项、图标/路径/当前高亮/右键菜单/清空按钮/空状态），打开文件后侧栏即时刷新。
- [x] **验证**：新增 4 项 `UiRefinementTests`；更新既有设置 UI 测试选择对应分类；全量测试 **1286 / 1286 通过**；Release 0 警告 / 0 错误；30 张截图零诊断；`perf-gate.ps1` PASS；安装器 0.21.0 静默安装/卸载通过。

### v0.20.3 · Lumen 补丁（awaf#7 外部 Alt+拖放快捷方式）
- [x] **外部 Alt+拖放生成快捷方式**：Alt 拖出到 Explorer / 桌面时先把真实 `.lnk` 暂存到每次拖放唯一的临时目录，再以普通文件 copy/move 交给 OLE/Shell；Shell 将快捷方式复制到目标并将原始文件/文件夹保持不动。临时目录延迟 45s 清理并自动清扫过期目录；正常外部拖放/复制/移动路径不变。
- [x] **OLE SetData 补全**：`IDataObject::SetData` 接受并记录 `Performed DropEffect` / `Logical Performed DropEffect`，正确释放 STGMEDIUM。
- [x] **验证**：新增 3 项 `DragOutTests`（暂存创建/回读/清理/过期清扫、Store native 暂存路径与普通拖放路径、SetData performed effect）；真实跨进程 Explorer 探针用两个暂存 `.lnk` 成功复制到目标文件夹，目标路径正确、源文件/文件夹保留；全量测试 **1282 / 1282 通过**；Release 0 警告 / 0 错误；30 张截图零诊断；`perf-gate.ps1` PASS；安装器 0.20.3 静默安装/卸载通过；awaf#7 已回复并关闭。

### v0.20.2 · Lumen 补丁（awaf#8 选择体验修复）
- [x] **Shift 连续多选**：主/副窗格维护范围锚点与独立活动光标；按住 Shift+↑/↓/PageUp/PageDown 的重复 keydown（含 `IsRepeat=true`）持续扩展/收缩范围；非 Shift 导航从活动光标继续；Home/End、Ctrl 点击、筛选/刷新后的锚点状态同步。
- [x] **鼠标框选（marquee）**：详情/列表/图标/照片与双窗格右侧空白区域左键拖拽绘制 `marquee-box` 框选浮层（裁剪到滚动视口、与可见行/卡片矩形相交），普通拖替换、Ctrl+拖追加，松手抑制后续合成点击并同步预览/状态栏；独立覆盖层组件只重绘矩形，不重建文件树。
- [x] 新增 7 项 `Issue8SelectionTests`（重复键/活动光标/四视图框选/Ctrl 追加/点击抑制/副窗格）；全量测试 **1279 / 1279 通过**；Release 0 警告 / 0 错误；30 张截图零诊断；`perf-gate.ps1` PASS；安装器 0.20.2 静默安装/卸载通过；awaf#8 已回复并关闭。

### v0.20.1 · Lumen 补丁（更新器韧性修复）
- [x] **GitHub API 失败回退**：`FetchLatestAsync` 在 API 403/频率受限/404/网络/TLS 失败时改用公开 `/releases/latest` 重定向解析稳定版本标签并构造确定性 `Awaf.exe`/`SHA256SUMS.txt` 下载地址，仍通过 SHA-256 强校验。
- [x] **代理 TLS 失败直连重试**：生产自有更新客户端在 SSL/连接/超时/下载传输失败时使用无代理直连客户端重试一次（测试注入客户端保持确定性）；真实环境探针确认代理失败时仍可检查到 v0.20.0 并完整下载 19,671,552 字节且 SHA-256 通过。
- [x] 新增 4 项 `UpdateServiceTests`；文档与发布说明更新。

### v0.19.1 · Polaris 补丁（远端 issue 修复）
- [x] **awaf#4 SMB/UNC 导航**：`UncPath` 规范化/解析、`NetworkShareService`（NetShareEnum level 1）枚举 `\\server` 发布共享（默认隐藏 `$`/管理共享），路径/父级/面包屑/双栏/写入根保护接入；主页显示可编辑地址栏（Esc 清草稿保留主页，工具栏按钮在主页仍隐藏）；`UncPathTests` + 主页地址栏无头测试通过。
- [x] **awaf#5 文件夹大小开关 + 设置搜索**：`ComputeFolderSizes` 设置（默认开）与设置页开关；关闭取消/清理缓存与在途计算并显示“—”，重新开启重新计算；`SettingsQuery` 搜索框（token AND、清除/Esc/空状态），补充自定义分区（窗口/托盘/聚合库/Shell/AI/MCP/索引诊断/快捷键）过滤与分区标题命中时显示全部行；修正相关无头测试滚动。
- [x] **补丁验证**：全量测试 **1242 / 1242 通过**；Release 0 警告 / 0 错误；30 张截图重新生成零诊断；安装器 0.19.1 静默安装/卸载通过；`perf-gate.ps1` PASS。

### v0.19.0 · Polaris · Round 2
- [x] **MCP 高危操作审批队列**（`feat/v018-r2-approval` / `4c5cba6`）：
  - `McpRequireApproval`（默认关闭）；开启后 `awaf_delete`（非 dry_run）与 `conflict=overwrite` 的 copy/move 不直接执行，写入 `%LOCALAPPDATA%\Awaf\agent\approvals.json`（32 上限、24h 过期、原子写）
  - 仅本地设置页可批准/拒绝；批准时重新校验策略/客户端规则/根目录/受保护路径/永久删除/确认语义后执行并补写 `local-ui` 审计；不存在 MCP 审批工具
  - 设置页待审批面板（`settings-mcp-require-approval`、`settings-mcp-approvals`、approve/reject）
- [x] **AI 接入医生 + 备份恢复 + Broker 健康**（`feat/v018-r2-doctor` / `37435a3`）：
  - `Diagnose/DiagnoseAll`（Healthy/NotInstalled/NotConfigured/NeedsRepair/StaleExecutable/InvalidConfig/InvalidInstruction/UnmanagedConflict）
  - `Repair` 备份后重写并回读校验；`ListBackups`/`RestoreBackup` 路径约束 + 恢复前安全备份 + 原子字节保持写回
  - `AgentBroker.GetHealth` 仅以锁文件持有状态判断 Running/NotRunning/Disabled/Unknown（不启动/不连接/不查杀）
  - 设置 AI 卡片新增诊断/修复/恢复按钮与 Broker 健康行
- [x] **索引诊断 UI + 紧凑 USN sidecar v2**（`feat/v018-r2-index-diagnostics` / `43ab6e4`）：
  - Quick Search 增加 `quick-search-index-detail` / `quick-search-index-badge`：展示 USN / 扫描回退原因 / 条目与目录数 / 截断 / 内容模式；设置页新增 `SettingsIndexSection`（传输模式/PID/回退、缓存预算与内存、目录、每根诊断、刷新、管理员提示）
  - `UsnState` v2：目录/扩展名 intern 表 + 流式 Fastest GZip + 增量 FNV 校验 + 有界解压；合成 1,444,398 条目 sidecar **230.4 MiB → 48.2 MiB（-79.1%，4.8×）**，保存 ~2.1s（原 ~2.2s），加载 ~1.2s（原 ~3.4s），加载托管内存增量 ~391 MB（原 ~582 MB）
  - 兼容旧 v1 sidecar 读取；未知版本/损坏/非法 gzip 安全回退重建；默认 1 GiB 缓存预算保留并注明依据
- [x] **每文件多命中内容搜索**（`feat/v018-r2-multihit` / `0551c7e`）：
  - `ContentSearchOptions.MaxHitsPerFile` 默认 1（1–20）；MCP `max_hits_per_file`、CLI `--max-per-file`
  - rg 与 scan 共用匹配/去重/排序，按文本出现顺序输出、相同起点去重、逐命中上下文；保持 AND/正则/固定字符串/大小写/glob 与总 MaxResults 截断语义；默认行为 100% 兼容
- [x] **Round 2 集成验证**：全量测试 **1224 / 1224 通过**（+30）；Release 构建 0 警告 / 0 错误；30 张无头截图零诊断；AOT 发布与 `perf-gate.ps1` PASS；安装器 0.19.0 静默安装/卸载含 `rg.exe` 通过。

### v0.18.0 · Quasar · Round 1
- [x] **索引全盘规模**：2,500,000 条目 / 500,000 目录 / 512 MiB payload 与 sidecar；实测 `C:\` 1.44M+ 条、`F:\` 1.83M 条不截断；修复错误丢失与单根静默淘汰。
- [x] **按 AI 客户端权限治理 + Ledger 轮转**：`McpClientPolicies` 通配/精确优先级与设置 UI；8 MiB 轮转保留 `.1..3`、跨进程互斥、活动统计跨轮转读取。
- [x] **Quick Search 内容高级 UI**：正则/区分大小写/固定字符串/上下文 0–3/glob 输入，刷新/持久选项/引擎与上下文展示。
- [x] **性能门禁与基线**：`tools/Awaf.Gate`（39 指标）、`tools/perf-baseline.json`、`scripts/perf-gate.ps1`、`docs/PERFORMANCE.md`；PASS/FAIL/`--skip-exe` 均验证。

### v0.17.0 · Vega（基础）
- [x] USN/MFT 文件名索引、ripgrep 内容搜索、MCP 14 工具 + 策略 + Ledger、Agent Broker、一键 AI 集成、AI 活动面板、系统集成底座（Shell 注册/外部拖放/回收站/托盘/单实例）。

## Round 3 · 已完成（v0.20.0 · Lumen）

| 工作流 | 分支 / 提交 | 结果 |
| --- | --- | --- |
| 修复 awaf#6 双窗格图标闪烁 | `fix/r3-dualpane-flicker` / `e35f870` | 根因：双栏可见图标超过 48/64 缓存预算 → 淘汰/重建循环；修复为缓存压力抑制 + 失败键独立 2048 缓存 + 不释放可见 ImageSource；探针 4477→37 淘汰、版本稳定；`DualPaneFlickerTests` |
| 修复 awaf#7 拖放/Alt 快捷方式 | `fix/r3-drag-shortcut` / `a742fcc` | 外部 OLE 拖出改到按住左键的 pointer-move 启动（修复跨进程 Explorer/桌面无效）；真实 Explorer 探针复制成功；内部 Alt+拖放创建 `.lnk`（冲突安全/队列/撤销重做，Details/List/Icons/Photos/Columns/双栏/面包屑/侧边栏/背景）；外部 Alt+LINK Explorer 拒绝（已记录） |
| Quick Search 多命中分组 + 高级预设 | `feat/r3-quicksearch-multihit` / `f952572` | `每文件:1/2/3/5` 分组文件卡片与每命中行列/上下文/键盘；`SavedSearch` 新增高级选项字段（旧 JSON 兼容），保存/应用/重存更新；`QuickSearchMultiHitPresetTests` |
| 性能门禁 GUI 指标 | `feat/r3-perf-gui-gate` / `000ad5c` | Preview `--metrics` + `perf-large` 10k 行场景；Gate 增加 9 项 GUI 指标（共 48），健康断言；基线：home ~1502ms/486 节点、files ~276ms/555、large 首帧 ~228ms、滚动 P50/P95 ~25.8/57.4ms、可视行 36；`docs/PERFORMANCE.md` 更新 |

- [x] **Round 3 集成验证**：全量测试 **1268 / 1268 通过**（+26）；Release 0 警告/0 错误；30 张截图零诊断；AOT/`perf-gate.ps1`（48 指标）通过；安装器 0.20.0 静默安装/卸载通过。

### Round 3 后续待办（下一轮）
- AI 客户端广度与实时握手自检、Broker 细粒度健康指标
- 归档旁路修改 + 原子替换；PDF/Office 渲染级预览、音视频播放
- Shell 扩展宿主进程外隔离、长期稳定性/权限变化/睡眠唤醒/海量操作压测
- Authenticode 签名、稳定/预览渠道、竞品（Arke/Explorer/RustFiles）同机对照
- 列宽记忆/多列排序/分组、拆分标签/多窗口、双语与 NVDA 审计

## 待完善能力清单（按优先级）

### P0 · 竞争壁垒与可宣称性
- [x] 全盘索引不截断、缓存/错误可靠性（Round 1）
- [x] 自动化性能门禁（Round 1）
- [x] 索引覆盖/USN/扫描回退诊断 UI、紧凑 sidecar v2（Round 2）
- [ ] 构建期瞬时内存（1.5–1.7 GB）继续压缩、非提权体验优化
- [ ] Arke / Explorer / RustFiles 同机对照基准报告
- [ ] Authenticode 签名、稳定/预览渠道、长时间稳定性压测

### P1 · AI 差异化护城河
- [x] 按 AI 客户端权限 + Ledger 轮转（Round 1）
- [x] 高危操作本地审批 + 可回滚/审计（Round 2）
- [x] AI 接入诊断/修复/备份恢复 + Broker 健康（Round 2）
- [ ] 更多 AI 客户端适配 + 写入后真实握手自检
- [ ] Ledger 哈希链防篡改、保留策略设置界面、按策略脱敏

### P2 · 功能纵深与体验
- [x] Quick Search 内容高级选项 UI（Round 1）
- [x] 每文件多命中内容搜索 Core/MCP/CLI（Round 2）
- [ ] Quick Search UI 分组展示多命中、保存高级预设、可选持久化全文索引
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
