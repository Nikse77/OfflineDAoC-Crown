using System.IO;
using System.Windows;

namespace OfflineDaoc.ArmorSets.Studio;

public partial class App : Application
{
    /// <summary>
    /// Owner 2026-12-12: "--write-reskin-file" writes runtime\data\armor_set_looks.csv from the owner's sets in the client and
    /// exits, with no window (exit code 0, 1 when no client is found or the write fails). install.ps1 runs it when the file is
    /// missing, so the Bounty Reskin Master keeps the owner's sets from the first start. Anything else opens the window.
    /// </summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--write-reskin-file", StringComparer.OrdinalIgnoreCase))
        {
            int code = 1;
            try
            {
                string? client = ClientLocator.Find(e.Args.SkipWhile(a => !a.Equals("--client", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault());
                if (client != null)
                {
                    var data = new ArmorWorkspace(Path.Combine(client, "app")).Data;
                    ArmorInstaller.WriteAtomically(new ArmorInstaller(client).LooksPath, System.Text.Encoding.UTF8.GetBytes(OwnerLooks.Generate(data)));
                    code = 0;
                }
            }
            catch (Exception) { code = 1; }
            Shutdown(code);
            return;
        }
        // Owner 2026-12-12: one window at a time. Two windows each kept their own read of the client, and an install from the older
        // one undid what the other had installed (Crown Cloth Std lost its textures).
        _single = new Mutex(true, @"Local\OfflineDaoc.ArmorSetStudio", out bool first);
        if (!first)
        {
            MessageBox.Show("Armor Set Studio is already open.", "Armor Set Studio", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }
        // Owner 2026-12-12: an unexpected error is shown, not a silent close.
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show($"Unexpected error: {args.Exception.Message}", "Armor Set Studio", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        new MainWindow().Show();
    }

    private Mutex? _single;
}
