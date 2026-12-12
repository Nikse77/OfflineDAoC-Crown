using System;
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
        // Owner 2026-12-11 (dragon raid review): a boss raid is not ended by the siege clock an hour after its march order.
        [Test]
        public void ABossRaidOutlivesTheSiegeClockAfterItsMarch() => Assert.Multiple(() =>
        {
            Assert.That(AutonomousRvrEventLayer.MarchExpiryMilliseconds(false, true), Is.EqualTo(AutonomousRvrEventLayer.BossRaidLifetimeMilliseconds));
            Assert.That(AutonomousRvrEventLayer.BossRaidLifetimeMilliseconds, Is.GreaterThanOrEqualTo(12 * 60 * 60_000L));
            Assert.That(TimeSpan.FromMilliseconds(AutonomousRvrEventLayer.BossRaidLifetimeMilliseconds).TotalHours, Is.EqualTo(24));
            Assert.That(AutonomousRvrEventLayer.MarchExpiryMilliseconds(true, false), Is.EqualTo(AutonomousRvrEventLayer.RelicMarchMilliseconds));
            Assert.That(AutonomousRvrEventLayer.MarchExpiryMilliseconds(false, false), Is.EqualTo(RealmEventPolicy.RecruitmentMilliseconds));
        });

        // Owner 2026-12-12: the first dragon raid (ten groups of eight) had 40 posts, so five groups got none and never left.
        [Test]
        public void EveryGroupOfABossRaidGetsItsBlockOfEight()
        {
            int capacity = AutonomousRvrEventLayer.Capacity(bossTarget: true, defenseReaction: false, retake: false, retakeCap: 0, relicKeep: false);
            Assert.That(capacity, Is.EqualTo(AutonomousRvrEventLayer.RelicAssaultCap));
            var used = new System.Collections.Generic.HashSet<int>();
            for (int group = 0; group < 10; group++)
            {
                int[] slots = AutonomousRvrRally.BlockAlignedSlots(used, 8, capacity);
                Assert.That(slots, Has.Length.EqualTo(8), $"group {group}");
                Assert.That(slots, Has.None.Matches<int>(used.Contains), $"group {group}");
                used.UnionWith(slots);
            }
        }

        [Test]
        public void AKeepSiegeKeepsItsFortyPosts() => Assert.Multiple(() =>
        {
            Assert.That(AutonomousRvrEventLayer.Capacity(false, false, false, 0, false), Is.EqualTo(RealmEventPolicy.AttackerCap(false)));
            Assert.That(AutonomousRvrEventLayer.Capacity(false, false, false, 0, true), Is.EqualTo(RealmEventPolicy.AttackerCap(true)));
            Assert.That(AutonomousRvrRally.BlockAlignedSlots(new System.Collections.Generic.HashSet<int>(System.Linq.Enumerable.Range(0, 40)), 8, 40),
                Is.Null, "with 40 posts a sixth group gets no block");
        });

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
