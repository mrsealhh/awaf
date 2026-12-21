using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class QuickLookEnhancementsTests
{
    static AwafStore NewStore()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, restoreSession: false, autoLoad: false);
    }

    static string RepoAsset(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException("Test asset not found: " + relative);
    }

    static string CopyIconPng(TempWorkspace ws, string relative)
    {
        string source = RepoAsset(Path.Combine("docs", "assets", "awaf-icon.png"));
        string target = ws.PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
        return target;
    }

    static async Task<bool> WaitAsync(Func<bool> condition, int timeoutMs = 6000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs) await Task.Delay(20);
        return condition();
    }

    static async Task<AwafStore> OpenAsync(TempWorkspace ws, string folder)
    {
        var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        await store.NavigateAsync(folder);
        await WaitAsync(() =>
        {
            var listing = store.Listing.Peek();
            return !listing.Loading && listing.LoadedAt != DateTime.MinValue &&
                   string.Equals(listing.Path, Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase);
        });
        return store;
    }

    [Fact]
    public async Task QuickLookZoom_StoreStepsClampResetOnStepCloseAndKindChange()
    {
        using var ws = new TempWorkspace("ql-zoom-store");
        string data = ws.Dir("data");
        CopyIconPng(ws, "data/a.png");
        CopyIconPng(ws, "data/b.png");
        ws.Write("data/note.txt", "plain text");

        using var store = await OpenAsync(ws, data);
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());
        Assert.True(store.SelectPath(ws.PathOf("data/a.png")));
        store.OpenQuickLook();
        Assert.True(await WaitAsync(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data is { Kind: PreviewKind.Image }));
        Assert.NotNull(store.TryGetQuickLookImage());
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());

        store.ZoomQuickLookIn();
        Assert.Equal(125, store.QuickLookZoomPercent.Peek());
        store.ZoomQuickLookIn();
        Assert.Equal(150, store.QuickLookZoomPercent.Peek());
        store.ZoomQuickLookOut();
        Assert.Equal(125, store.QuickLookZoomPercent.Peek());

        store.SetQuickLookZoom(999);
        Assert.Equal(AwafStore.QuickLookZoomMax, store.QuickLookZoomPercent.Peek());
        store.ZoomQuickLookIn();
        Assert.Equal(400, store.QuickLookZoomPercent.Peek());

        store.SetQuickLookZoom(1);
        Assert.Equal(AwafStore.QuickLookZoomMin, store.QuickLookZoomPercent.Peek());
        store.ZoomQuickLookOut();
        Assert.Equal(50, store.QuickLookZoomPercent.Peek());

        store.ZoomQuickLookReset();
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());

        // Navigating to the next item resets zoom immediately.
        store.SetQuickLookZoom(200);
        store.QuickLookStep(1);
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());
        Assert.True(await WaitAsync(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Name == "b.png"));
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());

        // Closing resets zoom; reopening starts at 100%.
        store.SetQuickLookZoom(175);
        store.CloseQuickLook();
        Assert.False(store.QuickLookOpen.Peek());
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());
        store.OpenQuickLook();
        Assert.True(await WaitAsync(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data is not null));
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());

        // Switching to a non-image preview kind resets zoom as well.
        store.SetQuickLookZoom(250);
        Assert.True(store.SelectPath(ws.PathOf("data/note.txt")));
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());
        Assert.True(await WaitAsync(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Name == "note.txt"));
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());
        Assert.Null(store.TryGetQuickLookImage());
        Assert.NotNull(store.TryGetQuickLookText());
    }

    [Fact]
    public void PreviewCopyText_ResolvesRawBoundedTextAndRejectsOtherKinds()
    {
        using var store = NewStore();
        var text = new PreviewData("a.txt", "a.txt", PreviewKind.Text, FileKind.Text, 12, DateTime.MinValue, DateTime.MinValue, Text: "hello\r\nworld", Truncated: true);
        Assert.Equal("hello\r\nworld", AwafStore.PreviewCopyText(text));
        Assert.Equal("hello\r\nworld", store.ResolvePreviewCopyText(text));

        Assert.Null(AwafStore.PreviewCopyText(text with { Text = "" }));
        Assert.Null(AwafStore.PreviewCopyText(text with { Text = null }));
        Assert.Null(AwafStore.PreviewCopyText(text with { Kind = PreviewKind.Image }));
        Assert.Null(AwafStore.PreviewCopyText(null));

        Assert.False(store.CopyPreviewText(null));
        Assert.Equal(NoticeKind.Info, store.Notice.Peek()?.Kind);
        Assert.False(store.CopyPreviewText(text with { Text = "" }));
    }

    [Fact]
    public void QuickLookImage_ZoomControlsKeyboardAndReset_OnNavigationKindChangeAndClose()
    {
        using var ws = new TempWorkspace("ui-ql-zoom");
        string data = ws.Dir("data");
        string imageA = CopyIconPng(ws, "data/a.png");
        CopyIconPng(ws, "data/b.png");
        ws.Write("data/doc.md", "# Doc\nbody");
        ws.Write("data/note.txt", "plain note");

        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        Assert.True(store.SelectPath(imageA));
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data?.Name == "a.png"));
        app.Pump(2);
        Assert.NotNull(app.FindById("preview-image"));
        Assert.Null(app.FindById("preview-copy-text"));
        Assert.NotNull(app.FindById("preview-copy-path"));

        app.PressKey(PhysicalKey.Space);
        Assert.True(store.QuickLookOpen.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data is { Kind: PreviewKind.Image, Name: "a.png" }));
        app.Pump(3);

        Assert.NotNull(app.FindById("ql-image"));
        Assert.NotNull(app.FindById("ql-image-stage"));
        Assert.NotNull(app.FindById("ql-zoom-in"));
        Assert.NotNull(app.FindById("ql-zoom-out"));
        Assert.NotNull(app.FindById("ql-zoom-reset"));
        Assert.Equal("100%", app.RequireById("ql-zoom-percent").TextContent);
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());
        Assert.Null(app.FindById("ql-copy-text"));

        // Toolbar zoom in / reset.
        app.Click(app.RequireById("ql-zoom-in"));
        Assert.Equal(125, store.QuickLookZoomPercent.Peek());
        Assert.Equal("125%", app.RequireById("ql-zoom-percent").TextContent);
        Assert.Contains("width:125%", app.RequireById("ql-image-stage").InlineStyle);
        var media = app.Descendants().First(e => e.HasClass("preview-media") && e.HasClass("is-large"));
        Assert.True(media.HasClass("is-zoomed-in"));

        app.Click(app.RequireById("ql-zoom-reset"));
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());
        Assert.Equal("100%", app.RequireById("ql-zoom-percent").TextContent);

        app.Click(app.RequireById("ql-zoom-out"));
        Assert.Equal(75, store.QuickLookZoomPercent.Peek());
        Assert.Equal("75%", app.RequireById("ql-zoom-percent").TextContent);
        Assert.True(app.Descendants().First(e => e.HasClass("preview-media") && e.HasClass("is-large")).HasClass("is-zoomed-out"));
        app.Click(app.RequireById("ql-zoom-reset"));
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());

        // Keyboard: "=" / "+" zoom in, "-" zoom out, "0" / "1" reset.
        app.PressKey(PhysicalKey.Equal);
        Assert.Equal(125, store.QuickLookZoomPercent.Peek());
        Assert.Equal("125%", app.RequireById("ql-zoom-percent").TextContent);
        app.PressKey(PhysicalKey.Equal, KeyModifiers.Shift);
        Assert.Equal(150, store.QuickLookZoomPercent.Peek());
        app.PressKey(PhysicalKey.Minus);
        Assert.Equal(125, store.QuickLookZoomPercent.Peek());
        app.PressKey(PhysicalKey.Digit0);
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());
        app.PressKey(PhysicalKey.Equal);
        app.PressKey(PhysicalKey.Digit1);
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());

        // Clamping through the keyboard at the upper bound.
        for (int i = 0; i < 20; i++) app.PressKey(PhysicalKey.Equal);
        Assert.Equal(AwafStore.QuickLookZoomMax, store.QuickLookZoomPercent.Peek());
        Assert.Equal("400%", app.RequireById("ql-zoom-percent").TextContent);
        Assert.True(app.RequireById("ql-zoom-in").IsDisabled);
        app.PressKey(PhysicalKey.Digit0);
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());

        // Copy path works in Quick Look for non-text targets.
        app.Click(app.RequireById("ql-copy-path"));
        Assert.True(app.WaitUntil(() => store.Notice.Peek()?.Text == "路径已复制到剪贴板"));
        Assert.Equal(imageA, app.Platform.HeadlessClipboard.Text);

        // Zoomed image stage is scrollable for panning.
        app.Click(app.RequireById("ql-zoom-in"));
        app.Click(app.RequireById("ql-zoom-in"));
        app.Pump(2);
        var scroll = app.Descendants().First(e => e.HasClass("preview-media") && e.HasClass("is-large")).ScrollController;
        Assert.NotNull(scroll);
        Assert.True(scroll!.MaxOffset.X > 0 || scroll.MaxOffset.Y > 0, "zoomed image stage should overflow for panning");

        // Arrows navigate to the next item and reset zoom.
        app.PressKey(PhysicalKey.ArrowRight);
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Name == "b.png"));
        app.Pump(3);
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());
        Assert.Equal("100%", app.RequireById("ql-zoom-percent").TextContent);

        // Navigating to a text preview resets zoom and removes image-only controls.
        app.Click(app.RequireById("ql-zoom-in"));
        Assert.Equal(125, store.QuickLookZoomPercent.Peek());
        app.PressKey(PhysicalKey.ArrowRight);
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Name == "doc.md"));
        app.Pump(3);
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());
        Assert.Null(app.FindById("ql-zoom-in"));
        Assert.Null(app.FindById("ql-zoom-percent"));
        Assert.NotNull(app.FindById("ql-copy-text"));

        // Closing resets zoom; reopening starts fit at 100%.
        Assert.True(store.SelectPath(imageA));
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Name == "a.png"));
        app.Pump(3);
        app.Click(app.RequireById("ql-zoom-in"));
        Assert.Equal(125, store.QuickLookZoomPercent.Peek());
        app.PressKey(PhysicalKey.Escape);
        Assert.False(store.QuickLookOpen.Peek());
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());
        app.Pump(2);
        app.PressKey(PhysicalKey.Space);
        Assert.True(store.QuickLookOpen.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Name == "a.png"));
        app.Pump(3);
        Assert.Equal(100, store.QuickLookZoomPercent.Peek());
        Assert.Equal("100%", app.RequireById("ql-zoom-percent").TextContent);
        app.PressKey(PhysicalKey.Escape);
        app.Pump(2);
        Assert.False(store.QuickLookOpen.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void PreviewPaneAndQuickLook_CopyTextAndPath_UseClipboardAndToast()
    {
        using var ws = new TempWorkspace("ui-ql-copy");
        string data = ws.Dir("data");
        const string noteText = "hello copy body\nline 2";
        const string markdownText = "# Heading\nRaw **markdown**\n";
        string note = ws.Write("data/note.txt", noteText);
        string markdown = ws.Write("data/readme.md", markdownText);

        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        Assert.True(store.SelectPath(note));
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data?.Kind == PreviewKind.Text && store.Preview.Peek().Data?.Name == "note.txt"));
        app.Pump(3);

        var previewCopy = app.RequireById("preview-copy-text");
        Assert.False(previewCopy.IsDisabled);
        app.Click(previewCopy);
        Assert.True(app.WaitUntil(() => store.Notice.Peek()?.Text == "已复制文本" && store.Notice.Peek()?.Kind == NoticeKind.Success));
        Assert.Equal(noteText, store.LastCopiedText.Peek());
        Assert.Equal(noteText, app.Platform.HeadlessClipboard.Text);

        // Quick Look copy text + copy path (return focus from the clicked button first).
        store.RestoreAppFocusSoon();
        app.Pump(2);
        app.PressKey(PhysicalKey.Space);
        Assert.True(store.QuickLookOpen.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Name == "note.txt"));
        app.Pump(3);
        Assert.NotNull(app.FindById("ql-copy-text"));
        Assert.NotNull(app.FindById("ql-copy-path"));

        store.LastCopiedText.Value = null;
        app.Click(app.RequireById("ql-copy-text"));
        Assert.True(app.WaitUntil(() => store.Notice.Peek()?.Text == "已复制文本" && store.Notice.Peek()?.Kind == NoticeKind.Success));
        Assert.Equal(noteText, store.LastCopiedText.Peek());
        Assert.Equal(noteText, app.Platform.HeadlessClipboard.Text);

        app.Click(app.RequireById("ql-copy-path"));
        Assert.True(app.WaitUntil(() => store.Notice.Peek()?.Text == "路径已复制到剪贴板"));
        Assert.Equal(note, app.Platform.HeadlessClipboard.Text);

        app.PressKey(PhysicalKey.Escape);
        app.Pump(2);
        Assert.False(store.QuickLookOpen.Peek());

        // Markdown copies raw source, not rendered text; tooltip clarifies source vs preview text.
        Assert.True(store.SelectPath(markdown));
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data?.Name == "readme.md"));
        app.Pump(3);
        Assert.Contains("Markdown", app.RequireById("preview-copy-text").GetAttribute("title") ?? "");
        app.Click(app.RequireById("preview-copy-text"));
        Assert.True(app.WaitUntil(() => store.LastCopiedText.Peek() == markdownText && store.Notice.Peek()?.Text == "已复制文本"));
        Assert.Equal(markdownText, app.Platform.HeadlessClipboard.Text);

        store.RestoreAppFocusSoon();
        app.Pump(2);
        app.PressKey(PhysicalKey.Space);
        Assert.True(store.QuickLookOpen.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Name == "readme.md"));
        app.Pump(3);
        Assert.Contains("Markdown", app.RequireById("ql-copy-text").GetAttribute("title") ?? "");
        store.LastCopiedText.Value = null;
        app.PressKey(PhysicalKey.KeyC, KeyModifiers.Control);
        Assert.True(app.WaitUntil(() => store.LastCopiedText.Peek() == markdownText && store.Notice.Peek()?.Text == "已复制文本"));
        Assert.Equal(markdownText, app.Platform.HeadlessClipboard.Text);

        app.PressKey(PhysicalKey.Escape);
        app.Pump(2);
        Assert.False(store.QuickLookOpen.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void QuickLookLongText_KeyboardPagingScrollsScrollableContent()
    {
        using var ws = new TempWorkspace("ui-ql-scroll");
        string data = ws.Dir("data");
        string longPath = ws.Write("data/long.txt", string.Join("\n", Enumerable.Range(1, 320).Select(i => $"line {i:D3} of a long preview document")));

        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);
        Assert.True(store.SelectPath(longPath));
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data?.Name == "long.txt"));
        app.PressKey(PhysicalKey.Space);
        Assert.True(store.QuickLookOpen.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Name == "long.txt"));
        app.Pump(4);

        var scroller = store.QuickLookScrollRef.Current?.ScrollController ?? store.QuickLookScrollRef.Current?.GetScrollContainer();
        Assert.NotNull(scroller);
        Assert.True(scroller!.MaxOffset.Y > 0, "long Quick Look text should overflow the scroll stage");

        double start = scroller.OffsetY;
        app.PressKey(PhysicalKey.PageDown);
        Assert.True(scroller.OffsetY > start, "PageDown should scroll Quick Look content");
        double afterPage = scroller.OffsetY;

        app.PressKey(PhysicalKey.End);
        Assert.True(scroller.OffsetY >= afterPage);
        Assert.Equal(scroller.MaxOffset.Y, scroller.OffsetY, 1);

        app.PressKey(PhysicalKey.Home);
        Assert.Equal(0, scroller.OffsetY, 1);

        app.PressKey(PhysicalKey.PageDown);
        double afterSecondPage = scroller.OffsetY;
        Assert.True(afterSecondPage > 0);
        app.PressKey(PhysicalKey.PageUp);
        Assert.True(scroller.OffsetY < afterSecondPage);
        app.PressKey(PhysicalKey.Escape);
        app.Pump(2);
        Assert.False(store.QuickLookOpen.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
