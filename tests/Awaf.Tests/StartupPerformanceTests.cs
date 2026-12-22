using System.Diagnostics;
using Awaf.App;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.Tests;

/// <summary>
/// v0.10 startup/responsiveness contract: deferred tray + single-instance server after the first window/frame,
/// non-blocking Shell icons (glyph first, background resolve, reactive swap), bounded async icon queues, and the
/// opt-in startup trace. Timing assertions are generous and deterministic via test seams instead of wall clock.
/// </summary>
public sealed class StartupPerformanceTests
{
    // ---- Helpers --------------------------------------------------------------------------------------

    static AwafStore NewStore(bool persist = false, string? settingsPath = null, string? indexDirectory = null)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: persist, settingsPath: settingsPath, restoreSession: false, autoLoad: false, indexDirectory: indexDirectory);
    }

    static ShellIconPixels MakePixels(int width = 16, int height = 16, byte fill = 0x80)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = fill;
            rgba[i + 1] = (byte)(fill ^ 0x55);
            rgba[i + 2] = (byte)(fill ^ 0xAA);
            rgba[i + 3] = 255;
        }
        return new ShellIconPixels(width, height, rgba);
    }

    static void ResetIconService()
    {
        ShellIconService.ResolverOverride = null;
        ShellIconService.ClearCache();
    }

    static ShellIconRequest Req(string key) => new(key, "file" + key, 0x80, true, 16);

    static IEnumerable<Element> Subtree(Element root)
    {
        var stack = new Stack<Element>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            yield return element;
            foreach (var child in element.Children) stack.Push(child);
        }
    }

    static bool HasClass(Element? root, string cls) => root is not null && Subtree(root).Any(e => e.Classes.Contains(cls));

    static void WaitForWorkerExit(ShellIconLoader loader, int timeoutMs = 3000)
    {
        var sw = Stopwatch.StartNew();
        while (loader.IsWorkerAlive && sw.ElapsedMilliseconds < timeoutMs) Thread.Sleep(10);
    }

    // ---- StartupTrace ---------------------------------------------------------------------------------

    [Fact]
    public void StartupTrace_WhenDisabled_MarksAreNoOpsAndWriteNoFile()
    {
        string? old = Environment.GetEnvironmentVariable("AWAF_STARTUP_TRACE");
        try
        {
            Environment.SetEnvironmentVariable("AWAF_STARTUP_TRACE", null);
            StartupTrace.Start();
            Assert.False(StartupTrace.IsEnabled);
            StartupTrace.Mark("ignored");
            StartupTrace.MarkValue("ignored-value", 12.5);
            StartupTrace.MarkOnce("ignored-once");
            Assert.False(StartupTrace.IsEnabled);
        }
        finally
        {
            StartupTrace.Stop();
            Environment.SetEnvironmentVariable("AWAF_STARTUP_TRACE", old);
        }
    }

    [Fact]
    public void StartupTrace_WithFile_WritesMilestonesValuesAndMarkOnceDeduplicates()
    {
        using var ws = new TempWorkspace("trace-write");
        string traceFile = ws.PathOf("logs/trace.tsv");
        string? old = Environment.GetEnvironmentVariable("AWAF_STARTUP_TRACE");
        try
        {
            Environment.SetEnvironmentVariable("AWAF_STARTUP_TRACE", traceFile);
            StartupTrace.Start();
            Assert.True(StartupTrace.IsEnabled);
            StartupTrace.Mark("after-main");
            Thread.Sleep(15);
            StartupTrace.MarkValue("metric", 42.25);
            StartupTrace.MarkOnce("once-only");
            StartupTrace.MarkOnce("once-only");
            StartupTrace.Mark("last");

            // The trace file stays open (shared for readers) during the process; close it before reading with File.ReadAllLines.
            StartupTrace.Stop();
            string[] lines = File.ReadAllLines(traceFile);
            Assert.True(lines.Length >= 5, "expected main-entry + 4 marks, got " + lines.Length);
            var names = lines.Select(l => l.Split('\t')[0]).ToList();
            Assert.Equal("main-entry", names[0]);
            Assert.Contains("after-main", names);
            Assert.Contains("metric", names);
            Assert.Equal(1, names.Count(n => n == "once-only"));
            Assert.Equal("last", names[^1]);
            double afterMain = double.Parse(lines.First(l => l.StartsWith("after-main\t", StringComparison.Ordinal)).Split('\t')[1], System.Globalization.CultureInfo.InvariantCulture);
            double metric = double.Parse(lines.First(l => l.StartsWith("metric\t", StringComparison.Ordinal)).Split('\t')[1], System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(afterMain >= 0);
            Assert.True(metric >= afterMain);
            Assert.Equal(42.3, metric, 3); // trace values are written with one decimal for compact files
        }
        finally
        {
            StartupTrace.Stop();
            Environment.SetEnvironmentVariable("AWAF_STARTUP_TRACE", old);
        }
    }

    [Fact]
    public void StartupTrace_UnwritableTarget_DisablesTracingWithoutThrowing()
    {
        using var ws = new TempWorkspace("trace-bad");
        string existingDirectory = ws.Dir("is-a-directory");
        string? old = Environment.GetEnvironmentVariable("AWAF_STARTUP_TRACE");
        try
        {
            Environment.SetEnvironmentVariable("AWAF_STARTUP_TRACE", existingDirectory);
            StartupTrace.Start();
            Assert.False(StartupTrace.IsEnabled);
            StartupTrace.Mark("ignored");
            StartupTrace.MarkValue("ignored", 1);
            StartupTrace.MarkOnce("ignored");
            Assert.False(StartupTrace.IsEnabled);
        }
        finally
        {
            StartupTrace.Stop();
            Environment.SetEnvironmentVariable("AWAF_STARTUP_TRACE", old);
        }
    }

    // ---- Deferred tray --------------------------------------------------------------------------------

    [Fact]
    public void DeferredTray_Schedule_DoesNotStartBeforeTimerCallbackFires()
    {
        using var store = NewStore();
        var captured = new List<(Action Callback, int Delay)>();
        int created = 0;
        using var controller = new DeferredTrayController(store, () =>
        {
            created++;
            return new TrayIconService(store, native: false, uiDispatch: a => a());
        }, (callback, delay) => captured.Add((callback, delay)));

        controller.Schedule(200);
        Assert.Single(captured);
        Assert.Equal(200, captured[0].Delay);
        Assert.Equal(0, created);
        Assert.False(controller.IsStarted);
        Assert.True(controller.HasPendingStart);
        Assert.False(store.TrayAvailable);
        Assert.Equal(0, controller.StartCount);
    }

    [Fact]
    public void DeferredTray_TimerCallback_StartsOnceAndMarksStoreAvailable()
    {
        using var store = NewStore();
        var captured = new List<Action>();
        TrayIconService? createdService = null;
        int created = 0;
        using var controller = new DeferredTrayController(store, () =>
        {
            created++;
            createdService = new TrayIconService(store, native: false, uiDispatch: a => a());
            return createdService;
        }, (callback, _) => captured.Add(callback));

        controller.Schedule(120);
        captured[0]();
        captured[0](); // a stale timer callback racing the reschedule must not start a second tray

        Assert.Equal(1, created);
        Assert.Equal(1, controller.StartCount);
        Assert.True(controller.IsStarted);
        Assert.False(controller.HasPendingStart);
        Assert.True(store.TrayAvailable);
        Assert.NotNull(createdService);
        Assert.True(createdService!.IsIconVisible);
        Assert.Same(createdService, controller.Service);
    }

    [Fact]
    public void DeferredTray_RescheduleOnlyMovesDeadlineEarlier()
    {
        using var store = NewStore();
        var delays = new List<int>();
        Action? latest = null;
        using var controller = new DeferredTrayController(store, () => new TrayIconService(store, native: false, uiDispatch: a => a()),
            (callback, delay) => { delays.Add(delay); latest = callback; });

        controller.Schedule(350); // fallback scheduled at window creation
        controller.Schedule(120); // first frame arrives earlier -> shortens the delay
        controller.Schedule(500); // later deadline must be ignored
        controller.Schedule(150); // still later than the pending 120 -> ignored

        Assert.Equal([350, 120], delays);
        Assert.NotNull(latest);
        latest!();
        Assert.Equal(1, controller.StartCount);
        controller.Schedule(10); // already started: no-op
        Assert.Equal([350, 120], delays);
    }

    [Fact]
    public void DeferredTray_DisposeBeforeCallback_CancelsAndLateCallbackNeverCreatesTray()
    {
        using var store = NewStore();
        Action? pending = null;
        int created = 0;
        var controller = new DeferredTrayController(store, () =>
        {
            created++;
            return new TrayIconService(store, native: false, uiDispatch: a => a());
        }, (callback, _) => pending = callback);

        controller.Schedule(150);
        Assert.True(controller.HasPendingStart);
        controller.Dispose();
        Assert.False(controller.HasPendingStart);
        Assert.False(controller.IsStarted);
        Assert.Null(controller.Service);

        pending!(); // timer callback was already queued on the dispatcher when the window closed
        Assert.Equal(0, created);
        Assert.Equal(0, controller.StartCount);
        Assert.False(store.TrayAvailable);
        controller.Dispose();
    }

    [Fact]
    public void DeferredTray_DisposeAfterStart_DisposesServiceAndClearsStoreAvailability()
    {
        using var store = NewStore();
        Action? pending = null;
        TrayIconService? service = null;
        var controller = new DeferredTrayController(store, () =>
        {
            service = new TrayIconService(store, native: false, uiDispatch: a => a());
            return service;
        }, (callback, _) => pending = callback);

        controller.Schedule(50);
        pending!();
        Assert.True(store.TrayAvailable);
        Assert.True(service!.IsIconVisible);

        controller.Dispose();
        Assert.False(service.IsIconVisible);
        Assert.False(store.TrayAvailable);
        Assert.Null(controller.Service);
        Assert.False(controller.IsStarted);
        controller.Dispose();
        Assert.Equal(1, controller.StartCount);
    }

    [Fact]
    public void DeferredTray_StaleQueuedCallbackAfterStart_IsIgnored()
    {
        using var store = NewStore();
        var captured = new List<Action>();
        using var controller = new DeferredTrayController(store, () => new TrayIconService(store, native: false, uiDispatch: a => a()),
            (callback, _) => captured.Add(callback));
        controller.Schedule(30);
        controller.Schedule(10); // earlier reschedule, second callback queued
        Assert.Equal(2, captured.Count);
        captured[1]();
        Assert.True(controller.IsStarted);
        captured[0](); // stale callback after start
        Assert.Equal(1, controller.StartCount);
    }

    [Fact]
    public void DeferredTray_RealTimer_FiresThroughUiDispatcherAfterDelay()
    {
        using var store = NewStore();
        store.UseShellIcons.Value = false; // isolate timing from the Shell icon worker
        using var app = HeadlessApp.Start(store);
        int uiThread = Environment.CurrentManagedThreadId;
        int factoryThread = -1;
        using var controller = new DeferredTrayController(store, () =>
        {
            factoryThread = Environment.CurrentManagedThreadId;
            return new TrayIconService(store, native: false, uiDispatch: a => a());
        });

        controller.Schedule(30);
        Assert.Equal(0, controller.StartCount);
        Assert.False(store.TrayAvailable);
        Assert.True(app.WaitUntil(() => controller.IsStarted, 5000), "deferred tray timer should fire on the UI dispatcher");
        Assert.Equal(1, controller.StartCount);
        Assert.Equal(uiThread, factoryThread);
        Assert.True(store.TrayAvailable);
    }

    [Fact]
    public void Store_DeferredTray_BlocksMinimizeToTrayUntilAvailable()
    {
        using var store = NewStore();
        store.TrayHostDeferred = true;
        store.SetMinimizeToTray(true);
        Assert.False(store.CanHideToTray);

        store.MinimizeWindow();
        Assert.False(store.IsHiddenToTray);
        store.HideWindowToTray();
        Assert.False(store.IsHiddenToTray);
        Assert.Equal(0, store.TrayShowCount);

        store.SetTrayAvailable(true);
        Assert.True(store.CanHideToTray);
        store.MinimizeWindow();
        Assert.True(store.IsHiddenToTray);
        store.ShowWindowFromTray();
        Assert.False(store.IsHiddenToTray);

        store.SetTrayAvailable(false);
        store.MinimizeWindow();
        Assert.False(store.IsHiddenToTray);
    }

    [Fact]
    public void Store_NonDeferredTray_KeepsImmediateHideBehaviour()
    {
        using var store = NewStore();
        store.SetMinimizeToTray(true);
        Assert.False(store.TrayHostDeferred);
        Assert.True(store.CanHideToTray);
        store.MinimizeWindow();
        Assert.True(store.IsHiddenToTray);
    }

    // ---- Single-instance deferred pipe server ---------------------------------------------------------

    [Fact]
    public async Task SingleInstance_Deferred_DoesNotListenUntilStartServer_ThenDeliversRetriedSend()
    {
        string scope = "test-" + Guid.NewGuid().ToString("N");
        string? received = null;
        using var signal = new ManualResetEventSlim(false);
        var server = SingleInstance.TryAcquire(path => { received = path; signal.Set(); }, scope, deferServerStart: true);
        Assert.NotNull(server);
        Assert.False(server!.IsServerStarted);
        try
        {
            string expected = @"C:\资料\a b\file.txt";
            Task<bool> send = Task.Run(() => SingleInstance.TrySend(expected, scope, timeoutMs: 12000));
            await Task.Delay(150);
            Assert.False(send.IsCompleted, "no pipe listener exists before StartServer, so the second instance must be retrying");

            server.StartServer();
            Assert.True(server.IsServerStarted);
            bool delivered = true;
            try { await send.WaitAsync(TimeSpan.FromSeconds(12)); }
            catch (TimeoutException) { delivered = false; }
            Assert.True(delivered, "second instance retry should connect once the deferred server starts");
            Assert.True(await send);
            Assert.True(signal.Wait(10000));
            Assert.Equal(expected, received);
        }
        finally
        {
            server.Dispose();
        }
    }

    [Fact]
    public void SingleInstance_Deferred_SecondAcquireStillFailsOnMutexBeforeServerStarts()
    {
        string scope = "test-" + Guid.NewGuid().ToString("N");
        var server = SingleInstance.TryAcquire(_ => { }, scope, deferServerStart: true);
        Assert.NotNull(server);
        try
        {
            Assert.False(server!.IsServerStarted);
            Assert.Null(SingleInstance.TryAcquire(_ => { }, scope, deferServerStart: true));
            Assert.Null(SingleInstance.TryAcquire(_ => { }, scope));
        }
        finally
        {
            server.Dispose();
        }
    }

    [Fact]
    public void SingleInstance_Deferred_StartServerWithDelay_RetriesUntilDelayedListener()
    {
        string scope = "test-" + Guid.NewGuid().ToString("N");
        string? received = null;
        using var signal = new ManualResetEventSlim(false);
        var server = SingleInstance.TryAcquire(path => { received = path; signal.Set(); }, scope, deferServerStart: true);
        Assert.NotNull(server);
        try
        {
            server!.StartServer(delayMs: 120);
            Assert.True(server.IsServerStarted);
            server.StartServer(); // idempotent: must not create a second pipe loop
            Assert.True(SingleInstance.TrySend(@"C:\work\plan.txt", scope, timeoutMs: 12000));
            Assert.True(signal.Wait(10000));
            Assert.Equal(@"C:\work\plan.txt", received);
        }
        finally
        {
            server?.Dispose();
        }
    }

    [Fact]
    public void SingleInstance_Deferred_DisposeBeforeStart_ReleasesMutexAndIgnoresLaterStart()
    {
        string scope = "test-" + Guid.NewGuid().ToString("N");
        var server = SingleInstance.TryAcquire(_ => { }, scope, deferServerStart: true);
        Assert.NotNull(server);
        server!.Dispose();
        server.Dispose();
        server.StartServer(); // late start after dispose must be ignored
        Assert.False(server.IsServerStarted);
        Assert.False(SingleInstance.TrySend(null, scope, timeoutMs: 120));

        var again = SingleInstance.TryAcquire(_ => { }, scope, deferServerStart: true);
        Assert.NotNull(again);
        Assert.False(again!.IsServerStarted);
        again.Dispose();
    }

    [Fact]
    public void SingleInstance_DefaultAcquire_StartsServerImmediately()
    {
        string scope = "test-" + Guid.NewGuid().ToString("N");
        var server = SingleInstance.TryAcquire(_ => { }, scope);
        Assert.NotNull(server);
        try
        {
            Assert.True(server!.IsServerStarted);
            Assert.True(SingleInstance.TrySendToPipe(SingleInstanceProtocol.PipeName(scope), SingleInstanceProtocol.EncodeMessage(null), timeoutMs: 8000));
        }
        finally
        {
            server.Dispose();
        }
    }

    // ---- Shell icon cache / async loader --------------------------------------------------------------

    [Fact]
    public void ShellIconCache_LookupNeverInvokesResolver_AndReportsMissingCachedFailed()
    {
        ResetIconService();
        int calls = 0;
        ShellIconService.ResolverOverride = request =>
        {
            calls++;
            return request.Path.Contains("fail", StringComparison.Ordinal) ? null : MakePixels();
        };
        try
        {
            var ok = new ShellIconRequest("test:lookup-ok", "file.ok", 0x80, true, 16);
            var bad = new ShellIconRequest("test:lookup-fail", "file.fail", 0x80, true, 16);
            Assert.Equal(ShellIconLookup.Missing, ShellIconService.Lookup(ok, out _));
            Assert.Equal(ShellIconLookup.Missing, ShellIconService.Lookup(bad, out _));
            Assert.Equal(0, calls);

            Assert.True(ShellIconService.ResolveRequest(ok, out var info));
            Assert.Equal(1, calls);
            Assert.Equal(ShellIconLookup.Cached, ShellIconService.Lookup(ok, out var cached));
            Assert.Same(info.Source, cached.Source);
            Assert.Equal(1, calls);

            long version = ShellIconService.Version;
            ShellIconService.ClearCache();
            Assert.True(ShellIconService.Version > version);
            Assert.Equal(ShellIconLookup.Missing, ShellIconService.Lookup(ok, out _));
            Assert.Equal(1, calls); // lookup stayed cache-only after clear

            Assert.False(ShellIconService.ResolveRequest(bad, out _));
            Assert.Equal(2, calls);
            Assert.Equal(ShellIconLookup.Failed, ShellIconService.Lookup(bad, out _));
            Assert.Equal(2, calls);
        }
        finally
        {
            ResetIconService();
        }
    }

    [Fact]
    public void ShellIconLoader_DeduplicatesQueuedAndInFlightKeys()
    {
        using var store = NewStore();
        ResetIconService();
        var entered = new ManualResetEventSlim(false);
        var gate = new ManualResetEventSlim(false);
        int calls = 0;
        ShellIconService.ResolverOverride = _ =>
        {
            Interlocked.Increment(ref calls);
            entered.Set();
            gate.Wait(5000);
            return MakePixels();
        };
        try
        {
            using var loader = new ShellIconLoader(store);
            var request = Req("dedupe");
            Assert.True(loader.Enqueue(request));
            Assert.True(entered.Wait(3000), "worker should start resolving the first request");

            // In-flight duplicate and freshly queued duplicate are both rejected without queueing (the in-flight item
            // is tracked in _pending but no longer counted in PendingCount).
            Assert.False(loader.Enqueue(request));
            Assert.False(loader.Enqueue(request));
            Assert.Equal(2, loader.DedupedCount);
            Assert.Equal(0, loader.PendingCount);

            gate.Set();
            Assert.True(loader.WaitForIdle(5000));
            Assert.Equal(1, loader.ResolvedCount);
            Assert.Equal(0, loader.DroppedCount);
            Assert.Equal(1, calls);
        }
        finally
        {
            gate.Set();
            ResetIconService();
        }
    }

    [Fact]
    public void ShellIconLoader_BoundedQueue_DropsNewestAndAllowsRetryLater()
    {
        using var store = NewStore();
        ResetIconService();
        var entered = new ManualResetEventSlim(false);
        var gate = new ManualResetEventSlim(false);
        ShellIconService.ResolverOverride = _ =>
        {
            entered.Set();
            gate.Wait(5000);
            return MakePixels();
        };
        try
        {
            using var loader = new ShellIconLoader(store);
            Assert.True(loader.Enqueue(Req("first")));
            Assert.True(entered.Wait(3000));

            for (int i = 0; i < ShellIconLoader.MaxQueue; i++)
                Assert.True(loader.Enqueue(Req("queued-" + i)));
            Assert.Equal(ShellIconLoader.MaxQueue, loader.PendingCount);
            Assert.Equal(ShellIconLoader.MaxQueue, loader.QueueHighWater);

            var overflow = Req("overflow");
            Assert.False(loader.Enqueue(overflow));
            Assert.Equal(1, loader.DroppedCount);
            Assert.Equal(ShellIconLoader.MaxQueue, loader.PendingCount);

            gate.Set();
            Assert.True(loader.WaitForIdle(8000));
            Assert.Equal(ShellIconLoader.MaxQueue + 1, loader.ResolvedCount);
            Assert.Equal(ShellIconLoader.MaxQueue, loader.QueueHighWater);

            // The dropped key was never pending, so a later rebuild can enqueue and resolve it.
            Assert.True(loader.Enqueue(overflow));
            Assert.True(loader.WaitForIdle(5000));
            Assert.Equal(ShellIconLoader.MaxQueue + 2, loader.ResolvedCount);
        }
        finally
        {
            gate.Set();
            ResetIconService();
        }
    }

    [Fact]
    public void ShellIconLoader_Dispose_CancelsQueuedAndInFlightWorkWithoutNotifying()
    {
        using var store = NewStore();
        ResetIconService();
        var entered = new ManualResetEventSlim(false);
        var gate = new ManualResetEventSlim(false);
        ShellIconService.ResolverOverride = _ =>
        {
            entered.Set();
            gate.Wait(5000);
            return MakePixels();
        };
        try
        {
            var loader = new ShellIconLoader(store);
            Assert.True(loader.Enqueue(Req("inflight")));
            Assert.True(entered.Wait(3000));
            for (int i = 0; i < 5; i++) Assert.True(loader.Enqueue(Req("pending-" + i)));
            Assert.Equal(5, loader.PendingCount);

            loader.Dispose(); // joins up to 500 ms while the resolver is still blocked
            Assert.True(loader.IsDisposed);
            Assert.Equal(0, loader.PendingCount);
            Assert.False(loader.Enqueue(Req("after-dispose")));

            gate.Set();
            WaitForWorkerExit(loader);
            Assert.False(loader.IsWorkerAlive);
            Assert.Equal(0, loader.ResolvedCount);
            Assert.Equal(6, loader.CanceledCount); // 5 queued + 1 in-flight completion discarded
            Assert.Equal(0, store.ShellIconVersion.Peek());
            loader.Dispose();
        }
        finally
        {
            gate.Set();
            ResetIconService();
        }
    }

    [Fact]
    public void ShellIconLoader_CancelPending_DropsQueueButKeepsWorkerUsable()
    {
        using var store = NewStore();
        ResetIconService();
        var entered = new ManualResetEventSlim(false);
        var gate = new ManualResetEventSlim(false);
        ShellIconService.ResolverOverride = _ =>
        {
            entered.Set();
            gate.Wait(5000);
            return MakePixels();
        };
        try
        {
            using var loader = new ShellIconLoader(store);
            Assert.True(loader.Enqueue(Req("first")));
            Assert.True(entered.Wait(3000));
            for (int i = 0; i < 3; i++) Assert.True(loader.Enqueue(Req("cancel-" + i)));

            loader.CancelPending();
            Assert.Equal(0, loader.PendingCount);
            Assert.Equal(3, loader.CanceledCount);

            gate.Set();
            Assert.True(loader.WaitForIdle(5000));
            Assert.True(loader.IsWorkerAlive);
            Assert.Equal(1, loader.ResolvedCount);

            // Cancelled keys can be requested again, and the same worker resolves them.
            Assert.True(loader.Enqueue(Req("cancel-0")));
            Assert.True(loader.WaitForIdle(5000));
            Assert.Equal(2, loader.ResolvedCount);
        }
        finally
        {
            gate.Set();
            ResetIconService();
        }
    }

    [Fact]
    public void ShellIconLoader_Completion_BumpsStoreVersionOnUiThread()
    {
        using var store = NewStore();
        store.UseShellIcons.Value = false; // keep the home view from queueing anything on its own
        using var app = HeadlessApp.Start(store);
        ResetIconService();
        ShellIconService.ResolverOverride = _ => MakePixels();
        try
        {
            int before = store.ShellIconVersion.Peek();
            store.RequestShellIcon(Req("notify"));
            Assert.True(app.WaitUntil(() => store.ShellIconVersion.Peek() > before, 5000), "background completion should bump ShellIconVersion via the UI dispatcher");
            Assert.Equal(before + 1, store.ShellIconVersion.Peek());
        }
        finally
        {
            ResetIconService();
        }
    }

    [Fact]
    public void ShellIconLoader_StoreDispose_DisposesLoaderAndStopsWorker()
    {
        ResetIconService();
        int calls = 0;
        ShellIconService.ResolverOverride = _ =>
        {
            Interlocked.Increment(ref calls);
            return MakePixels();
        };
        try
        {
            var store = NewStore();
            store.SetShellIcons(true);
            store.RequestShellIcon(Req("lifetime"));
            var loader = store.ShellIconLoaderForTests;
            Assert.NotNull(loader);
            Assert.True(loader!.WaitForIdle(5000));
            store.Dispose();
            Assert.True(loader.IsDisposed);
            store.RequestShellIcon(Req("after-store-dispose")); // must not recreate a loader on a disposed store
            Assert.Null(store.ShellIconLoaderForTests);
            Assert.Equal(1, calls);
        }
        finally
        {
            ResetIconService();
        }
    }

    // ---- Headless UI: glyph first, icon after background resolution -----------------------------------

    [Fact]
    public void ShellIconUi_ForEntryPath_AndRecycleBin_BuildsRequestsWithoutBlocking()
    {
        using var ws = new TempWorkspace("icon-ui-api");
        string file = ws.Write("sample.txt", "x");
        using var store = NewStore();
        ResetIconService();
        var entered = new ManualResetEventSlim(false);
        var gate = new ManualResetEventSlim(false);
        ShellIconService.ResolverOverride = _ =>
        {
            entered.Set();
            gate.Wait(5000);
            return MakePixels();
        };
        try
        {
            var entry = new FileEntry(file, "sample.txt", ".txt", false, false, false, false, 1, DateTime.Now, DateTime.Now, FileKind.Document);
            Assert.Null(ShellIconUi.TryForEntry(store, entry));
            Assert.True(entered.Wait(3000), "cache miss should hand the request to the background loader");
            Assert.Null(ShellIconUi.TryForPath(store, file)); // duplicate key: deduplicated, still returns null immediately

            gate.Set();
            Assert.True(store.ShellIconLoaderForTests!.WaitForIdle(5000));
            Assert.NotNull(ShellIconUi.TryForEntry(store, entry));
            Assert.NotNull(ShellIconUi.TryForPath(store, file));

            store.SetShellIcons(false);
            Assert.Null(ShellIconUi.TryForEntry(store, entry));
            Assert.Null(ShellIconUi.TryForPath(store, file));
        }
        finally
        {
            gate.Set();
            ResetIconService();
        }
    }

    [Fact]
    public async Task Headless_ShellIcons_RenderGlyphFirstThenSwapToResolvedIcon()
    {
        using var ws = new TempWorkspace("icon-async-ui");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/alpha.txt", "alpha");
        ws.Write("profile/data/beta.txt", "beta");
        using var store = NewStore();
        ResetIconService();
        var entered = new ManualResetEventSlim(false);
        var gate = new ManualResetEventSlim(false);
        int calls = 0;
        ShellIconService.ResolverOverride = _ =>
        {
            Interlocked.Increment(ref calls);
            entered.Set();
            gate.Wait(5000);
            return MakePixels();
        };
        try
        {
            using var app = HeadlessApp.Start(store);
            Assert.True(app.Navigate(data)); // returns while the resolver is still blocked: the UI never waits on SHGetFileInfo
            app.Pump(2);
            Assert.True(entered.Wait(3000), "a background icon request should have started");
            Assert.Equal(1, calls); // both .txt rows share one extension request

            var row = app.RequireById("row-0");
            Assert.Contains(Subtree(row), e => e.Classes.Contains("icon-glyph"));
            Assert.DoesNotContain(Subtree(row), e => e.Classes.Contains("shell-icon"));

            gate.Set();
            Assert.True(app.WaitUntil(() => HasClass(app.FindById("row-0"), "shell-icon"), 5000), "resolved icon should replace the glyph after ShellIconVersion bumps");
            app.Pump(2);
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
            Assert.True(calls >= 1);
        }
        finally
        {
            gate.Set();
            ResetIconService();
        }
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Headless_HomeAndSidebar_ResolveShellIconsAfterBackgroundQueueCompletes()
    {
        using var store = NewStore();
        ResetIconService();
        var entered = new ManualResetEventSlim(false);
        var gate = new ManualResetEventSlim(false);
        int calls = 0;
        ShellIconService.ResolverOverride = _ =>
        {
            Interlocked.Increment(ref calls);
            entered.Set();
            gate.Wait(5000);
            return MakePixels();
        };
        try
        {
            using var app = HeadlessApp.Start(store); // Home builds with glyph fallbacks; no resolver call on the UI thread
            app.Pump(2);
            Assert.True(entered.Wait(3000), "Home/Sidebar should queue icon requests for quick places and drives");
            Assert.True(calls >= 1);

            Element? tile = app.Descendants().FirstOrDefault(e => e.Id is { } id && id.StartsWith("home-place-", StringComparison.Ordinal));
            Assert.NotNull(tile);
            Assert.False(HasClass(tile, "shell-icon"));

            gate.Set();
            Assert.True(app.WaitUntil(() =>
            {
                Element? current = app.Descendants().FirstOrDefault(e => e.Id is { } id && id.StartsWith("home-place-", StringComparison.Ordinal));
                return HasClass(current, "shell-icon");
            }, 8000), "Home quick-place tile should swap its glyph for the resolved Shell icon");
            app.Pump(2);
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }
        finally
        {
            gate.Set();
            ResetIconService();
        }
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Headless_ShellIconsDisabled_NeverQueuesBackgroundWork()
    {
        using var ws = new TempWorkspace("icon-disabled-ui");
        string data = ws.Dir("profile/data");
        ws.Write("profile/data/alpha.txt", "alpha");
        using var store = NewStore();
        store.UseShellIcons.Value = false;
        ResetIconService();
        int calls = 0;
        ShellIconService.ResolverOverride = _ =>
        {
            Interlocked.Increment(ref calls);
            return MakePixels();
        };
        try
        {
            using var app = HeadlessApp.Start(store);
            Assert.True(app.Navigate(data));
            app.Pump(4);
            var row = app.RequireById("row-0");
            Assert.Contains(Subtree(row), e => e.Classes.Contains("icon-glyph"));
            Assert.DoesNotContain(Subtree(row), e => e.Classes.Contains("shell-icon"));
            Assert.Equal(0, calls);
            Assert.Null(store.ShellIconLoaderForTests);
        }
        finally
        {
            ResetIconService();
        }
        await Task.CompletedTask;
    }

    [Fact]
    public void ShellIconRequestBuilders_AvoidPerRowDiskProbesAndKeepDriveSpecificKeys()
    {
        ResetIconService();
        var folder = new FileEntry(@"C:\does\not\exist\project", "project", null, true, false, false, false, 0, DateTime.Now, DateTime.Now, FileKind.Folder);
        var file = new FileEntry(@"C:\does\not\exist\report.txt", "report.txt", ".txt", false, false, false, false, 1, DateTime.Now, DateTime.Now, FileKind.Document);
        var drive = new FileEntry(@"C:\", "C:", null, true, false, false, false, 0, DateTime.Now, DateTime.Now, FileKind.Folder);

        var folderRequest = ShellIconService.BuildEntryRequest(folder, large: false);
        Assert.Equal("dir@16", folderRequest.Key);
        var fileRequest = ShellIconService.BuildEntryRequest(file, large: false);
        Assert.Equal("ext:.txt@16", fileRequest.Key);
        var largeFile = ShellIconService.BuildEntryRequest(file, large: true);
        Assert.Equal("ext:.txt@32", largeFile.Key);
        var driveRequest = ShellIconService.BuildEntryRequest(drive, large: false);
        Assert.Equal("drive:c:\\@16", driveRequest.Key);
        Assert.Equal(@"C:\", driveRequest.Path);
    }
}
