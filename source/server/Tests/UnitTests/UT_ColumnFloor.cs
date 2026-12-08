using System;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>
/// Owner 2026-12-08 (Emain Macha / Breifine border): route planning retries from and to the floor in the same XY column,
/// because a moving actor's stored height drifts hundreds of units off the ground on hills.
/// </summary>
[TestFixture]
public class UT_ColumnFloor
{
    private sealed class Ground : PathfindingMgrBase
    {
        public bool Available = true;
        public Vector3? Floor;
        public float LastVerticalRange;
        public override bool IsAvailable => Available;
        public override bool HasNavmesh(Zone zone) => Available;
        public override Vector3? GetClosestPoint(Zone zone, Vector3 position, float x, float y, float z, EDtPolyFlags[] filters)
        {
            LastVerticalRange = z;
            return Floor is { } floor && MathF.Abs(floor.Z - position.Z) <= z ? floor : null;
        }
    }

    private static Zone TestZone => new(null, 214, "Emain Macha", 0, 0, 65536, 65536, 214, false, 0, false, 0, 0, 0, 0, 0);

    [TestCase(-600f)]
    [TestCase(330f)]
    [TestCase(-1100f)]
    public void AnActorFarOffTheGroundFindsTheFloorBelowOrAbove(float offset)
    {
        var nav = new Ground { Floor = new Vector3(430213, 353648, 2850) };
        Vector3 actor = new(430213, 353648, 2850 - offset);
        Assert.That(AutonomousNavigationSurface.TryColumnFloor(nav, TestZone, actor, out Vector3 floor), Is.True);
        Assert.That(floor, Is.EqualTo(nav.Floor.Value));
        Assert.That(nav.LastVerticalRange, Is.EqualTo(AutonomousNavigationSurface.MaximumColumnFloorOffset));
    }

    [Test]
    public void AFloorBesideTheColumnIsNeverTaken()
    {
        var nav = new Ground { Floor = new Vector3(430243, 353648, 2850) };
        Vector3 actor = new(430213, 353648, 3400);
        Assert.That(AutonomousNavigationSurface.TryColumnFloor(nav, TestZone, actor, out Vector3 floor), Is.False);
        Assert.That(floor, Is.EqualTo(actor));
    }

    [Test]
    public void NoFloorWithinRangeOrNoMeshLeavesThePositionAlone()
    {
        Vector3 actor = new(430213, 353648, 6000);
        var far = new Ground { Floor = new Vector3(430213, 353648, 2850) };
        Assert.That(AutonomousNavigationSurface.TryColumnFloor(far, TestZone, actor, out Vector3 floor), Is.False);
        Assert.That(floor, Is.EqualTo(actor));
        var none = new Ground { Available = false, Floor = actor with { Z = 5900 } };
        Assert.That(AutonomousNavigationSurface.TryColumnFloor(none, TestZone, actor, out _), Is.False);
        Assert.That(AutonomousNavigationSurface.TryColumnFloor(far, null, actor, out _), Is.False);
    }
}
