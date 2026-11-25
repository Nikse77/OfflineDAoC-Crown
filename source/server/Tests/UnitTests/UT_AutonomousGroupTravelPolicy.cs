using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-25: one patrol method for every autonomous group travel. A member follows the leader; the leader holds
    /// for its members; the initial assembly and the final post are left to the caller.
    /// </summary>
    [TestFixture]
    public class UT_AutonomousGroupTravelPolicy
    {
        [TestCase(false, true, false, false, false, AutonomousGroupTravelPolicy.Decision.NotHandled,
            TestName = "a group that is not dynamic is left to the caller")]
        [TestCase(true, false, false, false, false, AutonomousGroupTravelPolicy.Decision.NotHandled,
            TestName = "a dead leader leaves the travel to the caller")]
        [TestCase(true, true, false, true, false, AutonomousGroupTravelPolicy.Decision.NotHandled,
            TestName = "the initial assembly is left to the caller")]
        [TestCase(true, true, false, false, true, AutonomousGroupTravelPolicy.Decision.NotHandled,
            TestName = "the final post is left to the caller")]
        [TestCase(true, true, false, false, false, AutonomousGroupTravelPolicy.Decision.FollowLeader,
            TestName = "a member follows the leader")]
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
    }
}
