using System.Windows;

namespace OfflineDaoc.Dashboard.Desktop;

public partial class App : Application
{
    private static SingleInstanceGuard? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Owner 2026-12-04: only one dashboard per Windows session. A second copy would fight
        // over the web port and server control, so it states why and exits.
        _singleInstance = SingleInstanceGuard.TryAcquire(@"Local\OfflineDaoc.Dashboard.Desktop.SingleInstance");
        if (_singleInstance == null)
        {
            MessageBox.Show("The Offline DAoC dashboard is already running.", "Offline DAoC dashboard",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        string? explicitRuntime = null;
        foreach (string argument in e.Args)
        {
            if (argument.StartsWith("--runtime=", StringComparison.OrdinalIgnoreCase))
                explicitRuntime = argument["--runtime=".Length..].Trim('"');
        }

        Install? install = Install.Locate(explicitRuntime);
        if (install == null)
        {
            MessageBox.Show("The Offline DAoC runtime folder (the one that holds data\\opendaoc.sqlite3.db) was not found.\n\n" +
                            "Put this program inside the installation (runtime\\dashboard), or start it with --runtime=<folder>.",
                "Offline DAoC dashboard", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }

        new MainWindow(install, e.Args).Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        _singleInstance = null;
        base.OnExit(e);
    }
}
