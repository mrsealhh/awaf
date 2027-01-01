using System.Text.RegularExpressions;
using Awaf.App;
using Awaf.Core;
using AwAUI.UI;
using Xunit;

namespace Awaf.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void English_Translates_Exact_And_Template_Strings()
    {
        var previous = Loc.Current;
        try
        {
            Loc.CurrentProvider = null;
            Loc.SetLanguage(AppLanguage.English);
            Assert.NotNull(typeof(Loc).Assembly.GetManifestResourceStream("Awaf.Core.Localization.En.tsv"));
            Assert.Equal("Settings", Loc.T("设置"));
            Assert.Equal("Copy", Loc.T("复制"));
            Assert.Equal("Permanently deleted 3 items.", Loc.T("已永久删除 3 个项目。"));
            Loc.SetLanguage(AppLanguage.ZhHans);
            Assert.Equal("设置", Loc.T("设置"));
        }
        finally
        {
            Loc.SetLanguage(previous);
        }
    }

    [Fact]
    public void English_Ui_Main_And_Settings_Have_No_Chinese_Text()
    {
        Reactive.CurrentThreadDispatcher = null;
        Reactive.DefaultDispatcher = null;
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        store.SetUiLanguage("en");
        using var app = HeadlessApp.Start(store, 1440, 900);
        Assert.Equal(AppLanguage.English, Loc.Current);
        static bool HasCjk(string text) => Regex.IsMatch(text, @"[\u3400-\u9fff]");
        Assert.False(HasCjk(app.RequireById("side-toggle-favorites").TextContent));
        Assert.False(HasCjk(app.RequireById("side-toggle-recent").TextContent));
        store.OpenSettings();
        app.Pump(4);
        Assert.False(HasCjk(app.RequireById("settings-nav").TextContent));
        Assert.False(HasCjk(app.RequireById("settings-panel-appearance").TextContent));
    }

    [Fact]
    public void Switching_Language_At_Runtime_Rebuilds_Ui()
    {
        Reactive.CurrentThreadDispatcher = null;
        Reactive.DefaultDispatcher = null;
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        using var app = HeadlessApp.Start(store, 1440, 900);
        Assert.Equal(AppLanguage.ZhHans, Loc.Current);
        Assert.Contains("快速访问", app.RequireById("side-toggle-favorites").TextContent);
        store.SetUiLanguage("en");
        app.Pump(4);
        Assert.Equal(AppLanguage.English, Loc.Current);
        Assert.Contains("Quick Access", app.RequireById("side-toggle-favorites").TextContent);
        store.SetUiLanguage("zh");
        app.Pump(4);
        Assert.Contains("快速访问", app.RequireById("side-toggle-favorites").TextContent);
    }

    [Fact]
    public void Language_Setting_Normalizes_And_Resolves()
    {
        Assert.Equal("auto", Loc.NormalizeLanguageSetting(null));
        Assert.Equal("zh", Loc.NormalizeLanguageSetting("zh-CN"));
        Assert.Equal("en", Loc.NormalizeLanguageSetting("English"));
        Assert.Equal(AppLanguage.English, Loc.ResolveLanguage("en"));
        Assert.Equal(AppLanguage.ZhHans, Loc.ResolveLanguage("zh"));
    }
}
