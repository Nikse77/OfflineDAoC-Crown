using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-10-31, step 2 of the RvR plan: groups of eight, seven after forty-five minutes, stealth classes alone.
    /// Owner 2026-11-23: the minimum is seven; the PvE groups keep their own formation.</summary>
    [TestFixture]
    public class UT_RvrFormation
    {
        private const long Minute = 60_000;

        [TestCase(8, 0L, 8)]
        [TestCase(12, 0L, 8)]
        [TestCase(7, 44 * Minute, 0)]           // seven, not yet forty-five minutes: keep waiting
        [TestCase(7, 45 * Minute, 7)]
        [TestCase(6, 5 * Minute, 0)]            // six is below the minimum
        [TestCase(6, 45 * Minute, 0)]
        [TestCase(6, 60 * Minute, 0)]
        [TestCase(5, 10 * Minute, 0)]
        [TestCase(5, 20 * Minute, 0)]
        [TestCase(5, 120 * Minute, 0)]
        [TestCase(3, 20 * Minute, 0)]
        [TestCase(2, 20 * Minute, 0)]
        [TestCase(1, 60 * Minute, 0)]           // one is not a group
        [TestCase(0, 60 * Minute, 0)]
        [TestCase(7, 60 * Minute, 7)]
        public void TheGroupStartsWithEightAndTheWaitLowersTheSize(int candidates, long waited, int expected) =>
            Assert.That(AutonomousRvrFormation.TargetSize(candidates, waited), Is.EqualTo(expected));

        [TestCase(5, true)]
        [TestCase(2, true)]
        [TestCase(6, true)]
        [TestCase(7, false)]
        [TestCase(8, false)]
        public void AGroupBelowSevenIsDissolved(int members, bool expected) =>
            Assert.That(AutonomousRvrFormation.BelowMinimum(members), Is.EqualTo(expected));

        [TestCase(false, eCharacterClass.Nightshade, true)]
        [TestCase(true, eCharacterClass.Nightshade, false)]      // in a group it is an ordinary attacker
        [TestCase(false, eCharacterClass.Hunter, true)]
        [TestCase(false, eCharacterClass.Minstrel, false)]       // the Minstrel waits for a group
        [TestCase(false, eCharacterClass.Cleric, false)]
        public void OnlyAStealthClassOnItsOwnAmbushes(bool inGroup, eCharacterClass characterClass, bool expected) =>
            Assert.That(AutonomousRvrFormation.IsAmbusher(inGroup, characterClass), Is.EqualTo(expected));

        [TestCase(eCharacterClass.Infiltrator, true)]
        [TestCase(eCharacterClass.Nightshade, true)]
        [TestCase(eCharacterClass.Shadowblade, true)]
        [TestCase(eCharacterClass.Scout, true)]
        [TestCase(eCharacterClass.Hunter, true)]
        [TestCase(eCharacterClass.Ranger, true)]
        [TestCase(eCharacterClass.Minstrel, false)]   // has the group speed song: the group comes first
        [TestCase(eCharacterClass.Cleric, false)]
        [TestCase(eCharacterClass.Armsman, false)]
        [TestCase(eCharacterClass.Wizard, false)]
        [TestCase(eCharacterClass.Bard, false)]
        public void OnlyTheStealthClassesWithoutTheGroupSpeedSongGoAlone(eCharacterClass characterClass, bool expected) =>
            Assert.That(AutonomousRvrFormation.IsSoloStealth(characterClass), Is.EqualTo(expected));
    }
}
