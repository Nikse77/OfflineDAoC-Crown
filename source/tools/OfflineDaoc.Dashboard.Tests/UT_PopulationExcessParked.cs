using System.Linq;
using NUnit.Framework;
using OfflineDaoc.Launcher;

namespace DOL.GS.Tests;

/// <summary>Owner 2026-12-21: at most a set number of parked bots per realm and band; the rest are deleted.</summary>
[TestFixture]
public sealed class UT_PopulationExcessParked
{
    private const int Cleric = 6;

    private static PopulationBotState Parked(long id, int level = 36, int realm = 1, bool online = false,
        string effective = "parked", string parkedUtc = "2026-12-20T10:00:00Z") =>
        new(id, realm, level, Cleric, online, false, "parked", effective, false, false,
            parkedUtc, parkedUtc, "", "Park");

    private static PopulationBotState Active(long id, int level = 36) =>
        new(id, 1, level, Cleric, true, false, "active", "active", false, false, "", "", "", "");

    [Test]
    public void TheLowestLevelsBeyondTheMaximumAreChosen()
    {
        var states = new[] { Parked(1, 36), Parked(2, 44), Parked(3, 36), Parked(4, 48), Active(5) };
        var chosen = PopulationPlan.ChooseExcessParked(states, 1, PopulationBand.Levels36To49, 2);
        Assert.That(chosen.Select(bot => bot.BotId), Is.EquivalentTo(new long[] { 1, 3 }));
    }

    [Test]
    public void AtEqualLevelTheMostRecentlyParkedGoesFirst()
    {
        var states = new[] { Parked(1, parkedUtc: "2026-12-01T10:00:00Z"), Parked(2, parkedUtc: "2026-12-21T10:00:00Z") };
        var chosen = PopulationPlan.ChooseExcessParked(states, 1, PopulationBand.Levels36To49, 1);
        Assert.That(chosen.Single().BotId, Is.EqualTo(2), "the longest parked is resumed first, so it is kept");
    }

    [Test]
    public void AtOrBelowTheMaximumNothingIsChosen()
    {
        var states = new[] { Parked(1), Parked(2), Active(3), Active(4), Active(5) };
        Assert.That(PopulationPlan.ChooseExcessParked(states, 1, PopulationBand.Levels36To49, 2), Is.Empty);
    }

    [Test]
    public void OnlyTheRealmAndBandAskedAreCounted()
    {
        var states = new[] { Parked(1, realm: 2), Parked(2, level: 50), Parked(3) };
        Assert.That(PopulationPlan.ChooseExcessParked(states, 1, PopulationBand.Levels36To49, 1), Is.Empty);
    }

    [Test]
    public void ABotNotYetParkedByTheServerOrStillOnlineIsNeverDeleted()
    {
        var states = new[] { Parked(1, effective: "active"), Parked(2, online: true), Parked(3) };
        var chosen = PopulationPlan.ChooseExcessParked(states, 1, PopulationBand.Levels36To49, 0);
        Assert.That(chosen.Select(bot => bot.BotId), Is.EquivalentTo(new long[] { 3 }));
    }
}
