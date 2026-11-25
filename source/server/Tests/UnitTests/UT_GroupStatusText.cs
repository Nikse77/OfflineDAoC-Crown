using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-02: a frontier patrol read "the party clears dungeon threats before advancing" while walking Emain
    /// in the open. The wording follows what the party is really doing.
    /// </summary>
    [TestFixture]
    public class UT_GroupStatusText
    {
        [Test]
        public void AFrontierPatrolSaysItPatrolsAndNeverMentionsDungeons()
        {
            string text = AutonomousGroupStatusText.Formation("Bererishelm", eAutonomousObjectiveKind.RvR, false);
            Assert.That(text, Is.EqualTo("Keeping formation with Bererishelm; the party patrols the frontier as one"));
            Assert.That(text, Does.Not.Contain("dungeon"));
            // A frontier camp is never a dungeon camp, but the wording must not depend on that: it is RvR either way.
            Assert.That(AutonomousGroupStatusText.Formation("X", eAutonomousObjectiveKind.RvR, true), Does.Not.Contain("dungeon"));
        }

        [Test]
        public void ADungeonCampKeepsItsOwnWording()
        {
            Assert.That(AutonomousGroupStatusText.Formation("X", eAutonomousObjectiveKind.GroupPve, true),
                Is.EqualTo("Keeping formation with X; the party clears dungeon threats before advancing"));
        }

        [Test]
        public void AnOrdinaryPartyAdvancesToItsNextObjective()
        {
            Assert.That(AutonomousGroupStatusText.Formation("X", eAutonomousObjectiveKind.GroupPve, false),
                Is.EqualTo("Keeping formation with X; the party advances to its next objective"));
        }

        [Test]
        public void ThePhaseCarriesTheSameWordsAsTheActivity()
        {
            Assert.That(AutonomousGroupStatusText.TravelingInFormation, Is.EqualTo("Traveling in group formation"));
        }

        [TestCase(eAutonomousObjectiveKind.RvR, "RVR_MARCH_GROUP_HOLD", "rvr", "Waiting for group members")]
        [TestCase(eAutonomousObjectiveKind.GroupPve, "PVE_GROUP_HOLD", "pve", "PvE: waiting for group members")]
        [TestCase(eAutonomousObjectiveKind.Battleground, "BATTLEGROUND_GROUP_HOLD", "battleground",
            "Battleground: waiting for group members")]
        public void AGroupHoldNamesItsObjectiveInTheLogAndTheStatus(eAutonomousObjectiveKind kind, string logTag,
            string objective, string activity)
        {
            Assert.That(AutonomousGroupStatusText.HoldLog(kind), Is.EqualTo(logTag));
            Assert.That(AutonomousGroupStatusText.ObjectiveName(kind), Is.EqualTo(objective));
            Assert.That(AutonomousGroupStatusText.HoldActivity(kind), Is.EqualTo(activity));
        }

        [TestCase(eAutonomousObjectiveKind.RvR, "RVR_MARCH_GROUP_HELP", "Defending its own group",
            "Going to help its own group")]
        [TestCase(eAutonomousObjectiveKind.GroupPve, "PVE_GROUP_HELP", "PvE: defending its own group",
            "PvE: going to help its own group")]
        [TestCase(eAutonomousObjectiveKind.Battleground, "BATTLEGROUND_GROUP_HELP",
            "Battleground: defending its own group", "Battleground: going to help its own group")]
        public void AGroupHelpNamesItsObjectiveInTheLogAndTheStatus(eAutonomousObjectiveKind kind, string logTag,
            string fightActivity, string walkActivity)
        {
            Assert.That(AutonomousGroupStatusText.HelpLog(kind), Is.EqualTo(logTag));
            Assert.That(AutonomousGroupStatusText.HelpFightActivity(kind), Is.EqualTo(fightActivity));
            Assert.That(AutonomousGroupStatusText.HelpWalkActivity(kind), Is.EqualTo(walkActivity));
        }
    }
}
