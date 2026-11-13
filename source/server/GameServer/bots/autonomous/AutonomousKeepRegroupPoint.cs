using System;
using System.Linq;
using System.Numerics;
using DOL.GS.Keeps;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-12: after the party takes a keep it regroups on its leader, and the leader stands inside the keep, near the lord. Two
/// groups (Dun Crimthain, Caer Benowyc) stayed regrouping for one and two hours because the formation slots around the leader were
/// not connected to the ground it stood on ("navmesh corridor is disconnected"). A leader inside a keep of its own realm now sets the
/// regroup point on safe, walkable ground just outside the main gate.
/// </summary>
public static class AutonomousKeepRegroupPoint
{
    /// <summary>A leader this close to a keep's centre (flat distance) counts as inside it.</summary>
    public const int InsideRadius = 3_000;

    /// <summary>...and no further than this above or below it.</summary>
    public const int MaximumHeightGap = 1_500;

    /// <summary>How far outside the gate the point is looked for, nearest first.</summary>
    public static readonly int[] OutsideDistances = [700, 1_000, 1_400];

    /// <summary>The floor found must be at about the height of the gate.</summary>
    public const int GateLevelTolerance = 300;

    public static bool IsInside(float x, float y, float z, float keepX, float keepY, float keepZ) =>
        Vector2.DistanceSquared(new(x, y), new(keepX, keepY)) <= (float)InsideRadius * InsideRadius &&
        MathF.Abs(z - keepZ) <= MaximumHeightGap;

    /// <summary>The spot <paramref name="distance"/> units outside the gate, on the line from the keep's centre through the gate.</summary>
    public static Vector2 OutsideTheGate(Vector2 keepCenter, Vector2 gate, float distance)
    {
        Vector2 outward = gate - keepCenter;
        return outward.LengthSquared() < 1f ? gate : gate + Vector2.Normalize(outward) * distance;
    }

    /// <summary>The safe regroup point outside the main gate of the keep of its own realm the leader stands in, or false.</summary>
    public static bool TryFor(GameBot leader, out Vector3 point, out string keepName)
    {
        point = default;
        keepName = string.Empty;
        try
        {
            Region region = leader?.CurrentRegion;
            Zone zone = leader?.CurrentZone;
            IPathfindingMgr nav = PathfindingProvider.Instance;
            if (region == null || zone == null || leader.Realm == eRealm.None || GameServer.KeepManager == null ||
                !nav.IsAvailable || !nav.HasNavmesh(zone))
                return false;
            AbstractGameKeep keep = GameServer.KeepManager.GetKeepsOfRegion(leader.CurrentRegionID)
                .Where(candidate => candidate.Realm == leader.Realm && !candidate.IsPortalKeep &&
                                    IsInside(leader.X, leader.Y, leader.Z, candidate.X, candidate.Y, candidate.Z))
                .OrderBy(candidate => Vector2.DistanceSquared(new(leader.X, leader.Y), new(candidate.X, candidate.Y)))
                .FirstOrDefault();
            if (keep == null)
                return false;
            Vector2 center = new(keep.X, keep.Y);
            GameKeepDoor gate = keep.Doors.Values.Where(door => !door.IsPostern)
                .OrderByDescending(door => Vector2.DistanceSquared(new(door.X, door.Y), center))
                .FirstOrDefault();
            if (gate == null)
                return false;
            Vector3 from = new(leader.X, leader.Y, leader.Z);
            foreach (int distance in OutsideDistances)
            {
                Vector2 spot = OutsideTheGate(center, new(gate.X, gate.Y), distance);
                Vector3 raw = new(spot.X, spot.Y, gate.Z);
                if (region.GetZone((int)raw.X, (int)raw.Y) != zone ||
                    !AutonomousNavigationSurface.TryFloor(nav, zone, raw, out Vector3 floor) ||
                    MathF.Abs(floor.Z - gate.Z) > GateLevelTolerance ||
                    !AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, from, floor))
                    continue;
                point = floor;
                keepName = keep.Name;
                return true;
            }
        }
        catch (Exception)
        {
            // No running server or navmesh (unit tests): the regroup stays on the leader.
        }
        return false;
    }
}
