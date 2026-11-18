using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-18: a PvE group that is wiped out (every member died in the episode, one that has released and walks back
    /// included), at its camp or on the way to it, changes camp.
    /// </summary>
    [TestFixture]
    public class UT_PveWipedCamp
    {
        [TestCase(false, true, 5, 5, true, TestName = "Every member died: the camp is set aside")]
        [TestCase(false, true, 5, 4, false, TestName = "One member never died: no wipe")]
        [TestCase(false, true, 4, 0, false, TestName = "Nobody died: no wipe")]
        [TestCase(true, true, 5, 5, false, TestName = "Set aside once per wipe")]
        [TestCase(false, false, 5, 5, false, TestName = "No camp yet (the party regroups): nothing to set aside")]
        [TestCase(false, true, 0, 0, false, TestName = "An empty party is no wipe")]
        public void TheCampIsSetAsideOnceWhenEveryMemberDied(bool recorded, bool hasCamp, int members, int died, bool expected) =>
            Assert.That(AutonomousBotGroupCoordinator.ShouldBenchCampAfterWipe(recorded, hasCamp, members, died), Is.EqualTo(expected));

        [Test] public void TheCampStaysAsideForThirtyMinutes() =>
            Assert.That(AutonomousBotGroupCoordinator.WipedCampBenchMilliseconds, Is.EqualTo(30 * 60_000L));
    }
}
