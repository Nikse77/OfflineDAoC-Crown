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

    /// <summary>Writes the zip: every file of the folder under <c>dashboard/</c>, and the address file when an address is given.</summary>
    public static void Write(Stream output, string folder, string? serverAddress)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        string root = Path.GetFullPath(folder);
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            zip.CreateEntryFromFile(file, $"{FolderInZip}/{relative}", CompressionLevel.Fastest);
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
