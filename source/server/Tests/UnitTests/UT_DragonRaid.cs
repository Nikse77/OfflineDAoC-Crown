using DOL.GS;
using NUnit.Framework;
using static DOL.GS.DragonRaid;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-11 (dragon raid C5): the army waits before the lair until the dragon lands, fights it, goes back to the post
    /// when it takes off, fails when fewer than 25% of the army that marched are still at the dragon for a minute, and wins only
    /// by killing it in the fight.
    /// </summary>
    [TestFixture]
    public class UT_DragonRaid
    {
        [TestCase(false, true, false, true)]
        [TestCase(false, false, true, true)]
        [TestCase(false, false, false, false)]
        [TestCase(true, true, false, false)]
        [TestCase(true, true, true, false)]
        public void TheDragonCountsAsLanded(bool flying, bool nearLair, bool inCombat, bool expected) =>
            Assert.That(Landed(flying, nearLair, inCombat), Is.EqualTo(expected));

        [TestCase(true, false, true)]
        [TestCase(true, true, false)]
        [TestCase(false, false, false)]
        public void TheDragonTookOffOnlyFlyingAndOutOfCombat(bool flying, bool inCombat, bool expected) =>
            Assert.That(TookOff(flying, inCombat), Is.EqualTo(expected));

        [TestCase(19, 80, true)]
        [TestCase(20, 80, false)]
        [TestCase(0, 80, true)]
        [TestCase(0, 0, false)]
        [TestCase(14, 56, false)]
        [TestCase(13, 56, true)]
        public void TheArmyIsWipedOutUnderAQuarterOfThoseWhoMarched(int near, int army, bool expected) =>
            Assert.That(ArmyWipedOut(near, army), Is.EqualTo(expected));

        [TestCase(0L, false, 9_999_999L, false)]
        [TestCase(1_000L, false, 3_601_000L, true)]
        [TestCase(1_000L, false, 3_600_999L, false)]
        [TestCase(1_000L, true, 9_999_999L, false)]
        public void TheMarchTimesOutOnlyAfterTheOrderAndBeforeArrival(long marchTick, bool arrived, long now, bool expected) =>
            Assert.That(MarchTimedOut(marchTick, arrived, now, 3_600_000L), Is.EqualTo(expected));

        [TestCase(Phase.Fight, true)]
        [TestCase(Phase.Wait, false)]
        [TestCase(Phase.Gather, false)]
        public void OnlyADeathInTheFightIsASuccess(Phase phase, bool expected) =>
            Assert.That(DeathIsSuccess(phase), Is.EqualTo(expected));

        [Test]
        public void EveryPostBeforeALairIsInsideTheWipeRadius() => Assert.Multiple(() =>
        {
            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                System.Numerics.Vector3 front = ArmyMusterPoints.WantedPoint(ArmyMusterPoints.DragonFrontSite(realm));
                Point3D lair = DragonLairPlacement.Home(realm);
                float distance = System.Numerics.Vector2.Distance(new(front.X, front.Y), new(lair.X, lair.Y));
                Assert.That(distance, Is.LessThan(WipeRadius), realm.ToString());
            }
        });

        [Test]
        public void EachRealmHuntsItsOwnDragon() => Assert.Multiple(() =>
        {
            Assert.That(DragonName(eRealm.Albion), Is.EqualTo("Golestandt"));
            Assert.That(DragonName(eRealm.Midgard), Is.EqualTo("Gjalpinulva"));
            Assert.That(DragonName(eRealm.Hibernia), Is.EqualTo("Cuuldurach"));
            Assert.That(DragonName(eRealm.None), Is.Null);
            Assert.That(DragonRegion(eRealm.Albion), Is.EqualTo((ushort)1));
            Assert.That(DragonRegion(eRealm.Midgard), Is.EqualTo((ushort)100));
            Assert.That(DragonRegion(eRealm.Hibernia), Is.EqualTo((ushort)200));
        });

        // Owner 2026-12-11 (C7): the dashboard's dragon rows and the raid's bots under them.
        [TestCase(eRealm.Albion, "dragon-albion")]
        [TestCase(eRealm.Midgard, "dragon-midgard")]
        [TestCase(eRealm.Hibernia, "dragon-hibernia")]
        public void EachDragonRowHasItsRealm(eRealm realm, string id)
        {
            Assert.That(RowId(realm), Is.EqualTo(id));
            Assert.That(RealmOfRowId(id), Is.EqualTo(realm));
            Assert.That(RowIdOfTarget("raid-" + id), Is.EqualTo(id));
        }

        [TestCase("epic-albion")]
        [TestCase("rvr-keep-50")]
        [TestCase("dragon-mordor")]
        [TestCase("")]
        [TestCase(null)]
        public void OtherIdsAreNoDragonRows(string id)
        {
            Assert.That(RealmOfRowId(id), Is.EqualTo(eRealm.None));
            Assert.That(RowIdOfTarget(id), Is.EqualTo(id));
            Assert.That(RowId(eRealm.None), Is.Null);
        }

        [Test]
        public void TheDashboardShowsTheRaidsOwnDeadlines() => Assert.Multiple(() =>
        {
            Assert.That(PhaseView(Phase.Gather, false, 70_000, 0, 10_000, 600_000), Is.EqualTo(("Muster", 60_000L)));
            Assert.That(PhaseView(Phase.Gather, false, 0, 0, 10_000, 600_000), Is.EqualTo(("Muster", -1L)));
            Assert.That(PhaseView(Phase.Gather, true, 70_000, 100_000, 400_000, 600_000), Is.EqualTo(("Marching", 300_000L)));
            Assert.That(PhaseView(Phase.Gather, true, 70_000, 100_000, 900_000, 600_000), Is.EqualTo(("Marching", 0L)));
            Assert.That(PhaseView(Phase.Wait, true, 70_000, 100_000, 900_000, 600_000), Is.EqualTo(("Waiting for landing", -1L)));
            Assert.That(PhaseView(Phase.Fight, true, 70_000, 100_000, 900_000, 600_000), Is.EqualTo(("Battle", -1L)));
            Assert.That(PhaseView(Phase.Celebrate, true, 70_000, 100_000, 900_000, 600_000), Is.EqualTo(("Celebration", -1L)));
        });

        // Owner 2026-12-19: 20 s of celebration once nobody fights, and the raid ends after one minute at the latest.
        [TestCase(0L, false, false)]
        [TestCase(19_999L, false, false)]
        [TestCase(20_000L, false, true)]
        [TestCase(20_000L, true, false)]
        [TestCase(59_999L, true, false)]
        [TestCase(60_000L, true, true)]
        public void TheArmyCelebratesTwentySecondsAndAMinuteAtMost(long sinceDeath, bool anyFighting, bool over) =>
            Assert.That(CelebrationOver(sinceDeath, anyFighting), Is.EqualTo(over));

        [Test]
        public void OnlyTheFightsDeathStartsTheCelebration() => Assert.Multiple(() =>
        {
            Assert.That(DeathIsSuccess(Phase.Fight), Is.True);
            Assert.That(DeathIsSuccess(Phase.Celebrate), Is.False, "the celebration follows the success, it is no second death");
        });

        [Test]
        public void TheRaidSlotNamesADragonRaid()
        {
            RaidSlot.Clock = () => 1_000_000;
            RaidSlot.PveRaidRunning = () => false;
            RaidSlot.ResetForTests();
            try
            {
                Assert.That(RaidSlot.TryBegin(eRaidKind.Dragon, eRealm.Albion, out _), Is.True);
                Assert.That(RaidSlot.TryBegin(eRaidKind.Relic, eRealm.Midgard, out string reason), Is.False);
                Assert.That(reason, Does.Contain("dragon raid of Albion"));
            }
            finally
            {
                RaidSlot.ResetForTests();
                RaidSlot.Clock = () => GameLoop.GameLoopTime;
                RaidSlot.PveRaidRunning = () => AutonomousRealmRaid.AnyRunning;
            }
        }
    }
}
