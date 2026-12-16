using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-08: every frontier zone has its own fixed patrol points, twenty-four of them, spread over the zone so that they are not
/// all close together. They are built once per server run, one zone at a time, from the live camp clearings plus a grid over the
/// zone's rectangle, each snapped to the navigation mesh and checked for a way out; the twenty-four are then picked by farthest-point
/// sampling (each new point is the candidate farthest from the points already chosen).
/// </summary>
public static class AutonomousRvrPatrolPoints
{
    public const int PointsPerZone = 24;
    /// <summary>Candidates of the grid over a zone, per side.</summary>
    public const int GridSteps = 12;
    /// <summary>Zones built per call: the first leader review of a run builds the twelve zones over a few reviews, not in one tick.</summary>
    public const int ZonesPerCall = 2;
    /// <summary>A zone that gave no point is tried again after this long.</summary>
    public const long RetryMilliseconds = 5 * 60_000;
    /// <summary>Candidates closer than this to one another count as one.</summary>
    public const float MinimumSeparation = 300;

    private sealed record Built(Vector3[] Points, long Tick, int FrontierStart,
        AutonomousFrontierPatrolStore.ZonePrint[] Zones, bool FromDisk);
    private static readonly object Sync = new();
    private static readonly Dictionary<(ushort Region, ushort Zone), Built> Zones = new();

    private static bool ZonesStillMatch(AutonomousFrontierPatrolStore.ZonePrint[] zones) =>
        AutonomousFrontierPatrolStore.EntryMatches(zones, id =>
            WorldMgr.Zones.TryGetValue(id, out Zone zone) ? NavigationDoorFingerprint.ForZone(zone) : null);

    private static AutonomousFrontierPatrolStore.ZonePrint[] ZonePrints(Zone zone)
    {
        if (zone == null) return Array.Empty<AutonomousFrontierPatrolStore.ZonePrint>();
        string fingerprint = NavigationDoorFingerprint.ForZone(zone);
        return string.IsNullOrEmpty(fingerprint)
            ? Array.Empty<AutonomousFrontierPatrolStore.ZonePrint>()
            : new[] { new AutonomousFrontierPatrolStore.ZonePrint(zone.ID, fingerprint) };
    }

    /// <summary>Loads persisted points and positive route answers into RAM at startup.</summary>
    public static void LoadSaved()
    {
        foreach (AutonomousFrontierPatrolStore.PointEntry entry in AutonomousFrontierPatrolStore.PointsSnapshot())
        {
            lock (Sync)
                Zones[(entry.Region, entry.Zone)] = new Built(entry.Points ?? Array.Empty<Vector3>(), 0, entry.FrontierStart,
                    entry.Zones ?? Array.Empty<AutonomousFrontierPatrolStore.ZonePrint>(), true);
        }
        foreach (AutonomousFrontierPatrolStore.RouteEntry entry in AutonomousFrontierPatrolStore.RoutesSnapshot())
        {
            if (entry.Zones == null || entry.Zones.Length == 0) continue;
            RouteCache[new RouteKey(entry.Region, (eRealm)entry.Realm, entry.StartZone, entry.Zone, entry.Index, entry.StartCell)] =
                new RouteAnswer(true, 0, entry.Point, entry.Zones, true);
        }
    }

    /// <summary>The fixed points of a zone; empty while the zone is not built yet or a disk entry's doors changed.</summary>
    public static Vector3[] PointsOf(ushort region, ushort zone)
    {
        lock (Sync)
        {
            if (!Zones.TryGetValue((region, zone), out Built built)) return [];
            if (built.FromDisk && !ZonesStillMatch(built.Zones)) return [];
            return built.Points;
        }
    }

    /// <summary>The first point on the open-frontier side of a built ambush rectangle: the single entry a bot uses while it is
    /// still outside the area. Null when the rectangle has no frontier-side point.</summary>
    public static Vector3? EntryPoint(ushort region, ushort zone)
    {
        lock (Sync)
            if (Zones.TryGetValue((region, zone), out Built built) &&
                (!built.FromDisk || ZonesStillMatch(built.Zones)) &&
                built.Points.Length > built.FrontierStart)
                return built.Points[built.FrontierStart];
        return null;
    }

    /// <summary>Builds (at most <see cref="ZonesPerCall"/>) zones that have no points yet. <paramref name="camps"/> are live clearings with mobs.</summary>
    public static void BuildSome(IEnumerable<AutonomousRvrRoamZones.PatrolZone> zones,
        Func<IReadOnlyCollection<(ushort Region, ushort Zone, Vector3 Point)>> campsOf, long now)
    {
        var nav = PathfindingProvider.Instance;
        if (!nav.IsAvailable || !zones.Any(zone => NeedsBuild(zone, now)))
            return;
        IReadOnlyCollection<(ushort Region, ushort Zone, Vector3 Point)> camps = campsOf();
        int built = 0;
        foreach (AutonomousRvrRoamZones.PatrolZone patrolZone in zones)
        {
            if (built >= ZonesPerCall)
                return;
            if (!NeedsBuild(patrolZone, now))
                continue;
            Zone zone = WorldMgr.GetRegion(patrolZone.Region)?.Zones.FirstOrDefault(z => z.ID == patrolZone.Zone);
            if (zone == null || !nav.HasNavmesh(zone))
                continue;
            built++;
            Vector3[] points = Spread(Candidates(nav, zone, camps.Where(c => c.Region == patrolZone.Region && c.Zone == patrolZone.Zone)
                .Select(c => c.Point)), PointsPerZone,
                (from, to) => AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, from, to));
            AutonomousFrontierPatrolStore.ZonePrint[] zonePrints = ZonePrints(zone);
            ForgetPointRoutes(patrolZone.Region, patrolZone.Zone);
            lock (Sync)
                Zones[(patrolZone.Region, patrolZone.Zone)] = new Built(points, now, 0, zonePrints, false);
            if (points.Length > 0 && zonePrints.Length > 0)
                AutonomousFrontierPatrolStore.RememberPoints(new AutonomousFrontierPatrolStore.PointEntry(
                    patrolZone.Region, patrolZone.Zone, zone.ID, 0, points, zonePrints));
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrPatrolPoints));
            if (log.IsInfoEnabled)
                log.Info($"RVR_PATROL_POINTS region={patrolZone.Region} zone={patrolZone.Zone} name=\"{zone.Description}\" points={points.Length} " +
                         $"at={string.Join(";", points.Select(p => $"{p.X:0},{p.Y:0}"))}");
        }
    }

    /// <summary>A route check is remembered this long, per zone of the start.</summary>
    public const long RouteMemoryMilliseconds = 10 * 60_000;
    /// <summary>The route-check thread rests this long between two checks, and when nothing is queued.</summary>
    public const int WorkerPauseMilliseconds = 10;
    public const int WorkerIdleMilliseconds = 250;
    /// <summary>Requests waiting for a check; more than this are dropped and asked again at the next choice.</summary>
    public const int MaximumPending = 2_000;

    // Owner 2026-11-09: a patrol check is remembered per ZONE of the start (not per 2,048-unit cell: a moving group left every cell
    // it had checked and kept only the keep anchors, which were not checked), and per goal: a patrol point (index 0..) or a keep
    // anchor (negative index).
    // Owner 2026-11-26: an ambush rectangle is shared by solo bots standing at different portal keeps and positions. There the answer
    // is per realm and per 2,048-unit start cell; a cell's failures are kept for the same ten minutes, so a moving ambusher does not
    // queue a fresh set of checks at every step. A patrol zone keeps the per-zone answer it had.
    private readonly record struct RouteKey(ushort Region, eRealm Realm, ushort StartZone, ushort Zone, int Index, long StartCell);
    private readonly record struct RouteAnswer(bool Ok, long Tick, Vector3 Point,
        AutonomousFrontierPatrolStore.ZonePrint[] Zones, bool FromDisk);
    private sealed record RouteRequest(RouteKey Key, Region Region, eRealm Realm, Vector3 Start, Vector3 Goal);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<RouteKey, RouteAnswer> RouteCache = new();

    /// <summary>Pure: stored point and current points[index] coincide within the 4-unit squared tolerance.</summary>
    public static bool RoutePointMatches(Vector3 stored, Vector3 current) => Vector3.DistanceSquared(stored, current) <= 4f;

    /// <summary>Pure: a RAM answer keeps its 10-minute lifetime; a positive answer loaded from disk lives while its zone doors and point match.</summary>
    public static bool RouteAnswerValid(bool ok, long tick, long now, bool fromDisk, bool zonesMatch, bool pointMatches = true) =>
        pointMatches && (fromDisk ? ok && zonesMatch : now >= tick && now - tick < RouteMemoryMilliseconds);

    private static bool RouteAnswerValid(RouteAnswer answer, long now, Vector3? expectedPoint)
    {
        if (expectedPoint.HasValue && !RoutePointMatches(answer.Point, expectedPoint.Value)) return false;
        return answer.FromDisk
            ? RouteAnswerValid(answer.Ok, answer.Tick, now, true,
                answer.Zones is { Length: > 0 } && ZonesStillMatch(answer.Zones))
            : RouteAnswerValid(answer.Ok, answer.Tick, now, false, true);
    }

    private static void ForgetPointRoutes(ushort region, ushort zone)
    {
        foreach (RouteKey key in RouteCache.Keys
                     .Where(key => key.Region == region && key.Zone == zone && key.Index >= 0).ToArray())
            RouteCache.TryRemove(key, out _);
        AutonomousFrontierPatrolStore.ForgetPointRoutes(region, zone);
    }
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<RouteKey, byte> Queued = new();
    private static readonly System.Collections.Concurrent.ConcurrentQueue<RouteRequest> Pending = new();
    private static System.Threading.Thread _worker;

    /// <summary>
    /// Owner 2026-11-09: a group patrols only the points of its zone that it has a complete route to from where it stands. The
    /// answers known so far are returned at once; a point with no answer yet (or an expired one) is queued, in random order, and
    /// is offered from the next choice on, once <see cref="Pump"/> has checked it. In another region (the group crosses by the
    /// teleporter) the route is not checked and every point is offered.
    /// </summary>
    public static List<(int Index, Vector3 Point)> ReachablePoints(Region region, eRealm realm, ushort startZone, ushort zone, Vector3 start, long now) =>
        ReachablePoints(region, realm, startZone, zone, start, now, out _);

    /// <summary>Same as above; <paramref name="knownFalse"/> counts the points already known unreachable from this start cell.</summary>
    public static List<(int Index, Vector3 Point)> ReachablePoints(Region region, eRealm realm, ushort startZone, ushort zone, Vector3 start,
        long now, out int knownFalse)
    {
        Vector3[] points = PointsOf(region.ID, zone);
        var result = new List<(int, Vector3)>();
        var missing = new List<int>();
        knownFalse = 0;
        bool ambush = AutonomousRvrAmbushAreas.IsAmbushPointsZone(zone);
        long startCell = ambush ? AmbushStartCell(start) : 0;
        for (int index = 0; index < points.Length; index++)
        {
            var key = new RouteKey(region.ID, realm, startZone, zone, index, startCell);
            if (RouteCache.TryGetValue(key, out RouteAnswer known) && RouteAnswerValid(known, now, points[index]))
            {
                if (known.Ok) result.Add((index, points[index]));
                else knownFalse++;
            }
            else if (!Queued.ContainsKey(key))
                missing.Add(index);
        }
        // A random order, so that the first points checked are not always the first of the list.
        foreach (int index in missing.OrderBy(_ => Random.Shared.Next()))
        {
            if (Pending.Count >= MaximumPending)
                break;
            var key = new RouteKey(region.ID, realm, startZone, zone, index, startCell);
            if (Queued.TryAdd(key, 0))
                Pending.Enqueue(new RouteRequest(key, region, realm, start, points[index]));
        }
        return result;
    }

    public enum RouteState { Unknown, Reachable, Unreachable }

    /// <summary>One point's route state from this start cell; the first call asks the worker, later calls read its answer.</summary>
    public static RouteState GetRouteState(Region region, eRealm realm, ushort startZone, ushort zone, int index,
        Vector3 start, long now)
    {
        Vector3[] points = PointsOf(region.ID, zone);
        if (index < 0 || index >= points.Length)
            return RouteState.Unreachable;
        long startCell = AutonomousRvrAmbushAreas.IsAmbushPointsZone(zone) ? AmbushStartCell(start) : 0;
        var key = new RouteKey(region.ID, realm, startZone, zone, index, startCell);
        if (RouteCache.TryGetValue(key, out RouteAnswer known) && RouteAnswerValid(known, now, points[index]))
            return known.Ok ? RouteState.Reachable : RouteState.Unreachable;
        if (Pending.Count < MaximumPending && Queued.TryAdd(key, 0))
            Pending.Enqueue(new RouteRequest(key, region, realm, start, points[index]));
        return RouteState.Unknown;
    }

    /// <summary>The 2,048-unit start cell of an ambush route check; zero for the patrol zones, which keep one answer per start zone.</summary>
    private const int AmbushStartCellShift = 11;
    private static long AmbushStartCell(Vector3 start) =>
        unchecked(((long)((int)start.X >> AmbushStartCellShift) << 42) ^
                  ((long)((int)start.Y >> AmbushStartCellShift) << 21) ^
                  ((int)start.Z >> AmbushStartCellShift));

    /// <summary>
    /// The same check for a keep anchor (a patrol point at a keep): true when a complete route from the start zone is known; an
    /// anchor with no answer yet is queued and is not offered until it has one. <paramref name="anchor"/> tells the anchors apart.
    /// </summary>
    public static bool AnchorReachable(Region region, eRealm realm, ushort startZone, Vector3 start, ushort goalZone, int anchor,
        Vector3 goal, long now)
    {
        var key = new RouteKey(region.ID, realm, startZone, goalZone, -1 - anchor, 0);
        if (RouteCache.TryGetValue(key, out RouteAnswer known) && RouteAnswerValid(known, now, null))
            return known.Ok;
        if (Pending.Count < MaximumPending && Queued.TryAdd(key, 0))
            Pending.Enqueue(new RouteRequest(key, region, realm, start, goal));
        return false;
    }

    /// <summary>
    /// Owner 2026-11-09: the queued route checks are done on a thread of their own, never in a bot's AI turn: one multi-zone check can
    /// last 1-3 s, and run in a turn it stalled the whole server (4 of the 6 stalls in an hour). The first call starts the thread;
    /// the AI turns only read the answers (<see cref="ReachablePoints"/>, <see cref="AnchorReachable"/>).
    /// </summary>
    public static void Pump(IPathfindingMgr nav, long now)
    {
        if (_worker != null || !nav.IsAvailable)
            return;
        lock (Sync)
        {
            if (_worker != null)
                return;
            _worker = new System.Threading.Thread(() => RunChecks(nav))
            {
                IsBackground = true, Name = "RvrRouteChecks", Priority = System.Threading.ThreadPriority.BelowNormal
            };
            _worker.Start();
        }
    }

    private static void RunChecks(IPathfindingMgr nav)
    {
        while (true)
        {
            if (!Pending.TryDequeue(out RouteRequest request))
            {
                System.Threading.Thread.Sleep(WorkerIdleMilliseconds);
                continue;
            }
            bool ok = false;
            var visited = new HashSet<ushort>();
            try { ok = AutonomousRvrRally.HasRoute(request.Region, nav, request.Realm, request.Start, request.Goal, visited); }
            catch (Exception exception)
            {
                DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrPatrolPoints)).Warn("RVR_ROUTE_CHECK_FAILED", exception);
            }
            long tick = GameLoop.GameLoopTime;
            AutonomousFrontierPatrolStore.ZonePrint[] zonePrints = RouteZonePrints(request, visited);
            RouteCache[request.Key] = new RouteAnswer(ok, tick, request.Goal, zonePrints, false);
            if (AutonomousFrontierPatrolStore.ShouldPersistRouteAnswer(ok, zonePrints.Length > 0))
                AutonomousFrontierPatrolStore.RememberRoute(new AutonomousFrontierPatrolStore.RouteEntry(
                    request.Key.Region, (int)request.Key.Realm, request.Key.StartZone, request.Key.Zone,
                    request.Key.Index, request.Key.StartCell, request.Goal, zonePrints, DateTime.UtcNow.Ticks));
            Queued.TryRemove(request.Key, out _);
            System.Threading.Thread.Sleep(WorkerPauseMilliseconds);
        }
    }

    private static bool NeedsBuild(AutonomousRvrRoamZones.PatrolZone patrolZone, long now)
    {
        lock (Sync)
        {
            if (!Zones.TryGetValue((patrolZone.Region, patrolZone.Zone), out Built old)) return true;
            if (old.FromDisk && !ZonesStillMatch(old.Zones)) return true;
            return old.Points.Length == 0 && now - old.Tick >= RetryMilliseconds;
        }
    }

    private static AutonomousFrontierPatrolStore.ZonePrint[] RouteZonePrints(RouteRequest request, ICollection<ushort> visited)
    {
        var ids = new HashSet<ushort>(visited ?? Array.Empty<ushort>());
        if (WorldMgr.Zones.TryGetValue(request.Key.StartZone, out Zone startZone)) ids.Add(startZone.ID);
        Zone fromZone = request.Region?.GetZone((int)request.Start.X, (int)request.Start.Y);
        if (fromZone != null) ids.Add(fromZone.ID);
        Zone goalZone = request.Region?.GetZone((int)request.Goal.X, (int)request.Goal.Y);
        if (goalZone != null) ids.Add(goalZone.ID);
        var prints = new List<AutonomousFrontierPatrolStore.ZonePrint>(ids.Count);
        foreach (ushort id in ids.OrderBy(id => id))
        {
            if (!WorldMgr.Zones.TryGetValue(id, out Zone zone)) continue;
            string fingerprint = NavigationDoorFingerprint.ForZone(zone);
            if (!string.IsNullOrEmpty(fingerprint))
                prints.Add(new AutonomousFrontierPatrolStore.ZonePrint(id, fingerprint));
        }
        return prints.ToArray();
    }

    private static List<Vector3> Candidates(IPathfindingMgr nav, Zone zone, IEnumerable<Vector3> camps)
    {
        var raw = new List<Vector3>(camps);
        // The grid points start at the typical floor height of the zone (the middle camp), not at zero: the nearest floor to a
        // point at zero is the lowest one around, which in a mountain zone is a gully or a tunnel.
        float typicalFloor = raw.Count == 0 ? 0 : raw.OrderBy(p => p.Z).ElementAt(raw.Count / 2).Z;
        for (int i = 0; i < GridSteps; i++)
            for (int j = 0; j < GridSteps; j++)
                raw.Add(new(zone.XOffset + (i + 0.5f) * zone.Width / GridSteps, zone.YOffset + (j + 0.5f) * zone.Height / GridSteps, typicalFloor));
        return SnapToFloor(nav, zone, raw, typicalFloor);
    }

    /// <summary>
    /// Each point moved to the nearest floor of the navigation mesh, kept only when it is still in the zone, outside the zone's pockets,
    /// has a way out and (with <paramref name="accept"/>) is accepted by the caller.
    /// </summary>
    private static List<Vector3> SnapToFloor(IPathfindingMgr nav, Zone zone, IEnumerable<Vector3> raw, float typicalFloor,
        Func<Vector3, bool> accept = null)
    {
        var result = new List<Vector3>();
        foreach (Vector3 point in raw)
        {
            Vector3? floor = nav.GetClosestPoint(zone, point, 600, 600, typicalFloor == 0 ? 20_000 : 1_500, nav.DefaultFilters);
            if (!floor.HasValue || zone.ZoneRegion?.GetZone((int)floor.Value.X, (int)floor.Value.Y) != zone ||
                AutonomousZonePockets.Contains(zone.ID, floor.Value.X, floor.Value.Y, floor.Value.Z) ||
                !AutonomousRendezvousNavigation.HasLocalExit(nav, zone, floor.Value) ||
                accept != null && !accept(floor.Value))
                continue;
            result.Add(floor.Value);
        }
        return result;
    }

    /// <summary>Candidates of a rectangle's grid: columns along the wall, and rows on each side of it (so each half has the same).</summary>
    public const int AmbushGridAlong = 9;
    public const int AmbushGridAcrossPerSide = 7;
    /// <summary>Patrol points of each half of a rectangle (the enemy entry area, the open frontier).</summary>
    public const int PointsPerAmbushHalf = 12;
    /// <summary>Rectangles built per call: one, since a rectangle is two spreads of a hundred candidates.</summary>
    public const int AmbushAreasPerCall = 1;

    /// <summary>
    /// Owner 2026-11-25: the patrol points of the ambush rectangles, built like the zones' (candidates on a grid, each snapped to the mesh and
    /// checked for a way out, then spread by farthest-point sampling), but a half at a time, so that both halves of the wall have points.
    /// They are kept under the rectangle's <see cref="AutonomousRvrAmbushAreas.Area.PointsZone"/>, so <see cref="PointsOf"/> and
    /// <see cref="ReachablePoints"/> serve them as they serve a zone. Builds at most <see cref="AmbushAreasPerCall"/> rectangles per call.
    /// </summary>
    public static void BuildAmbushSome(IEnumerable<AutonomousRvrAmbushAreas.Area> areas, long now)
    {
        var nav = PathfindingProvider.Instance;
        if (!nav.IsAvailable)
            return;
        int built = 0;
        foreach (AutonomousRvrAmbushAreas.Area area in areas)
        {
            if (built >= AmbushAreasPerCall)
                return;
            if (!NeedsBuild(new AutonomousRvrRoamZones.PatrolZone(area.Region, area.PointsZone), now))
                continue;
            Zone zone = WorldMgr.GetRegion(area.Region)?.Zones.FirstOrDefault(z => z.ID == area.Zone);
            if (zone == null || !nav.HasNavmesh(zone))
                continue;
            built++;
            // The grid starts at the height of the gate, the floor the rectangle is built around.
            List<Vector3> snapped = SnapToFloor(nav, zone,
                AutonomousRvrAmbushAreas.GridPoints(area, AmbushGridAlong, AmbushGridAcrossPerSide).Select(g => new Vector3(g.Point.X, g.Point.Y, area.Gate.Z)),
                area.Gate.Z, floor => area.Contains(floor.X, floor.Y));
            // Owner 2026-11-26: both directions. A point reachable from the first but with no way back is a trap for a solo
            // ambusher, which has no leader to pull it out; the route check from that point then finds nothing.
            bool BothWays(Vector3 from, Vector3 to) =>
                AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, from, to) &&
                AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, to, from);
            Vector3[] entrySide = Spread(snapped.Where(p => area.Local(p.X, p.Y).Across <= 0).ToList(), PointsPerAmbushHalf, BothWays);
            Vector3[] frontierSide = Spread(snapped.Where(p => area.Local(p.X, p.Y).Across > 0).ToList(), PointsPerAmbushHalf, BothWays);
            Vector3[] points = [.. entrySide, .. frontierSide];
            AutonomousFrontierPatrolStore.ZonePrint[] zonePrints = ZonePrints(zone);
            ForgetPointRoutes(area.Region, area.PointsZone);
            lock (Sync)
                Zones[(area.Region, area.PointsZone)] = new Built(points, now, entrySide.Length, zonePrints, false);
            if (points.Length > 0 && zonePrints.Length > 0)
                AutonomousFrontierPatrolStore.RememberPoints(new AutonomousFrontierPatrolStore.PointEntry(
                    area.Region, area.PointsZone, zone.ID, entrySide.Length, points, zonePrints));
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrPatrolPoints));
            if (log.IsInfoEnabled)
                log.Info($"RVR_AMBUSH_POINTS area=\"{area.Name}\" index={area.Index} region={area.Region} zone={area.Zone} " +
                         $"entrySide={entrySide.Length} frontierSide={frontierSide.Length} " +
                         $"at={string.Join(";", points.Select(p => $"{p.X:0},{p.Y:0}"))}");
        }
    }

    /// <summary>
    /// Farthest-point sampling: the first point is the candidate nearest the centre of all of them, then each next one is
    /// the candidate whose distance to the nearest chosen point is greatest. With <paramref name="connected"/> a candidate is
    /// taken only when a way leads to it from the first point (a shelf or an island of the mesh is left out); when the first
    /// point turns out to sit on an island itself (most candidates refused) the next candidate nearest the centre becomes the
    /// first point instead, up to three times. Pure.
    /// </summary>
    public static Vector3[] Spread(IReadOnlyList<Vector3> candidates, int count, Func<Vector3, Vector3, bool> connected = null)
    {
        var pool = new List<Vector3>();
        foreach (Vector3 candidate in candidates)
            if (pool.All(p => Vector2.Distance(new(p.X, p.Y), new(candidate.X, candidate.Y)) >= MinimumSeparation))
                pool.Add(candidate);
        if (pool.Count == 0)
            return [];
        var centre = new Vector2(pool.Average(p => p.X), pool.Average(p => p.Y));
        Vector3[] nearCentre = [.. pool.OrderBy(p => Vector2.DistanceSquared(new(p.X, p.Y), centre)).Take(3)];
        List<Vector3> best = [];
        foreach (Vector3 first in nearCentre)
        {
            var chosen = new List<Vector3> { first };
            var rest = pool.Where(p => p != first).ToList();
            int refused = 0;
            while (chosen.Count < count && rest.Count > 0)
            {
                Vector3 next = rest.OrderByDescending(p => chosen.Min(c => Vector2.DistanceSquared(new(p.X, p.Y), new(c.X, c.Y)))).First();
                rest.Remove(next);
                if (connected != null && !connected(first, next))
                {
                    refused++;
                    continue;
                }
                chosen.Add(next);
            }
            if (chosen.Count > best.Count)
                best = chosen;
            if (chosen.Count >= count || refused <= pool.Count / 2)
                break;
        }
        return [.. best];
    }
}
