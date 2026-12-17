using System.Linq;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-06: temporary companions wear the Bounty Reskin armor looks and their realm tiara.
    /// The rules are pure: the item and its statistics are never changed.
    /// </summary>
    [TestFixture, NonParallelizable]
    public class UT_CompanionArmorAppearance
    {
        private EpicTestServerScope _server;

        [SetUp]
        public void SetUp() => _server = new EpicTestServerScope();

        [TearDown]
        public void TearDown() => _server?.Dispose();

        [TestCase(eObjectType.Plate, 4867, 4868, 4869, 4870, 4871)]
        [TestCase(eObjectType.Chain, 4872, 4873, 4874, 4875, 4876)]
        [TestCase(eObjectType.Reinforced, 4887, 4888, 4889, 4890, 4891)]
        [TestCase(eObjectType.Scale, 4892, 4893, 4894, 4895, 4896)]
        [TestCase(eObjectType.Leather, 4857, 4858, 4859, 4860, 4861)]
        [TestCase(eObjectType.Studded, 4882, 4883, 4884, 4885, 4886)]
        [TestCase(eObjectType.Cloth, 4877, 4878, 4879, 4880, 4881)]
        public void EachMaterialTakesItsBountyReskinSet(eObjectType armorType, int torso, int legs, int arms,
            int hands, int feet)
        {
            Assert.Multiple(() =>
            {
                Assert.That(CompanionArmorAppearance.ModelFor(armorType, Slot.TORSO), Is.EqualTo((ushort)torso));
                Assert.That(CompanionArmorAppearance.ModelFor(armorType, Slot.LEGS), Is.EqualTo((ushort)legs));
                Assert.That(CompanionArmorAppearance.ModelFor(armorType, Slot.ARMS), Is.EqualTo((ushort)arms));
                Assert.That(CompanionArmorAppearance.ModelFor(armorType, Slot.HANDS), Is.EqualTo((ushort)hands));
                Assert.That(CompanionArmorAppearance.ModelFor(armorType, Slot.FEET), Is.EqualTo((ushort)feet));
            });
        }

        [Test]
        public void OnlyMidgardChainCompanionsWearRoyalGuardChainMid()
        {
            Assert.Multiple(() =>
            {
                Assert.That(CompanionArmorAppearance.ModelFor(eObjectType.Chain, Slot.TORSO, eRealm.Midgard), Is.EqualTo((ushort)4897));
                Assert.That(CompanionArmorAppearance.ModelFor(eObjectType.Chain, Slot.LEGS, eRealm.Midgard), Is.EqualTo((ushort)4898));
                Assert.That(CompanionArmorAppearance.ModelFor(eObjectType.Chain, Slot.ARMS, eRealm.Midgard), Is.EqualTo((ushort)4899));
                Assert.That(CompanionArmorAppearance.ModelFor(eObjectType.Chain, Slot.HANDS, eRealm.Midgard), Is.EqualTo((ushort)4900));
                Assert.That(CompanionArmorAppearance.ModelFor(eObjectType.Chain, Slot.FEET, eRealm.Midgard), Is.EqualTo((ushort)4901));
                Assert.That(CompanionArmorAppearance.ModelFor(eObjectType.Chain, Slot.TORSO, eRealm.Albion), Is.EqualTo((ushort)4872));
                Assert.That(CompanionArmorAppearance.ModelFor(eObjectType.Chain, Slot.TORSO, eRealm.Hibernia), Is.EqualTo((ushort)4872));
                Assert.That(CompanionArmorAppearance.ModelFor(eObjectType.Chain, Slot.TORSO), Is.EqualTo((ushort)4872));
            });
        }

        [TestCase(eObjectType.Plate, "Royal Guard Plate")]
        [TestCase(eObjectType.Chain, "Royal Guard Chain")]
        [TestCase(eObjectType.Reinforced, "Royal Reinforced Leather")]
        [TestCase(eObjectType.Scale, "Royal Scale Armor")]
        [TestCase(eObjectType.Leather, "Royal Leather")]
        [TestCase(eObjectType.Studded, "Royal Studded Leather")]
        [TestCase(eObjectType.Cloth, "Royal Guard Cloth")]
        public void TheMappedModelsAreTheBountyReskinLooks(eObjectType armorType, string namePrefix)
        {
            // Owner 2026-12-12: the owner's sets are in runtime\data\armor_set_looks.csv now, not in the embedded list.
            var looks = ArmoryReskinCatalog.Merge(ArmoryReskinCatalog.Parse(ModelShowcaseCatalog.ReadResource(ArmoryReskinCatalog.LooksResource)),
                    UT_ArmoryReskinCatalog.OwnerArmorLooksOfDecember)
                .GroupBy(choice => choice.Model)
                .ToDictionary(group => group.Key, group => group.First());

            foreach (int slot in new[] { Slot.TORSO, Slot.LEGS, Slot.ARMS, Slot.HANDS, Slot.FEET })
            {
                int model = CompanionArmorAppearance.ModelFor(armorType, slot);
                Assert.That(looks.TryGetValue(model, out ArmoryReskinCatalog.Choice look), Is.True,
                    $"{model} is not in the Bounty Reskin list");
                Assert.That(look.Name, Does.StartWith(namePrefix), $"{model} {look.Name}");
            }
        }

        [Test]
        public void HelmetCloakJewelryAndWeaponsKeepTheirOwnModel()
        {
            foreach (int slot in new[]
                     {
                         Slot.HELM, Slot.CLOAK, Slot.NECK, Slot.WAIST, Slot.LEFTWRIST, Slot.RIGHTWRIST,
                         Slot.LEFTRING, Slot.RIGHTRING, Slot.MYTHICAL,
                         Slot.RIGHTHAND, Slot.LEFTHAND, Slot.TWOHAND, Slot.RANGED, Slot.SHIELD,
                     })
                Assert.That(CompanionArmorAppearance.ModelFor(eObjectType.Plate, slot), Is.Zero, $"slot {slot}");

            foreach (eObjectType type in new[]
                     {
                         eObjectType.GenericArmor, eObjectType.Magical, eObjectType.Shield,
                         eObjectType.Sword, eObjectType.Staff,
                     })
                Assert.That(CompanionArmorAppearance.ModelFor(type, Slot.TORSO), Is.Zero, type.ToString());
        }

        [Test]
        public void OnlyACompanionTakesTheNewLook()
        {
            var item = new DbInventoryItem
            {
                SlotPosition = Slot.TORSO,
                Object_Type = (int)eObjectType.Plate,
                Model = 1234,
            };

            Assert.That(CompanionArmorAppearance.ModelShown(null, item), Is.Zero);
            Assert.That(CompanionArmorAppearance.ModelShown(
                (GameLiving)RuntimeHelpers.GetUninitializedObject(typeof(DisplayModel)), item), Is.Zero,
                "the reskin reflection keeps the look it is showing");
            Assert.That(item.Model, Is.EqualTo(1234), "the item itself is not changed");
        }

        [Test]
        public void ANonCompanionKeepsTheExtensionItHas()
        {
            var bot = (GameLiving)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            var item = new DbInventoryItem
            {
                SlotPosition = Slot.TORSO,
                Object_Type = (int)eObjectType.Plate,
                Extension = 3,
            };

            Assert.That(RealmCrownAppearance.ExtensionShown(bot, item, 3), Is.EqualTo(3));
        }

        [Test]
        public void AnArmorPieceKeepsItsOwnExtension()
        {
            var item = new DbInventoryItem
            {
                SlotPosition = Slot.TORSO,
                Object_Type = (int)eObjectType.Plate,
                Extension = 3,
            };

            Assert.That(CompanionArmorAppearance.ExtensionShown(null, item, 3), Is.EqualTo(3),
                "the armor look changes the model only, like the Bounty Reskin Master");
        }

        [Test]
        public void TheTiaraIsTheCompanionsRealm()
        {
            Assert.That(CompanionArmorAppearance.TryTiara(false, true, eRealm.Albion,
                eCharacterClass.Warrior, hasCloak: false, out ushort albion), Is.True);
            Assert.That(albion, Is.EqualTo(CompanionArmorAppearance.TiaraAlbion));
            Assert.That(CompanionArmorAppearance.TryTiara(false, true, eRealm.Midgard,
                eCharacterClass.Warrior, hasCloak: false, out ushort midgard), Is.True);
            Assert.That(midgard, Is.EqualTo(CompanionArmorAppearance.TiaraMidgard));
            Assert.That(CompanionArmorAppearance.TryTiara(false, true, eRealm.Hibernia,
                eCharacterClass.Warrior, hasCloak: false, out ushort hibernia), Is.True);
            Assert.That(hibernia, Is.EqualTo(CompanionArmorAppearance.TiaraHibernia));
        }

        [Test]
        public void TheTiaraYieldsToTheYuleHatTheWizardHatAndTheHealersHood()
        {
            Assert.Multiple(() =>
            {
                Assert.That(CompanionArmorAppearance.TryTiara(true, true, eRealm.Albion,
                    eCharacterClass.Warrior, hasCloak: false, out _), Is.False, "the Yule hat wins");
                Assert.That(CompanionArmorAppearance.TryTiara(false, true, eRealm.Albion,
                    eCharacterClass.Wizard, hasCloak: false, out _), Is.False, "the wizard hat wins");
                Assert.That(CompanionArmorAppearance.TryTiara(false, true, eRealm.Albion,
                    eCharacterClass.Cleric, hasCloak: true, out _), Is.False, "the hood wins for a healer with a cloak");
                Assert.That(CompanionArmorAppearance.TryTiara(false, true, eRealm.Albion,
                    eCharacterClass.Cleric, hasCloak: false, out ushort cleric), Is.True,
                    "a healer without a cloak has no hood");
                Assert.That(cleric, Is.EqualTo(CompanionArmorAppearance.TiaraAlbion));
                Assert.That(CompanionArmorAppearance.TryTiara(false, false, eRealm.Albion,
                    eCharacterClass.Warrior, hasCloak: false, out _), Is.False, "not a companion");
                Assert.That(CompanionArmorAppearance.TryTiara(false, true, eRealm.None,
                    eCharacterClass.Warrior, hasCloak: false, out _), Is.False, "no realm, no tiara");
            });
        }

        [Test]
        public void ACompanionShowsTheTiaraOnlyWhenNoHatOrHoodTakesTheHead()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AutonomousBotAppearance.ShownHelmetModel(false, eRealm.Albion, isPlayer: false,
                    isCompanion: true, eCharacterClass.Warrior, 999, hasCloak: false),
                    Is.EqualTo(CompanionArmorAppearance.TiaraAlbion));
                Assert.That(AutonomousBotAppearance.ShownHelmetModel(false, eRealm.Hibernia, isPlayer: false,
                    isCompanion: true, eCharacterClass.Blademaster, 999, hasCloak: false),
                    Is.EqualTo(CompanionArmorAppearance.TiaraHibernia));
                Assert.That(AutonomousBotAppearance.ShownHelmetModel(false, eRealm.Albion, isPlayer: false,
                    isCompanion: true, eCharacterClass.Cleric, 999, hasCloak: true),
                    Is.EqualTo(999), "a healer with a cloak keeps its helmet under the hood");
                Assert.That(AutonomousBotAppearance.ShownHelmetModel(false, eRealm.Albion, isPlayer: false,
                    isCompanion: true, eCharacterClass.Wizard, 999, hasCloak: false),
                    Is.EqualTo(AutonomousBotAppearance.WizardHatAlbion));
                Assert.That(AutonomousBotAppearance.ShownHelmetModel(true, eRealm.Albion, isPlayer: false,
                    isCompanion: true, eCharacterClass.Warrior, 999, hasCloak: false),
                    Is.EqualTo(AutonomousBotAppearance.YuleHatAlbion));
                Assert.That(AutonomousBotAppearance.ShownHelmetModel(false, eRealm.Albion, isPlayer: true,
                    isCompanion: false, eCharacterClass.Warrior, 999, hasCloak: false), Is.EqualTo(999));
                Assert.That(AutonomousBotAppearance.ShownHelmetModel(false, eRealm.Albion, isPlayer: false,
                    isCompanion: false, eCharacterClass.Warrior, 999, hasCloak: false), Is.EqualTo(999));
            });
        }
    }
}
