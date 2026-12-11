using DOL.GS.Keeps;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-11: in a relic keep, gate 1 and door 10 or 11 open open every door of the keep, both inner doors
    /// included.</summary>
    [TestFixture]
    public class UT_RelicKeepAllDoors
    {
        [Test]
        public void GateAndInnerDoorOpenOpenEveryDoor() => Assert.That(RelicKeepDoors.AllDoorsOpen(true, true), Is.True);

        [Test]
        public void TheGateAloneOpensNothing() => Assert.That(RelicKeepDoors.AllDoorsOpen(true, false), Is.False);

        [Test]
        public void AnInnerDoorAloneOpensNothing() => Assert.That(RelicKeepDoors.AllDoorsOpen(false, true), Is.False);

        [TestCase(1, true)]
        [TestCase(10, true)]
        [TestCase(11, true)]
        [TestCase(3, false)]
        [TestCase(7, false)]
        public void OnlyGateOneAndTheInnerDoorsDecide(int number, bool deciding) =>
            Assert.That(RelicKeepDoors.IsDeciding(number), Is.EqualTo(deciding));

        [TestCase(1, false)]
        [TestCase(3, true)]
        [TestCase(7, true)]
        [TestCase(10, true)]
        [TestCase(11, true)]
        public void BothInnerDoorsFollowTheRule(int number, bool follows) =>
            Assert.That(RelicKeepDoors.FollowsTheRule(number), Is.EqualTo(follows));

        [Test]
        public void APosternOpenedByTheRuleClosesAgain() => Assert.That(RelicKeepDoors.ClosesAgain(false, 0), Is.True);

        [Test]
        public void ABrokenDoorStaysOpen() => Assert.That(RelicKeepDoors.ClosesAgain(true, 10), Is.False);

        [Test]
        public void AnIntactDoorOpenedByTheRuleClosesAgain() => Assert.That(RelicKeepDoors.ClosesAgain(true, 100), Is.True);

        [Test]
        public void ADoorAboveTenPercentIsNoLongerBroken() => Assert.That(RelicKeepDoors.ClosesAgain(true, 11), Is.True);

        [Test]
        public void TheCloseThresholdIsTenPercent() => Assert.That(DOL.GS.Keeps.GameKeepDoor.DOOR_CLOSE_THRESHOLD, Is.EqualTo(10));
    }
}
