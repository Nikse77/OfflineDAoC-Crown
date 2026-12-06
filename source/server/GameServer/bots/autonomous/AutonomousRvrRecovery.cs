using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS;

/// <summary>
/// Where an RvR bot is put back on the map when its route dies for real. Owner 2026-11-02: never its capital - the
/// nearest place its own army holds, so a bad hundred units cannot cost it the siege it was assigned to.
/// </summary>
public static class AutonomousRvrRecovery
{
    /// <summary>A hop shorter than this leaves the bot where it failed, which is what made the pocket count reset.</summary>
    public const float MinimumRelocationHop = 600f;

    public readonly record struct RecoveryPoint(ushort RegionId, Vector3 Position, string Name);

    /// <summary>
    /// The army's muster in this frontier first (the portal outpost attackers gather at), then the realm's own border
    /// keep in the same region. Both are places the realm already holds, so a bot put there can rejoin its group.
    /// </summary>
    public static RecoveryPoint[] Candidates(GameBot bot, Vector3 current) => Candidates(bot.Realm, bot.CurrentRegionID, current);

    /// <summary>
    /// A bot in a foreign frontier has no keep of its own in that region (2026-11-08: 95 RvR bots standing at the portal
    /// outpost, the muster itself, were sent to their capital in 6 hours). Its realm's border keep in its own frontier is
    /// the last candidate: the place its group forms, reached through the same portals.
    /// </summary>
    public static RecoveryPoint[] Candidates(eRealm realm, ushort regionId, Vector3 current)
    {
        var points = new List<RecoveryPoint>(2);
        if (AutonomousRvrStaging.TryGetSiegeMuster(realm, regionId, out var muster) && muster.RegionId == regionId)
            points.Add(new(muster.RegionId, muster.Position, muster.Name));
        if (AutonomousRvrStaging.TryGetBorderKeepNear(realm, regionId, new Vector2(current.X, current.Y), out var keep))
            points.Add(new(keep.RegionId, keep.Position, keep.Name));
        return points.ToArray();
    }

    /// <summary>How far the floor under a rendezvous may lie from its height before the point counts as off the mesh (a ledge above it).</summary>
    public const float MaximumRendezvousHeightGap = 96f;

    /// <summary>How far from the point a replacement floor may be (units, in steps), and how much lower or higher it may lie.</summary>
    public static readonly float[] RendezvousSearchRadii = [0f, 150f, 300f, 500f, 800f];
    public const float MaximumReplacementHeightGap = 400f;

    /// <summary>
    /// Owner 2026-11-20: a rendezvous must be on walkable ground. The point itself when the mesh has a floor under it at its height (it
    /// is not moved, and not tested for the main ground: the leader stands there); else the nearest floor around it (rings of 8
    /// directions up to 800 units) that is the main ground (<paramref name="connected"/>), not a ledge cut off from it. Null when there
    /// is none: the point stands on a ledge or in the void and nobody can be asked to go there. Pure.
    /// </summary>
    public static Vector3? GroundedRendezvous(Vector3 point, Func<Vector3, Vector3?> closestFloor, Func<Vector3, bool> connected)
    {
        foreach (float radius in RendezvousSearchRadii)
        {
            int directions = radius == 0f ? 1 : 8;
            for (int index = 0; index < directions; index++)
            {
                double angle = index * Math.PI * 2 / directions;
                Vector3 desired = point + new Vector3((float)(Math.Cos(angle) * radius), (float)(Math.Sin(angle) * radius), 0f);
                Vector3? floor = closestFloor(desired);
                if (!floor.HasValue)
                    continue;
                if (radius == 0f)
                {
                    if (Math.Abs(floor.Value.Z - point.Z) <= MaximumRendezvousHeightGap)
                        return point;
                    continue;
                }
                if (Math.Abs(floor.Value.Z - point.Z) <= MaximumReplacementHeightGap && connected(floor.Value))
                    return floor;
            }
        }
        return null;
    }

    /// <summary>
    /// Owner 2026-12-06: a replacement for a regroup point that stands on a cut-off patch. Unlike <see cref="GroundedRendezvous"/> the
    /// point itself is never kept (its floor is the patch): the nearest floor on the rings around it, within the replacement height
    /// gap, that <paramref name="usable"/> accepts (main ground where the party's slots can be built), or null.
    /// </summary>
    public static Vector3? ConnectedRendezvous(Vector3 point, Func<Vector3, Vector3?> closestFloor, Func<Vector3, bool> usable,
        int maximumUsableChecks = int.MaxValue)
    {
        int checks = 0;
        foreach (float radius in RendezvousSearchRadii)
        {
            if (radius == 0f)
                continue;
            for (int index = 0; index < 8; index++)
            {
                double angle = index * Math.PI * 2 / 8;
                Vector3 desired = point + new Vector3((float)(Math.Cos(angle) * radius), (float)(Math.Sin(angle) * radius), 0f);
                Vector3? floor = closestFloor(desired);
                if (!floor.HasValue || Math.Abs(floor.Value.Z - point.Z) > MaximumReplacementHeightGap)
                    continue;
                // 2026-12-06 review: each check may build the slots of the whole party in one tick; past the cap the caller falls back.
                if (checks++ >= maximumUsableChecks)
                    return null;
                if (usable(floor.Value))
                    return floor;
            }
        }
        return null;
    }

    /// <summary>
    /// The first candidate that is not where the bot already stands. A point under the bot cannot repair anything: the
    /// relocation would report success while the bot failed again from the same spot.
    /// </summary>
    public static bool TryPick(bool rvrDuty, Vector3 current, IReadOnlyList<RecoveryPoint> candidates,
        out RecoveryPoint chosen)
    {
        chosen = default;
        if (!rvrDuty || candidates == null)
            return false;
        for (int i = 0; i < candidates.Count; i++)
        {
            RecoveryPoint point = candidates[i];
            if (point.RegionId == 0)
                continue;
            if (Vector3.DistanceSquared(current, point.Position) <= MinimumRelocationHop * MinimumRelocationHop)
                continue;
            chosen = point;
            return true;
        }
        return false;
    }
}
