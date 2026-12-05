using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using DOL.GS.Keeps;

namespace DOL.GS;

/// <summary>
/// Selects connected ground on the outside perimeter of a keep. Keep database
/// coordinates frequently identify an interior wall/tower component and are
/// not valid walking goals. This never moves an actor; it only rejects bad
/// endpoints and returns a Detour-proven approach on the actor's component.
/// </summary>
public static class AutonomousRvrApproach
{
    private static readonly int[] Rings = [1_800, 2_400, 3_200, 1_200, 800];
    private static readonly ConditionalWeakTable<Region, Dictionary<(eRealm, ushort, Vector3), Vector3>> Resolved = new();
    // Enemy-keep roam anchors: 1,500 units beyond the outer gate (the one rams
    // can break), on the centre->gate line. An own-realm keep anchors 400
    // units outside that gate, on the same line: the group gathers in front of
    // its own gate. The keep database centre is often the inner keep, inside
    // the courtyard, so the 800/1,200 rings above must never be used for a
    // roam objective.
    public const float EnemyGateStandoff = 1_500f;
    public const float OwnGateStandoff = 400f;
    public const float ThirdRealmGateStandoff = 2_000f;
    private static readonly ConditionalWeakTable<Region, Dictionary<(int KeepId, bool Own, int Distance), (long Stamp, Vector3 Point)>> RoamPosts = new();

    public static bool TryGateApproach(IPathfindingMgr nav, Region region, eRealm realm,
        Vector3 actor, Vector3 center, IEnumerable<Vector3> closedGates, out Vector3 approach, int lateral = 0,
        Func<Vector3, Vector2?> approachFromFor = null)
    {
        approach=default;
        if (nav is not (AutonomousKeepApproachNavigation or RvrPlanningNavigation)) nav=new AutonomousKeepApproachNavigation(nav,[]);
        // The outer gate is farthest from the keep's center. Once destroyed it
        // disappears from this list, exposing the next closed gate inwards.
        foreach(var gate in closedGates.OrderByDescending(p=>Vector2.DistanceSquared(new(p.X,p.Y),new(center.X,center.Y))))
        {
            Vector2 gatePoint = new(gate.X, gate.Y);
            Vector2? approachFrom = approachFromFor?.Invoke(gate);
            Vector2[] directions;
            Vector2 approachVector = default;
            if (approachFrom is Vector2 from && Vector2.DistanceSquared(from, gatePoint) > 1)
            {
                // Owner 2026-12-05: a closed inner door is entered from the outer gate/courtyard
                // side. Never ask for the far side, where Caer Sursbrooke's 14078602 left the
                // groups stalled behind the wall while the rams worked.
                approachVector = from - gatePoint;
                Vector2 toward = Vector2.Normalize(approachVector);
                directions = new[] { toward, new Vector2(-toward.Y, toward.X), new Vector2(toward.Y, -toward.X) };
            }
            else
            {
                Vector2 away=new(gate.X-center.X,gate.Y-center.Y);
                if(away.LengthSquared()<1)continue;
                away=Vector2.Normalize(away);
                // Inner tower doors need not face away from the keep's database
                // center. Test both sides, but accept ONLY the side reachable
                // without crossing any intact enemy door. This allows advancing
                // through the outer breach without aiming behind the inner gate.
                directions = new[]{away,-away,new Vector2(-away.Y,away.X),new Vector2(away.Y,-away.X)};
            }
            foreach(var direction in directions)
            foreach(int distance in new[]{400,600,900})
            foreach(int side in new[]{Math.Clamp(lateral,-480,480),0,160,-160})
            {
                Vector3 raw=gate+new Vector3(direction.X*distance-direction.Y*side,direction.Y*distance+direction.X*side,0);
                if (approachFrom is Vector2 &&
                    Vector2.Dot(new(raw.X-gatePoint.X,raw.Y-gatePoint.Y), approachVector) < 0) continue;
                var zone=region.GetZone((int)raw.X,(int)raw.Y);
                if(zone==null || !nav.HasNavmesh(zone))continue;
                var floor=nav.GetClosestPoint(zone,raw,48,48,256,nav.DefaultFilters);
                if(!floor.HasValue || !AutonomousRendezvousNavigation.HasLocalExit(nav,zone,floor.Value) ||
                    !RvrKeepRoute.TryBuild(region,nav,realm,actor,floor.Value,out _))continue;
                if (approachFrom is Vector2 &&
                    Vector2.Dot(new(floor.Value.X-gatePoint.X,floor.Value.Y-gatePoint.Y), approachVector) < 0) continue;
                approach=floor.Value;return true;
            }
        }
        return false;
    }

    /// <summary>
    /// A deterministic patrol anchor outside an enemy keep: 1,500 units
    /// beyond its outermost attackable gate (the one rams can break), on the
    /// centre->gate line. The keep database centre is often an inner
    /// component, inside the courtyard (Dun Da Behnn: centre 432591,403576,
    /// outer gate 1,472 units away), so it must never be used as a roam
    /// anchor. Returns false when the point on that line is not walkable; the
    /// caller then does not offer the anchor at all.
    /// </summary>
    public static bool TryRoamStandoff(AbstractGameKeep keep, out Vector3 anchor) =>
        TryRoamStandoff(keep, EnemyGateStandoff, out anchor);

    /// <summary>A third realm's patrol anchor: the given distance beyond the outermost attackable gate, on the centre->gate line.</summary>
    public static bool TryRoamStandoff(AbstractGameKeep keep, float distance, out Vector3 anchor) =>
        TryRoamPost(keep, false, distance, out anchor);

    /// <summary>
    /// An own-realm keep's patrol anchor: 400 units outside its outermost
    /// attackable gate, on the centre->gate line, so the group gathers in
    /// front of its own gate. Returns false when that point is not walkable.
    /// </summary>
    public static bool TryOwnRoamPost(AbstractGameKeep keep, out Vector3 anchor) =>
        TryRoamPost(keep, true, OwnGateStandoff, out anchor);

    private static bool TryRoamPost(AbstractGameKeep keep, bool ownRealm, float distance, out Vector3 anchor)
    {
        anchor = default;
        Region region = keep?.CurrentRegion;
        if (region == null) return false;
        long stamp = StandoffStamp(keep);
        var cache = RoamPosts.GetOrCreateValue(region);
        var key = (keep.KeepID, ownRealm, (int)Math.Round(distance));
        lock (cache)
        {
            if (cache.TryGetValue(key, out var known) && known.Stamp == stamp)
            {
                anchor = known.Point;
                return true;
            }
        }
        if (!ComputeRoamPost(region, keep, distance, out anchor)) return false;
        lock (cache) cache[key] = (stamp, anchor);
        return true;
    }

    /// <summary>
    /// A safe exterior standoff when a keep has no usable front gate: try eight compass directions from the keep centre.
    /// Used by the third realm, which must never be anchored inside the keep.
    /// </summary>
    public static bool TryRoamStandoffFallback(AbstractGameKeep keep, float distance, out Vector3 anchor)
    {
        anchor = default;
        Region region = keep?.CurrentRegion;
        if (region == null) return false;
        IPathfindingMgr nav = PathfindingProvider.Instance;
        Vector3 center = new(keep.X, keep.Y, keep.Z);
        for (int step = 0; step < 8; step++)
        {
            float angle = step * MathF.PI / 4f;
            Vector3 raw = new(center.X + MathF.Cos(angle) * distance, center.Y + MathF.Sin(angle) * distance, center.Z);
            Zone zone = region.GetZone((int)raw.X, (int)raw.Y);
            if (zone == null || !nav.HasNavmesh(zone)) continue;
            Vector3? floor = nav.GetClosestPoint(zone, raw, 96, 96, 600, nav.DefaultFilters);
            if (!floor.HasValue || !AutonomousRendezvousNavigation.HasLocalExit(nav, zone, floor.Value)) continue;
            if (Vector2.Distance(new(floor.Value.X, floor.Value.Y), new(center.X, center.Y)) < distance - 200f) continue;
            anchor = floor.Value;
            return true;
        }
        return false;
    }

    private static long StandoffStamp(AbstractGameKeep keep)
    {
        long stamp = (int)keep.Realm;
        foreach (GameKeepDoor door in keep.Doors.Values)
            stamp = unchecked(stamp * 31 + door.DoorId * 7 + (int)door.State);
        return stamp;
    }

    private static bool ComputeRoamPost(Region region, AbstractGameKeep keep, float distance, out Vector3 anchor)
    {
        anchor = default;
        if (!TryFrontGate(keep, out GameKeepDoor gate, out Vector3 center)) return false;
        if (!TryRoamAnchorOnGateLine(center, new(gate.X, gate.Y, gate.Z), out Vector3 raw, distance))
            return false;
        IPathfindingMgr nav = PathfindingProvider.Instance;
        Zone zone = region.GetZone((int)raw.X, (int)raw.Y);
        if (zone == null || !nav.HasNavmesh(zone)) return false;
        Vector3? floor = nav.GetClosestPoint(zone, raw, 48, 48, 600, nav.DefaultFilters);
        if (!floor.HasValue || !AutonomousRendezvousNavigation.HasLocalExit(nav, zone, floor.Value)) return false;
        float gateDistance = Vector2.Distance(new(gate.X, gate.Y), new(center.X, center.Y));
        float floorDistance = Vector2.Distance(new(floor.Value.X, floor.Value.Y), new(center.X, center.Y));
        // Both posts are outside the gate: a 48-unit floor snap towards the
        // wall is allowed, a fall back inside the courtyard is not.
        if (floorDistance < gateDistance + distance - 100f) return false;
        anchor = floor.Value;
        return true;
    }

    /// <summary>
    /// Exactly on the centre->gate line, the given distance beyond the gate.
    /// </summary>
    public static bool TryRoamAnchorOnGateLine(Vector3 center, Vector3 gate, out Vector3 anchor,
        float distance = EnemyGateStandoff)
    {
        anchor = default;
        Vector2 outward = new(gate.X - center.X, gate.Y - center.Y);
        if (outward.LengthSquared() < 1) return false;
        outward = Vector2.Normalize(outward);
        anchor = new(gate.X + outward.X * distance, gate.Y + outward.Y * distance, gate.Z);
        return true;
    }

    public static bool TryFrontGate(AbstractGameKeep keep, out GameKeepDoor gate, out Vector3 center)
    {
        gate = null;
        center = default;
        if (keep == null) return false;
        center = new(keep.X, keep.Y, keep.Z);
        // Only a gate rams can break: posterns are never a roam anchor.
        GameKeepDoor[] gates = [.. keep.Doors.Values.Where(door => door.IsAttackableDoor)];
        if (gates.Length == 0) return false;
        // The outermost attackable gate is the keep's front gate; inner doors
        // are closer to the database centre and are not used.
        Vector3 centre = center;
        gate = gates.OrderByDescending(door =>
            Vector2.DistanceSquared(new(door.X, door.Y), new(centre.X, centre.Y))).First();
        return true;
    }

    /// <summary>Distance of the outermost attackable gate from the keep's database centre (0 when none).</summary>
    public static float FrontGateDistance(AbstractGameKeep keep) =>
        TryFrontGate(keep, out GameKeepDoor gate, out Vector3 center)
            ? Vector2.Distance(new(gate.X, gate.Y), new(center.X, center.Y))
            : 0f;

    public static bool TryResolveAcrossZones(IPathfindingMgr nav, Region region, eRealm realm,
        Vector3 actor, Vector3 keep, out Vector3 approach)
    {
        approach = default;
        Zone from = region?.GetZone((int)actor.X, (int)actor.Y);
        Zone to = region?.GetZone((int)keep.X, (int)keep.Y);
        if (from == null || to == null || nav == null || !nav.IsAvailable || !nav.HasNavmesh(to)) return false;
        if (nav is not (AutonomousKeepApproachNavigation or RvrPlanningNavigation)) nav = new AutonomousKeepApproachNavigation(nav, []);
        var cache = Resolved.GetOrCreateValue(region);
        var key = (realm, from.ID, keep);
        Vector3? previous;
        // A cooperative request replays across ticks. Other responders may
        // replace this shared candidate between slices; keep that request's
        // candidate order deterministic rather than switching endpoints mid-search.
        lock(cache) previous = nav is not RvrPlanningNavigation && cache.TryGetValue(key,out var stored) ? stored : null;
        // Reuse only the candidate, NEVER its old reachability result. Doors,
        // ownership and the actor's current mesh component are checked afresh.
        if (previous.HasValue && RvrKeepRoute.TryBuild(region,nav,realm,actor,previous.Value,out _))
        { approach=previous.Value;return true; }
        void Remember(Vector3 point)
        {
            lock(cache) { if(cache.Count>=128)cache.Clear();cache[key]=point; }
        }
        if (from == to)
        {
            if (!TryResolve(nav,to,actor,keep,out approach)) return false;
            Remember(approach); return true;
        }
        // Project the perimeter BEFORE selecting a zone seam. The raw keep
        // center may be a walled-off component even when its exterior is reachable.
        foreach (int radius in Rings)
        {
            float bearing = MathF.Atan2(actor.Y - keep.Y, actor.X - keep.X);
            for (int step = 0; step < 12; step++)
            {
                float angle = bearing + step * MathF.PI / 6;
                Vector3 raw = new(keep.X + MathF.Cos(angle) * radius, keep.Y + MathF.Sin(angle) * radius, keep.Z);
                Vector3? floor = nav.GetClosestPoint(to, raw, 96, 96, 4096, nav.DefaultFilters);
                if (!floor.HasValue || !AutonomousRendezvousNavigation.HasLocalExit(nav, to, floor.Value) ||
                    !RvrKeepRoute.TryBuild(region, nav, realm, actor, floor.Value,out _)) continue;
                approach = floor.Value;
                Remember(approach);
                return true;
            }
        }
        return false;
    }

    public static bool TryResolve(IPathfindingMgr nav, Zone zone, Vector3 actor, Vector3 keep,
        out Vector3 approach)
    {
        approach = default;
        if (nav == null || zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone))
        {
            approach = keep;
            return true;
        }
        if (!AutonomousNavigationSurface.TryFloor(nav, zone, actor, out Vector3 start))
            return false;

        foreach (int radius in Rings)
        {
            var candidates = new List<Vector3>();
            for (int degrees = 0; degrees < 360; degrees += 15)
            {
                float angle = degrees * MathF.PI / 180f;
                // Owner 2026-11-20: the ring is searched at the keep's height, like TryResolveAcrossZones does. At the actor's
                // height a bot on a mountain top (Jamtland, Z 9000-12000, keeps at 4400-5700) found no ground within the
                // vertical range and got RVR_KEEP_ROUTE_FAILED again and again.
                Vector3 raw = new(keep.X + MathF.Cos(angle) * radius,
                    keep.Y + MathF.Sin(angle) * radius, keep.Z);
                Vector3? floor = nav.GetClosestPoint(zone, raw, 96, 96, 4_096, nav.DefaultFilters);
                if (!floor.HasValue || !float.IsFinite(floor.Value.X) || !float.IsFinite(floor.Value.Y) ||
                    !float.IsFinite(floor.Value.Z) || !AutonomousRendezvousNavigation.HasLocalExit(nav, zone, floor.Value))
                    continue;
                float distance = Vector2.Distance(new(floor.Value.X, floor.Value.Y), new(keep.X, keep.Y));
                if (distance is < 650 or > 3_500 ||
                    candidates.Any(existing => Vector3.DistanceSquared(existing, floor.Value) < 48 * 48))
                    continue;
                candidates.Add(floor.Value);
            }

            foreach (Vector3 candidate in candidates.OrderBy(point => Vector3.DistanceSquared(start, point)))
            {
                if (!AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, start, candidate))
                    continue;
                approach = candidate;
                return true;
            }
        }
        return false;
    }
}
