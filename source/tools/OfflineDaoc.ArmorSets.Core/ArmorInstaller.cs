using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace OfflineDaoc.ArmorSets;

/// <summary>
/// What one install writes: the app files built by <see cref="ArmorWorkspace"/> (relative to client-opendaoc\app), the owner's
/// paintings as painted (saved to tools\skins), and the text of the Bounty Reskin Master's file of the owner's sets.
/// </summary>
public sealed record InstallRequest(string Label, IReadOnlyList<(string RelativePath, byte[] Bytes)> AppFiles,
    IReadOnlyList<(string FileName, byte[] Bytes)> Paintings, string LooksText);

/// <summary>
/// Owner 2026-12-12: installs an armor set into the client folder (runtime\client-opendaoc) and the server's looks file
/// (runtime\data\armor_set_looks.csv), after a backup of every file it changes; a backup can be restored. It refuses while the
/// game runs on this PC (it holds the archives). Each file is written to a temporary name first and then moved over the old one.
/// </summary>
public sealed class ArmorInstaller
{
    public const string SyncList = "client-sync-files.txt";
    public const string Checksums = "tools/CHECKSUMS.txt";
    public const string SkinsFolder = "tools/skins";
    public const string BackupPrefix = "client-opendaoc-backup-armorset-";
    public const string BackupManifest = "armorset-backup.txt";
    private const string LooksKey = "data:armor_set_looks.csv";

    private readonly string _client;
    private readonly Func<bool> _gameRunning;
    private readonly Func<DateTime> _now;

    public ArmorInstaller(string clientRoot, Func<bool>? gameRunning = null, Func<DateTime>? now = null)
    {
        _client = Path.GetFullPath(clientRoot);
        _gameRunning = gameRunning ?? GameProcess.IsRunning;
        _now = now ?? (() => DateTime.Now);
    }

    public string ClientRoot => _client;

    /// <summary>runtime\data\armor_set_looks.csv: the data folder next to client-opendaoc, where the database is.</summary>
    public string LooksPath => Path.GetFullPath(Path.Combine(_client, "..", "data", "armor_set_looks.csv"));

    private string Target(string key) => key == LooksKey ? LooksPath : Path.Combine(_client, key.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Installs; returns the backup folder.</summary>
    public string Install(InstallRequest request)
    {
        if (_gameRunning()) throw new InvalidOperationException("The game is running on this PC: close it before installing.");
        var writes = new List<(string Key, byte[] Bytes)>();
        foreach (var (path, bytes) in request.AppFiles) writes.Add(($"app/{path}", bytes));
        var paintingKeys = request.Paintings.Select(p => $"{SkinsFolder}/{p.FileName}").ToArray();
        for (int i = 0; i < request.Paintings.Count; i++) writes.Add((paintingKeys[i], request.Paintings[i].Bytes));
        writes.Add((SyncList, UpdatedSyncList(Read(SyncList), paintingKeys)));
        writes.Add((Checksums, UpdatedChecksums(Read(Checksums), request.Paintings.Select((p, i) => (paintingKeys[i], p.Bytes)))));
        writes.Add((LooksKey, Encoding.UTF8.GetBytes(request.LooksText)));

        string backup = Backup(request.Label, writes.Select(w => w.Key).ToArray());
        foreach (var (key, bytes) in writes) WriteAtomically(Target(key), bytes);
        return backup;
    }

    /// <summary>The backups made by this program, newest first.</summary>
    public IReadOnlyList<string> Backups()
    {
        string parent = Path.GetDirectoryName(_client)!;
        return Directory.Exists(parent)
            ? Directory.GetDirectories(parent, BackupPrefix + "*").Where(d => File.Exists(Path.Combine(d, BackupManifest)))
                .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, BackupManifest))).ToArray()
            : [];
    }

    /// <summary>Puts back every file of a backup as it was; a file that did not exist then is removed.</summary>
    public void Restore(string backupFolder)
    {
        if (_gameRunning()) throw new InvalidOperationException("The game is running on this PC: close it before restoring.");
        foreach (string line in File.ReadAllLines(Path.Combine(backupFolder, BackupManifest)))
        {
            string[] parts = line.Split('\t');
            if (parts.Length != 2) continue;
            string target = Target(parts[1]);
            if (parts[0] == "1") WriteAtomically(target, File.ReadAllBytes(Path.Combine(backupFolder, BackupName(parts[1]))));
            else if (File.Exists(target)) File.Delete(target);
        }
    }

    private string Backup(string label, IReadOnlyList<string> keys)
    {
        string folder = Path.Combine(Path.GetDirectoryName(_client)!, $"{BackupPrefix}{Slug(label)}-{_now():yyyyMMdd-HHmmss}");
        if (Directory.Exists(folder)) throw new InvalidOperationException($"The backup folder {folder} already exists.");
        Directory.CreateDirectory(folder);
        var manifest = new StringBuilder();
        var restore = new StringBuilder();
        restore.Append($"Backup made by Armor Set Studio before installing \"{label}\" ({_now():yyyy-MM-dd HH:mm:ss}).\r\n");
        restore.Append("Restore it from Armor Set Studio (Restore a backup), or by hand: copy every file of this folder over the one with the\r\n");
        restore.Append("same path in client-opendaoc (runtime-data\\armor_set_looks.csv goes to runtime\\data), and delete the files listed as new.\r\n\r\n");
        foreach (string key in keys.Distinct())
        {
            string source = Target(key);
            bool existed = File.Exists(source);
            if (existed)
            {
                string copy = Path.Combine(folder, BackupName(key).Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(source, copy);
            }
            manifest.Append($"{(existed ? 1 : 0)}\t{key}\r\n");
            restore.Append(existed ? $"  {BackupName(key)}\r\n" : $"  {key} (new: delete it)\r\n");
        }
        File.WriteAllText(Path.Combine(folder, BackupManifest), manifest.ToString());
        File.WriteAllText(Path.Combine(folder, "RESTORE.txt"), restore.ToString());
        return folder;
    }

    private static string BackupName(string key) => key == LooksKey ? "runtime-data/armor_set_looks.csv" : key;

    private byte[] Read(string key) => File.Exists(Target(key)) ? File.ReadAllBytes(Target(key)) : [];

    /// <summary>The client sync list with the paths added that it lacks (case ignored), CRLF like the list. Pure.</summary>
    public static byte[] UpdatedSyncList(byte[] list, IEnumerable<string> paths)
    {
        string text = Encoding.UTF8.GetString(list);
        var listed = text.Split('\n').Select(l => l.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder(text);
        if (sb.Length > 0 && !text.EndsWith('\n')) sb.Append("\r\n");
        foreach (string path in paths)
            if (listed.Add(path)) sb.Append(path).Append("\r\n");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// <summary>tools\CHECKSUMS.txt ("&lt;sha256&gt;  &lt;path&gt;", CRLF) with the hash of each path replaced or added. Pure.</summary>
    public static byte[] UpdatedChecksums(byte[] checksums, IEnumerable<(string Path, byte[] Bytes)> files)
    {
        var lines = Encoding.UTF8.GetString(checksums).Split("\r\n").ToList();
        if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);
        foreach (var (path, bytes) in files)
        {
            string line = $"{Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()}  {path}";
            int index = lines.FindIndex(l => l.Length > 66 && string.Equals(l[66..], path, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) lines[index] = line;
            else lines.Add(line);
        }
        return Encoding.UTF8.GetBytes(string.Concat(lines.Select(l => l + "\r\n")));
    }

    public static void WriteAtomically(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".armorset-tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, overwrite: true);
    }

    public static string Slug(string label)
    {
        string slug = new(label.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray());
        while (slug.Contains("--")) slug = slug.Replace("--", "-");
        slug = slug.Trim('-');
        return slug.Length == 0 ? "set" : slug;
    }
}

/// <summary>Whether the game runs on this PC: any process named "daoccrown" (daoccrown.exe, owner 2026-12-21) or "game"
/// (the old game.exe) counts.</summary>
public static class GameProcess
{
    public static bool IsRunning()
    {
        int count = 0;
        foreach (string name in new[] { "daoccrown", "game" })
        {
            var processes = System.Diagnostics.Process.GetProcessesByName(name);
            foreach (var process in processes) process.Dispose();
            count += processes.Length;
        }
        return count > 0;
    }
}

/// <summary>
/// Owner 2026-12-12: the Bounty Reskin Master's file of the owner's sets (runtime\data\armor_set_looks.csv, read by the server
/// whenever it changes): one row "id;name;category" per piece of every owner set (and, since 2026-12-13, per item of every helm look), the name as objects.csv gives it.
/// </summary>
public static class OwnerLooks
{
    public static string? CategoryOf(string slot) => slot switch
    {
        "Breast" => "torso",
        "Legs" => "legs",
        "Arms" => "arms",
        "Gloves" => "hands",
        "Boots" => "feet",
        _ => null,
    };

    public static string Generate(GameData data)
    {
        var sb = new StringBuilder("id;name;category\n");
        foreach (ArmorSet set in ArmorCatalog.OwnerSets(data))
            foreach (ArmorPiece piece in set.Pieces)
                if (CategoryOf(piece.Slot) is { } category)
                    sb.Append($"{piece.ObjectId};{data.Objects.Rows[piece.ObjectId][1]};{category}\n");
        // Owner 2026-12-13: every item of the owner's helm looks, as a helm.
        foreach (HelmLook look in HelmCatalog.OwnerHelms(data))
            foreach (HelmPiece piece in look.Pieces)
                sb.Append($"{piece.ObjectId};{piece.Name};helm\n");
        return sb.ToString();
    }
}
