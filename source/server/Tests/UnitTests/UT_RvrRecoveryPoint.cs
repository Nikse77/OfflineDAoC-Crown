using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-02: a broken route must never send an RvR bot to its capital - the capital is where its group is
    /// not, so the bot walks back empty while the army starves at the muster. It goes to its army's muster, else to its
    /// realm's border keep, and only to a point that is a real hop away from where it stands.
    /// </summary>
    [TestFixture]
    public class UT_RvrRecoveryPoint
    {
        private static readonly AutonomousRvrRecovery.RecoveryPoint Muster =
            new(1, new Vector3(605_743f, 293_676f, 4_839f), "the portal outpost");
        private static readonly AutonomousRvrRecovery.RecoveryPoint BorderKeep =
            new(200, new Vector3(333_229f, 419_539f, 5_336f), "Druim Ligen");

        [Test]
        public void TheMusterIsChosenBeforeTheBorderKeep()
        {
            bool picked = AutonomousRvrRecovery.TryPick(rvrDuty: true, new Vector3(0f, 0f, 0f),
                new[] { Muster, BorderKeep }, out var chosen);

            Assert.That(picked, Is.True);
            Assert.That(chosen.Name, Is.EqualTo(Muster.Name));
        }

        [Test]
        public void TheBorderKeepIsUsedWhenTheMusterIsUnderfoot()
        {
            bool picked = AutonomousRvrRecovery.TryPick(rvrDuty: true, Muster.Position,
                new[] { Muster, BorderKeep }, out var chosen);

            Assert.That(picked, Is.True);
            Assert.That(chosen.Name, Is.EqualTo(BorderKeep.Name));
        }

        [Test]
        public void ABotAtTheMusterOfAForeignFrontierGoesToItsOwnBorderKeepNotItsCapital()
        {
            // Midgard at the Hadrian portal outpost of Albion's frontier (region 1): the muster is underfoot and Midgard has
            // no keep in region 1; its own border keep is Svasud Faste.
            var current = new Vector3(655_200f, 293_217f, 4_879f);
            var candidates = AutonomousRvrRecovery.Candidates(DOL.GS.eRealm.Midgard, 1, current);

            Assert.That(AutonomousRvrRecovery.TryPick(rvrDuty: true, current, candidates, out var chosen), Is.True);
            Assert.That(chosen.RegionId, Is.EqualTo((ushort)100));
            Assert.That(chosen.Name, Is.EqualTo("Svasud Faste"));
        }

        [Test]
        public void ABotInItsOwnFrontierStillStaysInThatRegion()
        {
            var candidates = AutonomousRvrRecovery.Candidates(DOL.GS.eRealm.Hibernia, 200, new Vector3(425_000f, 480_000f, 2_000f));

            Assert.That(AutonomousRvrRecovery.TryPick(rvrDuty: true, new Vector3(425_000f, 480_000f, 2_000f), candidates, out var chosen), Is.True);
            Assert.That(chosen.RegionId, Is.EqualTo((ushort)200));
        }

        [Test]
        public void APointUnderTheBotNeverCountsAsRepair()
        {
            bool picked = AutonomousRvrRecovery.TryPick(rvrDuty: true, Muster.Position,
                new[] { Muster }, out _);

            Assert.That(picked, Is.False);
        }

        [Test]
        public void ANonRvrBotIsNotRelocatedByThisRule()
        {
            Assert.That(AutonomousRvrRecovery.TryPick(rvrDuty: false, new Vector3(0f, 0f, 0f),
                new[] { Muster, BorderKeep }, out _), Is.False);
        }

        // Owner 2026-11-20: a rendezvous is never off the mesh (a leader on a Breifine ledge, z 6995, held its party for 20 minutes).
        [Test]
        public void ARendezvousWithGroundAtItsHeightIsNotMovedNorTestedForMainGround()
        {
            Vector3 point = new(100f, 100f, 6_995f);
            Vector3? ground = AutonomousRvrRecovery.GroundedRendezvous(point,
                desired => new Vector3(desired.X + 10f, desired.Y, 6_950f), _ => false);

            Assert.That(ground, Is.EqualTo(point));
        }

        [Test]
        public void ARendezvousWithNoGroundAnywhereNearIsRefused()
        {
            Assert.That(AutonomousRvrRecovery.GroundedRendezvous(new Vector3(0f, 0f, 6_995f), _ => null, _ => true), Is.Null);
        }

        [Test]
        public void ARendezvousOnALedgeTakesTheNearestMainGroundAround()
        {
            // No mesh under the point or within 250 units of it; main ground exists 300 units to the east, 60 lower.
            Vector3 point = new(0f, 0f, 6_995f);
            Vector3? ground = AutonomousRvrRecovery.GroundedRendezvous(point,
                desired => desired.X > 250f ? new Vector3(desired.X, desired.Y, 6_935f) : null,
                _ => true);

            Assert.That(ground.HasValue, Is.True);
            Assert.That(ground.Value.X, Is.EqualTo(300f).Within(0.01f));
            Assert.That(ground.Value.Z, Is.EqualTo(6_935f));
        }

        [Test]
        public void AFloorAroundThatIsNotTheMainGroundIsNotTaken()
        {
            Vector3 point = new(0f, 0f, 6_995f);
            Assert.That(AutonomousRvrRecovery.GroundedRendezvous(point,
                desired => desired == point ? null : new Vector3(desired.X, desired.Y, 6_990f), _ => false), Is.Null);
        }

        [Test]
        public void AFloorTooFarAboveOrBelowIsNotTaken()
        {
            Vector3 point = new(0f, 0f, 6_995f);
            Assert.That(AutonomousRvrRecovery.GroundedRendezvous(point,
                desired => desired == point ? null : new Vector3(desired.X, desired.Y, 6_995f - AutonomousRvrRecovery.MaximumReplacementHeightGap - 1f),
                _ => true), Is.Null);
        }
    }
}
