#nullable enable
using System;
using System.IO;
using System.IO.Compression;
namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>
/// The zip of the client-only program that the web dashboard offers for download (owner 2026-11-18): the folder <c>dashboard</c> with the
/// program, to be put next to <c>client-opendaoc</c> on a computer that only plays, and a <c>server-address.txt</c> with the address of
/// this computer, so that the client finds the server at once. No account, no password: the account is typed in the client's window.
/// </summary>
internal static class ClientPackage
{
    public const string FolderInZip = "dashboard";
    public const string AddressFile = "server-address.txt";
    public const string StartFile = "START CLIENT ONLY.cmd";
    public const string ProgramFile = "OfflineDaoc.Dashboard.Desktop.Client.exe";

    /// <summary>The launcher next to <c>client-opendaoc</c> and <c>dashboard</c>: the same name as on the server computer.</summary>
    public static readonly string StartScript =
        "@echo off\r\n" +
        "setlocal\r\n" +
        "cd /d \"%~dp0\"\r\n" +
        "rem Offline DAoC, client only: a small window to enter the realm of a server running on another computer.\r\n" +
        "rem The server address is kept in server-address.txt and the account in account.txt, next to this file.\r\n" +
        $"if not exist \"%~dp0{FolderInZip}\\{ProgramFile}\" (\r\n" +
        "  echo This folder is incomplete. Download the client again from the web dashboard, then retry.\r\n" +
        "  pause\r\n" +
        "  exit /b 1\r\n" +
        ")\r\n" +
        $"start \"\" \"%~dp0{FolderInZip}\\{ProgramFile}\"\r\n";

    public const string ShortcutFile = "CREATE DESKTOP SHORTCUT.cmd";

    /// <summary>
    /// Makes the shortcut "Offline DAoC" on the desktop of whoever runs it, with the program's own icon (the program is the target, so no console
    /// window appears). The desktop is asked of Windows: it may be a OneDrive folder.
    /// </summary>
    public static readonly string ShortcutScript = $"""
        @echo off
        setlocal
        cd /d "%~dp0"
        set "TARGET=%~dp0{FolderInZip}\{ProgramFile}"
        if not exist "%TARGET%" (
          echo This folder is incomplete. Download the client again from the web dashboard, then retry.
          pause
          exit /b 1
        )
        powershell -NoProfile -Command "$s = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'Offline DAoC.lnk')); $s.TargetPath = $env:TARGET; $s.WorkingDirectory = Split-Path $env:TARGET; $s.IconLocation = $env:TARGET + ',0'; $s.Description = 'Offline DAoC, client only'; $s.Save()"
        if errorlevel 1 (
          echo The shortcut could not be made.
        ) else (
          echo The shortcut "Offline DAoC" is on the desktop.
        )
        pause
        """.ReplaceLineEndings("\r\n") + "\r\n";

    /// <summary>Writes the zip: every file of the folder under <c>dashboard/</c>, the two launchers, and the address file when an address is given.</summary>
    public static void Write(Stream output, string folder, string? serverAddress)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        string root = Path.GetFullPath(folder);
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            zip.CreateEntryFromFile(file, $"{FolderInZip}/{relative}", CompressionLevel.Fastest);
        }

        foreach ((string name, string text) in new[] { (StartFile, StartScript), (ShortcutFile, ShortcutScript) })
        {
            using var script = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Fastest).Open());
            script.Write(text);
        }

        if (string.IsNullOrWhiteSpace(serverAddress)) return;
        ZipArchiveEntry entry = zip.CreateEntry(AddressFile, CompressionLevel.Fastest);
        using var writer = new StreamWriter(entry.Open());
        writer.WriteLine(serverAddress.Trim());
    }

    /// <summary>The address the browser used to reach this computer, when it can be the server address of another computer (not this computer itself).</summary>
    public static string? AddressForClient(string host) =>
        string.IsNullOrWhiteSpace(host) || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        (System.Net.IPAddress.TryParse(host, out System.Net.IPAddress? ip) && System.Net.IPAddress.IsLoopback(ip))
            ? null
            : host.Trim();
}
