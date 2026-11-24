using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using OfflineDaoc.Dashboard.Desktop.Web;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// Owner 2026-11-24: the client-only program keeps itself equal to the program the server offers. At start it asks the server's web service
/// for the manifest; when its own version differs it downloads the files that changed, checks them, and hands over to a script that replaces
/// them once the program has exited (<see cref="ClientUpdate"/>). A server that does not answer, or any failure, never stops the program
/// from starting: the reason is written to <c>dashboard-update\update.log</c> and the old program runs.
/// </summary>
internal static class ClientUpdater
{
    private const int ManifestTimeoutSeconds = 4;

    /// <summary>Returns true when an update was staged and the script was started: the program must exit at once.</summary>
    public static async Task<bool> TryUpdateAsync(Install install)
    {
        string address = ServerAddress.Read(install.Runtime);
        if (address == ServerAddress.Local) return false; // the server's own computer is updated by the installation

        string program = AppContext.BaseDirectory.TrimEnd('\\');
        string? parent = Path.GetDirectoryName(program);
        if (parent == null) return false;
        string updateFolder = Path.Combine(parent, ClientUpdate.UpdateFolderName);
        string staging = Path.Combine(updateFolder, "staging");
        string backup = Path.Combine(updateFolder, "backup");

        UpdateWindow? window = null;
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri($"http://{address}:{ClientUpdate.WebPort}"), Timeout = TimeSpan.FromMinutes(10) };

            ClientManifestDto? manifest;
            using (var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(ManifestTimeoutSeconds)))
            {
                manifest = await http.GetFromJsonAsync<ClientManifestDto>(ClientUpdate.ManifestRoute, new JsonSerializerOptions(JsonSerializerDefaults.Web), cancel.Token);
            }

            if (manifest?.Files == null) return false; // not the answer of this program's server
            string? localVersion = ClientUpdate.ProductVersionOf(Path.Combine(program, ClientManifest.ProgramLibrary));
            List<ClientManifestFile> plan = await Task.Run(() => ClientUpdate.Plan(program, manifest, localVersion));
            if (plan.Count == 0) return false;

            window = new UpdateWindow();
            window.Show();
            window.Report($"Updating Offline DAoC ({plan.Count} files)…", 0);
            var progress = new Progress<(int Done, int Total)>(step => window.Report($"Updating Offline DAoC… {step.Done}/{step.Total}", (double)step.Done / step.Total));

            await ClientUpdate.StageAsync(plan, staging,
                async (path, cancel) => await http.GetStreamAsync($"{ClientUpdate.FileRoute}?path={Uri.EscapeDataString(path)}", cancel),
                progress, CancellationToken.None);
            await Task.Run(() => ClientUpdate.Backup(program, plan, backup));

            ClientUpdate.Log(updateFolder, $"staged {plan.Count} files for {manifest.Version}; restarting");
            ClientUpdate.LaunchApply(staging, backup, program, Path.Combine(program, "OfflineDaoc.Dashboard.Desktop.Client.exe"));
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException
                                       or UnauthorizedAccessException or InvalidDataException or JsonException or UriFormatException
                                       or System.ComponentModel.Win32Exception)
        {
            // The server is off, it is not that kind of server, or the files did not check out: play with what is here.
            ClientUpdate.Log(updateFolder, $"no update: {ex.GetType().Name}: {ex.Message}");
            TryDelete(staging);
            TryDelete(backup);
            return false;
        }
        finally
        {
            window?.Close();
        }
    }

    private static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>The small window shown only while files are downloaded.</summary>
internal sealed class UpdateWindow : Window
{
    private readonly TextBlock _text = new() { Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _bar = new() { Height = 14, Minimum = 0, Maximum = 1 };

    public UpdateWindow()
    {
        Title = "Offline DAoC";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(_text);
        panel.Children.Add(_bar);
        Content = panel;
    }

    public void Report(string text, double fraction)
    {
        _text.Text = text;
        _bar.Value = Math.Clamp(fraction, 0, 1);
    }
}
