using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-21: a party proves a town near its camp once, from its current meetup, not once per member.</summary>
[TestFixture]
public class UT_MeetupTownThroughMeetup
{
    [Test]
    public void TheTownIsProvenWithOneSearchFromTheMeetup()
    {
        int searches = 0;
        bool reached = AutonomousRendezvousNavigation.PartyReachesTownThroughMeetup(() => true, () => { searches++; return true; });
        Assert.That(reached, Is.True);
        Assert.That(searches, Is.EqualTo(1));
    }

    [Test]
    public void ASlotThatCannotBePlacedRejectsTheTownBeforeAnySearch()
    {
        int searches = 0;
        bool reached = AutonomousRendezvousNavigation.PartyReachesTownThroughMeetup(() => false, () => { searches++; return true; });
        Assert.That(reached, Is.False);
        Assert.That(searches, Is.EqualTo(0), "the cheap local slots first");
    }

    [Test]
    public void ATownTheMeetupCannotReachIsRejected()
    {
        Assert.That(AutonomousRendezvousNavigation.PartyReachesTownThroughMeetup(() => true, () => false), Is.False);
    }
}
