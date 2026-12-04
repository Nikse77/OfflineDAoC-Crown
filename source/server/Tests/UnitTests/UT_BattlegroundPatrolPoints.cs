using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-04: one map-wide patrol catalog for every battleground.</summary>
[TestFixture]
public class UT_BattlegroundPatrolPoints
{
    [Test]
    public void TheOwnerMarginsAreOneThousandFromTheBorderAndTwentyFiveHundredFromKeeps()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AutonomousBattlegroundPatrolPoints.BorderMargin, Is.EqualTo(1_000));
            Assert.That(AutonomousBattlegroundPatrolPoints.KeepMargin, Is.EqualTo(2_500));
            Assert.That(AutonomousBattlegroundPatrolPoints.FloorSearchHeight, Is.EqualTo(6_000));
            Assert.That(AutonomousBattlegroundPatrolPoints.GridSteps, Is.EqualTo(12));
        });
    }

    [TestCase(165, 32)]
    [TestCase(250, 24)]
    [TestCase(251, 24)]
    [TestCase(252, 24)]
    [TestCase(253, 24)]
    public void CathalGetsMorePointsThanTheClassicBattlegrounds(int region, int expected) =>
        Assert.That(AutonomousBattlegroundPatrolPoints.PointCount((ushort)region), Is.EqualTo(expected));
}
