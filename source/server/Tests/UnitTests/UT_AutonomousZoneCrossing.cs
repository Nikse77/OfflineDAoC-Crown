using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-08: an autonomous bot told to walk into another zone crosses the border itself (AutonomousZoneCrossing) instead
    /// of standing until its AI turn plans the crossing.
    /// </summary>
    [TestFixture]
    public class UT_AutonomousZoneCrossing
    {
        private static readonly AutonomousZoneBoundaryRouting.Step Step = new(new(1000, 0, 0), new(1150, 0, 0));

        [Test]
        public void FarFromTheInsidePointTheBotWalksThere() =>
            Assert.That(AutonomousZoneCrossing.Leg(new(500, 0, 0), Step), Is.EqualTo(AutonomousZoneCrossing.Move.ToInside));

        [Test]
        public void AtTheInsidePointTheBotStepsOver() =>
            Assert.That(AutonomousZoneCrossing.Leg(new(950, 0, 0), Step), Is.EqualTo(AutonomousZoneCrossing.Move.StepOver));

        [Test]
        public void AKeptCrossingServesTheSameMove() =>
            Assert.That(AutonomousZoneCrossing.Reuses(true, 200, 211, 212, new(400000, 360000, 0), 1_000,
                200, 211, 212, new(400500, 360500, 0), 60_000), Is.True);

        [Test]
        public void AKeptCrossingDoesNotServeAnotherZone() =>
            Assert.That(AutonomousZoneCrossing.Reuses(true, 200, 211, 214, new(400000, 360000, 0), 1_000,
                200, 211, 212, new(400000, 360000, 0), 60_000), Is.False);

        [Test]
        public void AKeptCrossingDoesNotServeAFarGoal() =>
            Assert.That(AutonomousZoneCrossing.Reuses(true, 200, 211, 212, new(400000, 360000, 0), 1_000,
                200, 211, 212, new(400000, 362000, 0), 60_000), Is.False);

        [Test]
        public void AKeptCrossingExpires() =>
            Assert.That(AutonomousZoneCrossing.Reuses(true, 200, 211, 212, new(400000, 360000, 0), 60_000,
                200, 211, 212, new(400000, 360000, 0), 60_000), Is.False);

        [Test]
        public void NoKeptCrossingServesNothing() =>
            Assert.That(AutonomousZoneCrossing.Reuses(false, 200, 211, 212, new(400000, 360000, 0), 1_000,
                200, 211, 212, new(400000, 360000, 0), 60_000), Is.False);

        [Test]
        public void TheStepOverOutlastsTheWalkPastTheInsideReach() =>
            // A step is at most 240 units (AutonomousZoneBoundaryRouting.TryResolveHeights); at the slowest walking speed (about 100)
            // it takes under three seconds.
            Assert.That(AutonomousZoneCrossing.StepOverMilliseconds, Is.GreaterThanOrEqualTo(3_000));
    }
}
