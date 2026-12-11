using DOL.GS;
using NUnit.Framework;
using static DOL.GS.AutonomousRvrEventLayer;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-11 (dragon raid, C3): the shared raid core takes a boss as target when the raid gives its muster site and
    /// first march leg, and an engage leg sends the army at the boss.
    /// </summary>
    [TestFixture]
    public class UT_BossRaid
    {
        [TestCase(false, true, true, true)]
        [TestCase(false, false, true, false)]
        [TestCase(false, true, false, false)]
        [TestCase(false, false, false, false)]
        [TestCase(true, true, true, false)]
        [TestCase(true, false, false, false)]
        public void ABossTargetNeedsItsMusterAndMarch(bool relicKeep, bool musterSite, bool marchLeg, bool expected) =>
            Assert.That(IsBossRaidTarget(relicKeep, musterSite, marchLeg), Is.EqualTo(expected));

        [TestCase(true, 0f, true, false, true)]
        [TestCase(true, 2_500f, true, false, true)]
        [TestCase(true, 2_501f, true, false, false)]
        [TestCase(false, 0f, true, false, false)]
        [TestCase(true, 100f, false, false, false)]
        [TestCase(true, 100f, true, true, false)]
        public void TheArmyEngagesTheBossNearItWhenFree(bool sameRegion, float distance, bool allowed, bool fighting, bool expected) =>
            Assert.That(EngagesRaidBoss(sameRegion, distance, allowed, fighting), Is.EqualTo(expected));

        [Test]
        public void TheEngageRadiusIsTheColumnAssistRadius() =>
            Assert.That(RaidEngageRadius, Is.EqualTo(AutonomousWorldBotController.ArmyAssistRadius));

        [Test]
        public void AnEngageLegIsReachedAsAMarchLeg() => Assert.Multiple(() =>
        {
            Assert.That(IsAtRaidLeg(true, RaidLegArrivalRadius, RaidLegKind.Engage), Is.True);
            Assert.That(IsAtRaidLeg(true, RaidLegArrivalRadius + 1, RaidLegKind.Engage), Is.False);
        });

        [Test]
        public void ARallyOrderWithoutASiteKeepsThePortalKeepMuster() =>
            Assert.That(new RallyOrder("rvr-keep-1", eRealm.Albion, eRealm.Midgard, [], 0, true).MusterSite, Is.Null);
    }
}
