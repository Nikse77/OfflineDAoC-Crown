using System.Windows;

namespace OfflineDaoc.Dashboard.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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
}
