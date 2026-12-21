using System.Runtime.InteropServices;
using Awaf.Core;
using AwAUI;
using AwAUI.Desktop;
using AwAUI.Platform;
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

        RegisterErrorHandlers();
        bool preferGpu = Array.IndexOf(args, "--gpu") >= 0 && Array.IndexOf(args, "--software") < 0;
        bool noRestore = Array.IndexOf(args, "--no-restore") >= 0;
        bool noUpdateCheck = Array.IndexOf(args, "--no-update-check") >= 0;
        string? initialLocation = null;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg.StartsWith("--", StringComparison.Ordinal)) continue;
            initialLocation = arg;
            break;
        }

        var store = new AwafStore(persist: true, restoreSession: !noRestore, initialLocation: initialLocation, autoLoad: true,
            checkUpdatesOnStart: !noUpdateCheck);
        if (Array.IndexOf(args, "--light") >= 0) store.IsLight.Value = true;
        if (Array.IndexOf(args, "--dark") >= 0) store.IsLight.Value = false;

        var builder = AwAppBuilder.Create().UsePlatformDetect();
        if (preferGpu) builder.UseGpuRenderer(true); else builder.UseSoftwareRenderer();
        builder.UseDefaultTextEngine().ConfigureHost((host, ctx) =>
        {
            host.UseFluentTheme();
            store.RegisterHost(host.Root);
        });
        return builder.RunApplication(new AwafDesktopApplication(store), args);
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

    public AwafDesktopApplication(AwafStore store) => _store = store;

    public override void OnFrameworkInitializationCompleted()
    {
        switch (Lifetime)
        {
            case DesktopApplicationLifetime desktop:
                desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
                var window = new Window(new WindowOptions
                {
                    Title = "Awaf — Orbit through your files",
                    Size = new Size(1440, 900),
                    MinWidth = 1120,
                    MinHeight = 700,
                    Icon = AppIcon.WindowBitmap,
                    Decorations = WindowDecorations.None,
                    StartupLocation = WindowStartupLocation.Manual,
                    TextAntialiasing = TextAntialiasingMode.Auto,
                });
                _store.AttachWindow(window);
                window.ClosingRequested += _ => _store.Persist();
                window.Closed += _ =>
                {
                    if (Lifetime is DesktopApplicationLifetime desktopLifetime) desktopLifetime.Shutdown(0);
                };
                window.Content = new AwafApp(_store);
                desktop.MainWindow = window;
                break;
            case SingleViewApplicationLifetime singleView:
                singleView.MainView = new AwafApp(_store);
                break;
        }
    }

    public override void OnExit(int exitCode)
    {
        _store.Dispose();
        base.OnExit(exitCode);
    }
}
