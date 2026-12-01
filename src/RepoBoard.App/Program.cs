using System.Globalization;
using System.IO;
using System.Windows;
using RepoBoard.App.Services;
using RepoBoard.Core;
using RepoBoard.Core.IO;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;
using RepoBoard.UI.Resources;
using Velopack;

namespace RepoBoard.App;

/// <summary>Own entry point (as in FerretSharp): Velopack first, then one instance per data folder, then the WPF app.</summary>
internal static class Program
{
    /// <summary>
    /// How long a second start waits for the running instance to listen – or to end – before it says "already running": an
    /// ending one waits up to 30 s for a git operation and 3 s for its services (review 1.3.0, A4).
    /// </summary>
    private static readonly TimeSpan SecondStartWait = TimeSpan.FromSeconds(40);

    [STAThread]
    public static int Main(string[] args)
    {
        // Velopack's hooks (install, update, uninstall) start the app with arguments of their own and end it here, so this
        // comes before anything else (WP-10, ADR 0007). A download is installed only on the user's click, never at a start.
        VelopackApp.Build()
            .SetAutoApplyOnStartup(false)
            .OnBeforeUninstallFastCallback(_ => RegistryAutostart.RemoveAllOf(Environment.ProcessPath))
            .Run();

        var paths = DataFolder(args);
        if (CommandLine.Has(args, CommandLine.Exit))
        {
            // Only the signal: no lock, no data folder created – a start at the same moment must not see "already running"
            // because of us (Review WP-02). 1 = nothing listens on this data folder.
            return InstanceSignal.Send(paths, InstanceRequest.Exit, null) ? 0 : 1;
        }

        // The UI culture only synchronously, before any await: it belongs to the execution context, and a change inside an
        // async method is undone when it returns – Blazor would render in the Windows language again (FerretSharp ui.md).
        // The saved language comes first (WP-28): read without side effects, the board's load reports a file it cannot use.
        var settings = Task.Run(() => ConfigStore.ReadSettingsAsync(paths.ConfigFile, CancellationToken.None)).GetAwaiter().GetResult();
        var windowsLanguage = CultureInfo.CurrentUICulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = CommandLine.UiCulture(args, settings.Language, windowsLanguage);

        InstanceLock? instance = null;
        try
        {
            // Two instances would fetch and pull the same repositories at once: the running one comes forward instead –
            // through its signal, as its window may be hidden in the notification area (ADR 0006). It listens only once it
            // has loaded the board: a start meanwhile (autostart at sign-in, a second click) tries for a while before it
            // says "already running" – and starts itself if the other one ends (review 0.4.0, A11).
            var deadline = Environment.TickCount64 + (long)SecondStartWait.TotalMilliseconds;
            while (!InstanceLock.TryAcquire(paths, Environment.ProcessId, out instance, out var running))
            {
                if (InstanceSignal.Send(paths, InstanceRequest.Show, running, out var denied))
                {
                    return 0;
                }

                // An elevated instance does not end by waiting: said at once, not after SecondStartWait (code review R3).
                if (denied || Environment.TickCount64 > deadline)
                {
                    MessageBox.Show(TextFormat.Format(BoardText.App_AlreadyRunning, paths.Root), "RepoBoard", MessageBoxButton.OK, MessageBoxImage.Information);
                    return 0;
                }

                Thread.Sleep(200);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The data folder cannot be written: the start reports that itself (log, config), with or without the lock.
        }

        using (instance)
        {
            // ADR 0019 (FerretSharp ADR 0043): WPF renders in software in a remote session on its own, and the WebView's every
            // frame is then read back from the GPU – the picture lags over RDP. Read once when WPF's media system starts, so
            // before the app exists.
            if (CommandLine.GpuInRemoteSession(args))
            {
                AppContext.SetSwitch(DisplayWatch.HardwareAccelerationInRdp, true);
            }

            var app = new App(paths, args, windowsLanguage);
            app.InitializeComponent();
            return app.Run();
        }
    }

    /// <summary><c>--data-dir=&lt;path&gt;</c> redirects the repository list and the logs (tests, E2E, separate profiles).</summary>
    private static AppPaths DataFolder(string[] args)
    {
        var dataDir = CommandLine.ValueOf(args, CommandLine.DataDir);
        return string.IsNullOrWhiteSpace(dataDir) ? AppPaths.Default : new AppPaths(Path.GetFullPath(dataDir));
    }
}
