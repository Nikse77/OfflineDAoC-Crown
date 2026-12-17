using System.Collections.Generic;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-17: party members near a member that already proved its zone step borrow it.</summary>
[TestFixture]
public class UT_RendezvousProvenMember
{
    private static readonly List<(ushort ZoneId, Vector3 Position)> Proven = new() { (5, new Vector3(1000, 1000, 0)) };

    [Test]
    public void ANearbyMemberInTheSameZoneWithACorridorBorrowsTheProof()
    {
        int corridors = 0;
        bool reached = AutonomousRendezvousNavigation.CanReachThroughProvenMember(5, new Vector3(1500, 1200, 0), Proven,
            _ => { corridors++; return true; });
        Assert.That(reached, Is.True);
        Assert.That(corridors, Is.EqualTo(1));
    }

    [Test]
    public void WithoutALocalCorridorTheMemberRunsItsOwnSearch()
    {
        Assert.That(AutonomousRendezvousNavigation.CanReachThroughProvenMember(5, new Vector3(1500, 1200, 0), Proven, _ => false),
            Is.False, "a wall or a ledge between them");
    }

    [Test]
    public void AnotherZoneOrAFarMemberIsNotEvenTested()
    {
        int corridors = 0;
        bool otherZone = AutonomousRendezvousNavigation.CanReachThroughProvenMember(6, new Vector3(1100, 1000, 0), Proven,
            _ => { corridors++; return true; });
        float far = AutonomousRendezvousNavigation.ProvenMemberReach + 1;
        bool tooFar = AutonomousRendezvousNavigation.CanReachThroughProvenMember(5, new Vector3(1000 + far, 1000, 0), Proven,
            _ => { corridors++; return true; });
        Assert.That(otherZone, Is.False);
        Assert.That(tooFar, Is.False);
        Assert.That(corridors, Is.Zero);
    }

    [Test]
    public void NoProvenMemberMeansNoShortcut()
    {
        Assert.That(AutonomousRendezvousNavigation.CanReachThroughProvenMember(5, Vector3.Zero,
            new List<(ushort, Vector3)>(), _ => true), Is.False);
    }
}
