using System.Diagnostics;
using System.IO;
using OfflineDaoc.Launcher;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// ENTER REALM, as the launcher does it: the classic client through <c>connect.exe game.dll address account
/// password</c> after forcing borderless windowed mode, logging in with the installation's local account. The address is
/// <see cref="ServerAddress"/> (this computer unless <c>server-address.txt</c> says otherwise).
/// </summary>
internal sealed class ClientLauncher
{
    private readonly Install _install;

    public ClientLauncher(Install install)
    {
        _install = install;
    }

    /* ---------------- classic client ---------------- */

    public string ClassicDirectory
    {
        get
        {
            string official = Path.Combine(_install.Runtime, "client-opendaoc", "app");
            return File.Exists(Path.Combine(official, "game.dll")) ? official : Path.Combine(_install.Runtime, "client");
        }
    }

    private string ClassicConnector => Path.Combine(ClassicDirectory, "connect.exe");

    public bool ClassicAvailable => File.Exists(ClassicConnector);

    /// <summary>
    /// Owner 2026-11-12: graphics-driver control panels (AMD Adrenalin) only take a program ending in .exe, so the client is started as
    /// a copy of game.dll kept beside it (same bytes; the copy is made again when game.dll is newer or of another size). Owner
    /// 2026-12-21: the copy is daoccrown.exe (it was game.exe); the old game.exe is removed. Returns the name to start; game.dll
    /// itself if the copy cannot be made.
    /// </summary>
    internal static string EnsureGameExecutable(string clientDirectory)
    {
        string dll = Path.Combine(clientDirectory, GameExecutable.Library);
        string exe = Path.Combine(clientDirectory, GameExecutable.FileName);
        try
        {
            var source = new FileInfo(dll);
            var copy = new FileInfo(exe);
            if (!copy.Exists || copy.Length != source.Length || copy.LastWriteTimeUtc < source.LastWriteTimeUtc)
                File.Copy(dll, exe, overwrite: true);
            RemoveLegacyCopy(clientDirectory);
            return GameExecutable.FileName;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "game.dll";
        }
    }

    /// <summary>The old game.exe copy goes once daoccrown.exe exists; a copy still running or locked stays for the next start.</summary>
    private static void RemoveLegacyCopy(string clientDirectory)
    {
        try
        {
            string legacy = Path.Combine(clientDirectory, GameExecutable.LegacyFileName);
            if (File.Exists(legacy)) File.Delete(legacy);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    public void LaunchClassic()
    {
        if (!File.Exists(ClassicConnector) || !File.Exists(Path.Combine(ClassicDirectory, "game.dll")))
            throw new FileNotFoundException("The isolated client or connection utility is missing.");

        var credentials = PortableCredentials.ReadOrCreate(_install.Runtime);
        string program = EnsureGameExecutable(ClassicDirectory);
        EnsureBorderlessFullscreen();
        ClientSessionDiagnostics.Prepare(_install.LogsDirectory);
        Process? client = Process.Start(new ProcessStartInfo(ClassicConnector)
        {
            WorkingDirectory = ClassicDirectory,
            UseShellExecute = false,
            ArgumentList = { program, ServerAddress.Read(_install.Runtime), credentials.Account, credentials.Password },
        });
        if (client != null)
            ClientSessionDiagnostics.Start(client, ClassicDirectory, _install.LogsDirectory);
    }

    /* ---------------- new client ---------------- */

    private string NewClientProgram => Path.Combine(_install.Runtime, Web.GameClientManifest.RootFolderName, Web.NewClient.FolderName, Web.NewClient.FileName);

    /// <summary>Owner 2026-12-24: starts the new client; address, account and password go through its standard input, never on the command line.</summary>
    public void LaunchNewClient()
    {
        if (!File.Exists(NewClientProgram))
            throw new FileNotFoundException("The new client is not installed yet.");

        var credentials = PortableCredentials.ReadOrCreate(_install.Runtime);
        string input = Web.NewClient.InputFor(ServerAddress.Read(_install.Runtime), credentials.Account, credentials.Password);
        using Process client = Process.Start(new ProcessStartInfo(NewClientProgram)
        {
            WorkingDirectory = Path.GetDirectoryName(NewClientProgram)!,
            UseShellExecute = false,
            RedirectStandardInput = true,
            StandardInputEncoding = System.Text.Encoding.Latin1,
        }) ?? throw new InvalidOperationException("The new client did not start.");
        client.StandardInput.Write(input);
        client.StandardInput.Close();
    }

    // Use this installation's own client profile (paths.dat settings=), never another copy's preferences.
    private void EnsureBorderlessFullscreen()
    {
        string profile = "OfflineDAoC036";
        string pathsFile = Path.Combine(ClassicDirectory, "paths.dat");
        if (File.Exists(pathsFile))
        {
            string? value = File.ReadLines(pathsFile).FirstOrDefault(line => line.TrimStart().StartsWith("settings=", StringComparison.OrdinalIgnoreCase));
            if (value != null)
            {
                string candidate = value[(value.IndexOf('=') + 1)..].Trim();
                if (candidate.Length > 0 && candidate.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-')) profile = candidate;
            }
        }

        string profileDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Electronic Arts", "Dark Age of Camelot", profile);
        Directory.CreateDirectory(profileDirectory);
        string path = Path.Combine(profileDirectory, "user.dat");
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
        int mainIndex = lines.FindIndex(line => line.Trim().Equals("[main]", StringComparison.OrdinalIgnoreCase));
        if (mainIndex < 0)
        {
            if (lines.Count > 0 && lines[^1].Length != 0) lines.Add(string.Empty);
            lines.Add("[main]");
            lines.Add("fullscreen_windowed=1");
        }
        else
        {
            int sectionEnd = lines.FindIndex(mainIndex + 1, line => line.TrimStart().StartsWith('['));
            if (sectionEnd < 0) sectionEnd = lines.Count;
            int settingIndex = -1;
            for (int index = mainIndex + 1; index < sectionEnd; index++)
            {
                if (lines[index].TrimStart().StartsWith("fullscreen_windowed=", StringComparison.OrdinalIgnoreCase))
                {
                    settingIndex = index;
                    break;
                }
            }

            if (settingIndex >= 0) lines[settingIndex] = "fullscreen_windowed=1";
            else lines.Insert(sectionEnd, "fullscreen_windowed=1");
        }

        File.WriteAllLines(path, lines);
    }
}
