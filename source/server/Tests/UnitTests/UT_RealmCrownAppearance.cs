using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    [NonParallelizable]
    public class UT_RealmCrownAppearance
    {
        private EpicTestServerScope _server;

        [SetUp]
        public void SetUp() => _server = new EpicTestServerScope();

        [TearDown]
        public void TearDown() => _server?.Dispose();

        private static DbInventoryItem Item(int slot, int model, int color = 0, int emblem = 0,
            int effect = 0, byte extension = 0) =>
            new()
            {
                SlotPosition = slot,
                Model = model,
                Color = color,
                Emblem = emblem,
                Effect = effect,
                Extension = extension,
            };

        private static GameBot NonKingBot() =>
            (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));

        [Test]
        public void RoyalModelIsZeroForWeaponsShieldAndCloak()
        {
            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                foreach (int slot in new[]
                         {
                             Slot.RIGHTHAND, Slot.LEFTHAND, Slot.TWOHAND, Slot.RANGED, Slot.SHIELD, Slot.CLOAK,
                         })
                {
                    Assert.That(RealmCrownAppearance.RoyalModel(realm, slot, false), Is.Zero,
                        $"{realm} slot {slot}");
                    Assert.That(RealmCrownAppearance.RoyalModel(realm, slot, true), Is.Zero,
                        $"{realm} slot {slot} with High King");
                }
            }
        }

        [Test]
        public void GoldSetUsesTheRealmCrownAndTheRoyalArmor()
        {
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Albion, Slot.HELM, false), Is.EqualTo(4836));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Hibernia, Slot.HELM, false), Is.EqualTo(4837));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Midgard, Slot.HELM, false), Is.EqualTo(4838));

            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Albion, Slot.TORSO, false), Is.EqualTo(4842));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Albion, Slot.LEGS, false), Is.EqualTo(4843));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Albion, Slot.ARMS, false), Is.EqualTo(4844));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Albion, Slot.HANDS, false), Is.EqualTo(4845));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Albion, Slot.FEET, false), Is.EqualTo(4846));

            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Midgard, Slot.TORSO, false), Is.EqualTo(4934));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Midgard, Slot.LEGS, false), Is.EqualTo(4935));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Midgard, Slot.ARMS, false), Is.EqualTo(4936));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Midgard, Slot.HANDS, false), Is.EqualTo(4937));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Midgard, Slot.FEET, false), Is.EqualTo(4938));

            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Hibernia, Slot.TORSO, false), Is.EqualTo(4944));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Hibernia, Slot.LEGS, false), Is.EqualTo(4945));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Hibernia, Slot.ARMS, false), Is.EqualTo(4946));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Hibernia, Slot.HANDS, false), Is.EqualTo(4947));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Hibernia, Slot.FEET, false), Is.EqualTo(4948));
        }

        [Test]
        public void SilverSetUsesTheRealmCrownAndTheSilverArmor()
        {
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Albion, Slot.HELM, true), Is.EqualTo(4839));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Hibernia, Slot.HELM, true), Is.EqualTo(4840));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Midgard, Slot.HELM, true), Is.EqualTo(4841));

            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Albion, Slot.TORSO, true), Is.EqualTo(4847));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Albion, Slot.LEGS, true), Is.EqualTo(4848));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Albion, Slot.ARMS, true), Is.EqualTo(4849));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Albion, Slot.HANDS, true), Is.EqualTo(4850));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Albion, Slot.FEET, true), Is.EqualTo(4851));

            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Midgard, Slot.TORSO, true), Is.EqualTo(4939));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Midgard, Slot.LEGS, true), Is.EqualTo(4940));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Midgard, Slot.ARMS, true), Is.EqualTo(4941));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Midgard, Slot.HANDS, true), Is.EqualTo(4942));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Midgard, Slot.FEET, true), Is.EqualTo(4943));

            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Hibernia, Slot.TORSO, true), Is.EqualTo(4949));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Hibernia, Slot.LEGS, true), Is.EqualTo(4950));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Hibernia, Slot.ARMS, true), Is.EqualTo(4951));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Hibernia, Slot.HANDS, true), Is.EqualTo(4952));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Hibernia, Slot.FEET, true), Is.EqualTo(4953));
        }

        [Test]
        public void HighKingInAnotherRealmLeavesTheGoldSet()
        {
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Albion, Slot.TORSO, false), Is.EqualTo(4842));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Midgard, Slot.TORSO, false), Is.EqualTo(4934));
            Assert.That(RealmCrownAppearance.RoyalModel(eRealm.Hibernia, Slot.TORSO, false), Is.EqualTo(4944));
        }

        [Test]
        public void RoyalExtensionIsZeroForTheCrownAndPlateOneForTheArmor()
        {
            Assert.That(RealmCrownAppearance.RoyalExtension(Slot.HELM), Is.Zero);
            Assert.That(RealmCrownAppearance.RoyalExtension(Slot.TORSO), Is.EqualTo(1));
            Assert.That(RealmCrownAppearance.RoyalExtension(Slot.LEGS), Is.EqualTo(1));
            Assert.That(RealmCrownAppearance.RoyalExtension(Slot.ARMS), Is.EqualTo(1));
            Assert.That(RealmCrownAppearance.RoyalExtension(Slot.HANDS), Is.EqualTo(1));
            Assert.That(RealmCrownAppearance.RoyalExtension(Slot.FEET), Is.EqualTo(1));
        }

        [Test]
        public void ANonKingBotKeepsTheAppearanceItHasToday()
        {
            GameBot bot = NonKingBot();
            var item = Item(Slot.TORSO, 1234, color: 7, emblem: 11, effect: 44, extension: 3);

            Assert.That(AutonomousBotGuilds.ModelShown(bot, item), Is.EqualTo(1234));
            Assert.That(AutonomousBotGuilds.Texture(bot, item), Is.EqualTo(11));
            Assert.That(AutonomousBotGuilds.EffectShown(bot, item), Is.EqualTo(44));
            Assert.That(AutonomousBotAppearance.VisibleExtension(bot, item), Is.EqualTo(3));

            Assert.That(item.Model, Is.EqualTo(1234));
            Assert.That(item.Color, Is.EqualTo(7));
            Assert.That(item.Emblem, Is.EqualTo(11));
            Assert.That(item.Effect, Is.EqualTo(44));
            Assert.That(item.Extension, Is.EqualTo(3));
        }

        [Test]
        public void ANonKingBotCloakStillUsesTheBotCloakModel()
        {
            GameBot bot = NonKingBot();
            var cloak = Item(Slot.CLOAK, 1727, color: 7, emblem: 1234);

            Assert.That(AutonomousBotGuilds.ModelShown(bot, cloak),
                Is.EqualTo(AutonomousBotGuilds.BotCloakModel));
            Assert.That(AutonomousBotGuilds.Texture(bot, cloak), Is.EqualTo(1234));
        }
    }
}
