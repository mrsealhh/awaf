using Awaf.App;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class TaskHistoryOverlayTests
{
    static AwafStore NewStore()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false);
    }

    static void AssertFullViewport(Element overlay, double width, double height)
    {
        var rect = overlay.BoundingRect;
        Assert.InRange(rect.X, -0.5, 0.5);
        Assert.InRange(rect.Y, -0.5, 0.5);
        Assert.InRange(rect.Width, width - 1, width + 1);
        Assert.InRange(rect.Height, height - 1, height + 1);
    }

    [Fact]
    public void TaskCenterAndHistory_AreFullViewportModalBackdrops_AndMutuallyExclusive()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, 1440, 900);

        store.OpenHistory();
        app.Pump(3);
        Assert.True(store.HistoryOpen.Peek());
        Assert.NotNull(app.FindById("history-overlay"));
        Assert.NotNull(app.FindById("history-panel"));
        AssertFullViewport(app.RequireById("history-overlay"), 1440, 900);
        var historyPanel = app.RequireById("history-panel").BoundingRect;
        Assert.InRange(historyPanel.X, 0, 1440 - historyPanel.Width + 0.5);
        Assert.InRange(historyPanel.Y, 0, 900 - historyPanel.Height + 0.5);

        store.OpenTaskCenter();
        app.Pump(3);
        Assert.False(store.HistoryOpen.Peek());
        Assert.Null(app.FindById("history-overlay"));
        Assert.True(store.TaskCenterOpen.Peek());
        Assert.NotNull(app.FindById("task-center-overlay"));
        Assert.NotNull(app.FindById("task-center-panel"));
        AssertFullViewport(app.RequireById("task-center-overlay"), 1440, 900);
        var taskPanel = app.RequireById("task-center-panel").BoundingRect;
        Assert.InRange(taskPanel.X, 0, 1440 - taskPanel.Width + 0.5);
        Assert.InRange(taskPanel.Y, 0, 900 - taskPanel.Height + 0.5);

        store.OpenHistory();
        app.Pump(3);
        Assert.False(store.TaskCenterOpen.Peek());
        Assert.Null(app.FindById("task-center-overlay"));
        Assert.True(store.HistoryOpen.Peek());
        Assert.NotNull(app.FindById("history-overlay"));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void TaskCenterAndHistory_CssUseFixedFullViewportBackdrop()
    {
        string css = AppStyles.Css;
        Assert.Contains(".cmdk-backdrop, .ql-backdrop, .ctx-backdrop, .modal-backdrop, .settings-backdrop, .tc-backdrop, .hist-backdrop { position: fixed; left: 0; top: 0; right: 0; bottom: 0; }", css);
        Assert.Contains(".tc-backdrop { z-index: 45; }", css);
        Assert.Contains(".hist-backdrop { z-index: 46; }", css);
        Assert.Contains(".modal-backdrop { z-index: 65; }", css);
    }

    [Fact]
    public void DialogAboveTaskCenter_RemainsClickable()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, 1440, 900);
        store.OpenTaskCenter();
        app.Pump(3);
        bool confirmed = false;
        store.Dialog.Value = new DialogState(DialogKind.Confirm, "确认操作", "测试弹窗应位于任务中心之上。", "确定", false,
            OnConfirm: _ =>
            {
                confirmed = true;
                store.CloseDialog();
                return Task.CompletedTask;
            });
        app.Pump(3);
        Assert.Equal(DialogKind.Confirm, store.Dialog.Peek()?.Kind);
        Assert.NotNull(app.FindById("dialog-confirm"));
        // A dialog opened above Task Center must receive the click (not the Task Center panel/backdrop underneath).
        app.Click(app.RequireById("dialog-confirm"));
        app.Pump(3);
        Assert.True(confirmed);
        Assert.Null(store.Dialog.Peek());
        Assert.True(store.TaskCenterOpen.Peek());
        Assert.Equal(0, app.ErrorCount);
    }
}
