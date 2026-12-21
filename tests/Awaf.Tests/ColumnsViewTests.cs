using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class ColumnsViewTests
{
    static AwafStore NewStore(string? indexDirectory = null)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false, indexDirectory: indexDirectory);
    }

    [Fact]
    public async Task Store_ColumnsView_LoadsSelectedDirectory_AndNestedSubdirectories()
    {
        using var ws = new TempWorkspace("columns-nested");
        string root = ws.Dir("root");
        ws.Dir("root/Albums/Sub/Deep");
        ws.Write("root/Albums/Sub/Deep/leaf.txt", "leaf");
        ws.Write("root/Albums/note.txt", "note");
        ws.Write("root/root-file.txt", "root");

        using var store = NewStore();
        Assert.True(await store.NavigateAsync(root));
        Assert.True(store.SelectPath(Path.Combine(root, "root-file.txt")));
        store.SetViewMode(Awaf.App.ViewMode.Columns);
        Assert.Equal(Awaf.App.ViewMode.Columns, store.ViewMode.Peek());
        Assert.Empty(store.Columns.Peek().Panes);

        // Selecting a directory in column 0 starts a child pane and loads it asynchronously.
        Assert.True(store.SelectPath(Path.Combine(root, "Albums")));
        var loading = store.Columns.Peek();
        var loadingPane = Assert.Single(loading.Panes);
        Assert.Equal(Path.Combine(root, "Albums"), loadingPane.Path);
        await store.PendingColumnLoad;

        var panes = store.Columns.Peek().Panes;
        var albumsPane = Assert.Single(panes);
        Assert.Equal(Path.Combine(root, "Albums"), albumsPane.Path);
        Assert.False(albumsPane.Loading);
        Assert.Null(albumsPane.Error);
        Assert.False(albumsPane.Truncated);
        Assert.Contains(albumsPane.Entries, e => e.Name == "Sub");
        Assert.Contains(albumsPane.Entries, e => e.Name == "note.txt");
        Assert.Equal(albumsPane.Entries.Count, albumsPane.TotalCount);

        // Selecting a subdirectory in column 1 loads one more column to the right.
        var subEntry = albumsPane.Entries.Single(e => e.Name == "Sub");
        store.SelectSingle(subEntry.Path, -1);
        await store.PendingColumnLoad;
        panes = store.Columns.Peek().Panes;
        Assert.Equal(2, panes.Count);
        Assert.Equal(subEntry.Path, panes[1].Path);
        Assert.False(panes[1].Loading);
        Assert.Contains(panes[1].Entries, e => e.Name == "Deep");

        // Selection of an entry in a child column is visible through SelectedEntries (preview, context menu, Space).
        var deepEntry = panes[1].Entries.Single(e => e.Name == "Deep");
        store.SelectSingle(deepEntry.Path, -1);
        var selected = store.SelectedEntries();
        Assert.Single(selected);
        Assert.Equal(deepEntry.Path, selected[0].Path);
        await store.PendingColumnLoad;
        panes = store.Columns.Peek().Panes;
        Assert.Equal(3, panes.Count);
        Assert.Equal(deepEntry.Path, panes[2].Path);

        // Selecting a file in column 1 keeps that column but closes deeper columns.
        var noteEntry = panes[0].Entries.Single(e => e.Name == "note.txt");
        store.SelectSingle(noteEntry.Path, -1);
        panes = store.Columns.Peek().Panes;
        Assert.Single(panes);
        Assert.Equal(Path.Combine(root, "Albums"), panes[0].Path);
        Assert.Equal(noteEntry.Path, Assert.Single(store.SelectedEntries()).Path);

        // Selecting a file in column 0 closes every child column.
        Assert.True(store.SelectPath(Path.Combine(root, "root-file.txt")));
        Assert.Empty(store.Columns.Peek().Panes);
    }

    [Fact]
    public async Task Store_ColumnsView_CancelsAndResetsOnViewSwitchNavigationAndSearch()
    {
        using var ws = new TempWorkspace("columns-cancel");
        string root = ws.Dir("root");
        ws.Dir("root/Albums/Sub");
        ws.Write("root/root.txt", "r");
        string other = ws.Dir("other");
        ws.Write("other/other.txt", "o");

        using var store = NewStore(ws.Dir("index"));
        Assert.True(await store.NavigateAsync(root));
        Assert.True(store.SelectPath(Path.Combine(root, "root.txt")));
        store.SetViewMode(Awaf.App.ViewMode.Columns);

        // Switching away cancels a pending load and clears the child columns.
        Assert.True(store.SelectPath(Path.Combine(root, "Albums")));
        Assert.Single(store.Columns.Peek().Panes);
        store.SetViewMode(Awaf.App.ViewMode.Details);
        Assert.Empty(store.Columns.Peek().Panes);
        await Task.Delay(80);
        Assert.Empty(store.Columns.Peek().Panes);
        Assert.Equal(Awaf.App.ViewMode.Details, store.ViewMode.Peek());

        // Async completion from the cancelled generation must not resurrect the old pane.
        store.SetViewMode(Awaf.App.ViewMode.Columns);
        Assert.True(store.SelectPath(Path.Combine(root, "Albums")));
        store.SetViewMode(Awaf.App.ViewMode.List);
        await Task.Delay(80);
        Assert.Empty(store.Columns.Peek().Panes);

        // Navigation resets child columns to the new current folder.
        store.SetViewMode(Awaf.App.ViewMode.Columns);
        Assert.True(store.SelectPath(Path.Combine(root, "Albums")));
        await store.PendingColumnLoad;
        Assert.Single(store.Columns.Peek().Panes);
        Assert.True(await store.NavigateAsync(other));
        Assert.Empty(store.Columns.Peek().Panes);
        await Task.Delay(60);
        Assert.Empty(store.Columns.Peek().Panes);
        Assert.Equal(other, store.Listing.Peek().Path);
        Assert.Equal(Awaf.App.ViewMode.Columns, store.ViewMode.Peek());

        // Searching uses a single result column and closes any child panes.
        Assert.True(await store.NavigateAsync(root));
        store.SetViewMode(Awaf.App.ViewMode.Columns);
        Assert.True(store.SelectPath(Path.Combine(root, "Albums")));
        await store.PendingColumnLoad;
        Assert.Single(store.Columns.Peek().Panes);
        store.SetFilter("root");
        store.CommitSearch();
        Assert.Empty(store.Columns.Peek().Panes);
        await TempWorkspace.WaitAsync(() => store.Search.Peek() is { Running: false, Outcome: not null });
        Assert.Empty(store.Columns.Peek().Panes);
        store.ClearSearch();
        Assert.Empty(store.Columns.Peek().Panes);
    }

    [Fact]
    public async Task Store_ColumnsView_ReportsInaccessibleDirectory_AndRecovers()
    {
        using var ws = new TempWorkspace("columns-error");
        string root = ws.Dir("root");
        string doomed = ws.Dir("root/Vanished");
        string good = ws.Dir("root/Good");
        ws.Write("root/Good/ok.txt", "ok");
        ws.Write("root/root.txt", "r");

        using var store = NewStore();
        Assert.True(await store.NavigateAsync(root));
        Assert.True(store.SelectPath(Path.Combine(root, "root.txt")));
        store.SetViewMode(Awaf.App.ViewMode.Columns);

        // The folder was listed earlier but disappears before it is opened in a child column.
        Directory.Delete(doomed);
        Assert.True(store.SelectPath(doomed));
        await store.PendingColumnLoad;

        var pane = Assert.Single(store.Columns.Peek().Panes);
        Assert.Equal(doomed, pane.Path);
        Assert.False(pane.Loading);
        Assert.NotNull(pane.Error);
        Assert.Empty(pane.Entries);
        Assert.False(pane.Success);

        // Selecting another valid directory replaces the failed column without leaving stale state.
        Assert.True(store.SelectPath(good));
        await store.PendingColumnLoad;
        pane = Assert.Single(store.Columns.Peek().Panes);
        Assert.Equal(good, pane.Path);
        Assert.False(pane.Loading);
        Assert.Null(pane.Error);
        Assert.True(pane.Success);
        Assert.Contains(pane.Entries, e => e.Name == "ok.txt");
    }

    [Fact]
    public async Task Store_ColumnsView_CapsColumnsAndTruncatesLargeDirectories()
    {
        using var ws = new TempWorkspace("columns-caps");
        string root = ws.Dir("root");
        ws.Write("root/root.txt", "r");
        var folders = new List<string>();
        string current = root;
        for (int i = 1; i <= 6; i++)
        {
            current = Path.Combine(current, "L" + i);
            Directory.CreateDirectory(current);
            folders.Add(current);
        }
        string big = ws.Dir("root/Big");
        for (int i = 0; i < AwafStore.MaxColumnItems + 12; i++)
            ws.Write($"root/Big/f{i:D3}.txt", "x");

        using var store = NewStore();
        Assert.True(await store.NavigateAsync(root));
        Assert.True(store.SelectPath(Path.Combine(root, "root.txt")));
        store.SetViewMode(Awaf.App.ViewMode.Columns);

        for (int i = 0; i < AwafStore.MaxColumns - 1; i++)
        {
            string folder = folders[i];
            store.SelectSingle(folder, -1);
            await store.PendingColumnLoad;
            var state = store.Columns.Peek();
            Assert.Equal(i + 1, state.Panes.Count);
            Assert.Equal(folder, state.Panes[i].Path);
            Assert.False(state.Panes[i].Loading);
            Assert.False(state.AtCap);
            Assert.Contains(state.Panes[i].Entries, e => e.IsDirectory && e.Path == folders[i + 1]);
        }

        // A directory selected inside the fifth column cannot open a sixth column.
        string deepest = folders[AwafStore.MaxColumns - 1]; // L5, shown inside column-4
        store.SelectSingle(deepest, -1);
        var capped = store.Columns.Peek();
        Assert.True(capped.AtCap);
        Assert.Equal(AwafStore.MaxColumns - 1, capped.Panes.Count);
        Assert.Equal(AwafStore.MaxColumns, capped.ColumnCount);
        Assert.DoesNotContain(capped.Panes, p => p.Path == deepest);

        // Large directories load at most MaxColumnItems entries and flag truncation.
        Assert.True(store.SelectPath(big));
        await store.PendingColumnLoad;
        var bigState = store.Columns.Peek();
        Assert.False(bigState.AtCap);
        var bigPane = Assert.Single(bigState.Panes);
        Assert.Equal(big, bigPane.Path);
        Assert.False(bigPane.Loading);
        Assert.Null(bigPane.Error);
        Assert.True(bigPane.Truncated);
        Assert.Equal(AwafStore.MaxColumnItems, bigPane.Entries.Count);
        Assert.Equal(AwafStore.MaxColumnItems + 12, bigPane.TotalCount);

        // Selecting a file closes the child columns and clears the cap flag.
        Assert.True(store.SelectPath(Path.Combine(root, "root.txt")));
        Assert.Empty(store.Columns.Peek().Panes);
        Assert.False(store.Columns.Peek().AtCap);
    }
}
