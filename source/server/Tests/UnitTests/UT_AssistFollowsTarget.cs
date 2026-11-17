using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_AssistFollowsTarget
{
    [Test]
    public void TheAssistantFollowsTheNewTargetWhenItCanReachIt()
    {
        Assert.That(PlayerLedPullCoordinator.FollowsPlayerTarget(true, true, false), Is.True);
    }

    [Test]
    public void NoOrderMeansNoFollowing()
    {
        Assert.That(PlayerLedPullCoordinator.FollowsPlayerTarget(false, true, false), Is.False);
    }

    [Test]
    public void AnAssistantThatCannotReachTheNewTargetLeavesTheChoiceToTheNormalRule()
    {
        Assert.That(PlayerLedPullCoordinator.FollowsPlayerTarget(true, false, false), Is.False);
    }

    [Test]
    public void AnOrderAlreadyOnTheTargetIsNotMovedAgain()
    {
        Assert.That(PlayerLedPullCoordinator.FollowsPlayerTarget(true, true, true), Is.False);
    }
}
