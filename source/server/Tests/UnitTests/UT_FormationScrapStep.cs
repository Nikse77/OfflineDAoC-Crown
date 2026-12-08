using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-08 ("i gruppi tendono a bloccarsi sulle salite ripide"): a party member standing on a cut-off scrap of
    /// navmesh on a slope steps onto the nearest joined floor instead of waiting for the stall recovery.
    /// </summary>
    [TestFixture]
    public class UT_FormationScrapStep
    {
        [TestCase(false, PathfindingStatus.PartialPathFound, ExpectedResult = true)]
        [TestCase(false, PathfindingStatus.NoPathFound, ExpectedResult = true)]
        [TestCase(false, PathfindingStatus.PathFound, ExpectedResult = false)]
        [TestCase(true, PathfindingStatus.PartialPathFound, ExpectedResult = false)]
        [TestCase(false, PathfindingStatus.NotSet, ExpectedResult = false)]
        public bool OnlyStandingWithAFailedPathCounts(bool moving, PathfindingStatus status) =>
            AutonomousGroupFormationFollow.StandsWithFailedPath(moving, status);

        [Test]
        public void OneFailedCheckIsNotEnough() =>
            Assert.That(AutonomousGroupFormationFollow.ShouldLookForJoinedFloor(1, 10_000, 0), Is.False);

        [Test]
        public void TwoFailedChecksLookForJoinedFloor() =>
            Assert.That(AutonomousGroupFormationFollow.ShouldLookForJoinedFloor(AutonomousGroupFormationFollow.ScrapStandingChecks, 10_000, 0), Is.True);

        [Test]
        public void TheSearchWaitsForItsInterval()
        {
            long next = 10_000 + AutonomousGroupFormationFollow.ScrapProbeIntervalMilliseconds;
            Assert.That(AutonomousGroupFormationFollow.ShouldLookForJoinedFloor(5, next - 1, next), Is.False);
            Assert.That(AutonomousGroupFormationFollow.ShouldLookForJoinedFloor(5, next, next), Is.True);
        }

        [Test]
        public void TheStepReachesTheJoinedFloorFoundOnTheEmainSlope() =>
            // The installed navmesh (UT_EmainSeamSlopeProbe): joined floor 56-62 units from the two stall points.
            Assert.That(AutonomousGroupFormationFollow.ScrapStepRadius, Is.GreaterThanOrEqualTo(62f));
    }
}
