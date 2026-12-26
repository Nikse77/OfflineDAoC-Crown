using System.IO;
using System.Text;

namespace OfflineDaoc.ArmorSets;

/// <summary>
/// What one install writes: the files built by <see cref="ArmorWorkspace"/> for the folder of the sets, the owner's paintings as
/// painted, and the text of the Bounty Reskin Master's file of the owner's sets.
/// </summary>
public sealed record InstallRequest(string Label, IReadOnlyList<(string FileName, byte[] Bytes)> SetFiles,
    IReadOnlyList<(string FileName, byte[] Bytes)> Paintings, string LooksText);

/// <summary>
/// Owner 2026-12-12: installs an armor set, after a backup of every file it changes; a backup can be restored. Since 2026-12-26 for
/// the new client alone: the sets go to client-opendaoc\crown-client\sets, from where the dashboard's client update takes them to
/// the other PCs; the paintings and the backups stay on this PC, in runtime\armor-sets; the server's looks file is
/// runtime\data\armor_set_looks.csv. The new client reads the sets once, when it starts, so it may run meanwhile. Each file is
/// written to a temporary name first and then moved over the old one.
/// </summary>
public sealed class ArmorInstaller
{
    public const string BackupManifest = "armorset-backup.txt";
    private const string SetsKey = "sets/";
    private const string PaintingsKey = "paintings/";
    private const string LooksKey = "data/armor_set_looks.csv";

    private readonly string _sets;
    private readonly string _runtime;
    private readonly Func<DateTime> _now;

    public ArmorInstaller(string clientRoot, Func<DateTime>? now = null)
    {
        string client = Path.GetFullPath(clientRoot);
        _sets = Path.Combine(client, "crown-client", "sets");
        _runtime = Path.GetDirectoryName(client)!;
        _now = now ?? (() => DateTime.Now);
    }

    /// <summary>runtime\data\armor_set_looks.csv: in the data folder next to client-opendaoc, where the database is.</summary>
    public string LooksPath => Target(LooksKey);

    public string PaintingsFolder => Path.Combine(_runtime, "armor-sets", "paintings");

    public string BackupsFolder => Path.Combine(_runtime, "armor-sets", "backups");

    private string Target(string key) =>
        key.StartsWith(SetsKey, StringComparison.Ordinal) ? Path.Combine(_sets, key[SetsKey.Length..])
        : key.StartsWith(PaintingsKey, StringComparison.Ordinal) ? Path.Combine(PaintingsFolder, key[PaintingsKey.Length..])
        : key == LooksKey ? Path.Combine(_runtime, "data", "armor_set_looks.csv")
        : throw new InvalidDataException($"Unknown file {key}.");

    /// <summary>The files an install writes, for the question before it.</summary>
    public IReadOnlyList<string> Targets(InstallRequest request) => Writes(request).Select(w => Target(w.Key)).ToArray();

    private static IReadOnlyList<(string Key, byte[] Bytes)> Writes(InstallRequest request) =>
    [
        .. request.SetFiles.Select(f => (SetsKey + f.FileName, f.Bytes)),
        .. request.Paintings.Select(p => (PaintingsKey + p.FileName, p.Bytes)),
        (LooksKey, Encoding.UTF8.GetBytes(request.LooksText)),
    ];

    /// <summary>Installs; returns the backup folder.</summary>
    public string Install(InstallRequest request)
    {
        var writes = Writes(request);
        string backup = Backup(request.Label, writes.Select(w => w.Key).ToArray());
        foreach (var (key, bytes) in writes) WriteAtomically(Target(key), bytes);
        return backup;
    }

    /// <summary>The backups made by this program, newest first.</summary>
    public IReadOnlyList<string> Backups() => Directory.Exists(BackupsFolder)
        ? Directory.GetDirectories(BackupsFolder).Where(d => File.Exists(Path.Combine(d, BackupManifest)))
            .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, BackupManifest))).ToArray()
        : [];

    /// <summary>Puts back every file of a backup as it was; a file that did not exist then is removed.</summary>
    public void Restore(string backupFolder)
    {
        foreach (string line in File.ReadAllLines(Path.Combine(backupFolder, BackupManifest)))
        {
            string[] parts = line.Split('\t');
            if (parts.Length != 2) continue;
            string target = Target(parts[1]);
            if (parts[0] == "1") WriteAtomically(target, File.ReadAllBytes(Path.Combine(backupFolder, parts[1])));
            else if (File.Exists(target)) File.Delete(target);
        }
    }

    private string Backup(string label, IReadOnlyList<string> keys)
    {
        string folder = Path.Combine(BackupsFolder, $"{Slug(label)}-{_now():yyyyMMdd-HHmmss}");
        if (Directory.Exists(folder)) throw new InvalidOperationException($"The backup folder {folder} already exists.");
        Directory.CreateDirectory(folder);
        var manifest = new StringBuilder();
        foreach (string key in keys.Distinct())
        {
            string source = Target(key);
            bool existed = File.Exists(source);
            if (existed)
            {
                string copy = Path.Combine(folder, key);
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(source, copy);
            }
            manifest.Append($"{(existed ? 1 : 0)}\t{key}\r\n");
        }
        File.WriteAllText(Path.Combine(folder, BackupManifest), manifest.ToString());
        return folder;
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

/// <summary>
/// Owner 2026-12-12: the Bounty Reskin Master's file of the owner's sets (runtime\data\armor_set_looks.csv, read by the server
/// whenever it changes): one row "id;name;category" per piece of every owner set (and, since 2026-12-13, per item of every helm look).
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

    public static string Generate(SetList list)
    {
        var text = new StringBuilder("id;name;category\n");
        foreach (ArmorSet set in ArmorCatalog.OwnerSets(list))
            foreach (ArmorPiece piece in set.Pieces)
                if (CategoryOf(piece.Slot) is { } category)
                    text.Append($"{piece.ObjectId};{set.Name} {piece.Slot};{category}\n");
        foreach (SetRow helm in list.Rows.Where(row => row.Helm != null)) text.Append($"{helm.Model};{helm.Name};helm\n");
        return text.ToString();
    }
}
