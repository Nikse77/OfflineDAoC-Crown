using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-13: a frontier casualty waiting at its border keep is held there until its leader picks it up
    /// (Theaenbeth walked 19,500 units away from Castle Sauvage with the wait on and her party missed the raid muster).
    /// </summary>
    [TestFixture]
    public class UT_FrontierWaitHold
    {
        [TestCase(true, true, true, true)]
        [TestCase(false, true, true, false)]
        [TestCase(true, false, true, false)]
        [TestCase(true, true, false, false)]
        public void OnlyALivingCasualtyWaitingFromARelease(bool alive, bool waiting, bool hasReleasePoint, bool expected) =>
            Assert.That(GameBot.HoldsAtFrontierKeep(alive, waiting, hasReleasePoint), Is.EqualTo(expected));

        [TestCase(true, 0, false)]
        [TestCase(true, GameBot.FrontierWaitLeash, false)]
        [TestCase(true, GameBot.FrontierWaitLeash + 1, true)]
        [TestCase(true, 19_500, true)]
        [TestCase(false, 19_500, false)]
        public void ADriftedCasualtyWalksBackToItsReleasePoint(bool sameRegion, double distance, bool expected) =>
            Assert.That(GameBot.MustWalkBackToKeep(sameRegion, distance), Is.EqualTo(expected));

        /// <summary>The leash stays inside the pickup radius: a casualty walked back is still found by a leader at the keep.</summary>
        [Test]
        public void TheLeashIsInsideThePickupRadius() =>
            Assert.That(GameBot.FrontierWaitLeash, Is.LessThan(AutonomousRvrPickup.PickupRadius));
    }
}
