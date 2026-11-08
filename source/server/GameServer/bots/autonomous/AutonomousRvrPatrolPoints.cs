using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-08: every frontier zone has its own fixed patrol points, twelve of them, spread over the zone so that they are not
/// all close together. They are built once per server run, one zone at a time, from the live camp clearings plus a grid over the
/// zone's rectangle, each snapped to the navigation mesh and checked for a way out; the twelve are then picked by farthest-point
/// sampling (each new point is the candidate farthest from the points already chosen).
/// </summary>
public static class AutonomousRvrPatrolPoints
{
    public const int PointsPerZone = 12;
    /// <summary>Candidates of the grid over a zone, per side.</summary>
    public const int GridSteps = 10;
    /// <summary>Zones built per call: the first leader review of a run builds the twelve zones over a few reviews, not in one tick.</summary>
    public const int ZonesPerCall = 2;
    /// <summary>A zone that gave no point is tried again after this long.</summary>
    public const long RetryMilliseconds = 5 * 60_000;
    /// <summary>Candidates closer than this to one another count as one.</summary>
    public const float MinimumSeparation = 300;

    private sealed record Built(Vector3[] Points, long Tick);
    private static readonly object Sync = new();
    private static readonly Dictionary<(ushort Region, ushort Zone), Built> Zones = new();

    /// <summary>The fixed points of a zone; empty while the zone is not built yet.</summary>
    public static Vector3[] PointsOf(ushort region, ushort zone)
    {
        lock (Sync)
            return Zones.TryGetValue((region, zone), out Built built) ? built.Points : [];
    }

    /// <summary>Builds (at most <see cref="ZonesPerCall"/>) zones that have no points yet. <paramref name="camps"/> are live clearings with mobs.</summary>
    public static void BuildSome(IEnumerable<AutonomousRvrRoamZones.PatrolZone> zones, IReadOnlyCollection<(ushort Region, ushort Zone, Vector3 Point)> camps, long now)
    {
        var nav = PathfindingProvider.Instance;
        if (!nav.IsAvailable)
            return;
        int built = 0;
        foreach (AutonomousRvrRoamZones.PatrolZone patrolZone in zones)
        {
            if (built >= ZonesPerCall)
                return;
            lock (Sync)
                if (Zones.TryGetValue((patrolZone.Region, patrolZone.Zone), out Built old) && (old.Points.Length > 0 || now - old.Tick < RetryMilliseconds))
                    continue;
            Zone zone = WorldMgr.GetRegion(patrolZone.Region)?.Zones.FirstOrDefault(z => z.ID == patrolZone.Zone);
            if (zone == null || !nav.HasNavmesh(zone))
                continue;
            built++;
            Vector3[] points = Spread(Candidates(nav, zone, camps.Where(c => c.Region == patrolZone.Region && c.Zone == patrolZone.Zone)
                .Select(c => c.Point)), PointsPerZone);
            lock (Sync)
                Zones[(patrolZone.Region, patrolZone.Zone)] = new Built(points, now);
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrPatrolPoints));
            if (log.IsInfoEnabled)
                log.Info($"RVR_PATROL_POINTS region={patrolZone.Region} zone={patrolZone.Zone} name=\"{zone.Description}\" points={points.Length} " +
                         $"at={string.Join(";", points.Select(p => $"{p.X:0},{p.Y:0}"))}");
        }
    }

    private static List<Vector3> Candidates(IPathfindingMgr nav, Zone zone, IEnumerable<Vector3> camps)
    {
        var raw = new List<Vector3>(camps);
        for (int i = 0; i < GridSteps; i++)
            for (int j = 0; j < GridSteps; j++)
                raw.Add(new(zone.XOffset + (i + 0.5f) * zone.Width / GridSteps, zone.YOffset + (j + 0.5f) * zone.Height / GridSteps, 0));
        var result = new List<Vector3>();
        foreach (Vector3 point in raw)
        {
            Vector3? floor = nav.GetClosestPoint(zone, point, 600, 600, 20_000, nav.DefaultFilters);
            if (!floor.HasValue || zone.ZoneRegion?.GetZone((int)floor.Value.X, (int)floor.Value.Y) != zone ||
                AutonomousZonePockets.Contains(zone.ID, floor.Value.X, floor.Value.Y, floor.Value.Z) ||
                !AutonomousRendezvousNavigation.HasLocalExit(nav, zone, floor.Value))
                continue;
            result.Add(floor.Value);
        }
        return result;
    }

    /// <summary>Farthest-point sampling: the first point is the candidate nearest the centre of all of them, then each next one is
    /// the candidate whose distance to the nearest chosen point is greatest. Pure.</summary>
    public static Vector3[] Spread(IReadOnlyList<Vector3> candidates, int count)
    {
        var pool = new List<Vector3>();
        foreach (Vector3 candidate in candidates)
            if (pool.All(p => Vector2.Distance(new(p.X, p.Y), new(candidate.X, candidate.Y)) >= MinimumSeparation))
                pool.Add(candidate);
        if (pool.Count == 0)
            return [];
        var centre = new Vector2(pool.Average(p => p.X), pool.Average(p => p.Y));
        var chosen = new List<Vector3> { pool.OrderBy(p => Vector2.DistanceSquared(new(p.X, p.Y), centre)).First() };
        pool.Remove(chosen[0]);
        while (chosen.Count < count && pool.Count > 0)
        {
            Vector3 next = pool.OrderByDescending(p => chosen.Min(c => Vector2.DistanceSquared(new(p.X, p.Y), new(c.X, c.Y)))).First();
            chosen.Add(next);
            pool.Remove(next);
        }
        return [.. chosen];
    }
}
