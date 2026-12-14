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
        // The owner's helm looks follow the sets (2026-12-13; the client has had one since 2026-12-14).
        foreach (HelmLook look in HelmCatalog.OwnerHelms(Workspace.Data))
            foreach (HelmPiece piece in look.Pieces) expected.Add($"{piece.ObjectId};{piece.Name};helm");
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
    // ----- helm looks (owner 2026-12-13)

    private static HelmLayout Classic => HelmCatalog.Layouts.Single(l => l.Name == "Classic");
    private static HelmLayout Toa => HelmCatalog.Layouts.Single(l => l.Name == "ToA");

    [Test]
    public void TheHelmLayoutsHaveTheirShapesAndTemplates()
    {
        var classic = Workspace.HelmShapes(Classic);
        var toa = Workspace.HelmShapes(Toa);
        Assert.Multiple(() =>
        {
            Assert.That(classic, Has.Count.EqualTo(15), "the classic helms of the three realms (2026-12-13)");
            Assert.That(classic.Select(s => s.StockObjectId), Does.Contain(62).And.Contain(93).And.Contain(335).And.Contain(438));
            Assert.That(toa, Has.Count.EqualTo(9), "ToA Oceanus 1-3 for each realm");
            Assert.That(Workspace.HelmGameSize(Classic), Is.EqualTo((256, 256)));
            Assert.That(Workspace.HelmGameSize(Toa), Is.EqualTo((512, 256)));
            Assert.That(classic.Concat(toa).Select(s => s.StockObjectId), Has.All.LessThan(4836), "only stock helms are shapes");
        });
    }

    [Test]
    public void TheHelmTemplatesHaveOneTextureForEachMaterialAtTheLayoutsSize()
    {
        var classic = Workspace.HelmTemplates(Classic);
        var toa = Workspace.HelmTemplates(Toa);
        Assert.Multiple(() =>
        {
            Assert.That(classic.Select(t => t.FileName), Does.Contain("classic-plate-b_plt1_helm1.png").And.Contain("classic-chain-b_chn1_helm1.png")
                .And.Contain("classic-norse-n_helm.png").And.Contain("classic-guard-g1_helm2.png"));
            Assert.That(classic, Has.Count.EqualTo(11), "the 11 classic helm textures of 2026-12-13");
            Assert.That(toa, Has.Count.EqualTo(24), "6 materials x 4 ToA styles");
            Assert.That(toa.Select(t => t.FileName), Does.Contain("toa-oceanus-chain-toa_o_chn1_helm1.png").And.Contain("toa-stygia-leather-toa_s_lea1_helm1.png"));
            foreach (var (name, dds) in classic) Assert.That((Dds.Width(dds), Dds.Height(dds)), Is.EqualTo(Workspace.HelmGameSize(Classic)), name);
            foreach (var (name, dds) in toa) Assert.That((Dds.Width(dds), Dds.Height(dds)), Is.EqualTo(Workspace.HelmGameSize(Toa)), name);
            Assert.That(classic.Concat(toa).Select(t => t.FileName), Has.None.Contains("helm_"), "no owner texture");
        });
    }

    /// <summary>Owner 2026-12-14: every headgear family of the client is a layout with its shapes and its templates.</summary>
    [Test]
    public void EveryHelmLayoutHasShapesAndTemplatesAtItsSize()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HelmCatalog.Layouts, Has.Count.EqualTo(29));
            Assert.That(HelmCatalog.Layouts.Select(l => l.Template).Distinct().Count(), Is.EqualTo(HelmCatalog.Layouts.Count));
            var seenShapes = new HashSet<int>();
            foreach (HelmLayout layout in HelmCatalog.Layouts)
            {
                var shapes = Workspace.HelmShapes(layout);
                var templates = Workspace.HelmTemplates(layout);
                Assert.That(shapes, Is.Not.Empty, layout.Name);
                Assert.That(shapes.Select(s => s.StockObjectId), Has.All.LessThan(4836), $"{layout.Name}: only stock shapes");
                foreach (HelmShape shape in shapes) Assert.That(seenShapes.Add(shape.StockObjectId), Is.True, $"{layout.Name}: shape {shape.StockObjectId} in one layout only");
                Assert.That(templates.Select(t => t.FileName), Does.Contain(HelmCatalog.TemplateFileName(layout, layout.Template)), layout.Name);
                foreach (var (name, dds) in templates)
                {
                    Assert.That((Dds.Width(dds), Dds.Height(dds)), Is.EqualTo(Workspace.HelmGameSize(layout)), name);
                    Assert.That(name, Does.Not.Contain(" ").And.Not.Contain("helm_").And.Not.Contain("crown_royal"), name);
                }
            }
            Assert.That(Workspace.HelmShapes(HelmCatalog.Layouts.Single(l => l.Name == "ToA Winged Helm")), Has.Count.EqualTo(4));
            Assert.That(Workspace.HelmShapes(HelmCatalog.Layouts.Single(l => l.Name == "Mask Satyr")), Has.Count.EqualTo(3));
        });
    }

    /// <summary>
    /// Owner 2026-12-14: the preview reads every Classic and ToA shape (and most hats and masks) from the client's NIFs: whole
    /// triangles, texture coordinates near the texture. The few models in a newer format have no preview.
    /// </summary>
    [Test]
    public void HelmPreviewReadsTheShapesOfTheClient()
    {
        var noPreview = new HashSet<int> { 3461, 4600, 4601, 4602, 4603, 4809, 4810, 4811, 4813, 4814, 4815, 4818, 4819, 4820 };
        Assert.Multiple(() =>
        {
            foreach (HelmLayout layout in HelmCatalog.Layouts)
                foreach (HelmShape shape in Workspace.HelmShapes(layout))
                {
                    HelmMesh? mesh = Workspace.HelmPreviewMesh(shape);
                    if (noPreview.Contains(shape.StockObjectId) && mesh == null) continue;
                    bool needed = layout.Name is "Classic" or "ToA" || !noPreview.Contains(shape.StockObjectId);
                    if (!needed) continue;
                    Assert.That(mesh, Is.Not.Null, $"{layout.Name} {shape.StockObjectId} {shape.Name}");
                    if (mesh == null) continue;
                    Assert.That(mesh.Triangles.Length % 3, Is.EqualTo(0));
                    Assert.That(mesh.Triangles, Has.All.InRange(0, mesh.VertexCount - 1));
                    Assert.That(mesh.TextureCoordinates, Has.Length.EqualTo(mesh.VertexCount * 2));
                    // Some hats repeat their texture (Fur Cap and Tiara Midgard reach 2.9): the preview tiles it like the game.
                    Assert.That(mesh.TextureCoordinates, Has.All.InRange(-4f, 4f), $"{shape.Name}: texture coordinates");
                }
            HelmMesh cap = Workspace.HelmPreviewMesh(Workspace.HelmShapes(HelmCatalog.Layouts[0]).Single(s => s.StockObjectId == 63))!;
            Assert.That((cap.VertexCount, cap.Triangles.Length / 3), Is.EqualTo((277, 266)), "albHelm02_Bri_m.nif");
        });
    }

    private static (HelmPlan Plan, RgbImage Painting, ArmorChange Change) NewTestLook(params int[] shapeIds)
    {
        var shapes = Workspace.HelmShapes(Classic).Where(s => shapeIds.Contains(s.StockObjectId)).ToArray();
        HelmPlan plan = HelmCatalog.PlanNewLook(Workspace.Data, "Test Studio Helm", Classic, shapes);
        var (width, height) = Workspace.HelmGameSize(Classic);
        var painting = new RgbImage(width, height);
        Array.Fill(painting.Pixels, (byte)120);
        return (plan, painting, Workspace.BuildNewHelm(plan, painting));
    }

    [Test]
    public void ANewHelmLookOnlyAddsRowsAndItsTexture()
    {
        var (plan, painting, change) = NewTestLook(62, 93);
        Assert.That(change.Files.Select(f => f.RelativePath), Is.EqualTo(new[] { ArmorWorkspace.GameDataPath, ArmorWorkspace.OwnerHelmArchivePath }));
        var data = new GameData(Mpk.Read(change.Files[0].Bytes));
        Mpk after = Mpk.Read(change.Files[1].Bytes);
        Mpk before = Mpk.Read(File.ReadAllBytes(Path.Combine(App, ArmorWorkspace.OwnerHelmArchivePath)));
        int skin = plan.PSkinId;
        Assert.Multiple(() =>
        {
            Assert.That(plan.Texture, Is.EqualTo("helm_teststudiohelm"));
            Assert.That(skin, Is.EqualTo(Workspace.Data.PSkins.MaxId + 1));
            Assert.That(plan.Pieces.Select(p => p.ObjectId), Is.EqualTo(new[] { Workspace.Data.Objects.MaxId + 1, Workspace.Data.Objects.MaxId + 2 }));
            Assert.That(data.PSkins.Rows[skin], Is.EqualTo(new[] { skin.ToString(), "Test Studio Helm Helm", "helm_teststudiohelm.dds", "0", "97", "0", "0", "", "" }));
            foreach (var (piece, stockId) in plan.Pieces.Zip(new[] { 62, 93 }))
            {
                string[] row = data.Objects.Rows[piece.ObjectId], stockRow = Workspace.Data.Objects.Rows[stockId];
                Assert.That(new[] { row[12], row[91] }, Has.All.EqualTo(skin.ToString()), piece.Name);
                // Column 22 follows column 12 only where the stock helm had its texture there (62: 315; 93 has 1, not a texture).
                Assert.That(row[22], Is.EqualTo(stockRow[22] == stockRow[12] ? skin.ToString() : stockRow[22]), piece.Name);
            }
            string[] cap = data.Objects.Rows[plan.Pieces[0].ObjectId], stock = Workspace.Data.Objects.Rows[62];
            Assert.That(cap[1], Is.EqualTo("Test Studio Helm Helm - Albion Leather Helm 1"));
            Assert.That(cap.Skip(79).Take(12), Is.EqualTo(stock.Skip(79).Take(12)), "the stock helm's Catacombs models");
            foreach (var (id, row) in Workspace.Data.Objects.Rows) Assert.That(data.Objects.Rows[id], Is.EqualTo(row));
            Assert.That(after.IsSortedAndUnique(), Is.True);
            Assert.That(after.Entries, Has.Count.EqualTo(before.Entries.Count + 1));
            foreach (MpkEntry old in before.Entries) Assert.That(after.Find(old.Name)!.Data, Is.EqualTo(old.Data), old.Name);
            Assert.That(after.Find("helm_teststudiohelm.dds")!.Data, Is.EqualTo(Dds.EncodeDxt1(painting)));
            HelmLook look = HelmCatalog.OwnerHelms(data).Single(l => l.Name == "Test Studio Helm");
            Assert.That(look.Layout, Is.EqualTo(Classic));
            Assert.That(look.Pieces.Select(p => p.ObjectId), Is.EqualTo(plan.Pieces.Select(p => p.ObjectId)));
            Assert.That(ArmorCatalog.OwnerSets(data).Count, Is.EqualTo(Workspace.OwnerSets().Count), "the sets do not change");
            string looks = OwnerLooks.Generate(data);
            foreach (HelmPiece piece in plan.Pieces) Assert.That(looks, Does.Contain($"\n{piece.ObjectId};{piece.Name};helm\n"));
        });
    }

    [Test]
    public void AHelmLookTakesMoreShapesAndARename()
    {
        var (plan, _, change) = NewTestLook(62);
        var data = new GameData(Mpk.Read(change.Files[0].Bytes));
        HelmLook look = HelmCatalog.OwnerHelms(data).Single(l => l.Name == "Test Studio Helm");
        var shapes = HelmCatalog.Shapes(data, Classic);
        Assert.That(shapes.Select(s => s.StockObjectId), Has.None.GreaterThanOrEqualTo(4836), "the owner's helms are not shapes");
        Assert.Throws<ArgumentException>(() => HelmCatalog.PlanAddShapes(data, look, shapes.Where(s => s.StockObjectId == 62).ToArray()), "a shape made already");
        HelmPlan more = HelmCatalog.PlanAddShapes(data, look, shapes.Where(s => s.StockObjectId is 93 or 335).ToArray());
        Assert.That(more.PSkinRow, Is.Null);
        HelmCatalog.AddRows(data, more);
        look = HelmCatalog.OwnerHelms(data).Single(l => l.Name == "Test Studio Helm");
        Assert.That(look.Pieces, Has.Count.EqualTo(3));
        Assert.That(more.Pieces.Select(p => data.Objects.Rows[p.ObjectId][91]), Has.All.EqualTo(plan.PSkinId.ToString()));
        // A rename of a look still being added is refused by the table (added rows are not replaced); rename on a fresh read.
        var fresh = new GameData(Mpk.Read(data.Write()));
        HelmLook stored = HelmCatalog.OwnerHelms(fresh).Single(l => l.Name == "Test Studio Helm");
        Assert.Throws<ArgumentException>(() => HelmCatalog.Rename(fresh, stored, "Test Studio Helm"), "same name");
        Assert.Throws<ArgumentException>(() => HelmCatalog.Rename(fresh, stored, "x"), "bad name");
        HelmCatalog.Rename(fresh, stored, "Renamed Studio Helm");
        HelmLook renamed = HelmCatalog.OwnerHelms(fresh).Single(l => l.PSkinId == plan.PSkinId);
        Assert.Multiple(() =>
        {
            Assert.That(renamed.Name, Is.EqualTo("Renamed Studio Helm"));
            Assert.That(renamed.Texture, Is.EqualTo("helm_teststudiohelm"), "the texture name stays");
            Assert.That(renamed.Pieces.Select(p => p.Name), Has.All.StartWith("Renamed Studio Helm Helm - "));
        });
    }

    [Test]
    public void ABadHelmLookIsRefused()
    {
        var classic = Workspace.HelmShapes(Classic);
        var toa = Workspace.HelmShapes(Toa);
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentException>(() => HelmCatalog.PlanNewLook(Workspace.Data, "x", Classic, classic.Take(1).ToArray()), "bad name");
            Assert.Throws<ArgumentException>(() => HelmCatalog.PlanNewLook(Workspace.Data, "Good Helm", Classic, []), "no shape");
            Assert.Throws<ArgumentException>(() => HelmCatalog.PlanNewLook(Workspace.Data, "Good Helm", Classic, toa.Take(1).ToArray()), "a shape of another layout");
        });
    }

    [Test]
    public void AHelmTextureMissingFromTheArchiveIsPutBackByAnEdit()
    {
        var (plan, _, change) = NewTestLook(62);
        string app = Path.Combine(Path.GetTempPath(), "armorset-helm-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(app, "items", "pskins"));
            File.WriteAllBytes(Path.Combine(app, ArmorWorkspace.GameDataPath), change.Files[0].Bytes);
            File.Copy(Path.Combine(App, ArmorWorkspace.OwnerHelmArchivePath), Path.Combine(app, ArmorWorkspace.OwnerHelmArchivePath));
            foreach (string[] row in Workspace.Data.PSkins.Rows.Values)
                if (row.Length > 4 && HelmCatalog.TextureName(row[2]) == Classic.Template && int.TryParse(row[4], out int number))
                {
                    string file = Path.Combine(ArmorWorkspace.PSkinsFolder, $"pskin{number:000}.mpk");
                    if (!File.Exists(Path.Combine(app, file)) && File.Exists(Path.Combine(App, file))) File.Copy(Path.Combine(App, file), Path.Combine(app, file));
                }
            var workspace = new ArmorWorkspace(app);
            HelmLook look = workspace.OwnerHelms().Single(l => l.Name == "Test Studio Helm");
            Assert.That(workspace.TryOwnerHelmTexture(look.Texture), Is.Null, "the archive copy has no texture of the test look");
            var painting = new RgbImage(256, 256);
            Array.Fill(painting.Pixels, (byte)200);
            ArmorChange edit = workspace.BuildHelmEdit(look, painting, []);
            Assert.That(edit.Files.Select(f => f.RelativePath), Is.EqualTo(new[] { ArmorWorkspace.OwnerHelmArchivePath }), "no new shape: gamedata.mpk is not written");
            Assert.That(Mpk.Read(edit.Files[0].Bytes).Find($"{look.Texture}.dds")!.Data, Is.EqualTo(Dds.EncodeDxt1(painting)));
            Assert.That(workspace.ChangedOnDisk(), Is.Empty);
            File.AppendAllText(Path.Combine(app, ArmorWorkspace.OwnerHelmArchivePath), "x");
            Assert.That(workspace.ChangedOnDisk(), Does.Contain(ArmorWorkspace.OwnerHelmArchivePath), "pskin097.mpk is watched once read");
            Assert.Throws<ArgumentException>(() => workspace.BuildHelmEdit(look, null, []), "nothing to change");
        }
        finally { Directory.Delete(app, true); }
    }
}
