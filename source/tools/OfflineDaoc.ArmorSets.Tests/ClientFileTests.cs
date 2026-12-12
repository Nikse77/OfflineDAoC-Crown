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

    // The sets as installed in December, by their first item. Since Armor Set Studio the owner adds sets and renames them: the tests
    // below find a set by its first item and check the December sets are still there, not that nothing else is.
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

    private static ArmorSet SetOf(int firstObject) => Workspace.OwnerSets().Single(s => s.Pieces[0].ObjectId == firstObject);

    [Test]
    public void TheOwnersSetsHoldTheElevenArmorSetsOfDecemberAndNoCrown()
    {
        var sets = Workspace.OwnerSets();
        Assert.That(sets.Select(s => (s.Material, s.Pieces[0].ObjectId)), Is.SupersetOf(OwnerSetsOfDecember.Select(s => (s.Material, s.FirstObject))));
        Assert.That(sets.Select(s => s.Name), Is.Unique);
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
    public void TheReskinFileListsEveryPieceOfEveryOwnerSetWithTheFiftyFiveOfDecember()
    {
        string[] slots = ["Breast", "Legs", "Arms", "Gloves", "Boots"];
        string[] categories = ["torso", "legs", "arms", "hands", "feet"];
        var expected = new List<string> { "id;name;category" };
        foreach (ArmorSet set in Workspace.OwnerSets().OrderBy(s => s.Pieces[0].ObjectId))
            for (int i = 0; i < 5; i++) expected.Add($"{set.Pieces[i].ObjectId};{set.Name} {slots[i]};{categories[i]}");
        string[] lines = OwnerLooks.Generate(Workspace.Data).TrimEnd('\n').Split('\n');
        Assert.That(lines, Is.EqualTo(expected));
        var ids = lines.Skip(1).Select(line => int.Parse(line.Split(';')[0])).ToHashSet();
        Assert.That(Enumerable.Range(4842, 55).All(ids.Contains), Is.True, "the 55 pieces the server offered in December");
    }

    [Test]
    public void EveryOwnerTextureHasTheToolsHeaderAndTheTopLevelOfItsPainting()
    {
        var archive = Mpk.Read(File.ReadAllBytes(Path.Combine(App, ArmorWorkspace.OwnerArchivePath)));
        Assert.That(archive.IsSortedAndUnique(), Is.True);
        int compared = 0;
        var missing = new List<(ArmorSet Set, string Texture)>();
        foreach (ArmorSet set in Workspace.OwnerSets())
        foreach (ArmorTexture texture in set.Textures)
        {
            // Owner 2026-12-12: a texture an old read lost is reported, not a failure, so the studio that puts it back can install.
            if (archive.Find($"{texture.Texture}.dds") is not { } entry) { missing.Add((set, texture.Texture)); continue; }
            byte[] stored = entry.Data;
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
        Assert.That(missing.Where(m => m.Set.Pieces[0].ObjectId <= 4892).Select(m => m.Texture), Is.Empty, "the December sets keep every texture");
        if (missing.Count > 0)
            Assert.Warn($"Missing from mskin097.mpk (load their pictures in Armor Set Studio): {string.Join(", ", missing.Select(m => $"{m.Set.Name}: {m.Texture}"))}");
        Assert.That(compared, Is.GreaterThanOrEqualTo(50), "the paintings at the game's size (in December 56; 10 were painted larger)");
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

    [Test]
    public void AUsedNameIsRefused()
    {
        Assert.Throws<ArgumentException>(() => ArmorCatalog.PlanNewSet(Workspace.Data, SetOf(4852).Name, ArmorCatalog.Materials[1]));
        Assert.Throws<ArgumentException>(() => ArmorCatalog.PlanNewSet(Workspace.Data, SetOf(4867).Name.ToLowerInvariant(), ArmorCatalog.Materials[1]));
        // "Royal": its textures would be cata_royal_..., which exist
        Assert.Throws<ArgumentException>(() => ArmorCatalog.PlanNewSet(Workspace.Data, "Royal", ArmorCatalog.Materials[1]));
    }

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
        ArmorSet set = SetOf(4867);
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
        ArmorSet set = SetOf(4852);
        ArmorTexture other = SetOf(4857).Textures[0];
        Assert.Throws<ArgumentException>(() =>
            Workspace.BuildEdit(set, new Dictionary<string, RgbImage> { [other.Texture] = new RgbImage(4, 4) }));
    }
    // ----- rename (owner 2026-12-12)

    [Test]
    public void ARenameChangesOnlyTheNamesOfTheSetsRows()
    {
        ArmorSet set = SetOf(4872);
        ArmorChange change = Workspace.BuildRename(set, "Renamed Test Set");
        Assert.That(change.Files.Select(f => f.RelativePath), Is.EqualTo(new[] { ArmorWorkspace.GameDataPath }));
        Assert.That(change.Textures, Is.Empty);
        var before = Workspace.Data;
        var after = new GameData(Mpk.Read(change.Files[0].Bytes));
        var ids = set.Pieces.Select(p => p.ObjectId).ToHashSet();
        var pskins = set.Textures.Select(t => t.PSkinId).ToHashSet();
        Assert.Multiple(() =>
        {
            Assert.That(after.Objects.Rows.Keys, Is.EquivalentTo(before.Objects.Rows.Keys));
            foreach (var (id, row) in before.Objects.Rows)
            {
                string[] now = after.Objects.Rows[id];
                if (!ids.Contains(id)) { Assert.That(now, Is.EqualTo(row), $"object {id}"); continue; }
                Assert.That(now[1], Is.EqualTo($"Renamed Test Set {row[1][(row[1].LastIndexOf(' ') + 1)..]}"), $"object {id}");
                Assert.That(now.Where((_, c) => c != 1), Is.EqualTo(row.Where((_, c) => c != 1)), $"object {id} other columns");
            }
            foreach (var (id, row) in before.PSkins.Rows)
                Assert.That(after.PSkins.Rows[id], Is.EqualTo(pskins.Contains(id) ? [row[0], "Renamed Test Set Cata", .. row[2..]] : row), $"pskin {id}");
            Assert.That(after.MSkins.Bytes(), Is.EqualTo(before.MSkins.Bytes()));
            foreach (MpkEntry entry in before.Archive.Entries.Where(e => e.Name is not ("objects.csv" or "pskins.csv")))
                Assert.That(after.Archive.Find(entry.Name)!.Data, Is.EqualTo(entry.Data), entry.Name);
            ArmorSet renamed = ArmorCatalog.OwnerSets(after).Single(s => s.Pieces[0].ObjectId == 4872);
            Assert.That(renamed.Name, Is.EqualTo("Renamed Test Set"));
            Assert.That(renamed.Textures, Is.EqualTo(set.Textures), "the textures keep their names");
            Assert.That(ArmorCatalog.OwnerSets(after).Any(s => s.Name == set.Name), Is.False);
        });
    }

    [Test]
    public void ARenameRefusesAUsedNameABadNameAndAStockSet()
    {
        ArmorSet set = SetOf(4872);
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentException>(() => Workspace.BuildRename(set, SetOf(4852).Name));
            Assert.Throws<ArgumentException>(() => Workspace.BuildRename(set, SetOf(4852).Name.ToUpperInvariant()));
            Assert.Throws<ArgumentException>(() => Workspace.BuildRename(set, "x"));
            Assert.Throws<ArgumentException>(() => Workspace.BuildRename(set, set.Name));
            var stock = new ArmorSet("Alb Plate 1", "Plate", ArmorCatalog.Materials[0].Sources, set.Textures);
            Assert.Throws<ArgumentException>(() => Workspace.BuildRename(stock, "My Stock Plate"));
        });
    }

    [Test]
    public void ARenameOnlyChangesTheCaseOfItsOwnName()
    {
        ArmorSet set = SetOf(4872);
        var after = new GameData(Mpk.Read(Workspace.BuildRename(set, set.Name.ToUpperInvariant()).Files[0].Bytes));
        Assert.That(ArmorCatalog.OwnerSets(after).Single(s => s.Pieces[0].ObjectId == 4872).Name, Is.EqualTo(set.Name.ToUpperInvariant()));
    }

    // ----- old reads and missing textures (owner 2026-12-12: a Royal Leather edit from a window opened at 15:41 lost Crown Cloth Std's textures)

    /// <summary>A copy of gamedata.mpk and mskin097.mpk (and the stock archives of <paramref name="stockOf"/>) in a temporary app folder.</summary>
    private static string CopyOfApp(params string[] stockOf)
    {
        string app = Path.Combine(Path.GetTempPath(), "armorset-app-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(app, "figures", "Mskins"));
        File.Copy(Path.Combine(App, ArmorWorkspace.GameDataPath), Path.Combine(app, ArmorWorkspace.GameDataPath));
        File.Copy(Path.Combine(App, ArmorWorkspace.OwnerArchivePath), Path.Combine(app, ArmorWorkspace.OwnerArchivePath));
        foreach (string[] row in Workspace.Data.MSkins.Rows.Values)
            if (row.Length > 4 && stockOf.Contains(ArmorCatalog.TextureName(row[2])) && int.TryParse(row[4], out int number) &&
                number != ArmorCatalog.OwnerArchive)
            {
                string file = Path.Combine(ArmorWorkspace.MSkinsFolder, $"mskin{number:000}.mpk");
                string target = Path.Combine(app, file);
                if (!File.Exists(target) && File.Exists(Path.Combine(App, file))) File.Copy(Path.Combine(App, file), target);
            }
        return app;
    }

    [Test]
    public void AWorkspaceSeesTheFilesChangedOnDiskSinceItReadThem()
    {
        string app = CopyOfApp();
        try
        {
            var workspace = new ArmorWorkspace(app);
            Assert.That(workspace.ChangedOnDisk(), Is.Empty);
            File.AppendAllText(Path.Combine(app, ArmorWorkspace.OwnerArchivePath), "x");
            Assert.That(workspace.ChangedOnDisk(), Is.Empty, "mskin097.mpk is not read yet: a change builds from what is on disk then");
            workspace = new ArmorWorkspace(app);
            workspace.TryOwnerTexture(SetOf(4867).Textures[0].Texture);
            Assert.That(workspace.ChangedOnDisk(), Is.Empty);
            File.AppendAllText(Path.Combine(app, ArmorWorkspace.OwnerArchivePath), "y");
            Assert.That(workspace.ChangedOnDisk(), Is.EqualTo(new[] { ArmorWorkspace.OwnerArchivePath }));
            File.AppendAllText(Path.Combine(app, ArmorWorkspace.GameDataPath), "z");
            Assert.That(workspace.ChangedOnDisk(), Is.EqualTo(new[] { ArmorWorkspace.OwnerArchivePath, ArmorWorkspace.GameDataPath }.OrderBy(p => p, StringComparer.Ordinal)));
        }
        finally { Directory.Delete(app, true); }
    }

    [Test]
    public void ATextureMissingFromTheOwnersArchiveIsReportedAndAnEditPutsItBack()
    {
        ArmorTexture arms = SetOf(4867).Textures.Single(t => t.Column == 68);
        string app = CopyOfApp(arms.StockTexture);
        try
        {
            string archivePath = Path.Combine(app, ArmorWorkspace.OwnerArchivePath);
            Mpk archive = Mpk.Read(File.ReadAllBytes(archivePath));
            Assume.That(archive.Find($"{arms.Texture}.dds"), Is.Not.Null, "the test removes a texture that is installed");
            int before = archive.Entries.Count;
            archive.Entries.RemoveAll(e => string.Equals(e.Name, $"{arms.Texture}.dds", StringComparison.OrdinalIgnoreCase));
            File.WriteAllBytes(archivePath, archive.Write());

            var workspace = new ArmorWorkspace(app);
            ArmorSet set = workspace.OwnerSets().Single(s => s.Pieces[0].ObjectId == 4867);
            Assert.That(workspace.TryOwnerTexture(arms.Texture), Is.Null);
            Assert.Throws<FileNotFoundException>(() => workspace.OwnerTexture(arms.Texture));
            var (width, height) = workspace.GameSize(arms);
            var painting = new RgbImage(width, height);
            Array.Fill(painting.Pixels, (byte)70);
            ArmorChange change = workspace.BuildEdit(set, new Dictionary<string, RgbImage> { [arms.Texture] = painting });
            Mpk after = Mpk.Read(change.Files.Single().Bytes);
            Assert.Multiple(() =>
            {
                Assert.That(after.Entries, Has.Count.EqualTo(before));
                Assert.That(after.Find($"{arms.Texture}.dds")!.Data, Is.EqualTo(Dds.EncodeDxt1(painting)));
                Assert.That(after.IsSortedAndUnique(), Is.True);
            });
        }
        finally { Directory.Delete(app, true); }
    }
}
