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

        /// <summary>Owner 2026-12-08: the raid's army stays with its leader until the siege can begin; ordinary sieges take their posts.</summary>
        [TestCase(true, true, true)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        public void TheRaidArmyStaysWithItsLeaderAtTheKeep(bool raidSiege, bool otherLeaderInRegion, bool expected) =>
            Assert.That(RaidArmyStaysWithLeader(raidSiege, otherLeaderInRegion), Is.EqualTo(expected));

        [TestCase(null, true)]
        [TestCase("relic-albion-strength-1", false)]
        public void OnlyAnOrdinaryArmyDeploysSiegeEnginesBeforeTheBattle(string raidId, bool expected) =>
            Assert.That(SiegeJobsBeforeBattle(raidId), Is.EqualTo(expected));
    }
}
