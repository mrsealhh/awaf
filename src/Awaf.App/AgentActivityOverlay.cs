using System.Globalization;
using System.Text;
using Awaf.Core;
using AwAUI.Svg;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Presentation helpers for the AI activity view (Chinese labels, compact sizes and safe ids).</summary>
public static class AgentActivityDisplay
{
    public static string PeriodButtonLabel(string period) => AgentActivityPeriods.ShortLabel(period);

    public static string CategoryLabel(string? category) => (category ?? "").Trim().ToLowerInvariant() switch
    {
        "search" => Awaf.Core.Loc.T("搜索"),
        "read" => Awaf.Core.Loc.T("读取"),
        "list" => Awaf.Core.Loc.T("列目录"),
        "write" => Awaf.Core.Loc.T("写入"),
        "delete" => Awaf.Core.Loc.T("删除"),
        _ => Awaf.Core.Loc.T("其他"),
    };

    public static string OperationLabel(string? operation) => (operation ?? "").Trim().ToLowerInvariant() switch
    {
        "create" => Awaf.Core.Loc.T("新建"),
        "copy" => Awaf.Core.Loc.T("复制"),
        "move" => Awaf.Core.Loc.T("移动"),
        "rename" => Awaf.Core.Loc.T("重命名"),
        "delete" => Awaf.Core.Loc.T("删除"),
        "write" => Awaf.Core.Loc.T("写入"),
        "read" => Awaf.Core.Loc.T("读取"),
        "list" => Awaf.Core.Loc.T("列目录"),
        "search" => Awaf.Core.Loc.T("搜索"),
        _ => Awaf.Core.Loc.T("其他"),
    };

    public static string StatusLabel(bool success, bool blocked, bool dryRun)
    {
        if (blocked) return Awaf.Core.Loc.T("已拦截");
        if (!success) return Awaf.Core.Loc.T("失败");
        if (dryRun) return "dry-run";
        return Awaf.Core.Loc.T("成功");
    }

    public static string StatusKey(bool success, bool blocked, bool dryRun)
    {
        if (blocked) return "blocked";
        if (!success) return "failed";
        if (dryRun) return "dryrun";
        return "success";
    }

    public static SvgDocument StatusIcon(bool success, bool blocked, bool dryRun)
    {
        if (blocked) return UiIcons.Shield;
        if (!success) return UiIcons.AlertCircle;
        if (dryRun) return UiIcons.Play;
        return UiIcons.CheckCircle;
    }

    public static string FormatMs(double ms)
    {
        if (double.IsNaN(ms) || double.IsInfinity(ms) || ms <= 0) return "0 ms";
        if (ms >= 1000) return (ms / 1000d).ToString("0.##", CultureInfo.InvariantCulture) + " s";
        if (ms >= 100) return ms.ToString("0", CultureInfo.InvariantCulture) + " ms";
        return ms.ToString("0.##", CultureInfo.InvariantCulture) + " ms";
    }

    public static string FormatTimestamp(DateTime timestampUtc, bool includeDate)
    {
        DateTime local = timestampUtc.Kind == DateTimeKind.Utc ? timestampUtc.ToLocalTime() : timestampUtc;
        return includeDate
            ? local.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)
            : local.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>Stable id fragment for a client name; keeps ASCII letters, digits and dashes.</summary>
    public static string SafeId(string? client)
    {
        string raw = (client ?? "").Trim().ToLowerInvariant();
        var sb = new StringBuilder(raw.Length);
        bool lastDash = false;
        foreach (char c in raw)
        {
            if (char.IsAsciiLetterOrDigit(c) || c == '_' || c == '.')
            {
                sb.Append(c);
                lastDash = false;
            }
            else if (!lastDash && sb.Length > 0)
            {
                sb.Append('-');
                lastDash = true;
            }
        }
        string result = sb.ToString().Trim('-');
        return result.Length == 0 ? "unknown" : result;
    }
}

/// <summary>
/// Full-window modal "AI 活动" view: metadata-only statistics read from the local agent ledger.
/// Opened from the command palette, the sidebar footer, or the settings shortcut; Esc or a backdrop click closes it.
/// </summary>
public sealed class AgentActivityOverlay : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        if (!store.AgentActivityOpen.Value) return new Div();
        _ = store.AgentActivityVersion.Value;
        _ = store.AgentActivityPeriod.Value;
        _ = store.AgentActivityLoading.Value;

        var snapshot = store.AgentActivitySnapshot;
        bool loading = store.AgentActivityLoading.Value;
        string currentPeriod = AgentActivityPeriods.Normalize(store.AgentActivityPeriod.Peek());
        string subtitle = snapshot is null
            ? (loading ? Awaf.Core.Loc.T("正在读取本机 AI 活动记录…") : Awaf.Core.Loc.T("本机 AI 的搜索与文件操作统计"))
            : Awaf.Core.Loc.T($"{snapshot.PeriodLabel} · {snapshot.TotalRecords} 次调用 · {snapshot.Clients.Count} 个 AI") +
              (snapshot.Truncated ? Awaf.Core.Loc.T(" · 已截断较早记录") : "") +
              (loading ? Awaf.Core.Loc.T(" · 正在刷新…") : "");

        var head = new Div
        {
            Class = (ClassValue)"aa-head",
            Children =
            [
                new Div { Class = (ClassValue)"aa-head-icon", Children = [Ui.Glyph(UiIcons.Sparkles, "18px")] },
                new Div
                {
                    Class = (ClassValue)"aa-head-text",
                    Children =
                    [
                        new Text(Awaf.Core.Loc.T("AI 活动")) { Class = (ClassValue)"aa-title" },
                        new Text(subtitle) { Class = (ClassValue)"aa-sub", Id = "agent-activity-subtitle" },
                    ],
                },
                new Div { Class = (ClassValue)"flex-spacer" },
                new Div
                {
                    Class = (ClassValue)"aa-head-actions",
                    Children =
                    [
                        BuildPeriodButtons(store, currentPeriod),
                        Ui.IconButton("agent-activity-refresh", UiIcons.Refresh,
                            loading ? Awaf.Core.Loc.T("正在刷新 AI 活动统计") : Awaf.Core.Loc.T("刷新 AI 活动统计"), e =>
                            {
                                e.StopPropagation();
                                store.RefreshAgentActivity();
                            }, "icon-btn aa-icon-btn" + (loading ? " is-loading" : ""), size: "15px"),
                        Ui.IconTextButton("agent-activity-copy", UiIcons.Copy, Awaf.Core.Loc.T("复制 JSON"), e =>
                        {
                            e.StopPropagation();
                            store.CopyAgentActivityReport();
                        }, "btn sm aa-head-btn", disabled: snapshot is null,
                            tooltip: Awaf.Core.Loc.T("复制当前 AI 活动统计报告（JSON，仅元数据）"), iconSize: "12px"),
                        Ui.IconButton("agent-activity-clear", UiIcons.Trash, Awaf.Core.Loc.T("清空 AI 活动记录"), e =>
                        {
                            e.StopPropagation();
                            store.RequestClearAgentActivity();
                        }, "icon-btn aa-icon-btn aa-icon-danger", disabled: snapshot?.LedgerExists != true, size: "15px"),
                        Ui.IconButton("agent-activity-close", UiIcons.Close, Awaf.Core.Loc.T("关闭 AI 活动 (Esc)"), e =>
                        {
                            e.StopPropagation();
                            store.CloseAgentActivity();
                        }, "icon-btn aa-close", size: "15px"),
                    ],
                },
            ],
        };

        var body = new Div { Class = (ClassValue)"aa-body" };
        body.Attributes["role"] = "region";
        body.Attributes["aria-label"] = Awaf.Core.Loc.T("AI 活动统计");
        if (snapshot is null)
        {
            body.Children.Add(new Div
            {
                Id = "agent-activity-loading",
                Class = (ClassValue)"aa-loading",
                Children =
                [
                    Ui.Glyph(UiIcons.Clock, "22px", "aa-loading-icon"),
                    new Text(Awaf.Core.Loc.T("正在读取本机 AI 活动记录…")) { Class = (ClassValue)"aa-empty-title" },
                    new Text(Awaf.Core.Loc.T("仅解析调用元数据，不读取任何文件内容。")) { Class = (ClassValue)"aa-empty-sub" },
                ],
            });
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(snapshot.Error))
            {
                var errorBanner = new Div
                {
                    Id = "agent-activity-error-banner",
                    Class = (ClassValue)"aa-error-banner",
                    Children = [new Text(Awaf.Core.Loc.T("读取 AI 活动记录失败：") + snapshot.Error) { Class = (ClassValue)"aa-error-text" }],
                };
                errorBanner.Attributes["role"] = "alert";
                body.Children.Add(errorBanner);
            }
            body.Children.Add(BuildCards(snapshot));
            if (snapshot.Timeline.Any(b => b.Calls > 0)) body.Children.Add(BuildTimeline(snapshot));
            body.Children.Add(BuildAgentsSection(snapshot));
            body.Children.Add(BuildRecentSection(snapshot));
        }

        string ledgerPath = snapshot?.LedgerPath is { Length: > 0 } resolved ? resolved : store.AgentActivityLedgerPath;
        var pathText = new Text(Awaf.Core.Loc.T("记录文件：") + (ledgerPath.Length > 0 ? ledgerPath : Awaf.Core.Loc.T("未启用"))) { Class = (ClassValue)"aa-foot-hint aa-foot-path", Id = "agent-activity-ledger-path" };
        pathText.Attributes["title"] = ledgerPath.Length > 0 ? ledgerPath : Awaf.Core.Loc.T("当前环境未启用 AI 活动记录");
        var foot = new Div
        {
            Class = (ClassValue)"aa-foot",
            Children =
            [
                new Text(Awaf.Core.Loc.T("仅记录元数据（工具、路径、查询、耗时、状态），不记录文件正文")) { Class = (ClassValue)"aa-foot-hint" },
                new Div { Class = (ClassValue)"flex-spacer" },
                pathText,
                new Text(Awaf.Core.Loc.T("Esc 关闭")) { Class = (ClassValue)"aa-foot-hint aa-foot-key" },
            ],
        };

        var panel = new Div
        {
            Id = "agent-activity-panel",
            Ref = store.AgentActivityPanelRef,
            TabIndex = 0,
            Class = (ClassValue)"agent-activity-panel",
            OnPointerDown = e => e.StopPropagation(),
            OnClick = e => e.StopPropagation(),
            OnKeyDown = e =>
            {
                if (e.Key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
                {
                    e.PreventDefault();
                    e.StopPropagation();
                    store.CloseAgentActivity();
                    return;
                }
                if (store.HandleShortcut(e))
                {
                    e.PreventDefault();
                    e.StopPropagation();
                }
            },
            Children = [head, body, foot],
        };
        panel.Attributes["role"] = "dialog";
        panel.Attributes["aria-modal"] = "true";
        panel.Attributes["aria-label"] = Awaf.Core.Loc.T("AI 活动");

        return new Div
        {
            Id = "agent-activity-overlay",
            Class = (ClassValue)(ThemeRuntime.ScopeClass(store) + " overlay-layer agent-activity-backdrop"),
            OnPointerDown = _ => store.CloseAgentActivity(),
            Children = [panel],
        };
    }

    static Node BuildPeriodButtons(AwafStore store, string currentPeriod)
    {
        var group = new Div { Class = (ClassValue)"aa-periods" };
        group.Attributes["role"] = "group";
        group.Attributes["aria-label"] = Awaf.Core.Loc.T("统计时间段");
        foreach (string period in AgentActivityPeriods.All)
        {
            bool active = string.Equals(period, currentPeriod, StringComparison.Ordinal);
            string captured = period;
            var button = Ui.Button("agent-activity-period-" + period, AgentActivityDisplay.PeriodButtonLabel(period), e =>
            {
                e.StopPropagation();
                store.SetAgentActivityPeriod(captured);
            }, "btn sm aa-period-btn" + (active ? " is-active" : ""), tooltip: Awaf.Core.Loc.T("统计") + AgentActivityPeriods.Label(period));
            button.Attributes["aria-pressed"] = active ? "true" : "false";
            group.Children.Add(button);
        }
        return group;
    }

    static Node BuildCards(AgentActivitySnapshot snapshot)
    {
        var totals = snapshot.Totals;
        var grid = new Div { Id = "agent-activity-cards", Class = (ClassValue)"aa-cards" };
        grid.Children.Add(BuildCard(Awaf.Core.Loc.T("总调用"), totals.Calls.ToString(CultureInfo.InvariantCulture), "aa-total-calls",
            Awaf.Core.Loc.T($"{totals.Clients} 个 AI · {totals.Tools} 个工具"), UiIcons.Sparkles));
        grid.Children.Add(BuildCard(Awaf.Core.Loc.T("搜索"), totals.Searches.ToString(CultureInfo.InvariantCulture), "aa-total-search",
            Awaf.Core.Loc.T($"读取 {totals.Reads} 次"), UiIcons.Search));
        grid.Children.Add(BuildCard(Awaf.Core.Loc.T("写入 / 删除"), (totals.Writes + totals.Deletes).ToString(CultureInfo.InvariantCulture), "aa-total-write",
            Awaf.Core.Loc.T($"写入 {totals.Writes} · 删除 {totals.Deletes}"), UiIcons.Pencil));
        grid.Children.Add(BuildCard(Awaf.Core.Loc.T("失败 / 拦截"), (totals.Failures + totals.Blocked).ToString(CultureInfo.InvariantCulture), "aa-total-errors",
            Awaf.Core.Loc.T($"失败 {totals.Failures} · 拦截 {totals.Blocked}") + (totals.DryRun > 0 ? $" · dry-run {totals.DryRun}" : ""), UiIcons.AlertCircle));
        grid.Children.Add(BuildCard(Awaf.Core.Loc.T("读写字节"), Formatting.Size(totals.BytesTotal), "aa-total-bytes",
            Awaf.Core.Loc.T($"读 {Formatting.Size(totals.BytesRead)} · 写 {Formatting.Size(totals.BytesWritten)}"), UiIcons.Database));
        grid.Children.Add(BuildCard(Awaf.Core.Loc.T("延迟"), "P50 " + AgentActivityDisplay.FormatMs(totals.P50Ms), "aa-total-latency",
            "P95 " + AgentActivityDisplay.FormatMs(totals.P95Ms), UiIcons.Clock));
        return grid;
    }

    static Node BuildCard(string label, string value, string valueId, string sub, SvgDocument icon)
    {
        return new Div
        {
            Class = (ClassValue)"aa-card",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"aa-card-top",
                    Children =
                    [
                        new Text(label) { Class = (ClassValue)"aa-card-label" },
                        new Div { Class = (ClassValue)"aa-card-icon", Children = [Ui.Glyph(icon, "13px")] },
                    ],
                },
                new Text(value) { Id = valueId, Class = (ClassValue)"aa-card-value" },
                new Text(sub) { Class = (ClassValue)"aa-card-sub" },
            ],
        };
    }

    static Node BuildSectionHead(string title, string count, string? hint, string? countId = null)
    {
        var head = new Div { Class = (ClassValue)"aa-section-head" };
        head.Children.Add(new Text(title) { Class = (ClassValue)"aa-section-title" });
        var countNode = new Text(count) { Class = (ClassValue)"aa-section-count" };
        if (countId is not null) countNode.Id = countId;
        head.Children.Add(countNode);
        if (!string.IsNullOrEmpty(hint)) head.Children.Add(new Text(hint) { Class = (ClassValue)"aa-section-hint" });
        return head;
    }

    static Node BuildTimeline(AgentActivitySnapshot snapshot)
    {
        bool hourly = snapshot.Period == AgentActivityPeriods.Last24Hours;
        var section = new Div { Class = (ClassValue)"aa-section" };
        section.Children.Add(BuildSectionHead(Awaf.Core.Loc.T("活动趋势"),
            snapshot.Timeline.Sum(b => b.Calls).ToString(CultureInfo.InvariantCulture),
            hourly ? Awaf.Core.Loc.T("按小时") : Awaf.Core.Loc.T("按天"), "aa-timeline-total"));
        var bars = new Div { Id = "aa-timeline", Class = (ClassValue)"aa-timeline" };
        bars.Attributes["role"] = "img";
        bars.Attributes["aria-label"] = Awaf.Core.Loc.T("AI 活动趋势");
        int maxCalls = snapshot.Timeline.Count == 0 ? 0 : snapshot.Timeline.Max(b => b.Calls);
        foreach (var bucket in snapshot.Timeline)
        {
            double ratio = maxCalls > 0 ? bucket.Calls / (double)maxCalls : 0;
            int heightPercent = bucket.Calls <= 0 ? 0 : Math.Max(8, (int)Math.Round(ratio * 100));
            var bar = new Div
            {
                Class = (ClassValue)("aa-bar" + (bucket.Calls == 0 ? " is-empty" : "") + (bucket.Failures > 0 || bucket.Blocked > 0 ? " has-issues" : "")),
                Style = bucket.Calls == 0 ? "height:2px;" : $"height:{heightPercent.ToString(CultureInfo.InvariantCulture)}%;",
            };
            bar.Attributes["title"] = Awaf.Core.Loc.T($"{bucket.Label} · {bucket.Calls} 次调用") +
                (bucket.Failures > 0 ? Awaf.Core.Loc.T($" · 失败 {bucket.Failures}") : "") +
                (bucket.Blocked > 0 ? Awaf.Core.Loc.T($" · 拦截 {bucket.Blocked}") : "") +
                (bucket.Writes + bucket.Deletes > 0 ? Awaf.Core.Loc.T($" · 写入 {bucket.Writes} / 删除 {bucket.Deletes}") : "");
            bars.Children.Add(new Div { Class = (ClassValue)"aa-bar-wrap", Children = [bar] });
        }
        section.Children.Add(bars);
        return section;
    }

    static Node BuildAgentsSection(AgentActivitySnapshot snapshot)
    {
        var section = new Div { Id = "agent-activity-agents-section", Class = (ClassValue)"aa-section" };
        section.Children.Add(BuildSectionHead(Awaf.Core.Loc.T("按 AI 统计"), snapshot.Clients.Count.ToString(CultureInfo.InvariantCulture),
            snapshot.Clients.Count > 0 ? Awaf.Core.Loc.T("按调用次数排序") : null, "aa-agent-count"));
        if (snapshot.Clients.Count == 0)
        {
            var empty = new Div
            {
                Id = "agent-activity-empty",
                Class = (ClassValue)"aa-empty",
                Children =
                [
                    Ui.Glyph(UiIcons.Sparkles, "22px", "aa-empty-icon"),
                    new Text(Awaf.Core.Loc.T("暂无 AI 调用记录")) { Class = (ClassValue)"aa-empty-title" },
                    new Text(Awaf.Core.Loc.T("在设置 → AI 集成与 MCP 一键接入后，AI 的搜索与文件操作会记录在这里（仅元数据，不含文件内容）")) { Class = (ClassValue)"aa-empty-sub" },
                ],
            };
            section.Children.Add(empty);
            return section;
        }

        var list = new Div { Id = "aa-agent-list", Class = (ClassValue)"aa-agent-list" };
        list.Attributes["role"] = "list";
        list.Attributes["aria-label"] = Awaf.Core.Loc.T("按 AI 统计");
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < snapshot.Clients.Count; i++)
            list.Children.Add(BuildAgentRow(snapshot.Clients[i], i, usedIds));
        section.Children.Add(list);
        return section;
    }

    static Node BuildAgentRow(AgentActivityClientStat stat, int index, HashSet<string> usedIds)
    {
        string baseId = "aa-agent-" + AgentActivityDisplay.SafeId(stat.Client);
        string id = baseId;
        if (!usedIds.Add(id)) id = baseId + "-" + index.ToString(CultureInfo.InvariantCulture);
        var row = new Div
        {
            Id = id,
            Key = "aa-agent:" + stat.Client,
            Class = (ClassValue)"aa-agent-row",
            Children =
            [
                new Div { Class = (ClassValue)"aa-agent-icon", Children = [Ui.Glyph(UiIcons.Sparkles, "15px")] },
                new Div
                {
                    Class = (ClassValue)"aa-agent-main",
                    Children =
                    [
                        new Div
                        {
                            Class = (ClassValue)"aa-agent-top",
                            Children =
                            [
                                new Text(stat.Client) { Class = (ClassValue)"aa-agent-name" },
                                new Text(stat.Calls.ToString(CultureInfo.InvariantCulture) + Awaf.Core.Loc.T(" 次调用")) { Class = (ClassValue)"aa-pill aa-agent-calls" },
                            ],
                        },
                        BuildChips(stat),
                        new Text(Awaf.Core.Loc.T($"P50 {AgentActivityDisplay.FormatMs(stat.P50Ms)} · P95 {AgentActivityDisplay.FormatMs(stat.P95Ms)} · 读 {Formatting.Size(stat.BytesRead)} / 写 {Formatting.Size(stat.BytesWritten)} · 共 {Formatting.Size(stat.Bytes)} · 最近 {AgentActivityDisplay.FormatTimestamp(stat.LastActiveUtc, includeDate: true)}"))
                        {
                            Class = (ClassValue)"aa-agent-meta",
                        },
                    ],
                },
            ],
        };
        row.Attributes["role"] = "listitem";
        row.Attributes["data-aa-client"] = stat.Client;
        row.Attributes["data-aa-index"] = index.ToString(CultureInfo.InvariantCulture);
        row.Attributes["aria-label"] = Awaf.Core.Loc.T($"{stat.Client}：{stat.Calls} 次调用，搜索 {stat.Searches}，读取 {stat.Reads}，写入 {stat.Writes}，删除 {stat.Deletes}，失败 {stat.Failures}，拦截 {stat.Blocked}");
        return row;
    }

    static Node BuildChips(AgentActivityClientStat stat)
    {
        var chips = new Div { Class = (ClassValue)"aa-agent-chips" };
        AddChip(chips, Awaf.Core.Loc.T("搜索"), stat.Searches);
        AddChip(chips, Awaf.Core.Loc.T("读取"), stat.Reads);
        AddChip(chips, Awaf.Core.Loc.T("写入"), stat.Writes);
        AddChip(chips, Awaf.Core.Loc.T("删除"), stat.Deletes);
        AddChip(chips, Awaf.Core.Loc.T("失败"), stat.Failures);
        AddChip(chips, Awaf.Core.Loc.T("拦截"), stat.Blocked);
        if (stat.DryRun > 0) AddChip(chips, "dry-run", stat.DryRun);
        return chips;
    }

    static void AddChip(Div parent, string label, int count)
    {
        parent.Children.Add(new Text($"{label} {count.ToString(CultureInfo.InvariantCulture)}")
        {
            Class = (ClassValue)("aa-agent-chip" + (count == 0 ? " is-zero" : "")),
        });
    }

    static Node BuildRecentSection(AgentActivitySnapshot snapshot)
    {
        var section = new Div { Id = "agent-activity-recent-section", Class = (ClassValue)"aa-section" };
        section.Children.Add(BuildSectionHead(Awaf.Core.Loc.T("最近调用"), snapshot.Recent.Count.ToString(CultureInfo.InvariantCulture),
            snapshot.TotalRecords > 0 ? Awaf.Core.Loc.T("最新在前 · 最多 100 条") : null, "aa-recent-count"));
        if (snapshot.Recent.Count == 0)
        {
            section.Children.Add(new Div
            {
                Id = "agent-activity-recent-empty",
                Class = (ClassValue)"aa-empty aa-empty-compact",
                Children =
                [
                    Ui.Glyph(UiIcons.Clock, "18px", "aa-empty-icon"),
                    new Text(Awaf.Core.Loc.T("暂无调用记录")) { Class = (ClassValue)"aa-empty-title" },
                    new Text(Awaf.Core.Loc.T("当前时间段内没有 AI 调用。")) { Class = (ClassValue)"aa-empty-sub" },
                ],
            });
            return section;
        }

        var list = new Div { Id = "aa-recent-list", Class = (ClassValue)"aa-recent-list" };
        list.Attributes["role"] = "list";
        list.Attributes["aria-label"] = Awaf.Core.Loc.T("最近调用");
        bool includeDate = snapshot.Period != AgentActivityPeriods.Last24Hours;
        for (int i = 0; i < snapshot.Recent.Count; i++)
            list.Children.Add(BuildEntryRow(snapshot.Recent[i], i, includeDate));
        section.Children.Add(list);
        return section;
    }

    static Node BuildEntryRow(AgentActivityEntry entry, int index, bool includeDate)
    {
        string statusLabel = AgentActivityDisplay.StatusLabel(entry.Success, entry.Blocked, entry.DryRun);
        string statusKey = AgentActivityDisplay.StatusKey(entry.Success, entry.Blocked, entry.DryRun);
        string time = AgentActivityDisplay.FormatTimestamp(entry.TimestampUtc, includeDate);
        var top = new Div { Class = (ClassValue)"aa-entry-top" };
        top.Children.Add(new Text(time) { Class = (ClassValue)"aa-entry-time" });
        top.Children.Add(new Text(entry.Client) { Class = (ClassValue)"aa-entry-client" });
        top.Children.Add(new Text(entry.Tool) { Class = (ClassValue)"aa-entry-tool" });
        top.Children.Add(new Text(AgentActivityDisplay.CategoryLabel(entry.Category)) { Class = (ClassValue)"aa-entry-cat" });
        top.Children.Add(new Text(statusLabel) { Class = (ClassValue)("aa-pill aa-entry-status aa-status-" + statusKey) });
        top.Children.Add(new Text(AgentActivityDisplay.FormatMs(entry.DurationMs)) { Class = (ClassValue)"aa-entry-duration" });

        var main = new Div { Class = (ClassValue)"aa-entry-main" };
        main.Children.Add(top);
        if (!string.IsNullOrWhiteSpace(entry.Query))
        {
            var query = new Text(Awaf.Core.Loc.T("查询：") + entry.Query) { Class = (ClassValue)"aa-entry-query" };
            query.Attributes["title"] = entry.Query!;
            main.Children.Add(query);
        }
        if (entry.Paths.Count > 0)
        {
            var path = new Text(Awaf.Core.Loc.T("路径：") + string.Join("  ·  ", entry.Paths)) { Class = (ClassValue)"aa-entry-path" };
            path.Attributes["title"] = string.Join("\n", entry.Paths);
            main.Children.Add(path);
        }

        var metaParts = new List<string>(4);
        if (entry.Count > 0) metaParts.Add(entry.Count.ToString(CultureInfo.InvariantCulture) + Awaf.Core.Loc.T(" 项"));
        if (entry.Bytes > 0) metaParts.Add(Formatting.Size(entry.Bytes));
        if (entry.DryRun) metaParts.Add(Awaf.Core.Loc.T("试运行"));
        if (!string.IsNullOrEmpty(entry.Operation) && !string.Equals(entry.Operation, "unknown", StringComparison.OrdinalIgnoreCase))
            metaParts.Add(Awaf.Core.Loc.T("操作：") + AgentActivityDisplay.OperationLabel(entry.Operation));
        if (metaParts.Count > 0)
            main.Children.Add(new Text(string.Join(" · ", metaParts)) { Class = (ClassValue)"aa-entry-meta" });

        if (!string.IsNullOrWhiteSpace(entry.Error))
        {
            var error = new Text(Awaf.Core.Loc.T("错误：") + entry.Error) { Class = (ClassValue)"aa-entry-error" };
            error.Attributes["title"] = entry.Error!;
            main.Children.Add(error);
        }

        var row = new Div
        {
            Id = "aa-entry-" + index.ToString(CultureInfo.InvariantCulture),
            Key = $"aa-entry:{index}:{entry.TimestampUtc.Ticks}:{entry.Tool}",
            Class = (ClassValue)("aa-entry-row status-" + statusKey),
            Children =
            [
                new Div
                {
                    Class = (ClassValue)("aa-entry-icon status-" + statusKey),
                    Children = [Ui.Glyph(AgentActivityDisplay.StatusIcon(entry.Success, entry.Blocked, entry.DryRun), "14px")],
                },
                main,
            ],
        };
        row.Attributes["role"] = "listitem";
        row.Attributes["aria-label"] = $"{time} · {entry.Client} · {entry.Tool} · {statusLabel}";
        return row;
    }
}
