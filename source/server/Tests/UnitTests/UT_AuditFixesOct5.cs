using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Fixes from the Oct 3-5 audit: sieges, rallies, raids, group pace, dungeons, classes.</summary>
    [TestFixture]
    public class UT_AuditFixesOct5
    {
        [Test]
        public void SiegeSlotsPreferTheKitTheBotAlreadyCarries()
        {
            Assert.That(AutonomousSiegeJobs.SlotKind(0), Is.EqualTo(BotSiegeKind.Ram));
            Assert.That(AutonomousSiegeJobs.SlotKind(1), Is.EqualTo(BotSiegeKind.Ram));
            Assert.That(AutonomousSiegeJobs.SlotKind(2), Is.EqualTo(BotSiegeKind.Trebuchet));
            Assert.That(AutonomousSiegeJobs.SlotKind(3), Is.EqualTo(BotSiegeKind.Trebuchet));
            Assert.That(AutonomousSiegeJobs.Slots(64), Is.EqualTo(4));
            Assert.That(AutonomousSiegeJobs.SlotOrder(4, BotSiegeKind.Trebuchet).First(), Is.EqualTo(2));
            Assert.That(AutonomousSiegeJobs.SlotOrder(4, null), Is.EqualTo(new[] { 0, 1, 2, 3 }));
        }

        [Test]
        public void OnlyAMeleeAttackerAtTheOperatorsHeightInterruptsASiegeJob()
        {
            Assert.That(AutonomousWorldBotController.IsSiegeOperatorThreat(150, 20), Is.True, "beside the ram");
            Assert.That(AutonomousWorldBotController.IsSiegeOperatorThreat(200, 400), Is.False, "archer on the wall above");
            Assert.That(AutonomousWorldBotController.IsSiegeOperatorThreat(420, 0), Is.False, "caster at range");
        }

        [Test]
        public void AWarbandLeavesWithoutAMemberWhoIsNeverReadyAfterAMinute()
        {
            Assert.That(AutonomousFrontierTransport.PartialDepartureDue(0, 100_000), Is.False);
            Assert.That(AutonomousFrontierTransport.PartialDepartureDue(50_000, 100_000), Is.False);
            Assert.That(AutonomousFrontierTransport.PartialDepartureDue(40_000, 100_000), Is.True);
        }

        [Test]
        public void PooledForcedPartiesKeepTheFinalFourRule()
        {
            Assert.That(AutonomousBotGroupCoordinator.ForcedPartyCanUseFinalFour(4, 4), Is.True);
            Assert.That(AutonomousBotGroupCoordinator.ForcedPartyCanUseFinalFour(4, 12), Is.False, "never strand the rest");
            Assert.That(AutonomousBotGroupCoordinator.ForcedPartyCanUseFinalFour(3, 4), Is.False);
        }

        [Test]
        public void ARaidWithNoReachableEncounterEndsAfterTwentyMinutes()
        {
            Assert.That(RealmRaidDungeonRoute.BlockedTooLong(0, 10_000_000), Is.False);
            Assert.That(RealmRaidDungeonRoute.BlockedTooLong(1_000_000, 1_000_000 + 19 * 60_000), Is.False);
            Assert.That(RealmRaidDungeonRoute.BlockedTooLong(1_000_000, 1_000_000 + 20 * 60_000), Is.True);
        }

        [Test]
        public void RaidRouteProbesFromAPartyOnTheFloorAboveTheFront()
        {
            // Tuscaran Oct 3-4: front on a pad 96 below the floor where 280 bots stood.
            var front = new Vector3(34519, 27689, 17012);
            Vector3[] anchors = RealmRaidDungeonRoute.DistinctAnchors(front, new[]
            {
                new Vector3(34411, 27651, 17112),
                new Vector3(34420, 27660, 17110),
                new Vector3(40000, 30000, 17000),
            }, 6);
            Assert.That(anchors, Is.EqualTo(new[] { front, new Vector3(34411, 27651, 17112), new Vector3(40000, 30000, 17000) }));
            Assert.That(RealmRaidDungeonRoute.DistinctAnchors(front,
                Enumerable.Range(1, 20).Select(i => new Vector3(i * 1000, 0, 0)), 6), Has.Length.EqualTo(7));
        }

        [TestCase(300f, false, AutonomousGroupPace.Decision.FullSpeed)]
        [TestCase(900f, false, AutonomousGroupPace.Decision.FullSpeed)]
        [TestCase(1500f, false, AutonomousGroupPace.Decision.FullSpeed)]
        [TestCase(1600f, false, AutonomousGroupPace.Decision.Wait)]
        [TestCase(float.MaxValue, false, AutonomousGroupPace.Decision.Wait)]
        [TestCase(1000f, true, AutonomousGroupPace.Decision.Wait)]
        [TestCase(900f, true, AutonomousGroupPace.Decision.FullSpeed)]
        public void GroupLeaderNeverSlowsDownAndStopsOnlyForAMemberFarBehind(float farthest, bool waiting,
            AutonomousGroupPace.Decision expected) =>
            Assert.That(AutonomousGroupPace.Decide(farthest, waiting), Is.EqualTo(expected));

        [TestCase(600f, false, AutonomousGroupPace.Decision.FullSpeed)]
        [TestCase(601f, false, AutonomousGroupPace.Decision.Wait)]
        [TestCase(400f, true, AutonomousGroupPace.Decision.Wait)]
        [TestCase(300f, true, AutonomousGroupPace.Decision.FullSpeed)]
        public void AnRvrGroupTravelsCompact(float farthest, bool waiting, AutonomousGroupPace.Decision expected) =>
            Assert.That(AutonomousGroupPace.Decide(farthest, waiting, compact: true), Is.EqualTo(expected));

        [Test]
        public void AvalonCityIsAProvenDungeonNow()
        {
            Assert.That(AutonomousDungeonPolicy.IsSupportedDungeonZone(50), Is.True);
            Assert.That(AutonomousDungeonGoalCatalog.VerifiedSpawnCountForRegion(50), Is.GreaterThanOrEqualTo(1000));
        }

        [Test]
        public void SavagesStopBleedingHealthIntoBuffs()
        {
            Assert.That(SavageBotCombatPolicy.ShouldUseBuff(eSpellType.SavageDPSBuff, 69, 0), Is.False, "nothing below 70%");
            Assert.That(SavageBotCombatPolicy.ShouldUseBuff(eSpellType.SavageCombatSpeedBuff, 75, 1), Is.True);
            Assert.That(SavageBotCombatPolicy.ShouldUseBuff(eSpellType.SavageEvadeBuff, 85, 2), Is.False);
            Assert.That(SavageBotCombatPolicy.ShouldUseBuff(eSpellType.SavageEvadeBuff, 95, 2), Is.True);
            Assert.That(SavageBotCombatPolicy.ShouldUseBuff(eSpellType.SavageParryBuff, 100, 3), Is.False, "at most three");
            Assert.That(SavageBotCombatPolicy.ShouldUseBuff(eSpellType.SavageCrushResistanceBuff, 100, 0), Is.False, "resists never");
            Assert.That(SavageBotCombatPolicy.ShouldUseBuff(eSpellType.SavageDPSBuff, 100, 0, 50, 30), Is.False, "target nearly dead");
            Assert.That(SavageBotCombatPolicy.ShouldUseBuff(eSpellType.SavageDPSBuff, 100, 0, 50, 80), Is.True);
        }

        [Test]
        public void TheRotationWaitsOneSecondBetweenChantsAndFourSecondsAfterTheLast()
        {
            Assert.That(BotChantRotation.DelayAfter(0, 4), Is.EqualTo(1_000));
            Assert.That(BotChantRotation.DelayAfter(2, 4), Is.EqualTo(1_000));
            Assert.That(BotChantRotation.DelayAfter(3, 4), Is.EqualTo(4_000), "after endurance regen, before armor again");
            Assert.That(BotChantRotation.DelayAfter(2, 3), Is.EqualTo(4_000), "a companion has three chants");
            Assert.That(BotChantRotation.NextStep(3, 4), Is.EqualTo(0));
            Assert.That(BotChantRotation.NextStep(0, 4), Is.EqualTo(1));
            Assert.That(BotChantRotation.NextStep(0, 0), Is.EqualTo(0));
        }

        [Test]
        public void ThePaladinChantRotationFollowsTheOwnersOrder()
        {
            // Owner 2026-11-04 (replaces the solo Paladin anchor): in combat armor, damage add, combat heal, endurance regen.
            Assert.That(BotChantRotation.Order(false), Is.EqualTo(new[]
                { eSpellType.SpecArmorFactorBuff, eSpellType.DamageAdd, eSpellType.CombatHeal, eSpellType.EnduranceRegenBuff }));
            Assert.That(BotChantRotation.Order(true), Is.EqualTo(new[]
                { eSpellType.DamageAdd, eSpellType.CombatHeal, eSpellType.EnduranceRegenBuff }), "a companion leaves the armor chant out");
        }
    }
}
