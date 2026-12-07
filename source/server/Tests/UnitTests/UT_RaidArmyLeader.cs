using DOL.GS;
using NUnit.Framework;
using static DOL.GS.AutonomousRvrEventLayer;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-07 (relic raid, C4e): the carrier heads the column while it lives; an escort leg moves with its player past 500 units.</summary>
    [TestFixture]
    public class UT_RaidArmyLeader
    {
        [TestCase(true, true, true)]
        [TestCase(false, true, false)]
        [TestCase(true, false, false)]
        public void TheSetLeaderStandsWhileAliveInTheWorld(bool alive, bool inWorld, bool expected) =>
            Assert.That(RaidLeaderStands(alive, inWorld), Is.EqualTo(expected));

        [TestCase(true, 500f, false)]
        [TestCase(true, 501f, true)]
        [TestCase(false, 0f, true)]
        public void TheEscortPointMovesPastTheThreshold(bool sameRegion, float distance, bool expected) =>
            Assert.That(EscortPointMoved(sameRegion, distance), Is.EqualTo(expected));
    }
}
