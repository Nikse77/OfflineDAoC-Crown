#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>What the server knows about the game client files it keeps in sync: the list version and every listed file.</summary>
internal sealed record GameClientManifestDto(string? Version, IReadOnlyList<ClientManifestFile> Files);

/// <summary>
/// Owner 2026-12-24: the new client (Crown Client), a program of its own that will replace the original game client. It lives in
/// <c>runtime\client-opendaoc\crown-client</c>, is kept equal to the server's through the same list as the game client, and is started by
/// the NEW CLIENT button. It gets the address, the account and the password on its standard input, never on the command line.
/// </summary>
internal static class NewClient
{
    public const string FolderName = "crown-client";
    public const string FileName = "CrownClient.exe";
    public const string ProcessName = "CrownClient";

    public static bool IsOwnFile(string path) => path.StartsWith(FolderName + "/", StringComparison.OrdinalIgnoreCase);

    public static List<ClientManifestFile> FilesOf(IEnumerable<ClientManifestFile> files) => files.Where(file => IsOwnFile(file.Path)).ToList();

    /// <summary>The three lines the program reads; a line break inside a value would shift the others, so it is refused.</summary>
    public static string InputFor(string address, string account, string password)
    {
        if (new[] { address, account, password }.Any(value => string.IsNullOrEmpty(value) || value.IndexOfAny(['\r', '\n']) >= 0))
            throw new ArgumentException("The server address, the account or the password is not usable.");
        return address + "\n" + account + "\n" + password + "\n";
    }
}

/// <summary>
/// Owner 2026-11-26: the server side of the game client sync. The server reads
/// <c>runtime\client-opendaoc\client-sync-files.txt</c>; every line is a path relative to
/// <c>runtime\client-opendaoc</c> (forward slashes in the manifest, Windows separators accepted in the list). Comments and blank lines are
/// ignored; a directory entry includes its files recursively; the list file itself is never synced. Hashes are cached by path, size and
/// write time, so a request costs a directory check and only hashes what changed.
/// </summary>
internal static class GameClientManifest
{
    public const string RootFolderName = "client-opendaoc";
    public const string ListFileName = "client-sync-files.txt";
    public const string ManifestRoute = "/api/v1/game-client-manifest";
    public const string FileRoute = "/api/v1/game-client-file";

    private static readonly ConcurrentDictionary<string, (long Size, long Ticks, string Hash)> HashCache = new(StringComparer.OrdinalIgnoreCase);

    public static GameClientManifestDto Build(string rootFolder, string listFile)
    {
        string root = Path.GetFullPath(rootFolder);
        HashSet<string> paths = ListedPaths(root, listFile, out string listText);
        var files = new List<ClientManifestFile>();
        foreach (string relative in paths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            string full = FullPath(root, relative);
            var info = new FileInfo(full);
            if (!info.Exists)
                throw new InvalidDataException($"'{relative}' is listed in {ListFileName} but does not exist in {RootFolderName}.");
            files.Add(new ClientManifestFile(relative, info.Length, CachedHash(full, info)));
        }

        return new GameClientManifestDto(VersionOf(listText, files), files);
    }

    /// <summary>Whether the server's list currently names this file. Pure apart from reading the list and its directories.</summary>
    public static bool IsListed(string rootFolder, string listFile, string? relative)
    {
        if (!ClientUpdate.IsSafeRelativePath(relative))
            return false;
        try
        {
            string root = Path.GetFullPath(rootFolder);
            return ListedPaths(root, listFile, out _).Contains(relative!);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (InvalidDataException) { return false; }
    }

    private static HashSet<string> ListedPaths(string root, string listFile, out string listText)
    {
        var listInfo = new FileInfo(listFile);
        if (!listInfo.Exists)
            throw new InvalidDataException($"{ListFileName} is missing from {RootFolderName}.");
        listText = File.ReadAllText(listFile);
        string listFull = Path.GetFullPath(listFile);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in listText.Split('\n'))
        {
            string line = raw.Trim().Replace('\\', '/').TrimEnd('/');
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            if (!ClientUpdate.IsSafeRelativePath(line))
                throw new InvalidDataException($"'{line}' is not a safe path inside {RootFolderName}.");
            string full = FullPath(root, line);
            if (Directory.Exists(full))
            {
                foreach (string file in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories))
                    Add(paths, root, file, listFull);
                continue;
            }
            if (!File.Exists(full))
                throw new InvalidDataException($"'{line}' is listed in {ListFileName} but does not exist in {RootFolderName}.");
            Add(paths, root, full, listFull);
        }

        if (paths.Count == 0)
            throw new InvalidDataException($"{ListFileName} names no files.");
        return paths;
    }

    private static void Add(HashSet<string> paths, string root, string full, string listFull)
    {
        if (string.Equals(Path.GetFullPath(full), listFull, StringComparison.OrdinalIgnoreCase))
            return;
        string relative = Path.GetRelativePath(root, full).Replace('\\', '/');
        if (ClientUpdate.IsSafeRelativePath(relative))
            paths.Add(relative);
    }

    private static string CachedHash(string file, FileInfo info)
    {
        long ticks = info.LastWriteTimeUtc.Ticks;
        if (HashCache.TryGetValue(file, out var known) && known.Size == info.Length && known.Ticks == ticks)
            return known.Hash;
        string hash = ClientUpdate.HashOf(file);
        HashCache[file] = (info.Length, ticks, hash);
        return hash;
    }

    private static string VersionOf(string listText, IReadOnlyList<ClientManifestFile> files)
    {
        var text = new StringBuilder(listText.Replace("\r\n", "\n"));
        foreach (ClientManifestFile file in files)
            text.Append('\n').Append(file.Path).Append('|').Append(file.Size).Append('|').Append(file.Sha256);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static string FullPath(string root, string relative) =>
        Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
}
