using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// A post the navmesh can reach (owner 2026-11-04). A spot chosen on the ground (a muster slot, a ring around a keep) is
/// snapped to the nearest floor of the mesh, and the nearest floor may be a separate piece of mesh with no way in: four
/// Albion bots walked to the end of the road beside Castle Sauvage, 245 units short of slot 14, failed three recoveries,
/// were put back at the keep and walked there again, for ten minutes, and the muster never counted them. Five of the
/// 24 slots of that muster were unreachable; so were two of the Druim Ligen ones. A post is now kept only if a path from
/// the place the bots arrive at gets to it; otherwise the post is where the path ends.
/// </summary>
public static class AutonomousReachablePost
{
    private static readonly Logger Log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

    /// <summary>Close enough to count as reaching the post (arrival at a post is judged at 160 units).</summary>
    public const float Tolerance = 120f;

    /// <summary>Pure rule: the wanted post when the path reaches it (or there is no answer), else the end of the path.</summary>
    public static Vector3 Decide(Vector3 wanted, Vector3? pathEnd) =>
        pathEnd is not { } end || Reaches(wanted, end) ? wanted : end;

    /// <summary>Owner 2026-11-06: height counts too. The path of four bots at Castle Sauvage and Hadrian's Wall ended 111 and 114 units
    /// from the post across the ground but 128 and 139 units above it, on a ledge with no way down, and was taken as arrived.</summary>
    public const float HeightTolerance = 48f;

    private static bool Reaches(Vector3 wanted, Vector3 end) =>
        Vector2.Distance(new(end.X, end.Y), new(wanted.X, wanted.Y)) <= Tolerance && MathF.Abs(end.Z - wanted.Z) <= HeightTolerance;

    /// <summary>
    /// Owner 2026-11-07: a muster post is judged from every border of its zone, not from the keep's centre. The Caer Erasleigh
    /// posts (zone 14) were reachable from the keep's centre, but a path from the Forest Sauvage border stops 22-32 units short of
    /// each of them: the army walked into the wall, the zone planner turned it back and forth between zones 0 and 11, and the
    /// run of 2026-11-07 saw about 1,000 such turns in ten hours.
    /// </summary>
    public const int AlternativeDirections = 6;

    /// <summary>Distances from the wanted post at which other spots are tried when it is not reached from every border.</summary>
    public static readonly float[] AlternativeRadii = [150f, 300f];

    /// <summary>
    /// Pure rule: the post reached from the most borders; the first of them (the wanted post comes first) on a tie. The wanted
    /// post is kept at once when every border reaches it. No border reaching anything leaves the first candidate.
    /// </summary>
    public static Vector3 Choose(IReadOnlyList<Vector3> candidates, IReadOnlyList<Vector3> borders, Func<Vector3, Vector3, bool> reaches,
        out int reachedFrom)
    {
        reachedFrom = 0;
        if (candidates.Count == 0) return default;
        if (borders.Count == 0) return candidates[0];
        int best = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            int reached = 0;
            foreach (Vector3 border in borders)
                if (reaches(border, candidates[i])) reached++;
            if (reached == borders.Count)
            {
                reachedFrom = reached;
                return candidates[i];
            }

            if (reached > reachedFrom)
            {
                reachedFrom = reached;
                best = i;
            }
        }

        return candidates[best];
    }

    private static readonly ConcurrentDictionary<(ushort Region, ushort Zone, int Realm), Vector3[]> BorderCache = new();
    private static readonly ConcurrentDictionary<(ushort Region, ushort Zone, int Realm, int X, int Y), Vector3> PostCache = new();

    /// <summary>
    /// Points of the zone's own ground just inside each border the realm's bots may cross (a few per border, only where both sides have
    /// floor at about the same height).
    /// </summary>
    public static Vector3[] BorderPoints(IPathfindingMgr nav, Region region, Zone zone, eRealm realm)
    {
        var key = (region.ID, zone.ID, (int)realm);
        if (BorderCache.TryGetValue(key, out Vector3[] known)) return known;
        var points = new List<Vector3>();
        foreach (Zone neighbour in region.Zones)
        {
            if (neighbour == zone || !nav.HasNavmesh(neighbour) || !AutonomousRealmBoundary.Allows(realm, region.ID, neighbour.ID)) continue;
            if (!AutonomousZoneItinerary.TryGetSharedEdge(neighbour, zone, out AutonomousZoneItinerary.Edge edge)) continue;
            const int Samples = 5;
            for (int i = 0; i < Samples; i++)
            {
                float coordinate = edge.Low + 96 + (edge.High - edge.Low - 192) * (i + 0.5f) / Samples;
                var step = edge.At(coordinate, 3000);
                Vector3? inside = nav.GetClosestPoint(neighbour, step.Inside, 24, 24, 6000, nav.DefaultFilters);
                Vector3? outside = nav.GetClosestPoint(zone, step.Outside, 24, 24, 6000, nav.DefaultFilters);
                if (inside.HasValue && outside.HasValue && MathF.Abs(inside.Value.Z - outside.Value.Z) <= 64)
                    points.Add(outside.Value);
            }
        }

        if (BorderCache.Count > 500) BorderCache.Clear();
        return BorderCache[key] = points.ToArray();
    }

    private static readonly object SavedPostsGate = new();
    private static bool _savedPostsLoaded;

    /// <summary>
    /// Puts the posts proven by an earlier run into <see cref="PostCache"/>, once (nothing when the store is off). The server calls it
    /// at startup, so no bot's turn reads the file; a bot that gets here first waits for the load instead of proving a post twice.
    /// </summary>
    public static void LoadSavedPosts()
    {
        if (Volatile.Read(ref _savedPostsLoaded)) return;
        lock (SavedPostsGate)
        {
            if (_savedPostsLoaded) return;
            foreach (AutonomousReachablePostStore.Entry entry in AutonomousReachablePostStore.LoadSaved())
                PostCache.TryAdd((entry.Region, entry.Zone, entry.Realm, entry.X, entry.Y), new Vector3(entry.PostX, entry.PostY, entry.PostZ));
            Volatile.Write(ref _savedPostsLoaded, true);
        }
    }

    private static IReadOnlyList<AutonomousReachablePostStore.Entry> SnapshotPosts() => PostCache
        .Select(pair => new AutonomousReachablePostStore.Entry(pair.Key.Region, pair.Key.Zone, pair.Key.Realm, pair.Key.X, pair.Key.Y,
            pair.Value.X, pair.Value.Y, pair.Value.Z))
        .ToArray();

    private static void LogChoice(Region region, Zone zone, eRealm realm, Vector3 wanted, Vector3 today, Vector3 chosen, int reachedFrom, int borders)
    {
        try
        {
            Log.Info($"MUSTER_POST_FROM_BORDERS region={region.ID} zone={zone.ID} realm={realm} wanted={(int)wanted.X},{(int)wanted.Y},{(int)wanted.Z} " +
                     $"fromKeep={(int)today.X},{(int)today.Y},{(int)today.Z} chosen={(int)chosen.X},{(int)chosen.Y},{(int)chosen.Z} " +
                     $"reachedFromBorders={reachedFrom}/{borders}");
        }
        catch
        {
            // A log line never changes where the army stands.
        }
    }

    /// <summary>
    /// The post to use, judged from every border of its zone: the wanted post, the spots around it, and the post <see cref="Resolve"/>
    /// gives from the keep (that one replaced a post the keep's centre could not reach by the end of its path, and at Caer Erasleigh
    /// the end of that path was reached from none of the borders). The one reached from the most borders wins, the wanted one on a tie.
    /// With no border data, or no candidate reached from any border, it is what <see cref="Resolve"/> gives, as before.
    /// </summary>
    public static Vector3 ResolveFromBorders(IPathfindingMgr nav, Region region, Zone zone, eRealm realm, Vector3 from, Vector3 wanted)
    {
        if (nav == null || region == null || zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone)) return Resolve(nav, zone, from, wanted);
        // A post already proven (earlier in this run or saved by an earlier one) is answered before any path is asked for.
        var key = (region.ID, zone.ID, (int)realm, (int)wanted.X >> 6, (int)wanted.Y >> 6);
        LoadSavedPosts();
        if (PostCache.TryGetValue(key, out Vector3 known)) return known;
        Vector3 today = Resolve(nav, zone, from, wanted);
        try
        {
            Vector3[] borders = BorderPoints(nav, region, zone, realm);
            Vector3 chosen = today;
            int reachedFrom = 0;
            if (borders.Length > 0)
            {
                var candidates = new List<Vector3> { wanted };
                foreach (float radius in AlternativeRadii)
                for (int i = 0; i < AlternativeDirections; i++)
                {
                    double angle = i * 2 * Math.PI / AlternativeDirections;
                    Vector3? floor = nav.GetClosestPoint(zone, new Vector3(wanted.X + (float)Math.Cos(angle) * radius,
                        wanted.Y + (float)Math.Sin(angle) * radius, wanted.Z), 96, 96, 400, nav.DefaultFilters);
                    if (floor.HasValue && MathF.Abs(floor.Value.Z - wanted.Z) <= HeightTolerance) candidates.Add(floor.Value);
                }

                if (today != wanted) candidates.Add(today);
                Vector3 best = Choose(candidates, borders, (border, post) => AutonomousZoneItinerary.HasDirectCorridor(nav, zone, border, post),
                    out reachedFrom);
                if (reachedFrom > 0) chosen = best;
                if (chosen != today)
                    LogChoice(region, zone, realm, wanted, today, chosen, reachedFrom, borders.Length);
            }

            if (PostCache.Count > 5000) PostCache.Clear();
            PostCache[key] = chosen;
            AutonomousReachablePostStore.ScheduleSave(SnapshotPosts);
            return chosen;
        }
        catch
        {
            return today;
        }
    }

    /// <summary>The post the path from <paramref name="from"/> can reach; the wanted one when the mesh gives no answer.</summary>
    public static Vector3 Resolve(IPathfindingMgr nav, Zone zone, Vector3 from, Vector3 wanted)
    {
        if (nav == null || zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone)) return wanted;
        try
        {
            Vector3 start = nav.GetClosestPoint(zone, from, 72, 72, 4096, nav.DefaultFilters) ?? from;
            Span<WrappedPathfindingNode> nodes = stackalloc WrappedPathfindingNode[256];
            PathfindingResult result = nav.GetPathStraight(zone, start, wanted, nav.DefaultFilters, nodes);
            if (result.NodeCount <= 0 || result.NodeCount > nodes.Length) return wanted;
            return Decide(wanted, nodes[result.NodeCount - 1].Position);
        }
        catch
        {
            return wanted;
        }
    }
}
