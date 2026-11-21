using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-21: a bot drops an unreachable target only at a keep (its area), not on the slopes of the open field.</summary>
    [TestFixture]
    public class UT_UnreachableTargetAtKeep
    {
        private static readonly (int X, int Y, int Radius)[] Keeps = { (100_000, 100_000, 3_000), (200_000, 100_000, 1_500) };

        [TestCase(100_000, 100_000, true)]   // the keep's centre
        [TestCase(102_900, 100_000, true)]   // inside the keep's 3,000
        [TestCase(103_100, 100_000, false)]  // just outside
        [TestCase(201_400, 100_000, true)]   // inside the tower's 1,500
        [TestCase(201_600, 100_000, false)]  // outside the tower, though the keep's radius would hold it
        [TestCase(150_000, 100_000, false)]  // open field between the two
        public void OnlyInsideAKeepArea(int x, int y, bool expected) =>
            Assert.That(AutonomousWorldBotController.IsInsideAKeepArea(x, y, Keeps), Is.EqualTo(expected));

        [Test]
        public void NoKeepsInTheRegionMeansNeverAtAKeep() =>
            Assert.That(AutonomousWorldBotController.IsInsideAKeepArea(0, 0, System.Array.Empty<(int, int, int)>()), Is.False);
    }
}
