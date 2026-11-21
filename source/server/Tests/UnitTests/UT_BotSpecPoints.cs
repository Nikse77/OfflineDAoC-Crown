using System.Linq;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-11-21: a bot has the spec points of a player, the half levels above 40 included, however it reaches its level.</summary>
[TestFixture]
public class UT_BotSpecPoints
{
    [TestCase(1, 10, 0)]
    [TestCase(2, 10, 2)]
    [TestCase(5, 10, 5)]
    [TestCase(6, 10, 6)]
    [TestCase(40, 10, 40)]
    [TestCase(41, 10, 61)]   // 41 + the half level 20
    [TestCase(50, 10, 74)]   // 50 + the half level 24
    [TestCase(50, 20, 149)]   // 100 + the half level 49
    public void ALevelGivesWhatAPlayerGets(int level, int multiplier, int expected) =>
        Assert.That(GameBot.SpecPointsForLevel(level, multiplier), Is.EqualTo(expected));

    [Test]
    public void ALevel50ClassWithAMultiplierOf10HasTheSamePointsAsAPlayer() =>
        Assert.That(Enumerable.Range(1, 50).Sum(level => GameBot.SpecPointsForLevel(level, 10)), Is.EqualTo(1494));
}
