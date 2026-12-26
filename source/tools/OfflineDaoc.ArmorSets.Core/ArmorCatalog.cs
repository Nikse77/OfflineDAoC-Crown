using System.IO;
using System.Text.RegularExpressions;

namespace OfflineDaoc.ArmorSets;

/// <summary>One texture of a Catacombs armor: the objects.csv column of its part (66 male body .. 71 boots), its file and the stock layout.</summary>
public sealed record ArmorTexture(int Column, string Texture, string StockTexture);

/// <summary>One item of a set: its objects.csv id and its slot word (Breast, Legs, Arms, Gloves, Boots).</summary>
public sealed record ArmorPiece(int ObjectId, string Slot);

/// <summary>An armor set of the owner: its pieces and its six Catacombs textures.</summary>
public sealed record ArmorSet(string Name, string Material, IReadOnlyList<ArmorPiece> Pieces, IReadOnlyList<ArmorTexture> Textures);

/// <summary>A stock material a new set is copied from: five stock objects (Breast, Legs, Arms, Gloves, Boots).</summary>
public sealed record ArmorMaterial(string Name, IReadOnlyList<ArmorPiece> Sources);

/// <summary>What a new set adds: its pieces, the texture of each column with its stock layout, and the rows of the list.</summary>
public sealed record NewSetPlan(string Name, ArmorMaterial Material, IReadOnlyList<ArmorPiece> Pieces, IReadOnlyList<ArmorTexture> Textures,
    IReadOnlyList<SetRow> Rows);

/// <summary>
/// Owner 2026-12-12: the owner's Catacombs armor sets. A set is five things shaped as five stock objects, which wear the owner's
/// pictures in place of those of the Catacombs skin columns (66-71). Since 2026-12-26 they are rows of <see cref="SetList"/>.
/// The stock sets and the crowns are never touched.
/// </summary>
public static class ArmorCatalog
{
    /// <summary>The archives (mskin097.mpk, pskin097.mpk) that held the owner's textures until 2026-12-26: never a stock layout.</summary>
    public const int OwnerArchive = 97;

    /// <summary>objects.csv: 66 Body, 67 Fem body, 68 Arms, 69 Gloves, 70 Legs, 71 Boots (the CataSkin columns).</summary>
    public static readonly int[] CataColumns = [66, 67, 68, 69, 70, 71];

    /// <summary>How the list calls the part of each column.</summary>
    private static readonly string[] Parts = ["man", "woman", "arms", "gloves", "legs", "boots"];

    public static string ColumnName(int column) => column switch
    {
        66 => "Body (male)",
        67 => "Body (female)",
        68 => "Arms",
        69 => "Gloves",
        70 => "Legs",
        71 => "Boots",
        _ => $"Column {column}",
    };

    private static ArmorMaterial Material(string name, params int[] ids) =>
        new(name, ids.Zip(new[] { "Breast", "Legs", "Arms", "Gloves", "Boots" }, (id, slot) => new ArmorPiece(id, slot)).ToArray());

    /// <summary>The stock sets the owner's sets were copied from (build_crown_royal.py), one per material.</summary>
    public static readonly IReadOnlyList<ArmorMaterial> Materials =
    [
        Material("Plate", 46, 47, 48, 49, 50),
        Material("Chain", 41, 42, 43, 44, 45),
        Material("Leather", 36, 37, 38, 39, 40),
        Material("Studded", 51, 52, 53, 80, 54),
        Material("Reinforced", 383, 384, 385, 386, 387),
        Material("Scale", 388, 389, 390, 391, 392),
        Material("Cloth", 139, 140, 141, 142, 143),
    ];

    /// <summary>The texture file (lower case, no .dds) a pskins id leads to, and its archive.</summary>
    private static (string Texture, int Archive)? Follow(GameData data, string pskinField)
    {
        if (!int.TryParse(pskinField, out int pskinId) || pskinId == 0 || !data.PSkins.Rows.TryGetValue(pskinId, out string[]? pskin))
            return null;
        // A Catacombs pskins row has no archive of its own (columns 3-5 are 0); column 6 is the mskins id.
        if (pskin.Length < 7 || pskin[3] != "0" || pskin[4] != "0" || pskin[5] != "0" || !int.TryParse(pskin[6], out int mskinId) ||
            !data.MSkins.Rows.TryGetValue(mskinId, out string[]? mskin) || mskin.Length < 5 || !int.TryParse(mskin[4], out int archive))
            return null;
        return (TextureName(mskin[2]), archive);
    }

    public static string TextureName(string file) =>
        (file.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file).ToLowerInvariant();

    /// <summary>The stock textures of a material, by column, with their mskins archive (where the template comes from).</summary>
    public static IReadOnlyList<(int Column, string Texture, int Archive)> StockTextures(GameData data, ArmorMaterial material)
    {
        var result = new List<(int, string, int)>();
        foreach (ArmorPiece source in material.Sources)
        {
            string[] row = data.Objects.Rows[source.ObjectId];
            foreach (int column in CataColumns)
                if (column < row.Length && Follow(data, row[column]) is { } texture)
                    result.Add((column, texture.Texture, texture.Archive));
        }
        return result.OrderBy(t => t.Item1).ToArray();
    }

    /// <summary>The owner's sets: the rows of the list that are no helms, grouped by their name without the last word (the slot).</summary>
    public static IReadOnlyList<ArmorSet> OwnerSets(SetList list) =>
        list.Rows.Where(row => row.Helm == null).GroupBy(row => SplitName(row.Name).Set).Select(group =>
        {
            var textures = group.SelectMany(row => row.Pictures)
                .Select(p => new ArmorTexture(CataColumns[Array.IndexOf(Parts, p.Part) is >= 0 and var at ? at : throw new InvalidDataException($"{group.Key}: unknown part {p.Part}.")],
                    p.Picture, StockOf(p.Picture))).OrderBy(t => t.Column).ToArray();
            string material = Materials.FirstOrDefault(m => group.All(row => m.Sources.Any(source => source.ObjectId == row.Like)))?.Name ?? "Mixed";
            return new ArmorSet(group.Key, material, group.Select(row => new ArmorPiece(row.Model, SplitName(row.Name).Slot)).ToArray(), textures);
        }).ToArray();

    private static (string Set, string Slot) SplitName(string name)
    {
        int space = name.LastIndexOf(' ');
        return space > 0 ? (name[..space], name[(space + 1)..]) : (name, "");
    }

    /// <summary>"cata_royal_pltbody01_03_m" gives "pltbody01_03_m": the owner's texture names are cata_&lt;look&gt;_&lt;stock texture&gt;.</summary>
    public static string StockOf(string texture)
    {
        string[] parts = texture.Split('_', 3);
        return parts.Length == 3 && parts[0] == "cata" ? parts[2] : texture;
    }

    /// <summary>A set name: 3 to 40 characters, letters, digits, spaces, apostrophes and dashes, starting with a letter.</summary>
    public static bool IsValidName(string name) =>
        name.Length is >= 3 and <= 40 && Regex.IsMatch(name, @"^[A-Za-z][A-Za-z0-9 '\-]*[A-Za-z0-9]$") && !name.Contains("  ");

    /// <summary>The look word of a new set's texture names: its letters and digits, lower case ("Royal Dragon" gives "royaldragon").</summary>
    public static string Look(string name) => new(name.ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());

    /// <summary>
    /// Plans a new set: things shaped as the material's five stock objects, named "&lt;name&gt; &lt;slot&gt;", with the first free model
    /// numbers. Refuses a bad or used name and a look whose textures already exist.
    /// </summary>
    public static NewSetPlan PlanNewSet(GameData data, SetList list, string name, ArmorMaterial material)
    {
        name = name.Trim();
        if (!IsValidName(name))
            throw new ArgumentException("The set name must be 3 to 40 letters, digits, spaces, apostrophes or dashes, starting with a letter.");
        var names = list.NamesInUse(data, new HashSet<int>());
        if (material.Sources.Any(source => names.Contains($"{name} {source.Slot}")) ||
            OwnerSets(list).Any(set => string.Equals(set.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"A set or item named \"{name}\" already exists.");
        string prefix = $"cata_{Look(name)}_";
        if (list.Rows.SelectMany(row => row.Pictures).Any(p => p.Picture.StartsWith(prefix, StringComparison.Ordinal)))
            throw new ArgumentException($"Textures named {prefix}... already exist; choose another name.");

        int next = list.NextModel(data);
        var rows = new List<SetRow>();
        var textures = new List<ArmorTexture>();
        foreach (ArmorPiece source in material.Sources)
        {
            string[] stockRow = data.Objects.Rows[source.ObjectId];
            var own = CataColumns.Where(column => column < stockRow.Length)
                .Select(column => (Column: column, Stock: Follow(data, stockRow[column])?.Texture)).Where(t => t.Stock != null)
                .Select(t => new ArmorTexture(t.Column, $"{prefix}{t.Stock}", t.Stock!)).ToArray();
            textures.AddRange(own);
            rows.Add(new SetRow(next + rows.Count, source.ObjectId, $"{name} {source.Slot}",
                own.Select(t => (Parts[t.Column - CataColumns[0]], t.Texture)).ToArray()));
        }
        textures.Sort((a, b) => a.Column.CompareTo(b.Column));
        if (!textures.Select(t => t.Column).SequenceEqual(CataColumns))
            throw new InvalidDataException($"{material.Name} does not cover the six Catacombs columns once each.");
        return new NewSetPlan(name, material, rows.Zip(material.Sources, (row, source) => new ArmorPiece(row.Model, source.Slot)).ToArray(), textures, rows);
    }

    /// <summary>
    /// Owner 2026-12-12: the list with one of the owner's sets renamed: its things become "&lt;new name&gt; &lt;slot&gt;". Model numbers and
    /// textures do not change (the textures keep the old look word). Refuses a set that is not the owner's, a bad name, and a name
    /// another set or item already has.
    /// </summary>
    public static SetList Rename(GameData data, SetList list, ArmorSet set, string newName)
    {
        newName = newName.Trim();
        ArmorSet owned = OwnerSets(list).SingleOrDefault(s => s.Name == set.Name && s.Pieces.SequenceEqual(set.Pieces))
            ?? throw new ArgumentException($"{set.Name} is not one of your sets.");
        if (!IsValidName(newName))
            throw new ArgumentException("The set name must be 3 to 40 letters, digits, spaces, apostrophes or dashes, starting with a letter.");
        if (newName == owned.Name) throw new ArgumentException("The new name is the same as the old one.");
        var others = list.NamesInUse(data, owned.Pieces.Select(p => p.ObjectId).ToHashSet());
        if (owned.Pieces.Any(piece => others.Contains($"{newName} {piece.Slot}")) ||
            OwnerSets(list).Any(s => s.Name != owned.Name && string.Equals(s.Name, newName, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"A set or item named \"{newName}\" already exists.");
        return list.Renamed(owned.Pieces.ToDictionary(p => p.ObjectId, p => $"{newName} {p.Slot}".TrimEnd()));
    }
}
