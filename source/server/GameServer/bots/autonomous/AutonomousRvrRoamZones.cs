using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS;

/// <summary>
/// Owner 2026-10-31: when the level-50 RvR bots have no siege, defense or relic to go to, the random zone they patrol or hunt
/// in is one of the three zones of the old frontiers that hold the portal keeps: Hadrian's Wall (region 1, zone 15), Odin's
/// Gate (region 100, zone 115) and Emain Macha (region 200, zone 214). The zones are read from the portal keeps themselves,
/// so a different map follows its own keeps. Owner 2026-11-08: from here a patrol takes one zone of the twelve frontier zones (three groups of a realm at most in each, see PatrolZoneFor; a bot on its own does not count as a group, owner 2026-11-25); hunting an enemy force is gone. With no keep data (unit tests, a map without portal keeps) nothing is restricted.
/// </summary>
public static class AutonomousRvrRoamZones
{
    private static readonly ConcurrentDictionary<ushort, HashSet<ushort>> Cache = new();

    /// <summary>True when a patrol may take place at this point (or when no portal keep zone is known for the region).</summary>
    public static bool IsRoamPoint(ushort regionId, int x, int y)
    {
        HashSet<ushort> zones = ZonesOf(regionId);
        if (zones == null)
            return true;
        Zone zone = WorldMgr.GetRegion(regionId)?.GetZone(x, y);
        return zone != null && zones.Contains(zone.ID);
    }

    // Owner 2026-10-31, step 3 of the RvR plan: the patrol zone of each force, spread equally over the three zones per realm.
    // The zones are taken in this order: Emain Macha (region 200) first, Odin's Gate (100) second, Hadrian's Wall (1) third.
    public static readonly ushort[] PatrolOrder = [200, 100, 1];

    /// <summary>A patrol zone: the zone id inside its region.</summary>
    public readonly record struct PatrolZone(ushort Region, ushort Zone);

    /// <summary>
    /// Owner 2026-11-08: at most this many patrol groups of one realm in one zone. The zones fill in three tiers: the three
    /// portal-keep zones first (shared equally, Emain, Odin, Hadrian), then the zone that borders each of them, then the other
    /// frontier zones at random. A group that finds every zone full has no patrol: it stays free for sieges, defenses and the
    /// other RvR work (later it will do PvE).
    /// </summary>
    public const int MaximumForcesPerZone = 3;

    /// <summary>The twelve frontier zones, in filling order.</summary>
    public static IEnumerable<PatrolZone> AllZones => PortalZones.Concat(BorderingZones).Concat(OtherZones);

    /// <summary>Tier 1: the zones of the three portal keeps.</summary>
    public static readonly PatrolZone[] PortalZones = [new(200, 214), new(100, 115), new(1, 15)];

    /// <summary>Tier 2: the one zone that borders each portal zone (Breifine, Jamtland Mountains, Pennine Mountains; read from the zone rectangles of the database 2026-11-08).</summary>
    public static readonly PatrolZone[] BorderingZones = [new(200, 212), new(100, 113), new(1, 14)];

    /// <summary>Tier 3: the rest of the frontier zones (the ones AutonomousWorldBotController.IsFrontierZone lists, where the patrol points are).</summary>
    public static readonly PatrolZone[] OtherZones =
        [new(200, 210), new(200, 211), new(100, 111), new(100, 112), new(1, 11), new(1, 12)];

    // A safety net only: a force keeps its zone until its group ends (Release), but a bot on its own never ends one, and an
    // entry nobody has asked for in four hours (longer than any tenure) belongs to a force that is gone.
    private const long AssignmentMemoryMilliseconds = 4 * 60 * 60_000;
    private sealed record Patrol(eRealm Realm, PatrolZone Zone, long SeenTick, bool Solo);
    private static readonly ConcurrentDictionary<string, Patrol> Patrols = new();

    /// <summary>
    /// A bot on its own (the force id the controller gives it is <c>rvr-&lt;database id&gt;</c>; the objective ids <c>rvr-keep-</c>,
    /// <c>rvr-roam-</c> and the like are not force ids, and a group's id starts with its realm). Owner 2026-11-25: such a bot is not a
    /// force, so it does not take one of the <see cref="MaximumForcesPerZone"/> places of a zone.
    /// </summary>
    public static bool IsSolo(string forceId) =>
        forceId != null && forceId.Length > 4 && forceId.StartsWith("rvr-", StringComparison.Ordinal) && char.IsDigit(forceId[4]);

    /// <summary>
    /// The zone a force patrols, or null when every zone already holds <see cref="MaximumForcesPerZone"/> groups of its realm. A
    /// force chooses once and stays there, through any siege, defense or relic it is called to, until its group ends
    /// (<see cref="Release"/>). A force without a zone asks again at its next review.
    /// A bot on its own (<see cref="IsSolo"/>) is not counted against that limit and is never refused: it takes the zone with the
    /// fewest bots on their own of its realm (<see cref="ChooseSoloZone"/>), whatever the groups hold.
    /// </summary>
    public static PatrolZone? PatrolZoneFor(string forceId, eRealm realm, long nowTick)
    {
        foreach (var old in Patrols.Where(entry => nowTick - entry.Value.SeenTick > AssignmentMemoryMilliseconds).ToArray())
            Patrols.TryRemove(old.Key, out _);
        if (Patrols.TryGetValue(forceId, out Patrol known))
        {
            Patrols[forceId] = known with { SeenTick = nowTick };
            return known.Zone;
        }
        bool solo = IsSolo(forceId);
        // Groups count only against groups and bots on their own only against each other: the two kinds do not share places.
        var counts = new Dictionary<PatrolZone, int>();
        foreach (Patrol patrol in Patrols.Values.Where(patrol => patrol.Realm == realm && patrol.Solo == solo))
            counts[patrol.Zone] = counts.GetValueOrDefault(patrol.Zone) + 1;
        PatrolZone? chosen = solo ? ChooseSoloZone(counts, Random.Shared) : ChooseZone(counts, Random.Shared);
        if (chosen.HasValue)
            Patrols[forceId] = new Patrol(realm, chosen.Value, nowTick, solo);
        return chosen;
    }

    /// <summary>The frontier zone with the fewest bots on their own (a tie is drawn at random): they spread over the twelve zones and have no limit per zone.</summary>
    public static PatrolZone ChooseSoloZone(IReadOnlyDictionary<PatrolZone, int> counts, Random random)
    {
        PatrolZone[] zones = AllZones.ToArray();
        int fewest = zones.Min(zone => counts.GetValueOrDefault(zone));
        PatrolZone[] least = zones.Where(zone => counts.GetValueOrDefault(zone) == fewest).ToArray();
        return least[random.Next(least.Length)];
    }

    /// <summary>The first tier with a zone under the limit: tiers 1 and 2 take the least used zone (the first of the order on a tie), tier 3 a random one.</summary>
    public static PatrolZone? ChooseZone(IReadOnlyDictionary<PatrolZone, int> counts, Random random)
    {
        foreach (PatrolZone[] tier in new[] { PortalZones, BorderingZones })
        {
            PatrolZone? best = null;
            foreach (PatrolZone zone in tier)
                if (counts.GetValueOrDefault(zone) < MaximumForcesPerZone &&
                    (!best.HasValue || counts.GetValueOrDefault(zone) < counts.GetValueOrDefault(best.Value)))
                    best = zone;
            if (best.HasValue)
                return best;
        }
        PatrolZone[] open = OtherZones.Where(zone => counts.GetValueOrDefault(zone) < MaximumForcesPerZone).ToArray();
        return open.Length == 0 ? null : open[random.Next(open.Length)];
    }

    /// <summary>The patrol region a force already has (null when it has none); it never assigns one.</summary>
    public static ushort? PatrolRegionOf(string forceId) => PatrolZoneOf(forceId)?.Region;

    /// <summary>The patrol zone a force already has (null when it has none); it never assigns one.</summary>
    public static PatrolZone? PatrolZoneOf(string forceId) =>
        !string.IsNullOrEmpty(forceId) && Patrols.TryGetValue(forceId, out Patrol known) ? known.Zone : null;

    /// <summary>The group (or force) is over: its zone is free again for the next one.</summary>
    public static void Release(string forceId) => Patrols.TryRemove(forceId, out _);

    /// <summary>True when the force patrols this point: inside its own zone. False when it has no zone; any point when the zones are not known.</summary>
    public static bool IsPatrolPoint(string forceId, eRealm realm, long nowTick, ushort regionId, int x, int y)
    {
        if (ZonesOf(regionId) == null)
            return true;
        PatrolZone? zone = PatrolZoneFor(forceId, realm, nowTick);
        return zone.HasValue && zone.Value.Region == regionId && WorldMgr.GetRegion(regionId)?.GetZone(x, y)?.ID == zone.Value.Zone;
    }

    /// <summary>
    /// Owner 2026-11-10: true when the zones are known and every one already holds <see cref="MaximumForcesPerZone"/> groups of the
    /// realm, so the force has no patrol. It asks for a zone as a patrol would. False when the zones are not known (nothing is restricted).
    /// </summary>
    public static bool HasNoPatrol(string forceId, eRealm realm, long nowTick) =>
        (ZonesOf(1) != null || ZonesOf(100) != null || ZonesOf(200) != null) && PatrolZoneFor(forceId, realm, nowTick) == null;

    /// <summary>The zone ids of a region's portal keeps; null when none can be read.</summary>
    private static HashSet<ushort> ZonesOf(ushort regionId)
    {
        if (regionId is not (1 or 100 or 200))
            return null;
        if (Cache.TryGetValue(regionId, out HashSet<ushort> known))
            return known;
        Region region = WorldMgr.GetRegion(regionId);
        IEnumerable<DOL.GS.Keeps.AbstractGameKeep> keeps = null;
        try { keeps = GameServer.Instance == null ? null : GameServer.KeepManager?.GetKeepsOfRegion(regionId); }
        catch (System.Exception) { keeps = null; } // no running server (unit tests): nothing is restricted
        if (region == null || keeps == null)
            return null;
        HashSet<ushort> zones = keeps.Where(keep => keep.IsPortalKeep)
            .Select(keep => region.GetZone(keep.X, keep.Y)?.ID).Where(id => id.HasValue).Select(id => id.Value).ToHashSet();
        if (zones.Count == 0)
            return null;
        Cache[regionId] = zones;
        return zones;
    }
}
