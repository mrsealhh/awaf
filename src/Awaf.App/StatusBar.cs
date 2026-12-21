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
        _ = store.ShowHidden.Value;
        _ = store.Watching.Value;

        var left = new Div { Class = (ClassValue)"status-left" };
        if (store.IsHome)
        {
            left.Children.Add(new Text("主页") { Class = (ClassValue)"status-strong" });
            left.Children.Add(new Text("· 从收藏或驱动器开始浏览") { Class = (ClassValue)"status-text" });
        }
        else
        {
            var search = store.Search.Value;
            var listing = store.Listing.Value;
            if (search is not null)
            {
                if (search.Running)
                {
                    left.Children.Add(new Text("正在搜索") { Class = (ClassValue)"status-strong" });
                    left.Children.Add(new Text("“" + search.Query + "”…") { Class = (ClassValue)"status-text" });
                }
                else
                {
                    int hits = search.Outcome?.Hits.Count ?? 0;
                    left.Children.Add(new Text($"{Formatting.Count(hits)} 个结果") { Class = (ClassValue)"status-strong" });
                    left.Children.Add(new Text($"· 搜索 “{search.Query}”") { Class = (ClassValue)"status-text" });
                }
            }
            else if (listing.Loading)
            {
                left.Children.Add(new Text("正在读取文件夹…") { Class = (ClassValue)"status-text" });
            }
            else if (!listing.Success)
            {
                left.Children.Add(new Text("无法访问此文件夹") { Class = (ClassValue)"status-strong" });
            }
            else
            {
                int total = listing.Entries.Count;
                string itemText = store.Filter.Peek().Length > 0
                    ? $"{Formatting.Count(total)} 项（共 {Formatting.Count(listing.AllEntries.Count)} 项，筛选 “{store.Filter.Peek()}”）"
                    : $"{Formatting.Count(total)} 项";
                left.Children.Add(new Text(itemText) { Class = (ClassValue)"status-strong" });
                if (listing.HiddenCount > 0 && !store.ShowHidden.Peek())
                    left.Children.Add(new Text($"· 隐藏 {listing.HiddenCount} 项") { Class = (ClassValue)"status-text" });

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
                        ? "已选 1 项"
                        : $"已选 {selected.Count} 项";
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
                    Ui.IconButton("clip-clear", UiIcons.Close, "清空 Awaf 剪贴板", _ => store.ClearClipboard(), "icon-btn clip-clear-btn", size: "11px"),
                ],
            });
        }
        else if (store.CanUndo)
        {
            middle.Children.Add(new Div
            {
                Class = (ClassValue)"clip-chip undo-chip",
                OnClick = __ => _ = store.UndoAsync(),
                Children =
                [
                    Ui.Glyph(UiIcons.Undo, "12px"),
                    new Text("撤销：" + store.UndoLabel) { Class = (ClassValue)"clip-text" },
                    new Text("Ctrl+Z") { Class = (ClassValue)"clip-kbd" },
                ],
            });
        }

        var right = new Div { Class = (ClassValue)"status-right" };
        var tasks = store.ActiveTasks;
        if (tasks.Count > 0)
        {
            var task = tasks[0];
            var taskChildren = new NodeList
            {
                new Div { Class = (ClassValue)"task-spinner" },
                new Text(task.Label) { Class = (ClassValue)"task-label" },
                new Text(task.Detail) { Class = (ClassValue)"task-detail" },
            };
            if (!task.Indeterminate)
            {
                int percent = (int)Math.Round(Math.Clamp(task.Fraction, 0, 1) * 100);
                taskChildren.Add(new Div
                {
                    Class = (ClassValue)"task-track",
                    Children = [new Div { Class = (ClassValue)"task-fill", Style = $"width:{percent}%;" }],
                });
            }
            taskChildren.Add(Ui.IconButton("task-cancel-" + task.Id, UiIcons.Close, "取消操作", _ => store.CancelTask(task.Id), "icon-btn task-cancel", size: "11px"));
            if (tasks.Count > 1) taskChildren.Add(new Text($"+{tasks.Count - 1}") { Class = (ClassValue)"task-more" });
            right.Children.Add(new Div { Class = (ClassValue)"task-chip", Children = taskChildren });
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
                        new Text("实时同步") { Class = (ClassValue)"watch-text" },
                    ],
                });
            }
            right.Children.Add(new Text("Space 快速预览") { Class = (ClassValue)"status-hint" });
            right.Children.Add(new Div { Class = (ClassValue)"status-dot" });
            right.Children.Add(new Text("Ctrl K 命令") { Class = (ClassValue)"status-hint" });
        }

        return new Div { Class = (ClassValue)"statusbar", Children = [left, new Div { Class = (ClassValue)"flex-spacer" }, middle, right] };
    }
}
