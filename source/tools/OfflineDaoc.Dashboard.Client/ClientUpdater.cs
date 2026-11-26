using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using OfflineDaoc.Dashboard.Desktop.Web;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>How an update check ended.</summary>
internal enum UpdateOutcome
{
    /// <summary>Every file matches the server's (or the version is the same, in the quick check at start).</summary>
    UpToDate,
    /// <summary>Files were staged and the script was started: the program must exit at once.</summary>
    Restarting,
    /// <summary>There is no server to update from (this is the server's own computer, or it does not answer).</summary>
    NoServer,
    /// <summary>Something went wrong; the program keeps what it has.</summary>
    Failed,
}

internal sealed record UpdateResult(UpdateOutcome Outcome, string Message);

/// <summary>
/// Owner 2026-11-24: the client-only program keeps itself equal to the program the server offers. At start it asks the server's web service
/// for the manifest; when its own version differs it downloads the files that changed, checks them, and hands over to a script that replaces
/// them once the program has exited (<see cref="ClientUpdate"/>). The UPDATE button does the same on demand and checks the hash of every
/// file whatever the version, which also brings back a file that was deleted or damaged. A server that does not answer, or any failure,
/// never stops the program from starting: the reason is written to <c>dashboard-update\update.log</c> and the old program runs.
/// </summary>
internal static class ClientUpdater
{
    private const int ManifestTimeoutSeconds = 4;

    /// <summary>The check at start: returns true when an update was staged and the script was started, so the program must exit at once.</summary>
    public static async Task<bool> TryUpdateAsync(Install install) =>
        (await RunAsync(install, verifyAll: false)).Outcome == UpdateOutcome.Restarting;

    /// <param name="verifyAll">Check the hash of every file, not only when the version differs (the UPDATE button).</param>
    public static async Task<UpdateResult> RunAsync(Install install, bool verifyAll)
    {
        string address = ServerAddress.Read(install.Runtime);
        if (address == ServerAddress.Local)
            return new UpdateResult(UpdateOutcome.NoServer, "This is the server's own computer: the installation updates it.");

        string program = AppContext.BaseDirectory.TrimEnd('\\');
        string? parent = Path.GetDirectoryName(program);
        if (parent == null)
            return new UpdateResult(UpdateOutcome.Failed, "The program folder has no parent folder to keep the update in.");
        string updateFolder = UpdateFolder(program);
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

            if (manifest?.Files == null)
                return new UpdateResult(UpdateOutcome.NoServer, "That is not the web service of a server: is the dashboard running on the server computer?");
            string? localVersion = ClientUpdate.ProductVersionOf(Path.Combine(program, ClientManifest.ProgramLibrary));
            List<ClientManifestFile> plan = await Task.Run(() => ClientUpdate.Plan(program, manifest, localVersion, verifyAll));
            if (plan.Count == 0)
            {
                return new UpdateResult(UpdateOutcome.UpToDate, verifyAll
                    ? $"All {manifest.Files.Count} files match the server's."
                    : "The program is up to date.");
            }

            window = new UpdateWindow();
            window.Show();
            window.Report($"Updating Offline DAoC ({plan.Count} files)…", 0);
            var progress = new Progress<(int Done, int Total)>(step => window.Report($"Updating Offline DAoC… {step.Done}/{step.Total}", (double)step.Done / step.Total));

            await ClientUpdate.StageAsync(plan, staging,
                async (path, cancel) => await http.GetStreamAsync($"{ClientUpdate.FileRoute}?path={Uri.EscapeDataString(path)}", cancel),
                progress, CancellationToken.None);
            await Task.Run(() => ClientUpdate.Backup(program, plan, backup));

            ClientUpdate.Log(updateFolder, $"staged {plan.Count} files for {manifest.Version}{(verifyAll ? " (UPDATE button)" : "")}; restarting");
            ClientUpdate.LaunchApply(staging, backup, program, Path.Combine(program, "OfflineDaoc.Dashboard.Desktop.Client.exe"));
            return new UpdateResult(UpdateOutcome.Restarting, $"{plan.Count} file(s) updated; the program restarts.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException
                                       or UnauthorizedAccessException or InvalidDataException or JsonException or UriFormatException
                                       or System.ComponentModel.Win32Exception)
        {
            // The server is off, it is not that kind of server, or the files did not check out: play with what is here.
            ClientUpdate.Log(updateFolder, $"no update: {ex.GetType().Name}: {ex.Message}");
            TryDelete(staging);
            TryDelete(backup);
            return new UpdateResult(UpdateOutcome.Failed, $"No update: {ex.Message}");
        }
        finally
        {
            window?.Close();
        }
    }

    /// <summary>The <c>dashboard-update</c> folder beside the program, where staging, backups, the log and the game client version live.</summary>
    internal static string UpdateFolder(string program)
    {
        string trimmed = program.TrimEnd('\\');
        string? parent = Path.GetDirectoryName(trimmed);
        return parent == null ? Path.Combine(trimmed, ClientUpdate.UpdateFolderName) : Path.Combine(parent, ClientUpdate.UpdateFolderName);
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
