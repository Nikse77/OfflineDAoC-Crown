using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-03: entering an autonomous group makes the group's task authoritative, so the solo task is reset.
    /// Temporary companions and player-led groups keep their own follow rules and are not reset here.
    /// </summary>
    [TestFixture]
    public class UT_GroupJoinReset
    {
        [TestCase(true, false, false, true)]
        [TestCase(true, true, false, false)]
        [TestCase(true, false, true, false)]
        [TestCase(false, false, false, false)]
        public void OnlyAnAutonomousGroupBotResetsItsSoloState(bool autonomousWorldBot, bool temporaryGroupHelper,
            bool playerLedGroup, bool expected) =>
            Assert.That(AutonomousWorldBotController.ShouldResetSoloStateForGroupJoin(
                autonomousWorldBot, temporaryGroupHelper, playerLedGroup), Is.EqualTo(expected));
    }
}
