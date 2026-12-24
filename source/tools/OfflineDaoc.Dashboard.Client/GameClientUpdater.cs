using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using OfflineDaoc.Dashboard.Desktop.Web;
using OfflineDaoc.Launcher;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>How a game client check or update ended.</summary>
internal enum GameClientStatus
{
    /// <summary>Every listed file matches the server's.</summary>
    UpToDate,
    /// <summary>A check found files to fetch; UPDATE applies them.</summary>
    UpdateAvailable,
    /// <summary>Files must be fetched but the game is running: no update while it runs.</summary>
    GameRunning,
    /// <summary>This is the server's own computer: the installation updates the client.</summary>
    Local,
    /// <summary>The server or its dashboard did not answer.</summary>
    NoServer,
    /// <summary>This installation has no runtime\client-opendaoc\app\game.dll.</summary>
    NoGameClient,
    /// <summary>The server has no client-sync-files.txt (or an empty list).</summary>
    NotConfigured,
    /// <summary>Something went wrong; the files on disk are unchanged.</summary>
    Failed,
}

internal sealed record GameClientCheckResult(GameClientStatus Status, string Message, int Files = 0, bool Changed = false);

/// <summary>
/// Owner 2026-11-26: the client side of the game client sync. The server's list (runtime\client-opendaoc\client-sync-files.txt) says which
/// files of client-opendaoc are kept equal to the server's. UPDATE fetches only the files that differ, verifies every hash, backs up what it
/// replaces, and never touches the game client while connect.exe/game.exe is running. The check at start only compares and writes the status
/// line; it downloads nothing.
/// </summary>
internal static class GameClientUpdater
{
    private const int ManifestTimeoutSeconds = 4;
    private const string VersionFileName = "game-client-version.txt";
    private const string StagingFolderName = "game-client-staging";
    private const string BackupFolderName = "game-client-backup";

    public static string ClientFolder(Install install) => Path.Combine(install.Runtime, GameClientManifest.RootFolderName);

    public static string ClientProgramFolder(Install install) => Path.Combine(ClientFolder(install), "app");

    public static bool IsGameRunning(string clientDirectory)
    {
        string directory = clientDirectory.TrimEnd('\\') + "\\";
        foreach (string name in new[] { "connect", GameExecutable.ProcessName, GameExecutable.LegacyProcessName })
        {
            foreach (Process process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    try
                    {
                        string? path = process.MainModule?.FileName;
                        if (path != null && path.StartsWith(directory, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    catch (Exception) { /* a process we may not inspect is not ours */ }
                }
            }
        }

        return false;
    }

    public static string NewClientFolder(Install install) => Path.Combine(ClientFolder(install), NewClient.FolderName);

    public static bool IsNewClientRunning(Install install)
    {
        string program = Path.Combine(NewClientFolder(install), NewClient.FileName);
        foreach (Process process in Process.GetProcessesByName(NewClient.ProcessName))
        {
            using (process)
            {
                try
                {
                    if (string.Equals(process.MainModule?.FileName, program, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (Exception) { /* a process we may not inspect is not ours */ }
            }
        }

        return false;
    }

    /// <summary>NEW CLIENT (owner 2026-12-24): only the files of the new client, so that nothing else is hashed or needs to be closed.</summary>
    public static Task<GameClientCheckResult> UpdateNewClientAsync(Install install) =>
        RunAsync(install, verifyAll: true, apply: true, newClientOnly: true);

    public static Task<GameClientCheckResult> CheckAsync(Install install) => RunAsync(install, verifyAll: false, apply: false);

    public static Task<GameClientCheckResult> UpdateAsync(Install install) => RunAsync(install, verifyAll: true, apply: true);

    private static async Task<GameClientCheckResult> RunAsync(Install install, bool verifyAll, bool apply, bool newClientOnly = false)
    {
        string address = ServerAddress.Read(install.Runtime);
        if (address == ServerAddress.Local)
            return new(GameClientStatus.Local, "Game client: updated by the installation.");

        string root = ClientFolder(install);
        if (!File.Exists(Path.Combine(ClientProgramFolder(install), "game.dll")))
            return new(GameClientStatus.NoGameClient, "Game client not found in this installation.");

        string updateFolder = ClientUpdater.UpdateFolder(AppContext.BaseDirectory.TrimEnd('\\'));
        string versionFile = Path.Combine(updateFolder, VersionFileName);
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri($"http://{address}:{ClientUpdate.WebPort}"), Timeout = TimeSpan.FromMinutes(10) };
            GameClientManifestDto? manifest;
            using (var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(ManifestTimeoutSeconds)))
                manifest = await FetchManifestAsync(http, updateFolder, cancel.Token);

            if (manifest == null)
                return new(GameClientStatus.NotConfigured, "Game client update is not configured on the server.");
            if (manifest.Files == null)
                return new(GameClientStatus.Failed, "The server returned no game client file list.");

            if (newClientOnly)
            {
                List<ClientManifestFile> own = NewClient.FilesOf(manifest.Files);
                if (own.Count == 0)
                    return new(GameClientStatus.NotConfigured, "The server does not offer the new client yet.");
                manifest = manifest with { Files = own };
            }

            var planManifest = new ClientManifestDto(manifest.Version, manifest.Files);
            string? localVersion = ReadVersion(versionFile);
            bool quickVersionMatches = !verifyAll && localVersion != null &&
                string.Equals(manifest.Version, localVersion, StringComparison.Ordinal);
            bool sizesDiffer = quickVersionMatches && SizesDiffer(root, manifest.Files);
            List<ClientManifestFile> plan = await Task.Run(() =>
                ClientUpdate.Plan(root, planManifest, localVersion, verifyAll || sizesDiffer));
            // The version stands for the whole list: an update of the new client alone must not say that the rest is up to date too.
            string what = newClientOnly ? "New client" : "Game client";
            if (plan.Count == 0)
            {
                if (!newClientOnly) WriteVersion(versionFile, manifest.Version);
                return new(GameClientStatus.UpToDate, $"{what} is up to date.");
            }

            if (plan.Any(file => NewClient.IsOwnFile(file.Path)) && IsNewClientRunning(install))
                return new(GameClientStatus.GameRunning,
                    apply ? $"{what} not updated: close the new client." : "Game client update available — close the new client, then press UPDATE.",
                    plan.Count);
            if (!newClientOnly && IsGameRunning(ClientProgramFolder(install)))
                return new(GameClientStatus.GameRunning,
                    apply ? "Game client not updated: close the game." : "Game client update available — close the game, then press UPDATE.",
                    plan.Count);
            if (!apply)
                return new(GameClientStatus.UpdateAvailable,
                    $"Game client update available ({plan.Count} file(s)) — press UPDATE.", plan.Count);

            string staging = Path.Combine(updateFolder, StagingFolderName);
            string backup = Path.Combine(updateFolder, BackupFolderName);
            UpdateWindow? window = null;
            try
            {
                UpdateWindow progressWindow = new();
                window = progressWindow;
                progressWindow.Show();
                string updating = newClientOnly ? "new client" : "game client";
                progressWindow.Report($"Updating {updating} ({plan.Count} files)…", 0);
                var progress = new Progress<(int Done, int Total)>(step =>
                    progressWindow.Report($"Updating {updating}… {step.Done}/{step.Total}", (double)step.Done / step.Total));
                await ClientUpdate.StageAsync(plan, staging,
                    async (path, cancel) => await http.GetStreamAsync($"{GameClientManifest.FileRoute}?path={Uri.EscapeDataString(path)}", cancel),
                    progress, CancellationToken.None);
                await Task.Run(() => ClientUpdate.Backup(root, plan, backup));
                progressWindow.Report($"Applying {updating} files…", 1);
                await Task.Run(() => Apply(root, staging, backup, plan));
                if (!newClientOnly) WriteVersion(versionFile, manifest.Version);
                ClientUpdate.Log(updateFolder, $"{updating}: updated {plan.Count} files for {manifest.Version}");
                TryDelete(staging);
                TryDelete(backup);
                return new(GameClientStatus.UpToDate, $"{what} updated ({plan.Count} file(s)).", 0, Changed: true);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException
                                           or UnauthorizedAccessException or InvalidDataException or JsonException or Win32Exception)
            {
                ClientUpdate.Log(updateFolder, $"game client no update: {ex.GetType().Name}: {ex.Message}");
                TryDelete(staging);
                TryDelete(backup);
                return new(GameClientStatus.Failed, $"{what} update failed: {ex.Message}");
            }
            finally
            {
                window?.Close();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException
                                       or UnauthorizedAccessException or InvalidDataException or JsonException or UriFormatException
                                       or Win32Exception)
        {
            ClientUpdate.Log(updateFolder, $"game client check failed: {ex.GetType().Name}: {ex.Message}");
            return ex is InvalidDataException or JsonException
                ? new GameClientCheckResult(GameClientStatus.Failed, "The server's game client update list is not valid.")
                : new GameClientCheckResult(GameClientStatus.NoServer, "Game client: server not reachable for the check.");
        }
    }

    private static async Task<GameClientManifestDto?> FetchManifestAsync(HttpClient http, string updateFolder, CancellationToken cancel)
    {
        using HttpResponseMessage response = await http.GetAsync(GameClientManifest.ManifestRoute, cancel);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        if (!response.IsSuccessStatusCode)
        {
            string detail = await response.Content.ReadAsStringAsync(cancel);
            ClientUpdate.Log(updateFolder, $"game client manifest {response.StatusCode}: {detail}");
            throw new InvalidDataException("The server's game client update list is not valid.");
        }

        return await response.Content.ReadFromJsonAsync<GameClientManifestDto>(
            new JsonSerializerOptions(JsonSerializerDefaults.Web), cancel);
    }

    /// <summary>Copies the verified staging files over the game client and restores the backup if any copy or check fails.</summary>
    private static void Apply(string root, string staging, string backup, IReadOnlyList<ClientManifestFile> files)
    {
        var copied = new List<string>();
        try
        {
            foreach (ClientManifestFile file in files)
            {
                string target = Local(root, file.Path);
                copied.Add(file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(Local(staging, file.Path), target, overwrite: true);
                if (!ClientUpdate.SameHash(ClientUpdate.HashOf(target), file.Sha256))
                    throw new InvalidDataException($"'{file.Path}' does not match after the copy.");
            }
        }
        catch
        {
            foreach (string relative in copied)
            {
                string saved = Local(backup, relative);
                string target = Local(root, relative);
                if (File.Exists(saved))
                    File.Copy(saved, target, overwrite: true);
                else if (File.Exists(target))
                    File.Delete(target);
            }

            throw;
        }
    }

    /// <summary>A cheap check that also catches a deleted file when the list version is unchanged; a wrong hash of the same size still waits for UPDATE.</summary>
    private static bool SizesDiffer(string root, IReadOnlyList<ClientManifestFile> files)
    {
        foreach (ClientManifestFile file in files)
        {
            var info = new FileInfo(Local(root, file.Path));
            if (!info.Exists || info.Length != file.Size)
                return true;
        }

        return false;
    }

    private static string Local(string folder, string relative) =>
        Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));

    private static string? ReadVersion(string file)
    {
        try { return File.Exists(file) ? File.ReadAllText(file).Trim() : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static void WriteVersion(string file, string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, version + Environment.NewLine);
    }

    private static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
