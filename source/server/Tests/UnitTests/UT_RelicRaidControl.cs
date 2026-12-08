using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-08: a running relic raid can be stopped from the dashboard with no wait before the next raid; its row shows the
    /// raid's own phase and deadline and stays filled while the raid runs.
    /// </summary>
    [TestFixture, NonParallelizable]
    public class UT_RelicRaidControl
    {
        private long _now;

        [SetUp]
        public void SetUp()
        {
            _now = 1_000_000;
            RaidSlot.Clock = () => _now;
            RaidSlot.PveRaidRunning = () => false;
            RaidProperties.RAID_COOLDOWN_FAILURE_MINUTES = 10;
            RaidSlot.ResetForTests();
        }

        [TearDown]
        public void TearDown()
        {
            RaidSlot.ResetForTests();
            RaidSlot.Clock = () => GameLoop.GameLoopTime;
            RaidSlot.PveRaidRunning = () => AutonomousRealmRaid.AnyRunning;
        }

        [Test]
        public void AStoppedRaidLeavesNoWaitButAFailedOneDoes()
        {
            Assert.That(RaidSlot.TryBegin(eRaidKind.Relic, eRealm.Albion, out _), Is.True);
            RaidLifecycle.MarkStopped("relic-test-stopped");
            RaidLifecycle.End("relic-test-stopped", false, "Relic raid stopped from the dashboard");
            Assert.That(RaidSlot.TryBegin(eRaidKind.Relic, eRealm.Midgard, out _), Is.True, "a stop sets no wait");
            RaidLifecycle.End("relic-test-failed", false, "Relic raid failed");
            Assert.That(RaidSlot.TryBegin(eRaidKind.Relic, eRealm.Hibernia, out string reason), Is.False, "a failure still waits");
            Assert.That(reason, Is.Not.Empty);
        }

        [Test]
        public void AnUnmarkedRaidKeepsItsOwnWait()
        {
            Assert.That(RaidSlot.TryBegin(eRaidKind.Relic, eRealm.Albion, out _), Is.True);
            RaidLifecycle.MarkStopped("relic-test-late");
            RaidLifecycle.UnmarkStopped("relic-test-late");
            RaidLifecycle.End("relic-test-late", false, "Relic raid failed");
            Assert.That(RaidSlot.TryBegin(eRaidKind.Relic, eRealm.Midgard, out _), Is.False, "the raid that ended on its own still waits");
        }

        private const long March = 60 * 60_000L, Siege = 120 * 60_000L, Now = 10_000_000;

        [Test]
        public void TheRowShowsTheRaidsOwnPhaseAndDeadline()
        {
            Assert.That(RelicRaid.PhaseView(RelicRaid.Phase.Siege, false, Now + 300_000, 0, false, 0, long.MaxValue, Now, March, Siege),
                Is.EqualTo(("Muster", 300_000L)));
            Assert.That(RelicRaid.PhaseView(RelicRaid.Phase.Siege, true, 0, Now - 600_000, false, 0, long.MaxValue, Now, March, Siege),
                Is.EqualTo(("Marching", March - 600_000)));
            Assert.That(RelicRaid.PhaseView(RelicRaid.Phase.Siege, true, 0, Now - 600_000, true, Now - 60_000, long.MaxValue, Now, March, Siege),
                Is.EqualTo(("Battle", Siege - 60_000)));
            Assert.That(RelicRaid.PhaseView(RelicRaid.Phase.Regroup, false, 0, 0, true, 0, Now + 90_000, Now, March, Siege),
                Is.EqualTo(("Regroup", 90_000L)));
            Assert.That(RelicRaid.PhaseView(RelicRaid.Phase.MusterHome, false, 0, 0, true, 0, Now - 5, Now, March, Siege),
                Is.EqualTo(("Home muster", 0L)));
            Assert.That(RelicRaid.PhaseView(RelicRaid.Phase.MarchToPortal, false, 0, 0, true, 0, long.MaxValue, Now, March, Siege).RemainingMilliseconds,
                Is.EqualTo(-1), "a march leg has no deadline");
            Assert.That(RelicRaid.PhaseView(RelicRaid.Phase.MarchHome, false, 0, 0, true, 0, long.MaxValue, Now, March, Siege).Phase,
                Is.EqualTo("March home"));
        }

        [TestCase(2_000L, false, true)]
        [TestCase(500L, false, false)]
        [TestCase(500L, true, true)]
        public void ARaidsEventStaysInTheSnapshotPastItsClock(long expires, bool raid, bool listed) =>
            Assert.That(AutonomousRvrEventLayer.SnapshotKeeps(expires, raid, 1_000), Is.EqualTo(listed));
    }
}
