using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_ArmoryReskinCatalog
{
    private static ArmoryReskinCatalog.Choice C(int model, string name, string category) => new(model, name, category);

    private static IReadOnlyList<ArmoryReskinCatalog.Choice> RealLooks() =>
        ArmoryReskinCatalog.Parse(ModelShowcaseCatalog.ReadResource(ArmoryReskinCatalog.LooksResource));

    /// <summary>
    /// Owner 2026-12-12: the owner's eleven armor sets as they stood in December, now only in runtime\data\armor_set_looks.csv
    /// (written by Armor Set Studio): five pieces each, Breast/Legs/Arms/Gloves/Boots from the set's first model.
    /// </summary>
    public static readonly IReadOnlyList<ArmoryReskinCatalog.Choice> OwnerArmorLooksOfDecember =
        new (string Name, int First)[]
        {
            ("Royal Armor", 4842), ("Silver Armor", 4847), ("Royal Chain", 4852), ("Royal Leather", 4857), ("Regal Mage Cloth", 4862),
            ("Royal Guard Plate", 4867), ("Royal Guard Chain", 4872), ("Royal Guard Cloth", 4877), ("Royal Studded Leather", 4882),
            ("Royal Reinforced Leather", 4887), ("Royal Scale Armor", 4892),
        }.SelectMany(set => new[] { ("Breast", "torso"), ("Legs", "legs"), ("Arms", "arms"), ("Gloves", "hands"), ("Boots", "feet") }
            .Select((piece, i) => new ArmoryReskinCatalog.Choice(set.First + i, $"{set.Name} {piece.Item1}", piece.Item2))).ToArray();

    private static IReadOnlyList<ArmoryReskinCatalog.Choice> LooksWithTheOwnersSets() =>
        ArmoryReskinCatalog.Merge(RealLooks(), OwnerArmorLooksOfDecember);

    [Test]
    public void ParseReadsTheRowsAndSkipsTheHeaderAndTheBrokenOnes()
    {
        var choices = ArmoryReskinCatalog.Parse(new[] { "id;name;category", "7;Egg shield;shield", "x;Bad;shield", "8;;helm", "9;Yule Hat -Alb;HELM", "", "10;Short" });

        Assert.That(choices.Select(c => (c.Model, c.Name, c.Category)),
            Is.EqualTo(new[] { (7, "Egg shield", "shield"), (9, "Yule Hat -Alb", "helm") }));
    }

    [TestCase("Eldritch Epic Staff", "staff")]
    [TestCase("Eldritch Epic Staff DF", "staff")]
    [TestCase("Hero Epic Large Blade", "2h-slash")]
    [TestCase("Hero Epic Large Pierce DF", "2h-thrust")]
    [TestCase("Champion Epic Crush -DF", "crush")]
    [TestCase("Champion Epic Two Handed Slash -DF", "2h-slash")]
    [TestCase("Savage Epic Two Handed Hammer", "2h-crush")]
    [TestCase("Savage Epic Sword", "slash")]
    [TestCase("Hero Epic Blunt", "crush")]
    [TestCase("Hero Epic Pierce", "thrust")]
    [TestCase("Thane Epic Axe DF", "axe")]
    [TestCase("Hero Epic Celtic 2H Spear", "celtic-spear")]
    [TestCase("Hero Epic Celtic Spear DF", "celtic-spear")]
    [TestCase("Bard Epic Harp", "instrument")]
    [TestCase("Bard Epic Flute DF", "instrument")]
    [TestCase("Ranger Epic Recurve Bow DF", "recurve")]
    [TestCase("Mauler Epic Hand to Hand Crush", "h2h-crush")]
    [TestCase("Savage Epic Vest", null)]
    [TestCase("Tower Shield", null)]
    [TestCase("", null)]
    [TestCase(null, null)]
    public void ALookIsOfTheKindItsNameSays(string name, string kind)
    {
        Assert.That(ArmoryReskinCatalog.KindOfLook(name), Is.EqualTo(kind));
    }

    [TestCase(eObjectType.Sword, Slot.RIGHTHAND, 2, "slash")]
    [TestCase(eObjectType.Sword, Slot.TWOHAND, 2, "2h-slash")]
    [TestCase(eObjectType.SlashingWeapon, Slot.RIGHTHAND, 2, "slash")]
    [TestCase(eObjectType.CrushingWeapon, Slot.LEFTHAND, 1, "crush")]
    [TestCase(eObjectType.Piercing, Slot.RIGHTHAND, 3, "thrust")]
    [TestCase(eObjectType.Axe, Slot.RIGHTHAND, 2, "axe")]
    [TestCase(eObjectType.LeftAxe, Slot.LEFTHAND, 2, "axe")]
    [TestCase(eObjectType.Hammer, Slot.TWOHAND, 1, "2h-crush")]
    [TestCase(eObjectType.Hammer, Slot.RIGHTHAND, 1, "crush")]
    [TestCase(eObjectType.TwoHandedWeapon, Slot.TWOHAND, 1, "2h-crush")]
    [TestCase(eObjectType.TwoHandedWeapon, Slot.TWOHAND, 3, "2h-thrust")]
    [TestCase(eObjectType.TwoHandedWeapon, Slot.TWOHAND, 14, null)]
    [TestCase(eObjectType.LargeWeapons, Slot.TWOHAND, 2, "2h-slash")]
    [TestCase(eObjectType.Blades, Slot.LEFTHAND, 2, "slash")]
    [TestCase(eObjectType.Staff, Slot.TWOHAND, 1, "staff")]
    [TestCase(eObjectType.Instrument, Slot.TWOHAND, 0, "instrument")]
    [TestCase(eObjectType.Cloth, Slot.TORSO, 0, null)]
    [TestCase(eObjectType.Arrow, Slot.RANGED, 0, null)]
    public void AWeaponIsOfTheKindOfItsObjectTypeWhateverTheHand(eObjectType objectType, int itemType, int typeDamage, string kind)
    {
        Assert.That(ArmoryReskinCatalog.KindOfItem((int)objectType, itemType, typeDamage), Is.EqualTo(kind));
    }

    [TestCase(eObjectType.Shield, Slot.LEFTHAND, ArmoryReskinCatalog.Shield)]
    [TestCase(eObjectType.Magical, Slot.CLOAK, ArmoryReskinCatalog.Cloak)]
    [TestCase(eObjectType.Cloth, Slot.CLOAK, ArmoryReskinCatalog.Cloak)]
    [TestCase(eObjectType.Plate, Slot.HELM, ArmoryReskinCatalog.Helm)]
    [TestCase(eObjectType.GenericArmor, Slot.HELM, ArmoryReskinCatalog.Helm)]
    [TestCase(eObjectType.Cloth, Slot.TORSO, ArmoryReskinCatalog.Torso)]
    [TestCase(eObjectType.Leather, Slot.ARMS, ArmoryReskinCatalog.Arms)]
    [TestCase(eObjectType.Studded, Slot.HANDS, ArmoryReskinCatalog.Hands)]
    [TestCase(eObjectType.Chain, Slot.LEGS, ArmoryReskinCatalog.Legs)]
    [TestCase(eObjectType.Plate, Slot.FEET, ArmoryReskinCatalog.Feet)]
    [TestCase(eObjectType.Magical, Slot.TORSO, ArmoryReskinCatalog.Torso)]
    [TestCase(eObjectType.Sword, Slot.RIGHTHAND, ArmoryReskinCatalog.Weapon)]
    [TestCase(eObjectType.Cloth, Slot.FOREARMS, null)]
    [TestCase(eObjectType.Cloth, Slot.WAIST, null)]
    [TestCase(eObjectType.Arrow, Slot.RANGED, null)]
    public void TheMasterWorksOnWeaponsShieldsHelmsCloaksAndArmorPieces(eObjectType objectType, int itemType, string category)
    {
        Assert.That(ArmoryReskinCatalog.CategoryOf((int)objectType, itemType, 2), Is.EqualTo(category));
    }

    [Test]
    public void AWeaponTakesTheLooksOfItsKindOnlyAndNeverItsOwnModel()
    {
        var choices = new[]
        {
            C(1, "Hero Epic Large Blunt", "weapon"),
            C(2, "Savage Epic Two Handed Hammer DF", "weapon"),
            C(3, "Savage Epic Hammer", "weapon"),
            C(4, "Savage Epic Two Handed Axe", "weapon"),
            C(5, "Egg shield", "shield"),
        };

        var looks = ArmoryReskinCatalog.Looks(choices, ArmoryReskinCatalog.Weapon, "2h-crush", currentModel: 2);

        Assert.That(looks.Select(look => look.Model), Is.EqualTo(new[] { 1 }));
        Assert.That(ArmoryReskinCatalog.Looks(choices, ArmoryReskinCatalog.Weapon, "2h-crush", currentModel: 99).Select(look => look.Model),
            Is.EqualTo(new[] { 1, 2 }), "ordered by name");
        Assert.That(ArmoryReskinCatalog.Looks(choices, ArmoryReskinCatalog.Weapon, null, currentModel: 0), Is.Empty);
    }

    [Test]
    public void ASlashWeaponTakesTheSlashLooksOfEveryRealmButAnAxeOnlyTheAxes()
    {
        var choices = new[]
        {
            C(1, "Paladin Epic Slash", "weapon"), C(2, "Savage Epic Sword", "weapon"), C(3, "Hero Epic Blade", "weapon"),
            C(4, "Savage Epic Axe", "weapon"), C(5, "Hero Epic Blunt", "weapon"), C(6, "Paladin Epic Two Handed Slash", "weapon"),
        };

        foreach (eObjectType objectType in new[] { eObjectType.SlashingWeapon, eObjectType.Sword, eObjectType.Blades })
        {
            string kind = ArmoryReskinCatalog.KindOfItem((int)objectType, Slot.RIGHTHAND, 2);
            Assert.That(ArmoryReskinCatalog.Looks(choices, ArmoryReskinCatalog.Weapon, kind, 0).Select(look => look.Model),
                Is.EquivalentTo(new[] { 1, 2, 3 }), objectType.ToString());
        }

        string axe = ArmoryReskinCatalog.KindOfItem((int)eObjectType.Axe, Slot.RIGHTHAND, 2);
        Assert.That(ArmoryReskinCatalog.Looks(choices, ArmoryReskinCatalog.Weapon, axe, 0).Select(look => look.Model), Is.EqualTo(new[] { 4 }));
    }

    [Test]
    public void AShieldAHelmAndACloakTakeEveryLookOfTheirCategory()
    {
        var choices = new[]
        {
            C(1, "Tower Shield", "shield"), C(2, "TOA_A_Shield_SmallAerusShield01", "shield"), C(3, "Egg shield", "shield"),
            C(4, "mask death01 (Alb)", "helm"), C(5, "cloak_paladin_Epic01", "cloak"),
        };

        Assert.That(ArmoryReskinCatalog.Looks(choices, ArmoryReskinCatalog.Shield, null, currentModel: 3).Select(look => look.Model),
            Is.EquivalentTo(new[] { 1, 2 }), "no split by size, and not the model it has");
        Assert.That(ArmoryReskinCatalog.Looks(choices, ArmoryReskinCatalog.Helm, null, currentModel: 0).Select(look => look.Model), Is.EqualTo(new[] { 4 }));
        Assert.That(ArmoryReskinCatalog.Looks(choices, ArmoryReskinCatalog.Cloak, null, currentModel: 0).Select(look => look.Model), Is.EqualTo(new[] { 5 }));
    }

    [TestCase(ArmoryReskinCatalog.Torso,
        4862, 4842, 4852, 4872, 4877, 4867, 4857, 4887, 4892, 4882, 4847)]
    [TestCase(ArmoryReskinCatalog.Legs,
        4863, 4843, 4853, 4873, 4878, 4868, 4858, 4888, 4893, 4883, 4848)]
    [TestCase(ArmoryReskinCatalog.Arms,
        4864, 4844, 4854, 4874, 4879, 4869, 4859, 4889, 4894, 4884, 4849)]
    [TestCase(ArmoryReskinCatalog.Hands,
        4865, 4845, 4855, 4875, 4880, 4870, 4860, 4890, 4895, 4885, 4850)]
    [TestCase(ArmoryReskinCatalog.Feet,
        4866, 4846, 4856, 4876, 4881, 4871, 4861, 4891, 4896, 4886, 4851)]
    public void EachArmorPieceOffersItsElevenLooksAndNeverItsCurrentModel(string category,
        int regalMage, int royalArmor, int royalChain, int royalGuardChain, int royalGuardCloth,
        int royalGuardPlate, int royalLeather, int royalReinforcedLeather, int royalScaleArmor,
        int royalStuddedLeather, int silverArmor)
    {
        var choices = LooksWithTheOwnersSets();
        int[] expected =
        {
            regalMage, royalArmor, royalChain, royalGuardChain, royalGuardCloth, royalGuardPlate,
            royalLeather, royalReinforcedLeather, royalScaleArmor, royalStuddedLeather, silverArmor,
        };

        Assert.That(ArmoryReskinCatalog.Looks(choices, category, null, currentModel: 0).Select(look => look.Model),
            Is.EqualTo(expected), "all eleven looks, ordered by name");

        foreach (int current in expected)
            Assert.That(ArmoryReskinCatalog.Looks(choices, category, null, currentModel: current).Select(look => look.Model),
                Is.EqualTo(expected.Where(model => model != current).ToArray()), $"the current model {current} is not offered");
    }

    [Test]
    public void TheListEmbeddedInTheServerHasTheWeaponsShieldsHelmsAndCloaksButNoArmorPiece()
    {
        var choices = RealLooks();

        foreach (string category in new[] { ArmoryReskinCatalog.Weapon, ArmoryReskinCatalog.Shield, ArmoryReskinCatalog.Helm, ArmoryReskinCatalog.Cloak })
            Assert.That(choices.Count(c => c.Category == category), Is.GreaterThan(0), category);
        // Owner 2026-12-12: the armor pieces are the owner's sets, only in the owner's file.
        foreach (string category in new[] { ArmoryReskinCatalog.Torso, ArmoryReskinCatalog.Arms, ArmoryReskinCatalog.Hands, ArmoryReskinCatalog.Legs, ArmoryReskinCatalog.Feet })
            Assert.That(choices.Count(c => c.Category == category), Is.Zero, category);
        Assert.That(choices.Select(c => c.Model).Distinct().Count(), Is.EqualTo(choices.Count), "one row per model");
    }

    [Test]
    public void TheOwnersLooksAreAddedOnceAndOnlyForArmorAndHelms()
    {
        var embedded = new[] { C(1, "Egg shield", "shield"), C(2, "Tower Shield", "shield") };
        var owner = new[]
        {
            C(10, "Dragon Plate Breast", "torso"), C(10, "Dragon Plate Breast again", "torso"), C(2, "Shield as armor", "torso"),
            C(11, "Dragon Sword", "weapon"), C(12, "Dragon Helm", "helm"), C(13, "Dragon Plate Boots", "feet"),
        };

        Assert.That(ArmoryReskinCatalog.Merge(embedded, owner).Select(c => (c.Model, c.Name)), Is.EqualTo(new[]
        {
            (1, "Egg shield"), (2, "Tower Shield"), (10, "Dragon Plate Breast"), (12, "Dragon Helm"), (13, "Dragon Plate Boots"),
        }));
        Assert.That(ArmoryReskinCatalog.Merge(embedded, Array.Empty<ArmoryReskinCatalog.Choice>()), Is.EqualTo(embedded));
    }

    [Test]
    public void TheOwnersFileLiesInTheDataFolderNextToTheServer() =>
        Assert.That(ArmoryReskinCatalog.OwnerLooksPath(@"C:\Game\runtime\server"), Is.EqualTo(@"C:\Game\runtime\data\armor_set_looks.csv"));

    private sealed class FakeFile
    {
        public (DateTime, long)? Stamp;
        public string[] Lines = Array.Empty<string>();
        public bool Fails;
        public ArmoryReskinLooks Looks(IReadOnlyList<ArmoryReskinCatalog.Choice> embedded) =>
            new(() => embedded, "owner.csv", _ => Stamp, _ => Fails ? throw new IOException("being written") : Lines);
    }

    [Test]
    public void WithoutTheOwnersFileTheEmbeddedLooksAreOffered()
    {
        var embedded = new[] { C(1, "Egg shield", "shield") };
        var file = new FakeFile();
        ArmoryReskinLooks looks = file.Looks(embedded);

        Assert.That(looks.Current(), Is.EqualTo(embedded));
        Assert.That(looks.Reads, Is.Zero);
    }

    [Test]
    public void TheOwnersFileIsReadAgainOnlyWhenItChanges()
    {
        var embedded = new[] { C(1, "Egg shield", "shield") };
        var file = new FakeFile { Stamp = (new DateTime(2026, 12, 12), 30), Lines = new[] { "id;name;category", "10;Dragon Plate Breast;torso" } };
        ArmoryReskinLooks looks = file.Looks(embedded);

        Assert.That(looks.Current().Select(c => c.Model), Is.EqualTo(new[] { 1, 10 }));
        Assert.That(looks.Current().Select(c => c.Model), Is.EqualTo(new[] { 1, 10 }));
        Assert.That(looks.Reads, Is.EqualTo(1), "same time and size: not read again");

        file.Stamp = (new DateTime(2026, 12, 12, 1, 0, 0), 60);
        file.Lines = new[] { "10;Dragon Plate Breast;torso", "15;Ice Plate Breast;torso" };
        Assert.That(looks.Current().Select(c => c.Model), Is.EqualTo(new[] { 1, 10, 15 }), "a new set is offered without a restart");
        Assert.That(looks.Reads, Is.EqualTo(2));

        file.Stamp = null;
        Assert.That(looks.Current(), Is.EqualTo(embedded), "the file was removed");
    }

    [Test]
    public void AFileThatCannotBeReadKeepsTheLastGoodLooksAndIsTriedAgain()
    {
        var embedded = new[] { C(1, "Egg shield", "shield") };
        var file = new FakeFile { Stamp = (new DateTime(2026, 12, 12), 30), Lines = new[] { "10;Dragon Plate Breast;torso" } };
        ArmoryReskinLooks looks = file.Looks(embedded);
        Assert.That(looks.Current().Select(c => c.Model), Is.EqualTo(new[] { 1, 10 }));

        file.Stamp = (new DateTime(2026, 12, 12, 2, 0, 0), 31);
        file.Fails = true;
        Assert.That(looks.Current().Select(c => c.Model), Is.EqualTo(new[] { 1, 10 }), "the last good list stays");
        Assert.That(looks.Current().Select(c => c.Model), Is.EqualTo(new[] { 1, 10 }));
        Assert.That(looks.Reads, Is.EqualTo(3), "tried again on every use until it reads");

        file.Fails = false;
        file.Lines = new[] { "10;Dragon Plate Breast;torso", "15;Ice Plate Breast;torso" };
        Assert.That(looks.Current().Select(c => c.Model), Is.EqualTo(new[] { 1, 10, 15 }));
    }

    [Test]
    public void AFirstReadThatFailsOffersTheEmbeddedLooks()
    {
        var embedded = new[] { C(1, "Egg shield", "shield") };
        var file = new FakeFile { Stamp = (new DateTime(2026, 12, 12), 30), Fails = true };
        Assert.That(file.Looks(embedded).Current(), Is.EqualTo(embedded));
    }

    [Test]
    public void OwnerRequestedArmoryLooksArePresentAndRemovedOnesAreAbsent()
    {
        var choices = RealLooks();

        foreach (int model in new[] { 4293, 4294, 4295, 1089, 1125, 1146, 1116, 1118, 1113, 1049 })
            Assert.That(choices.Any(c => c.Model == model && c.Category == ArmoryReskinCatalog.Shield), Is.True, $"shield {model}");
        foreach (int model in new[] { 1288, 1228, 2951, 1245, 3461, 1212, 1200, 2800, 4071, 4070, 4068, 1286, 1839, 1842,
                     4836, 4837, 4838, 4839, 4840, 4841 })
            Assert.That(choices.Any(c => c.Model == model && c.Category == ArmoryReskinCatalog.Helm), Is.True, $"helm {model}");
        Assert.That(choices.Any(c => c.Category == ArmoryReskinCatalog.Helm &&
            (c.Name.Contains("tentacled", StringComparison.OrdinalIgnoreCase) || c.Name.StartsWith("relic", StringComparison.OrdinalIgnoreCase))), Is.False);
        Assert.That(choices.Any(c => c.Model == 3310 && c.Category == ArmoryReskinCatalog.Weapon), Is.True, "Spirit Master Epic Staff");
        Assert.That(choices.Any(c => c.Name.StartsWith("Duplicate of", StringComparison.OrdinalIgnoreCase)), Is.False,
            "client duplicate rows are not looks");
    }

    [Test]
    public void OnlyTheEyeMasksAreOffered()
    {
        var choices = RealLooks();
        ArmoryReskinCatalog.Choice[] masks = choices
            .Where(c => c.Category == ArmoryReskinCatalog.Helm &&
                        c.Name.Contains("mask", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.That(masks.Select(c => c.Model), Is.EquivalentTo(new[] { 4653, 4654, 4655 }));
        Assert.That(masks.All(c => c.Name.StartsWith("eye mask", StringComparison.OrdinalIgnoreCase)), Is.True,
            "every remaining mask is one of the three realm eye masks");
    }

    [Test]
    public void TheRoyalCrownsAreOfferedPerRealmAndNeverTheCurrentModel()
    {
        var choices = RealLooks();
        int[] offered = ArmoryReskinCatalog.Looks(choices, ArmoryReskinCatalog.Helm, null, currentModel: 0)
            .Select(look => look.Model).ToArray();

        Assert.That(offered, Does.Contain(4836), "Royal Crown (Alb)");
        Assert.That(offered, Does.Contain(4837), "Royal Crown (Hib)");
        Assert.That(offered, Does.Contain(4838), "Royal Crown (Mid)");

        int[] onAlbCrown = ArmoryReskinCatalog.Looks(choices, ArmoryReskinCatalog.Helm, null, currentModel: 4836)
            .Select(look => look.Model).ToArray();

        Assert.That(onAlbCrown, Does.Not.Contain(4836), "the helm already has the Albion crown");
        Assert.That(onAlbCrown, Does.Contain(4837), "Royal Crown (Hib) stays available");
        Assert.That(onAlbCrown, Does.Contain(4838), "Royal Crown (Mid) stays available");
    }

    [Test]
    public void TheSilverCrownsAreOfferedPerRealmAndNeverTheCurrentModel()
    {
        var choices = RealLooks();
        int[] offered = ArmoryReskinCatalog.Looks(choices, ArmoryReskinCatalog.Helm, null, currentModel: 0)
            .Select(look => look.Model).ToArray();

        Assert.That(offered, Does.Contain(4839), "Silver Crown (Alb)");
        Assert.That(offered, Does.Contain(4840), "Silver Crown (Hib)");
        Assert.That(offered, Does.Contain(4841), "Silver Crown (Mid)");

        int[] onAlbCrown = ArmoryReskinCatalog.Looks(choices, ArmoryReskinCatalog.Helm, null, currentModel: 4839)
            .Select(look => look.Model).ToArray();

        Assert.That(onAlbCrown, Does.Not.Contain(4839), "the helm already has the Albion silver crown");
        Assert.That(onAlbCrown, Does.Contain(4840), "Silver Crown (Hib) stays available");
        Assert.That(onAlbCrown, Does.Contain(4841), "Silver Crown (Mid) stays available");
    }

    [Test]
    public void EveryWeaponLookOfTheListIsOfAKindSomeItemHas()
    {
        // A look no weapon could ever take would be offered to nobody: its kind must be one an item can have.
        var itemKinds = new HashSet<string>();
        for (int objectType = 1; objectType <= 45; objectType++)
            foreach (int itemType in new[] { Slot.RIGHTHAND, Slot.TWOHAND })
                for (int damage = 1; damage <= 3; damage++)
                    if (ArmoryReskinCatalog.KindOfItem(objectType, itemType, damage) is { } kind)
                        itemKinds.Add(kind);

        foreach (ArmoryReskinCatalog.Choice choice in RealLooks().Where(c => c.Category == ArmoryReskinCatalog.Weapon))
        {
            string kind = ArmoryReskinCatalog.KindOfLook(choice.Name);
            Assert.That(kind, Is.Not.Null, $"{choice.Name} ({choice.Model}) says no kind of weapon");
            Assert.That(itemKinds, Does.Contain(kind), $"{choice.Name} ({choice.Model}) is of kind {kind} that no item has");
        }
    }
}
