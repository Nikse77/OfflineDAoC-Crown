using System.IO;

namespace OfflineDaoc.ArmorSets;

/// <summary>
/// A helm texture layout: every stock helm model (shape) that wears one of its textures, so one painting fits them all. The template
/// is the stock texture the owner paints over.
/// </summary>
public sealed record HelmLayout(string Name, string Template);

/// <summary>A helm shape: its twelve Catacombs models (one per race) and the stock helm it is copied from (the lowest id).</summary>
public sealed record HelmShape(int StockObjectId, string Name, string Models);

/// <summary>One item of a helm look: its objects.csv id, its name and its shape's models.</summary>
public sealed record HelmPiece(int ObjectId, string Name, string Models);

/// <summary>A helm look of the owner: one texture worn by one item per shape.</summary>
public sealed record HelmLook(string Name, string Texture, HelmLayout? Layout, IReadOnlyList<HelmPiece> Pieces);

/// <summary>What a new helm look or new shapes add: the items and their rows of the list.</summary>
public sealed record HelmPlan(string Name, string Texture, HelmLayout Layout, IReadOnlyList<HelmPiece> Pieces, IReadOnlyList<SetRow> Rows);

/// <summary>
/// Owner 2026-12-13: the owner's helm looks. A stock helm has its texture in objects.csv column 12 (Helm) and its twelve Catacombs
/// models in columns 79-90. A look is one picture "helm_&lt;look&gt;" worn by things shaped as stock helms, one per shape the owner
/// picks; since 2026-12-26 they are rows of <see cref="SetList"/>. Helms sharing one model also share their texture layout, so the
/// shapes of a layout are the models linked, through the textures they wear, to its template. The stock helms, the crowns and the
/// armor sets are never changed.
/// </summary>
public static class HelmCatalog
{
    public const int HelmColumn = 12;
    public const int FirstModelColumn = 79;
    public const int ModelColumns = 12;
    public const int CataTextureColumn = 91;
    public const string TexturePrefix = "helm_";

    /// <summary>
    /// The layouts offered: the classic helms of the three realms (15 shapes) and the ToA Oceanus helms (9 shapes); owner
    /// 2026-12-14: also every other stock headgear family of the client (winged helm, crowns, tiaras, masks, hats).
    /// </summary>
    public static readonly IReadOnlyList<HelmLayout> Layouts =
    [
        new("Classic", "b_plt1_helm1"),
        new("ToA", "toa_o_plt1_helm1"),
        new("ToA Winged Helm", "toa_afct_wingedhelm"),
        new("ToA Crown", "toa_afct_crownofzahur"),
        new("Tiara Albion", "b_hat06"),
        new("Tiara Midgard", "n_hat06"),
        new("Tiara Hibernia", "h_hat06"),
        new("Mask Skull", "mask_skull01"),
        new("Mask Plague", "mask_plague01"),
        new("Mask Feline", "mask_feline01"),
        new("Mask Satyr", "mask_satyr"),
        new("Mask Golden Eye", "mask_golden01"),
        new("Mask Horned", "mask_horned01"),
        new("Mask Slitted", "mask-slitted01"),
        new("Mask Devour", "mask_devour"),
        new("Mask Death", "mask_death01"),
        new("Yule Hat", "yule_hat01"),
        new("Gandalf Hat Albion", "b_hat01"),
        new("Gandalf Hat Midgard", "n_hat01"),
        new("Gandalf Hat Hibernia", "h_hat01"),
        new("Robin Hood Hat Albion", "b_hat03"),
        new("Robin Hood Hat Hibernia", "h_hat03"),
        new("Fur Cap", "n_hat03"),
        new("Tarboosh", "b_hat04"),
        new("Leaf Hat", "h_hat04"),
        new("Wing Hat", "n_hat04"),
        new("Jester Hat", "b_hat05"),
        new("Stag Helm", "h_hat05"),
        new("Wolf Helm", "n_hat05"),
    ];

    /// <summary>A texture file without its .tga or .dds, lower case (pskins names helm textures .tga; the archives hold .dds).</summary>
    public static string TextureName(string file)
    {
        string name = file.ToLowerInvariant();
        return name.EndsWith(".tga", StringComparison.Ordinal) || name.EndsWith(".dds", StringComparison.Ordinal) ? name[..^4] : name;
    }

    private static string Models(string[] row) => string.Join('/', row.Skip(FirstModelColumn).Take(ModelColumns));

    private static bool IsHelm(string[] row) =>
        row.Length > CataTextureColumn && row[HelmColumn] is not ("" or "0") && row[FirstModelColumn] is not ("" or "0");

    private static string[]? PSkin(GameData data, string field) =>
        int.TryParse(field, out int id) && data.PSkins.Rows.TryGetValue(id, out string[]? row) && row.Length > 4 ? row : null;

    private static bool IsOwnerTexture(string[]? pskin) =>
        pskin != null && pskin[4] == ArmorCatalog.OwnerArchive.ToString() && TextureName(pskin[2]).StartsWith(TexturePrefix, StringComparison.Ordinal);

    /// <summary>The shapes of a layout, by the id of their stock helm. The owner's helms are not shapes.</summary>
    public static IReadOnlyList<HelmShape> Shapes(GameData data, HelmLayout layout)
    {
        var stock = data.Objects.Rows.Where(pair => IsHelm(pair.Value) && PSkin(data, pair.Value[HelmColumn]) is { } pskin && !IsOwnerTexture(pskin))
            .OrderBy(pair => pair.Key).ToArray();
        var parent = new Dictionary<string, string>();
        string Find(string node)
        {
            if (!parent.TryGetValue(node, out string? up)) return parent[node] = node;
            return up == node ? node : parent[node] = Find(up);
        }
        foreach (var (_, row) in stock)
            parent[Find("M:" + Models(row))] = Find("T:" + TextureName(PSkin(data, row[HelmColumn])![2]));
        string root = Find("T:" + layout.Template);
        return stock.Where(pair => Find("M:" + Models(pair.Value)) == root)
            .GroupBy(pair => Models(pair.Value))
            .Select(group => new HelmShape(group.First().Key, group.First().Value[1], group.Key))
            .OrderBy(shape => shape.StockObjectId).ToArray();
    }

    /// <summary>
    /// Owner 2026-12-13: the stock textures of a layout (one per material: every texture a stock helm of its shapes wears), with the
    /// archives their pskins rows name. They share the layout's size and template (checked by the tests on the real client).
    /// </summary>
    public static IReadOnlyList<(string Texture, IReadOnlyList<int> Archives)> StockTextures(GameData data, HelmLayout layout)
    {
        var models = Shapes(data, layout).Select(shape => shape.Models).ToHashSet();
        return data.Objects.Rows.Values.Where(row => IsHelm(row) && models.Contains(Models(row)))
            .Select(row => PSkin(data, row[HelmColumn])).Where(pskin => pskin != null && !IsOwnerTexture(pskin))
            .GroupBy(pskin => TextureName(pskin![2]))
            .Select(group => (group.Key, (IReadOnlyList<int>)group.Select(p => int.TryParse(p![4], out int n) ? n : -1)
                .Where(n => n >= 0 && n != ArmorCatalog.OwnerArchive).Distinct().ToArray()))
            .Where(t => t.Item2.Count > 0).OrderBy(t => t.Key, StringComparer.Ordinal).ToArray();
    }

    private static readonly Dictionary<string, string> ClassicMaterials = new()
    {
        ["b_chn"] = "chain", ["b_cth"] = "cloth", ["b_lea"] = "padded-leather", ["b_plt"] = "plate", ["b_std"] = "studded",
        ["g1_"] = "guard", ["h_ren"] = "reinforced", ["h_scl"] = "scale", ["n_helm"] = "norse",
    };

    private static readonly Dictionary<string, string> ToaStyles = new() { ["a"] = "atlantis", ["o"] = "oceanus", ["s"] = "stygia", ["v"] = "volcanus" };

    private static readonly Dictionary<string, string> ToaMaterials = new()
    {
        ["chn"] = "chain", ["cth"] = "cloth", ["lea"] = "leather", ["plt"] = "plate", ["scl"] = "scale", ["std"] = "studded",
    };

    /// <summary>The template file name of a stock texture: "classic-plate-b_plt1_helm1.png", "toa-oceanus-chain-toa_o_chn1_helm1.png".</summary>
    public static string TemplateFileName(HelmLayout layout, string texture)
    {
        string label = "";
        string[] parts = texture.Split('_');
        if (parts.Length >= 3 && parts[0] == "toa" && ToaStyles.TryGetValue(parts[1], out string? style))
            label = ToaMaterials.TryGetValue(new string(parts[2].TakeWhile(char.IsLetter).ToArray()), out string? material) ? $"{style}-{material}" : style;
        else if (ClassicMaterials.FirstOrDefault(pair => texture.StartsWith(pair.Key, StringComparison.Ordinal)) is { Key: not null } classic)
            label = classic.Value;
        return $"{layout.Name.ToLowerInvariant().Replace(' ', '-')}-{(label.Length > 0 ? label + "-" : "")}{texture}.png";
    }

    /// <summary>The owner's helm looks: the rows of the list that wear one helm picture.</summary>
    public static IReadOnlyList<HelmLook> OwnerHelms(GameData data, SetList list) =>
        list.Rows.Where(row => row.Helm != null).GroupBy(row => row.Helm!).Select(group =>
        {
            var pieces = group.Select(row => new HelmPiece(row.Model, row.Name,
                data.Objects.Rows.TryGetValue(row.Like, out string[]? stock) ? Models(stock) : "")).ToArray();
            string first = pieces[0].Name;
            int at = first.IndexOf(PieceWord, StringComparison.Ordinal);
            HelmLayout? layout = Layouts.FirstOrDefault(l => Shapes(data, l).Any(shape => pieces.Any(piece => piece.Models == shape.Models)));
            return new HelmLook(at > 0 ? first[..at] : first, group.Key, layout, pieces);
        }).ToArray();

    private const string PieceWord = " Helm - ";

    /// <summary>The item name of a look's shape: "&lt;look&gt; Helm - &lt;stock helm name&gt;".</summary>
    public static string PieceName(string look, HelmShape shape) => $"{look}{PieceWord}{shape.Name}";

    /// <summary>
    /// Plans a new helm look: the picture helm_&lt;look&gt; and one thing for each chosen shape. Refuses a bad or used name, a used
    /// texture name, no shape, and a shape of another layout.
    /// </summary>
    public static HelmPlan PlanNewLook(GameData data, SetList list, string name, HelmLayout layout, IReadOnlyList<HelmShape> shapes)
    {
        name = name.Trim();
        if (!ArmorCatalog.IsValidName(name))
            throw new ArgumentException("The look name must be 3 to 40 letters, digits, spaces, apostrophes or dashes, starting with a letter.");
        if (OwnerHelms(data, list).Any(look => string.Equals(look.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"A helm look named \"{name}\" already exists.");
        string texture = TexturePrefix + ArmorCatalog.Look(name);
        if (list.Rows.Any(row => row.Helm == texture))
            throw new ArgumentException($"The texture {texture}.dds already exists; choose another name.");
        return Plan(data, list, name, texture, layout, shapes, new HashSet<string>());
    }

    /// <summary>Plans more shapes for one of the owner's looks: things shaped as their stock helms, with the look's picture.</summary>
    public static HelmPlan PlanAddShapes(GameData data, SetList list, HelmLook look, IReadOnlyList<HelmShape> shapes)
    {
        HelmLook owned = Owned(data, list, look);
        HelmLayout layout = owned.Layout ?? throw new InvalidDataException($"{owned.Name} has no known layout.");
        return Plan(data, list, owned.Name, owned.Texture, layout, shapes, owned.Pieces.Select(p => p.Models).ToHashSet());
    }

    private static HelmPlan Plan(GameData data, SetList list, string name, string texture, HelmLayout layout, IReadOnlyList<HelmShape> shapes,
        IReadOnlySet<string> existing)
    {
        if (shapes.Count == 0) throw new ArgumentException("Choose at least one shape.");
        var allowed = Shapes(data, layout).Select(shape => shape.Models).ToHashSet();
        var names = list.NamesInUse(data, new HashSet<int>());
        int next = list.NextModel(data);
        var pieces = new List<HelmPiece>();
        var rows = new List<SetRow>();
        foreach (HelmShape shape in shapes.DistinctBy(s => s.Models).OrderBy(s => s.StockObjectId))
        {
            if (!allowed.Contains(shape.Models)) throw new ArgumentException($"{shape.Name} is not a {layout.Name} shape.");
            if (existing.Contains(shape.Models)) throw new ArgumentException($"{name} already has the shape {shape.Name}.");
            string pieceName = PieceName(name, shape);
            if (names.Contains(pieceName)) throw new ArgumentException($"An item named \"{pieceName}\" already exists.");
            rows.Add(new SetRow(next, shape.StockObjectId, pieceName, [(SetRow.HelmPart, texture)]));
            pieces.Add(new HelmPiece(next, pieceName, shape.Models));
            next++;
        }
        return new HelmPlan(name, texture, layout, pieces, rows);
    }

    private static HelmLook Owned(GameData data, SetList list, HelmLook look) =>
        OwnerHelms(data, list).SingleOrDefault(l => l.Texture == look.Texture && l.Name == look.Name)
        ?? throw new ArgumentException($"{look.Name} is not one of your helm looks.");

    /// <summary>
    /// The list with one of the owner's helm looks renamed: its things become "&lt;new&gt; Helm - &lt;shape&gt;". Model numbers and the
    /// texture name do not change. Refuses a bad name, the same name and a name another look or item has.
    /// </summary>
    public static SetList Rename(GameData data, SetList list, HelmLook look, string newName)
    {
        newName = newName.Trim();
        HelmLook owned = Owned(data, list, look);
        if (!ArmorCatalog.IsValidName(newName))
            throw new ArgumentException("The look name must be 3 to 40 letters, digits, spaces, apostrophes or dashes, starting with a letter.");
        if (newName == owned.Name) throw new ArgumentException("The new name is the same as the old one.");
        if (OwnerHelms(data, list).Any(l => l.Texture != owned.Texture && string.Equals(l.Name, newName, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"A helm look named \"{newName}\" already exists.");
        var others = list.NamesInUse(data, owned.Pieces.Select(p => p.ObjectId).ToHashSet());
        var names = owned.Pieces.ToDictionary(p => p.ObjectId, p => p.Name.StartsWith(owned.Name + PieceWord, StringComparison.Ordinal)
            ? newName + p.Name[owned.Name.Length..] : $"{newName}{PieceWord}{p.ObjectId}");
        if (names.Values.FirstOrDefault(others.Contains) is { } used) throw new ArgumentException($"An item named \"{used}\" already exists.");
        return list.Renamed(names);
    }
}
