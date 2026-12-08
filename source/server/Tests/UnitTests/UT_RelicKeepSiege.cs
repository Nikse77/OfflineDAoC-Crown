using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-07 (relic raid, C5b): relic keep doors 1 then 10 or 11; the carrier the raid chooses.</summary>
    [TestFixture]
    public class UT_RelicKeepSiege
    {
        [TestCase(1, false, true)]
        [TestCase(1, true, true)]
        [TestCase(10, false, true)]
        [TestCase(11, false, true)]
        [TestCase(10, true, false)]  // the other inner door is already open
        [TestCase(11, true, false)]
        [TestCase(7, false, false)]
        [TestCase(8, false, false)]
        [TestCase(9, false, false)]
        [TestCase(2, false, false)]
        public void OnlyGateOneAndOneInnerDoor(int number, bool innerPairOpen, bool expected) =>
            Assert.That(AutonomousWorldBotController.RelicDoorRequired(number, innerPairOpen), Is.EqualTo(expected));

        [Test]
        public void ARaidBotWithRoomTakesTheRelic() => Assert.That(RelicRaid.MayTake(true, 2), Is.True);

        [Test]
        public void ABotOutsideTheRaidLeavesItToTheRaid() => Assert.That(RelicRaid.MayTake(false, 10), Is.False);

        [Test]
        public void ARaidBotWithAFullBackpackLeavesItToTheNext() => Assert.That(RelicRaid.MayTake(true, 1), Is.False);
    }
}
