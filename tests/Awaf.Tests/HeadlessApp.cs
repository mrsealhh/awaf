using System.Diagnostics;
using Awaf.App;
using AwAUI;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.Themes.Fluent;
using AwAUI.UI;

namespace Awaf.Tests;

/// <summary>Mounts the real Awaf desktop application in AwAUI's headless platform with deterministic frames.</summary>
internal sealed class HeadlessApp : IDisposable
{
    readonly SoftwareRenderBackend _renderer;
    readonly SingleViewApplicationLifetime _lifetime;
    readonly IDisposable _session;

    HeadlessApp(HeadlessPlatform platform, HeadlessWindow window, SoftwareRenderBackend renderer, ManualUIClock clock,
        SingleViewApplicationLifetime lifetime, IDisposable session, AwafStore store)
    {
        Platform = platform;
        Window = window;
        _renderer = renderer;
        Clock = clock;
        _lifetime = lifetime;
        _session = session;
        Store = store;
    }

    public HeadlessPlatform Platform { get; }
    public HeadlessWindow Window { get; }
    public ManualUIClock Clock { get; }
    public AwafStore Store { get; }
    public UIHost Host => _lifetime.Host ?? throw new InvalidOperationException("Headless host not attached.");
    public int ErrorCount { get; private set; }
    public int WarningCount { get; private set; }
    public string? LastError { get; private set; }
    public string? LastWarning { get; private set; }

    public static HeadlessApp Start(AwafStore store, int width = 1440, int height = 900, int frames = 3) =>
        StartWithApplication(new AwafDesktopApplication(store), store, width, height, frames);

    internal static HeadlessApp StartWithApplication(Application application, AwafStore store, int width, int height, int frames = 3)
    {
        // xUnit installs its own SynchronizationContext; clear it so store continuations marshal through
        // AwAUI's headless dispatcher (pumped by Pump/Tick) instead of waiting on xUnit while we pump.
        SynchronizationContext.SetSynchronizationContext(null);
        var platform = new HeadlessPlatform { DefaultScale = 1.0 };
        var window = (HeadlessWindow)platform.CreateWindow(new WindowOptions { Title = "Awaf test", Size = new Size(width, height) });
        var renderer = new SoftwareRenderBackend();
        var clock = new ManualUIClock();
        HeadlessApp? app = null;

        var lifetime = new SingleViewApplicationLifetime(window, platform, renderer, CreateTextEngine())
        {
            HostConfiguring = host =>
            {
                host.Root.Clock = clock;
                host.Root.Diagnostic += d =>
                {
                    if (d.Severity == DiagnosticSeverity.Error)
                    {
                        if (app is not null) { app.ErrorCount++; app.LastError = d.ToString(); }
                        Console.Error.WriteLine(d.ToString());
                    }
                    else if (d.Severity == DiagnosticSeverity.Warning)
                    {
                        if (app is not null) { app.WarningCount++; app.LastWarning = d.ToString(); }
                        Console.Error.WriteLine(d.ToString());
                    }
                };
                host.UseFluentTheme();
                store.RegisterHost(host.Root);
            },
        };

        var session = lifetime.Attach(application, []);
        app = new HeadlessApp(platform, window, renderer, clock, lifetime, session, store);
        app.Pump(frames);
        return app;
    }

    public IEnumerable<Element> Descendants()
    {
        var stack = new Stack<Element>();
        stack.Push(Host.Root.RootElement);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            yield return element;
            for (int i = element.Children.Count - 1; i >= 0; i--) stack.Push(element.Children[i]);
        }
    }

    public Element? FindById(string id) => Descendants().FirstOrDefault(e => e.Id == id);

    public Element RequireById(string id) => FindById(id) ?? throw new InvalidOperationException("Element not found: " + id);

    public void Tick()
    {
        Clock.Advance(Platform.FrameInterval);
        Platform.RunFrame();
    }

    public void Pump(int frames, int delayMs = 0)
    {
        for (int i = 0; i < frames; i++)
        {
            Tick();
            if (delayMs > 0) Thread.Sleep(delayMs);
        }
    }

    public bool WaitUntil(Func<bool> condition, int timeoutMs = 15000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
        {
            Pump(1);
            Thread.Sleep(16);
        }
        return condition();
    }

    /// <summary>Starts navigation and pumps frames until the folder listing settles.</summary>
    public bool Navigate(string folder, string? selectPath = null, int timeoutMs = 7000)
    {
        _ = Store.NavigateAsync(folder, addToHistory: true, forceReload: true, selectPath: selectPath);
        Pump(1);
        bool ok = WaitUntil(() =>
        {
            var listing = Store.Listing.Peek();
            return !listing.Loading && string.Equals(listing.Path, Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase);
        }, timeoutMs);
        Pump(2);
        if (!ok)
        {
            var l = Store.Listing.Peek();
            throw new InvalidOperationException($"navigation did not settle: want={folder}; got={l.Path}; loading={l.Loading}; loadedAt={l.LoadedAt:O}; error={l.Error}; active={Store.ActiveTabModel.Location}; home={Store.IsHome}; count={l.Entries.Count}");
        }
        return ok;
    }

    public void Click(Element element)
    {
        var p = element.BoundingRect.Center;
        Window.SendPointer(new RawPointerEvent(RawPointerEventType.Move, PointerType.Mouse, 1, p, PointerButtons.None, PointerButtons.None, KeyModifiers.None, TimeSpan.Zero, 0.5f, 0, 0));
        Window.SendPointer(new RawPointerEvent(RawPointerEventType.Down, PointerType.Mouse, 1, p, PointerButtons.Left, PointerButtons.Left, KeyModifiers.None, TimeSpan.Zero, 0.5f, 0, 0));
        Window.SendPointer(new RawPointerEvent(RawPointerEventType.Up, PointerType.Mouse, 1, p, PointerButtons.Left, PointerButtons.None, KeyModifiers.None, TimeSpan.Zero, 0.5f, 0, 0));
        Pump(3);
    }

    public void RightClick(Element element)
    {
        var p = element.BoundingRect.Center;
        Window.SendPointer(new RawPointerEvent(RawPointerEventType.Move, PointerType.Mouse, 1, p, PointerButtons.None, PointerButtons.None, KeyModifiers.None, TimeSpan.Zero, 0.5f, 0, 0));
        Window.SendPointer(new RawPointerEvent(RawPointerEventType.Down, PointerType.Mouse, 1, p, PointerButtons.Right, PointerButtons.Right, KeyModifiers.None, TimeSpan.Zero, 0.5f, 0, 0));
        Window.SendPointer(new RawPointerEvent(RawPointerEventType.Up, PointerType.Mouse, 1, p, PointerButtons.Right, PointerButtons.None, KeyModifiers.None, TimeSpan.Zero, 0.5f, 0, 0));
        Pump(3);
    }

    public void PressKey(PhysicalKey key, KeyModifiers modifiers = KeyModifiers.None)
    {
        Window.TypeKey(key, modifiers);
        Pump(3);
    }

    public void SendText(string text)
    {
        Window.SendText(text);
        Pump(2);
    }

    public void Dispose()
    {
        try { _session.Dispose(); } catch { }
        _renderer.Dispose();
        // The single-view lifetime leaves thread-local dispatchers pointing at the disposed host.
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
    }

    internal static TextEngine CreateTextEngine()
    {
        var fonts = new FontCollection { SystemFonts = SystemFonts.Default };
        string fontsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");
        foreach (string file in new[] { "msyh.ttc", "segoeui.ttf", "seguisb.ttf", "consola.ttf" })
        {
            string fontFile = Path.Combine(fontsDir, file);
            if (!File.Exists(fontFile)) continue;
            try { fonts.RegisterFile(fontFile); } catch { }
        }
        foreach (string generic in new[] { "sans-serif", "system-ui", "ui-sans-serif", "serif" })
            fonts.SetGenericFamily(generic, "Microsoft YaHei UI");
        foreach (string generic in new[] { "monospace", "ui-monospace" })
            fonts.SetGenericFamily(generic, "Consolas");
        return new DefaultTextEngine(fonts);
    }
}
