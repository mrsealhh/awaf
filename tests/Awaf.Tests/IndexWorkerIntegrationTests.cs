using Awaf.App;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class IndexWorkerIntegrationTests
{
    static AwafStore NewStore(string indexDir, FileIndexWorkerClientOptions? options)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false, indexDirectory: indexDir, indexWorkerOptions: options);
    }

    static bool WaitDone(HeadlessApp app, AwafStore store, int minResults = 0, int timeoutMs = 15000) =>
        app.WaitUntil(() => !store.QuickSearchLoading.Peek() && store.QuickSearchResults.Peek().Count >= minResults, timeoutMs);

    [Fact]
    public void QuickSearch_UsesConfiguredIndexWorkerClient_AndDisposesIt()
    {
        using var ws = new TempWorkspace("index-worker-store");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        ws.Write("root/report.txt", "report");
        ws.Write("root/sub/report-two.md", "report two");
        var workerOptions = new FileIndexWorkerClientOptions
        {
            InProcess = true,
            Worker = new IndexWorkerOptions { IndexDirectory = indexDir, EnableWatchers = false },
        };
        using var store = NewStore(indexDir, workerOptions);
        Assert.True(store.HasIndexWorkerClient);
        store.SetQuickSearchRoots(root);
        using var app = HeadlessApp.Start(store);
        app.Pump(3);

        store.OpenQuickSearch();
        app.Pump(2);
        store.SetQuickSearchQuery("report");
        Assert.True(WaitDone(app, store, 2));
        app.Pump(2);
        Assert.Equal(2, store.QuickSearchResults.Peek().Count);
        Assert.All(store.QuickSearchResults.Peek(), h => Assert.True(h.FromIndex));
        Assert.Equal(1, store.QuickSearchIndexedRoots.Peek());
        Assert.True(store.IsIndexWorkerInProcessFallback);

        // Closing preserves the query/results and reopening restores them.
        store.CloseQuickSearch();
        app.Pump(2);
        Assert.Equal("report", store.QuickSearchLastQuery.Peek());
        Assert.True(store.QuickSearchHasPreservedState);
        store.OpenQuickSearch();
        app.Pump(2);
        Assert.Equal("report", store.QuickSearchQuery.Peek());
        Assert.Equal(2, store.QuickSearchResults.Peek().Count);
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Store_WithoutWorkerOptions_KeepsLegacyIndexPath()
    {
        using var ws = new TempWorkspace("index-legacy-store");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        ws.Write("root/legacy.txt", "legacy");
        using var store = NewStore(indexDir, options: null);
        Assert.False(store.HasIndexWorkerClient);
        store.SetQuickSearchRoots(root);
        using var app = HeadlessApp.Start(store);
        app.Pump(3);
        store.OpenQuickSearch();
        app.Pump(2);
        store.SetQuickSearchQuery("legacy");
        Assert.True(WaitDone(app, store, 1));
        app.Pump(2);
        Assert.Equal("legacy.txt", store.QuickSearchResults.Peek().Single().Name);
        Assert.True(store.QuickSearchResults.Peek().Single().FromIndex);
        Assert.Equal(0, app.ErrorCount);
    }
}
