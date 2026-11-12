using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_WallGuardStalemate
{
    // playerOrBot, keepGuard, heightDifference
    [TestCase(true, false, 0f, true, TestName = "a player or bot always counts")]
    [TestCase(false, true, 540f, true, TestName = "a wall archer 540 above counts (Caer Boldiam, 2026-11-12)")]
    [TestCase(false, true, 752f, true, TestName = "a wall archer 752 above counts")]
    [TestCase(false, true, 150f, true, TestName = "exactly the wall height counts")]
    [TestCase(false, true, -200f, true, TestName = "a guard far below counts")]
    [TestCase(false, true, 149f, false, TestName = "a guard just under the wall height is a ground fight")]
    [TestCase(false, true, 20f, false, TestName = "a guard on level ground (and the lord) keep being fought")]
    [TestCase(false, false, 800f, false, TestName = "another monster is not covered")]
    public void OnlyAWallGuardJoinsTheStalemateRule(bool playerOrBot, bool keepGuard, float height, bool expected) =>
        Assert.That(AutonomousWorldBotController.CountsForStalemate(playerOrBot, keepGuard, height), Is.EqualTo(expected));

    [Test]
    public void TheWallHeightIsTheOneTheUnreachableRuleUses() =>
        Assert.That(AutonomousWorldBotController.WallGuardHeight, Is.EqualTo(150));
}
