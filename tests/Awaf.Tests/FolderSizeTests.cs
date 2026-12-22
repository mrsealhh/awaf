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
    public async Task Store_FolderProperties_ShowsFolderSize()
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
}
