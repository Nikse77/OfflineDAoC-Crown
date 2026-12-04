using System.Windows;

namespace OfflineDaoc.Dashboard.Desktop;

public partial class App : Application
{
    private static SingleInstanceGuard? _singleInstance;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Owner 2026-12-04: only one client-only window per Windows session. The self-update
        // script waits for this process to exit before it starts the new copy.
        _singleInstance = SingleInstanceGuard.TryAcquire(@"Local\OfflineDaoc.Dashboard.Client.SingleInstance");
        if (_singleInstance == null)
        {
            MessageBox.Show("The Offline DAoC client is already running.", "Offline DAoC",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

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

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        _singleInstance = null;
        base.OnExit(e);
    }
}
