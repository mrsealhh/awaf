using System.Runtime.InteropServices;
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
        // Self-update helper mode: the downloaded new Awaf.exe replaces the old one after it exits, relaunches it,
        // and rolls back automatically if the new process fails its startup grace period. Never initializes UI here.
        if (args.Length >= 3 && string.Equals(args[0], UpdateInstaller.ApplyArgument, StringComparison.OrdinalIgnoreCase))
            return UpdateInstaller.RunApplyUpdate(args[1], args[2]);

        // Local read-only MCP server over stdio: no store, no window, no settings writes, no update checks.
        if (args.Length > 0 && string.Equals(args[0], "--mcp", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length > 1 && (args[1] is "--help" or "-h"))
            {
                Console.WriteLine("Awaf 本地只读 MCP 服务器（stdio，JSON-RPC 2.0，按行分隔）。");
                Console.WriteLine("用法：Awaf.exe --mcp");
                Console.WriteLine("工具：awaf_list_directory、awaf_search_files、awaf_file_info、awaf_read_text、awaf_list_archive");
                return 0;
            }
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
            return LocalMcpServer.Run(reader, writer, Console.Error, CancellationToken.None);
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
            });
            if (singleInstance is null)
            {
                bool signaled = SingleInstance.TrySend(initialLocation, timeoutMs: 4000);
                if (!signaled)
                {
                    AppPaths.Log("single-instance", "已有实例在运行，但激活管道在超时前未响应。");
                    SingleInstance.ShowAlreadyRunningNotice();
                }
                return 0;
            }
        }

        try
        {
            var store = new AwafStore(persist: true, restoreSession: !noRestore, initialLocation: initialLocation, autoLoad: true,
                checkUpdatesOnStart: !noUpdateCheck);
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

            var builder = AwAppBuilder.Create().UsePlatformDetect();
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
            builder.UseRenderCacheOptions(options =>
            {
                options.MaxRasterImageCacheBytes = MemoryBudget.RenderImageCacheBytes;
                options.MaxGlyphCacheBytes = MemoryBudget.RenderGlyphCacheBytes;
            });
            builder.UseDefaultTextEngine().ConfigureHost((host, ctx) =>
            {
                host.UseFluentTheme();
                store.RegisterHost(host.Root);
                RuntimeMemory.AttachStore(store);
                RuntimeMemory.AttachHost(host, renderer);
            });
            return builder.RunApplication(new AwafDesktopApplication(store), args);
        }
        finally
        {
            singleInstance?.Dispose();
        }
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
    TrayIconService? _tray;

    public AwafDesktopApplication(AwafStore store) => _store = store;

    public override void OnFrameworkInitializationCompleted()
    {
        switch (Lifetime)
        {
            case DesktopApplicationLifetime desktop:
                desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
                var savedPlacement = _store.ResolveStartupWindowPlacement();
                var window = new Window(new WindowOptions
                {
                    Title = "Awaf — Orbit through your files",
                    Size = savedPlacement is null ? new Size(1440, 900) : new Size(savedPlacement.Width, savedPlacement.Height),
                    Position = savedPlacement is null ? null : new Point(savedPlacement.X, savedPlacement.Y),
                    State = savedPlacement?.Maximized == true ? WindowState.Maximized : WindowState.Normal,
                    MinWidth = 1120,
                    MinHeight = 700,
                    Icon = AppIcon.WindowBitmap,
                    Decorations = WindowDecorations.None,
                    StartupLocation = WindowStartupLocation.Manual,
                    TextAntialiasing = TextAntialiasingMode.Auto,
                });
                _store.AttachWindow(window);
                window.ClosingRequested += _ =>
                {
                    _store.CaptureWindowPlacement();
                    _store.Persist();
                };
                window.Closed += _ =>
                {
                    _tray?.Dispose();
                    _tray = null;
                    if (Lifetime is DesktopApplicationLifetime desktopLifetime) desktopLifetime.Shutdown(0);
                };
                _store.ExitRequestedByTray += () =>
                {
                    if (!window.IsClosed) window.Close();
                    if (!window.IsClosed && Lifetime is DesktopApplicationLifetime exitLifetime) exitLifetime.Shutdown(0);
                };
                window.Content = new AwafApp(_store);
                desktop.MainWindow = window;
                _tray = new TrayIconService(_store);
                _tray.Start();
                break;
            case SingleViewApplicationLifetime singleView:
                singleView.MainView = new AwafApp(_store);
                break;
        }
    }

    public override void OnExit(int exitCode)
    {
        _tray?.Dispose();
        _tray = null;
        _store.Dispose();
        RuntimeMemory.TrimNow(aggressive: true, trimSearchIndex: true);
        RuntimeMemory.DetachHost();
        base.OnExit(exitCode);
    }
}
