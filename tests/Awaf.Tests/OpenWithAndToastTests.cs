using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class OpenWithAndToastTests
{
    static AwafStore NewStore()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false);
    }

    [Fact]
    public void OpenWithDialog_MissingFile_WarnsWithoutCallingLauncher()
    {
        using var ws = new TempWorkspace("openwith-missing");
        using var store = NewStore();
        bool called = false;
        store.OpenWithDialogHandler = (_, _) => { called = true; return null; };

        store.OpenWithDialog(ws.PathOf("missing.json"));

        Assert.False(called);
        var notice = store.Notice.Peek();
        Assert.NotNull(notice);
        Assert.Equal(NoticeKind.Warning, notice.Kind);
        Assert.Contains("找不到", notice.Text);
    }

    [Fact]
    public void OpenWithDialog_ValidFile_InvokesLauncherWithPathAndOwner()
    {
        using var ws = new TempWorkspace("openwith-ok");
        string file = ws.Write("data/appsettings.json", "{}");
        using var store = NewStore();
        string? seenPath = null;
        IntPtr seenOwner = new(1);
        store.OpenWithDialogHandler = (path, owner) =>
        {
            seenPath = path;
            seenOwner = owner;
            return null;
        };

        store.OpenWithDialog(file);

        Assert.Equal(file, seenPath);
        Assert.Equal(IntPtr.Zero, seenOwner);
        Assert.Null(store.Notice.Peek());
    }

    [Fact]
    public void OpenWithDialog_LauncherFailure_ShowsConciseError()
    {
        using var ws = new TempWorkspace("openwith-fail");
        string file = ws.Write("data/appsettings.json", "{}");
        using var store = NewStore();
        store.OpenWithDialogHandler = (_, _) =>
            "Error StartingProcess, " + file + ", D:\\Program Files\\Awaf, 没有应用程序与此操作的指定文件有关联。";

        store.OpenWithDialog(file);

        var notice = store.Notice.Peek();
        Assert.NotNull(notice);
        Assert.Equal(NoticeKind.Error, notice.Kind);
        Assert.Equal("无法打开“打开方式”对话框，请稍后重试。", notice.Text);
        Assert.DoesNotContain("StartingProcess", notice.Text);
    }

    [Fact]
    public void Toast_LongErrorText_WrapsInsideToastWithReadableLineHeight()
    {
        using var store = NewStore();
        using var app = HeadlessApp.Start(store, 1440, 900);
        string longText =
            "无法打开“打开方式”对话框：Error StartingProcess, F:\\我的\\藏航部署\\生产项目\\藏航生产统一后台\\" +
            "主接口+汇率采集+票价分析消费+Clickhouse同步(192.168.14.214)\\appsettings.json, D:\\Program Files\\Awaf, " +
            "没有应用程序与此操作的指定文件有关联。";

        store.Notify(longText, NoticeKind.Error);
        app.Pump(3);

        var toast = app.RequireById("toast");
        var text = app.Descendants().First(e => e.Classes.Contains("toast-text"));
        var toastRect = toast.BoundingRect;
        var textRect = text.BoundingRect;

        Assert.True(toastRect.Width <= 740.5, $"toast width {toastRect.Width}");
        Assert.True(textRect.Width > 100, $"text width {textRect.Width}");
        Assert.True(textRect.Height >= 38, $"text height {textRect.Height} should wrap into at least 2 lines");
        Assert.True(textRect.X >= toastRect.X - 0.5 && textRect.X + textRect.Width <= toastRect.X + toastRect.Width + 0.5,
            $"text horizontal overflow: text={textRect} toast={toastRect}");
        Assert.True(textRect.Y >= toastRect.Y - 0.5 && textRect.Y + textRect.Height <= toastRect.Y + toastRect.Height + 0.5,
            $"text vertical overflow: text={textRect} toast={toastRect}");

        string css = AppStyles.Css;
        Assert.Contains(".toast-text { flex: 1 1 auto; min-width: 0; max-width: 640px;", css);
        Assert.Contains("line-height: 19px;", css);
        Assert.Contains("overflow-wrap: anywhere;", css);
    }
}
