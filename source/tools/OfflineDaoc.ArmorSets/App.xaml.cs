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
        new MainWindow().Show();
    }
}
