using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_AutonomousRecoveryWakePolicy
    {
        [Test]
        public void SoloRvrRestIsNotWokenByTheGenericWake()
        {
            Assert.That(AutonomousRecoveryWakePolicy.IsSoloRvrRestEligible(
                isRvr: true, grouped: false, moving: false, restBlocked: false, hostileTarget: false), Is.True);
            Assert.That(AutonomousRecoveryWakePolicy.ShouldWakeRecovery(
                isRecoveryResting: true, recoveringAtCurrentCamp: false, dungeonRouteResting: false,
                battlegroundPortalRest: false, battlegroundRegroupRest: false, regroupPhase: false,
                townIdle: false, soloRvrRest: true), Is.False);
        }

        [TestCase(true, false, false)] // enemy or aggro blocks rest
        [TestCase(false, true, false)] // hostile target
        [TestCase(false, false, true)] // movement
        public void EnemyAggroOrMovementWakesTheSoloRvrRest(bool restBlocked, bool hostileTarget, bool moving)
        {
            Assert.That(AutonomousRecoveryWakePolicy.IsSoloRvrRestEligible(
                isRvr: true, grouped: false, moving: moving, restBlocked: restBlocked,
                hostileTarget: hostileTarget), Is.False);
            Assert.That(AutonomousRecoveryWakePolicy.ShouldWakeRecovery(
                isRecoveryResting: true, recoveringAtCurrentCamp: false, dungeonRouteResting: false,
                battlegroundPortalRest: false, battlegroundRegroupRest: false, regroupPhase: false,
                townIdle: false, soloRvrRest: false), Is.True);
        }

        [Test]
        public void SoloRvrRestRequiresRvRSoloStationaryOutOfCombat()
        {
            Assert.That(AutonomousRecoveryWakePolicy.IsSoloRvrRestEligible(
                isRvr: false, grouped: false, moving: false, restBlocked: false, hostileTarget: false), Is.False);
            Assert.That(AutonomousRecoveryWakePolicy.IsSoloRvrRestEligible(
                isRvr: true, grouped: true, moving: false, restBlocked: false, hostileTarget: false), Is.False);
        }

        [Test]
        public void ExistingWakeExemptionsStillKeepRecovery()
        {
            Assert.That(AutonomousRecoveryWakePolicy.ShouldWakeRecovery(true, true, false, false, false, false,
                false, false), Is.False); // current camp
            Assert.That(AutonomousRecoveryWakePolicy.ShouldWakeRecovery(true, false, true, false, false, false,
                false, false), Is.False); // dungeon route
            Assert.That(AutonomousRecoveryWakePolicy.ShouldWakeRecovery(true, false, false, true, false, false,
                false, false), Is.False); // battleground portal
            Assert.That(AutonomousRecoveryWakePolicy.ShouldWakeRecovery(true, false, false, false, true, false,
                false, false), Is.False); // battleground regroup
            Assert.That(AutonomousRecoveryWakePolicy.ShouldWakeRecovery(true, false, false, false, false, true,
                false, false), Is.False); // Regrouping phase
            Assert.That(AutonomousRecoveryWakePolicy.ShouldWakeRecovery(true, false, false, false, false, false,
                true, false), Is.False); // town idle
        }

        [Test]
        public void NoActiveRecoveryIsNotWoken()
        {
            Assert.That(AutonomousRecoveryWakePolicy.ShouldWakeRecovery(
                isRecoveryResting: false, recoveringAtCurrentCamp: false, dungeonRouteResting: false,
                battlegroundPortalRest: false, battlegroundRegroupRest: false, regroupPhase: false,
                townIdle: false, soloRvrRest: false), Is.False);
        }
    }
}
