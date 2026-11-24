using System.Windows;

namespace OfflineDaoc.Dashboard.Desktop;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // The update window is closed before the main one opens: the program must not exit in between.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        string? explicitRuntime = null;
        bool skipUpdate = false;
        foreach (string argument in e.Args)
        {
            if (argument.StartsWith("--runtime=", StringComparison.OrdinalIgnoreCase))
                explicitRuntime = argument["--runtime=".Length..].Trim('"');
            else if (argument.Equals(Web.ClientUpdate.UpdatedArgument, StringComparison.OrdinalIgnoreCase) ||
                     argument.Equals(Web.ClientUpdate.NoUpdateArgument, StringComparison.OrdinalIgnoreCase))
                skipUpdate = true;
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

        if (!skipUpdate && await ClientUpdater.TryUpdateAsync(install))
        {
            Shutdown();
            return;
        }

        ShutdownMode = ShutdownMode.OnLastWindowClose;
        new ClientWindow(install).Show();
    }
}
