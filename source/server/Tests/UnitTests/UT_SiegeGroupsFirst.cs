using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-08: in every keep siege the groups go to the door first (the guards engage them there) and only then do
    /// the operators set up the siege engines.
    /// </summary>
    [TestFixture]
    public class UT_SiegeGroupsFirst
    {
        [Test]
        public void AnOperatorWaitsWhileItsGroupIsAwayFromTheDoor() =>
            Assert.That(AutonomousWorldBotController.SiegeOperatorMayMount(false, false, true, 4_000f), Is.False);

        [Test]
        public void AnOperatorMountsOnceItsGroupIsAtTheDoor() =>
            Assert.That(AutonomousWorldBotController.SiegeOperatorMayMount(false, false, true, 900f), Is.True);

        [Test]
        public void TheGroupsGateApproachCountsAsAtTheDoor() =>
            // The groups stop 400-900 units in front of the door (AutonomousRvrApproach.TryGateApproach).
            Assert.That(AutonomousWorldBotController.GroupAtDoorDistance, Is.GreaterThanOrEqualTo(900f));

        [Test]
        public void AnOperatorOnAJobKeepsIt() =>
            Assert.That(AutonomousWorldBotController.SiegeOperatorMayMount(true, false, true, 4_000f), Is.True);

        [Test]
        public void AnOperatorAtAnEngineKeepsIt() =>
            Assert.That(AutonomousWorldBotController.SiegeOperatorMayMount(false, true, true, 4_000f), Is.True);

        [Test]
        public void ABotWithoutALeaderToWaitForIsNotHeld() =>
            Assert.That(AutonomousWorldBotController.SiegeOperatorMayMount(false, false, false, 0f), Is.True);
    }
}
