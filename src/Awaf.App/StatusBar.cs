using System.Globalization;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Bottom status row: item & selection summary, clipboard state, and background task progress.</summary>
public sealed class StatusBarView : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        _ = store.ActiveTab.Value;
        _ = store.TabsVersion.Value;
        _ = store.Listing.Value;
        _ = store.Search.Value;
        _ = store.Filter.Value;
        _ = store.SelectionVersion.Value;
        _ = store.ClipboardVersion.Value;
        _ = store.TasksVersion.Value;
        _ = store.UndoVersion.Value;
        _ = store.RedoVersion.Value;
        _ = store.HistoryVersion.Value;
        _ = store.ShowHidden.Value;
        _ = store.Watching.Value;
        _ = store.KeymapVersion.Value;

        var left = new Div { Class = (ClassValue)"status-left" };
        if (store.IsHome)
        {
            left.Children.Add(new Text(Awaf.Core.Loc.T("主页")) { Class = (ClassValue)"status-strong" });
            left.Children.Add(new Text(Awaf.Core.Loc.T("· 从收藏或驱动器开始浏览")) { Class = (ClassValue)"status-text" });
        }
        else
        {
            var search = store.Search.Value;
            var listing = store.Listing.Value;
            if (search is not null)
            {
                if (search.Running)
                {
                    left.Children.Add(new Text(Awaf.Core.Loc.T("正在搜索")) { Class = (ClassValue)"status-strong" });
                    left.Children.Add(new Text("“" + search.Query + "”…") { Class = (ClassValue)"status-text" });
                }
                else
                {
                    int hits = search.Outcome?.Hits.Count ?? 0;
                    left.Children.Add(new Text(Awaf.Core.Loc.T($"{Formatting.Count(hits)} 个结果")) { Class = (ClassValue)"status-strong" });
                    left.Children.Add(new Text(Awaf.Core.Loc.T($"· 搜索 “{search.Query}”")) { Class = (ClassValue)"status-text" });
                }
            }
            else if (listing.Loading)
            {
                left.Children.Add(new Text(Awaf.Core.Loc.T("正在读取文件夹…")) { Class = (ClassValue)"status-text" });
            }
            else if (!listing.Success)
            {
                left.Children.Add(new Text(Awaf.Core.Loc.T("无法访问此文件夹")) { Class = (ClassValue)"status-strong" });
            }
            else
            {
                int total = listing.Entries.Count;
                string itemText = store.Filter.Peek().Length > 0
                    ? Awaf.Core.Loc.T($"{Formatting.Count(total)} 项（共 {Formatting.Count(listing.AllEntries.Count)} 项，筛选 “{store.Filter.Peek()}”）")
                    : Awaf.Core.Loc.T($"{Formatting.Count(total)} 项");
                left.Children.Add(new Text(itemText) { Class = (ClassValue)"status-strong" });
                if (listing.HiddenCount > 0 && !store.ShowHidden.Peek())
                    left.Children.Add(new Text(Awaf.Core.Loc.T($"· 隐藏 {listing.HiddenCount} 项")) { Class = (ClassValue)"status-text" });

                var selected = store.SelectedEntries();
                if (selected.Count > 0)
                {
                    long selectedBytes = 0;
                    int files = 0;
                    foreach (var entry in selected)
                    {
                        if (!entry.IsDirectory) { selectedBytes += entry.Size; files++; }
                    }
                    string sel = selected.Count == 1
                        ? Awaf.Core.Loc.T("已选 1 项")
                        : Awaf.Core.Loc.T($"已选 {selected.Count} 项");
                    if (files > 0) sel += $" · {Formatting.Size(selectedBytes)}";
                    left.Children.Add(new Div { Class = (ClassValue)"status-dot" });
                    left.Children.Add(new Text(sel) { Class = (ClassValue)"status-selected" });
                }
            }
        }

        var middle = new Div { Class = (ClassValue)"status-middle" };
        var clip = store.Clipboard;
        if (clip is not null)
        {
            middle.Children.Add(new Div
            {
                Class = (ClassValue)"clip-chip",
                Children =
                [
                    Ui.Glyph(clip.Cut ? UiIcons.Scissors : UiIcons.Copy, "12px"),
                    new Text(clip.Label) { Class = (ClassValue)"clip-text" },
                    Ui.IconButton("clip-clear", UiIcons.Close, Awaf.Core.Loc.T("清空剪贴板"), _ => store.ClearClipboard(), "icon-btn clip-clear-btn", size: "11px"),
                ],
            });
        }
        if (store.CanUndo)
        {
            var undo = new Div
            {
                Id = "status-undo",
                Class = (ClassValue)"clip-chip undo-chip",
                OnClick = e =>
                {
                    e.StopPropagation();
                    _ = store.UndoAsync();
                },
                Children =
                [
                    Ui.Glyph(UiIcons.Undo, "12px"),
                    new Text(Awaf.Core.Loc.T("撤销：") + store.UndoLabel) { Class = (ClassValue)"clip-text" },
                    new Text(store.EffectiveShortcut("undo")) { Class = (ClassValue)"clip-kbd" },
                ],
            };
            undo.Attributes["title"] = Awaf.Core.Loc.T("撤销：") + store.UndoLabel + " (" + store.EffectiveShortcutDisplay("undo") + ")";
            middle.Children.Add(undo);
        }
        if (store.CanRedo)
        {
            var redo = new Div
            {
                Id = "status-redo",
                Class = (ClassValue)"clip-chip redo-chip",
                OnClick = e =>
                {
                    e.StopPropagation();
                    _ = store.RedoAsync();
                },
                Children =
                [
                    Ui.Glyph(UiIcons.Redo, "12px"),
                    new Text(Awaf.Core.Loc.T("重做：") + store.RedoLabel) { Class = (ClassValue)"clip-text" },
                    new Text(store.EffectiveShortcut("redo")) { Class = (ClassValue)"clip-kbd" },
                ],
            };
            redo.Attributes["title"] = Awaf.Core.Loc.T("重做：") + store.RedoLabel + " (" + store.EffectiveShortcutDisplay("redo") + ")";
            middle.Children.Add(redo);
        }

        var right = new Div { Class = (ClassValue)"status-right" };
        var tasks = store.ActiveTasks;
        if (tasks.Count > 0)
        {
            var task = tasks.FirstOrDefault(t => t.Status == OperationTaskStatus.Running)
                ?? tasks.FirstOrDefault(t => t.Status == OperationTaskStatus.Paused)
                ?? tasks.FirstOrDefault(t => t.Status == OperationTaskStatus.Cancelling)
                ?? tasks[0];
            bool paused = task.Status == OperationTaskStatus.Paused;
            bool queuedOnly = task.Status == OperationTaskStatus.Queued;
            bool cancelling = task.Status == OperationTaskStatus.Cancelling;
            int queuedCount = tasks.Count(t => t.Status == OperationTaskStatus.Queued);
            int pausedCount = tasks.Count(t => t.Status == OperationTaskStatus.Paused);
            var taskChildren = new NodeList();
            if (paused) taskChildren.Add(new Div { Class = (ClassValue)"task-paused-icon", Children = [Ui.Glyph(UiIcons.Pause, "11px")] });
            else if (queuedOnly) taskChildren.Add(new Div { Class = (ClassValue)"task-queued-dot" });
            else taskChildren.Add(new Div { Class = (ClassValue)"task-spinner" });
            taskChildren.Add(new Text(TaskDisplay.ChipLabel(task)) { Class = (ClassValue)"task-label", Id = "task-label-" + task.Id });
            if (!string.IsNullOrWhiteSpace(task.Detail))
                taskChildren.Add(new Text(task.Detail) { Class = (ClassValue)"task-detail" });
            if (!task.Indeterminate && !queuedOnly)
            {
                int percent = (int)Math.Round(Math.Clamp(task.Fraction, 0, 1) * 100);
                var taskTrack = new Div
                {
                    Class = (ClassValue)("task-track" + (paused ? " is-paused" : "")),
                    Children = [new Div { Class = (ClassValue)"task-fill", Style = $"width:{percent}%;" }],
                };
                taskTrack.Attributes["role"] = "progressbar";
                taskTrack.Attributes["aria-valuemin"] = "0";
                taskTrack.Attributes["aria-valuemax"] = "100";
                taskTrack.Attributes["aria-valuenow"] = percent.ToString(CultureInfo.InvariantCulture);
                taskTrack.Attributes["aria-label"] = TaskDisplay.ChipLabel(task);
                taskChildren.Add(taskTrack);
            }
            if (task.Status == OperationTaskStatus.Running)
            {
                taskChildren.Add(Ui.IconButton("task-pause-" + task.Id, UiIcons.Pause, Awaf.Core.Loc.T("暂停任务"), e =>
                {
                    e.StopPropagation();
                    store.PauseTask(task.Id);
                }, "icon-btn task-pause", size: "11px"));
            }
            else if (paused)
            {
                taskChildren.Add(Ui.IconButton("task-resume-" + task.Id, UiIcons.Play, Awaf.Core.Loc.T("继续任务"), e =>
                {
                    e.StopPropagation();
                    store.ResumeTask(task.Id);
                }, "icon-btn task-pause task-resume", size: "11px"));
            }
            taskChildren.Add(Ui.IconButton("task-cancel-" + task.Id, UiIcons.Close,
                queuedOnly ? Awaf.Core.Loc.T("取消排队") : Awaf.Core.Loc.T("取消操作"), e =>
                {
                    e.StopPropagation();
                    store.CancelTask(task.Id);
                }, "icon-btn task-cancel", disabled: cancelling, size: "11px"));
            int others = tasks.Count - 1;
            if (others > 0)
            {
                var parts = new List<string>();
                if (queuedCount > 0) parts.Add(Awaf.Core.Loc.T($"{queuedCount} 排队"));
                if (pausedCount > 0 && !paused) parts.Add(Awaf.Core.Loc.T($"{pausedCount} 已暂停"));
                int otherActive = others - queuedCount - pausedCount;
                if (otherActive > 0) parts.Add($"+{otherActive}");
                if (parts.Count > 0)
                    taskChildren.Add(new Text(string.Join(" · ", parts)) { Class = (ClassValue)"task-more", Id = "task-more" });
            }
            var chip = new Div
            {
                Id = "task-chip-" + task.Id,
                Class = (ClassValue)("task-chip" + (paused ? " is-paused" : "") + (queuedOnly ? " is-queued" : "")),
                OnClick = e =>
                {
                    e.StopPropagation();
                    store.OpenTaskCenter();
                },
                Children = taskChildren,
            };
            chip.Attributes["title"] = Awaf.Core.Loc.T("打开任务中心 (") + store.EffectiveShortcutDisplay("task-center") + ")";
            right.Children.Add(chip);
        }
        else
        {
            if (store.Watching.Value && !store.IsHome)
            {
                right.Children.Add(new Div
                {
                    Id = "watch-chip",
                    Class = (ClassValue)"watch-chip",
                    Children =
                    [
                        new Div { Class = (ClassValue)"watch-dot" },
                        new Text(Awaf.Core.Loc.T("实时同步")) { Class = (ClassValue)"watch-text" },
                    ],
                });
            }
            right.Children.Add(new Text(store.EffectiveShortcutCompact("quick-look") + Awaf.Core.Loc.T(" 快速预览")) { Class = (ClassValue)"status-hint" });
            right.Children.Add(new Div { Class = (ClassValue)"status-dot" });
            right.Children.Add(new Text(store.EffectiveShortcutCompact("palette") + Awaf.Core.Loc.T(" 命令")) { Class = (ClassValue)"status-hint" });
        }
        var historyCount = store.HistoryEntries.Count;
        right.Children.Add(Ui.IconTextButton("quick-search-btn", UiIcons.Search, Awaf.Core.Loc.T("快速搜索"),
            e =>
            {
                e.StopPropagation();
                store.ToggleQuickSearch();
            },
            "btn sm quick-search-btn" + (store.QuickSearchOpen.Value ? " has-active" : ""),
            tooltip: Awaf.Core.Loc.T("全局快速搜索 (") + store.EffectiveShortcutDisplay("quick-search") + ")", iconSize: "12px"));
        right.Children.Add(Ui.IconTextButton("history-btn", UiIcons.History,
            historyCount > 0 ? Awaf.Core.Loc.T($"历史 {historyCount}") : Awaf.Core.Loc.T("历史"),
            e =>
            {
                e.StopPropagation();
                store.ToggleHistory();
            },
            "btn sm history-btn" + (store.HistoryOpen.Value ? " has-active" : ""),
            tooltip: Awaf.Core.Loc.T("操作历史 (") + store.EffectiveShortcutDisplay("history") + ")", iconSize: "12px"));
        right.Children.Add(Ui.IconTextButton("task-center-btn", UiIcons.Clock,
            tasks.Count > 0 ? Awaf.Core.Loc.T($"任务 {tasks.Count}") : Awaf.Core.Loc.T("任务"),
            e =>
            {
                e.StopPropagation();
                store.ToggleTaskCenter();
            },
            "btn sm task-center-btn" + (tasks.Count > 0 ? " has-active" : ""),
            tooltip: Awaf.Core.Loc.T("任务中心 (") + store.EffectiveShortcutDisplay("task-center") + ")", iconSize: "12px"));

        var statusbar = new Div { Class = (ClassValue)"statusbar", Children = [left, new Div { Class = (ClassValue)"flex-spacer" }, middle, right] };
        statusbar.Attributes["role"] = "status";
        statusbar.Attributes["aria-live"] = "polite";
        statusbar.Attributes["aria-label"] = Awaf.Core.Loc.T("状态栏");
        return statusbar;
    }
}
