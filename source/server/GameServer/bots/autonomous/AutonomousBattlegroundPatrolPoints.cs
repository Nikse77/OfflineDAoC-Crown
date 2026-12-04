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
    public const long RetryMilliseconds = 5 * 60_000;

    private static readonly HashSet<ushort> Regions = [165, 250, 251, 252, 253];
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
        foreach (ushort regionId in Regions)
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
        if (zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone))
        {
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

        Vector3? anchor = AnchorFloor(nav, zone, keeps);
        List<Vector3> candidates = Candidates(nav, zone, keeps, anchor);
        Vector3[] points = AutonomousRvrPatrolPoints.Spread(candidates, PointCount(regionId));
        Store(regionId, zoneId, points);
        DOL.Logging.LoggerManager.Create(typeof(AutonomousBattlegroundPatrolPoints)).Info(
            $"BG_PATROL_POINTS region={regionId} zone={zoneId} name=\"{zone.Description}\" points={points.Length} " +
            $"at={string.Join(";", points.Select(point => $"{point.X:0},{point.Y:0}"))}");
    }

    private static void Store(ushort region, ushort zone, Vector3[] points)
    {
        lock (Sync)
            Zones[(region, zone)] = new Built(points, GameLoop.GameLoopTime);
    }

    private static Vector3? AnchorFloor(IPathfindingMgr nav, Zone zone, AbstractGameKeep[] keeps)
    {
        AbstractGameKeep keep = keeps.FirstOrDefault(candidate => !candidate.IsPortalKeep) ?? keeps.FirstOrDefault();
        if (keep == null)
            return null;
        return nav.GetClosestPoint(zone, new Vector3(keep.X, keep.Y, keep.Z), 600, 600, 2_000, nav.DefaultFilters);
    }

    private static List<Vector3> Candidates(IPathfindingMgr nav, Zone zone, AbstractGameKeep[] keeps, Vector3? anchor)
    {
        float typicalZ = anchor?.Z ?? 0;
        var result = new List<Vector3>();
        for (int i = 0; i < GridSteps; i++)
        {
            for (int j = 0; j < GridSteps; j++)
            {
                float x = zone.XOffset + (i + 0.5f) * zone.Width / GridSteps;
                float y = zone.YOffset + (j + 0.5f) * zone.Height / GridSteps;
                Vector3? floor = nav.GetClosestPoint(zone, new Vector3(x, y, typicalZ), 600, 600,
                    typicalZ == 0 ? 20_000 : 1_500, nav.DefaultFilters);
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
                    AutonomousZonePockets.Contains(zone.ID, point.X, point.Y, point.Z) ||
                    !AutonomousRendezvousNavigation.HasLocalExit(nav, zone, point))
                    continue;
                if (anchor.HasValue &&
                    (!AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, anchor.Value, point) ||
                     !AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, point, anchor.Value)))
                    continue;
                result.Add(point);
            }
        }
        return result;
    }
}
