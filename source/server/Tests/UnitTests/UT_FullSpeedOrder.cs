using System.Reflection;
using System.Runtime.CompilerServices;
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

    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static NpcMovementComponent Mover(long serial, long fullSpeedSerial)
    {
        var mover = (NpcMovementComponent)RuntimeHelpers.GetUninitializedObject(typeof(NpcMovementComponent));
        typeof(NpcMovementComponent).GetField("_orderSerial", Hidden).SetValue(mover, serial);
        typeof(NpcMovementComponent).GetField("_fullSpeedOrderSerial", Hidden).SetValue(mover, fullSpeedSerial);
        return mover;
    }

    private static bool IsFullSpeed(NpcMovementComponent mover) =>
        (bool)typeof(NpcMovementComponent).GetProperty("IsFullSpeedOrder", Hidden).GetValue(mover);

    /// <summary>Owner 2026-12-22: the walk to the meetup is told to stop following at every AI turn (Giselalanne, 195 of 488).</summary>
    [Test]
    public void StopFollowingKeepsTheFullSpeedOfTheWalkUnderWay()
    {
        NpcMovementComponent mover = Mover(7, 7);
        mover.StopFollowing();
        mover.StopFollowing();
        Assert.That(IsFullSpeed(mover), Is.True);
        Assert.That(mover.OrderSerial, Is.EqualTo(9), "the catch-up bonus of a member's follow still ends");
    }

    [Test]
    public void StopFollowingDoesNotMakeAnotherOrderFullSpeed()
    {
        NpcMovementComponent mover = Mover(7, 5);
        mover.StopFollowing();
        Assert.That(IsFullSpeed(mover), Is.False);
    }
}
