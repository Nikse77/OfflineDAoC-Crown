using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-25: one patrol method for every autonomous group travel. A member always follows the leader through the
    /// helper; the leader holds for its members; the initial assembly and the final post are left to the caller for the leader.
    /// </summary>
    [TestFixture]
    public class UT_AutonomousGroupTravelPolicy
    {
        [TestCase(false, true, false, false, false, AutonomousGroupTravelPolicy.Decision.NotHandled,
            TestName = "a group that is not dynamic is left to the caller")]
        [TestCase(true, false, true, false, false, AutonomousGroupTravelPolicy.Decision.NotHandled,
            TestName = "a dead leader does not walk its road")]
        [TestCase(true, true, true, true, false, AutonomousGroupTravelPolicy.Decision.NotHandled,
            TestName = "the leader leaves the initial assembly to the caller")]
        [TestCase(true, true, true, false, true, AutonomousGroupTravelPolicy.Decision.NotHandled,
            TestName = "the leader leaves the final post to the caller")]
        [TestCase(true, true, false, false, false, AutonomousGroupTravelPolicy.Decision.FollowLeader,
            TestName = "a member follows the leader")]
        [TestCase(true, false, false, false, false, AutonomousGroupTravelPolicy.Decision.FollowLeader,
            TestName = "a member follows also when the leader has just fallen")]
        [TestCase(true, true, false, true, false, AutonomousGroupTravelPolicy.Decision.FollowLeader,
            TestName = "a member follows also during the initial assembly")]
        [TestCase(true, true, true, false, false, AutonomousGroupTravelPolicy.Decision.LeaderMove,
            TestName = "the leader holds for the members and walks its road")]
        public void ThePatrolMethodChoosesWhoMoves(bool dynamicGroup, bool leaderAlive, bool isLeader, bool assembling,
            bool atFinalPost, AutonomousGroupTravelPolicy.Decision expected) =>
            Assert.That(AutonomousGroupTravelPolicy.Decide(dynamicGroup, leaderAlive, isLeader, assembling, atFinalPost),
                Is.EqualTo(expected));

        [TestCase("rvr-keep-75", true, TestName = "a keep is the keep path")]
        [TestCase("rvr-roam-75", false, TestName = "a keep roam is not the keep path")]
        [TestCase("rvr-camp-patrol-200-214-6", false, TestName = "a patrol camp is not the keep path")]
        [TestCase("relic-home", false, TestName = "a relic destination is not the keep path")]
        [TestCase(null, false, TestName = "a missing destination is not the keep path")]
        public void OnlyKeepDestinationsUseTheKeepPath(string id, bool expected) =>
            Assert.That(AutonomousGroupTravelPolicy.IsKeepDestination(id), Is.EqualTo(expected));

        [TestCase("rvr-roam-75", true, TestName = "a keep roam is the patrol path")]
        [TestCase("rvr-keep-75", false, TestName = "a keep is not the patrol path")]
        [TestCase("rvr-camp-patrol-200-214-6", false, TestName = "a patrol camp is not the patrol path")]
        [TestCase(null, false, TestName = "a missing destination is not the patrol path")]
        public void OnlyKeepPatrolsUseThePatrolPath(string id, bool expected) =>
            Assert.That(AutonomousGroupTravelPolicy.IsKeepPatrolDestination(id), Is.EqualTo(expected));

        [TestCase(true, false, true, TestName = "entering the staging area allows the crossing")]
        [TestCase(false, true, true, TestName = "a crossing already begun allows the crossing")]
        [TestCase(true, true, true, TestName = "both crossing exceptions allow the crossing")]
        [TestCase(false, false, false, TestName = "neither crossing exception allows the crossing")]
        public void PveCrossingAllowsTravelWhenEnteringOrStarted(bool enteringStagingArea, bool crossingStarted,
            bool expected) =>
            Assert.That(AutonomousGroupTravelPolicy.PveCrossingAllowsTravel(enteringStagingArea, crossingStarted),
                Is.EqualTo(expected));

        [TestCase(true, false, false, true, TestName = "the hold is kept outside the crossing exceptions")]
        [TestCase(true, true, false, false, TestName = "the hold is skipped while entering the staging area")]
        [TestCase(true, false, true, false, TestName = "the hold is skipped once the crossing has begun")]
        [TestCase(false, false, false, false, TestName = "no hold is invented when the party is already together")]
        public void PveCrossingExceptionSkipsTheHold(bool wouldHold, bool enteringStagingArea, bool crossingStarted,
            bool expected) =>
            Assert.That(AutonomousGroupTravelPolicy.HoldsAtPveCrossing(wouldHold, enteringStagingArea, crossingStarted),
                Is.EqualTo(expected));

        [TestCase(true, true, true, true, true, TestName = "an RvR group at the enemy assault keep skips the march hold")]
        [TestCase(false, true, true, true, false, TestName = "a PvE group keeps the march hold")]
        [TestCase(true, false, true, true, false, TestName = "an own-keep defense keeps the march hold")]
        [TestCase(true, true, false, true, false, TestName = "a keep in another region does not skip the hold")]
        [TestCase(true, true, true, false, false, TestName = "the hold remains while the group is far from the keep")]
        public void OnlyAnRvRAssaultCloseToTheKeepSkipsTheMarchHold(bool rvr, bool enemyKeep, bool sameRegion,
            bool withinObjectiveRadius, bool expected) =>
            Assert.That(AutonomousGroupTravelPolicy.SkipsMarchHoldAtAssaultKeep(rvr, enemyKeep, sameRegion,
                withinObjectiveRadius), Is.EqualTo(expected));
    }
}
