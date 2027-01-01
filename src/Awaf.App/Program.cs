using System.Runtime.InteropServices;
using System.Text;
using Awaf.Core;
using AwAUI;
using AwAUI.Desktop;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Themes.Fluent;
using AwAUI.UI;

namespace Awaf.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        StartupTrace.Start();
        Awaf.Core.Loc.AutoDetectEnabled = true;
        try { Awaf.Core.Loc.SetLanguage(Awaf.Core.Loc.ResolveLanguage(SettingsStore.LoadReadOnly(AppPaths.SettingsFile).UiLanguage)); }
        catch { }
        // Self-update helper mode: the downloaded new Awaf.exe replaces the old one after it exits, relaunches it,
        // and rolls back automatically if the new process fails its startup grace period. Never initializes UI here.
        if (args.Length >= 3 && string.Equals(args[0], UpdateInstaller.ApplyArgument, StringComparison.OrdinalIgnoreCase))
            return UpdateInstaller.RunApplyUpdate(args[1], args[2]);

        // Resident per-user Agent Broker over a current-user-only named pipe. Spawned on demand by --mcp;
        // never initializes the store, UI, single-instance mutex, index worker or settings writes.
        if (args.Length > 0 && string.Equals(args[0], "--agent-broker", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var current = System.Diagnostics.Process.GetCurrentProcess();
                current.PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal;
            }
            catch
            {
                // Priority lowering is best-effort.
            }
            AwafSettings brokerSettings = SettingsStore.LoadReadOnly(AppPaths.SettingsFile);
            McpServerOptions brokerMcpOptions = BuildMcpOptions(brokerSettings, args);
            var brokerOptions = new AgentBrokerOptions
            {
                McpOptions = brokerMcpOptions,
                // Re-read settings for every new connection so settings UI changes apply to new MCP
                // client sessions even while the resident broker process stays alive.
                McpOptionsFactory = () => BuildMcpOptions(SettingsStore.LoadReadOnly(AppPaths.SettingsFile), args),
                IdleTimeout = AgentBroker.ResolveIdleTimeout(AgentBroker.ParseIdleSecondsArgument(args)),
            };
            using var brokerCts = new CancellationTokenSource();
            ConsoleCancelEventHandler brokerCancelHandler = (_, e) =>
            {
                e.Cancel = true;
                try { brokerCts.Cancel(); } catch { }
            };
            try { Console.CancelKeyPress += brokerCancelHandler; } catch { }
            try
            {
                return AgentBrokerServer.RunAsync(brokerOptions, brokerOptions.IdleTimeout, brokerCts.Token).GetAwaiter().GetResult();
            }
            catch
            {
                // Broker exits quietly; --mcp clients fall back to direct in-process serving.
                return 0;
            }
            finally
            {
                try { Console.CancelKeyPress -= brokerCancelHandler; } catch { }
            }
        }

        // Local MCP server over stdio: no store, no window, no settings writes, no update checks.
        // Read-only by default; write operations and the audit ledger are driven by persisted settings + CLI flags.
        // By default the session is proxied to the resident per-user Agent Broker, with transparent fallback
        // to a direct in-process session when the broker cannot be reached or spawned.
        if (args.Length > 0 && string.Equals(args[0], "--mcp", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length > 1 && (args[1] is "--help" or "-h"))
            {
                Console.WriteLine(Awaf.Core.Loc.T("Awaf 本地 MCP 服务器（stdio，JSON-RPC 2.0，按行分隔）。"));
                Console.WriteLine(Awaf.Core.Loc.T("用法：Awaf.exe --mcp [--allow-write] [--no-audit] [--no-broker] [--idle-seconds N]"));
                Console.WriteLine(Awaf.Core.Loc.T("默认通过当前用户命名管道连接常驻 Agent Broker（懒启动，空闲 60 秒退出）；--no-broker 或策略参数覆盖时直接进程内运行。"));
                Console.WriteLine(Awaf.Core.Loc.T("只读工具：awaf_list_directory、awaf_search_files、awaf_global_search、awaf_search_content、awaf_file_info、awaf_read_text、awaf_list_archive"));
                Console.WriteLine(Awaf.Core.Loc.T("写入工具（需要设置 McpAllowWrite 或 --allow-write）：awaf_create_folder、awaf_create_file、awaf_write_text、awaf_copy、awaf_move、awaf_rename、awaf_delete"));
                Console.WriteLine(Awaf.Core.Loc.T("写入范围由 McpAllowedRoots 限制；永久删除需要 McpAllowPermanentDelete；审计记录写入本地 ledger.jsonl（--no-audit 可关闭）。"));
                return 0;
            }
            AwafSettings mcpSettings = SettingsStore.LoadReadOnly(AppPaths.SettingsFile);
            McpServerOptions mcpOptions = BuildMcpOptions(mcpSettings, args);
            bool noBroker = false;
            bool hasPolicyOverride = false;
            for (int i = 1; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--no-broker", StringComparison.OrdinalIgnoreCase)) noBroker = true;
                else if (string.Equals(args[i], "--allow-write", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(args[i], "--no-audit", StringComparison.OrdinalIgnoreCase))
                    hasPolicyOverride = true;
            }
            double? idleSecondsArg = AgentBroker.ParseIdleSecondsArgument(args);
            try
            {
                Console.InputEncoding = new System.Text.UTF8Encoding(false);
                Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            }
            catch
            {
                // No console handles (for example launched without a console): stdio redirection still works.
            }
            using var stdin = Console.OpenStandardInput();
            using var stdout = Console.OpenStandardOutput();
            using var reader = new StreamReader(stdin, new System.Text.UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
            using var writer = new StreamWriter(stdout, new System.Text.UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
            // Policy override flags (--allow-write / --no-audit) must apply to this exact session, so they bypass
            // the shared resident broker and run directly in-process where BuildMcpOptions honors them.
            bool brokerDisabled = noBroker || hasPolicyOverride || AgentBroker.IsBrokerDisabledByEnvironment() || !OperatingSystem.IsWindows();
            if (!brokerDisabled)
            {
                var spawnArgs = new List<string>();
                for (int i = 1; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--allow-write", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(args[i], "--no-audit", StringComparison.OrdinalIgnoreCase))
                    {
                        spawnArgs.Add(args[i]);
                    }
                    else if (string.Equals(args[i], "--idle-seconds", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        if (AgentBroker.TryParseSeconds(args[i + 1], out double parsedIdle))
                        {
                            spawnArgs.Add("--idle-seconds");
                            spawnArgs.Add(parsedIdle.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                        }
                        i++;
                    }
                }
                var brokerOptions = new AgentBrokerOptions
                {
                    PipeName = AgentBroker.ResolvePipeName(),
                    IdleTimeout = AgentBroker.ResolveIdleTimeout(idleSecondsArg),
                    SpawnArguments = spawnArgs,
                };
                if (AgentBrokerClient.TryRunProxy(reader, writer, Console.Error, brokerOptions, CancellationToken.None, out int proxyExit))
                    return proxyExit;
            }
            return LocalMcpServer.Run(reader, writer, Console.Error, mcpOptions, CancellationToken.None);
        }

        // Local read-only CLI: no store, no window, no settings writes, no update checks.
        if (args.Length > 0 && string.Equals(args[0], "--cli", StringComparison.OrdinalIgnoreCase))
        {
            try { Console.OutputEncoding = new System.Text.UTF8Encoding(false); }
            catch
            {
                // Keep the default writer when the console encoding cannot be changed.
            }
            return LocalCli.RunCli(args[1..], Console.Out, Console.Error);
        }

        // Persistent background filename-index worker over stdio: no window, no single-instance pipe, no settings or
        // update checks. Runs on a newline-delimited JSON protocol with UTF-8 (no BOM) and below-normal priority.
        if (args.Length > 0 && string.Equals(args[0], "--index-worker", StringComparison.OrdinalIgnoreCase))
        {
            string[] workerArgs = args.Length > 1 ? args[1..] : [];
            if (!IndexWorkerOptions.TryParseCommandLine(workerArgs, out IndexWorkerOptions workerOptions, out bool showHelp, out string parseError))
            {
                try
                {
                    Console.Error.WriteLine(parseError);
                    Console.Error.WriteLine(IndexWorkerOptions.UsageText);
                }
                catch
                {
                    // No console handles available.
                }
                return 2;
            }
            if (showHelp)
            {
                try { Console.WriteLine(IndexWorkerOptions.UsageText); }
                catch { }
                return 0;
            }
            try
            {
                Console.InputEncoding = new UTF8Encoding(false);
                Console.OutputEncoding = new UTF8Encoding(false);
            }
            catch
            {
                // No console handles (for example launched without a console): stdio redirection still works.
            }
            try
            {
                using var current = System.Diagnostics.Process.GetCurrentProcess();
                current.PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal;
            }
            catch
            {
                // Priority lowering is best-effort.
            }
            using var workerInput = Console.OpenStandardInput();
            using var workerOutput = Console.OpenStandardOutput();
            using var workerReader = new StreamReader(workerInput, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, bufferSize: 8192, leaveOpen: true);
            using var workerWriter = new StreamWriter(workerOutput, new UTF8Encoding(false), 8192, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
            using var workerEngine = new IndexWorkerEngine(workerOptions);
            return IndexWorkerServer.Run(workerReader, workerWriter, Console.Error, workerEngine, CancellationToken.None);
        }

        RegisterErrorHandlers();
        bool preferGpu = Array.IndexOf(args, "--gpu") >= 0 && Array.IndexOf(args, "--software") < 0;
        bool noRestore = Array.IndexOf(args, "--no-restore") >= 0;
        bool noUpdateCheck = Array.IndexOf(args, "--no-update-check") >= 0;
        string? initialLocation = SingleInstanceProtocol.ExtractFirstPath(args);
        bool forceNewInstance = SingleInstanceProtocol.HasFlag(args, "--new-instance");

        AwafStore? storeRef = null;
        object activationGate = new();
        string? pendingActivation = null;
        bool hasPendingActivation = false;
        SingleInstance? singleInstance = null;
        if (!forceNewInstance)
        {
            // v0.10 startup: acquire the mutex immediately but defer the named-pipe listen loop until the window is up.
            // A second instance launched in that window keeps retrying TrySend (4 s), so no activation is lost.
            singleInstance = SingleInstance.TryAcquire(path =>
            {
                lock (activationGate)
                {
                    if (storeRef is null)
                    {
                        pendingActivation = path;
                        hasPendingActivation = true;
                        return;
                    }
                }
                storeRef.PostToUi(() => storeRef.HandleSecondInstanceActivation(path));
            }, deferServerStart: true);
            if (singleInstance is null)
            {
                bool signaled = SingleInstance.TrySend(initialLocation, timeoutMs: 4000);
                if (!signaled)
                {
                    AppPaths.Log("single-instance", Awaf.Core.Loc.T("已有实例在运行，但激活管道在超时前未响应。"));
                    SingleInstance.ShowAlreadyRunningNotice();
                }
                return 0;
            }
            StartupTrace.Mark("single-instance-acquired");
        }

        try
        {
            var store = new AwafStore(persist: true, restoreSession: !noRestore, initialLocation: initialLocation, autoLoad: true,
                checkUpdatesOnStart: !noUpdateCheck, shellIntegration: ShellIntegrationService.CreateForCurrentProcess(),
                indexWorkerOptions: new FileIndexWorkerClientOptions(), clipboardBackend: new WindowsClipboardBackend());
            StartupTrace.Mark("store-created");
            if (Array.IndexOf(args, "--light") >= 0) store.IsLight.Value = true;
            if (Array.IndexOf(args, "--dark") >= 0) store.IsLight.Value = false;

            string? queuedActivation = null;
            bool hadQueuedActivation = false;
            lock (activationGate)
            {
                storeRef = store;
                if (hasPendingActivation)
                {
                    queuedActivation = pendingActivation;
                    hadQueuedActivation = true;
                    hasPendingActivation = false;
                    pendingActivation = null;
                }
            }
            if (hadQueuedActivation)
                store.PostToUi(() => store.HandleSecondInstanceActivation(queuedActivation));

            var builder = AwAppBuilder.Create();
            RenderBackend? renderer = null;
            if (preferGpu)
            {
                builder.UseGpuRenderer(true);
            }
            else
            {
                var software = new SoftwareRenderBackend();
                renderer = software;
                builder.UseRenderer(software);
            }
            var memoryProfile = MemoryBudget.For(store.SolidMode.Peek());
            builder.UseRenderCacheOptions(options =>
            {
                options.MaxRasterImageCacheBytes = memoryProfile.RenderImageCacheBytes;
                options.MaxGlyphCacheBytes = memoryProfile.RenderGlyphCacheBytes;
            });
            builder.ConfigureHost((host, ctx) =>
            {
                host.UseFluentTheme();
                // ConfigureHost runs for every UIHost (including short-lived popup windows); only the primary host
                // may become the store's root and the runtime memory host.
                if (store.RegisterHost(host.Root)) RuntimeMemory.AttachHost(host, renderer);
                RuntimeMemory.AttachStore(store);
            });
            StartupTrace.Mark("run-application");
            return builder.RunApplication(new AwafDesktopApplication(store, singleInstance), args);
        }
        finally
        {
            singleInstance?.Dispose();
        }
    }

    static McpServerOptions BuildMcpOptions(AwafSettings settings, string[] args)
    {
        bool allowWrite = settings.McpAllowWrite;
        bool auditEnabled = settings.McpAuditEnabled;
        for (int i = 1; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--allow-write", StringComparison.OrdinalIgnoreCase)) allowWrite = true;
            else if (string.Equals(args[i], "--no-audit", StringComparison.OrdinalIgnoreCase)) auditEnabled = false;
        }
        return new McpServerOptions
        {
            AllowWrite = allowWrite,
            AllowedRoots = settings.McpAllowedRoots,
            AllowPermanentDelete = settings.McpAllowPermanentDelete,
            RequireApproval = settings.McpRequireApproval,
            ApprovalPath = AppPaths.AgentApprovalsFile,
            ClientPolicies = AwafSettings.NormalizeMcpClientPolicies(settings.McpClientPolicies),
            AuditEnabled = auditEnabled,
            LedgerPath = AppPaths.AgentLedgerFile,
        };
    }

    static void RegisterErrorHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) AppPaths.Log("unhandled", ex);
            else AppPaths.Log("unhandled", e.ExceptionObject?.ToString() ?? "unknown");
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            AppPaths.Log("unobserved-task", e.Exception);
        };
    }
}

public sealed class AwafDesktopApplication : Application
{
    readonly AwafStore _store;
    readonly SingleInstance? _singleInstance;
    DeferredTrayController? _trayController;
    TrayMenuHost? _trayMenuHost;
    ContextMenuHost? _contextMenuHost;
    Timer? _instanceFallbackTimer;
    int _windowReadyHandled;
    int _firstFrameHandled;

    public AwafDesktopApplication(AwafStore store, SingleInstance? singleInstance = null)
    {
        _store = store;
        _singleInstance = singleInstance;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        switch (Lifetime)
        {
            case DesktopApplicationLifetime desktop:
                desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
                StartupTrace.Mark("window-create-start");
                var savedPlacement = _store.ResolveStartupWindowPlacement();
                _store.SetInitialWindowOuterSize(savedPlacement?.Width ?? 1440, savedPlacement?.Height ?? 900);
                var windowBitmap = AppIcon.WindowBitmap;
                StartupTrace.Mark("window-icon-decoded");
                var window = new Window(new WindowOptions
                {
                    Title = "Awaf — Orbit through your files",
                    Size = savedPlacement is null ? new Size(1440, 900) : new Size(savedPlacement.Width, savedPlacement.Height),
                    Position = savedPlacement is null ? null : new Point(savedPlacement.X, savedPlacement.Y),
                    State = savedPlacement?.Maximized == true ? WindowState.Maximized : WindowState.Normal,
                    MinWidth = 1120,
                    MinHeight = 700,
                    Icon = windowBitmap,
                    Decorations = WindowDecorations.ExtendClientArea,
                    StartupLocation = WindowStartupLocation.Manual,
                    TextAntialiasing = TextAntialiasingMode.Auto,
                });
                window.NonClientHitTest = _store.ResolveMainWindowHitTest;
                // v0.10 startup: the tray is created only after the first frame (or a long creation-time fallback), so
                // minimize-to-tray must stay disabled until DeferredTrayController reports the tray as available.
                _store.TrayHostDeferred = true;
                _store.AttachWindow(window);
                _trayMenuHost = new TrayMenuHost(_store);
                _store.AttachTrayMenuHost(_trayMenuHost);
                _contextMenuHost = new ContextMenuHost(_store);
                _store.AttachContextMenuHost(_contextMenuHost);
                window.Opened += _ =>
                {
                    StartupTrace.Mark("window-opened");
                    HookFrameCompleted(window);
                    StartupTrace.Mark("frame-hooked");
                    // The single-instance listener can start as soon as the window is shown; the tray waits for the
                    // first presented frame below (with the long creation-time fallback covering a missing frame event).
                    OnWindowReady();
                };
                window.ClosingRequested += e =>
                {
                    // Close-to-tray: user close (close button / Alt+F4) hides while a working tray icon exists.
                    // Programmatic closes (self-update, tray Exit) and disabled/deferred trays fall through.
                    if (e.Reason == WindowCloseReason.UserClosing && _store.TryHideToTrayOnClose())
                    {
                        e.Cancel = true;
                        return;
                    }
                    _store.CloseTrayMenu();
                    _store.CloseTabMenu();
                    _store.CloseContextMenu();
                    _store.CaptureWindowPlacement();
                    _store.Persist();
                };
                window.Closed += _ =>
                {
                    DisposeStartupServices();
                    if (Lifetime is DesktopApplicationLifetime desktopLifetime) desktopLifetime.Shutdown(0);
                };
                _store.ExitRequestedByTray += () =>
                {
                    if (!window.IsClosed) window.Close();
                    if (!window.IsClosed && Lifetime is DesktopApplicationLifetime exitLifetime) exitLifetime.Shutdown(0);
                };
                window.Content = new AwafApp(_store);
                StartupTrace.Mark("window-content-set");
                desktop.MainWindow = window;
                StartupTrace.Mark("main-window-assigned");
                HookFrameCompleted(window);
                StartupTrace.Mark("window-created");
                // Deferred tray + deferred single-instance pipe server: neither runs on the window-construction path.
                _trayController = new DeferredTrayController(_store, () => new TrayIconService(_store));
                // Long safety net only when neither Opened nor the first frame ever fires; the real start is scheduled
                // from the first frame (+120 ms) so it never preempts the first paint.
                _trayController.Schedule(1200);
                if (_singleInstance is not null)
                {
                    // Safety net if no frame/Opened callback ever fires; normally StartSingleInstanceServer runs on Opened/first frame.
                    _instanceFallbackTimer = new Timer(_ => StartSingleInstanceServer(), null, 800, Timeout.Infinite);
                }
                break;
            case SingleViewApplicationLifetime singleView:
                singleView.MainView = new AwafApp(_store);
                break;
        }
    }

    void HookFrameCompleted(Window window)
    {
        try
        {
            if (window.Host is { } host) host.FrameCompleted += OnHostFrameCompleted;
        }
        catch
        {
            // Frame hook is diagnostics/scheduling only; the Opened fallback still starts tray and pipe server.
        }
    }

    void OnHostFrameCompleted(UIHost host)
    {
        StartupTrace.MarkOnce("frame-callback");
        StartupTrace.MarkFirstFrame(host);
        if (Interlocked.Exchange(ref _firstFrameHandled, 1) != 0) return;
        // First frame is on screen: ensure the single-instance listener is up and start the tray shortly after paint.
        StartSingleInstanceServer();
        _trayController?.Schedule(120);
        // Memory policy: do not auto-spawn the index worker at startup. Index snapshots stay persisted on disk and
        // the worker starts lazily on the first Quick Search request, then is released when the query finishes.
    }

    void OnWindowReady()
    {
        StartupTrace.Mark("window-ready");
        if (Interlocked.Exchange(ref _windowReadyHandled, 1) != 0) return;
        StartSingleInstanceServer();
    }

    void StartSingleInstanceServer()
    {
        StartupTrace.Mark("pipe-start-enter");
        var timer = Interlocked.Exchange(ref _instanceFallbackTimer, null);
        timer?.Dispose();
        StartupTrace.Mark("pipe-timer-disposed");
        if (_singleInstance is null) return;
        try
        {
            _singleInstance.StartServer();
            StartupTrace.Mark("open-pipe-server");
        }
        catch (Exception ex) { AppPaths.Log("single-instance-start", ex); }
    }

    void DisposeStartupServices()
    {
        var timer = Interlocked.Exchange(ref _instanceFallbackTimer, null);
        timer?.Dispose();
        var tray = _trayController;
        _trayController = null;
        tray?.Dispose();
        var menu = _trayMenuHost;
        _trayMenuHost = null;
        if (menu is not null)
        {
            try { _store.CloseTrayMenu(); } catch { }
            try { _store.DetachTrayMenuHost(menu); } catch { }
            try { menu.CloseWindow(); } catch { }
        }
        var contextMenu = _contextMenuHost;
        _contextMenuHost = null;
        if (contextMenu is not null)
        {
            try { _store.DetachContextMenuHost(contextMenu); } catch { }
            try { contextMenu.CloseWindow(); } catch { }
        }
    }

    public override void OnExit(int exitCode)
    {
        DisposeStartupServices();
        _store.Dispose();
        RuntimeMemory.TrimNow(aggressive: true, trimSearchIndex: true);
        RuntimeMemory.DetachHost();
        base.OnExit(exitCode);
    }
}
