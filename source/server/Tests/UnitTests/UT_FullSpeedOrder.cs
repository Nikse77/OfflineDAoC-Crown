using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-12-21: a bot ordered to move at full speed speeds up when its maximum speed rises.</summary>
[TestFixture]
public class UT_FullSpeedOrder
{
    [Test]
    public void AFullSpeedOrderRisesWithTheSpeedSong()
    {
        Assert.That(NpcMovementComponent.RaisedDesiredSpeed(true, 195, 488), Is.EqualTo(488));
    }

    [Test]
    public void AnOrderGivenSlowerOnPurposeKeepsItsSpeed()
    {
        Assert.That(NpcMovementComponent.RaisedDesiredSpeed(false, 78, 488), Is.EqualTo(78), "an idle wander at 2/5");
    }

    [Test]
    public void ALowerMaximumNeverRaisesNorLowersTheOrder()
    {
        Assert.That(NpcMovementComponent.RaisedDesiredSpeed(true, 488, 195), Is.EqualTo(488),
            "the walk itself is capped at the maximum speed");
    }
}
