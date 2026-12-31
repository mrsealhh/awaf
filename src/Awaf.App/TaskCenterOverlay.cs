using System.Globalization;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Small presentation helpers shared by the status bar chip and the Task Center overlay.</summary>
public static class TaskDisplay
{
    public static string StatusLabel(OperationTaskStatus status) => status switch
    {
        OperationTaskStatus.Queued => Awaf.Core.Loc.T("排队中"),
        OperationTaskStatus.Running => Awaf.Core.Loc.T("进行中"),
        OperationTaskStatus.Paused => Awaf.Core.Loc.T("已暂停"),
        OperationTaskStatus.Cancelling => Awaf.Core.Loc.T("正在取消"),
        OperationTaskStatus.Completed => Awaf.Core.Loc.T("已完成"),
        OperationTaskStatus.Failed => Awaf.Core.Loc.T("失败"),
        OperationTaskStatus.Cancelled => Awaf.Core.Loc.T("已取消"),
        _ => "",
    };

    public static string StatusKey(OperationTaskStatus status) => status.ToString().ToLowerInvariant();

    /// <summary>Short status line used in the compact status-bar chip.</summary>
    public static string ChipLabel(TaskState task) => task.Status switch
    {
        OperationTaskStatus.Queued => Awaf.Core.Loc.T("排队中"),
        OperationTaskStatus.Paused => Awaf.Core.Loc.T("已暂停"),
        OperationTaskStatus.Cancelling => Awaf.Core.Loc.T("正在取消"),
        _ => task.Label,
    };

    /// <summary>Headline shown on an active/queued Task Center row.</summary>
    public static string Headline(TaskState task) => task.Status switch
    {
        OperationTaskStatus.Queued => string.IsNullOrEmpty(task.KindLabel) ? task.Label : task.KindLabel + Awaf.Core.Loc.T(" · 排队中"),
        OperationTaskStatus.Paused => (string.IsNullOrEmpty(task.KindLabel) ? task.Label : task.KindLabel) + Awaf.Core.Loc.T(" · 已暂停"),
        OperationTaskStatus.Cancelling => (string.IsNullOrEmpty(task.KindLabel) ? task.Label : task.KindLabel) + Awaf.Core.Loc.T(" · 正在取消"),
        _ => task.Label,
    };

    public static string HistoryTitle(TaskState task) =>
        string.IsNullOrEmpty(task.KindLabel) ? task.Label : task.KindLabel;

    public static string Metrics(TaskState task)
    {
        if (task.KindLabel is "复制" or "移动" or "解压" or "Copy" or "Move" or "Extract")
        {
            if (task.BytesTotal > 0) return $"{Formatting.Size(task.BytesDone)} / {Formatting.Size(task.BytesTotal)}";
            if (task.BytesDone > 0) return Formatting.Size(task.BytesDone);
        }
        if (task.Total > 0) return Awaf.Core.Loc.T($"{task.Completed}/{task.Total} 项");
        return "";
    }

    public static string Clock(DateTime value) => value.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
}

/// <summary>
/// Compact Task Center overlay: active/queued operations with pause/resume/cancel controls plus a bounded
/// history of completed, failed and cancelled tasks with retry. Opened with Ctrl+Shift+J or the status bar.
/// </summary>
public sealed class TaskCenterOverlay : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        if (!store.TaskCenterOpen.Value) return new Div();
        _ = store.TasksVersion.Value;
        _ = store.KeymapVersion.Value;

        var active = store.ActiveTasks;
        var history = store.TaskHistory;
        int queued = store.QueuedTaskCount;
        int paused = store.PausedTaskCount;
        bool canPauseAny = active.Any(t => t.Status == OperationTaskStatus.Running);
        bool canResumeAny = paused > 0 || store.IsQueuePausedAll;

        string summary = active.Count == 0
            ? (history.Count == 0 ? Awaf.Core.Loc.T("暂无任务记录") : Awaf.Core.Loc.T($"空闲 · {history.Count} 条历史记录"))
            : Awaf.Core.Loc.T($"{active.Count} 个任务 · {queued} 排队 · {paused} 已暂停 · {history.Count} 条历史");

        var head = new Div
        {
            Class = (ClassValue)"tc-head",
            Children =
            [
                new Div { Class = (ClassValue)"tc-head-icon", Children = [Ui.Glyph(UiIcons.Clock, "18px")] },
                new Div
                {
                    Class = (ClassValue)"tc-head-text",
                    Children =
                    [
                        new Text(Awaf.Core.Loc.T("任务中心")) { Class = (ClassValue)"tc-title" },
                        new Text(summary) { Class = (ClassValue)"tc-sub", Id = "task-center-summary" },
                    ],
                },
                new Div { Class = (ClassValue)"flex-spacer" },
                Ui.Button("task-center-pause-all", Awaf.Core.Loc.T("全部暂停"), e =>
                {
                    e.StopPropagation();
                    store.PauseAll();
                }, "btn sm tc-head-btn", disabled: !canPauseAny, tooltip: Awaf.Core.Loc.T("暂停所有正在进行的任务")),
                Ui.Button("task-center-resume-all", Awaf.Core.Loc.T("全部继续"), e =>
                {
                    e.StopPropagation();
                    store.ResumeAll();
                }, "btn sm tc-head-btn", disabled: !canResumeAny, tooltip: Awaf.Core.Loc.T("继续所有已暂停的任务")),
                Ui.Button("task-center-clear-finished", Awaf.Core.Loc.T("清除已完成"), e =>
                {
                    e.StopPropagation();
                    store.ClearFinishedTasks();
                }, "btn sm tc-head-btn", disabled: history.Count == 0, tooltip: Awaf.Core.Loc.T("清除已完成、失败和已取消的历史记录")),
                Ui.IconButton("task-center-close", UiIcons.Close, Awaf.Core.Loc.T("关闭任务中心 (Esc)"), e =>
                {
                    e.StopPropagation();
                    store.CloseTaskCenter();
                }, "icon-btn tc-close", size: "15px"),
            ],
        };

        var body = new Div { Class = (ClassValue)"tc-body" };
        body.Attributes["role"] = "list";
        body.Attributes["aria-label"] = Awaf.Core.Loc.T("任务列表");
        if (active.Count > 0)
        {
            body.Children.Add(BuildSectionHeader(Awaf.Core.Loc.T("进行中与排队"), $"{active.Count}", "active"));
            foreach (var task in active) body.Children.Add(BuildActiveRow(store, task));
        }
        else
        {
            body.Children.Add(new Div
            {
                Class = (ClassValue)"tc-empty",
                Children =
                [
                    Ui.Glyph(UiIcons.CheckCircle, "22px", "tc-empty-icon"),
                    new Text(Awaf.Core.Loc.T("当前没有正在进行的任务")) { Class = (ClassValue)"tc-empty-title" },
                    new Text(Awaf.Core.Loc.T($"复制、移动、删除或解压文件时，任务会出现在这里；可按 {store.EffectiveShortcutDisplay("task-center")} 随时打开。")) { Class = (ClassValue)"tc-empty-sub" },
                ],
            });
        }

        if (history.Count > 0)
        {
            body.Children.Add(BuildSectionHeader(Awaf.Core.Loc.T("历史记录"), $"{history.Count}", "history"));
            foreach (var task in history) body.Children.Add(BuildHistoryRow(store, task));
        }

        var foot = new Div
        {
            Class = (ClassValue)"tc-foot",
            Children =
            [
                new Text(store.EffectiveShortcutDisplay("task-center") + Awaf.Core.Loc.T(" 打开 / 关闭")) { Class = (ClassValue)"tc-foot-hint" },
                new Div { Class = (ClassValue)"flex-spacer" },
                new Text(Awaf.Core.Loc.T("暂停会在数据块之间停止磁盘读写，继续后从原位置恢复")) { Class = (ClassValue)"tc-foot-hint" },
                new Text(Awaf.Core.Loc.T("Esc 关闭")) { Class = (ClassValue)"tc-foot-hint tc-foot-key" },
            ],
        };

        var taskPanel = new Div
        {
            Id = "task-center-panel",
            Class = (ClassValue)"tc-panel",
            OnPointerDown = e => e.StopPropagation(),
            OnClick = e => e.StopPropagation(),
            OnKeyDown = e =>
            {
                // Portal surfaces live outside app-root, so focused Task Center buttons need a local key route.
                if (store.HandleShortcut(e))
                {
                    e.PreventDefault();
                    e.StopPropagation();
                }
            },
            Children = [head, body, foot],
        };
        taskPanel.Attributes["role"] = "dialog";
        taskPanel.Attributes["aria-modal"] = "true";
        taskPanel.Attributes["aria-label"] = Awaf.Core.Loc.T("任务中心");
        return new Div
        {
            Id = "task-center-overlay",
            Class = (ClassValue)(ThemeRuntime.ScopeClass(store) + " overlay-layer tc-backdrop"),
            OnPointerDown = _ => store.CloseTaskCenter(),
            Children = [taskPanel],
        };
    }

    static Node BuildSectionHeader(string title, string count, string kind)
    {
        return new Div
        {
            Class = (ClassValue)("tc-section tc-section-" + kind),
            Children =
            [
                new Text(title) { Class = (ClassValue)"tc-section-title" },
                new Text(count) { Class = (ClassValue)"tc-section-count" },
            ],
        };
    }

    static Node BuildActiveRow(AwafStore store, TaskState task)
    {
        string key = TaskDisplay.StatusKey(task.Status);
        int percent = (int)Math.Round(Math.Clamp(task.Fraction, 0, 1) * 100);
        string percentText = task.Indeterminate ? Awaf.Core.Loc.T("准备中") : $"{percent}%";

        var actions = new Div { Class = (ClassValue)"tc-row-actions" };
        if (task.Status == OperationTaskStatus.Running)
        {
            actions.Children.Add(Ui.IconButton("task-center-pause-" + task.Id, UiIcons.Pause, Awaf.Core.Loc.T("暂停任务"), e =>
            {
                e.StopPropagation();
                store.PauseTask(task.Id);
            }, "icon-btn tc-action", size: "13px"));
        }
        else if (task.Status == OperationTaskStatus.Paused)
        {
            actions.Children.Add(Ui.IconButton("task-center-resume-" + task.Id, UiIcons.Play, Awaf.Core.Loc.T("继续任务"), e =>
            {
                e.StopPropagation();
                store.ResumeTask(task.Id);
            }, "icon-btn tc-action tc-action-resume", size: "13px"));
        }
        actions.Children.Add(Ui.IconButton("task-center-cancel-" + task.Id, UiIcons.Close,
            task.Status == OperationTaskStatus.Queued ? Awaf.Core.Loc.T("取消排队") : Awaf.Core.Loc.T("取消任务"), e =>
            {
                e.StopPropagation();
                store.CancelTask(task.Id);
            }, "icon-btn tc-action tc-action-danger", disabled: task.Status == OperationTaskStatus.Cancelling, size: "13px"));

        var progressFill = new Div
        {
            Class = (ClassValue)"tc-fill",
            Style = task.Indeterminate ? "width:35%;" : $"width:{percent}%;",
        };
        var track = new Div
        {
            Class = (ClassValue)("tc-track" + (task.Indeterminate ? " is-indeterminate" : "")),
            Children = [progressFill],
        };
        track.Attributes["role"] = "progressbar";
        track.Attributes["aria-valuemin"] = "0";
        track.Attributes["aria-valuemax"] = "100";
        track.Attributes["aria-valuenow"] = task.Indeterminate ? "0" : percent.ToString(CultureInfo.InvariantCulture);
        track.Attributes["aria-label"] = TaskDisplay.Headline(task);

        string detail = task.Detail;
        if (task.Status == OperationTaskStatus.Queued && string.IsNullOrWhiteSpace(detail)) detail = Awaf.Core.Loc.T("等待当前任务完成");
        string metaLine = string.IsNullOrEmpty(task.KindLabel) ? detail : (detail.Length > 0 ? $"{task.KindLabel} · {detail}" : task.KindLabel);

        var activeRow = new Div
        {
            Id = "task-center-row-" + task.Id,
            Key = "tc-active:" + task.Id,
            Class = (ClassValue)("tc-row status-" + key),
            Children =
            [
                new Div { Class = (ClassValue)("tc-status-icon status-" + key), Children = [Ui.Glyph(StatusGlyph(task.Status), "15px")] },
                new Div
                {
                    Class = (ClassValue)"tc-row-main",
                    Children =
                    [
                        new Div
                        {
                            Class = (ClassValue)"tc-row-top",
                            Children =
                            [
                                new Text(TaskDisplay.Headline(task)) { Class = (ClassValue)"tc-row-title", Id = "task-center-title-" + task.Id },
                                new Text(TaskDisplay.StatusLabel(task.Status)) { Class = (ClassValue)"tc-pill", Id = "task-center-status-" + task.Id },
                                new Div { Class = (ClassValue)"flex-spacer" },
                                new Text(percentText) { Class = (ClassValue)"tc-percent", Id = "task-center-percent-" + task.Id },
                                actions,
                            ],
                        },
                        new Text(metaLine) { Class = (ClassValue)"tc-row-meta" },
                        track,
                    ],
                },
            ],
        };
        activeRow.Attributes["role"] = "listitem";
        activeRow.Attributes["aria-label"] = TaskDisplay.Headline(task) + " · " + TaskDisplay.StatusLabel(task.Status);
        return activeRow;
    }

    static Node BuildHistoryRow(AwafStore store, TaskState task)
    {
        string key = TaskDisplay.StatusKey(task.Status);
        var actions = new Div { Class = (ClassValue)"tc-row-actions" };
        if (task.CanRetry)
        {
            actions.Children.Add(Ui.IconButton("task-center-retry-" + task.Id, UiIcons.RotateCcw,
                task.RetryCount > 0 ? Awaf.Core.Loc.T("再次重试") : Awaf.Core.Loc.T("重试任务"), e =>
                {
                    e.StopPropagation();
                    store.RetryTask(task.Id);
                }, "icon-btn tc-action tc-action-retry", size: "13px"));
        }

        string summary = string.IsNullOrWhiteSpace(task.Summary) ? (task.Status == OperationTaskStatus.Cancelled ? Awaf.Core.Loc.T("已取消") : "—") : task.Summary;
        string metrics = TaskDisplay.Metrics(task);
        DateTime start = task.StartedAt ?? task.CreatedAt;
        DateTime end = task.FinishedAt ?? DateTime.Now;
        string meta = Awaf.Core.Loc.T($"耗时 {Formatting.Duration(task.Duration)}");
        if (metrics.Length > 0) meta += " · " + metrics;
        meta += $" · {TaskDisplay.Clock(start)} → {TaskDisplay.Clock(end)}";
        if (task.RetryCount > 0) meta += Awaf.Core.Loc.T($" · 已重试 {task.RetryCount} 次");

        var summaryText = new Div
        {
            Class = (ClassValue)"tc-row-main",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"tc-row-top",
                    Children =
                    [
                        new Text(TaskDisplay.HistoryTitle(task)) { Class = (ClassValue)"tc-row-title" },
                        new Text(TaskDisplay.StatusLabel(task.Status)) { Class = (ClassValue)"tc-pill", Id = "task-center-history-status-" + task.Id },
                        new Div { Class = (ClassValue)"flex-spacer" },
                        actions,
                    ],
                },
                new Text(summary) { Class = (ClassValue)"tc-history-summary" },
                new Text(meta) { Class = (ClassValue)"tc-row-meta" },
            ],
        };
        if (task.Errors.Count > 0) summaryText.Attributes["title"] = string.Join("\n", task.Errors);
        var children = new NodeList
        {
            new Div { Class = (ClassValue)("tc-status-icon status-" + key), Children = [Ui.Glyph(StatusGlyph(task.Status), "15px")] },
            summaryText,
        };
        var historyRow = new Div
        {
            Id = "task-center-history-" + task.Id,
            Key = "tc-history:" + task.Id,
            Class = (ClassValue)("tc-row tc-history-row status-" + key),
            Children = children,
        };
        historyRow.Attributes["role"] = "listitem";
        historyRow.Attributes["aria-label"] = TaskDisplay.HistoryTitle(task) + " · " + TaskDisplay.StatusLabel(task.Status);
        return historyRow;
    }

    static AwAUI.Svg.SvgDocument StatusGlyph(OperationTaskStatus status) => status switch
    {
        OperationTaskStatus.Queued => UiIcons.Clock,
        OperationTaskStatus.Running => UiIcons.Refresh,
        OperationTaskStatus.Paused => UiIcons.Pause,
        OperationTaskStatus.Cancelling => UiIcons.Close,
        OperationTaskStatus.Completed => UiIcons.CheckCircle,
        OperationTaskStatus.Failed => UiIcons.AlertCircle,
        OperationTaskStatus.Cancelled => UiIcons.Close,
        _ => UiIcons.InfoCircle,
    };
}
