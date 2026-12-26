using System.IO;
using System.Security.Cryptography;
namespace OfflineDaoc.ArmorSets;

/// <summary>What a change writes into the folder of the sets (file name, new bytes), the textures among it, and the list as it is after it.</summary>
public sealed record ArmorChange(IReadOnlyList<(string FileName, byte[] Bytes)> Files, IReadOnlyList<string> Textures, SetList List);

/// <summary>
/// The owner's armor sets of one client folder (client-opendaoc). Owner 2026-12-26: they belong to the new client alone, in
/// crown-client\sets (<see cref="SetList"/>). The original client's folder app is only read, for the stock layouts, helms and
/// models. The workspace lists the owner's sets, gives the templates, and builds the files for a new set or an edited one. It
/// writes nothing itself: that is <see cref="ArmorInstaller"/>'s work.
/// </summary>
public sealed class ArmorWorkspace
{
    public const string GameDataPath = "gamedata.mpk";
    public const string MSkinsFolder = "figures/Mskins";
    public const string PSkinsFolder = "items/pskins";
    public const string SetsFolder = "crown-client/sets";

    private readonly string _app;
    private readonly string _sets;
    private readonly Dictionary<int, Mpk> _archives = [];
    // Owner 2026-12-12: what was read, to tell whether the files changed on disk since (ChangedOnDisk); null: the file was missing.
    private readonly Dictionary<string, byte[]?> _readHashes = [];

    public ArmorWorkspace(string client)
    {
        _app = Path.Combine(client, "app");
        _sets = Path.Combine(client, SetsFolder);
        Data = new GameData(Mpk.Read(File.ReadAllBytes(Path.Combine(_app, GameDataPath))));
        List = SetList.Read(ReadRemembered(SetList.FileName) ?? throw new FileNotFoundException($"{Path.Combine(_sets, SetList.FileName)} is missing."));
    }

    private byte[]? ReadRemembered(string fileName)
    {
        string path = Path.Combine(_sets, fileName);
        byte[]? bytes = File.Exists(path) ? File.ReadAllBytes(path) : null;
        _readHashes[fileName] = bytes == null ? null : SHA256.HashData(bytes);
        return bytes;
    }

    /// <summary>
    /// Owner 2026-12-12: the files of the sets folder this workspace read that are no longer on disk as they were read. A change
    /// built from an old read would undo what was installed since.
    /// </summary>
    public IReadOnlyList<string> ChangedOnDisk() => _readHashes.Where(read =>
    {
        string path = Path.Combine(_sets, read.Key);
        return File.Exists(path) ? read.Value == null || !SHA256.HashData(File.ReadAllBytes(path)).AsSpan().SequenceEqual(read.Value) : read.Value != null;
    }).Select(read => read.Key).OrderBy(name => name, StringComparer.Ordinal).ToArray();

    /// <summary>The original client's tables: the stock things.</summary>
    public GameData Data { get; }

    /// <summary>The owner's things.</summary>
    public SetList List { get; }

    public IReadOnlyList<ArmorSet> OwnerSets() => ArmorCatalog.OwnerSets(List);

    private Mpk Archive(int number)
    {
        if (!_archives.TryGetValue(number, out Mpk? archive))
            _archives[number] = archive = Mpk.Read(File.ReadAllBytes(Path.Combine(_app, MSkinsFolder, $"mskin{number:000}.mpk")));
        return archive;
    }

    /// <summary>The stock texture of a layout (e.g. "pltbody01_03_m") from its own stock archive.</summary>
    public byte[] StockTexture(string texture)
    {
        foreach (string[] row in Data.MSkins.Rows.Values)
            if (row.Length > 4 && ArmorCatalog.TextureName(row[2]) == texture && int.TryParse(row[4], out int archive) &&
                archive != ArmorCatalog.OwnerArchive && Archive(archive).Find(row[2]) is { } entry)
                return entry.Data;
        throw new FileNotFoundException($"Stock texture {texture} not found.");
    }

    /// <summary>The owner's current texture (e.g. "cata_royal_pltbody01_03_m", "helm_mage").</summary>
    public byte[] OwnerTexture(string texture) =>
        TryOwnerTexture(texture) ?? throw new FileNotFoundException($"{texture}.dds is not in the folder of the sets.");

    /// <summary>The owner's current texture, or null when it is missing (loading its picture puts it back).</summary>
    public byte[]? TryOwnerTexture(string texture) => ReadRemembered($"{texture}.dds");

    /// <summary>
    /// The template PNGs of a material or of one of the owner's sets: one per Catacombs column, named "&lt;texture&gt;.png" (what the
    /// upload expects), at the game's size. A new set gets the stock layouts, an owner's set its current textures.
    /// </summary>
    public IReadOnlyList<(string FileName, RgbImage Image)> Template(IReadOnlyList<ArmorTexture> textures, bool current) =>
        textures.Select(t => ($"{t.Texture}.png", Dds.DecodeTopLevel(current ? TryOwnerTexture(t.Texture) ?? StockTexture(t.StockTexture) : StockTexture(t.StockTexture)))).ToArray();

    /// <summary>The size the game uses for a texture: the stock layout's.</summary>
    public (int Width, int Height) GameSize(ArmorTexture texture)
    {
        byte[] stock = StockTexture(texture.StockTexture);
        return (Dds.Width(stock), Dds.Height(stock));
    }

    /// <summary>
    /// The files for a new set: its six textures and the list with its rows. Every texture of the set must be given; a painting of
    /// another size is resized to the game's.
    /// </summary>
    public ArmorChange BuildNewSet(NewSetPlan plan, IReadOnlyDictionary<string, RgbImage> paintings)
    {
        foreach (ArmorTexture texture in plan.Textures)
            if (!paintings.ContainsKey(texture.Texture))
                throw new ArgumentException($"Missing picture {texture.Texture}.png.");
        return Change(plan.Textures.Select(t => (t.Texture, paintings[t.Texture], GameSize(t))), List.With(plan.Rows));
    }

    /// <summary>
    /// The files for an edit of one of the owner's sets: the given textures (any of the set's six); the list does not change.
    /// Refuses a texture that is not the set's.
    /// </summary>
    public ArmorChange BuildEdit(ArmorSet set, IReadOnlyDictionary<string, RgbImage> paintings)
    {
        if (paintings.Count == 0) throw new ArgumentException("No picture given.");
        string? stranger = paintings.Keys.FirstOrDefault(name => set.Textures.All(t => t.Texture != name));
        if (stranger != null) throw new ArgumentException($"{stranger}.png is not a texture of {set.Name}.");
        return Change(set.Textures.Where(t => paintings.ContainsKey(t.Texture)).Select(t => (t.Texture, paintings[t.Texture], GameSize(t))), List);
    }

    /// <summary>Owner 2026-12-12: the files for a rename of one of the owner's sets: the list only (see ArmorCatalog.Rename).</summary>
    public ArmorChange BuildRename(ArmorSet set, string newName) => Change([], ArmorCatalog.Rename(Data, List, set, newName));

    /// <summary>The textures first, the list last: whoever reads in between never finds a thing without its pictures.</summary>
    private ArmorChange Change(IEnumerable<(string Texture, RgbImage Painting, (int Width, int Height) Size)> pictures, SetList list)
    {
        var files = pictures.Select(p => (FileName: $"{p.Texture}.dds", Bytes: Dds.EncodeDxt1(
            p.Painting.Width == p.Size.Width && p.Painting.Height == p.Size.Height ? p.Painting : p.Painting.Resize(p.Size.Width, p.Size.Height)))).ToList();
        string[] textures = files.Select(f => f.FileName[..^4]).ToArray();
        if (!ReferenceEquals(list, List)) files.Add((SetList.FileName, list.Write()));
        return new ArmorChange(files, textures, list);
    }

    // ----- helm looks (owner 2026-12-13)

    private readonly Dictionary<string, byte[]> _helmStock = [];

    public IReadOnlyList<HelmLook> OwnerHelms() => HelmCatalog.OwnerHelms(Data, List);

    public IReadOnlyList<HelmShape> HelmShapes(HelmLayout layout) => HelmCatalog.Shapes(Data, layout);

    /// <summary>The stock texture of a helm layout: the largest copy of its template in the stock item archives.</summary>
    public byte[] HelmTemplate(HelmLayout layout) => StockHelmTexture(layout.Template,
        Data.PSkins.Rows.Values.Where(row => row.Length > 4 && HelmCatalog.TextureName(row[2]) == layout.Template && int.TryParse(row[4], out _))
            .Select(row => int.Parse(row[4])).Where(n => n != ArmorCatalog.OwnerArchive).Distinct().ToArray())
        ?? throw new FileNotFoundException($"Stock helm texture {layout.Template} not found.");

    /// <summary>
    /// Owner 2026-12-13: every stock texture of a layout, one per material, as (template file name, DDS), for "Download template".
    /// Textures not found in their archives are left out.
    /// </summary>
    public IReadOnlyList<(string FileName, byte[] Dds)> HelmTemplates(HelmLayout layout) =>
        HelmCatalog.StockTextures(Data, layout)
            .Select(t => (HelmCatalog.TemplateFileName(layout, t.Texture), StockHelmTexture(t.Texture, t.Archives)))
            .Where(t => t.Item2 != null).Select(t => (t.Item1, t.Item2!)).ToArray();

    private readonly Dictionary<int, Mpk?> _stockItemArchives = [];

    /// <summary>The largest copy of a stock item texture in the given pskin archives, or null.</summary>
    private byte[]? StockHelmTexture(string texture, IReadOnlyList<int> archives)
    {
        if (_helmStock.TryGetValue(texture, out byte[]? cached)) return cached;
        byte[]? best = null;
        foreach (int number in archives)
        {
            if (!_stockItemArchives.TryGetValue(number, out Mpk? archive))
            {
                string path = Path.Combine(_app, PSkinsFolder, $"pskin{number:000}.mpk");
                _stockItemArchives[number] = archive = File.Exists(path) ? Mpk.Read(File.ReadAllBytes(path)) : null;
            }
            if (archive?.Find($"{texture}.dds") is { } entry && (best == null || entry.Data.Length > best.Length)) best = entry.Data;
        }
        if (best != null) _helmStock[texture] = best;
        return best;
    }

    public (int Width, int Height) HelmGameSize(HelmLayout layout)
    {
        byte[] stock = HelmTemplate(layout);
        return (Dds.Width(stock), Dds.Height(stock));
    }

    private IReadOnlyDictionary<int, string>? _nifNames;
    private Dictionary<string, string>? _itemFiles;

    /// <summary>
    /// Owner 2026-12-14: the preview of a shape, the meshes of its first Catacombs model (app\items\NAME.nif) as one mesh; null when
    /// the model file is missing or in a format the reader does not know (see HelmModels).
    /// </summary>
    public HelmMesh? HelmPreviewMesh(HelmShape shape)
    {
        _nifNames ??= HelmModels.NifNames(Data);
        string itemsFolder = Path.Combine(_app, "items");
        _itemFiles ??= Directory.Exists(itemsFolder)
            ? Directory.EnumerateFiles(itemsFolder, "*.nif").GroupBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!int.TryParse(shape.Models.Split('/')[0], out int model) || !_nifNames.TryGetValue(model, out string? nif)) return null;
        if (!_itemFiles.TryGetValue($"{nif}.nif", out string? path)) return null;
        return HelmModels.Merge(HelmModels.ReadMeshes(File.ReadAllBytes(path)));
    }

    /// <summary>The files for a new helm look: its texture and the list with its things.</summary>
    public ArmorChange BuildNewHelm(HelmPlan plan, RgbImage painting) =>
        Change([(plan.Texture, painting, HelmGameSize(plan.Layout))], List.With(plan.Rows));

    /// <summary>The files for a change to one of the owner's looks: new shapes (the list) and/or a new painting. At least one of the two.</summary>
    public ArmorChange BuildHelmEdit(HelmLook look, RgbImage? painting, IReadOnlyList<HelmShape> newShapes)
    {
        if (painting == null && newShapes.Count == 0) throw new ArgumentException("Nothing to change: load a picture or tick a new shape.");
        HelmLayout layout = look.Layout ?? throw new InvalidDataException($"{look.Name} has no known layout.");
        return Change(painting != null ? [(look.Texture, painting, HelmGameSize(layout))] : [],
            newShapes.Count > 0 ? List.With(HelmCatalog.PlanAddShapes(Data, List, look, newShapes).Rows) : List);
    }

    /// <summary>The files for a rename of one of the owner's helm looks: the list only.</summary>
    public ArmorChange BuildHelmRename(HelmLook look, string newName) => Change([], HelmCatalog.Rename(Data, List, look, newName));
}
