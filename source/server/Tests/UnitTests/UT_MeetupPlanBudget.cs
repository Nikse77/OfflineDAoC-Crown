using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-17: the party meetup near a camp is chosen in budgeted slices.</summary>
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

    [Test]
    public void AfterFiveDeferralsInARowTheWholeSearchRuns()
    {
        int maximum = AutonomousWorldBotController.MaximumMeetupPlanDeferrals;
        Assert.That(maximum, Is.EqualTo(5));
        for (int deferrals = 0; deferrals < maximum; deferrals++)
            Assert.That(AutonomousBotGroupCoordinator.MayBudgetMeetupPlan(deferrals, maximum), Is.True);
        Assert.That(AutonomousBotGroupCoordinator.MayBudgetMeetupPlan(maximum, maximum), Is.False);
    }

    [Test]
    public void ASpentBudgetStopsAndStaysDeferred()
    {
        long now = 0;
        var budget = new AutonomousZoneItinerary.ZoneStepBudget(AutonomousBotGroupCoordinator.MeetupPlanZoneStepMilliseconds, () => now);
        budget.StartClock();
        Assert.That(budget.ShouldStop(), Is.False);
        now += AutonomousBotGroupCoordinator.MeetupPlanZoneStepMilliseconds;
        Assert.That(budget.ShouldStop(), Is.True);
        Assert.That(budget.Deferred, Is.True);
    }
}
