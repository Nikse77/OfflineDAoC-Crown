using System.IO;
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

    private readonly string _app;
    private readonly Dictionary<int, Mpk> _archives = [];

    public ArmorWorkspace(string appFolder)
    {
        _app = appFolder;
        Data = new GameData(Mpk.Read(File.ReadAllBytes(Path.Combine(appFolder, GameDataPath))));
    }

    public GameData Data { get; private set; }

    public IReadOnlyList<ArmorSet> OwnerSets() => ArmorCatalog.OwnerSets(Data);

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

    /// <summary>The owner's current texture (e.g. "cata_royal_pltbody01_03_m") from mskin097.mpk.</summary>
    public byte[] OwnerTexture(string texture) =>
        (Archive(ArmorCatalog.OwnerArchive).Find($"{texture}.dds") ?? throw new FileNotFoundException($"{texture}.dds not in mskin097.mpk.")).Data;

    /// <summary>
    /// The template PNGs of a material or of one of the owner's sets: one per Catacombs column, named "&lt;texture&gt;.png" (what the
    /// upload expects), at the game's size. A new set gets the stock layouts, an owner's set its current textures.
    /// </summary>
    public IReadOnlyList<(string FileName, RgbImage Image)> Template(IReadOnlyList<ArmorTexture> textures, bool current) =>
        textures.Select(t => ($"{t.Texture}.png", Dds.DecodeTopLevel(current ? OwnerTexture(t.Texture) : StockTexture(t.StockTexture)))).ToArray();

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
        Mpk archive = WithTextures(plan.Textures, paintings, allowNew: true);
        return new ArmorChange([(GameDataPath, data.Write()), (OwnerArchivePath, archive.Write())], plan.Textures.Select(t => t.Texture).ToArray());
    }

    /// <summary>
    /// The files for an edit of one of the owner's sets: mskin097.mpk with the given textures replaced (any of the set's six); the
    /// ids, the rows and gamedata.mpk do not change. Refuses a texture that is not the set's.
    /// </summary>
    public ArmorChange BuildEdit(ArmorSet set, IReadOnlyDictionary<string, RgbImage> paintings)
    {
        if (paintings.Count == 0) throw new ArgumentException("No picture given.");
        var textures = set.Textures.Where(t => paintings.ContainsKey(t.Texture)).ToArray();
        string? stranger = paintings.Keys.FirstOrDefault(name => set.Textures.All(t => t.Texture != name));
        if (stranger != null) throw new ArgumentException($"{stranger}.png is not a texture of {set.Name}.");
        Mpk archive = WithTextures(textures, paintings, allowNew: false);
        return new ArmorChange([(OwnerArchivePath, archive.Write())], textures.Select(t => t.Texture).ToArray());
    }

    /// <summary>Owner 2026-12-12: the files for a rename of one of the owner's sets: gamedata.mpk only (see ArmorCatalog.Rename).</summary>
    public ArmorChange BuildRename(ArmorSet set, string newName)
    {
        var data = new GameData(Mpk.Read(Data.Archive.Write()));
        ArmorCatalog.Rename(data, set, newName);
        return new ArmorChange([(GameDataPath, data.Write())], []);
    }

    private Mpk WithTextures(IReadOnlyList<ArmorTexture> textures, IReadOnlyDictionary<string, RgbImage> paintings, bool allowNew)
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
                if (allowNew) throw new InvalidOperationException($"{file} is already in mskin097.mpk.");
                MpkEntry old = archive.Entries[index];
                archive.Entries[index] = new MpkEntry(old.Name, old.Field0, old.Field1, dds);
            }
            else
            {
                if (!allowNew) throw new InvalidOperationException($"{file} is not in mskin097.mpk.");
                archive.Entries.Add(new MpkEntry(file, first.Field0, first.Field1, dds));
            }
        }
        archive.SortByName();
        if (!archive.IsSortedAndUnique()) throw new InvalidOperationException("mskin097.mpk entries not sorted or duplicated.");
        return archive;
    }
}
