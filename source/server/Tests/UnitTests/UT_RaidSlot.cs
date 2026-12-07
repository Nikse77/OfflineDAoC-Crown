using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-07 (relic raid plan): one raid at a time on the server, then a wait of 30 minutes after a success and 10 after a failure.</summary>
    [TestFixture]
    public class UT_RaidSlot
    {
        private long _now;

        [SetUp]
        public void SetUp()
        {
            _now = 1_000_000;
            RaidSlot.Clock = () => _now;
            RaidSlot.PveRaidRunning = () => false;
            RaidProperties.RAID_COOLDOWN_SUCCESS_MINUTES = 30;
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
        public void ASecondRaidIsRefusedWhileOneRuns()
        {
            Assert.That(RaidSlot.TryBegin(eRaidKind.Relic, eRealm.Albion, out _), Is.True);
            Assert.That(RaidSlot.TryBegin(eRaidKind.Relic, eRealm.Midgard, out string reason), Is.False);
            Assert.That(reason, Does.Contain("Only one raid at a time"));
            Assert.That(RaidSlot.Current.Realm, Is.EqualTo(eRealm.Albion));
        }

        [Test]
        public void APveExpeditionBlocksTheStart()
        {
            RaidSlot.PveRaidRunning = () => true;
            Assert.That(RaidSlot.TryBegin(eRaidKind.Relic, eRealm.Hibernia, out string reason), Is.False);
            Assert.That(reason, Does.Contain("PvE expedition"));
            Assert.That(RaidSlot.IsBusy, Is.False);
        }

        [TestCase(true, 30)]
        [TestCase(false, 10)]
        public void TheWaitDependsOnTheOutcome(bool success, int minutes)
        {
            RaidSlot.TryBegin(eRaidKind.Relic, eRealm.Albion, out _);
            RaidSlot.End(success);
            _now += minutes * 60_000L - 1;
            Assert.That(RaidSlot.TryBegin(eRaidKind.Relic, eRealm.Albion, out string reason), Is.False);
            Assert.That(reason, Does.Contain("1 minute"));
            _now += 1;
            Assert.That(RaidSlot.TryBegin(eRaidKind.Relic, eRealm.Albion, out _), Is.True);
        }

        [Test]
        public void EndingWithoutARaidStartsNoWait()
        {
            RaidSlot.End(false);
            Assert.That(RaidSlot.TryBegin(eRaidKind.Relic, eRealm.Albion, out _), Is.True);
        }

        [TestCase("10,10,5", new[] { 10, 10, 5 })]
        [TestCase(" 10 , x, -3, 0,5 ", new[] { 10, 5 })]
        [TestCase("", new int[0])]
        [TestCase(null, new int[0])]
        public void MusterExtensionsAreRead(string value, int[] expected) =>
            Assert.That(RaidProperties.ParseMinutesList(value), Is.EqualTo(expected));
    }
}
