using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.GS.Keeps;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-28: a battleground bot and the pets it controls must never cross a closed door
/// of another realm's keep. Owner 2026-12-03: the same rule now covers a frontier bot whose
/// objective is a keep (assault or defense), because a frontier gate side could be crossed while
/// the gate was still closed; ordinary frontier patrols and travel keep the shared routes.
/// Owner 2026-12-04: on the frontier the rule follows the keep being assaulted or defended. The
/// portal keep where the army musters and every other keep on the road keep the shared routes,
/// so only the objective keep's doors are closed for that bot.
/// </summary>
public static class AutonomousBattlegroundDoors
{
    /// <summary>True for an autonomous bot, a companion or their pets on a battleground or a frontier keep objective.
    /// Owner 2026-12-17: a companion only uses the door rule in a region that actually has keep doors (or a battleground),
    /// so ordinary PvE and city movement pays no per-step keep lookup.</summary>
    public static bool Applies(GameLiving living)
    {
        if (living == null) return false;
        if (CompanionDoorPolicy.IsCompanionActor(living))
            return BattlegroundBrackets.IsBattlegroundRegion(living.CurrentRegionID) ||
                   AttackDoors(living.CurrentRegionID).Length > 0;
        return UsesDoorAwarePaths(living.CurrentRegionID, BelongsToBattlegroundBot(living)) ||
               IsFrontierKeepObjective(living);
    }

    public static bool UsesDoorAwarePaths(ushort regionId, bool battlegroundBot) =>
        battlegroundBot && BattlegroundBrackets.IsBattlegroundRegion(regionId);

    /// <summary>
    /// Owner 2026-12-16: companions (/spawn and player-led bots) and their pets follow the closed
    /// keep-door rule too, not only autonomous world bots.
    /// </summary>
    public static bool BelongsToBattlegroundBot(GameLiving living) =>
        BelongsToAutonomousBot(living) || CompanionDoorPolicy.IsCompanionActor(living);

    /// <summary>
    /// Owner 2026-11-28: a pet follows its autonomous owner's door rule too. The pet itself is not
    /// a GameBot; its controlled brain names the bot (or a pet owned by it).
    /// </summary>
    public static bool BelongsToAutonomousBot(GameLiving living) => AutonomousBotOf(living) != null;

    private static GameBot AutonomousBotOf(GameLiving living)
    {
        if (living is GameBot { IsAutonomousWorldBot: true } bot)
            return bot;
        if (living is not GameNPC npc || npc.Brain is not IControlledBrain brain)
            return null;
        GameLiving owner = brain.GetLivingOwner();
        if (owner == null || owner == living)
            return null;
        if (owner is GameBot { IsAutonomousWorldBot: true } ownerBot)
            return ownerBot;
        return owner is GameNPC ownerNpc && ownerNpc.Brain is IControlledBrain ownerBrain &&
            ownerBrain.GetLivingOwner() is GameBot { IsAutonomousWorldBot: true } grandOwner
            ? grandOwner
            : null;
    }

    /// <summary>Owner 2026-12-03: true while the bot (or its group leader) is working on a
    /// frontier keep objective. A follower whose controller has not stored the destination yet
    /// inherits the leader's objective. Owner 2026-12-04: the objective keep must be resolved and
    /// stand in the bot's current region; the portal keep and ordinary travel do not match.</summary>
    public static bool IsFrontierKeepObjective(GameLiving living) => FrontierKeepOf(living) != null;

    /// <summary>The frontier keep the bot (or its group leader) is working on, when it is in the
    /// bot's own region. The keep itself is cached by the controller.</summary>
    private static AbstractGameKeep FrontierKeepOf(GameLiving living)
    {
        GameBot bot = AutonomousBotOf(living);
        if (bot == null || BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID))
            return null;
        AbstractGameKeep keep = FrontierKeepTargetOf(bot);
        return keep != null && keep.Region == bot.CurrentRegionID ? keep : null;
    }

    private static AbstractGameKeep FrontierKeepTargetOf(GameBot bot)
    {
        if (bot.Brain is BotBrain { AutonomousController: { } controller } &&
            controller.FrontierKeepTarget is { } own)
            return own;
        GameBot leader = bot.Group?.LivingLeader as GameBot;
        return leader != null && leader != bot &&
            leader.Brain is BotBrain { AutonomousController: { } leaderController }
            ? leaderController.FrontierKeepTarget
            : null;
    }

    /// <summary>
    /// The door rule itself: an own-realm door, an attackable door at zero health (broken) and a
    /// door standing open are passable; every other closed door, posterns included, is not.
    /// </summary>
    public static bool DoorIsPassable(eRealm botRealm, eRealm doorRealm, bool attackable, bool alive, bool open) =>
        doorRealm == botRealm || (attackable && !alive) || open;

    /// <summary>Owner 2026-12-03: the wider frontier gate match covers the side/jamb gap; a
    /// battleground keeps the original 256-unit match.</summary>
    private static int DoorMatchRadiusFor(GameLiving actor) =>
        IsFrontierKeepObjective(actor) ||
        CompanionDoorPolicy.IsCompanionActor(actor) && actor.CurrentRegion?.IsFrontier == true
            ? FrontierDoorMatchRadius : AttackDoorMatchRadius;

    /// <summary>Owner 2026-12-02: a standing closed door blocks a line of sight, whatever its
    /// realm; an open or destroyed door does not. Movement keeps <see cref="DoorIsPassable"/>.</summary>
    public static bool DoorBlocksSight(bool alive, bool open) => alive && !open;

    /// <summary>Owner 2026-12-04: the rule for a path node flagged as a door. A keep door at the
    /// node decides by <see cref="DoorIsPassable"/>. With no keep door at the node, an open ordinary
    /// map door passes (Cathal Valley's mile gates); otherwise a frontier objective only treats the
    /// polygon as closed near its own keep and every other door polygon is left to the shared route.
    /// A battleground keeps the original rule for a closed door: a flagged door with no keep door
    /// at the spot is closed.</summary>
    public static bool IsPassableDoorNode(bool frontierObjective, AbstractGameKeep targetKeep, Vector3 node,
        bool keepDoorAtNode, bool keepDoorPassable, bool openMapDoorAtNode = false)
    {
        if (keepDoorAtNode)
            return keepDoorPassable;
        if (openMapDoorAtNode)
            return true;
        return frontierObjective && (targetKeep == null || !NearKeep(targetKeep, node, DoorPathCheckRadius));
    }

    /// <summary>
    /// The pathfinding view for this actor. Outside a battleground or a frontier keep objective
    /// this is the shared provider itself, so ordinary frontier routes are unchanged. Owner
    /// 2026-12-16: a companion in a region with keep doors gets the same door-aware view, so it
    /// cannot walk through a closed enemy keep door either.
    /// </summary>
    public static IPathfindingMgr PathfindingFor(GameLiving living)
    {
        IPathfindingMgr nav = PathfindingProvider.Instance;
        if (living == null || living.CurrentRegion == null) return nav;
        if (UsesDoorAwarePaths(living.CurrentRegionID, BelongsToBattlegroundBot(living)) ||
            CompanionDoorPolicy.IsCompanionActor(living) && AttackDoors(living.CurrentRegionID).Length > 0)
        {
            // Owner 2026-12-17: a companion in a frontier region gets the frontier keep-door rules
            // (ordinary map doors away from the objective keep stay passable, wider outer-gate match,
            // 200-unit movement height tolerance), not the battleground map-door rule.
            bool companionFrontier = CompanionDoorPolicy.IsCompanionActor(living) &&
                living.CurrentRegion.IsFrontier && !BattlegroundBrackets.IsBattlegroundRegion(living.CurrentRegionID);
            return new DoorAwareNavigation(nav, living, living.CurrentRegion, null, companionFrontier);
        }
        AbstractGameKeep target = FrontierKeepOf(living);
        return target == null ? nav : new DoorAwareNavigation(nav, living, living.CurrentRegion, target);
    }

    /// <summary>
    /// A recovery teleport beside the leader is allowed only when the straight line crosses no
    /// closed keep door and no wall. A battleground keeps the region-wide rule; a frontier
    /// objective protects only its own keep, so the portal-keep muster keeps the shared recovery.
    /// </summary>
    public static bool CanTeleport(GameBot member, GameBot leader, Vector3? destination = null)
    {
        if (!Applies(member) || leader == null || member.CurrentRegionID != leader.CurrentRegionID)
            return false;
        Zone zone = member.CurrentZone;
        if (zone == null || leader.CurrentZone == null || zone.ID != leader.CurrentZone.ID) return false;
        Vector3 target = destination ?? new Vector3(leader.X, leader.Y, leader.Z);
        if (BlocksDoorLine(member, leader)) return false;
        // Owner 2026-12-04: a frontier recovery only needs the objective keep's wall ray. Far
        // from that keep the shared line is enough, so the portal-keep gate cannot hold the army.
        AbstractGameKeep keep = FrontierKeepOf(member);
        if (keep != null && !SegmentNearKeep(keep, new Vector3(member.X, member.Y, member.Z), target,
                DoorPathCheckRadius))
            return true;
        return PathfindingProvider.Instance.HasLineOfSight(zone,
            new Vector3(member.X, member.Y, member.Z),
            target,
            PathfindingProvider.Instance.BlockingDoorAvoidanceFilters);
    }

    /// <summary>
    /// Owner 2026-11-28: an attack or a harmful cast across a closed keep door or a keep wall is
    /// refused. The shared line-of-sight ray with the blocking-door filter is used without the
    /// 150-unit grazing tolerance: inside a keep the wall is the point. This strict wall ray
    /// covers a battleground and a frontier keep objective; the general closed-door rule for bots,
    /// pets and mobs in every region is <see cref="ClosedDoorBlocks"/>.
    /// </summary>
    public const int AttackSightEyeHeight = 48;
    public const long AttackSightCacheMilliseconds = 500;
    private const int AttackDoorMatchRadius = 256;
    // Owner 2026-12-03: a frontier gate is wider than the battleground door match. The side or
    // hinge gap the owner saw could be crossed at about 350 units from the door centre; cover the
    // whole opening so a closed gate cannot be bypassed at its edge.
    private const int FrontierDoorMatchRadius = 640;
    private const int AttackWallTopTolerance = 400;
    private const int FrontierMoveDoorHeightTolerance = 200;

    /// <summary>
    /// Owner 2026-12-08: how far above or below a closed door a line may pass and still count as crossing it. The 400 units
    /// are for sight: a defender on the battlements shoots over the gate. A walking route crosses a door at its own floor:
    /// at Dun Lamfhota the closed upper door 9, 368 above the gatehouse passage, refused every path from the broken main
    /// gate to the courtyard and no ram reached the inner doors. Over the 33 frontier keeps' installed navmeshes
    /// (UT_KeepDoorHeightProbe) real crossings stay within 67 units and the upper-floor ones start at 365; a frontier move
    /// uses 200. Sight, attacks and battlegrounds keep 400 (their door data has doors 230-384 above the mesh floor).
    /// </summary>
    public static int DoorHeightTolerance(bool forSight, bool frontier) =>
        !forSight && frontier ? FrontierMoveDoorHeightTolerance : AttackWallTopTolerance;
    private const int DoorPathCheckRadius = 3_500;

    /// <summary>
    /// Owner 2026-12-05: the wide frontier match belongs to the outer main gate (door number 1),
    /// not to the inner keep door. Caer Benowyc's courtyard ramp legally passes about 220 units
    /// from the closed second door; the 640 match read that ramp as a through-door crossing and
    /// left every ram spot for the second door "unconnected". Inner doors keep the old 128-unit
    /// door-polygon match. Battlegrounds keep their 256-unit rule.
    /// </summary>
    public static int DoorMatchRadius(int configuredRadius, int doorNumber) =>
        configuredRadius == FrontierDoorMatchRadius && doorNumber != 1
            ? Pathfinder.DOOR_SEARCH_DISTANCE
            : configuredRadius;
    private sealed class SightEntry { public int TargetId; public long Tick; public bool Blocked; }
    private static readonly ConditionalWeakTable<GameLiving, SightEntry> SightCache = new();
    private static readonly Dictionary<ushort, AbstractGameKeep> KeepsByRegion = new();
    private static readonly Dictionary<ushort, GameKeepDoor[]> AttackDoorsByRegion = new();
    private static readonly Dictionary<ushort, AbstractGameKeep[]> AllKeepsByRegion = new();
    private static readonly Dictionary<int, GameKeepDoor[]> KeepDoorsByKeep = new();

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
        var scope = DoorScope(bot);
        AbstractGameKeep keep = scope.Keep;
        // A standing closed gate or postern blocks even when the mesh still flags its polygon as an
        // openable door. The sight policy, not the polygon flag, decides this line.
        bool blocked = keep != null && DoorLineBlocks(bot, keep, from, to, forSight: true,
            matchRadius: scope.MatchRadius, doors: scope.Doors);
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
    /// already casts its own line-of-sight ray. Sight-strict: a closed own door blocks too.</summary>
    public static bool BlocksDoorLine(GameLiving actor, GameLiving target)
    {
        if (!Applies(actor) || target == null || actor.CurrentRegionID != target.CurrentRegionID ||
            target is GameKeepDoor || actor.CurrentZone == null ||
            target.CurrentZone != actor.CurrentZone) return false;
        var scope = DoorScope(actor);
        return scope.Keep != null && DoorLineBlocks(actor, scope.Keep,
            new Vector3(actor.X, actor.Y, actor.Z), new Vector3(target.X, target.Y, target.Z),
            forSight: true, matchRadius: scope.MatchRadius, doors: scope.Doors);
    }

    /// <summary>Owner 2026-12-17: recall, relocation and pet teleport may not cross a closed keep door
    /// that is not passable for the actor's realm (<see cref="DoorIsPassable"/>), in either direction.
    /// Own-realm, open and broken doors stay passable, matching ordinary movement.</summary>
    public static bool BlocksTeleportDoorLine(GameLiving actor, GameLiving target)
    {
        if (!Applies(actor) || target == null || actor.CurrentRegionID != target.CurrentRegionID ||
            target is GameKeepDoor || actor.CurrentZone == null ||
            target.CurrentZone != actor.CurrentZone) return false;
        var scope = DoorScope(actor);
        return scope.Keep != null && DoorLineBlocks(actor, scope.Keep,
            new Vector3(actor.X, actor.Y, actor.Z), new Vector3(target.X, target.Y, target.Z),
            forSight: false, matchRadius: scope.MatchRadius, doors: scope.Doors, bothDirections: true);
    }

    /// <summary>Owner 2026-12-02: the closed-door part of the line for bots, pets and mobs. They
    /// have no client line-of-sight check; a player keeps the client's check. A closed door blocks
    /// whatever its realm; an open or destroyed door passes.</summary>
    public static bool ClosedDoorBlocks(GameLiving actor, GameLiving target)
    {
        if (actor == null || target == null || actor.CurrentRegionID != target.CurrentRegionID ||
            actor.CurrentZone == null || target.CurrentZone != actor.CurrentZone) return false;
        AbstractGameKeep keep = (target as GameKeepGuard)?.Component?.Keep;
        keep ??= CentralKeep(actor.CurrentRegionID);
        return keep != null && DoorLineBlocks(actor, keep,
            new Vector3(actor.X, actor.Y, actor.Z), new Vector3(target.X, target.Y, target.Z),
            forSight: true, matchRadius: DoorMatchRadiusFor(actor));
    }

    /// <summary>
    /// Owner 2026-12-03: a direct walk, a follow or a path leg that crosses a closed keep door line
    /// inward is refused (<see cref="BlocksCrossing"/>).
    /// This catches an entry past the frontier gate side/jamb, where the navmesh path can miss the
    /// door polygon. Since 2026-12-06 it is judged inward only: where the path misses the polygon, a
    /// bot really inside the keep is not stopped by this line on its way out past a closed gate (the
    /// plane cannot tell the inside of the keep from the ground beside a protruding gatehouse).
    /// The destination itself is allowed when the door is friendly, open, or broken. Owner
    /// 2026-12-04: on the frontier only the objective keep's doors are checked.
    /// </summary>
    public static bool BlocksKeepDoorMove(GameLiving actor, Vector3 destination)
    {
        if (actor == null || !Applies(actor) || actor.CurrentRegionID == 0)
            return false;
        var scope = DoorScope(actor);
        if (scope.Keep == null)
            return false;
        return DoorLineBlocks(actor, scope.Keep, new Vector3(actor.X, actor.Y, actor.Z), destination,
            forSight: false, matchRadius: scope.MatchRadius, doors: scope.Doors);
    }

    /// <summary>
    /// Owner 2026-11-28: the keep's raised gate floor is not always in the navmesh; bots stand
    /// at the terrain Z under the pavement. Lift an idle bot inside a passable door to the door's
    /// floor. The path nodes at the same door are corrected by <see cref="DoorAwareNavigation"/>.
    /// </summary>
    public static bool TryCorrectDoorFloor(GameBot bot)
    {
        if (!Applies(bot) || bot == null || bot.IsMoving) return false;
        // Do not teleport a bot that is casting, swinging, fighting or mezzed/stunned; the snap
        // waits until it is free instead of interrupting the action.
        if (bot.IsCasting || bot.IsAttacking || bot.InCombat || bot.IsCrowdControlled) return false;
        GameKeepDoor door = NearestPassableDoor(bot, new Vector3(bot.X, bot.Y, bot.Z), out bool inside);
        if (door == null || !inside) return false;
        int difference = door.Z - bot.Z;
        if (difference <= 16 || difference > 200) return false;
        return bot.MoveInRegion(bot.CurrentRegionID, bot.X, bot.Y, door.Z, bot.Heading, true);
    }

    private static GameKeepDoor NearestPassableDoor(GameLiving actor, Vector3 point, out bool inside,
        int matchRadiusOverride = 0)
    {
        inside = false;
        GameKeepDoor[] doors;
        AbstractGameKeep target = FrontierKeepOf(actor);
        if (target != null)
        {
            if (!NearKeep(target, point, DoorPathCheckRadius)) return null;
            doors = KeepDoors(target);
        }
        else
        {
            if (!NearAnyKeep(actor.CurrentRegionID, point, DoorPathCheckRadius)) return null;
            doors = AttackDoors(actor.CurrentRegionID);
        }
        GameKeepDoor nearest = null;
        int matchRadius = matchRadiusOverride > 0 ? matchRadiusOverride
            : target != null ? FrontierDoorMatchRadius : AttackDoorMatchRadius;
        float best = float.MaxValue;
        foreach (GameKeepDoor door in doors)
        {
            if (door == null || !DoorIsPassable(actor.Realm, door.Realm, door.IsAttackableDoor, door.IsAlive,
                    door.State == eDoorState.Open))
                continue;
            float dx = door.X - point.X;
            float dy = door.Y - point.Y;
            float distance = dx * dx + dy * dy;
            int radius = DoorMatchRadius(matchRadius, door.DoorId % 100);
            if (distance > radius * radius || distance >= best) continue;
            best = distance;
            nearest = door;
        }
        if (nearest == null) return null;
        AbstractGameKeep keep = nearest.Component?.Keep;
        if (keep != null)
        {
            double ox = nearest.X - keep.X;
            double oy = nearest.Y - keep.Y;
            double outward2 = ox * ox + oy * oy;
            inside = outward2 > 0 &&
                (point.X - keep.X) * ox + (point.Y - keep.Y) * oy <= outward2;
        }
        return nearest;
    }

    /// <summary>
    /// Owner 2026-12-05: the outward normal of a door's plane. The outer gate (door number 1) keeps
    /// the keep-centre direction. Every other door uses its own Heading, which is the door's facing:
    /// a tower-to-wall door sits on the side of the tower, so the keep-centre direction lay almost
    /// along the door and read the tower's spiral stairs as through-door crossings (Caer Sursbrooke
    /// 14078603, Dun nGed 212006304/306: the lord was unreachable until those doors fell). The
    /// sign still points away from the keep centre, so "outside" means what it meant before.
    /// A heading almost square to the keep-centre line (no usable facing) keeps the old normal.
    /// </summary>
    public static bool TryDoorOutwardNormal(int doorNumber, ushort heading, double doorX, double doorY,
        double keepX, double keepY, out double normalX, out double normalY)
    {
        normalX = doorX - keepX;
        normalY = doorY - keepY;
        double length = Math.Sqrt(normalX * normalX + normalY * normalY);
        if (length <= 0) return false;
        normalX /= length;
        normalY /= length;
        if (doorNumber == 1) return true;
        double angle = heading * Point2D.HEADING_TO_RADIAN;
        double facingX = -Math.Sin(angle);
        double facingY = Math.Cos(angle);
        double dot = facingX * normalX + facingY * normalY;
        if (Math.Abs(dot) < 0.05) return true;
        normalX = dot > 0 ? facingX : -facingX;
        normalY = dot > 0 ? facingY : -facingY;
        return true;
    }

    /// <summary>True on the outer side of a door plane; the plane itself counts as outside.</summary>
    public static bool IsOutsideDoorPlane(double x, double y, double doorX, double doorY,
        double normalX, double normalY) =>
        (x - doorX) * normalX + (y - doorY) * normalY >= 0;

    /// <summary>
    /// Owner 2026-12-06: which crossings of a closed door's plane count. Sight is blocked both ways. A move
    /// is blocked only from the outer side to the inner side: the jamb bypass of a gate under a ram
    /// (2026-12-03). The plane runs through the gate, so beside a protruding gatehouse the ground outside
    /// the walls lies on its inner side: at Caer Boldiam (outer gate 14078501) about ten Midgard attackers
    /// walking from the flanks to the siege spots in front of the gate were stopped for minutes 700-1800
    /// units short, on legs passing 380-530 units beside the gate, with a valid route (RVR_KEEP_TRAVEL_STALL,
    /// siege jobs released for "no progress toward an engine"). A bot really inside that walks out past a
    /// closed gate is not stopped by this line; a door polygon on its path still is.
    /// </summary>
    public static bool BlocksCrossing(bool actorOutside, bool targetOutside, bool forSight) =>
        forSight ? actorOutside != targetOutside : actorOutside && !targetOutside;

    private static bool DoorLineBlocks(GameLiving actor, AbstractGameKeep keep, Vector3 from, Vector3 to,
        bool forSight = false, int matchRadius = AttackDoorMatchRadius, GameKeepDoor[] doors = null,
        bool bothDirections = false)
    {
        foreach (GameKeepDoor door in doors ?? AttackDoors(actor.CurrentRegionID))
        {
            if (door == null)
                continue;
            bool passable = forSight
                ? !DoorBlocksSight(door.IsAlive, door.State == eDoorState.Open)
                : DoorIsPassable(actor.Realm, door.Realm, door.IsAttackableDoor, door.IsAlive,
                    door.State == eDoorState.Open);
            if (passable)
                continue;
            // Only a line that crosses this door's wall line is a through-door attack; two bots on
            // the same side of a closed gate fight outside (or inside), not through it. A move is
            // judged in one direction only (BlocksCrossing).
            AbstractGameKeep doorKeep = door.Component?.Keep ?? keep;
            if (!TryDoorOutwardNormal(door.DoorId % 100, door.Heading, door.X, door.Y, doorKeep.X, doorKeep.Y,
                    out double ox, out double oy))
                continue;
            // The door plane itself counts as outside, so a bot may still walk up to the
            // outside face of a closed gate to attack it; only a destination beyond the
            // plane is a through-door move.
            bool actorOutside = IsOutsideDoorPlane(from.X, from.Y, door.X, door.Y, ox, oy);
            bool targetOutside = IsOutsideDoorPlane(to.X, to.Y, door.X, door.Y, ox, oy);
            if (!(bothDirections ? actorOutside != targetOutside
                    : BlocksCrossing(actorOutside, targetOutside, forSight))) continue;
            double distance = DistanceToSegment(door.X, door.Y, from.X, from.Y, to.X, to.Y, out double t);
            int radius = DoorMatchRadius(matchRadius, door.DoorId % 100);
            if (distance > radius) continue;
            // A defender on the battlements shoots over the gate, not through it.
            double z = from.Z + t * (to.Z - from.Z);
            if (Math.Abs(z - door.Z) > DoorHeightTolerance(forSight, matchRadius == FrontierDoorMatchRadius)) continue;
            return true;
        }
        return false;
    }

    /// <summary>Owner 2026-12-04: a frontier objective closes only its own keep's doors with the
    /// wider match; a battleground keeps the central keep, the region-wide set and the 256 match.</summary>
    private static (AbstractGameKeep Keep, GameKeepDoor[] Doors, int MatchRadius) DoorScope(GameLiving actor)
    {
        AbstractGameKeep target = FrontierKeepOf(actor);
        if (target != null)
            return (target, KeepDoors(target), FrontierDoorMatchRadius);
        AbstractGameKeep keep = CentralKeep(actor.CurrentRegionID);
        if (keep == null)
            return (null, [], AttackDoorMatchRadius);
        bool frontierCompanion = CompanionDoorPolicy.IsCompanionActor(actor) &&
            actor.CurrentRegion?.IsFrontier == true;
        return (keep, AttackDoors(actor.CurrentRegionID),
            frontierCompanion ? FrontierDoorMatchRadius : AttackDoorMatchRadius);
    }

    private static GameKeepDoor[] KeepDoors(AbstractGameKeep keep)
    {
        if (keep == null) return [];
        lock (KeepDoorsByKeep)
        {
            if (KeepDoorsByKeep.TryGetValue(keep.KeepID, out GameKeepDoor[] known))
                return known;
            GameKeepDoor[] doors = keep.Doors?.Values.ToArray() ?? [];
            if (doors.Length > 0) KeepDoorsByKeep[keep.KeepID] = doors;
            return doors;
        }
    }

    private static bool NearKeep(AbstractGameKeep keep, Vector3 point, int radius)
    {
        if (keep == null) return false;
        float dx = keep.X - point.X;
        float dy = keep.Y - point.Y;
        return dx * dx + dy * dy <= radius * radius;
    }

    private static bool SegmentNearKeep(AbstractGameKeep keep, Vector3 from, Vector3 to, int radius) =>
        keep != null &&
        DistanceToSegment(keep.X, keep.Y, from.X, from.Y, to.X, to.Y, out _) <= radius;

    private static GameKeepDoor[] AttackDoors(ushort regionId)
    {
        lock (AttackDoorsByRegion)
        {
            if (AttackDoorsByRegion.TryGetValue(regionId, out GameKeepDoor[] known)) return known;
            var manager = GameServer.KeepManager;
            var keeps = manager?.GetKeepsOfRegion(regionId);
            if (keeps == null) return [];
            GameKeepDoor[] doors = keeps.SelectMany(keep => keep.Doors.Values).ToArray();
            // Owner 2026-12-17: cache empty regions too once the keeps are loaded (a PvE region
            // has no keep doors; without this every companion walk step scanned all keeps).
            if (doors.Length > 0 || (manager?.Keeps.Count ?? 0) > 0) AttackDoorsByRegion[regionId] = doors;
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
        if (AttackDoors(regionId).Length == 0) return null;
        lock (KeepsByRegion)
        {
            if (KeepsByRegion.TryGetValue(regionId, out AbstractGameKeep known)) return known;
            AbstractGameKeep keep = GameServer.KeepManager?.GetKeepsOfRegion(regionId)
                .FirstOrDefault(candidate => !candidate.IsPortalKeep);
            if (keep != null) KeepsByRegion[regionId] = keep;
            return keep;
        }
    }

    private static AbstractGameKeep[] AllKeeps(ushort regionId)
    {
        lock (AllKeepsByRegion)
        {
            if (AllKeepsByRegion.TryGetValue(regionId, out AbstractGameKeep[] known)) return known;
            var keeps = GameServer.KeepManager?.GetKeepsOfRegion(regionId);
            if (keeps == null) return [];
            AbstractGameKeep[] array = keeps.ToArray();
            if (array.Length > 0) AllKeepsByRegion[regionId] = array;
            return array;
        }
    }

    private static bool NearAnyKeep(ushort regionId, Vector3 point, int radius)
    {
        int radiusSquared = radius * radius;
        foreach (AbstractGameKeep keep in AllKeeps(regionId))
        {
            float dx = keep.X - point.X;
            float dy = keep.Y - point.Y;
            if (dx * dx + dy * dy <= radiusSquared) return true;
        }
        return false;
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

        // Owner 2026-12-17: one battleground assault made 579 slow AI turns in an hour, every stormer
        // repeating this 15-spot search (about 13 corridor checks, 110 ms) every 10 s. Bots of one realm
        // standing in the same cell, on the same side of the walls, share the answer for 60 s.
        long now = GameLoop.GameLoopTime;
        var key = DoorApproachKey.For(door.DoorId, bot.Realm, CompanionKeepChase.IsInside(keep, bot),
            new Vector3(bot.X, bot.Y, bot.Z), door.IsAlive, door.State == eDoorState.Open);
        if (TryRecallDoorApproach(key, now, out bool found, out Vector3 shared))
        {
            if (!found) return false;
            // A shared spot is still proved from this bot before it is used.
            if (AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, new Vector3(bot.X, bot.Y, bot.Z), shared))
            {
                approach = shared;
                return true;
            }
        }
        bool foundNow = SearchDoorApproach(bot, keep, door, zone, nav, out approach);
        RememberDoorApproach(key, foundNow, approach, now);
        return foundNow;
    }

    /// <summary>Owner 2026-12-17: how long a door approach answer is shared.</summary>
    public const int DoorApproachMemoryMilliseconds = 60_000;

    /// <summary>Owner 2026-12-17: bots in the same square of this size share a door approach answer.</summary>
    public const int DoorApproachCellSize = 256;

    private const int DoorApproachMemoryPurgeCount = 4096;

    /// <summary>
    /// Owner 2026-12-17: what a shared door approach answer depends on: the door and its state (intact,
    /// open), the bot's realm, whether the bot stands inside the walls and the 256-unit cell it stands in.
    /// </summary>
    public readonly record struct DoorApproachKey(int DoorId, eRealm Realm, bool Inside, int CellX, int CellY,
        bool DoorAlive, bool DoorOpen)
    {
        public static DoorApproachKey For(int doorId, eRealm realm, bool inside, Vector3 position, bool doorAlive,
            bool doorOpen) =>
            new(doorId, realm, inside, (int)MathF.Floor(position.X / DoorApproachCellSize),
                (int)MathF.Floor(position.Y / DoorApproachCellSize), doorAlive, doorOpen);
    }

    private readonly record struct DoorApproachAnswer(bool Found, Vector3 Spot, long ExpiresAt);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<DoorApproachKey, DoorApproachAnswer>
        DoorApproachMemory = new();

    /// <summary>True when an answer for this key is still fresh; <paramref name="found"/> tells whether it was a spot.</summary>
    public static bool TryRecallDoorApproach(DoorApproachKey key, long now, out bool found, out Vector3 spot)
    {
        found = false;
        spot = default;
        if (!DoorApproachMemory.TryGetValue(key, out DoorApproachAnswer answer)) return false;
        if (now >= answer.ExpiresAt)
        {
            DoorApproachMemory.TryRemove(key, out _);
            return false;
        }
        found = answer.Found;
        spot = answer.Spot;
        return true;
    }

    public static void RememberDoorApproach(DoorApproachKey key, bool found, Vector3 spot, long now)
    {
        if (DoorApproachMemory.Count >= DoorApproachMemoryPurgeCount)
        {
            foreach (var entry in DoorApproachMemory)
                if (now >= entry.Value.ExpiresAt) DoorApproachMemory.TryRemove(entry.Key, out _);
        }
        DoorApproachMemory[key] = new DoorApproachAnswer(found, found ? spot : default, now + DoorApproachMemoryMilliseconds);
    }

    /// <summary>Tests only.</summary>
    public static void ForgetDoorApproaches() => DoorApproachMemory.Clear();

    private static bool SearchDoorApproach(GameBot bot, AbstractGameKeep keep, GameKeepDoor door, Zone zone,
        IPathfindingMgr nav, out Vector3 approach)
    {
        approach = default;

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
    /// A door-aware view over the shared provider for a battleground bot or a frontier keep
    /// objective. A path node flagged Door or BlockingDoor is accepted only when a keep door at
    /// that spot is passable for this bot: its own realm's door (the mover touches it natively),
    /// or a door that is broken or standing open. Any other door polygon is treated as closed and
    /// the path is rerouted; a reroute that is not complete is refused, so the bot holds instead
    /// of walking through the door. The wider frontier match also catches a route that runs under
    /// the raised gate slab or through the side/jamb without touching the door polygon. Owner
    /// 2026-12-04: on the frontier only the objective keep's doors are in this set; a generic
    /// portal-keep gate or another keep's door keeps the shared route.
    /// </summary>
    private sealed class DoorAwareNavigation : PathfindingMgrBase
    {
        private static readonly Dictionary<ushort, GameKeepDoor[]> DoorsByRegion = new();
        private static readonly EDtPolyFlags[] DoorAvoidanceFilters =
            [EDtPolyFlags.All ^ EDtPolyFlags.Disabled, EDtPolyFlags.Door | EDtPolyFlags.BlockingDoor];

        private readonly IPathfindingMgr _nav;
        private readonly GameLiving _mover;
        private readonly AbstractGameKeep _keep;
        private readonly GameKeepDoor[] _doors;
        private readonly int _doorMatchRadius;
        private readonly bool _frontier;

        public DoorAwareNavigation(IPathfindingMgr nav, GameLiving mover, Region region, AbstractGameKeep target,
            bool companionFrontier = false)
        {
            _nav = nav;
            _mover = mover;
            _frontier = target != null || companionFrontier;
            _keep = target ?? CentralKeep(region.ID);
            _doors = target != null ? KeepDoors(target) : DoorsFor(region.ID);
            _doorMatchRadius = _frontier ? FrontierDoorMatchRadius : AttackDoorMatchRadius;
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
            // The gate slab is raised: a path can run on the lower navmesh under a closed gate
            // without ever touching the door polygon/node. Reject the segment itself.
            if (PathCrossesClosedDoor(result, destination))
            {
                result = _nav.GetPathStraight(zone, start, end, DoorAvoidanceFilters, destination);
                if (result.Status != PathfindingStatus.PathFound ||
                    PathCrossesClosedDoor(result, destination))
                    return new(PathfindingStatus.NoPathFound, 0);
            }
            for (int i = 0; i < Math.Min(result.NodeCount, destination.Length); i++)
            {
                WrappedPathfindingNode node = destination[i];
                // The raised gate floor is often absent from the navmesh: lift the node to the
                // door's own floor when the node lies inside a passable door.
                GameKeepDoor floorDoor = NearestPassableDoor(_mover, node.Position, out bool insideDoor, _doorMatchRadius);
                if (floorDoor != null && insideDoor)
                {
                    int difference = floorDoor.Z - (int)node.Position.Z;
                    if (difference > 16 && difference <= 200)
                        destination[i] = new WrappedPathfindingNode(
                            new Vector3(node.Position.X, node.Position.Y, floorDoor.Z), node.Flags);
                }
                // A closed main gate can be flagged Door (openable by interaction) rather than
                // BlockingDoor. The keep itself decides passability, not that mesh flag.
                if ((node.Flags & (EDtPolyFlags.Door | EDtPolyFlags.BlockingDoor)) == 0 ||
                    Passable(node.Position)) continue;

                PathfindingResult alternative = _nav.GetPathStraight(zone, start, end,
                    DoorAvoidanceFilters, destination);
                if (alternative.Status != PathfindingStatus.PathFound ||
                    PathCrossesClosedDoor(alternative, destination))
                    return new(PathfindingStatus.NoPathFound, 0);
                return alternative;
            }
            return result;
        }

        private bool PathCrossesClosedDoor(PathfindingResult result, Span<WrappedPathfindingNode> nodes)
        {
            if (_keep == null) return false;
            int count = Math.Min(result.NodeCount, nodes.Length);
            if (_frontier)
            {
                // Owner 2026-12-04: only the objective keep's doors decide this path. A generic
                // portal-keep gate on the way is part of the shared route, not a closed enemy keep.
                for (int i = 1; i < count; i++)
                {
                    if (DoorLineBlocks(_mover, _keep, nodes[i - 1].Position, nodes[i].Position,
                            matchRadius: _doorMatchRadius, doors: _doors))
                        return true;
                }
                return false;
            }
            bool nearKeep = false;
            for (int i = 0; i < count; i++)
            {
                if (NearAnyKeep(_mover.CurrentRegionID, nodes[i].Position, DoorPathCheckRadius))
                {
                    nearKeep = true;
                    break;
                }
            }
            if (!nearKeep) return false;
            for (int i = 1; i < count; i++)
            {
                if (DoorLineBlocks(_mover, _keep, nodes[i - 1].Position, nodes[i].Position,
                        matchRadius: _doorMatchRadius, doors: _doors))
                    return true;
            }
            return false;
        }

        private bool Passable(Vector3 node)
        {
            GameKeepDoor nearest = null;
            float best = float.MaxValue;
            foreach (GameKeepDoor door in _doors)
            {
                float dx = door.X - node.X;
                float dy = door.Y - node.Y;
                float distance = dx * dx + dy * dy;
                int radius = DoorMatchRadius(_doorMatchRadius, door.DoorId % 100);
                if (distance > radius * radius || distance >= best) continue;
                best = distance;
                nearest = door;
            }
            if (nearest == null)
            {
                bool openMapDoor = !_frontier &&
                    DoorMgr.NearestMapDoorIsOpen(_mover.CurrentRegionID, node, _doorMatchRadius);
                return IsPassableDoorNode(_frontier, _keep, node, keepDoorAtNode: false,
                    keepDoorPassable: false, openMapDoorAtNode: openMapDoor);
            }
            // A postern reports Health 0 because it is not attackable; only an attackable door
            // at zero health is broken. A closed enemy postern stays closed.
            return IsPassableDoorNode(_frontier, _keep, node, keepDoorAtNode: true,
                keepDoorPassable: DoorIsPassable(_mover.Realm, nearest.Realm, nearest.IsAttackableDoor,
                    nearest.IsAlive, nearest.State == eDoorState.Open));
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
