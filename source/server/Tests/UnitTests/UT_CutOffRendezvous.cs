using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Owner 2026-12-06: hibernia-06f74b-370 kept its regroup point for 1 h 45 on a patch of mesh cut off from the ground around it in
/// Breifine (396692,373628, "no ground between the center and the slot"). Such a point is replaced by the nearest floor around it
/// that is usable; the point itself is never kept.
/// </summary>
[TestFixture]
public class UT_CutOffRendezvous
{
    private static readonly Vector3 CutOff = new(396692, 373628, 3448);

    [Test]
    public void TheCutOffPointItselfIsNeverKept()
    {
        // Floor everywhere and every floor usable: the search still leaves the point, whose floor is the patch.
        Vector3? chosen = AutonomousRvrRecovery.ConnectedRendezvous(CutOff, point => point, floor => true);
        Assert.That(chosen, Is.Not.Null);
        Assert.That(Vector2.Distance(new(chosen.Value.X, chosen.Value.Y), new(CutOff.X, CutOff.Y)), Is.EqualTo(150).Within(0.5f),
            "the first ring, not the point");
    }

    [Test]
    public void TheNearestUsableFloorIsChosen()
    {
        // Only floor at least 400 units away is usable (main ground where the slots can be built).
        Vector3? chosen = AutonomousRvrRecovery.ConnectedRendezvous(CutOff, point => point,
            floor => Vector2.Distance(new(floor.X, floor.Y), new(CutOff.X, CutOff.Y)) >= 400);
        Assert.That(chosen, Is.Not.Null);
        Assert.That(Vector2.Distance(new(chosen.Value.X, chosen.Value.Y), new(CutOff.X, CutOff.Y)), Is.EqualTo(500).Within(0.5f));
    }

    [Test]
    public void AFloorFarAboveOrBelowIsNotAReplacement()
    {
        Vector3? chosen = AutonomousRvrRecovery.ConnectedRendezvous(CutOff,
            point => point with { Z = CutOff.Z + AutonomousRvrRecovery.MaximumReplacementHeightGap + 1 }, floor => true);
        Assert.That(chosen, Is.Null);
    }

    [Test]
    public void NoUsableFloorGivesNothing()
    {
        Assert.That(AutonomousRvrRecovery.ConnectedRendezvous(CutOff, point => point, floor => false), Is.Null,
            "the caller then sends the regroup to the border keep");
        Assert.That(AutonomousRvrRecovery.ConnectedRendezvous(CutOff, point => null, floor => true), Is.Null, "no floor at all");
    }

    [Test]
    public void TheSearchStopsAfterItsCapOfUsableChecks()
    {
        int checks = 0;
        Vector3? chosen = AutonomousRvrRecovery.ConnectedRendezvous(CutOff, point => point, floor => { checks++; return false; }, 4);
        Assert.That(chosen, Is.Null, "past the cap the caller goes to the border keep");
        Assert.That(checks, Is.EqualTo(4), "each check may build the slots of the whole party");
        Assert.That(AutonomousBotGroupCoordinator.CutOffRendezvousChecks, Is.EqualTo(4));
    }

    [Test]
    public void TheCutOffFailureIsTheCenterThatCannotMove()
    {
        Assert.That(AutonomousRendezvousNavigation.NoGroundFromCenter, Is.EqualTo("no ground between the center and the slot"),
            "the slot failure the 2026-12-06 log showed");
    }
}
