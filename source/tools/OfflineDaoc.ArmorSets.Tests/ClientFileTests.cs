using System.IO;
using NUnit.Framework;

namespace OfflineDaoc.ArmorSets.Tests;

/// <summary>
/// Owner 2026-12-12: the core on the real client files of this install (gamedata.mpk, mskin097.mpk and the owner's paintings in
/// tools/skins). Read only: nothing is written to the client. Ignored when the install is not next to the repository.
/// </summary>
[NonParallelizable]
public class ClientFileTests
{
    private static string? _client;
    private static ArmorWorkspace? _workspace;

    private static string Client
    {
        get
        {
            if (_client != null) return _client;
            string? env = Environment.GetEnvironmentVariable("OFFLINEDAOC_CLIENT");
            string? found = env;
            if (found == null)
                for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
                {
                    string candidate = Path.Combine(dir.FullName, "playable", "runtime", "client-opendaoc");
                    if (Directory.Exists(Path.Combine(candidate, "app"))) { found = candidate; break; }
                }
            if (found == null || !File.Exists(Path.Combine(found, "app", ArmorWorkspace.GameDataPath)))
                Assert.Ignore("No client install next to the repository (set OFFLINEDAOC_CLIENT).");
            return _client = found!;
        }
    }

    private static string App => Path.Combine(Client, "app");

    private static ArmorWorkspace Workspace => _workspace ??= new ArmorWorkspace(App);

    private static readonly (string Name, string Material, int FirstObject)[] OwnerSetsOfDecember =
    [
        ("Royal Armor", "Plate", 4842), ("Silver Armor", "Plate", 4847), ("Royal Chain", "Chain", 4852),
        ("Royal Leather", "Leather", 4857), ("Regal Mage Cloth", "Cloth", 4862), ("Royal Guard Plate", "Plate", 4867),
        ("Royal Guard Chain", "Chain", 4872), ("Royal Guard Cloth", "Cloth", 4877), ("Royal Studded Leather", "Studded", 4882),
        ("Royal Reinforced Leather", "Reinforced", 4887), ("Royal Scale Armor", "Scale", 4892),
    ];

    [Test]
    public void ARewriteOfGamedataKeepsEveryFile()
    {
        byte[] original = File.ReadAllBytes(Path.Combine(App, ArmorWorkspace.GameDataPath));
        Mpk first = Mpk.Read(original), again = Mpk.Read(first.Write());
        Assert.That(again.ArchiveName, Is.EqualTo(first.ArchiveName));
        Assert.That(again.Head, Is.EqualTo(first.Head));
        Assert.That(again.Entries, Has.Count.EqualTo(first.Entries.Count));
        for (int i = 0; i < first.Entries.Count; i++)
        {
            Assert.That(again.Entries[i].Name, Is.EqualTo(first.Entries[i].Name));
            Assert.That(again.Entries[i].Field0, Is.EqualTo(first.Entries[i].Field0));
            Assert.That(again.Entries[i].Field1, Is.EqualTo(first.Entries[i].Field1));
            Assert.That(again.Entries[i].Data, Is.EqualTo(first.Entries[i].Data), first.Entries[i].Name);
        }
    }

    [Test]
    public void TheOwnersSetsAreTheElevenArmorSetsAndNoCrown()
    {
        var sets = Workspace.OwnerSets();
        Assert.That(sets.Select(s => (s.Name, s.Material, s.Pieces[0].ObjectId)), Is.EquivalentTo(OwnerSetsOfDecember));
        Assert.Multiple(() =>
        {
            foreach (ArmorSet set in sets)
            {
                Assert.That(set.Pieces.Select(p => p.Slot), Is.EqualTo(new[] { "Breast", "Legs", "Arms", "Gloves", "Boots" }), set.Name);
                Assert.That(set.Textures.Select(t => t.Column), Is.EqualTo(ArmorCatalog.CataColumns), set.Name);
            }
            Assert.That(sets.SelectMany(s => s.Pieces).Any(p => p.ObjectId is >= 4836 and <= 4841), Is.False, "the crowns are not armor sets");
        });
    }

    [Test]
    public void TheReskinFileListsTheFiftyFivePiecesTheServerOfferedInDecember()
    {
        string[] slots = ["Breast", "Legs", "Arms", "Gloves", "Boots"];
        string[] categories = ["torso", "legs", "arms", "hands", "feet"];
        var expected = new List<string> { "id;name;category" };
        foreach (var (name, _, first) in OwnerSetsOfDecember.OrderBy(s => s.FirstObject))
            for (int i = 0; i < 5; i++) expected.Add($"{first + i};{name} {slots[i]};{categories[i]}");
        Assert.That(OwnerLooks.Generate(Workspace.Data).TrimEnd('\n').Split('\n'), Is.EqualTo(expected));
    }

    [Test]
    public void EveryOwnerTextureHasTheToolsHeaderAndTheTopLevelOfItsPainting()
    {
        var archive = Mpk.Read(File.ReadAllBytes(Path.Combine(App, ArmorWorkspace.OwnerArchivePath)));
        Assert.That(archive.IsSortedAndUnique(), Is.True);
        int compared = 0;
        foreach (ArmorTexture texture in Workspace.OwnerSets().SelectMany(s => s.Textures))
        {
            byte[] stored = archive.Find($"{texture.Texture}.dds")!.Data;
            string png = Path.Combine(Client, "tools", "skins", $"{texture.Texture}.png");
            RgbImage painting = File.Exists(png) ? Png.Load(png) : new RgbImage(Dds.Width(stored), Dds.Height(stored));
            if (painting.Width != Dds.Width(stored) || painting.Height != Dds.Height(stored))
                painting = new RgbImage(Dds.Width(stored), Dds.Height(stored));   // painted at another size: header check only
            byte[] built = Dds.EncodeDxt1(painting);
            Assert.That(built[..Dds.HeaderBytes], Is.EqualTo(stored[..Dds.HeaderBytes]), $"{texture.Texture} header");
            if (!File.Exists(png) || Png.Load(png).Width != Dds.Width(stored) || Png.Load(png).Height != Dds.Height(stored)) continue;
            // The top level is the encoder's on the painting itself; the smaller levels came from Pillow's resize, not compared.
            int top = Dds.HeaderBytes + Math.Max(1, (Dds.Width(stored) + 3) / 4) * Math.Max(1, (Dds.Height(stored) + 3) / 4) * 8;
            Assert.That(built[..top], Is.EqualTo(stored[..top]), $"{texture.Texture} top level");
            compared++;
        }
        Assert.That(compared, Is.EqualTo(56), "the paintings at the game's size (10 were painted larger)");
    }

    [Test]
    public void ANewSetTakesTheNextIdsAndOnlyAddsRows()
    {
        var plan = ArmorCatalog.PlanNewSet(Workspace.Data, "Dragon Test Plate", ArmorCatalog.Materials[0]);
        Assert.Multiple(() =>
        {
            Assert.That(plan.Pieces.Select(p => p.ObjectId), Is.EqualTo(Enumerable.Range(Workspace.Data.Objects.MaxId + 1, 5)));
            Assert.That(plan.Textures.Select(t => t.PSkinId), Is.EqualTo(Enumerable.Range(Workspace.Data.PSkins.MaxId + 1, 6)));
            Assert.That(plan.Textures.Select(t => t.MSkinId), Is.EqualTo(Enumerable.Range(Workspace.Data.MSkins.MaxId + 1, 6)));
            Assert.That(plan.Textures.Select(t => t.Texture), Has.All.StartWith("cata_dragontestplate_"));
            Assert.That(plan.Textures.Select(t => t.StockTexture),
                Is.EqualTo(new[] { "pltbody01_03_m", "pltbody01_03_f", "ctharms01_plt03", "pltgloves01_03", "cthlegs01_plt03", "pltboots01_03" }));
            Assert.That(plan.ObjectRows[0][1], Is.EqualTo("Dragon Test Plate Breast"));
            Assert.That(plan.PSkinRows[0], Is.EqualTo(new[] { plan.Textures[0].PSkinId.ToString(), "Dragon Test Plate Cata",
                "cata_dragontestplate_pltbody01_03_m.dds", "0", "0", "0", plan.Textures[0].MSkinId.ToString(), "", "" }));
            Assert.That(plan.MSkinRows[0], Is.EqualTo(new[] { plan.Textures[0].MSkinId.ToString(),
                "cata_dragontestplate_pltbody01_03_m.dds", "cata_dragontestplate_pltbody01_03_m.dds", "0", "97", "4", "" }));
            // The classic columns of the copy stay the stock ones.
            string[] source = Workspace.Data.Objects.Rows[46], copy = plan.ObjectRows[0];
            for (int c = 2; c < source.Length; c++)
                if (!ArmorCatalog.CataColumns.Contains(c)) Assert.That(copy[c], Is.EqualTo(source[c]), $"column {c}");
        });
    }

    [TestCase("Royal Chain")]
    [TestCase("royal guard plate")]
    [TestCase("Royal")]   // its textures would be cata_royal_..., which exist
    public void AUsedNameIsRefused(string name) =>
        Assert.Throws<ArgumentException>(() => ArmorCatalog.PlanNewSet(Workspace.Data, name, ArmorCatalog.Materials[1]));

    [Test]
    public void EveryMaterialCoversTheSixColumnsAndHasItsTemplates()
    {
        foreach (ArmorMaterial material in ArmorCatalog.Materials)
        {
            var plan = ArmorCatalog.PlanNewSet(Workspace.Data, $"Template Check {material.Name}", material);
            var template = Workspace.Template(plan.Textures, current: false);
            Assert.That(template.Select(t => t.FileName), Is.EqualTo(plan.Textures.Select(t => $"{t.Texture}.png")), material.Name);
            for (int i = 0; i < template.Count; i++)
                Assert.That((template[i].Image.Width, template[i].Image.Height), Is.EqualTo(Workspace.GameSize(plan.Textures[i])));
        }
    }

    [Test]
    public void ANewSetAddsItsRowsAndTexturesAndKeepsEverythingElse()
    {
        var plan = ArmorCatalog.PlanNewSet(Workspace.Data, "Dragon Test Plate", ArmorCatalog.Materials[0]);
        var paintings = Workspace.Template(plan.Textures, current: false)
            .ToDictionary(t => t.FileName[..^4], t => t.Image);
        ArmorChange change = Workspace.BuildNewSet(plan, paintings);
        var gamedata = new GameData(Mpk.Read(change.Files.Single(f => f.RelativePath == ArmorWorkspace.GameDataPath).Bytes));
        Mpk textures = Mpk.Read(change.Files.Single(f => f.RelativePath == ArmorWorkspace.OwnerArchivePath).Bytes);
        Mpk before = Mpk.Read(File.ReadAllBytes(Path.Combine(App, ArmorWorkspace.OwnerArchivePath)));
        Assert.Multiple(() =>
        {
            Assert.That(ArmorCatalog.OwnerSets(gamedata).Select(s => s.Name), Does.Contain("Dragon Test Plate"));
            Assert.That(ArmorCatalog.OwnerSets(gamedata).Single(s => s.Name == "Dragon Test Plate").Material, Is.EqualTo("Plate"));
            Assert.That(textures.Entries, Has.Count.EqualTo(before.Entries.Count + 6));
            Assert.That(textures.IsSortedAndUnique(), Is.True);
            foreach (MpkEntry old in before.Entries)
                Assert.That(textures.Find(old.Name)!.Data, Is.EqualTo(old.Data), old.Name);
            // The tables keep their text and only grow.
            foreach (string table in new[] { "objects.csv", "pskins.csv", "mskins.csv" })
            {
                byte[] was = Workspace.Data.Archive.Find(table)!.Data, now = gamedata.Archive.Find(table)!.Data;
                Assert.That(now[..was.Length], Is.EqualTo(was), table);
            }
            foreach (MpkEntry entry in Workspace.Data.Archive.Entries.Where(e => !e.Name.EndsWith("skins.csv") && e.Name != "objects.csv"))
                Assert.That(gamedata.Archive.Find(entry.Name)!.Data, Is.EqualTo(entry.Data), entry.Name);
        });
    }

    [Test]
    public void AnEditChangesOnlyTheGivenTexturesOfTheSet()
    {
        ArmorSet set = Workspace.OwnerSets().Single(s => s.Name == "Royal Guard Plate");
        ArmorTexture arms = set.Textures.Single(t => t.Column == 68);
        var (width, height) = Workspace.GameSize(arms);
        var painting = new RgbImage(width, height);
        Array.Fill(painting.Pixels, (byte)90);
        ArmorChange change = Workspace.BuildEdit(set, new Dictionary<string, RgbImage> { [arms.Texture] = painting });
        Assert.That(change.Files.Select(f => f.RelativePath), Is.EqualTo(new[] { ArmorWorkspace.OwnerArchivePath }), "gamedata.mpk is not touched");
        Mpk after = Mpk.Read(change.Files[0].Bytes);
        Mpk before = Mpk.Read(File.ReadAllBytes(Path.Combine(App, ArmorWorkspace.OwnerArchivePath)));
        Assert.That(after.Entries.Select(e => e.Name), Is.EqualTo(before.Entries.Select(e => e.Name)));
        foreach (MpkEntry old in before.Entries)
        {
            byte[] now = after.Find(old.Name)!.Data;
            if (old.Name == $"{arms.Texture}.dds") Assert.That(now, Is.EqualTo(Dds.EncodeDxt1(painting)));
            else Assert.That(now, Is.EqualTo(old.Data), old.Name);
        }
    }

    [Test]
    public void AnEditRefusesATextureOfAnotherSet()
    {
        var sets = Workspace.OwnerSets();
        ArmorSet set = sets.Single(s => s.Name == "Royal Chain");
        ArmorTexture other = sets.Single(s => s.Name == "Royal Leather").Textures[0];
        Assert.Throws<ArgumentException>(() =>
            Workspace.BuildEdit(set, new Dictionary<string, RgbImage> { [other.Texture] = new RgbImage(4, 4) }));
    }
}
