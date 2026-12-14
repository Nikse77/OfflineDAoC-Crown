using System.IO;
using System.Security.Cryptography;
namespace OfflineDaoc.ArmorSets;

/// <summary>The files a change writes into the client's app folder (relative path, new bytes).</summary>
public sealed record ArmorChange(IReadOnlyList<(string RelativePath, byte[] Bytes)> Files, IReadOnlyList<string> Textures);

/// <summary>
/// The owner's armor sets in one client folder (client-opendaoc\app): reads gamedata.mpk and figures/Mskins, lists the owner's
/// sets, gives the templates, and builds the new files for a new set or an edited one. It writes nothing itself: installing the
/// files (backup, sync list, checksums) is the program's next step.
/// </summary>
public sealed class ArmorWorkspace
{
    public const string GameDataPath = "gamedata.mpk";
    public const string MSkinsFolder = "figures/Mskins";
    public static readonly string OwnerArchivePath = $"{MSkinsFolder}/mskin{ArmorCatalog.OwnerArchive:000}.mpk";
    public const string PSkinsFolder = "items/pskins";
    /// <summary>Owner 2026-12-13: the owner's item archive, items/pskins/pskin097.mpk (crowns, classic armors, helm looks).</summary>
    public static readonly string OwnerHelmArchivePath = $"{PSkinsFolder}/pskin{HelmCatalog.OwnerArchive:000}.mpk";

    private readonly string _app;
    private readonly Dictionary<int, Mpk> _archives = [];
    // Owner 2026-12-12: what was read, to tell whether the files changed on disk since (ChangedOnDisk).
    private readonly Dictionary<string, byte[]> _readHashes = [];

    public ArmorWorkspace(string appFolder)
    {
        _app = appFolder;
        Data = new GameData(Mpk.Read(ReadRemembered(GameDataPath)));
    }

    private byte[] ReadRemembered(string relativePath)
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(_app, relativePath));
        _readHashes[relativePath] = SHA256.HashData(bytes);
        return bytes;
    }

    /// <summary>
    /// Owner 2026-12-12: the files this workspace read (gamedata.mpk, mskin097.mpk once read) that are no longer on disk as they were
    /// read. A change built from an old read would undo what was installed since: a Royal Leather edit made in a window opened at
    /// 15:41 wrote back the mskin097.mpk of before 16:25 and lost the six textures of Crown Cloth Std, added at 16:25.
    /// </summary>
    public IReadOnlyList<string> ChangedOnDisk() => _readHashes
        .Where(read => { string path = Path.Combine(_app, read.Key); return !File.Exists(path) || !SHA256.HashData(File.ReadAllBytes(path)).AsSpan().SequenceEqual(read.Value); })
        .Select(read => read.Key).OrderBy(path => path, StringComparer.Ordinal).ToArray();

    public GameData Data { get; private set; }

    public IReadOnlyList<ArmorSet> OwnerSets() => ArmorCatalog.OwnerSets(Data);

    private Mpk Archive(int number)
    {
        if (!_archives.TryGetValue(number, out Mpk? archive))
            _archives[number] = archive = number == ArmorCatalog.OwnerArchive
                ? Mpk.Read(ReadRemembered(OwnerArchivePath))
                : Mpk.Read(File.ReadAllBytes(Path.Combine(_app, MSkinsFolder, $"mskin{number:000}.mpk")));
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

    /// <summary>The owner's current texture (e.g. "cata_royal_pltbody01_03_m") from mskin097.mpk.</summary>
    public byte[] OwnerTexture(string texture) =>
        TryOwnerTexture(texture) ?? throw new FileNotFoundException($"{texture}.dds not in mskin097.mpk.");

    /// <summary>The owner's current texture, or null when mskin097.mpk lacks it (owner 2026-12-12: lost by an old read; load it again).</summary>
    public byte[]? TryOwnerTexture(string texture) => Archive(ArmorCatalog.OwnerArchive).Find($"{texture}.dds")?.Data;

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
    /// The files for a new set: gamedata.mpk with its rows added and mskin097.mpk with its six textures. Every texture of the set
    /// must be given; a painting of another size is resized to the game's.
    /// </summary>
    public ArmorChange BuildNewSet(NewSetPlan plan, IReadOnlyDictionary<string, RgbImage> paintings)
    {
        foreach (ArmorTexture texture in plan.Textures)
            if (!paintings.ContainsKey(texture.Texture))
                throw new ArgumentException($"Missing picture {texture.Texture}.png.");
        var data = new GameData(Mpk.Read(Data.Archive.Write()));
        ArmorCatalog.AddRows(data, plan);
        Mpk archive = WithTextures(plan.Textures, paintings, newSet: true);
        return new ArmorChange([(GameDataPath, data.Write()), (OwnerArchivePath, archive.Write())], plan.Textures.Select(t => t.Texture).ToArray());
    }

    /// <summary>
    /// The files for an edit of one of the owner's sets: mskin097.mpk with the given textures replaced (any of the set's six); the
    /// ids, the rows and gamedata.mpk do not change. Refuses a texture that is not the set's. A texture of the set missing from
    /// mskin097.mpk is added (owner 2026-12-12: the way back for the textures an old read lost).
    /// </summary>
    public ArmorChange BuildEdit(ArmorSet set, IReadOnlyDictionary<string, RgbImage> paintings)
    {
        if (paintings.Count == 0) throw new ArgumentException("No picture given.");
        var textures = set.Textures.Where(t => paintings.ContainsKey(t.Texture)).ToArray();
        string? stranger = paintings.Keys.FirstOrDefault(name => set.Textures.All(t => t.Texture != name));
        if (stranger != null) throw new ArgumentException($"{stranger}.png is not a texture of {set.Name}.");
        Mpk archive = WithTextures(textures, paintings, newSet: false);
        return new ArmorChange([(OwnerArchivePath, archive.Write())], textures.Select(t => t.Texture).ToArray());
    }

    /// <summary>Owner 2026-12-12: the files for a rename of one of the owner's sets: gamedata.mpk only (see ArmorCatalog.Rename).</summary>
    public ArmorChange BuildRename(ArmorSet set, string newName)
    {
        var data = new GameData(Mpk.Read(Data.Archive.Write()));
        ArmorCatalog.Rename(data, set, newName);
        return new ArmorChange([(GameDataPath, data.Write())], []);
    }

    private Mpk WithTextures(IReadOnlyList<ArmorTexture> textures, IReadOnlyDictionary<string, RgbImage> paintings, bool newSet)
    {
        Mpk current = Archive(ArmorCatalog.OwnerArchive);
        var archive = new Mpk(current.Head, current.ArchiveName, current.Entries);
        MpkEntry first = current.Entries[0];
        foreach (ArmorTexture texture in textures)
        {
            var (width, height) = GameSize(texture);
            RgbImage picture = paintings[texture.Texture];
            if (picture.Width != width || picture.Height != height) picture = picture.Resize(width, height);
            byte[] dds = Dds.EncodeDxt1(picture);
            string file = $"{texture.Texture}.dds";
            int index = archive.Entries.FindIndex(e => string.Equals(e.Name, file, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                if (newSet) throw new InvalidOperationException($"{file} is already in mskin097.mpk.");
                MpkEntry old = archive.Entries[index];
                archive.Entries[index] = new MpkEntry(old.Name, old.Field0, old.Field1, dds);
            }
            else
                archive.Entries.Add(new MpkEntry(file, first.Field0, first.Field1, dds));
        }
        archive.SortByName();
        if (!archive.IsSortedAndUnique()) throw new InvalidOperationException("mskin097.mpk entries not sorted or duplicated.");
        return archive;
    }

    // ----- helm looks (owner 2026-12-13)

    private Mpk? _helmArchive;
    private readonly Dictionary<string, byte[]> _helmStock = [];

    private Mpk HelmArchive() => _helmArchive ??= Mpk.Read(ReadRemembered(OwnerHelmArchivePath));

    public IReadOnlyList<HelmLook> OwnerHelms() => HelmCatalog.OwnerHelms(Data);

    public IReadOnlyList<HelmShape> HelmShapes(HelmLayout layout) => HelmCatalog.Shapes(Data, layout);

    /// <summary>The stock texture of a helm layout: the largest copy of its template in the stock item archives.</summary>
    public byte[] HelmTemplate(HelmLayout layout) => StockHelmTexture(layout.Template,
        Data.PSkins.Rows.Values.Where(row => row.Length > 4 && HelmCatalog.TextureName(row[2]) == layout.Template && int.TryParse(row[4], out _))
            .Select(row => int.Parse(row[4])).Where(n => n != HelmCatalog.OwnerArchive).Distinct().ToArray())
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

    /// <summary>A helm look's texture in pskin097.mpk, or null when the archive lacks it.</summary>
    public byte[]? TryOwnerHelmTexture(string texture) => HelmArchive().Find($"{texture}.dds")?.Data;

    /// <summary>The files for a new helm look: gamedata.mpk with its rows and pskin097.mpk with its texture.</summary>
    public ArmorChange BuildNewHelm(HelmPlan plan, RgbImage painting)
    {
        if (plan.PSkinRow == null) throw new ArgumentException("Not a new helm look.");
        var data = new GameData(Mpk.Read(Data.Archive.Write()));
        HelmCatalog.AddRows(data, plan);
        Mpk archive = WithHelmTexture(plan.Texture, plan.Layout, painting, newLook: true);
        return new ArmorChange([(GameDataPath, data.Write()), (OwnerHelmArchivePath, archive.Write())], [plan.Texture]);
    }

    /// <summary>
    /// The files for a change to one of the owner's looks: new shapes (gamedata.mpk) and/or a new painting (pskin097.mpk; a texture
    /// missing from the archive is added). At least one of the two.
    /// </summary>
    public ArmorChange BuildHelmEdit(HelmLook look, RgbImage? painting, IReadOnlyList<HelmShape> newShapes)
    {
        if (painting == null && newShapes.Count == 0) throw new ArgumentException("Nothing to change: load a picture or tick a new shape.");
        HelmLayout layout = look.Layout ?? throw new InvalidDataException($"{look.Name} has no known layout.");
        var files = new List<(string, byte[])>();
        if (newShapes.Count > 0)
        {
            var data = new GameData(Mpk.Read(Data.Archive.Write()));
            HelmCatalog.AddRows(data, HelmCatalog.PlanAddShapes(data, look, newShapes));
            files.Add((GameDataPath, data.Write()));
        }
        if (painting != null)
            files.Add((OwnerHelmArchivePath, WithHelmTexture(look.Texture, layout, painting, newLook: false).Write()));
        return new ArmorChange(files, painting != null ? [look.Texture] : []);
    }

    /// <summary>The files for a rename of one of the owner's helm looks: gamedata.mpk only.</summary>
    public ArmorChange BuildHelmRename(HelmLook look, string newName)
    {
        var data = new GameData(Mpk.Read(Data.Archive.Write()));
        HelmCatalog.Rename(data, look, newName);
        return new ArmorChange([(GameDataPath, data.Write())], []);
    }

    private Mpk WithHelmTexture(string texture, HelmLayout layout, RgbImage painting, bool newLook)
    {
        Mpk current = HelmArchive();
        var archive = new Mpk(current.Head, current.ArchiveName, current.Entries);
        MpkEntry first = current.Entries[0];
        var (width, height) = HelmGameSize(layout);
        RgbImage picture = painting.Width != width || painting.Height != height ? painting.Resize(width, height) : painting;
        byte[] dds = Dds.EncodeDxt1(picture);
        string file = $"{texture}.dds";
        int index = archive.Entries.FindIndex(e => string.Equals(e.Name, file, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            if (newLook) throw new InvalidOperationException($"{file} is already in pskin097.mpk.");
            MpkEntry old = archive.Entries[index];
            archive.Entries[index] = new MpkEntry(old.Name, old.Field0, old.Field1, dds);
        }
        else
            archive.Entries.Add(new MpkEntry(file, first.Field0, first.Field1, dds));
        archive.SortByName();
        if (!archive.IsSortedAndUnique()) throw new InvalidOperationException("pskin097.mpk entries not sorted or duplicated.");
        return archive;
    }
}
