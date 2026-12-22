using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class QuickLookFindTests
{
    static AwafStore NewStore()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false);
    }

    static async Task<bool> WaitAsync(Func<bool> condition, int timeoutMs = 6000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs) await Task.Delay(20);
        return condition();
    }

    static async Task<AwafStore> OpenQuickLookStoreAsync(TempWorkspace ws, string folder, string relative, string expectedName)
    {
        var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        await store.NavigateAsync(folder);
        await WaitAsync(() =>
        {
            var listing = store.Listing.Peek();
            return !listing.Loading && listing.LoadedAt != DateTime.MinValue &&
                   string.Equals(listing.Path, Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase);
        });
        string path = ws.PathOf(relative);
        Assert.True(store.SelectPath(path));
        store.OpenQuickLook();
        Assert.True(await WaitAsync(() =>
        {
            var target = store.QuickLook.Peek();
            return store.QuickLookOpen.Peek() && !target.Loading && target.Data is not null &&
                   target.Data.Name == expectedName &&
                   string.Equals(target.Data.Path, target.Path, StringComparison.OrdinalIgnoreCase);
        }));
        return store;
    }

    static async Task OpenQuickLookUiAsync(HeadlessApp app, AwafStore store, string folderPath, string expectedName)
    {
        Assert.True(store.SelectPath(folderPath));
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data?.Name == expectedName));
        app.Pump(2);
        store.RestoreAppFocusSoon();
        app.Pump(2);
        app.PressKey(PhysicalKey.Space);
        Assert.True(store.QuickLookOpen.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Name == expectedName));
        app.Pump(4);
    }

    static AwafStore NewSyntheticQuickLookStore(PreviewKind kind, FileKind fileKind = FileKind.Other)
    {
        var store = NewStore();
        var data = new PreviewData(@"C:\tmp\sample.bin", "sample.bin", kind, fileKind, 10, DateTime.MinValue, DateTime.MinValue, Text: null);
        store.QuickLookOpen.Value = true;
        store.QuickLook.Value = new PreviewTargetState(data, false, data.Path);
        return store;
    }

    static void AssertNoDiagnostics(HeadlessApp app)
    {
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    // ---- Matching & state ---------------------------------------------------------------------------------

    [Fact]
    public async Task QuickLookFind_PlainText_CaseInsensitiveMatchesLinesAndStatus()
    {
        using var ws = new TempWorkspace("qlfind-text");
        string folder = ws.Dir("data");
        const string content = "Alpha beta\nBETA gamma\nnothing here\nalpha again";
        ws.Write("data/note.txt", content);

        using var store = await OpenQuickLookStoreAsync(ws, folder, "data/note.txt", "note.txt");
        store.OpenQuickLookFind();

        Assert.True(store.QuickLookFindOpen.Peek());
        Assert.True(store.QuickLookFindSupported.Peek());
        Assert.Equal("", store.QuickLookFindMessage.Peek());
        Assert.Equal("0 / 0", store.QuickLookFindStatusText);
        Assert.Equal(0, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(-1, store.QuickLookFindActiveIndex.Peek());

        store.SetQuickLookFindQuery("alpha");
        Assert.Equal(2, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(0, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal(0, store.QuickLookFindActiveOffset.Peek());
        Assert.Equal(1, store.QuickLookFindActiveLine.Peek());
        Assert.Equal(-1, store.QuickLookFindActiveBlock.Peek());
        Assert.Equal("1 / 2", store.QuickLookFindStatusText);

        Assert.True(store.QuickLookFindNext());
        Assert.Equal(1, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal(content.IndexOf("alpha again", StringComparison.Ordinal), store.QuickLookFindActiveOffset.Peek());
        Assert.Equal(4, store.QuickLookFindActiveLine.Peek());
        Assert.Equal("2 / 2", store.QuickLookFindStatusText);

        store.SetQuickLookFindQuery("ALPHA");
        Assert.Equal(2, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(0, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal("1 / 2", store.QuickLookFindStatusText);
    }

    [Fact]
    public async Task QuickLookFind_PlainText_NonOverlappingOccurrences_AndWrapAround()
    {
        using var ws = new TempWorkspace("qlfind-overlap");
        string folder = ws.Dir("data");
        ws.Write("data/aaaa.txt", "aaaaa");
        using var store = await OpenQuickLookStoreAsync(ws, folder, "data/aaaa.txt", "aaaa.txt");
        store.OpenQuickLookFind();
        store.SetQuickLookFindQuery("aa");
        Assert.Equal(2, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(0, store.QuickLookFindActiveOffset.Peek());

        Assert.True(store.QuickLookFindNext());
        Assert.Equal(1, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal(2, store.QuickLookFindActiveOffset.Peek());

        Assert.True(store.QuickLookFindNext());
        Assert.Equal(0, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal(0, store.QuickLookFindActiveOffset.Peek());

        Assert.True(store.QuickLookFindPrevious());
        Assert.Equal(1, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal(2, store.QuickLookFindActiveOffset.Peek());

        Assert.True(store.QuickLookFindPrevious());
        Assert.Equal(0, store.QuickLookFindActiveIndex.Peek());
    }

    [Fact]
    public async Task QuickLookFind_EmptyQueryAndNoMatch_ClearActiveAndShowStatus()
    {
        using var ws = new TempWorkspace("qlfind-empty");
        string folder = ws.Dir("data");
        ws.Write("data/note.txt", "hello world\nsecond line");
        using var store = await OpenQuickLookStoreAsync(ws, folder, "data/note.txt", "note.txt");
        store.OpenQuickLookFind();
        store.SetQuickLookFindQuery("hello");
        Assert.Equal(1, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(0, store.QuickLookFindActiveIndex.Peek());

        store.SetQuickLookFindQuery("");
        Assert.Equal(0, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(-1, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal(-1, store.QuickLookFindActiveOffset.Peek());
        Assert.Equal(-1, store.QuickLookFindActiveLine.Peek());
        Assert.Equal("0 / 0", store.QuickLookFindStatusText);
        Assert.False(store.QuickLookFindNext());
        Assert.False(store.QuickLookFindPrevious());

        store.SetQuickLookFindQuery("zzzz");
        Assert.Equal(0, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(-1, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal("无匹配", store.QuickLookFindStatusText);
        Assert.NotEqual(AwafStore.QuickLookFindUnsupportedMessage, store.QuickLookFindMessage.Peek());
        Assert.False(store.QuickLookFindNext());
        Assert.False(store.QuickLookFindPrevious());
    }

    [Fact]
    public async Task QuickLookFind_CjkAndSpaces_AreMatchedOnRawBoundedText()
    {
        using var ws = new TempWorkspace("qlfind-cjk");
        string folder = ws.Dir("data");
        ws.Write("data/cn.txt", "你好世界\n世界你好\nfoo bar\nfoo  bar");
        using var store = await OpenQuickLookStoreAsync(ws, folder, "data/cn.txt", "cn.txt");
        store.OpenQuickLookFind();

        store.SetQuickLookFindQuery("世界");
        Assert.Equal(2, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(1, store.QuickLookFindActiveLine.Peek());
        Assert.True(store.QuickLookFindNext());
        Assert.Equal(2, store.QuickLookFindActiveLine.Peek());
        Assert.Equal("世界你好".IndexOf("世界", StringComparison.Ordinal) + "你好世界\n".Length, store.QuickLookFindActiveOffset.Peek());

        store.SetQuickLookFindQuery("foo bar");
        Assert.Equal(1, store.QuickLookFindMatchCount.Peek());
        store.SetQuickLookFindQuery(" foo bar ");
        Assert.Equal(0, store.QuickLookFindMatchCount.Peek());
    }

    [Fact]
    public async Task QuickLookFind_ResetAndClose_ClearQueryAndMatchesButKeepQuickLookOpen()
    {
        using var ws = new TempWorkspace("qlfind-reset");
        string folder = ws.Dir("data");
        ws.Write("data/note.txt", "one two one");
        using var store = await OpenQuickLookStoreAsync(ws, folder, "data/note.txt", "note.txt");
        store.OpenQuickLookFind();
        store.SetQuickLookFindQuery("one");
        Assert.Equal(2, store.QuickLookFindMatchCount.Peek());

        store.ResetQuickLookFind();
        Assert.True(store.QuickLookFindOpen.Peek());
        Assert.True(store.QuickLookFindSupported.Peek());
        Assert.Equal("", store.QuickLookFindQuery.Peek());
        Assert.Equal(0, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(-1, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal("0 / 0", store.QuickLookFindStatusText);

        store.SetQuickLookFindQuery("two");
        Assert.Equal(1, store.QuickLookFindMatchCount.Peek());
        store.CloseQuickLookFind();
        Assert.False(store.QuickLookFindOpen.Peek());
        Assert.True(store.QuickLookOpen.Peek());
        Assert.Equal("", store.QuickLookFindQuery.Peek());
        Assert.Equal(0, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(-1, store.QuickLookFindActiveIndex.Peek());
        Assert.False(store.QuickLookFindSupported.Peek());
        Assert.Equal("", store.QuickLookFindMessage.Peek());

        // Reopening starts with a clean query.
        store.OpenQuickLookFind();
        Assert.Equal("", store.QuickLookFindQuery.Peek());
        Assert.Equal(0, store.QuickLookFindMatchCount.Peek());
        Assert.True(store.QuickLookFindSupported.Peek());
    }

    [Fact]
    public async Task QuickLookFind_NavigationToNextItem_ResetsAndClosesFindBar()
    {
        using var ws = new TempWorkspace("qlfind-nav");
        string folder = ws.Dir("data");
        ws.Write("data/a.txt", "alpha alpha");
        ws.Write("data/b.txt", "beta beta");
        using var store = await OpenQuickLookStoreAsync(ws, folder, "data/a.txt", "a.txt");
        store.OpenQuickLookFind();
        store.SetQuickLookFindQuery("alpha");
        Assert.Equal(2, store.QuickLookFindMatchCount.Peek());

        store.QuickLookStep(1);
        Assert.False(store.QuickLookFindOpen.Peek());
        Assert.Equal("", store.QuickLookFindQuery.Peek());
        Assert.Equal(0, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(-1, store.QuickLookFindActiveIndex.Peek());
        Assert.True(await WaitAsync(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Name == "b.txt"));

        store.OpenQuickLookFind();
        store.SetQuickLookFindQuery("beta");
        Assert.Equal(2, store.QuickLookFindMatchCount.Peek());
        store.CloseQuickLook();
        Assert.False(store.QuickLookFindOpen.Peek());
        Assert.Equal("", store.QuickLookFindQuery.Peek());
        Assert.Equal(0, store.QuickLookFindMatchCount.Peek());
    }

    [Fact]
    public async Task QuickLookFind_Markdown_MapsMatchesToRenderedBlocks()
    {
        using var ws = new TempWorkspace("qlfind-md");
        string folder = ws.Dir("data");
        const string markdown = "# Title **Bold**\n\nParagraph with target word.\n\n```js\nconst target = 1;\n```\n\n- item target\n";
        ws.Write("data/readme.md", markdown);
        using var store = await OpenQuickLookStoreAsync(ws, folder, "data/readme.md", "readme.md");
        store.OpenQuickLookFind();
        Assert.True(store.QuickLookFindSupported.Peek());

        store.SetQuickLookFindQuery("target");
        Assert.Equal(3, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(0, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal(1, store.QuickLookFindActiveBlock.Peek());
        Assert.Equal(-1, store.QuickLookFindActiveLine.Peek());
        Assert.Equal("1 / 3", store.QuickLookFindStatusText);

        Assert.True(store.QuickLookFindNext());
        Assert.Equal(2, store.QuickLookFindActiveBlock.Peek());
        Assert.True(store.QuickLookFindNext());
        Assert.Equal(3, store.QuickLookFindActiveBlock.Peek());
        Assert.True(store.QuickLookFindNext());
        Assert.Equal(1, store.QuickLookFindActiveBlock.Peek());
        Assert.True(store.QuickLookFindPrevious());
        Assert.Equal(3, store.QuickLookFindActiveBlock.Peek());

        // Markdown search uses rendered text: inline syntax markers and emphasis text are matched on visible text.
        store.SetQuickLookFindQuery("**Bold**");
        Assert.Equal(0, store.QuickLookFindMatchCount.Peek());
        store.SetQuickLookFindQuery("bold");
        Assert.Equal(1, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(0, store.QuickLookFindActiveBlock.Peek());
        Assert.Equal("1 / 1", store.QuickLookFindStatusText);
    }

    [Fact]
    public async Task QuickLookFind_Markdown_HeadingsAndTableCells_AreSearchable()
    {
        using var ws = new TempWorkspace("qlfind-md2");
        string folder = ws.Dir("data");
        const string markdown = "# 第一章 概述\n\n正文第一段。\n\n| 列A | 列B |\n| --- | --- |\n| 数据目标 | 值 |\n";
        ws.Write("data/doc.md", markdown);
        using var store = await OpenQuickLookStoreAsync(ws, folder, "data/doc.md", "doc.md");
        store.OpenQuickLookFind();

        store.SetQuickLookFindQuery("概述");
        Assert.Equal(1, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(0, store.QuickLookFindActiveBlock.Peek());

        store.SetQuickLookFindQuery("列b");
        Assert.Equal(1, store.QuickLookFindMatchCount.Peek());
        Assert.True(store.QuickLookFindActiveBlock.Peek() >= 1);

        store.SetQuickLookFindQuery("数据目标");
        Assert.Equal(1, store.QuickLookFindMatchCount.Peek());
        Assert.True(store.QuickLookFindActiveBlock.Peek() >= 1);
    }

    [Theory]
    [InlineData(PreviewKind.Image, FileKind.Image)]
    [InlineData(PreviewKind.Media, FileKind.Video)]
    [InlineData(PreviewKind.Archive, FileKind.Archive)]
    [InlineData(PreviewKind.Folder, FileKind.Folder)]
    [InlineData(PreviewKind.Unsupported, FileKind.Other)]
    [InlineData(PreviewKind.Error, FileKind.Other)]
    public void QuickLookFind_UnsupportedKinds_ShowFriendlyHint(PreviewKind kind, FileKind fileKind)
    {
        using var store = NewSyntheticQuickLookStore(kind, fileKind);
        store.OpenQuickLookFind();
        Assert.True(store.QuickLookFindOpen.Peek());
        Assert.False(store.QuickLookFindSupported.Peek());
        Assert.Equal(AwafStore.QuickLookFindUnsupportedMessage, store.QuickLookFindMessage.Peek());
        Assert.Equal("当前内容不支持文本搜索", store.QuickLookFindMessage.Peek());
        Assert.Equal("不可搜索", store.QuickLookFindStatusText);

        store.SetQuickLookFindQuery("anything");
        Assert.Equal(0, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(-1, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal("不可搜索", store.QuickLookFindStatusText);
        Assert.Equal(AwafStore.QuickLookFindUnsupportedMessage, store.QuickLookFindMessage.Peek());
        Assert.False(store.QuickLookFindNext());
    }

    [Fact]
    public void QuickLookFind_ShortcutList_DocumentsQuickLookFindKeys()
    {
        Assert.Contains(AwafStore.ShortcutList, s => s.Keys.Contains("Ctrl + F（Quick Look）") && s.Description.Contains("查找"));
        Assert.Contains(AwafStore.ShortcutList, s => s.Keys.Contains("Esc（Quick Look 查找栏）") && s.Description.Contains("查找栏"));
    }

    // ---- Headless UI --------------------------------------------------------------------------------------

    [Fact]
    public async Task QuickLookFindUI_ToolbarAndBar_ShowCountsButtonsAndUpdateResults()
    {
        using var ws = new TempWorkspace("qlfind-ui-bar");
        string folder = ws.Dir("data");
        string file = ws.Write("data/note.txt", "needle one\nother\nneedle two\nNEEDLE three");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, file, "note.txt");

        Assert.NotNull(app.FindById("ql-find-toggle"));
        Assert.Null(app.FindById("ql-find-bar"));
        app.Click(app.RequireById("ql-find-toggle"));
        Assert.True(store.QuickLookFindOpen.Peek());
        Assert.NotNull(app.FindById("ql-find-bar"));
        Assert.NotNull(app.FindById("ql-find-input"));
        Assert.NotNull(app.FindById("ql-find-count"));
        Assert.NotNull(app.FindById("ql-find-prev"));
        Assert.NotNull(app.FindById("ql-find-next"));
        Assert.NotNull(app.FindById("ql-find-close"));
        Assert.Equal("0 / 0", app.RequireById("ql-find-count").TextContent);
        Assert.True(app.WaitUntil(() => app.RequireById("ql-find-input").IsFocused));
        Assert.True(app.FindById("ql-find-prev")!.IsDisabled);
        Assert.True(app.FindById("ql-find-next")!.IsDisabled);

        app.SendText("needle");
        Assert.Equal("needle", store.QuickLookFindQuery.Peek());
        Assert.Equal(3, store.QuickLookFindMatchCount.Peek());
        Assert.Equal("1 / 3", app.RequireById("ql-find-count").TextContent);
        Assert.False(app.FindById("ql-find-next")!.IsDisabled);
        Assert.False(app.FindById("ql-find-prev")!.IsDisabled);

        app.Click(app.RequireById("ql-find-next"));
        Assert.Equal(1, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal("2 / 3", app.RequireById("ql-find-count").TextContent);
        app.Click(app.RequireById("ql-find-prev"));
        Assert.Equal(0, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal("1 / 3", app.RequireById("ql-find-count").TextContent);
        app.Click(app.RequireById("ql-find-prev"));
        Assert.Equal(2, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal("3 / 3", app.RequireById("ql-find-count").TextContent);

        store.SetQuickLookFindQuery("missing");
        app.Pump(2);
        Assert.Equal("无匹配", app.RequireById("ql-find-count").TextContent);
        app.Click(app.RequireById("ql-find-close"));
        Assert.False(store.QuickLookFindOpen.Peek());
        Assert.True(store.QuickLookOpen.Peek());
        Assert.Null(app.FindById("ql-find-bar"));
        Assert.True(app.WaitUntil(() => app.RequireById("ql-find-toggle").IsFocused));
        AssertNoDiagnostics(app);
    }

    [Fact]
    public async Task QuickLookFindUI_ToggleButton_ClosesAndResetsFind()
    {
        using var ws = new TempWorkspace("qlfind-ui-toggle");
        string folder = ws.Dir("data");
        string file = ws.Write("data/note.txt", "alpha beta alpha");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, file, "note.txt");

        app.Click(app.RequireById("ql-find-toggle"));
        Assert.True(store.QuickLookFindOpen.Peek());
        store.SetQuickLookFindQuery("alpha");
        app.Pump(2);
        Assert.Equal(2, store.QuickLookFindMatchCount.Peek());
        Assert.True(app.RequireById("ql-find-toggle").HasClass("is-active"));
        app.Click(app.RequireById("ql-find-toggle"));
        Assert.False(store.QuickLookFindOpen.Peek());
        Assert.True(store.QuickLookOpen.Peek());
        Assert.Equal("", store.QuickLookFindQuery.Peek());
        Assert.Equal(0, store.QuickLookFindMatchCount.Peek());
        Assert.Null(app.FindById("ql-find-bar"));
        Assert.False(app.RequireById("ql-find-toggle").HasClass("is-active"));
        AssertNoDiagnostics(app);
    }

    [Fact]
    public async Task QuickLookFindUI_CtrlF_OpensBarAndFocusesInput()
    {
        using var ws = new TempWorkspace("qlfind-ui-ctrlf");
        string folder = ws.Dir("data");
        string file = ws.Write("data/note.txt", "one two three");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, file, "note.txt");

        app.PressKey(PhysicalKey.KeyF, KeyModifiers.Control);
        Assert.True(store.QuickLookFindOpen.Peek());
        Assert.NotNull(app.FindById("ql-find-bar"));
        Assert.True(app.WaitUntil(() => app.RequireById("ql-find-input").IsFocused));
        app.SendText("two");
        Assert.Equal("two", store.QuickLookFindQuery.Peek());
        Assert.Equal(1, store.QuickLookFindMatchCount.Peek());
        Assert.Equal("1 / 1", app.RequireById("ql-find-count").TextContent);
        AssertNoDiagnostics(app);
    }

    [Fact]
    public async Task QuickLookFindUI_EnterAndShiftEnter_MoveMatchesInsideInput()
    {
        using var ws = new TempWorkspace("qlfind-ui-enter");
        string folder = ws.Dir("data");
        string file = ws.Write("data/note.txt", "match one\nmatch two\nmatch three");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, file, "note.txt");

        app.PressKey(PhysicalKey.KeyF, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => app.RequireById("ql-find-input").IsFocused));
        app.SendText("match");
        Assert.Equal(0, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal("1 / 3", app.RequireById("ql-find-count").TextContent);

        app.PressKey(PhysicalKey.Enter);
        Assert.Equal(1, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal("2 / 3", app.RequireById("ql-find-count").TextContent);
        Assert.True(store.QuickLookOpen.Peek());

        app.PressKey(PhysicalKey.Enter, KeyModifiers.Shift);
        Assert.Equal(0, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal("1 / 3", app.RequireById("ql-find-count").TextContent);

        app.PressKey(PhysicalKey.Enter, KeyModifiers.Shift);
        Assert.Equal(2, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal("3 / 3", app.RequireById("ql-find-count").TextContent);
        Assert.True(store.QuickLookOpen.Peek());
        AssertNoDiagnostics(app);
    }

    [Fact]
    public async Task QuickLookFindUI_F3AndShiftF3_NavigateFromInputAndWindowFocus()
    {
        using var ws = new TempWorkspace("qlfind-ui-f3");
        string folder = ws.Dir("data");
        string file = ws.Write("data/note.txt", "hit a\nhit b\nhit c");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, file, "note.txt");

        app.PressKey(PhysicalKey.KeyF, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => app.RequireById("ql-find-input").IsFocused));
        app.SendText("hit");
        Assert.Equal(0, store.QuickLookFindActiveIndex.Peek());

        app.PressKey(PhysicalKey.F3);
        Assert.Equal(1, store.QuickLookFindActiveIndex.Peek());
        app.PressKey(PhysicalKey.F3, KeyModifiers.Shift);
        Assert.Equal(0, store.QuickLookFindActiveIndex.Peek());
        app.PressKey(PhysicalKey.F3, KeyModifiers.Shift);
        Assert.Equal(2, store.QuickLookFindActiveIndex.Peek());

        // Focus a non-input Quick Look control: F3 is still handled by the Quick Look key handler.
        app.RequireById("ql-close").Focus();
        app.Pump(2);
        app.PressKey(PhysicalKey.F3);
        Assert.Equal(0, store.QuickLookFindActiveIndex.Peek());
        app.PressKey(PhysicalKey.F3, KeyModifiers.Shift);
        Assert.Equal(2, store.QuickLookFindActiveIndex.Peek());
        Assert.True(store.QuickLookFindOpen.Peek());
        Assert.True(store.QuickLookOpen.Peek());
        AssertNoDiagnostics(app);
    }

    [Fact]
    public async Task QuickLookFindUI_TypingInFindInput_DoesNotTriggerQuickLookZoomNavigationOrClose()
    {
        using var ws = new TempWorkspace("qlfind-ui-typing");
        string folder = ws.Dir("data");
        string image = ws.PathOf("data/a.png");
        string source = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "assets", "awaf-icon.png");
        if (!File.Exists(source))
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docs", "assets", "awaf-icon.png"))) dir = dir.Parent;
            source = Path.Combine(dir!.FullName, "docs", "assets", "awaf-icon.png");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(image)!);
        File.Copy(source, image, overwrite: true);
        ws.Write("data/b.txt", "second item");

        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, image, "a.png");
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());

        app.PressKey(PhysicalKey.KeyF, KeyModifiers.Control);
        Assert.True(store.QuickLookFindOpen.Peek());
        Assert.True(app.WaitUntil(() => app.RequireById("ql-find-input").IsFocused));

        // Image previews are not text-searchable, but the focused find input still owns printable keys.
        app.PressKey(PhysicalKey.Equal);
        app.PressKey(PhysicalKey.Equal, KeyModifiers.Shift);
        app.PressKey(PhysicalKey.Minus);
        app.PressKey(PhysicalKey.Digit0);
        app.PressKey(PhysicalKey.Space);
        app.PressKey(PhysicalKey.ArrowRight);
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());
        Assert.True(store.QuickLookOpen.Peek());
        Assert.True(store.QuickLook.Peek().Data?.Name == "a.png");
        Assert.True(store.QuickLookFindOpen.Peek());
        AssertNoDiagnostics(app);
    }

    [Fact]
    public async Task QuickLookFindUI_EscLayering_ClosesFindThenQuickLookAndRestoresFocus()
    {
        using var ws = new TempWorkspace("qlfind-ui-esc");
        string folder = ws.Dir("data");
        string file = ws.Write("data/note.txt", "alpha beta alpha");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, file, "note.txt");

        app.PressKey(PhysicalKey.KeyF, KeyModifiers.Control);
        Assert.True(store.QuickLookFindOpen.Peek());
        app.SendText("alpha");
        app.PressKey(PhysicalKey.Escape);
        Assert.False(store.QuickLookFindOpen.Peek());
        Assert.True(store.QuickLookOpen.Peek());
        Assert.Null(app.FindById("ql-find-bar"));
        Assert.True(app.WaitUntil(() => app.RequireById("ql-find-toggle").IsFocused));

        app.PressKey(PhysicalKey.Escape);
        Assert.False(store.QuickLookOpen.Peek());
        app.Pump(3);
        Assert.True(app.RequireById("app-root").IsFocused);
        AssertNoDiagnostics(app);
    }

    [Fact]
    public async Task QuickLookFindUI_ImageFindBar_ShowsUnsupportedHintAndDisabledNavigation()
    {
        using var ws = new TempWorkspace("qlfind-ui-image");
        string folder = ws.Dir("data");
        string image = ws.PathOf("data/a.png");
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docs", "assets", "awaf-icon.png"))) dir = dir.Parent;
        string source = Path.Combine(dir!.FullName, "docs", "assets", "awaf-icon.png");
        Directory.CreateDirectory(Path.GetDirectoryName(image)!);
        File.Copy(source, image, overwrite: true);

        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, image, "a.png");

        app.Click(app.RequireById("ql-find-toggle"));
        Assert.True(store.QuickLookFindOpen.Peek());
        Assert.Equal("不可搜索", app.RequireById("ql-find-count").TextContent);
        Assert.Equal("当前内容不支持文本搜索", app.RequireById("ql-find-message").TextContent);
        Assert.True(app.FindById("ql-find-prev")!.IsDisabled);
        Assert.True(app.FindById("ql-find-next")!.IsDisabled);
        Assert.Null(app.FindById("ql-find-current-line"));
        Assert.Null(app.FindById("ql-find-current-block"));

        store.SetQuickLookFindQuery("abc");
        app.Pump(2);
        Assert.Equal("不可搜索", app.RequireById("ql-find-count").TextContent);
        Assert.Equal(AwafStore.QuickLookFindUnsupportedMessage, store.QuickLookFindMessage.Peek());
        AssertNoDiagnostics(app);
    }

    [Fact]
    public async Task QuickLookFindUI_LateMatchInLongText_ScrollsAndHighlightsCurrentLine()
    {
        using var ws = new TempWorkspace("qlfind-ui-long");
        string folder = ws.Dir("data");
        var lines = Enumerable.Range(1, 320).Select(i => i is 20 or 300 ? $"line {i:D3} NEEDLE target line" : $"line {i:D3} of a long preview document").ToArray();
        string file = ws.Write("data/long.txt", string.Join("\n", lines));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, file, "long.txt");

        var initialScroller = store.QuickLookScrollRef.Current?.ScrollController ?? store.QuickLookScrollRef.Current?.GetScrollContainer();
        Assert.NotNull(initialScroller);
        Assert.True(initialScroller!.MaxOffset.Y > 0, "long text should overflow the Quick Look stage");
        Assert.Equal(0, initialScroller.OffsetY, 1);

        app.PressKey(PhysicalKey.KeyF, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => app.RequireById("ql-find-input").IsFocused));
        app.SendText("needle");
        Assert.True(app.WaitUntil(() => store.QuickLookFindActiveLine.Peek() == 20 && app.FindById("ql-find-current-line") is not null));
        app.Pump(3);

        Assert.Equal(2, store.QuickLookFindMatchCount.Peek());
        Assert.Equal(0, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal("1 / 2", app.RequireById("ql-find-count").TextContent);
        var firstCurrent = app.RequireById("ql-find-current-line");
        Assert.True(firstCurrent.HasClass("ql-find-current-line"));
        Assert.Contains("line 020 NEEDLE", firstCurrent.TextContent);
        Assert.True(app.RequireById("ql-find-line-300").HasClass("has-find-match"));

        var scroller = store.QuickLookScrollRef.Current!.ScrollController ?? store.QuickLookScrollRef.Current!.GetScrollContainer();
        Assert.NotNull(scroller);
        double firstOffset = scroller!.OffsetY;
        app.PressKey(PhysicalKey.Enter);
        Assert.True(app.WaitUntil(() => store.QuickLookFindActiveLine.Peek() == 300 && app.FindById("ql-find-current-line") is not null));
        scroller = store.QuickLookScrollRef.Current!.ScrollController ?? store.QuickLookScrollRef.Current!.GetScrollContainer();
        Assert.NotNull(scroller);
        Assert.True(app.WaitUntil(() => scroller!.OffsetY > firstOffset + 100 && store.QuickLookFindScrollOffsetY.Peek() > firstOffset + 100));
        app.Pump(3);

        var secondCurrent = app.RequireById("ql-find-current-line");
        Assert.True(secondCurrent.HasClass("ql-find-current-line"));
        Assert.Contains("line 300 NEEDLE", secondCurrent.TextContent);
        Assert.NotSame(firstCurrent, secondCurrent);
        Assert.Equal(1, store.QuickLookFindActiveIndex.Peek());
        Assert.Equal("2 / 2", app.RequireById("ql-find-count").TextContent);
        double lateOffset = scroller.OffsetY;
        Assert.True(lateOffset > firstOffset + 100, $"expected late match to scroll further: first={firstOffset}, late={lateOffset}");
        Assert.True(store.QuickLookFindScrollOffsetY.Peek() > firstOffset + 100);

        // Active line is positioned inside the visible Quick Look scroll viewport.
        var scrollRect = store.QuickLookScrollRef.Current!.BoundingRect;
        var lineRect = secondCurrent.BoundingRect;
        Assert.True(lineRect.Y >= scrollRect.Y - 1 && lineRect.Bottom <= scrollRect.Bottom + 1, $"active line {lineRect} should be inside viewport {scrollRect}");

        // Wrapping forward brings the first match back and scrolls back up.
        app.PressKey(PhysicalKey.Enter);
        Assert.True(app.WaitUntil(() => store.QuickLookFindActiveLine.Peek() == 20));
        scroller = store.QuickLookScrollRef.Current!.ScrollController ?? store.QuickLookScrollRef.Current!.GetScrollContainer();
        Assert.NotNull(scroller);
        Assert.True(app.WaitUntil(() => scroller!.OffsetY < lateOffset - 100));
        AssertNoDiagnostics(app);
    }

    [Fact]
    public async Task QuickLookFindUI_CodePreview_HighlightsAndScrollsToLateMatch()
    {
        using var ws = new TempWorkspace("qlfind-ui-code");
        string folder = ws.Dir("data");
        var lines = Enumerable.Range(1, 260).Select(i => i == 240 ? $"string target = \"NEEDLE\";" : $"var value{i} = {i};").ToArray();
        string file = ws.Write("data/program.cs", string.Join("\n", lines));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, file, "program.cs");

        Assert.NotNull(app.FindById("ql-find-line-240"));
        app.PressKey(PhysicalKey.KeyF, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => app.RequireById("ql-find-input").IsFocused));
        app.SendText("needle");
        Assert.True(app.WaitUntil(() => store.QuickLookFindActiveLine.Peek() == 240 && app.FindById("ql-find-current-line") is not null));
        Assert.True(app.WaitUntil(() => store.QuickLookFindScrollOffsetY.Peek() > 0));

        var current = app.RequireById("ql-find-current-line");
        Assert.True(current.HasClass("code-line"));
        Assert.True(current.HasClass("ql-find-current-line"));
        Assert.Contains("240", current.TextContent);
        Assert.Contains("NEEDLE", current.TextContent);
        Assert.Equal("1 / 1", app.RequireById("ql-find-count").TextContent);
        var scroller = store.QuickLookScrollRef.Current!.ScrollController ?? store.QuickLookScrollRef.Current!.GetScrollContainer();
        Assert.NotNull(scroller);
        Assert.True(scroller!.OffsetY > 0);
        AssertNoDiagnostics(app);
    }

    [Fact]
    public async Task QuickLookFindUI_MarkdownHighlightAndBlockScroll()
    {
        using var ws = new TempWorkspace("qlfind-ui-md");
        string folder = ws.Dir("data");
        var paragraphs = new List<string>();
        for (int i = 1; i <= 45; i++)
            paragraphs.Add(i == 44 ? "## 最终目标标题\n\n结尾段落内容。" : $"## 小节 {i}\n\n第 {i} 段普通正文内容，用于撑开可滚动的 Markdown 预览。");
        string file = ws.Write("data/readme.md", string.Join("\n\n", paragraphs));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, file, "readme.md");

        Assert.NotNull(app.FindById("ql-find-block-0"));
        app.PressKey(PhysicalKey.KeyF, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => app.RequireById("ql-find-input").IsFocused));
        app.SendText("最终目标标题");
        Assert.True(app.WaitUntil(() => store.QuickLookFindActiveBlock.Peek() > 0 && app.FindById("ql-find-current-block") is not null));
        Assert.True(app.WaitUntil(() => store.QuickLookFindScrollOffsetY.Peek() > 0));
        app.Pump(3);

        Assert.Equal(1, store.QuickLookFindMatchCount.Peek());
        Assert.Equal("1 / 1", app.RequireById("ql-find-count").TextContent);
        var current = app.RequireById("ql-find-current-block");
        Assert.True(current.HasClass("ql-find-current-block"));
        Assert.True(current.HasClass("preview-md-block"));
        Assert.Contains("最终目标标题", current.TextContent);
        var scroller = store.QuickLookScrollRef.Current!.ScrollController ?? store.QuickLookScrollRef.Current!.GetScrollContainer();
        Assert.NotNull(scroller);
        Assert.True(scroller!.OffsetY > 0);
        var scrollRect = store.QuickLookScrollRef.Current!.BoundingRect;
        var blockRect = current.BoundingRect;
        Assert.True(blockRect.Bottom >= scrollRect.Y && blockRect.Y <= scrollRect.Bottom, $"active markdown block {blockRect} should be visible in {scrollRect}");
        AssertNoDiagnostics(app);
    }

    [Fact]
    public async Task QuickLookFindUI_NextItemNavigation_ClosesFindBarAndResetsState()
    {
        using var ws = new TempWorkspace("qlfind-ui-nav");
        string folder = ws.Dir("data");
        string first = ws.Write("data/a.txt", "alpha alpha alpha");
        ws.Write("data/b.txt", "beta");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, first, "a.txt");

        app.Click(app.RequireById("ql-find-toggle"));
        store.SetQuickLookFindQuery("alpha");
        app.Pump(2);
        Assert.Equal("1 / 3", app.RequireById("ql-find-count").TextContent);
        Assert.NotNull(app.FindById("ql-find-current-line"));

        app.Click(app.RequireById("ql-next"));
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Name == "b.txt"));
        app.Pump(3);
        Assert.False(store.QuickLookFindOpen.Peek());
        Assert.Equal("", store.QuickLookFindQuery.Peek());
        Assert.Equal(0, store.QuickLookFindMatchCount.Peek());
        Assert.Null(app.FindById("ql-find-bar"));
        Assert.Null(app.FindById("ql-find-current-line"));

        // Find can be reopened on the new item.
        app.Click(app.RequireById("ql-find-toggle"));
        Assert.True(store.QuickLookFindOpen.Peek());
        Assert.True(store.QuickLookFindSupported.Peek());
        Assert.Equal("0 / 0", app.RequireById("ql-find-count").TextContent);
        AssertNoDiagnostics(app);
    }

    [Fact]
    public async Task QuickLookFindUI_CloseQuickLook_ClosesFindBarAndRestoresFocus()
    {
        using var ws = new TempWorkspace("qlfind-ui-close");
        string folder = ws.Dir("data");
        string file = ws.Write("data/note.txt", "alpha beta");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, file, "note.txt");

        app.PressKey(PhysicalKey.KeyF, KeyModifiers.Control);
        Assert.True(store.QuickLookFindOpen.Peek());
        app.Click(app.RequireById("ql-close"));
        Assert.False(store.QuickLookOpen.Peek());
        Assert.False(store.QuickLookFindOpen.Peek());
        Assert.Equal("", store.QuickLookFindQuery.Peek());
        app.Pump(3);
        Assert.True(app.RequireById("app-root").IsFocused);
        AssertNoDiagnostics(app);
    }

    [Fact]
    public async Task QuickLookFindUI_ExistingQuickLookKeys_WorkWhenFindClosed()
    {
        using var ws = new TempWorkspace("qlfind-ui-existing-keys");
        string folder = ws.Dir("data");
        var lines = Enumerable.Range(1, 220).Select(i => $"line {i:D3} alpha content").ToArray();
        string file = ws.Write("data/long.txt", string.Join("\n", lines));
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, file, "long.txt");

        var scroller = store.QuickLookScrollRef.Current!.ScrollController ?? store.QuickLookScrollRef.Current!.GetScrollContainer();
        Assert.NotNull(scroller);
        app.PressKey(PhysicalKey.PageDown);
        Assert.True(scroller!.OffsetY > 0);
        app.PressKey(PhysicalKey.Home);
        Assert.Equal(0, scroller.OffsetY, 1);
        app.PressKey(PhysicalKey.Space);
        Assert.False(store.QuickLookOpen.Peek());
        app.Pump(3);
        Assert.True(app.RequireById("app-root").IsFocused);
        AssertNoDiagnostics(app);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QuickLookFindUI_DarkAndLightThemes_RenderWithZeroDiagnostics(bool light)
    {
        using var ws = new TempWorkspace(light ? "qlfind-ui-light" : "qlfind-ui-dark");
        string folder = ws.Dir("data");
        string file = ws.Write("data/note.txt", "alpha\nbeta alpha\ngamma");
        using var store = NewStore();
        store.SetLight(light);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(folder));
        await OpenQuickLookUiAsync(app, store, file, "note.txt");

        app.Click(app.RequireById("ql-find-toggle"));
        app.SendText("alpha");
        app.Pump(3);
        Assert.True(store.QuickLookFindOpen.Peek());
        Assert.Equal("1 / 2", app.RequireById("ql-find-count").TextContent);
        Assert.NotNull(app.FindById("ql-find-current-line"));
        Assert.NotNull(app.FindById("ql-find-bar"));
        var window = app.Descendants().First(e => e.HasClass("ql-window"));
        Assert.NotNull(window);
        AssertNoDiagnostics(app);
    }
}
