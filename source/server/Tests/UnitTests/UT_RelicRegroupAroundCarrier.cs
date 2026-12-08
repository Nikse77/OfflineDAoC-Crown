using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-08: at the relic regroup the groups around the carrier (4,000 units) leave with it within 3 minutes.</summary>
    [TestFixture]
    public class UT_RelicRegroupAroundCarrier
    {
        [Test]
        public void TheCarriersGroupIsAlwaysAround() =>
            Assert.That(RelicRaid.AroundCarrier(true, false, double.MaxValue, RelicRaid.RegroupRadius), Is.True);

        [Test]
        public void ALeaderWithinFourThousandUnitsIsAround() =>
            Assert.That(RelicRaid.AroundCarrier(false, true, 3_999, RelicRaid.RegroupRadius), Is.True);

        [Test]
        public void ALeaderFartherIsNotAround() =>
            Assert.That(RelicRaid.AroundCarrier(false, true, 4_001, RelicRaid.RegroupRadius), Is.False);

        [Test]
        public void ALeaderInAnotherRegionIsNotAround() =>
            Assert.That(RelicRaid.AroundCarrier(false, false, 10, RelicRaid.RegroupRadius), Is.False);

        [Test]
        public void TheRadiusIsFourThousand() => Assert.That(RelicRaid.RegroupRadius, Is.EqualTo(4_000f));

        [Test]
        public void TheRegroupLeavesWhenEveryGroupIsAround() =>
            Assert.That(RelicRaid.SurvivorMusterLeaves(10, 10, 0, 180_000), Is.True);

        [Test]
        public void TheRegroupWaitsForTheOthersUntilItsLimit() =>
            Assert.That(RelicRaid.SurvivorMusterLeaves(3, 10, 179_999, 180_000), Is.False);

        [Test]
        public void TheRegroupLeavesAtItsLimit() =>
            Assert.That(RelicRaid.SurvivorMusterLeaves(3, 10, 180_000, 180_000), Is.True);
    }
}
