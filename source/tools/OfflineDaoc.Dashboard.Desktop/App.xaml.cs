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

        // Owner 2026-11-11: --client is the small window of a computer that only plays (no database, no server).
        if (e.Args.Any(argument => argument.Equals("--client", StringComparison.OrdinalIgnoreCase)))
        {
            Install? clientInstall = Install.Locate(explicitRuntime, clientOnly: true);
            if (clientInstall == null)
            {
                MessageBox.Show("The game client (runtime\\client-opendaoc\\app\\game.dll) was not found.\n\n" +
                                "Put this program inside the installation (runtime\\dashboard), or start it with --runtime=<folder>.",
                    "Offline DAoC", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown();
                return;
            }

            new ClientWindow(clientInstall).Show();
            return;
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
