using System.Reflection;
using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class FolderSizeTests
{
    static AwafStore NewStore()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false);
    }

    static string NodeText(Element element)
    {
        foreach (string name in new[] { "Text", "Content", "Value", "TextContent" })
        {
            var property = element.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property?.GetValue(element) is string value && value.Length > 0) return value;
        }
        return "";
    }

    static string TextUnder(HeadlessApp app, Element root) =>
        string.Join("\n", app.Descendants().Where(e => root.IsInclusiveAncestorOf(e)).Select(NodeText).Where(s => s.Length > 0));

    [Fact]
    public void Core_Calculate_SumsNestedFilesAndHonorsEntryCap()
    {
        using var ws = new TempWorkspace("folder-size-core");
        ws.Write("Tree/a.txt", new string('a', 100));
        ws.Write("Tree/Sub/b.txt", new string('b', 250));
        ws.Write("Tree/Sub/Deep/c.txt", new string('c', 50));
        string root = ws.PathOf("Tree");

        var result = FolderSizeService.Calculate(root);
        Assert.Empty(result.Errors);
        Assert.False(result.Truncated);
        Assert.Equal(400, result.Bytes);
        Assert.Equal(3, result.FileCount);
        Assert.Equal(2, result.DirectoryCount);

        var capped = FolderSizeService.Calculate(root, maxEntries: 1);
        Assert.True(capped.Truncated);
        Assert.True(capped.Bytes <= 400);
    }

    [Fact]
    public async Task Store_FolderSize_IsCalculatedAsynchronouslyCachedAndInvalidated()
    {
        using var ws = new TempWorkspace("folder-size-store");
        string data = ws.Dir("data");
        ws.Write("data/Folder/a.txt", new string('x', 1024));
        ws.Write("data/Folder/Sub/b.txt", new string('y', 2048));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);
        var folder = store.CurrentRows.First(e => e.IsDirectory && e.Name == "Folder");

        string first = store.SizeDisplay(folder);
        Assert.True(first == "计算中…" || first == Formatting.Size(3072));
        Assert.True(app.WaitUntil(() => store.SizeDisplay(folder) == Formatting.Size(3072)));
        app.Pump(2);
        string done = store.SizeDisplay(folder);
        Assert.Equal(Formatting.Size(3072), done);
        Assert.Contains("文件夹总大小", store.SizeTooltip(folder) ?? "");

        // Cached value is returned synchronously without another calculation.
        Assert.Equal(done, store.SizeDisplay(folder));

        // UI row reflects the computed folder size (not "—").
        var row = app.RequireById("row-" + store.CurrentRows.ToList().IndexOf(folder));
        Assert.Contains(done, TextUnder(app, row));

        store.InvalidateFolderSizes();
        app.Pump(2);
        Assert.True(app.WaitUntil(() => store.SizeDisplay(folder) == done));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Store_FolderSizeCache_IsRetainedAcrossRoutineTrimMemory()
    {
        using var ws = new TempWorkspace("folder-size-trim");
        string data = ws.Dir("data");
        ws.Write("data/Folder/a.txt", new string('x', 1024));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);
        var folder = store.CurrentRows.First(e => e.IsDirectory && e.Name == "Folder");
        _ = store.SizeDisplay(folder);
        Assert.True(app.WaitUntil(() => store.SizeDisplay(folder) == Formatting.Size(1024)));
        int cachedBefore = store.FolderSizeCacheCount;
        Assert.True(cachedBefore > 0);

        // Routine trims must not drop folder-size results: dropping them rebuilds rows, re-scans every visible
        // folder and re-triggers a trim in a loop.
        store.TrimMemory();
        Assert.Equal(cachedBefore, store.FolderSizeCacheCount);
        Assert.Equal(Formatting.Size(1024), store.SizeDisplay(folder));
    }

    [Fact]
    public void Store_FolderProperties_ShowsFolderSize()
    {
        using var ws = new TempWorkspace("folder-size-props");
        string data = ws.Dir("data");
        ws.Write("data/Folder/a.txt", new string('z', 512));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(4);
        var folder = store.CurrentRows.First(e => e.IsDirectory && e.Name == "Folder");
        store.ShowProperties(folder);
        app.Pump(3);
        Assert.True(app.WaitUntil(() => store.FolderSizePropertyText(folder.Path).Contains(Formatting.Size(512))));
        app.Pump(3);
        Assert.Contains(Formatting.Size(512), store.FolderSizePropertyText(folder.Path));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Store_ComputeFolderSizes_TogglesOffClearsWorkAndPersists()
    {
        using var ws = new TempWorkspace("folder-size-toggle");
        string settingsPath = ws.PathOf("settings.json");
        string data = ws.Dir("data");
        ws.Write("data/Folder/a.txt", new string('x', 1024));

        using (var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false))
        using (var app = HeadlessApp.Start(store))
        {
            Assert.True(store.ComputeFolderSizes.Peek());
            Assert.True(app.Navigate(data));
            app.Pump(4);
            var folder = store.CurrentRows.First(e => e.IsDirectory && e.Name == "Folder");
            Assert.True(app.WaitUntil(() => store.SizeDisplay(folder) == Formatting.Size(1024)));

            store.ToggleComputeFolderSizes();
            Assert.False(store.ComputeFolderSizes.Peek());
            Assert.Equal("—", store.SizeDisplay(folder));
            Assert.Equal(0, store.FolderSizeCacheCount);
            Assert.Equal(0, store.FolderSizeInFlightCount);
            Assert.Contains("已关闭", store.SizeTooltip(folder) ?? "");
            Assert.Contains("已关闭", store.FolderSizePropertyText(folder.Path));
            Assert.False(SettingsStore.LoadReadOnly(settingsPath).ComputeFolderSizes);
            app.Pump(2);
            Assert.Equal(0, app.ErrorCount);

            store.ToggleComputeFolderSizes();
            Assert.True(store.ComputeFolderSizes.Peek());
            Assert.True(app.WaitUntil(() => store.SizeDisplay(folder) == Formatting.Size(1024)));
            Assert.True(SettingsStore.LoadReadOnly(settingsPath).ComputeFolderSizes);
        }

        using (var reloaded = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false))
        {
            Assert.True(reloaded.ComputeFolderSizes.Peek());
        }
    }

    [Fact]
    public void Headless_Settings_FolderSizeToggleAndSearchFilter()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        using var app = HeadlessApp.Start(store);
        store.OpenSettings("browsing");
        app.Pump(4);

        var toggle = app.RequireById("set-folder-size");
        Assert.Contains("is-on", toggle.Classes);
        app.Click(toggle);
        app.Pump(3);
        Assert.False(store.ComputeFolderSizes.Peek());
        Assert.DoesNotContain("is-on", app.RequireById("set-folder-size").Classes);
        app.Click(app.RequireById("set-folder-size"));
        app.Pump(3);
        Assert.True(store.ComputeFolderSizes.Peek());

        var search = app.RequireById("settings-search-input");
        app.Click(search);
        app.Pump(1);
        app.SendText("文件夹大小");
        app.Pump(3);
        Assert.Equal("文件夹大小", store.SettingsQuery.Peek());
        Assert.NotNull(app.FindById("set-folder-size"));
        Assert.Null(app.FindById("set-hidden"));

        app.Click(app.RequireById("settings-search-clear"));
        app.Pump(3);
        Assert.Equal("", store.SettingsQuery.Peek());
        Assert.NotNull(app.FindById("set-hidden"));
        Assert.NotNull(app.FindById("set-folder-size"));

        store.SetSettingsQuery("不存在的设置关键字");
        app.Pump(3);
        Assert.NotNull(app.FindById("settings-search-empty"));

        store.CloseSettings();
        app.Pump(2);
        Assert.Equal("", store.SettingsQuery.Peek());
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Headless_SettingsSearch_FiltersCustomSectionsToo()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        using var app = HeadlessApp.Start(store);
        store.OpenSettings();
        app.Pump(4);

        store.SetSettingsQuery("MCP");
        app.Pump(3);
        Assert.NotNull(app.FindById("settings-agent-section"));
        Assert.Null(app.FindById("settings-index-section"));
        Assert.Null(app.FindById("settings-library-section"));
        Assert.Null(app.FindById("settings-shortcuts-section"));
        Assert.Null(app.FindById("set-hidden"));

        store.SetSettingsQuery("索引");
        app.Pump(3);
        Assert.NotNull(app.FindById("settings-index-section"));
        Assert.Null(app.FindById("settings-agent-section"));
        Assert.Null(app.FindById("settings-library-section"));

        store.SetSettingsQuery("快捷键");
        app.Pump(3);
        Assert.NotNull(app.FindById("settings-shortcuts-section"));
        Assert.Null(app.FindById("settings-index-section"));
        Assert.Null(app.FindById("settings-agent-section"));

        store.SetSettingsQuery("聚合");
        app.Pump(3);
        Assert.NotNull(app.FindById("settings-library-section"));
        Assert.Null(app.FindById("settings-index-section"));

        // Section-title matches show all rows in that section (not just rows whose own text matched).
        store.SetSettingsQuery("Browsing");
        app.Pump(3);
        Assert.NotNull(app.FindById("set-hidden"));
        Assert.NotNull(app.FindById("set-folder-size"));
        Assert.Null(app.FindById("settings-agent-section"));

        store.SetSettingsQuery("不存在的设置关键字");
        app.Pump(3);
        Assert.NotNull(app.FindById("settings-search-empty"));
        Assert.Null(app.FindById("settings-agent-section"));
        Assert.Null(app.FindById("settings-index-section"));
        Assert.Equal(0, app.ErrorCount);
    }
}
