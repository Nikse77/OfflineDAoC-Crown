using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_EndgameCompanionCharm
    {
        [TestCase(eCharacterClass.Sorcerer)] [TestCase(eCharacterClass.Minstrel)]
        public void TheLevel50SorcererAndMinstrelCompanionsCharmOnlyTheNaburiteDrinker(eCharacterClass characterClass) =>
            Assert.That(AutonomousPetSupport.EndgameCompanionCharmName(characterClass), Is.EqualTo("naburite drinker"));

        [TestCase(eCharacterClass.Mentalist)] [TestCase(eCharacterClass.Hunter)] [TestCase(eCharacterClass.Cleric)]
        [TestCase(eCharacterClass.Cabalist)] [TestCase(eCharacterClass.Bonedancer)]
        public void NoOtherClassIsRestricted(eCharacterClass characterClass) =>
            Assert.That(AutonomousPetSupport.EndgameCompanionCharmName(characterClass), Is.Null);
    }
}
