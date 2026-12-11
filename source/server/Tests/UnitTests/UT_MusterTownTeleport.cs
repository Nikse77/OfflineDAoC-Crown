using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-11 (dragon raid C3b): on the way to a muster in its own region a group leader tries the town teleporters
    /// (Castle Sauvage to Yarley's Farm is about 295,000 units on foot); another region already tries them on the crossing.
    /// </summary>
    [TestFixture]
    public class UT_MusterTownTeleport
    {
        [TestCase(true, true)]
        [TestCase(false, false)]
        public void OnlyAMusterInTheBotsRegionTriesHere(bool sameRegion, bool expected) =>
            Assert.That(AutonomousWorldBotController.MusterTriesTownTeleport(sameRegion), Is.EqualTo(expected));

        [TestCase(30_000f, 300, 100d)]
        [TestCase(30_000f, 100, 200d)]
        [TestCase(0f, 300, 0d)]
        public void TheWalkIsCountedAsTheStableRoutesCountIt(float distance, int maxSpeed, double expected) =>
            Assert.That(AutonomousWorldBotController.MusterWalkSeconds(distance, maxSpeed), Is.EqualTo(expected).Within(0.001));
    }
}
