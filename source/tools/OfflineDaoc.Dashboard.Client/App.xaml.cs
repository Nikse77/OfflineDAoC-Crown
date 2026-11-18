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

        Install? install = Install.Locate(explicitRuntime, clientOnly: true);
        if (install == null)
        {
            MessageBox.Show("The game client (runtime\\client-opendaoc\\app\\game.dll) was not found.\n\n" +
                            "Put this program inside the installation (runtime\\dashboard), next to client-opendaoc, or start it with --runtime=<folder>.",
                "Offline DAoC", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }

        new ClientWindow(install).Show();
    }
}
