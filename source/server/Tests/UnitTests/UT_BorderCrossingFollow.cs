using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_BorderCrossingFollow
    {
        [TestCase(false, false, 601.0, true, "leader and slot across the border, beyond the walk: the follower plans the crossing")]
        [TestCase(false, false, 2400.0, true, "the band that used to stand still: 600 to 2,500 units")]
        [TestCase(false, false, 600.0, false, "within the walk over the border the movement service follows the leader")]
        [TestCase(false, false, 300.0, false, "just across: it walks straight after the leader")]
        [TestCase(true, false, 1500.0, false, "the slot is in the follower's own zone: it walks there")]
        [TestCase(false, true, 1500.0, false, "the leader is in the follower's zone: no border to cross")]
        [TestCase(true, true, 1500.0, false, "everybody in one zone")]
        public void OnlyAFollowerThatTheMovementServiceCannotTakeOverTheBorderPlansTheCrossing(bool slotInOwnZone, bool leaderInOwnZone,
            double distance, bool expected, string why) =>
            Assert.That(AutonomousGroupFormationFollow.MustPlanBorderCrossing(slotInOwnZone, leaderInOwnZone, distance), Is.EqualTo(expected), why);
    }
}
