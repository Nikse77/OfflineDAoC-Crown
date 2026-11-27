using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-27: the Coruscating Mine exit is one of the audited dungeon exits that end outside the
    /// eroded walkable mesh; bots stopped 153 units short of it and the watchdog had to move them to the capital.</summary>
    [TestFixture]
    public class UT_CoruscatingMineExit
    {
        [Test]
        public void CoruscatingMineExitIsAProvenDungeonExit()
        {
            Assert.That(AutonomousWorldBotController.IsKnownProvenDungeonExit(220, 48), Is.True);
            Assert.That(AutonomousWorldBotController.IsKnownProvenDungeonExit(220, 47), Is.False, "wrong crossing");
            Assert.That(AutonomousWorldBotController.IsKnownProvenDungeonExit(221, 48), Is.False, "wrong region");
        }

        [Test]
        public void ExistingProvenDungeonExitsStayRegistered()
        {
            Assert.That(AutonomousWorldBotController.IsKnownProvenDungeonExit(223, 57), Is.True);
            Assert.That(AutonomousWorldBotController.IsKnownProvenDungeonExit(126, 50), Is.True);
        }
    }
}
