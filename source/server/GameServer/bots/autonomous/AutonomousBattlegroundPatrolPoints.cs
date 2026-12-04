using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using DOL.Events;
using DOL.GS.Keeps;

namespace DOL.GS;

/// <summary>
/// Owner 2026-12-04: one patrol catalog for every battleground zone. The old patrol point was a
/// random 6,000-14,000 unit ring around the central keep, which does not fit Cathal's shape and
/// forced a pathfinding check at every pick. Here a zone's points are built once on a background
/// thread from a grid over the whole zone, snapped to the mesh, filtered by border, keeps and
/// pockets, and spread by farthest-point sampling. At runtime a group only rotates through the
/// ready list.
/// </summary>
public static class AutonomousBattlegroundPatrolPoints
{
    public const int CathalPoints = 32;
    public const int OtherPoints = 24;
    public const int GridSteps = 12;
    public const int BorderMargin = 1_000;
    public const int KeepMargin = 2_500;
    // Cathal's mesh spans about 3,000-9,800; the old 1,500 search missed the high shelves.
    public const int FloorSearchHeight = 6_000;
    public const long RetryMilliseconds = 60_000;

    private static readonly ushort[] RegionOrder = [165, 250, 251, 252, 253];
    private static readonly HashSet<ushort> Regions = [.. RegionOrder];
    private static readonly object Sync = new();
    private static readonly Dictionary<(ushort Region, ushort Zone), Built> Zones = new();
    private static readonly ConcurrentQueue<(ushort Region, ushort Zone)> Pending = new();
    private static readonly ConcurrentDictionary<(ushort Region, ushort Zone), byte> Queued = new();
    private static Thread _worker;

    private sealed record Built(Vector3[] Points, long Tick);

    public static int PointCount(ushort region) => region == 165 ? CathalPoints : OtherPoints;

    /// <summary>The ready points of a zone; empty until its background build finishes.</summary>
    public static Vector3[] PointsOf(ushort region, ushort zone)
    {
        lock (Sync)
            return Zones.TryGetValue((region, zone), out Built built) ? built.Points : [];
    }

    /// <summary>Queues a zone once. An empty failed build is retried after <see cref="RetryMilliseconds"/>.</summary>
    public static void EnsureBuild(ushort region, ushort zone)
    {
        if (zone == 0 || !Regions.Contains(region))
            return;
        lock (Sync)
        {
            if (Zones.TryGetValue((region, zone), out Built built) &&
                (built.Points.Length > 0 || GameLoop.GameLoopTime - built.Tick < RetryMilliseconds))
                return;
            if (!Queued.TryAdd((region, zone), 0))
                return;
        }
        Pending.Enqueue((region, zone));
        StartWorker();
    }

    [GameServerStartedEvent]
    public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
    {
        foreach (ushort regionId in RegionOrder)
        {
            Region region = WorldMgr.GetRegion(regionId);
            if (region == null)
                continue;
            foreach (Zone zone in region.Zones)
                EnsureBuild(regionId, zone.ID);
        }
    }

    private static void StartWorker()
    {
        if (_worker != null)
            return;
        lock (Sync)
        {
            if (_worker != null)
                return;
            _worker = new Thread(Run)
            {
                IsBackground = true,
                Name = "BattlegroundPatrolPoints",
                Priority = ThreadPriority.BelowNormal,
            };
            _worker.Start();
        }
    }

    private static void Run()
    {
        while (true)
        {
            if (!Pending.TryDequeue(out (ushort Region, ushort Zone) key))
            {
                Thread.Sleep(200);
                continue;
            }
            try
            {
                Build(key.Region, key.Zone);
            }
            catch (Exception exception)
            {
                Store(key.Region, key.Zone, []);
                DOL.Logging.LoggerManager.Create(typeof(AutonomousBattlegroundPatrolPoints))
                    .Warn($"BG_PATROL_POINTS_FAILED region={key.Region} zone={key.Zone}", exception);
            }
            finally
            {
                Queued.TryRemove(key, out _);
            }
            Thread.Sleep(50);
        }
    }

    private static void Build(ushort regionId, ushort zoneId)
    {
        Region region = WorldMgr.GetRegion(regionId);
        Zone zone = region?.Zones.FirstOrDefault(candidate => candidate.ID == zoneId);
        IPathfindingMgr nav = PathfindingProvider.Instance;
        var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousBattlegroundPatrolPoints));
        if (zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone))
        {
            log.Info($"BG_PATROL_POINTS_SKIP region={regionId} zone={zoneId} reason=mesh");
            Store(regionId, zoneId, []);
            return;
        }

        AbstractGameKeep[] keeps = [];
        try
        {
            if (GameServer.Instance != null)
                keeps = GameServer.KeepManager?.GetKeepsOfRegion(regionId).ToArray() ?? [];
        }
        catch (Exception)
        {
            keeps = [];
        }
        if (keeps.Length == 0)
        {
            log.Info($"BG_PATROL_POINTS_SKIP region={regionId} zone={zoneId} reason=keeps");
            Store(regionId, zoneId, []);
            return;
        }

        Vector3? anchor = AnchorFloor(nav, zone, regionId);
        if (!anchor.HasValue)
        {
            log.Info($"BG_PATROL_POINTS_SKIP region={regionId} zone={zoneId} reason=anchor");
            Store(regionId, zoneId, []);
            return;
        }

        List<Vector3> candidates = Candidates(nav, zone, keeps, anchor.Value.Z);
        int wanted = PointCount(regionId);
        // Spread first, then pay for the route checks only on the shortlist: checking every
        // grid candidate in both directions was the heaviest part of the build.
        Vector3[] shortlist = AutonomousRvrPatrolPoints.Spread(candidates, Math.Min(candidates.Count, wanted * 3));
        Vector3[] points = shortlist.Where(point => HasRoute(nav, zone, anchor.Value, point)).Take(wanted).ToArray();
        Store(regionId, zoneId, points);
        log.Info(
            $"BG_PATROL_POINTS region={regionId} zone={zoneId} name=\"{zone.Description}\" points={points.Length} " +
            $"candidates={candidates.Count} shortlist={shortlist.Length} anchor={anchor.Value.X:0},{anchor.Value.Y:0},{anchor.Value.Z:0} " +
            $"at={string.Join(";", points.Select(point => $"{point.X:0},{point.Y:0}"))}");
    }

    private static void Store(ushort region, ushort zone, Vector3[] points)
    {
        lock (Sync)
            Zones[(region, zone)] = new Built(points, GameLoop.GameLoopTime);
    }

    private static Vector3? AnchorFloor(IPathfindingMgr nav, Zone zone, ushort regionId)
    {
        // Anchor on the open field outside a portal keep, not inside the central keep: the field
        // is the network the patrol actually uses and the central keep must not shape the catalog.
        BattlegroundBrackets.Bracket bracket = BattlegroundBrackets.ForRegion(regionId);
        if (bracket == null)
            return null;
        var floors = new List<Vector3>();
        foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
        {
            GameLocation arrival = BattlegroundBrackets.BotArrival(bracket, realm);
            if (arrival == null)
                continue;
            Vector3? floor = nav.GetClosestPoint(zone, new Vector3(arrival.X, arrival.Y, arrival.Z),
                600, 600, 2_000, nav.DefaultFilters);
            if (floor.HasValue)
                floors.Add(floor.Value);
        }
        if (floors.Count == 0)
            return null;

        // A portal-keep arrival can sit on a small mesh shelf of its own (Albion Cathal did).
        // Accept an anchor only when it reaches the other realms' arrivals too.
        for (int i = 0; i < floors.Count; i++)
        {
            bool connected = true;
            for (int j = 0; j < floors.Count && connected; j++)
                if (i != j && !HasRoute(nav, zone, floors[i], floors[j]))
                    connected = false;
            if (connected)
                return floors[i];
        }
        return floors[0];
    }

    private static List<Vector3> Candidates(IPathfindingMgr nav, Zone zone, AbstractGameKeep[] keeps, float typicalZ)
    {
        var result = new List<Vector3>();
        for (int i = 0; i < GridSteps; i++)
        {
            for (int j = 0; j < GridSteps; j++)
            {
                float x = zone.XOffset + (i + 0.5f) * zone.Width / GridSteps;
                float y = zone.YOffset + (j + 0.5f) * zone.Height / GridSteps;
                Vector3? floor = nav.GetClosestPoint(zone, new Vector3(x, y, typicalZ), 600, 600,
                    FloorSearchHeight, nav.DefaultFilters);
                if (!floor.HasValue)
                    continue;
                Vector3 point = floor.Value;
                if (point.X < zone.XOffset + BorderMargin || point.X > zone.XOffset + zone.Width - BorderMargin ||
                    point.Y < zone.YOffset + BorderMargin || point.Y > zone.YOffset + zone.Height - BorderMargin)
                    continue;
                if (keeps.Any(keep => Vector2.DistanceSquared(new(point.X, point.Y), new(keep.X, keep.Y)) <
                        (float)KeepMargin * KeepMargin))
                    continue;
                if (zone.ZoneRegion?.GetZone((int)point.X, (int)point.Y) != zone ||
                    AutonomousZonePockets.Contains(zone.ID, point.X, point.Y, point.Z))
                    continue;
                result.Add(point);
            }
        }
        return result;
    }

    private static bool HasRoute(IPathfindingMgr nav, Zone zone, Vector3 from, Vector3 to)
    {
        // Strict direct paths, and avoid closed doors: the runtime battleground door wrapper
        // rejects a point that only a closed gate made "reachable" during the build.
        Span<WrappedPathfindingNode> nodes = stackalloc WrappedPathfindingNode[512];
        return HasPath(nav, zone, from, to, nodes) && HasPath(nav, zone, to, from, nodes);
    }

    private static bool HasPath(IPathfindingMgr nav, Zone zone, Vector3 from, Vector3 to,
        Span<WrappedPathfindingNode> nodes)
    {
        PathfindingResult result = nav.GetPathStraight(zone, from, to, nav.BlockingDoorAvoidanceFilters, nodes);
        return result.Status == PathfindingStatus.PathFound && result.NodeCount > 0 &&
            result.NodeCount <= nodes.Length &&
            Vector3.DistanceSquared(nodes[result.NodeCount - 1].Position, to) <= 96 * 96;
    }
}
