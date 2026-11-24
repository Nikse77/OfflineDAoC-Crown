#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>One file of the client-only program as the server holds it: its path under the program folder (always with <c>/</c>), size and SHA-256.</summary>
internal sealed record ClientManifestFile(string Path, long Size, string Sha256);

/// <summary>What the web dashboard says about the client-only program: the product version of its main library and every file.</summary>
internal sealed record ClientManifestDto(string? Version, IReadOnlyList<ClientManifestFile> Files);

/// <summary>
/// The server side of the client self-update (owner 2026-11-24): the list of files of <c>runtime\dashboard-client</c> with their hashes.
/// Hashes are cached by path, size and write time, so asking again costs a directory scan, not 140 MB of hashing.
/// </summary>
internal static class ClientManifest
{
    /// <summary>The main library of the client-only program: its product version (<c>0.1.n+commit</c>) is the version of the whole folder.</summary>
    public const string ProgramLibrary = "OfflineDaoc.Dashboard.Desktop.Client.dll";

    private static readonly ConcurrentDictionary<string, (long Size, long Ticks, string Hash)> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ClientManifestDto Build(string folder)
    {
        string root = System.IO.Path.GetFullPath(folder);
        var files = new List<ClientManifestFile>();
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).OrderBy(name => name, StringComparer.Ordinal))
        {
            var info = new FileInfo(file);
            string relative = System.IO.Path.GetRelativePath(root, file).Replace('\\', '/');
            files.Add(new ClientManifestFile(relative, info.Length, CachedHash(file, info)));
        }

        return new ClientManifestDto(ClientUpdate.ProductVersionOf(System.IO.Path.Combine(root, ProgramLibrary)), files);
    }

    private static string CachedHash(string file, FileInfo info)
    {
        long ticks = info.LastWriteTimeUtc.Ticks;
        if (Cache.TryGetValue(file, out var known) && known.Size == info.Length && known.Ticks == ticks)
            return known.Hash;
        string hash = ClientUpdate.HashOf(file);
        Cache[file] = (info.Length, ticks, hash);
        return hash;
    }
}

/// <summary>
/// The client side of the self-update (owner 2026-11-24). The client-only program compares itself with the server's manifest, downloads
/// the files that differ into a staging folder next to its own, checks every hash, keeps a backup of what it is about to replace, and starts
/// a small script that waits for the program to exit, copies the staged files over it, restores the backup if the copy fails, and starts the
/// program again. The program cannot replace its own files while it runs, and the script uses only what Windows has (cmd, robocopy, PowerShell).
/// </summary>
internal static class ClientUpdate
{
    /// <summary>The port of the dashboard's web service (the same number as <c>WebPolicy.Port</c>, which the client program does not compile).</summary>
    public const int WebPort = 10350;

    public const string ManifestRoute = "/api/v1/client-manifest";
    public const string FileRoute = "/api/v1/client-file";

    /// <summary>Given to the program the script starts, so that it does not look for an update again at once.</summary>
    public const string UpdatedArgument = "--updated";

    /// <summary>Starts the program without looking for an update.</summary>
    public const string NoUpdateArgument = "--no-update";

    public const string UpdateFolderName = "dashboard-update";
    public const string LogFileName = "update.log";

    public static string HashOf(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static bool SameHash(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    public static string? ProductVersionOf(string file)
    {
        try { return File.Exists(file) ? FileVersionInfo.GetVersionInfo(file).ProductVersion : null; }
        catch (IOException) { return null; }
    }

    /// <summary>A path that stays inside the program folder: relative, with <c>/</c>, no <c>.</c> or <c>..</c> part, no drive, no control character.</summary>
    public static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 260) return false;
        if (path.Contains('\\') || path.Contains(':') || path.StartsWith('/') || path.Any(char.IsControl)) return false;
        return path.Split('/').All(part => part.Length > 0 && part != "." && part != "..");
    }

    private static string Local(string folder, string relative) =>
        System.IO.Path.Combine(folder, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>
    /// The files to fetch: none when the program's version is the server's (unless <paramref name="verifyAll"/>, the UPDATE button of the
    /// client window, which checks every file whatever the version), otherwise every file that is missing, of another size or of another
    /// hash. Files that only the client has are left alone.
    /// </summary>
    public static List<ClientManifestFile> Plan(string programFolder, ClientManifestDto manifest, string? localVersion, bool verifyAll = false)
    {
        var changes = new List<ClientManifestFile>();
        if (!verifyAll && localVersion != null && string.Equals(manifest.Version, localVersion, StringComparison.Ordinal))
            return changes;

        foreach (ClientManifestFile file in manifest.Files)
        {
            if (!IsSafeRelativePath(file.Path)) continue;
            string local = Local(programFolder, file.Path);
            var info = new FileInfo(local);
            if (!info.Exists || info.Length != file.Size) { changes.Add(file); continue; }
            try
            {
                if (!SameHash(HashOf(local), file.Sha256)) changes.Add(file);
            }
            catch (IOException) { changes.Add(file); }
        }

        return changes;
    }

    /// <summary>Downloads every file into <paramref name="staging"/> (emptied first) and checks size and hash. Any mismatch throws, and nothing is applied.</summary>
    public static async Task StageAsync(IReadOnlyList<ClientManifestFile> files, string staging,
        Func<string, CancellationToken, Task<Stream>> open, IProgress<(int Done, int Total)>? progress, CancellationToken cancel)
    {
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);
        int done = 0;
        foreach (ClientManifestFile file in files)
        {
            if (!IsSafeRelativePath(file.Path)) throw new InvalidDataException($"'{file.Path}' is not a path inside the program folder.");
            string target = Local(staging, file.Path);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
            await using (Stream source = await open(file.Path, cancel).ConfigureAwait(false))
            await using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                await source.CopyToAsync(output, cancel).ConfigureAwait(false);

            if (new FileInfo(target).Length != file.Size || !SameHash(HashOf(target), file.Sha256))
                throw new InvalidDataException($"'{file.Path}' does not match the server's manifest.");
            progress?.Report((++done, files.Count));
        }
    }

    /// <summary>Copies the current version of every file that is about to be replaced into <paramref name="backup"/> (emptied first).</summary>
    public static void Backup(string programFolder, IReadOnlyList<ClientManifestFile> files, string backup)
    {
        if (Directory.Exists(backup)) Directory.Delete(backup, true);
        Directory.CreateDirectory(backup);
        foreach (ClientManifestFile file in files)
        {
            string current = Local(programFolder, file.Path);
            if (!File.Exists(current)) continue;
            string copy = Local(backup, file.Path);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(copy)!);
            File.Copy(current, copy, overwrite: true);
        }
    }

    /// <summary>
    /// The script that finishes the update. Arguments: 1 process id to wait for, 2 staging, 3 backup, 4 program folder, 5 program to start.
    /// robocopy returns 8 or more when a copy failed; the backup is then copied back.
    /// </summary>
    public static readonly string ApplyScript = """
        @echo off
        setlocal
        rem Finishes an update of the client-only program: waits for it to exit, copies the staged files over it, restores the backup on failure.
        set "LOG=%~dp2update.log"
        powershell -NoProfile -Command "Wait-Process -Id %~1 -Timeout 60 -ErrorAction SilentlyContinue"
        robocopy "%~2" "%~4" /E /R:30 /W:1 /NFL /NDL /NJH /NJS /NP >nul
        if errorlevel 8 goto restore
        echo %date% %time% update applied>>"%LOG%"
        goto clean
        :restore
        echo %date% %time% the copy failed, the previous files are put back>>"%LOG%"
        robocopy "%~3" "%~4" /E /R:30 /W:1 /NFL /NDL /NJH /NJS /NP >nul
        :clean
        rmdir /s /q "%~2"
        rmdir /s /q "%~3"
        start "" "%~5" --updated
        (goto) 2>nul & del "%~f0"
        """.ReplaceLineEndings("\r\n") + "\r\n";

    /// <summary>Writes the script to the temporary folder and starts it, with no window. The caller must exit at once.</summary>
    public static void LaunchApply(string staging, string backup, string programFolder, string program)
    {
        string script = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"offline-daoc-update-{Guid.NewGuid():N}.cmd");
        File.WriteAllText(script, ApplyScript, Encoding.ASCII);
        var start = new ProcessStartInfo(script) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in new[] { Environment.ProcessId.ToString(), staging, backup, programFolder.TrimEnd('\\'), program })
            start.ArgumentList.Add(argument);
        Process.Start(start);
    }

    public static void Log(string updateFolder, string message)
    {
        try
        {
            Directory.CreateDirectory(updateFolder);
            File.AppendAllText(System.IO.Path.Combine(updateFolder, LogFileName), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (IOException) { /* the log is a courtesy */ }
        catch (UnauthorizedAccessException) { }
    }
}
