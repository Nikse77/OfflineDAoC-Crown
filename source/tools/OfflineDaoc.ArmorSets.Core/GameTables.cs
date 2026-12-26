using System.IO;
using System.Text;

namespace OfflineDaoc.ArmorSets;

/// <summary>
/// One CSV table of gamedata.mpk (objects.csv, pskins.csv, mskins.csv): CRLF lines, comma separated, data rows start with their
/// numeric id. Only read (owner 2026-12-26: the studio no longer writes the original client's files).
/// </summary>
public sealed class GameTable
{
    public GameTable(string name, byte[] bytes)
    {
        Name = name;
        foreach (string line in Encoding.Latin1.GetString(bytes).Split("\r\n"))
        {
            int comma = line.IndexOf(',');
            if (comma > 0 && int.TryParse(line.AsSpan(0, comma), out int id)) Rows[id] = line.Split(',');
        }
    }

    public string Name { get; }

    /// <summary>The data rows by id, each split on commas (column 0 is the id).</summary>
    public Dictionary<int, string[]> Rows { get; } = [];

    public int MaxId => Rows.Count == 0 ? 0 : Rows.Keys.Max();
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
}
