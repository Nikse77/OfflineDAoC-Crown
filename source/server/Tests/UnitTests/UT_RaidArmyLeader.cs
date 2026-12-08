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

        /// <summary>Owner 2026-12-08: the raid's leader waits on the road for 60% of the column; ordinary marches do not.</summary>
        [TestCase(true, 8, 78, true)]     // the first raid: 8 of 78 around the leader
        [TestCase(true, 47, 78, false)]   // 60%
        [TestCase(true, 46, 78, true)]
        [TestCase(true, 1, 7, false)]     // too small a column to hold for
        [TestCase(false, 8, 78, false)]   // an ordinary march walks on
        public void TheRaidLeaderWaitsForSixtyPercentOfTheColumn(bool raidMarch, int near, int marching, bool expected) =>
            Assert.That(RaidColumnHolds(raidMarch, near, marching), Is.EqualTo(expected));

        [TestCase(true, true, true)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        public void OnlyTheRaidLeaderWatchesTheWholeColumn(bool raidMarch, bool isMarchLeader, bool expected) =>
            Assert.That(RaidLeaderWatchesWholeColumn(raidMarch, isMarchLeader), Is.EqualTo(expected));

        /// <summary>Owner 2026-12-08: a raid's group leader whose place is out of reach walks to the march leader, never past it.</summary>
        [TestCase(true, true, 89_585f, 91_105f, true)]    // same zone: to the leader
        [TestCase(true, true, 120_000f, 91_105f, true)]
        [TestCase(true, false, 3_368f, 93_122f, true)]    // Roseorlyn, ahead in another zone: back to the leader
        [TestCase(true, false, 120_000f, 91_105f, false)] // behind in another zone: the keep route
        [TestCase(false, true, 3_368f, 93_122f, false)]   // an ordinary march keeps the keep route
        public void ARaidGroupLeaderWithNoPlaceWalksToTheLeader(bool raidMarch, bool sameZone, float botToTarget, float leaderToTarget, bool expected) =>
            Assert.That(RaidUnreachableSlotGoesToLeader(raidMarch, sameZone, botToTarget, leaderToTarget), Is.EqualTo(expected));
    }
}
