using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-23: a bot can hold a PathFound route and still be unable to walk its first leg, because a wall,
/// a keep component or a ledge sits between it and the next node. The normal recovery tries side steps, short hops
/// and finally a relocation; this nudge is the small along-the-path attempt used in the gap where the escape would
/// otherwise give up. It never replaces an existing recovery: it is attempted only inside that gap.
///
/// The first attempt targets the first node at least 200 units along the active path, then 400, 600, 800 and 1024,
/// one per minute. Each move is a teleport followed by a fresh path from the new position, so the previous nodes are
/// discarded (GameBot.MoveTo already calls ForgetRouteAfterTeleport). Combat, aggro and casting always hold it.
/// </summary>
public static class AutonomousRouteNudgePolicy
{
    public const int MaxAttempts = 5;
    public const long IntervalMilliseconds = 60_000;
    public const float ProgressDistance = 240f;
    public const float MinimumNudgeDistance = 32f;

    private static readonly float[] Distances = [200f, 400f, 600f, 800f, 1024f];

    public static float DistanceForAttempt(int attempt) =>
        attempt >= 1 && attempt <= Distances.Length ? Distances[attempt - 1] : 0f;

    /// <summary>
    /// The same safety envelope as the existing terminal escape, plus the intentional stationary states a nudge must
    /// never interrupt. Any false result leaves the existing recovery exactly as it is.
    /// </summary>
    public static bool CanAttempt(bool alive, bool mayRelocate, bool playerLedGroup, bool temporaryHelper,
        bool stableTravel, bool followingLeader, bool holding, bool raidProtected, bool battleground,
        bool dungeon, bool assemblyOrRegroup) =>
        alive && mayRelocate && !playerLedGroup && !temporaryHelper && !stableTravel && !followingLeader &&
        !holding && !raidProtected && !battleground && !dungeon && !assemblyOrRegroup;

    /// <summary>True when the sequence must end and the existing relocation/abandon behavior takes over.</summary>
    public static bool ShouldStop(bool destinationChanged, bool leftPocket, bool progressed) =>
        destinationChanged || leftPocket || progressed;

    /// <summary>
    /// The first path node at least <paramref name="distance"/> along the path from <paramref name="origin"/>.
    /// Node spacing varies and the path is rebuilt after every nudge, so the caller measures a distance, not an index.
    /// </summary>
    public static bool TrySelectNode(IReadOnlyList<Vector3> nodes, Vector3 origin, float distance,
        bool allowLast, out Vector3 node)
    {
        node = default;
        if (nodes == null || nodes.Count == 0 || distance <= 0f)
            return false;

        Vector3 previous = origin;
        float travelled = 0f;
        bool hasLast = false;
        for (int i = 0; i < nodes.Count; i++)
        {
            Vector3 current = nodes[i];
            travelled += Vector3.Distance(previous, current);
            hasLast = true;
            if (travelled >= distance && Vector3.Distance(origin, current) >= MinimumNudgeDistance)
            {
                node = current;
                return true;
            }
            previous = current;
        }

        if (allowLast && hasLast && Vector3.Distance(origin, previous) >= MinimumNudgeDistance)
        {
            node = previous;
            return true;
        }

        return false;
    }
}
