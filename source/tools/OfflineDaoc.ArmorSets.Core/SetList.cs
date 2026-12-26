using System.IO;
using System.Text;

namespace OfflineDaoc.ArmorSets;

/// <summary>
/// One thing of the owner: its model number, the stock thing it is shaped as, its name, and the pictures it wears in place of the
/// stock ones, by part of the body ("man", "woman", "arms", "gloves", "legs", "boots" or "helm").
/// </summary>
public sealed record SetRow(int Model, int Like, string Name, IReadOnlyList<(string Part, string Picture)> Pictures)
{
    public const string HelmPart = "helm";

    /// <summary>The picture of a helm, null for a piece of armor.</summary>
    public string? Helm => Pictures.Count == 1 && Pictures[0].Part == HelmPart ? Pictures[0].Picture : null;
}

/// <summary>
/// Owner 2026-12-26: the owner's sets and helms belong to the new client alone. They are the list crown-client\sets\sets.csv
/// ("model;like;name;part=picture part=picture") with one DDS for each picture beside it; the new client reads the folder when it
/// starts (repo-client, client/sets.h). A list is never changed: every change gives a new one.
/// </summary>
public sealed class SetList
{
    public const string FileName = "sets.csv";
    private const string Header = "model;like;name;pictures";

    public SetList(IEnumerable<SetRow> rows)
    {
        Rows = rows.OrderBy(row => row.Model).ToArray();
        if (Rows.Select(row => row.Model).Distinct().Count() != Rows.Count) throw new InvalidDataException($"{FileName}: a model is listed twice.");
    }

    public IReadOnlyList<SetRow> Rows { get; }

    public int MaxModel => Rows.Count == 0 ? 0 : Rows[^1].Model;

    public static SetList Read(byte[] bytes)
    {
        var rows = new List<SetRow>();
        foreach (string line in Encoding.ASCII.GetString(bytes).Split('\n').Select(line => line.TrimEnd('\r')).Skip(1).Where(line => line.Length > 0))
        {
            string[] fields = line.Split(';');
            if (fields.Length != 4 || !int.TryParse(fields[0], out int model) || !int.TryParse(fields[1], out int like))
                throw new InvalidDataException($"{FileName}: cannot read the line \"{line}\".");
            var pictures = fields[3].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(pair => pair.Split('=')).ToArray();
            if (pictures.Length == 0 || pictures.Any(pair => pair.Length != 2))
                throw new InvalidDataException($"{FileName}: cannot read the pictures of {model}.");
            rows.Add(new SetRow(model, like, fields[2], pictures.Select(pair => (pair[0], pair[1])).ToArray()));
        }
        return new SetList(rows);
    }

    public byte[] Write()
    {
        var text = new StringBuilder(Header).Append('\n');
        foreach (SetRow row in Rows)
        {
            if (row.Name.Contains(';') || row.Name.Any(c => c is < ' ' or > '~')) throw new ArgumentException($"{FileName}: the name \"{row.Name}\" cannot be written.");
            text.Append($"{row.Model};{row.Like};{row.Name};{string.Join(' ', row.Pictures.Select(p => $"{p.Part}={p.Picture}"))}\n");
        }
        return Encoding.ASCII.GetBytes(text.ToString());
    }

    public SetList With(IEnumerable<SetRow> added) => new(Rows.Concat(added));

    /// <summary>The list with new names for the given models.</summary>
    public SetList Renamed(IReadOnlyDictionary<int, string> names) =>
        new(Rows.Select(row => names.TryGetValue(row.Model, out string? name) ? row with { Name = name } : row));

    /// <summary>
    /// Every item name in use, case ignored, but those of the given models. The stock table still has the owner's things of before
    /// 2026-12-26 with the names they had then: the list says how they are called now.
    /// </summary>
    public HashSet<string> NamesInUse(GameData data, IReadOnlySet<int> except)
    {
        var models = Rows.Select(row => row.Model).ToHashSet();
        return data.Objects.Rows.Where(pair => !models.Contains(pair.Key) && pair.Value.Length > 1).Select(pair => pair.Value[1])
            .Concat(Rows.Where(row => !except.Contains(row.Model)).Select(row => row.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The first model number that is free, in the game's table and in the list.</summary>
    public int NextModel(GameData data) => Math.Max(data.Objects.MaxId, MaxModel) + 1;
}
