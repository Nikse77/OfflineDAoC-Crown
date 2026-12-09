using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-07 (relic raid, C5a): success and failure after the pickup, and the survivors' musters.</summary>
    [TestFixture]
    public class UT_RelicRaid
    {
        [TestCase(false, true, eRealm.Hibernia, RelicRaid.Outcome.Running)]   // still on the enemy shrine before the pickup
        [TestCase(true, false, eRealm.None, RelicRaid.Outcome.Running)]       // carried or on the ground
        [TestCase(true, true, eRealm.Albion, RelicRaid.Outcome.Success)]      // mounted at home
        [TestCase(true, true, eRealm.Hibernia, RelicRaid.Outcome.Failure)]    // back on its own shrine
        [TestCase(true, true, eRealm.Midgard, RelicRaid.Outcome.Failure)]     // taken by the third realm
        public void TheOutcomeFollowsWhereTheRelicIsMounted(bool pickedUp, bool mounted, eRealm padRealm, RelicRaid.Outcome expected) =>
            Assert.That(RelicRaid.Evaluate(pickedUp, mounted, padRealm, eRealm.Albion), Is.EqualTo(expected));

        [TestCase(10, 10, 0L, 600_000L, true)]   // every survivor there: leave early
        [TestCase(7, 10, 0L, 600_000L, false)]   // wait
        [TestCase(7, 10, 600_000L, 600_000L, true)] // deadline: leave with those present
        [TestCase(0, 0, 0L, 600_000L, true)]     // no surviving group: the carrier goes on alone
        public void SurvivorMusters(int present, int survivors, long now, long deadline, bool expected) =>
            Assert.That(RelicRaid.SurvivorMusterLeaves(present, survivors, now, deadline), Is.EqualTo(expected));

        // Owner 2026-12-08: the home muster leaves with 4 groups, not all of them.
        [TestCase(4, 13, 0L, 600_000L, true)]
        [TestCase(3, 13, 0L, 600_000L, false)]
        [TestCase(3, 13, 600_000L, 600_000L, true)] // deadline
        [TestCase(2, 2, 0L, 600_000L, true)]        // fewer than 4 survive: all of them
        [TestCase(1, 2, 0L, 600_000L, false)]
        public void HomeMusterLeavesWithFourGroups(int present, int survivors, long now, long deadline, bool expected) =>
            Assert.That(RelicRaid.HomeMusterLeaves(true, present, survivors, now, deadline), Is.EqualTo(expected));

        // Owner 2026-12-09: the home muster never ends without the carrier (4/30 groups at home at 21:49, the carrier not yet across).
        [TestCase(4, 30, 0L, 600_000L)]
        [TestCase(30, 30, 0L, 600_000L)]
        [TestCase(4, 30, 600_000L, 600_000L)] // not even at the deadline
        [TestCase(0, 0, 0L, 600_000L)]        // nor with no surviving group
        public void HomeMusterWaitsForTheCarrier(int present, int survivors, long now, long deadline) =>
            Assert.That(RelicRaid.HomeMusterLeaves(false, present, survivors, now, deadline), Is.False);

        [TestCase(true, 0d, true)]
        [TestCase(true, 4_000d, true)]
        [TestCase(true, 4_001d, false)]
        [TestCase(false, 0d, false)] // still across the porter
        public void TheCarrierIsAtTheHomeMuster(bool sameRegion, double distance, bool expected) =>
            Assert.That(RelicRaid.CarrierAtHomeMuster(sameRegion, distance), Is.EqualTo(expected));
    }
}
