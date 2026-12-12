using System.IO;
using System.Text.RegularExpressions;

namespace OfflineDaoc.ArmorSets;

/// <summary>One texture of a Catacombs armor: the objects.csv column that names it (66 male body .. 71 boots) and its file.</summary>
public sealed record ArmorTexture(int Column, string Texture, string StockTexture, int PSkinId, int MSkinId);

/// <summary>One item of a set: its objects.csv id and its slot word (Breast, Legs, Arms, Gloves, Boots).</summary>
public sealed record ArmorPiece(int ObjectId, string Slot);

/// <summary>An armor set of the owner: its pieces and its six Catacombs textures in mskin097.mpk.</summary>
public sealed record ArmorSet(string Name, string Material, IReadOnlyList<ArmorPiece> Pieces, IReadOnlyList<ArmorTexture> Textures);

/// <summary>A stock material a new set is copied from: five stock objects (Breast, Legs, Arms, Gloves, Boots).</summary>
public sealed record ArmorMaterial(string Name, IReadOnlyList<ArmorPiece> Sources);

/// <summary>What a new set adds: the rows of the three tables and the texture of each column, with its stock layout.</summary>
public sealed record NewSetPlan(string Name, ArmorMaterial Material, IReadOnlyList<ArmorPiece> Pieces, IReadOnlyList<ArmorTexture> Textures,
    IReadOnlyList<string[]> ObjectRows, IReadOnlyList<string[]> PSkinRows, IReadOnlyList<string[]> MSkinRows);

/// <summary>
/// Owner 2026-12-12: the owner's Catacombs armor sets. A set is a copy of five stock objects whose Catacombs skin columns (66-71)
/// point to new pskins rows, whose material is a new mskins row in the owner's archive figures/Mskins/mskin097.mpk. The classic
/// columns stay stock: only Catacombs figure models are handled. The stock sets and the crowns are never touched.
/// </summary>
public static class ArmorCatalog
{
    /// <summary>The owner's texture archive: figures/Mskins/mskin097.mpk.</summary>
    public const int OwnerArchive = 97;

    /// <summary>objects.csv: 66 Body, 67 Fem body, 68 Arms, 69 Gloves, 70 Legs, 71 Boots (the CataSkin columns).</summary>
    public static readonly int[] CataColumns = [66, 67, 68, 69, 70, 71];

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

    /// <summary>The texture file (lower case, no .dds) a pskins id leads to, and the mskins row: (texture, mskins id, archive).</summary>
    private static (string Texture, int MSkinId, int Archive)? Follow(GameData data, string pskinField)
    {
        if (!int.TryParse(pskinField, out int pskinId) || pskinId == 0 || !data.PSkins.Rows.TryGetValue(pskinId, out string[]? pskin))
            return null;
        // A Catacombs pskins row has no archive of its own (columns 3-5 are 0); column 6 is the mskins id.
        if (pskin.Length < 7 || pskin[3] != "0" || pskin[4] != "0" || pskin[5] != "0" || !int.TryParse(pskin[6], out int mskinId) ||
            !data.MSkins.Rows.TryGetValue(mskinId, out string[]? mskin) || mskin.Length < 5 || !int.TryParse(mskin[4], out int archive))
            return null;
        return (TextureName(mskin[2]), mskinId, archive);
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

    /// <summary>
    /// The owner's sets: every object with a Catacombs column on a texture in the owner's archive, grouped by its name without the
    /// last word (the slot). The crowns have no such column and are never listed.
    /// </summary>
    public static IReadOnlyList<ArmorSet> OwnerSets(GameData data)
    {
        var stock = Materials.ToDictionary(m => m.Name, m => StockTextures(data, m).Select(t => t.Texture).ToHashSet());
        var groups = new Dictionary<string, (List<ArmorPiece> Pieces, List<ArmorTexture> Textures)>(StringComparer.Ordinal);
        foreach (var (id, row) in data.Objects.Rows.OrderBy(pair => pair.Key))
        {
            var textures = new List<ArmorTexture>();
            foreach (int column in CataColumns)
                if (column < row.Length && Follow(data, row[column]) is { Archive: OwnerArchive } texture)
                    textures.Add(new ArmorTexture(column, texture.Texture, StockOf(texture.Texture), int.Parse(row[column]), texture.MSkinId));
            if (textures.Count == 0) continue;
            string name = row[1];
            int space = name.LastIndexOf(' ');
            string setName = space > 0 ? name[..space] : name;
            string slot = space > 0 ? name[(space + 1)..] : "";
            if (!groups.TryGetValue(setName, out var group)) groups[setName] = group = ([], []);
            group.Pieces.Add(new ArmorPiece(id, slot));
            group.Textures.AddRange(textures);
        }
        return groups.Select(pair =>
        {
            var textures = pair.Value.Textures.OrderBy(t => t.Column).ToArray();
            string material = stock.FirstOrDefault(m => textures.All(t => m.Value.Contains(t.StockTexture))).Key ?? "Mixed";
            return new ArmorSet(pair.Key, material, pair.Value.Pieces, textures);
        }).ToArray();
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
    /// Plans a new set: copies of the material's five stock objects named "&lt;name&gt; &lt;slot&gt;", with new pskins and mskins rows for
    /// the six Catacombs columns (ids after the last ones, in column order, as build_crown_royal.py gave them). Refuses a bad or
    /// used name and a look whose textures already exist.
    /// </summary>
    public static NewSetPlan PlanNewSet(GameData data, string name, ArmorMaterial material)
    {
        name = name.Trim();
        if (!IsValidName(name))
            throw new ArgumentException("The set name must be 3 to 40 letters, digits, spaces, apostrophes or dashes, starting with a letter.");
        var names = data.Objects.Rows.Values.Select(row => row.Length > 1 ? row[1] : "").ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (material.Sources.Any(source => names.Contains($"{name} {source.Slot}")) ||
            OwnerSets(data).Any(set => string.Equals(set.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"A set or item named \"{name}\" already exists.");
        string look = Look(name);
        string prefix = $"cata_{look}_";
        if (data.MSkins.Rows.Values.Any(row => row.Length > 2 && TextureName(row[2]).StartsWith(prefix, StringComparison.Ordinal)))
            throw new ArgumentException($"Textures named {prefix}... already exist; choose another name.");

        int firstObject = data.Objects.MaxId + 1, firstPSkin = data.PSkins.MaxId + 1, firstMSkin = data.MSkins.MaxId + 1;
        var objects = new List<string[]>();
        var pieces = new List<ArmorPiece>();
        var textures = new List<ArmorTexture>();
        for (int i = 0; i < material.Sources.Count; i++)
        {
            ArmorPiece source = material.Sources[i];
            string[] row = (string[])data.Objects.Rows[source.ObjectId].Clone();
            int id = firstObject + i;
            row[0] = id.ToString();
            row[1] = $"{name} {source.Slot}";
            foreach (int column in CataColumns)
            {
                if (column >= row.Length || Follow(data, row[column]) is not { } stock) continue;
                if (textures.Any(t => t.Column == column))
                    throw new InvalidDataException($"Two objects of {material.Name} use column {column}.");
                int offset = column - CataColumns[0];
                textures.Add(new ArmorTexture(column, $"{prefix}{stock.Texture}", stock.Texture, firstPSkin + offset, firstMSkin + offset));
                row[column] = (firstPSkin + offset).ToString();
            }
            objects.Add(row);
            pieces.Add(new ArmorPiece(id, source.Slot));
        }
        if (textures.Count != CataColumns.Length)
            throw new InvalidDataException($"{material.Name} does not cover the six Catacombs columns.");
        textures.Sort((a, b) => a.Column.CompareTo(b.Column));
        // Same shape as the stock rows: "4036,Cata Plate,pltBody01_03_m.dds,0,0,0,756,," and "756,<tex>,<tex>,0,18,4,".
        var pskins = textures.Select(t => new[] { t.PSkinId.ToString(), $"{name} Cata", $"{t.Texture}.dds", "0", "0", "0", t.MSkinId.ToString(), "", "" }).ToArray();
        var mskins = textures.Select(t => new[] { t.MSkinId.ToString(), $"{t.Texture}.dds", $"{t.Texture}.dds", "0", OwnerArchive.ToString(), "4", "" }).ToArray();
        return new NewSetPlan(name, material, pieces, textures, objects, pskins, mskins);
    }

    /// <summary>
    /// Owner 2026-12-12: renames one of the owner's sets in the tables: its objects become "&lt;new name&gt; &lt;slot&gt;" and its pskins rows
    /// named "&lt;old name&gt; Cata" become "&lt;new name&gt; Cata". Ids, columns and texture names do not change (the textures keep the
    /// old look word). Refuses a set that is not the owner's, a bad name, and a name another set or item already has.
    /// </summary>
    public static void Rename(GameData data, ArmorSet set, string newName)
    {
        newName = newName.Trim();
        ArmorSet owned = OwnerSets(data).SingleOrDefault(s => s.Name == set.Name && s.Pieces.Select(p => p.ObjectId).SequenceEqual(set.Pieces.Select(p => p.ObjectId)))
            ?? throw new ArgumentException($"{set.Name} is not one of your sets.");
        if (!IsValidName(newName))
            throw new ArgumentException("The set name must be 3 to 40 letters, digits, spaces, apostrophes or dashes, starting with a letter.");
        if (newName == owned.Name) throw new ArgumentException("The new name is the same as the old one.");
        var ownIds = owned.Pieces.Select(p => p.ObjectId).ToHashSet();
        var otherNames = data.Objects.Rows.Where(pair => !ownIds.Contains(pair.Key)).Select(pair => pair.Value.Length > 1 ? pair.Value[1] : "")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (owned.Pieces.Any(piece => otherNames.Contains($"{newName} {piece.Slot}")) ||
            OwnerSets(data).Any(s => s.Name != owned.Name && string.Equals(s.Name, newName, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"A set or item named \"{newName}\" already exists.");

        foreach (ArmorPiece piece in owned.Pieces)
        {
            string[] row = (string[])data.Objects.Rows[piece.ObjectId].Clone();
            row[1] = piece.Slot.Length > 0 ? $"{newName} {piece.Slot}" : newName;
            data.Objects.Replace(row);
        }
        foreach (int id in owned.Textures.Select(t => t.PSkinId).Distinct())
            if (data.PSkins.Rows.TryGetValue(id, out string[]? pskin) && pskin.Length > 1 && pskin[1] == $"{owned.Name} Cata")
            {
                string[] row = (string[])pskin.Clone();
                row[1] = $"{newName} Cata";
                data.PSkins.Replace(row);
            }
    }

    /// <summary>Adds a planned set's rows to the tables.</summary>
    public static void AddRows(GameData data, NewSetPlan plan)
    {
        foreach (string[] row in plan.ObjectRows) data.Objects.Add(row);
        foreach (string[] row in plan.PSkinRows) data.PSkins.Add(row);
        foreach (string[] row in plan.MSkinRows) data.MSkins.Add(row);
    }
}
