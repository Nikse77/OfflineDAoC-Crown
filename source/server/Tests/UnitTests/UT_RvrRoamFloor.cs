using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.GS.Tests;

/// <summary>
/// The roam point outside a keep is the navmesh floor at the standoff distance beyond the gate, not a point at the gate's
/// height. Dun Bolg's third-realm post was about 1,000 units above the floor; these tests pin the floor search, the
/// outside-gate check, the local exit, the complete route and the eight-direction fallback.
/// </summary>
[TestFixture]
public class UT_RvrRoamFloor
{
    private sealed class FloorMesh : PathfindingMgrBase
    {
        public readonly List<Vector3> Floors = [];
        public readonly List<Vector3> NoLocalExit = [];
        public readonly List<(Vector3 From, Vector3 To)> NoRoute = [];
        public bool PartialLongPaths;

        public override bool IsAvailable => true;
        public override bool HasNavmesh(Zone zone) => true;

        public override Vector3? GetClosestPointInBounds(Zone zone, Vector3 origin, Vector3 minOffset,
            Vector3 maxOffset, EDtPolyFlags[] filters)
        {
            float minX = origin.X + minOffset.X, maxX = origin.X + maxOffset.X;
            float minY = origin.Y + minOffset.Y, maxY = origin.Y + maxOffset.Y;
            float minZ = origin.Z + minOffset.Z, maxZ = origin.Z + maxOffset.Z;
            Vector3? best = null;
            foreach (Vector3 floor in Floors)
            {
                if (floor.X < minX || floor.X > maxX || floor.Y < minY || floor.Y > maxY ||
                    floor.Z < minZ || floor.Z > maxZ) continue;
                if (best == null || floor.Z > best.Value.Z) best = floor;
            }
            return best;
        }

        public override Vector3? GetClosestPoint(Zone zone, Vector3 point, float x, float y, float z,
            EDtPolyFlags[] filters)
        {
            if (NoLocalExit.Any(floor =>
                    Vector2.Distance(new(point.X, point.Y), new(floor.X, floor.Y)) <= 560f &&
                    MathF.Abs(point.Z - floor.Z) <= 256f))
                return null;
            return point;
        }

        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end,
            EDtPolyFlags[] filters, Span<WrappedPathfindingNode> destination)
        {
            float distance = Vector2.Distance(new(start.X, start.Y), new(end.X, end.Y));
            if (PartialLongPaths && distance > 1_000f)
            {
                destination[0] = new(end, EDtPolyFlags.Walk);
                return new(PathfindingStatus.PartialPathFound, 1);
            }
            if (NoRoute.Any(route => Vector3.DistanceSquared(route.From, start) < 1 &&
                                     Vector3.DistanceSquared(route.To, end) < 1))
                return new(PathfindingStatus.NoPathFound, 0);
            destination[0] = new(end, EDtPolyFlags.Walk);
            return new(PathfindingStatus.PathFound, 1);
        }
    }

    private static Zone TestZone() =>
        new(null, 212, "Roam floor test", -32_768, -32_768, 65_536, 65_536, 212, false, 0, false, 0, 0, 0, 0, 0);

    private static void AddGateFloor(FloorMesh nav, float gateZ = 5_000f, float x = 0f, float y = 1_200f) =>
        nav.Floors.Add(new(x, y, gateZ));

    [Test]
    public void AFloorFarBelowTheGateIsFoundAtTheStandoffDistance()
    {
        var nav = new FloorMesh();
        Zone zone = TestZone();
        Vector3 center = new(0, 0, 4_840);
        Vector3 gate = new(0, 1_000, 4_840);
        AddGateFloor(nav, 4_800);
        nav.Floors.Add(new(0, 3_000, 3_818));

        Assert.That(AutonomousRvrApproach.TryComputeRoamPostOnGateLine(nav, zone, center, gate, 2_000f,
            out Vector3 anchor), Is.True);
        Assert.That(anchor.X, Is.EqualTo(0f).Within(0.1f));
        Assert.That(anchor.Y, Is.EqualTo(3_000f).Within(0.1f));
        Assert.That(anchor.Z, Is.EqualTo(3_818f).Within(0.1f));
        Assert.That(Vector2.Distance(new(anchor.X, anchor.Y), new(gate.X, gate.Y)),
            Is.EqualTo(2_000f).Within(0.1f), "the horizontal position stays at the established standoff distance");
    }

    [Test]
    public void TheClosestFloorToTheGateHeightWins()
    {
        var nav = new FloorMesh();
        Zone zone = TestZone();
        Vector3 center = new(0, 0, 5_000);
        Vector3 gate = new(0, 1_000, 5_000);
        AddGateFloor(nav);
        nav.Floors.Add(new(0, 3_000, 1_000));
        nav.Floors.Add(new(0, 3_000, 4_500));
        nav.Floors.Add(new(0, 3_000, 6_000));

        Assert.That(AutonomousRvrApproach.TryComputeRoamPostOnGateLine(nav, zone, center, gate, 2_000f,
            out Vector3 anchor), Is.True);
        Assert.That(anchor.Z, Is.EqualTo(4_500f));
    }

    [Test]
    public void AFloorWithALocalExitButNoRouteToTheGateIsSkipped()
    {
        var nav = new FloorMesh();
        Zone zone = TestZone();
        Vector3 center = new(0, 0, 5_000);
        Vector3 gate = new(0, 1_000, 5_000);
        AddGateFloor(nav);
        Vector3 nearer = new(0, 3_000, 4_500);
        Vector3 farther = new(0, 3_000, 6_000);
        nav.Floors.Add(nearer);
        nav.Floors.Add(farther);
        nav.NoRoute.Add((new Vector3(0, 1_200, 5_000), nearer));

        Assert.That(AutonomousRvrApproach.TryComputeRoamPostOnGateLine(nav, zone, center, gate, 2_000f,
            out Vector3 anchor), Is.True);
        Assert.That(anchor.Z, Is.EqualTo(farther.Z),
            "the floor with a local exit but no complete route to the gate is discarded");
    }

    [Test]
    public void AFloorWithoutALocalExitIsSkipped()
    {
        var nav = new FloorMesh();
        Zone zone = TestZone();
        Vector3 center = new(0, 0, 5_000);
        Vector3 gate = new(0, 1_000, 5_000);
        AddGateFloor(nav);
        Vector3 nearer = new(0, 3_000, 4_500);
        Vector3 farther = new(0, 3_000, 6_000);
        nav.Floors.Add(nearer);
        nav.Floors.Add(farther);
        nav.NoLocalExit.Add(nearer);

        Assert.That(AutonomousRvrApproach.TryComputeRoamPostOnGateLine(nav, zone, center, gate, 2_000f,
            out Vector3 anchor), Is.True);
        Assert.That(anchor.Z, Is.EqualTo(farther.Z), "the floor without a local exit is discarded");
    }

    [Test]
    public void APartialRouteToTheGateIsNotReachability()
    {
        var nav = new FloorMesh { PartialLongPaths = true };
        Zone zone = TestZone();
        Vector3 center = new(0, 0, 5_000);
        Vector3 gate = new(0, 1_000, 5_000);
        AddGateFloor(nav);
        nav.Floors.Add(new(0, 3_000, 4_500));

        Assert.That(AutonomousRvrApproach.TryComputeRoamPostOnGateLine(nav, zone, center, gate, 2_000f,
            out Vector3 anchor), Is.False);
        Assert.That(anchor, Is.EqualTo(default(Vector3)));
    }

    [Test]
    public void TheFallbackUsesTheEightDirectionsAndNeverReturnsTheRawPoint()
    {
        var nav = new FloorMesh();
        Zone zone = TestZone();
        Vector3 center = new(0, 0, 5_000);
        Vector3 gate = new(0, 1_000, 5_000);
        AddGateFloor(nav);
        nav.Floors.Add(new(2_000, 0, 4_200)); // east direction

        Assert.That(AutonomousRvrApproach.TryComputeRoamPostOnGateLine(nav, zone, center, gate, 2_000f,
            out _), Is.False, "there is no floor on the gate line");
        Assert.That(AutonomousRvrApproach.TryComputeRoamPostFallback(nav, zone, center, gate, 2_000f,
            out Vector3 anchor), Is.True);
        Assert.That(anchor.X, Is.EqualTo(2_000f).Within(0.1f));
        Assert.That(anchor.Y, Is.EqualTo(0f).Within(0.1f));
        Assert.That(anchor.Z, Is.EqualTo(4_200f).Within(0.1f));
        Assert.That(anchor.Z, Is.Not.EqualTo(center.Z), "the raw keep-height point is never a destination");
    }

    [Test]
    public void WithoutAValidFloorTheFallbackReturnsNoAnchorAtAll()
    {
        var nav = new FloorMesh();
        Zone zone = TestZone();
        Vector3 center = new(0, 0, 5_000);
        Vector3 gate = new(0, 1_000, 5_000);
        AddGateFloor(nav);

        Assert.That(AutonomousRvrApproach.TryComputeRoamPostFallback(nav, zone, center, gate, 2_000f,
            out Vector3 anchor), Is.False);
        Assert.That(anchor, Is.EqualTo(default(Vector3)));
    }
}
