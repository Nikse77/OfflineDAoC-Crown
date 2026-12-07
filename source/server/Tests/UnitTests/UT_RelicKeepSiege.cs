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

        private static RelicRaid.CarrierCandidate C(string key, float distance, int slots = 5, bool king = false, bool alive = true) =>
            new(key, alive, distance, slots, king);

        [Test]
        public void TheNearestOutsideTheKingsGroupIsChosen() =>
            Assert.That(RelicRaid.PickCarrier(new[] { C("king-group", 100, king: true), C("far", 900), C("near", 400) })?.Key, Is.EqualTo("near"));

        [Test]
        public void TheKingsGroupCarriesWhenNobodyElseCan() =>
            Assert.That(RelicRaid.PickCarrier(new[] { C("king-group", 100, king: true), C("full", 50, slots: 1) })?.Key, Is.EqualTo("king-group"));

        [Test]
        public void NobodyDeadOrOutOfReachOrFull() =>
            Assert.That(RelicRaid.PickCarrier(new[] { C("dead", 10, alive: false), C("far", 1_501), C("full", 10, slots: 1) }), Is.Null);
    }
}
