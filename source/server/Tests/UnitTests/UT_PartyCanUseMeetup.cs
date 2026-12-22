using System.Collections.Generic;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-22: one member proves the walk to a meetup, the others only need a slot there.</summary>
[TestFixture]
public class UT_PartyCanUseMeetup
{
    private static readonly string[] Party = ["leader", "healer", "tank"];

    [Test]
    public void OnlyTheWalkerProvesTheWalk()
    {
        var walked = new List<string>();
        bool usable = AutonomousRendezvousNavigation.PartyCanUseMeetup(Party, "leader", _ => true,
            member => { walked.Add(member); return true; });
        Assert.That(usable, Is.True);
        Assert.That(walked, Is.EqualTo(new[] { "leader" }));
    }

    [Test]
    public void AWalkerWithoutARouteRejectsTheMeetup() =>
        Assert.That(AutonomousRendezvousNavigation.PartyCanUseMeetup(Party, "leader", _ => true, _ => false), Is.False);

    [Test]
    public void AMemberWithoutASlotRejectsTheMeetupBeforeAnyWalkIsSearched()
    {
        int walks = 0;
        bool usable = AutonomousRendezvousNavigation.PartyCanUseMeetup(Party, "leader", member => member != "tank",
            _ => { walks++; return true; });
        Assert.That(usable, Is.False);
        Assert.That(walks, Is.Zero);
    }

    [Test]
    public void NobodyInTheRegionMeansNoWalkToProve() =>
        Assert.That(AutonomousRendezvousNavigation.PartyCanUseMeetup(Party, null, _ => true, _ => false), Is.True);

    [TestCase(0, 249, false)]
    [TestCase(0, 250, true)]
    [TestCase(1000, 6000, true)]
    public void ASerialStepIsSlowFromAQuarterSecond(long start, long now, bool slow) =>
        Assert.That(SlowSerialWork.IsSlow(start, now), Is.EqualTo(slow));
}
