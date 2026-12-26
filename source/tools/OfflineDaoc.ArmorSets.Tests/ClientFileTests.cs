using System.IO;
using NUnit.Framework;

namespace OfflineDaoc.ArmorSets.Tests;

/// <summary>
/// Owner 2026-12-12: the core on the real client files of this install (the stock tables and archives in app, the owner's sets in
/// crown-client/sets). Read only: nothing is written to the client. Ignored when the install is not next to the repository.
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
            if (found == null || !File.Exists(Path.Combine(found, "app", ArmorWorkspace.GameDataPath)) ||
                !File.Exists(Path.Combine(found, ArmorWorkspace.SetsFolder, SetList.FileName)))
                Assert.Ignore("No client install with the owner's sets next to the repository (set OFFLINEDAOC_CLIENT).");
            return _client = found!;
        }
    }

    private static ArmorWorkspace Workspace => _workspace ??= new ArmorWorkspace(Client);

    // The sets as installed in December, by their first item. Since Armor Set Studio the owner adds sets and renames them: the tests
    // below find a set by its first item and check the December sets are still there, not that nothing else is.
    private static readonly (string Name, string Material, int FirstObject)[] OwnerSetsOfDecember =
    [
        ("Royal Armor", "Plate", 4842), ("Silver Armor", "Plate", 4847), ("Royal Chain", "Chain", 4852),
        ("Royal Leather", "Leather", 4857), ("Regal Mage Cloth", "Cloth", 4862), ("Royal Guard Plate", "Plate", 4867),
        ("Royal Guard Chain", "Chain", 4872), ("Royal Guard Cloth", "Cloth", 4877), ("Royal Studded Leather", "Studded", 4882),
        ("Royal Reinforced Leather", "Reinforced", 4887), ("Royal Scale Armor", "Scale", 4892),
    ];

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
        foreach (SetRow helm in Workspace.List.Rows.Where(row => row.Helm != null)) expected.Add($"{helm.Model};{helm.Name};helm");
        string[] lines = OwnerLooks.Generate(Workspace.List).TrimEnd('\n').Split('\n');
        Assert.That(lines, Is.EqualTo(expected));
        var ids = lines.Skip(1).Select(line => int.Parse(line.Split(';')[0])).ToHashSet();
        Assert.That(Enumerable.Range(4842, 55).All(ids.Contains), Is.True, "the 55 pieces the server offered in December");
    }

    [Test]
    public void EveryThingOfTheOwnerHasItsStockShapeAndItsPictures()
    {
        Assert.Multiple(() =>
        {
            foreach (SetRow row in Workspace.List.Rows)
            {
                Assert.That(Workspace.Data.Objects.Rows.ContainsKey(row.Like), Is.True, $"{row.Name}: shaped as {row.Like}");
                Assert.That(Workspace.List.Rows.Any(other => other.Model == row.Like), Is.False, $"{row.Name}: a stock thing");
            }
            foreach (ArmorSet set in Workspace.OwnerSets())
                foreach (ArmorTexture texture in set.Textures)
                    if (Workspace.TryOwnerTexture(texture.Texture) is { } dds)
                        Assert.That((Dds.Width(dds), Dds.Height(dds)), Is.EqualTo(Workspace.GameSize(texture)), texture.Texture);
        });
        // Owner 2026-12-12: a lost texture is reported, not a failure, so the studio that puts it back can install.
        var missing = Workspace.List.Rows.SelectMany(row => row.Pictures).Select(p => p.Picture).Distinct().Where(p => Workspace.TryOwnerTexture(p) == null).ToArray();
        if (missing.Length > 0) Assert.Warn($"Missing (load their pictures in Armor Set Studio): {string.Join(", ", missing)}");
    }

    [Test]
    public void ANewSetTakesTheNextNumbersAndTheMaterialsShapes()
    {
        var plan = ArmorCatalog.PlanNewSet(Workspace.Data, Workspace.List, "Dragon Test Plate", ArmorCatalog.Materials[0]);
        int next = Math.Max(Workspace.Data.Objects.MaxId, Workspace.List.MaxModel) + 1;
        Assert.Multiple(() =>
        {
            Assert.That(plan.Pieces.Select(p => p.ObjectId), Is.EqualTo(Enumerable.Range(next, 5)));
            Assert.That(plan.Rows.Select(r => r.Like), Is.EqualTo(new[] { 46, 47, 48, 49, 50 }));
            Assert.That(plan.Rows[0].Name, Is.EqualTo("Dragon Test Plate Breast"));
            Assert.That(plan.Rows[0].Pictures, Is.EqualTo(new[] { ("man", "cata_dragontestplate_pltbody01_03_m"), ("woman", "cata_dragontestplate_pltbody01_03_f") }));
            Assert.That(plan.Rows.Skip(1).Select(r => r.Pictures.Single().Part), Is.EqualTo(new[] { "legs", "arms", "gloves", "boots" }));
            Assert.That(plan.Textures.Select(t => t.Column), Is.EqualTo(ArmorCatalog.CataColumns));
            Assert.That(plan.Textures.Select(t => t.StockTexture),
                Is.EqualTo(new[] { "pltbody01_03_m", "pltbody01_03_f", "ctharms01_plt03", "pltgloves01_03", "cthlegs01_plt03", "pltboots01_03" }));
        });
    }

    [Test]
    public void AUsedNameIsRefused()
    {
        void Refused(string name) =>
            Assert.Throws<ArgumentException>(() => ArmorCatalog.PlanNewSet(Workspace.Data, Workspace.List, name, ArmorCatalog.Materials[1]), name);
        Refused(SetOf(4852).Name);
        Refused(SetOf(4867).Name.ToLowerInvariant());
        Refused("Royal");   // its textures would be cata_royal_..., which exist
    }

    [Test]
    public void EveryMaterialCoversTheSixColumnsAndHasItsTemplates()
    {
        foreach (ArmorMaterial material in ArmorCatalog.Materials)
        {
            var plan = ArmorCatalog.PlanNewSet(Workspace.Data, Workspace.List, $"Template Check {material.Name}", material);
            var template = Workspace.Template(plan.Textures, current: false);
            Assert.That(template.Select(t => t.FileName), Is.EqualTo(plan.Textures.Select(t => $"{t.Texture}.png")), material.Name);
            for (int i = 0; i < template.Count; i++)
                Assert.That((template[i].Image.Width, template[i].Image.Height), Is.EqualTo(Workspace.GameSize(plan.Textures[i])));
        }
    }

    private static IEnumerable<string> Lines(SetList list) => System.Text.Encoding.ASCII.GetString(list.Write()).Split('\n');

    [Test]
    public void ANewSetAddsItsRowsAndTexturesAndKeepsEverythingElse()
    {
        var plan = ArmorCatalog.PlanNewSet(Workspace.Data, Workspace.List, "Dragon Test Plate", ArmorCatalog.Materials[0]);
        var paintings = Workspace.Template(plan.Textures, current: false).ToDictionary(t => t.FileName[..^4], t => t.Image);
        ArmorChange change = Workspace.BuildNewSet(plan, paintings);
        SetList after = SetList.Read(change.Files[^1].Bytes);
        Assert.Multiple(() =>
        {
            Assert.That(change.Files.Select(f => f.FileName), Is.EqualTo(plan.Textures.Select(t => $"{t.Texture}.dds").Append(SetList.FileName)), "the list last");
            foreach (var (name, bytes) in change.Files.SkipLast(1)) Assert.That(bytes, Is.EqualTo(Dds.EncodeDxt1(paintings[name[..^4]])), name);
            Assert.That(ArmorCatalog.OwnerSets(after).Single(s => s.Name == "Dragon Test Plate").Material, Is.EqualTo("Plate"));
            Assert.That(Lines(Workspace.List).Except(Lines(after)), Is.Empty, "the other rows stay");
            Assert.That(after.Rows, Has.Count.EqualTo(Workspace.List.Rows.Count + 5));
        });
        paintings.Remove(plan.Textures[0].Texture);
        Assert.Throws<ArgumentException>(() => Workspace.BuildNewSet(plan, paintings), "all six pictures are needed");
    }

    [Test]
    public void AnEditWritesOnlyTheGivenTexturesOfTheSet()
    {
        ArmorSet set = SetOf(4867);
        ArmorTexture arms = set.Textures.Single(t => t.Column == 68);
        var (width, height) = Workspace.GameSize(arms);
        var painting = new RgbImage(width * 2, height * 2);   // painted larger: it gets the game's size
        Array.Fill(painting.Pixels, (byte)90);
        ArmorChange change = Workspace.BuildEdit(set, new Dictionary<string, RgbImage> { [arms.Texture] = painting });
        Assert.That(change.Files.Select(f => f.FileName), Is.EqualTo(new[] { $"{arms.Texture}.dds" }), "the list is not touched");
        Assert.That((Dds.Width(change.Files[0].Bytes), Dds.Height(change.Files[0].Bytes)), Is.EqualTo((width, height)));
        Assert.That(change.List, Is.SameAs(Workspace.List));
    }

    [Test]
    public void AnEditRefusesATextureOfAnotherSet()
    {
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
        Assert.That(change.Files.Select(f => f.FileName), Is.EqualTo(new[] { SetList.FileName }));
        SetList after = SetList.Read(change.Files[0].Bytes);
        ArmorSet renamed = ArmorCatalog.OwnerSets(after).Single(s => s.Pieces[0].ObjectId == 4872);
        Assert.Multiple(() =>
        {
            Assert.That(change.Textures, Is.Empty);
            Assert.That(Lines(after).Except(Lines(Workspace.List)).Count(), Is.EqualTo(5));
            Assert.That(renamed.Name, Is.EqualTo("Renamed Test Set"));
            Assert.That(renamed.Pieces, Is.EqualTo(set.Pieces));
            Assert.That(renamed.Textures, Is.EqualTo(set.Textures), "the textures keep their names");
            Assert.That(ArmorCatalog.OwnerSets(after).Any(s => s.Name == set.Name), Is.False);
            // The stock table still has the old name: it is free again all the same.
            Assert.DoesNotThrow(() => ArmorCatalog.Rename(Workspace.Data, after, renamed, set.Name));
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
        SetList after = Workspace.BuildRename(set, set.Name.ToUpperInvariant()).List;
        Assert.That(ArmorCatalog.OwnerSets(after).Single(s => s.Pieces[0].ObjectId == 4872).Name, Is.EqualTo(set.Name.ToUpperInvariant()));
    }

    // ----- old reads and missing textures (owner 2026-12-12: an edit from an old window lost the textures of a newer set)

    [Test]
    public void AWorkspaceSeesTheFilesChangedOnDiskSinceItReadThem()
    {
        string client = Path.Combine(Path.GetTempPath(), "armorset-client-" + Guid.NewGuid().ToString("N"));
        string sets = Path.Combine(client, ArmorWorkspace.SetsFolder), texture = SetOf(4867).Textures[0].Texture;
        try
        {
            Directory.CreateDirectory(Path.Combine(client, "app"));
            Directory.CreateDirectory(sets);
            File.Copy(Path.Combine(Client, "app", ArmorWorkspace.GameDataPath), Path.Combine(client, "app", ArmorWorkspace.GameDataPath));
            File.WriteAllBytes(Path.Combine(sets, SetList.FileName), Workspace.List.Write());
            var workspace = new ArmorWorkspace(client);
            Assert.That(workspace.ChangedOnDisk(), Is.Empty);
            Assert.That(workspace.TryOwnerTexture(texture), Is.Null, "a missing texture is told, not a failure");
            Assert.Throws<FileNotFoundException>(() => workspace.OwnerTexture(texture));
            Assert.That(workspace.ChangedOnDisk(), Is.Empty);
            File.WriteAllBytes(Path.Combine(sets, $"{texture}.dds"), [1]);
            Assert.That(workspace.ChangedOnDisk(), Is.EqualTo(new[] { $"{texture}.dds" }), "it came back");
            File.AppendAllText(Path.Combine(sets, SetList.FileName), "x");
            Assert.That(workspace.ChangedOnDisk(), Is.EqualTo(new[] { $"{texture}.dds", SetList.FileName }.OrderBy(p => p, StringComparer.Ordinal)));
            File.Delete(Path.Combine(sets, SetList.FileName));
            Assert.Throws<FileNotFoundException>(() => _ = new ArmorWorkspace(client));
        }
        finally { Directory.Delete(client, true); }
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
        HelmPlan plan = HelmCatalog.PlanNewLook(Workspace.Data, Workspace.List, "Test Studio Helm", Classic, shapes);
        var (width, height) = Workspace.HelmGameSize(Classic);
        var painting = new RgbImage(width, height);
        Array.Fill(painting.Pixels, (byte)120);
        return (plan, painting, Workspace.BuildNewHelm(plan, painting));
    }

    [Test]
    public void ANewHelmLookOnlyAddsItsRowsAndItsTexture()
    {
        var (plan, painting, change) = NewTestLook(62, 93);
        Assert.That(change.Files.Select(f => f.FileName), Is.EqualTo(new[] { "helm_teststudiohelm.dds", SetList.FileName }));
        SetList after = SetList.Read(change.Files[1].Bytes);
        int next = Math.Max(Workspace.Data.Objects.MaxId, Workspace.List.MaxModel) + 1;
        Assert.Multiple(() =>
        {
            Assert.That(plan.Pieces.Select(p => p.ObjectId), Is.EqualTo(new[] { next, next + 1 }));
            Assert.That(plan.Rows.Select(r => r.Like), Is.EqualTo(new[] { 62, 93 }));
            Assert.That(plan.Rows[0].Name, Is.EqualTo("Test Studio Helm Helm - Albion Leather Helm 1"));
            Assert.That(change.Files[0].Bytes, Is.EqualTo(Dds.EncodeDxt1(painting)));
            Assert.That(Lines(Workspace.List).Except(Lines(after)), Is.Empty, "the other rows stay");
            HelmLook look = HelmCatalog.OwnerHelms(Workspace.Data, after).Single(l => l.Name == "Test Studio Helm");
            Assert.That(look.Layout, Is.EqualTo(Classic));
            Assert.That(look.Pieces, Is.EqualTo(plan.Pieces));
            Assert.That(ArmorCatalog.OwnerSets(after).Count, Is.EqualTo(Workspace.OwnerSets().Count), "the sets do not change");
            string looks = OwnerLooks.Generate(after);
            foreach (HelmPiece piece in plan.Pieces) Assert.That(looks, Does.Contain($"\n{piece.ObjectId};{piece.Name};helm\n"));
        });
    }

    [Test]
    public void AHelmLookTakesMoreShapesAPictureAndARename()
    {
        var (_, painting, change) = NewTestLook(62);
        GameData data = Workspace.Data;
        SetList list = change.List;
        HelmLook look = HelmCatalog.OwnerHelms(data, list).Single(l => l.Name == "Test Studio Helm");
        var shapes = HelmCatalog.Shapes(data, Classic);
        Assert.Throws<ArgumentException>(() => HelmCatalog.PlanAddShapes(data, list, look, shapes.Where(s => s.StockObjectId == 62).ToArray()), "a shape made already");
        list = list.With(HelmCatalog.PlanAddShapes(data, list, look, shapes.Where(s => s.StockObjectId is 93 or 335).ToArray()).Rows);
        look = HelmCatalog.OwnerHelms(data, list).Single(l => l.Name == "Test Studio Helm");
        Assert.That(look.Pieces, Has.Count.EqualTo(3));
        Assert.Throws<ArgumentException>(() => HelmCatalog.Rename(data, list, look, "Test Studio Helm"), "same name");
        Assert.Throws<ArgumentException>(() => HelmCatalog.Rename(data, list, look, "x"), "bad name");
        HelmLook renamed = HelmCatalog.OwnerHelms(data, HelmCatalog.Rename(data, list, look, "Renamed Studio")).Single(l => l.Texture == look.Texture);
        ArmorChange edit = Workspace.BuildHelmEdit(look, painting, []);
        Assert.Multiple(() =>
        {
            Assert.That(renamed.Name, Is.EqualTo("Renamed Studio"));
            Assert.That(renamed.Pieces.Select(p => p.Name), Has.All.StartWith("Renamed Studio Helm - "));
            Assert.That(edit.Files.Select(f => f.FileName), Is.EqualTo(new[] { "helm_teststudiohelm.dds" }), "no new shape: the list is not written");
            Assert.Throws<ArgumentException>(() => Workspace.BuildHelmEdit(look, null, []), "nothing to change");
        });
    }

    [Test]
    public void ABadHelmLookIsRefused()
    {
        var classic = Workspace.HelmShapes(Classic);
        var toa = Workspace.HelmShapes(Toa);
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentException>(() => HelmCatalog.PlanNewLook(Workspace.Data, Workspace.List, "x", Classic, classic.Take(1).ToArray()), "bad name");
            Assert.Throws<ArgumentException>(() => HelmCatalog.PlanNewLook(Workspace.Data, Workspace.List, "Good Helm", Classic, []), "no shape");
            Assert.Throws<ArgumentException>(() => HelmCatalog.PlanNewLook(Workspace.Data, Workspace.List, "Good Helm", Classic, toa.Take(1).ToArray()), "a shape of another layout");
        });
    }
}
