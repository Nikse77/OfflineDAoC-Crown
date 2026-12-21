using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DOL.GS;

// Called only when choosing an assembly point, never in a bot's movement tick.
// A valid nav polygon may still be an isolated prop top, not a usable town floor.
public static class AutonomousRendezvousNavigation
{
    // Open lower-city ground: complete corridors to the bank/exit and unobstructed
    // formation rings verified on zone120. Do not randomize onto nearby steps.
    public static Vector3 JordheimMeetingPoint => new(34100, 34600, 8008);

    public static bool TryChooseFixedPoint(IPathfindingMgr nav, Zone zone, Vector3 anchor, out Vector3 point)
    {
        point = default;
        if (zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone)) return false;
        Vector3? floor = nav.GetClosestPoint(zone, anchor, 48, 48, 96, nav.DefaultFilters);
        if (!floor.HasValue || !HasLocalExit(nav, zone, floor.Value)) return false;
        point = floor.Value;
        return true;
    }

    public static bool CanReachFrom(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 rendezvous)
    {
        AutonomousNavigationSurface.TryFloor(nav, zone, start, out start);
        return AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, start, rendezvous);
    }

    /// <summary>The slot failure of a center that cannot move along the ground at all: it stands on a patch cut off from the
    /// ground around it (owner 2026-12-06, the hibernia-06f74b-370 regroup point in Breifine).</summary>
    public const string NoGroundFromCenter = "no ground between the center and the slot";

    /// <summary>
    /// Resolves one deterministic formation offset without allowing it to land
    /// on a nearby prop, shelf, or disconnected polygon. This is called while a
    /// party is formed (and when its membership changes), never every movement
    /// tick.
    /// </summary>
    public static bool TryResolveFormationSlot(
        IPathfindingMgr nav,
        Zone zone,
        Vector3 center,
        Vector3 desired,
        out Vector3 slot) =>
        TryResolveFormationSlot(nav, zone, center, desired, out slot, out _);

    /// <summary>
    /// Same as above, and <paramref name="failure"/> says which of the checks refused the slot (2026-11-19 log: 51 failed slot
    /// builds in 3 hours, always a different member, and nothing said whether it was the ground, the 48 units, the height or the corridor).
    /// </summary>
    public static bool TryResolveFormationSlot(
        IPathfindingMgr nav,
        Zone zone,
        Vector3 center,
        Vector3 desired,
        out Vector3 slot,
        out string failure)
    {
        slot = default;
        failure = string.Empty;
        if (zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone))
        {
            failure = "no navmesh in the zone";
            return false;
        }

        Vector3? moved = AutonomousNavigationSurface.MoveAlongGround(nav, zone, center, desired);
        if (!moved.HasValue)
        {
            failure = NoGroundFromCenter;
            return false;
        }

        float off = Vector2.Distance(new(moved.Value.X, moved.Value.Y), new(desired.X, desired.Y));
        if (off > 48)
        {
            failure = $"the ground ends {(int)off} units from the slot";
            return false;
        }

        float dz = moved.Value.Z - center.Z;
        if (MathF.Abs(dz) > 160)
        {
            failure = $"the slot is {(int)dz} units from the height of the center";
            return false;
        }

        if (!AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, center, moved.Value))
        {
            failure = "no corridor from the center to the slot";
            return false;
        }

        if (!AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, moved.Value, center))
        {
            failure = "no corridor from the slot to the center";
            return false;
        }

        slot = moved.Value;
        return true;
    }

    public static bool CanReachFormationSlot(
        IPathfindingMgr nav,
        Region region,
        Zone memberZone,
        Zone slotZone,
        Vector3 memberPosition,
        Vector3 slot,
        AutonomousZoneItinerary.ZoneStepBudget budget = null)
    {
        if (region == null || memberZone == null || slotZone == null)
            return false;
        if (memberZone == slotZone)
            return CanReachFrom(nav, slotZone, memberPosition, slot);
        return AutonomousZoneItinerary.TryNextStep(region, memberZone, slotZone,
            memberPosition, slot, nav, out _, budget: budget);
    }

    /// <summary>
    /// Owner 2026-12-21: a party moving its meetup to a town near its camp proves the town once, from the meetup it
    /// already has, instead of once per member. Every member in that region was proven to reach the first meetup when
    /// the party formed (TryChooseRendezvous), so whatever reaches the town from there reaches it through there. The
    /// per-member searches cost up to 4.7 s in one AI turn (Unariaena, 585 corridors, 2026-12-21). The formation slots
    /// around the town, local and cheap, are resolved first; the one zone-step search runs only when they all resolve.
    /// </summary>
    public static bool PartyReachesTownThroughMeetup(Func<bool> slotsResolve, Func<bool> meetupReachesTown) =>
        slotsResolve() && meetupReachesTown();

    /// <summary>Owner 2026-12-17: how far a party member may stand from a party member that already
    /// proved its zone step and still borrow that proof through a local corridor.</summary>
    public const float ProvenMemberReach = 1000f;

    /// <summary>
    /// Owner 2026-12-17: a party choosing a meetup near a stable ran one zone-step search per member
    /// (200-300 ms each, 1.1-1.85 s stalls): the members stood in different 512-unit cache cells.
    /// A member in the same zone, within <see cref="ProvenMemberReach"/> of a member that already proved
    /// its step toward this meetup, and with a complete local corridor to that member, can walk there and
    /// follow the same proven step. When no such member exists the caller runs the normal search.
    /// </summary>
    public static bool CanReachThroughProvenMember(ushort memberZoneId, Vector3 memberPosition,
        IReadOnlyList<(ushort ZoneId, Vector3 Position)> proven, Func<Vector3, bool> corridorTo)
    {
        if (proven == null || corridorTo == null) return false;
        foreach ((ushort zoneId, Vector3 position) in proven)
        {
            if (zoneId != memberZoneId ||
                Vector3.DistanceSquared(memberPosition, position) > ProvenMemberReach * ProvenMemberReach)
                continue;
            if (corridorTo(position)) return true;
        }
        return false;
    }

    private static readonly Vector2[] ExitOffsets = [new(512, 0), new(0, 512), new(-512, 0), new(0, -512)];

    public static bool TryChoosePoint(IPathfindingMgr nav, Zone zone, Vector3 anchor, out Vector3 point)
    {
        point = default;
        if (zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone)) return false;
        Vector3? floor = nav.GetClosestPoint(zone, anchor, 48, 48, 96, nav.DefaultFilters);
        if (!floor.HasValue || !HasLocalExit(nav, zone, floor.Value)) return false;
        var choices = new List<Vector3> { floor.Value };
        for (int attempt = 0; attempt < 4; attempt++)
        {
            Vector3? candidate = nav.GetRandomPoint(zone, floor.Value, 240, nav.DefaultFilters);
            if (candidate.HasValue && Vector3.DistanceSquared(candidate.Value, floor.Value) <= 300 * 300 &&
                ConnectedBothWays(nav, zone, floor.Value, candidate.Value) && HasLocalExit(nav, zone, candidate.Value))
                choices.Add(candidate.Value);
        }
        // A connected lower town floor is preferable to a reachable wall,
        // shelf, or raised service platform.  Keep the projected anchor when
        // candidates are on the same elevation so ordinary street rendezvous
        // remain stable and do not drift between sessions.
        point = choices.OrderBy(candidate => candidate.Z)
            .ThenBy(candidate => Vector3.DistanceSquared(candidate, floor.Value))
            .First();
        return true;
    }

    public static bool HasLocalExit(IPathfindingMgr nav, Zone zone, Vector3 center)
    {
        foreach (Vector2 offset in ExitOffsets)
        {
            Vector3 target = center + new Vector3(offset, 0);
            if (target.X < zone.XOffset || target.X >= zone.XOffset + zone.Width ||
                target.Y < zone.YOffset || target.Y >= zone.YOffset + zone.Height) continue;
            Vector3? exit = nav.GetClosestPoint(zone, target, 64, 64, 256, nav.DefaultFilters);
            if (exit.HasValue && ConnectedBothWays(nav, zone, center, exit.Value)) return true;
        }
        return false;
    }

    private static bool ConnectedBothWays(IPathfindingMgr nav, Zone zone, Vector3 a, Vector3 b) =>
        AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, a, b) &&
        AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, b, a);
}
