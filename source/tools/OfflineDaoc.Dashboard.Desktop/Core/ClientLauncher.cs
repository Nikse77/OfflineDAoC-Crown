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

    private string ClassicDirectory
    {
        get
        {
            string official = Path.Combine(_install.Runtime, "client-opendaoc", "app");
            return File.Exists(Path.Combine(official, "game.dll")) ? official : Path.Combine(_install.Runtime, "client");
        }
    }

    private string ClassicConnector => Path.Combine(ClassicDirectory, "connect.exe");

    public bool ClassicAvailable => File.Exists(ClassicConnector);

    public void LaunchClassic()
    {
        if (!File.Exists(ClassicConnector) || !File.Exists(Path.Combine(ClassicDirectory, "game.dll")))
            throw new FileNotFoundException("The isolated client or connection utility is missing.");

        var credentials = PortableCredentials.ReadOrCreate(_install.Runtime);
        EnsureBorderlessFullscreen();
        ClientSessionDiagnostics.Prepare(_install.LogsDirectory);
        Process? client = Process.Start(new ProcessStartInfo(ClassicConnector)
        {
            WorkingDirectory = ClassicDirectory,
            UseShellExecute = false,
            ArgumentList = { "game.dll", ServerAddress.Read(_install.Runtime), credentials.Account, credentials.Password },
        });
        if (client != null)
            ClientSessionDiagnostics.Start(client, ClassicDirectory, _install.LogsDirectory);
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
