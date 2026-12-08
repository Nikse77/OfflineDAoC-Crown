using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-08: the siege operator goes to its engine with its whole party behind it, and a party mans more rams or a
    /// single engine of another kind.
    /// </summary>
    [TestFixture]
    public class UT_SiegeGroupEscort
    {
        [TestCase(BotSiegeKind.Ram)]
        [TestCase(BotSiegeKind.Trebuchet)]
        [TestCase(BotSiegeKind.Catapult)]
        [TestCase(BotSiegeKind.Ballista)]
        public void APartyWithoutEnginesMayTakeAny(BotSiegeKind kind) =>
            Assert.That(AutonomousSiegeJobs.GroupMayTake([], kind), Is.True);

        [Test]
        public void APartyWithARamMayTakeASecondRam() =>
            Assert.That(AutonomousSiegeJobs.GroupMayTake([BotSiegeKind.Ram], BotSiegeKind.Ram), Is.True);

        [TestCase(BotSiegeKind.Trebuchet)]
        [TestCase(BotSiegeKind.Catapult)]
        [TestCase(BotSiegeKind.Ballista)]
        public void APartyWithARamTakesNoOtherEngine(BotSiegeKind kind) =>
            Assert.That(AutonomousSiegeJobs.GroupMayTake([BotSiegeKind.Ram], kind), Is.False);

        [TestCase(BotSiegeKind.Ram)]
        [TestCase(BotSiegeKind.Catapult)]
        public void APartyWithAnotherEngineTakesNothingMore(BotSiegeKind kind) =>
            Assert.That(AutonomousSiegeJobs.GroupMayTake([BotSiegeKind.Trebuchet], kind), Is.False);
    }
}
