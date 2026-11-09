using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-09: a leader that stalls short of its group's muster post is put on the post.</summary>
    [TestFixture]
    public class UT_MusterSnap
    {
        [TestCase(2_000f, 90_000L, false, true)]
        [TestCase(2_000f, 89_999L, false, false)]   // not stalled long enough
        [TestCase(2_000f, 600_000L, true, false)]   // never in combat
        [TestCase(100f, 600_000L, false, false)]    // already on the post
        [TestCase(161f, 90_000L, false, true)]
        public void ALeaderThatStalledShortOfThePostIsPutThere(float distance, long stalled, bool inCombat, bool expected) =>
            Assert.That(AutonomousWorldBotController.ShouldSnapToMusterPost(distance, stalled, inCombat), Is.EqualTo(expected));
    }
}
