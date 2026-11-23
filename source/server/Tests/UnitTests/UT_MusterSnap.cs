using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-09: a leader that stalls short of its group's muster post is put on the post.
    /// Owner 2026-11-23: only a group that is near the post and free to move; a far or separated group keeps
    /// travelling instead of being split by a lone leader snap.</summary>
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

        [TestCase(2_000f, 0f, true, 90_000L, false, true)]
        [TestCase(2_500f, 0f, true, 90_000L, false, true)]    // still a local recovery
        [TestCase(2_501f, 0f, true, 90_000L, false, false)]   // a leader 100,000 away travels, it is not snapped
        [TestCase(100_000f, 0f, true, 600_000L, false, false)]
        [TestCase(2_000f, 2_000f, true, 90_000L, false, false)] // the group is not together
        [TestCase(2_000f, 0f, false, 90_000L, false, false)]   // a member is in combat/casting
        [TestCase(2_000f, 0f, true, 89_999L, false, false)]    // not stalled long enough
        [TestCase(2_000f, 0f, true, 90_000L, true, false)]     // leader in combat
        [TestCase(161f, 0f, true, 90_000L, false, true)]
        public void AGroupThatStalledShortOfThePostIsPutThere(float distance, float spread, bool groupFree,
            long stalled, bool inCombat, bool expected) =>
            Assert.That(AutonomousWorldBotController.ShouldSnapGroupToMusterPost(distance, spread, groupFree, stalled, inCombat),
                Is.EqualTo(expected));
    }
}
