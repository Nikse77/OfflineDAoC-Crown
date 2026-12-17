using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-17: towns that cannot move the meetup are skipped before the member proofs.</summary>
[TestFixture]
public class UT_MeetupPlanBudget
{
    [Test]
    public void OnlyATownMoreThanFiveThousandUnitsCloserMovesTheMeetup()
    {
        var camp = new Vector3(0, 0, 0);
        Assert.That(AutonomousBotGroupCoordinator.TownCanBeatCurrentMeetup(new Vector3(10_000, 0, 0), camp, 20_000), Is.True);
        Assert.That(AutonomousBotGroupCoordinator.TownCanBeatCurrentMeetup(new Vector3(16_000, 0, 0), camp, 20_000), Is.False);
        Assert.That(AutonomousBotGroupCoordinator.TownCanBeatCurrentMeetup(new Vector3(90_000, 0, 0), camp, float.MaxValue), Is.True,
            "a meetup in another region is always beaten");
    }
}
