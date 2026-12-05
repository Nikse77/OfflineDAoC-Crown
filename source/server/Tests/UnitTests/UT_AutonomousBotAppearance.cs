using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-05: the Yule helmet setting is presentation only. It replaces the model sent to the client;
    /// companions use their class hat or hood when the setting is off.
    /// </summary>
    [TestFixture]
    public sealed class UT_AutonomousBotAppearance
    {
        [TestCase(eRealm.Albion, 4813)]
        [TestCase(eRealm.Hibernia, 4815)]
        [TestCase(eRealm.Midgard, 4814)]
        public void TheYuleHatIsTheOneOfTheLivingRealm(eRealm realm, int expected)
        {
            Assert.That(AutonomousBotAppearance.TryYuleHat(realm, out ushort model), Is.True);
            Assert.That(model, Is.EqualTo(expected));
            Assert.That(AutonomousBotAppearance.ShownHelmetModel(true, realm, isPlayer: false, isCompanion: false,
                eCharacterClass.Unknown, 999), Is.EqualTo(expected));
        }

        [Test]
        public void PlayersAndTheSettingOffKeepTheWornModel()
        {
            Assert.That(AutonomousBotAppearance.ShownHelmetModel(true, eRealm.Albion, isPlayer: true, isCompanion: false,
                eCharacterClass.Wizard, 999), Is.EqualTo(999));
            Assert.That(AutonomousBotAppearance.ShownHelmetModel(false, eRealm.Albion, isPlayer: false, isCompanion: false,
                eCharacterClass.Wizard, 999), Is.EqualTo(999));
        }

        [TestCase(eRealm.Albion, eCharacterClass.Wizard, 1278)]
        [TestCase(eRealm.Hibernia, eCharacterClass.Eldritch, 1279)]
        [TestCase(eRealm.Midgard, eCharacterClass.Runemaster, 1280)]
        public void ACompanionClothCasterWearsItsWizardHatEvenWithoutAHelmetSetting(eRealm realm,
            eCharacterClass characterClass, int expected)
        {
            Assert.That(AutonomousBotAppearance.ShownHelmetModel(false, realm, isPlayer: false, isCompanion: true,
                characterClass, 999), Is.EqualTo(expected));
        }

        [Test]
        public void TheYuleSettingWinsForACompanionCaster()
        {
            Assert.That(AutonomousBotAppearance.ShownHelmetModel(true, eRealm.Albion, isPlayer: false, isCompanion: true,
                eCharacterClass.Wizard, 999), Is.EqualTo(AutonomousBotAppearance.YuleHatAlbion));
        }

        [Test]
        public void ACompanionHealerShowsTheHoodOnlyWithACloakAndTheSettingOff()
        {
            Assert.That(AutonomousBotAppearance.ShownHelmetModel(false, eRealm.Albion, isPlayer: false,
                isCompanion: true, eCharacterClass.Cleric, 999), Is.EqualTo(999));
            Assert.That(AutonomousBotAppearance.CloakHoodUp(false, false, true, eCharacterClass.Cleric, true), Is.True);
            Assert.That(AutonomousBotAppearance.CloakHoodUp(false, false, true, eCharacterClass.Cleric, false), Is.False);
            Assert.That(AutonomousBotAppearance.CloakHoodUp(false, true, true, eCharacterClass.Cleric, true), Is.False);
            Assert.That(AutonomousBotAppearance.CloakHoodUp(false, false, false, eCharacterClass.Cleric, true), Is.False);
        }

        [Test]
        public void TheClothCasterAndHealerSetsAreExplicit()
        {
            Assert.Multiple(() =>
            {
                foreach (eCharacterClass caster in new[]
                         {
                             eCharacterClass.Cabalist, eCharacterClass.Heretic, eCharacterClass.Necromancer,
                             eCharacterClass.Sorcerer, eCharacterClass.Theurgist, eCharacterClass.Wizard,
                             eCharacterClass.Bonedancer, eCharacterClass.Runemaster, eCharacterClass.Spiritmaster,
                             eCharacterClass.Warlock, eCharacterClass.Animist, eCharacterClass.Bainshee,
                             eCharacterClass.Eldritch, eCharacterClass.Enchanter, eCharacterClass.Mentalist,
                         })
                    Assert.That(AutonomousBotAppearance.IsClothCaster(caster), Is.True, caster.ToString());

                foreach (eCharacterClass healer in new[]
                         {
                             eCharacterClass.Cleric, eCharacterClass.Friar, eCharacterClass.Druid,
                             eCharacterClass.Warden, eCharacterClass.Healer, eCharacterClass.Shaman, eCharacterClass.Bard,
                         })
                    Assert.That(AutonomousBotAppearance.IsHealer(healer), Is.True, healer.ToString());
            });
        }
    }
}
