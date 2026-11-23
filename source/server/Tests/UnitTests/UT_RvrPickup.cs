using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-02: "un membro che fa release aspetta dove sta che il leader sia a tiro (2000 unità?) e lo
    /// raggiunge per rientrare in formazione", and the leader "lo va a prendere" until then.
    /// </summary>
    [TestFixture]
    public class UT_RvrPickup
    {
        [Test]
        public void TheMeetingDistanceIsTheOwnersTwoThousand()
        {
            Assert.That(AutonomousRvrPickup.PickupRadius, Is.EqualTo(2_000));
            Assert.That(AutonomousRvrPickup.FetchRadius, Is.EqualTo(600));
            Assert.That(AutonomousRvrPickup.LeashRadius, Is.EqualTo(2_000));
        }

        [Test]
        public void AReleasedMemberJoinsOnlyInsideTheMeetingDistance()
        {
            Assert.That(AutonomousRvrPickup.MemberJoinsLeader(1_999), Is.True);
            Assert.That(AutonomousRvrPickup.MemberJoinsLeader(2_000), Is.True);
            Assert.That(AutonomousRvrPickup.MemberJoinsLeader(2_001), Is.False);
        }

        [Test]
        public void TheLeaderWalksOnToTheComradeAndOnlyGivesUpClose()
        {
            Assert.That(AutonomousRvrPickup.LeaderKeepsFetching(40_000), Is.True);
            Assert.That(AutonomousRvrPickup.LeaderKeepsFetching(2_001), Is.True);
            Assert.That(AutonomousRvrPickup.LeaderKeepsFetching(2_000), Is.True,
                "the leader does not stop at the meeting distance - the comrade joins it there, the leader walks on");
            Assert.That(AutonomousRvrPickup.LeaderKeepsFetching(601), Is.True);
            Assert.That(AutonomousRvrPickup.LeaderKeepsFetching(600), Is.False);
            Assert.That(AutonomousRvrPickup.LeaderKeepsFetching(0), Is.False);
        }

        [Test]
        public void AFighterBeyondTheRadiusDropsTheChase()
        {
            Assert.That(AutonomousRvrPickup.MemberReturnsToFormation(2_000), Is.False);
            Assert.That(AutonomousRvrPickup.MemberReturnsToFormation(2_001), Is.True);
            Assert.That(AutonomousRvrPickup.MemberReturnsToFormation(9_000), Is.True);
        }

        [Test]
        public void TheLeaderIsLeashedTheSameWayByItsNearestMember()
        {
            Assert.That(AutonomousRvrPickup.LeaderMustReturn(2_000), Is.False);
            Assert.That(AutonomousRvrPickup.LeaderMustReturn(2_001), Is.True);
            Assert.That(AutonomousRvrPickup.LeaderMustReturn(30_000), Is.True);
        }

        [Test]
        public void ALeaderThatReleasedAtTheKeepWaitsForTheWholeParty()
        {
            // "sono rellati al keep ma non hanno rigruppato, sono partiti uno alla volta".
            Assert.That(AutonomousRvrPickup.PartyMayLeaveKeep(2_000, 0), Is.True);
            Assert.That(AutonomousRvrPickup.PartyMayLeaveKeep(2_001, 0), Is.False);
            Assert.That(AutonomousRvrPickup.PartyMayLeaveKeep(20_000, 60_000), Is.False);
            Assert.That(AutonomousRvrPickup.PartyMayLeaveKeep(20_000, AutonomousRvrPickup.KeepGatherMilliseconds), Is.True);
        }

        [Test]
        public void ANewFrontierWaitsForAReleasedMember()
        {
            Assert.That(AutonomousRvrPickup.FrontierChangeBlocked(new ushort[] { }, 1), Is.False, "no released member");
            Assert.That(AutonomousRvrPickup.FrontierChangeBlocked(new ushort[] { 1 }, 1), Is.False,
                "crossing to the waiting member's region is how the leader fetches it");
            Assert.That(AutonomousRvrPickup.FrontierChangeBlocked(new ushort[] { 1 }, 100), Is.True,
                "a different frontier waits for the released member");
            Assert.That(AutonomousRvrPickup.FrontierChangeBlocked(new ushort[] { 1, 100 }, 1), Is.False,
                "the first waiting member's region can still be reached");
            Assert.That(AutonomousRvrPickup.FrontierChangeBlocked(new ushort[] { 1, 100 }, 200), Is.True);
        }
    }
}
