using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using DOL.GS.Keeps;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-28: a battleground bot must never cross a closed door of another realm's keep.
/// The rule is scoped to regions 250-253 on purpose: the frontier keeps its existing approach,
/// door-hold and siege behavior unchanged.
/// </summary>
public static class AutonomousBattlegroundDoors
{
    /// <summary>True only for autonomous bots inside a real battleground region (not the frontier).</summary>
    public static bool Applies(GameLiving living) =>
        UsesDoorAwarePaths(living?.CurrentRegionID ?? (ushort)0, living is GameBot { IsAutonomousWorldBot: true });

    public static bool UsesDoorAwarePaths(ushort regionId, bool autonomousWorldBot) =>
        autonomousWorldBot && BattlegroundBrackets.IsBattlegroundRegion(regionId);

    /// <summary>
    /// The door rule itself: an own-realm door, an attackable door at zero health (broken) and a
    /// door standing open are passable; every other closed door, posterns included, is not.
    /// </summary>
    public static bool DoorIsPassable(eRealm botRealm, eRealm doorRealm, bool attackable, bool alive, bool open) =>
        doorRealm == botRealm || (attackable && !alive) || open;

    /// <summary>
    /// The pathfinding view for this actor. Everywhere except a battleground this is the shared
    /// provider itself, so frontier routes are the same ones they were.
    /// </summary>
    public static IPathfindingMgr PathfindingFor(GameLiving living)
    {
        IPathfindingMgr nav = PathfindingProvider.Instance;
        if (!Applies(living) || living.CurrentRegion == null) return nav;
        return new DoorAwareNavigation(nav, (GameBot)living, living.CurrentRegion);
    }

    /// <summary>
    /// A recovery teleport beside the leader is allowed only when the straight line crosses no
    /// closed keep door and no wall. Battleground only; frontier recovery is unchanged.
    /// </summary>
    public static bool CanTeleport(GameBot member, GameBot leader, Vector3? destination = null)
    {
        if (!Applies(member) || leader == null || member.CurrentRegionID != leader.CurrentRegionID)
            return false;
        Zone zone = member.CurrentZone;
        if (zone == null || leader.CurrentZone == null || zone.ID != leader.CurrentZone.ID) return false;
        Vector3 target = destination ?? new Vector3(leader.X, leader.Y, leader.Z);
        return PathfindingProvider.Instance.HasLineOfSight(zone,
            new Vector3(member.X, member.Y, member.Z),
            target,
            PathfindingProvider.Instance.BlockingDoorAvoidanceFilters);
    }

    /// <summary>
    /// Owner 2026-11-28: an attack or a harmful cast across a closed keep door or a keep wall is
    /// refused. The shared line-of-sight ray with the blocking-door filter is used without the
    /// 150-unit grazing tolerance: inside a keep the wall is the point. Battleground only; the
    /// frontier keeps its existing line of sight, and doors are attacked, not crossed.
    /// </summary>
    public const int AttackSightEyeHeight = 48;
    public const long AttackSightCacheMilliseconds = 500;
    private const int AttackDoorMatchRadius = 256;
    private const int AttackWallTopTolerance = 400;
    private sealed class SightEntry { public int TargetId; public long Tick; public bool Blocked; }
    private static readonly ConditionalWeakTable<GameLiving, SightEntry> SightCache = new();
    private static readonly Dictionary<ushort, AbstractGameKeep> KeepsByRegion = new();
    private static readonly Dictionary<ushort, GameKeepDoor[]> AttackDoorsByRegion = new();

    public static bool BlocksAttack(GameLiving actor, GameLiving target)
    {
        if (!Applies(actor) || target == null || actor.CurrentRegionID != target.CurrentRegionID ||
            target is GameKeepDoor || actor is not GameBot bot) return false;
        Zone zone = actor.CurrentZone;
        if (zone == null || target.CurrentZone != zone) return false;
        long now = GameLoop.GameLoopTime;
        SightEntry entry = SightCache.GetOrCreateValue(actor);
        if (entry.TargetId == target.ObjectID && now - entry.Tick < AttackSightCacheMilliseconds)
            return entry.Blocked;
        Vector3 from = new(actor.X, actor.Y, actor.Z);
        Vector3 to = new(target.X, target.Y, target.Z);
        AbstractGameKeep keep = CentralKeep(actor.CurrentRegionID);
        // A closed enemy gate or postern blocks even when the mesh still flags its polygon as an
        // openable door. The assault's door policy, not the polygon flag, decides this line.
        bool blocked = keep != null && DoorLineBlocks(bot, keep, from, to);
        var nav = PathfindingProvider.Instance;
        if (!blocked && nav.IsAvailable && nav.HasNavmesh(zone))
        {
            if (keep != null)
            {
                Point3D keepPoint = new(keep.X, keep.Y, keep.Z);
                if (actor.GetDistanceTo(keepPoint) <= 2500 || target.GetDistanceTo(keepPoint) <= 2500)
                    blocked = !nav.HasLineOfSight(zone,
                        new Vector3(actor.X, actor.Y, actor.Z + AttackSightEyeHeight),
                        new Vector3(target.X, target.Y, target.Z + AttackSightEyeHeight),
                        nav.BlockingDoorAvoidanceFilters);
            }
        }
        entry.TargetId = target.ObjectID;
        entry.Tick = now;
        entry.Blocked = blocked;
        return blocked;
    }

    /// <summary>Just the closed-door part of <see cref="BlocksAttack"/>, for the target scan that
    /// already casts its own line-of-sight ray.</summary>
    public static bool BlocksDoorLine(GameLiving actor, GameLiving target)
    {
        if (!Applies(actor) || target == null || actor.CurrentRegionID != target.CurrentRegionID ||
            target is GameKeepDoor || actor is not GameBot bot || actor.CurrentZone == null ||
            target.CurrentZone != actor.CurrentZone) return false;
        AbstractGameKeep keep = CentralKeep(actor.CurrentRegionID);
        return keep != null && DoorLineBlocks(bot, keep,
            new Vector3(actor.X, actor.Y, actor.Z), new Vector3(target.X, target.Y, target.Z));
    }

    private static bool DoorLineBlocks(GameBot bot, AbstractGameKeep keep, Vector3 from, Vector3 to)
    {
        foreach (GameKeepDoor door in AttackDoors(bot.CurrentRegionID))
        {
            if (door == null || DoorIsPassable(bot.Realm, door.Realm, door.IsAttackableDoor, door.IsAlive,
                    door.State == eDoorState.Open))
                continue;
            // Only a line that crosses this door's wall line is a through-door attack; two bots on
            // the same side of a closed gate fight outside (or inside), not through it.
            AbstractGameKeep doorKeep = door.Component?.Keep ?? keep;
            double ox = door.X - doorKeep.X;
            double oy = door.Y - doorKeep.Y;
            double outward2 = ox * ox + oy * oy;
            if (outward2 <= 0) continue;
            bool actorOutside = (from.X - doorKeep.X) * ox + (from.Y - doorKeep.Y) * oy > outward2;
            bool targetOutside = (to.X - doorKeep.X) * ox + (to.Y - doorKeep.Y) * oy > outward2;
            if (actorOutside == targetOutside) continue;
            double distance = DistanceToSegment(door.X, door.Y, from.X, from.Y, to.X, to.Y, out double t);
            if (distance > AttackDoorMatchRadius) continue;
            // A defender on the battlements shoots over the gate, not through it.
            double z = from.Z + t * (to.Z - from.Z);
            if (Math.Abs(z - door.Z) > AttackWallTopTolerance) continue;
            return true;
        }
        return false;
    }

    private static GameKeepDoor[] AttackDoors(ushort regionId)
    {
        lock (AttackDoorsByRegion)
        {
            if (AttackDoorsByRegion.TryGetValue(regionId, out GameKeepDoor[] known)) return known;
            var keeps = GameServer.KeepManager?.GetKeepsOfRegion(regionId);
            if (keeps == null) return [];
            GameKeepDoor[] doors = keeps.SelectMany(keep => keep.Doors.Values).ToArray();
            if (doors.Length > 0) AttackDoorsByRegion[regionId] = doors;
            return doors;
        }
    }

    private static double DistanceToSegment(double px, double py, double ax, double ay, double bx, double by,
        out double t)
    {
        double dx = bx - ax;
        double dy = by - ay;
        double length = dx * dx + dy * dy;
        if (length <= 0)
        {
            t = 0;
            return Math.Sqrt((px - ax) * (px - ax) + (py - ay) * (py - ay));
        }
        t = Math.Clamp(((px - ax) * dx + (py - ay) * dy) / length, 0, 1);
        double x = ax + t * dx;
        double y = ay + t * dy;
        return Math.Sqrt((px - x) * (px - x) + (py - y) * (py - y));
    }

    private static AbstractGameKeep CentralKeep(ushort regionId)
    {
        lock (KeepsByRegion)
        {
            if (KeepsByRegion.TryGetValue(regionId, out AbstractGameKeep known)) return known;
            AbstractGameKeep keep = GameServer.KeepManager?.GetKeepsOfRegion(regionId)
                .FirstOrDefault(candidate => !candidate.IsPortalKeep);
            if (keep != null) KeepsByRegion[regionId] = keep;
            return keep;
        }
    }

    /// <summary>
    /// A reachable standing spot outside a closed attackable door, within the 450 units at which
    /// the battleground assault targets a door. The corridor is proved with the door-aware view,
    /// so the spot is never behind an intact enemy door.
    /// </summary>
    public static bool TryDoorApproach(GameBot bot, AbstractGameKeep keep, GameKeepDoor door, out Vector3 approach)
    {
        approach = default;
        if (!Applies(bot) || keep == null || door == null) return false;
        Zone zone = bot.CurrentZone;
        if (zone == null) return false;
        IPathfindingMgr nav = PathfindingFor(bot);
        if (!nav.IsAvailable || !nav.HasNavmesh(zone)) return false;

        Vector2 outward = new(door.X - keep.X, door.Y - keep.Y);
        if (outward.LengthSquared() < 1) return false;
        outward = Vector2.Normalize(outward);
        Vector2 side = new(-outward.Y, outward.X);
        Vector3 actor = new(bot.X, bot.Y, bot.Z);
        Vector3 doorAt = new(door.X, door.Y, door.Z);
        foreach (int distance in new[] { 180, 300, 380 })
        {
            foreach (int lateral in new[] { 0, 140, -140, 280, -280 })
            {
                Vector3 raw = new(door.X + outward.X * distance + side.X * lateral,
                                  door.Y + outward.Y * distance + side.Y * lateral,
                                  door.Z);
                Vector3? floor = nav.GetClosestPoint(zone, raw, 48, 48, 256, nav.DefaultFilters);
                if (!floor.HasValue || Vector3.Distance(floor.Value, doorAt) > 420) continue;
                if (!AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, actor, floor.Value)) continue;
                approach = floor.Value;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// A battleground-only view over the shared provider. A path node flagged BlockingDoor is
    /// accepted only when a keep door at that spot is passable for this bot: its own realm's door
    /// (the mover touches it natively), or a door that is broken or standing open. Any other
    /// BlockingDoor polygon is treated as closed and the path is rerouted; a reroute that is not
    /// complete is refused, so the bot holds instead of walking through the door.
    /// </summary>
    private sealed class DoorAwareNavigation : PathfindingMgrBase
    {
        // Wider than Pathfinder.DOOR_SEARCH_DISTANCE because door objects sit at door height
        // while the mesh node is on the threshold: a 3-D radius misses the side of the door.
        private const int DoorMatchRadius = 256;
        private static readonly Dictionary<ushort, GameKeepDoor[]> DoorsByRegion = new();

        private readonly IPathfindingMgr _nav;
        private readonly GameBot _bot;
        private readonly GameKeepDoor[] _doors;

        public DoorAwareNavigation(IPathfindingMgr nav, GameBot bot, Region region)
        {
            _nav = nav;
            _bot = bot;
            _doors = DoorsFor(region.ID);
        }

        private static GameKeepDoor[] DoorsFor(ushort regionId)
        {
            lock (DoorsByRegion)
            {
                if (DoorsByRegion.TryGetValue(regionId, out GameKeepDoor[] known))
                    return known;
                var keeps = GameServer.KeepManager?.GetKeepsOfRegion(regionId);
                if (keeps == null)
                    return [];
                GameKeepDoor[] doors = keeps.SelectMany(keep => keep.Doors.Values).ToArray();
                if (doors.Length > 0)
                    DoorsByRegion[regionId] = doors;
                return doors;
            }
        }

        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end,
            EDtPolyFlags[] filters, Span<WrappedPathfindingNode> destination)
        {
            PathfindingResult result = _nav.GetPathStraight(zone, start, end, filters, destination);
            for (int i = 0; i < Math.Min(result.NodeCount, destination.Length); i++)
            {
                WrappedPathfindingNode node = destination[i];
                if ((node.Flags & EDtPolyFlags.BlockingDoor) == 0 || Passable(node.Position)) continue;

                PathfindingResult alternative = _nav.GetPathStraight(zone, start, end,
                    _nav.BlockingDoorAvoidanceFilters, destination);
                return alternative.Status == PathfindingStatus.PathFound
                    ? alternative
                    : new(PathfindingStatus.NoPathFound, 0);
            }
            return result;
        }

        private bool Passable(Vector3 node)
        {
            GameKeepDoor nearest = null;
            float best = DoorMatchRadius * DoorMatchRadius;
            foreach (GameKeepDoor door in _doors)
            {
                float dx = door.X - node.X;
                float dy = door.Y - node.Y;
                float distance = dx * dx + dy * dy;
                if (distance > best) continue;
                best = distance;
                nearest = door;
            }
            if (nearest == null)
            {
                // A BlockingDoor polygon with no keep door at the spot is still a closed door:
                // never let a battleground bot cross it.
                return false;
            }
            // A postern reports Health 0 because it is not attackable; only an attackable door
            // at zero health is broken. A closed enemy postern stays closed.
            return DoorIsPassable(_bot.Realm, nearest.Realm, nearest.IsAttackableDoor, nearest.IsAlive,
                nearest.State == eDoorState.Open);
        }

        public override bool IsAvailable => _nav.IsAvailable;
        public override bool HasNavmesh(Zone zone) => _nav.HasNavmesh(zone);
        public override EDtPolyFlags[] DefaultFilters => _nav.DefaultFilters;
        public override EDtPolyFlags[] BlockingDoorAvoidanceFilters => _nav.BlockingDoorAvoidanceFilters;
        public override Vector3? GetClosestPoint(Zone zone, Vector3 point, float x, float y, float z, EDtPolyFlags[] filters)
            => _nav.GetClosestPoint(zone, point, x, y, z, filters);
        public override Vector3? GetClosestPoint(Zone zone, Vector3 point, EDtPolyFlags[] filters)
            => _nav.GetClosestPoint(zone, point, filters);
        public override Vector3? GetClosestPointInBounds(Zone zone, Vector3 origin, Vector3 minOffset, Vector3 maxOffset, EDtPolyFlags[] filters)
            => _nav.GetClosestPointInBounds(zone, origin, minOffset, maxOffset, filters);
        public override Vector3? GetRoofAbove(Zone zone, Vector3 position, float maxHeight, EDtPolyFlags[] filters)
            => _nav.GetRoofAbove(zone, position, maxHeight, filters);
        public override Vector3? GetMoveAlongSurface(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters)
            => _nav.GetMoveAlongSurface(zone, start, end, filters);
        public override Vector3? GetRandomPoint(Zone zone, Vector3 position, float radius, EDtPolyFlags[] filters)
            => _nav.GetRandomPoint(zone, position, radius, filters);
        public override Vector3? GetFloorBeneath(Zone zone, Vector3 position, float maxDepth, EDtPolyFlags[] filters)
            => _nav.GetFloorBeneath(zone, position, maxDepth, filters);
        public override bool TrySnapToMesh(Zone zone, ref Vector3 position, float range)
            => _nav.TrySnapToMesh(zone, ref position, range);
        public override bool HasLineOfSight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters)
            => _nav.HasLineOfSight(zone, start, end, filters);
    }
}
