using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-08: on the marches after the pickup the relic carrier walks on without waiting for anyone.</summary>
    [TestFixture]
    public class UT_RelicCarrierWaitsForNobody
    {
        [TestCase(RelicRaid.Phase.MarchToPortal, true)]
        [TestCase(RelicRaid.Phase.MarchHome, true)]
        [TestCase(RelicRaid.Phase.Regroup, false)]
        [TestCase(RelicRaid.Phase.MusterHome, false)]
        [TestCase(RelicRaid.Phase.Siege, false)]
        public void TheCarrierWaitsForNobodyOnlyOnTheMarches(RelicRaid.Phase phase, bool walksOn) =>
            Assert.That(RelicRaid.CarrierMarchPhase(phase), Is.EqualTo(walksOn));

        [Test]
        public void NoCarrierNoMarch() => Assert.That(RelicRaid.CarrierLeadsMarch(null), Is.False);

        // Owner 2026-12-08: near the portal keep the carrier walks straight to the porter (it stood 1,900 units from it).
        [TestCase(1_900, true)]
        [TestCase(3_000, true)]
        [TestCase(3_001, false)]
        public void TheCarrierWalksToThePorterWhenNear(double distance, bool walks) =>
            Assert.That(RelicRaid.WalksToPorter(distance), Is.EqualTo(walks));

        [Test]
        public void NoCarrierNoPortalWalk() => Assert.That(RelicRaid.CarrierMarchesToPortal(null), Is.False);

        [Test]
        public void NoCarrierNoHomeWalk() => Assert.That(RelicRaid.CarrierMarchesHome(null), Is.False);
    }
}
