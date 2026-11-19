using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-19: a party that changes frontier walks to the porter together, and its leader writes the rendezvous on the
    /// far side only once it stands at the porter. Writing it at the start of the walk put the party back to "Leader staging",
    /// the phase where a member may cross alone, and eight bots walked in single file.
    /// </summary>
    [TestFixture]
    public class UT_FrontierRendezvousAnchor
    {
        [TestCase(0)]
        [TestCase(1_500)]
        [TestCase(AutonomousFrontierTransport.PartyWalkEndRadius)]
        public void TheLeaderAnchorsTheFarSideAtThePorter(int distance) =>
            Assert.That(AutonomousFrontierTransport.LeaderMayAnchorFarSide(distance), Is.True);

        [TestCase(AutonomousFrontierTransport.PartyWalkEndRadius + 1)]
        [TestCase(59_477)]
        public void TheLeaderDoesNotAnchorItWhileItIsStillWalking(int distance) =>
            Assert.That(AutonomousFrontierTransport.LeaderMayAnchorFarSide(distance), Is.False);
    }
}
