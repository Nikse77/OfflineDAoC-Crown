using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-14: the groups of an army march walk the road the march leader already planned, instead of planning a path of
/// their own to a formation place beside it. Chasing that moving place planned a fresh path every few seconds, and across a zone
/// border the zone-step planner chose crossings far away: on the march on rvr-keep-100 four group leaders walked 22,000
/// units north from the Connacht muster and back while the march leader crossed into Cruachan Gorge straight below it.
/// The march leader publishes its keep road (the validated points of FollowKeepTravel, seam pairs included) and the point it walks
/// to; a group leader far from its place walks that road point by point up to the last point the leader passed, then takes its
/// place beside the leader as before.
/// </summary>
public static class AutonomousMarchRoad
{
    /// <summary>A follower farther than this from every road point up to the leader's is not on the road (it keeps its own way).</summary>
    public const float JoinRadius = 4_000f;

    /// <summary>A road point this near counts as reached.</summary>
    public const float ReachedRadius = 120f;

    /// <summary>A road the march leader has not published for this long is no longer followed.</summary>
    public const long FreshMilliseconds = 60_000;

    /// <summary>A replanned road joins the old one when it starts this near the leg the leader was walking.</summary>
    public const float StitchRadius = 300f;

    // Source is the leader's own array (the road is rebuilt only when it changes); Points may carry the walked part of an older road
    // in front of it, Offset points long.
    private sealed record Road(ushort Region, Vector3[] Source, Vector3[] Points, int Offset, int LeaderIndex, long Tick);

    private static readonly ConcurrentDictionary<string, Road> Roads = new();

    /// <summary>
    /// The march leader's road toward this target and the index of the point it walks to. A road planned anew mid-march (a keep of
    /// the region changed hands, the leader replanned after a stall) starts where the leader stands; when that is on the leg it was
    /// walking, the part of the old road it already walked stays in front, so the groups behind it keep their road.
    /// </summary>
    public static void Publish(string targetId, ushort region, Vector3[] points, int leaderIndex, long now)
    {
        if (string.IsNullOrEmpty(targetId) || points == null || points.Length == 0) return;
        Roads.AddOrUpdate(targetId,
            _ => new(region, points, points, 0, leaderIndex, now),
            (_, old) =>
            {
                if (ReferenceEquals(old.Source, points) && old.Region == region)
                    return old with { LeaderIndex = old.Offset + leaderIndex, Tick = now };
                int walked = old.Region == region && now - old.Tick <= FreshMilliseconds
                    ? StitchLength(old.Points, old.LeaderIndex, points[0]) : 0;
                Vector3[] joined = walked == 0 ? points : [.. old.Points[..walked], .. points];
                return new(region, points, joined, walked, walked + leaderIndex, now);
            });
    }

    /// <summary>
    /// Pure: how many points of the old road stay in front of a new one starting at <paramref name="start"/>: the points the leader
    /// had passed, when the start lies on the leg it was walking; else none.
    /// </summary>
    public static int StitchLength(IReadOnlyList<Vector3> old, int leaderIndex, Vector3 start)
    {
        if (old == null || leaderIndex <= 0 || leaderIndex > old.Count) return 0;
        Vector3 from = old[leaderIndex - 1];
        Vector3 to = leaderIndex < old.Count ? old[leaderIndex] : from;
        return DistanceToLeg(start, from, to) <= StitchRadius ? leaderIndex : 0;
    }

    private static float DistanceToLeg(Vector3 point, Vector3 from, Vector3 to)
    {
        Vector3 leg = to - from;
        float length = leg.LengthSquared();
        float along = length <= 0 ? 0 : Math.Clamp(Vector3.Dot(point - from, leg) / length, 0f, 1f);
        return Vector3.Distance(point, from + leg * along);
    }

    public static bool TryGet(string targetId, ushort region, long now, out Vector3[] points, out int leaderIndex)
    {
        points = null;
        leaderIndex = -1;
        if (string.IsNullOrEmpty(targetId) || !Roads.TryGetValue(targetId, out Road road) || road.Region != region ||
            now - road.Tick > FreshMilliseconds)
            return false;
        points = road.Points;
        leaderIndex = road.LeaderIndex;
        return true;
    }

    /// <summary>
    /// Pure: the last road point a follower may walk to, the one the leader passed last (the leader walks to
    /// <paramref name="leaderIndex"/>, ahead of it); -1 while the leader has passed none: the groups stay with their place beside the
    /// leader. Owner 2026-11-14: with the first point as the limit they all set off for the first point of the road, the zone border
    /// crossing on the slope of Druim Ligen (z 6561), and crowded on it.
    /// </summary>
    public static int LastPoint(int count, int leaderIndex) =>
        count <= 0 || leaderIndex <= 0 ? -1 : Math.Min(leaderIndex - 1, count - 1);

    /// <summary>
    /// Pure: the index of the road point the follower at <paramref name="at"/> walks to next, or -1 when it is not on the road. It
    /// keeps its previous point while that is near, else joins at the nearest point; a reached point passes it on to the next. It
    /// never goes past <see cref="LastPoint"/>.
    /// </summary>
    public static int NextIndex(IReadOnlyList<Vector3> points, int leaderIndex, Vector3 at, int previous)
    {
        if (points == null || points.Count == 0) return -1;
        int last = LastPoint(points.Count, leaderIndex);
        if (last < 0) return -1;
        int index = -1;
        if (previous >= 0 && previous <= last && Vector3.DistanceSquared(at, points[previous]) <= JoinRadius * JoinRadius)
            index = previous;
        else
        {
            float best = JoinRadius * JoinRadius;
            for (int i = 0; i <= last; i++)
            {
                float distance = Vector3.DistanceSquared(at, points[i]);
                if (distance > best) continue;
                best = distance;
                index = i;
            }
            if (index < 0) return -1;
            // Already past the nearest point (nearer the next one than the nearest point is): no walk back to it.
            if (index < last && Vector3.DistanceSquared(at, points[index + 1]) < Vector3.DistanceSquared(points[index], points[index + 1]))
                index++;
        }
        // A reached point, or one the follower is already beyond (it overshot it on another way: a leg ordered by its place
        // beside the leader carried it past), is behind it: it walks on, never back to a point it has passed.
        while (index < last)
        {
            if (Vector3.DistanceSquared(at, points[index]) <= ReachedRadius * ReachedRadius ||
                IsBeyond(points[index], points[index + 1], at))
                index++;
            else
                break;
        }
        return index;
    }

    /// <summary>
    /// Pure: whether <paramref name="at"/> has gone past <paramref name="point"/> along the leg toward <paramref name="next"/>
    /// (in front of the plane through the point, and within <see cref="JoinRadius"/> of the next one).
    /// </summary>
    public static bool IsBeyond(Vector3 point, Vector3 next, Vector3 at) =>
        Vector3.Dot(at - point, next - point) > 0 && Vector3.DistanceSquared(at, next) <= JoinRadius * JoinRadius;
}
