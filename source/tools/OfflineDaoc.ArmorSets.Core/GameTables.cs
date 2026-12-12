using System.IO;
using System.Text;

namespace OfflineDaoc.ArmorSets;

/// <summary>
/// One CSV table of gamedata.mpk (objects.csv, pskins.csv, mskins.csv): CRLF lines, comma separated, data rows start with their
/// numeric id. Rows are only ever added at the end; the existing text is kept byte for byte.
/// </summary>
public sealed class GameTable
{
    private readonly byte[] _original;
    private readonly List<string> _added = [];

    public GameTable(string name, byte[] bytes)
    {
        Name = name;
        _original = bytes;
        string text = Encoding.Latin1.GetString(bytes);
        if (!text.EndsWith("\r\n", StringComparison.Ordinal))
            throw new InvalidDataException($"{name} does not end with CRLF.");
        foreach (string line in text.Split("\r\n"))
        {
            int comma = line.IndexOf(',');
            if (comma > 0 && int.TryParse(line.AsSpan(0, comma), out int id))
                Rows[id] = line.Split(',');
        }
    }

    public string Name { get; }

    /// <summary>The data rows by id, each split on commas (column 0 is the id).</summary>
    public Dictionary<int, string[]> Rows { get; } = [];

    public int MaxId => Rows.Count == 0 ? 0 : Rows.Keys.Max();

    public bool Changed => _added.Count > 0;

    /// <summary>Adds a row after the last one; its id must be new.</summary>
    public void Add(string[] row)
    {
        int id = int.Parse(row[0]);
        if (Rows.ContainsKey(id)) throw new InvalidOperationException($"{Name}: id {id} is already used.");
        if (row.Any(field => field.Contains('\r') || field.Contains('\n') || field.Contains(',')))
            throw new ArgumentException($"{Name}: a field of row {id} has a comma or a line break.");
        Rows[id] = row;
        _added.Add(string.Join(',', row));
    }

    public byte[] Bytes() => _added.Count == 0
        ? _original
        : [.. _original, .. Encoding.Latin1.GetBytes(string.Concat(_added.Select(row => row + "\r\n")))];
}

/// <summary>gamedata.mpk with the three tables the armor sets use.</summary>
public sealed class GameData
{
    public GameData(Mpk archive)
    {
        Archive = archive;
        Objects = Table("objects.csv");
        PSkins = Table("pskins.csv");
        MSkins = Table("mskins.csv");
    }

    public Mpk Archive { get; }
    public GameTable Objects { get; }
    public GameTable PSkins { get; }
    public GameTable MSkins { get; }

    private GameTable Table(string name) =>
        new(name, (Archive.Find(name) ?? throw new InvalidDataException($"gamedata.mpk has no {name}.")).Data);

    /// <summary>The archive with the added rows; the files of the other tables keep their compressed bytes.</summary>
    public byte[] Write()
    {
        foreach (GameTable table in new[] { Objects, PSkins, MSkins }.Where(table => table.Changed))
        {
            int index = Archive.Entries.FindIndex(entry => string.Equals(entry.Name, table.Name, StringComparison.OrdinalIgnoreCase));
            MpkEntry old = Archive.Entries[index];
            Archive.Entries[index] = new MpkEntry(old.Name, old.Field0, old.Field1, table.Bytes());
        }
        return Archive.Write();
    }
}
