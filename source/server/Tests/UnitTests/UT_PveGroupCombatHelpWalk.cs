using DOL.AI.Brain;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-21: a member of a PvE group whose comrade fights within its assist range but at a target beyond it used to stand still
    /// ("Defending traveling group"): the assist rule needed the target within 2,000 units, the walk-over rule a comrade farther than that.
    /// </summary>
    [TestFixture]
    public class UT_PveGroupCombatHelpWalk
    {
        private const float Assist = 2_000f, Help = 6_000f, Minimum = 300f;

        [Test]
        public void AThaneBehindAPullingLeaderWalksToHelp()
        {
            // Aegir's Landing, Sigvald's group: the Thane 710 units from the leader, the target 710 + 1,425 away.
            Assert.That(AutonomousGroupCombat.NeedsHelpWalkPve(710, 2_135, Assist, Help, Minimum), Is.True);
        }

        [Test]
        public void AMemberThatCanAssistDoesNotWalk()
        {
            Assert.That(AutonomousGroupCombat.NeedsHelpWalkPve(710, 1_500, Assist, Help, Minimum), Is.False, "the target is within 2,000: it assists");
            Assert.That(AutonomousGroupCombat.NeedsHelpWalkPve(710, null, Assist, Help, Minimum), Is.False, "no target known: the old rules");
        }

        [Test]
        public void AComradeBeyondTheAssistRangeStillGetsHelp()
        {
            Assert.That(AutonomousGroupCombat.NeedsHelpWalkPve(2_500, 2_600, Assist, Help, Minimum), Is.True);
            Assert.That(AutonomousGroupCombat.NeedsHelpWalkPve(2_500, null, Assist, Help, Minimum), Is.True);
        }

        [Test]
        public void AComradeBeyondTheHelpRangeIsLeftToItsOwnFight()
        {
            Assert.That(AutonomousGroupCombat.NeedsHelpWalkPve(6_500, 7_000, Assist, Help, Minimum), Is.False);
            Assert.That(AutonomousGroupCombat.NeedsHelpWalkPve(6_000, 7_000, Assist, Help, Minimum), Is.True, "exactly the help range counts");
        }

        [Test]
        public void ACloseMemberDoesNotWalkForNothing()
        {
            Assert.That(AutonomousGroupCombat.NeedsHelpWalkPve(200, 2_500, Assist, Help, Minimum), Is.False);
            Assert.That(AutonomousGroupCombat.NeedsHelpWalkPve(300, 2_500, Assist, Help, Minimum), Is.False, "the minimum itself is not enough");
            Assert.That(AutonomousGroupCombat.NeedsHelpWalkPve(301, 2_500, Assist, Help, Minimum), Is.True);
        }

        [Test]
        public void TheOldWalkOverRangeIsTheAssistRadius()
        {
            Assert.That(BotBrain.GROUP_DEFENSE_ASSIST_RADIUS, Is.EqualTo(2_000));
            Assert.That(AutonomousGroupCombat.HelpRadius, Is.EqualTo(6_000));
            Assert.That(AutonomousGroupCombat.WalkToHelpMinimumPve, Is.EqualTo(300));
        }
    }
}
