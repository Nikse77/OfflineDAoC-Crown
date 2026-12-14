using System.Numerics;
using System.Runtime.CompilerServices;

namespace DOL.GS;

/// <summary>
/// Owner 2026-12-02: a bot, pet or mob may not cast or shoot at any target without a clear
/// line: a closed keep door or a wall blocks it. Players keep their client's line-of-sight
/// check, which already refuses a shot through a wall; this helper is for the actors that
/// have no client of their own.
/// </summary>
public static class CombatLineOfSight
{
    /// <summary>Closer than this the target counts as in view whatever the ray says (a ray may graze the mesh edge).</summary>
    public const int AlwaysInViewDistance = 150;
    public const long CacheMilliseconds = 750;
    /// <summary>The ray runs this high above both feet (also the boss-fight places, owner 2026-12-14).</summary>
    public const int EyeHeight = 48;

    private sealed class Entry { public int TargetId; public long Tick; public bool Blocked; }
    private static readonly ConditionalWeakTable<GameLiving, Entry> Cache = new();

    public static bool Blocks(GameLiving caster, GameObject target)
    {
        if (caster == null || target is not GameLiving living || living == caster)
            return false;

        // A closed door is a wall even where the navmesh still marks its polygon as an openable door.
        if (AutonomousBattlegroundDoors.ClosedDoorBlocks(caster, living))
            return true;

        // A battleground bot also gets the strict door-aware wall ray used by the assault.
        if (caster is GameBot bot && AutonomousBattlegroundDoors.Applies(bot) &&
            AutonomousBattlegroundDoors.BlocksAttack(bot, living))
            return true;

        if (caster.CurrentZone == null || caster.CurrentZone != living.CurrentZone ||
            caster.GetDistanceTo(living) <= AlwaysInViewDistance)
            return false;

        long now = GameLoop.GameLoopTime;
        Entry entry = Cache.GetOrCreateValue(caster);
        if (entry.TargetId == living.ObjectID && now - entry.Tick < CacheMilliseconds)
            return entry.Blocked;

        bool blocked = false;
        var nav = PathfindingProvider.Instance;
        if (nav.IsAvailable && nav.HasNavmesh(caster.CurrentZone))
            blocked = !nav.HasLineOfSight(caster.CurrentZone,
                new Vector3(caster.X, caster.Y, caster.Z + EyeHeight),
                new Vector3(living.X, living.Y, living.Z + EyeHeight), nav.DefaultFilters);

        entry.TargetId = living.ObjectID;
        entry.Tick = now;
        entry.Blocked = blocked;
        return blocked;
    }
}
