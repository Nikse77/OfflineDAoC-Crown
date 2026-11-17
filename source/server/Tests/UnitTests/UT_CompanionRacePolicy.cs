using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-06: race and sex rules of the Albion companions.</summary>
    [TestFixture]
    public class UT_CompanionRacePolicy
    {
        private static eRace[] Allowed(eCharacterClass characterClass) =>
            CompanionRacePolicy.AllowedRaces(eRealm.Albion, characterClass,
                AutonomousBotIdentityGenerator.GetEligibleRaces(characterClass)).ToArray();

        [TestCase(eCharacterClass.Cleric)]
        [TestCase(eCharacterClass.Friar)]
        public void ClericsAndFriarsAreBritonFemales(eCharacterClass characterClass)
        {
            Assert.That(Allowed(characterClass), Is.EqualTo(new[] { eRace.Briton }));
            Assert.That(CompanionRacePolicy.RequiredGender(eRealm.Albion, characterClass), Is.EqualTo(eGender.Female));
        }

        [Test]
        public void ThePaladinIsABriton()
        {
            Assert.That(Allowed(eCharacterClass.Paladin), Is.EqualTo(new[] { eRace.Briton }));
            Assert.That(CompanionRacePolicy.RequiredGender(eRealm.Albion, eCharacterClass.Paladin), Is.Null);
        }

        [TestCase(eCharacterClass.Armsman)]
        [TestCase(eCharacterClass.Mercenary)]
        public void ArmsmenAndMercenariesAreBritonsOrHighlanders(eCharacterClass characterClass) =>
            Assert.That(Allowed(characterClass), Is.EquivalentTo(new[] { eRace.Briton, eRace.Highlander }));

        [Test]
        public void AnAvalonianIsAMageOrNothing()
        {
            foreach (var characterClass in AutonomousBotIdentityGenerator.GetEraClasses(eRealm.Albion))
            {
                bool mage = characterClass is eCharacterClass.Wizard or eCharacterClass.Sorcerer or eCharacterClass.Theurgist
                    or eCharacterClass.Cabalist or eCharacterClass.Necromancer;
                if (!mage) Assert.That(Allowed(characterClass), Does.Not.Contain(eRace.Avalonian), characterClass.ToString());
            }
            Assert.That(Allowed(eCharacterClass.Wizard), Does.Contain(eRace.Avalonian));
        }

        [TestCase(eCharacterClass.Warrior)]
        [TestCase(eCharacterClass.Thane)]
        [TestCase(eCharacterClass.Skald)]
        [TestCase(eCharacterClass.Shaman)]
        [TestCase(eCharacterClass.Bonedancer)]
        [TestCase(eCharacterClass.Berserker)]
        [TestCase(eCharacterClass.Savage)]
        public void NoMidgardCompanionIsATroll(eCharacterClass characterClass)
        {
            var eligible = AutonomousBotIdentityGenerator.GetEligibleRaces(characterClass);
            var allowed = CompanionRacePolicy.AllowedRaces(eRealm.Midgard, characterClass, eligible);
            Assert.That(allowed, Does.Not.Contain(eRace.Troll));
            Assert.That(allowed, Is.Not.Empty);
        }

        [Test]
        public void OtherRealmsAndOtherClassesKeepTheirOwnRaces()
        {
            var hibernia = AutonomousBotIdentityGenerator.GetEligibleRaces(eCharacterClass.Hero);
            Assert.That(CompanionRacePolicy.AllowedRaces(eRealm.Hibernia, eCharacterClass.Hero, hibernia), Is.EquivalentTo(hibernia));
            Assert.That(CompanionRacePolicy.RequiredGender(eRealm.Midgard, eCharacterClass.Healer), Is.Null);
            Assert.That(Allowed(eCharacterClass.Scout), Is.EquivalentTo(AutonomousBotIdentityGenerator.GetEligibleRaces(eCharacterClass.Scout)));
        }

        [Test]
        public void TheMinstrelIsABritonFemaleAndTheSorcererAnInconnuMale()
        {
            Assert.That(Allowed(eCharacterClass.Minstrel), Is.EqualTo(new[] { eRace.Briton }));
            Assert.That(CompanionRacePolicy.RequiredGender(eRealm.Albion, eCharacterClass.Minstrel), Is.EqualTo(eGender.Female));
            Assert.That(Allowed(eCharacterClass.Sorcerer), Is.EqualTo(new[] { eRace.Inconnu }));
            Assert.That(CompanionRacePolicy.RequiredGender(eRealm.Albion, eCharacterClass.Sorcerer), Is.EqualTo(eGender.Male));
        }

        [Test]
        public void EveryCompanionIsSmallAndTheGamebotsKeepTheirRange()
        {
            Assert.That((CompanionRacePolicy.SmallSizeMin, CompanionRacePolicy.SmallSizeMax), Is.EqualTo(((byte)45, (byte)50)));
            Assert.That(CompanionRacePolicy.AnySizeMax, Is.EqualTo((byte)60));
        }

        [Test]
        public void TheGeneratorHonoursTheAllowedRaces()
        {
            for (int i = 0; i < 200; i++)
            {
                var identity = AutonomousBotIdentityGenerator.GenerateForClass(eRealm.Albion, eGender.Female, eCharacterClass.Paladin,
                    allowedRaces: Allowed(eCharacterClass.Paladin));
                Assert.That(identity.Race, Is.EqualTo(eRace.Briton));
            }
        }
    }
}
