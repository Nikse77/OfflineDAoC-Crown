using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-14: the groups of a march walk the march leader's road instead of planning their own.</summary>
    [TestFixture]
    public class UT_AutonomousMarchRoad
    {
        // A road south from the Connacht muster, across the Cruachan Gorge border (seam pair 128 apart).
        private static readonly Vector3[] Road =
        [
            new(333420, 420651, 5300), new(333600, 419000, 5300), new(333700, 417856, 5250), new(333700, 417728, 5250),
            new(335800, 414500, 5200), new(340000, 410000, 5200),
        ];

        [Test]
        public void AFollowerAtTheMusterJoinsTheRoadAtItsStart()
        {
            Assert.That(AutonomousMarchRoad.NextIndex(Road, 4, new(333430, 420700, 5300), -1), Is.EqualTo(1),
                "the first point is reached at once, so it walks to the second");
        }

        [Test]
        public void AReachedPointPassesTheFollowerOnAndTheSeamPairIsWalkedInTurn()
        {
            Assert.That(AutonomousMarchRoad.NextIndex(Road, 5, new(333700, 417860, 5250), 2), Is.EqualTo(3),
                "at the inside point of the seam it steps to the outside point");
            Assert.That(AutonomousMarchRoad.NextIndex(Road, 5, new(333700, 417730, 5250), 3), Is.EqualTo(4));
        }

        [Test]
        public void TheFollowerNeverGoesPastThePointTheLeaderPassedLast()
        {
            // The leader walks to point 4 (index 3): the follower stops at index 2, the last point the leader passed.
            Assert.That(AutonomousMarchRoad.LastPoint(Road.Length, 3), Is.EqualTo(2));
            Assert.That(AutonomousMarchRoad.NextIndex(Road, 3, new(333700, 417856, 5250), 2), Is.EqualTo(2));
            Assert.That(AutonomousMarchRoad.LastPoint(Road.Length, 0), Is.EqualTo(-1));
            Assert.That(AutonomousMarchRoad.NextIndex(Road, 0, new(333500, 421500, 5300), -1), Is.EqualTo(-1),
                "the leader has passed no point yet: the groups stay with their place beside it, none crowds on the first point");
            Assert.That(AutonomousMarchRoad.LastPoint(Road.Length, Road.Length), Is.EqualTo(Road.Length - 1),
                "a leader at the end of its road lets the follower walk all of it");
        }

        [Test]
        public void AFollowerFarFromTheRoadIsNotOnIt()
        {
            Assert.That(AutonomousMarchRoad.NextIndex(Road, 5, new(334699, 442880, 5300), -1), Is.EqualTo(-1),
                "22,000 units north of the muster: it keeps its own way");
            Assert.That(AutonomousMarchRoad.NextIndex([], 0, new(0, 0, 0), -1), Is.EqualTo(-1));
            Assert.That(AutonomousMarchRoad.NextIndex(Road, -1, new(333420, 420651, 5300), -1), Is.EqualTo(-1),
                "no point published for the leader yet");
        }

        [Test]
        public void AFollowerAlreadyPastTheNearestPointDoesNotWalkBackToIt()
        {
            // Between point 5 (335800,414500) and point 6, nearer point 5 but already past it toward point 6.
            Assert.That(AutonomousMarchRoad.NextIndex(Road, 6, new(337000, 413200, 5200), -1), Is.EqualTo(5));
        }

        [Test]
        public void AFollowerThatOvershotAPointDoesNotWalkBackToIt()
        {
            // Run of 2026-11-14 22:27: a group leader was ordered to the outside point of the seam (333700,417728), another way
            // carried it on to 335033,416283 in Cruachan Gorge, and it was sent back 1,456 units to the point it had passed.
            Vector3 past = new(335033, 416283, 5200);
            Assert.That(AutonomousMarchRoad.NextIndex(Road, 6, past, 3), Is.EqualTo(4), "on to the next point");
            Assert.That(AutonomousMarchRoad.IsBeyond(Road[3], Road[4], past), Is.True);
            Assert.That(AutonomousMarchRoad.IsBeyond(Road[3], Road[4], new(333500, 421000, 5300)), Is.False, "still north of the seam");
        }

        [Test]
        public void ARoadPlannedAnewOnTheLegTheLeaderWalkedKeepsTheWalkedPartInFront()
        {
            // The leader walked to index 4 and replanned from a spot on the leg between points 4 and 5 (indexes 3 and 4).
            Vector3 replannedAt = new(334700, 416200, 5230);
            Assert.That(AutonomousMarchRoad.StitchLength(Road, 4, replannedAt), Is.EqualTo(4));
            Assert.That(AutonomousMarchRoad.StitchLength(Road, 4, new(345000, 440000, 5000)), Is.Zero,
                "a new leader somewhere else starts a road of its own");
            Assert.That(AutonomousMarchRoad.StitchLength(Road, 0, replannedAt), Is.Zero);

            Vector3[] replanned = [replannedAt, new(338000, 412000, 5200), new(342000, 408000, 5200)];
            AutonomousMarchRoad.Publish("ut-stitch", 200, Road, 4, 1_000);
            AutonomousMarchRoad.Publish("ut-stitch", 200, replanned, 0, 2_000);
            Assert.That(AutonomousMarchRoad.TryGet("ut-stitch", 200, 2_000, out Vector3[] points, out int leader), Is.True);
            Assert.That(points, Has.Length.EqualTo(7));
            Assert.That(points[0], Is.EqualTo(Road[0]), "the groups at the muster still have their road");
            Assert.That(points[4], Is.EqualTo(replannedAt));
            Assert.That(leader, Is.EqualTo(4));
            AutonomousMarchRoad.Publish("ut-stitch", 200, replanned, 1, 3_000);
            Assert.That(AutonomousMarchRoad.TryGet("ut-stitch", 200, 3_000, out points, out leader), Is.True);
            Assert.That(points, Has.Length.EqualTo(7), "the same road published again is not joined again");
            Assert.That(leader, Is.EqualTo(5));
        }

        [Test]
        public void AStaleRoadIsNotFollowedAndAnotherRegionsRoadNeither()
        {
            AutonomousMarchRoad.Publish("ut-road", 200, Road, 3, 1_000);
            Assert.That(AutonomousMarchRoad.TryGet("ut-road", 200, 1_000 + AutonomousMarchRoad.FreshMilliseconds, out _, out int leader), Is.True);
            Assert.That(leader, Is.EqualTo(3));
            Assert.That(AutonomousMarchRoad.TryGet("ut-road", 100, 2_000, out _, out _), Is.False);
            Assert.That(AutonomousMarchRoad.TryGet("ut-road", 200, 1_001 + AutonomousMarchRoad.FreshMilliseconds, out _, out _), Is.False);
        }
    }
}
