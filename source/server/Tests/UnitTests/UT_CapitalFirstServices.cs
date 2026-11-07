using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Owner 2026-11-07: after a restart 48 level-50 bots left their border keep for a trainer or a town of the Shrouded Isles and lost
/// minutes coming back. A level-50 bot goes to its realm capital first; the others are the fallback; lower levels are unchanged.
/// </summary>
[TestFixture]
public class UT_CapitalFirstServices
{
    [TestCase(50, true)]
    [TestCase(51, true)]
    [TestCase(49, false)]
    [TestCase(35, false)]
    public void OnlyLevelFiftyPrefersTheCapital(int level, bool expected) =>
        Assert.That(DOL.GS.AutonomousWorldBotController.PrefersCapitalServices(level), Is.EqualTo(expected));

    [Test]
    public void ALevelFiftyBotRanksTheCapitalFirst()
    {
        Assert.That(DOL.GS.AutonomousWorldBotController.CapitalFirstRank(50, true), Is.EqualTo(0));
        Assert.That(DOL.GS.AutonomousWorldBotController.CapitalFirstRank(50, false), Is.EqualTo(1));
    }

    [Test]
    public void ALowerLevelBotRanksEveryPlaceTheSame()
    {
        Assert.That(DOL.GS.AutonomousWorldBotController.CapitalFirstRank(42, true), Is.EqualTo(1));
        Assert.That(DOL.GS.AutonomousWorldBotController.CapitalFirstRank(42, false), Is.EqualTo(1));
    }
}
