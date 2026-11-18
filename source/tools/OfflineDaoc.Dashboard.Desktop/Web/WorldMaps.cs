#nullable enable
using System.Collections.Generic;
using System.Linq;
namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>A zone of the world: its place in the region's grid of blocks (a block is 8,192 units, a zone is 8 by 8 blocks).</summary>
internal sealed record ZoneInfo(int ZoneId, int RegionId, string Name, int OffsetX, int OffsetY, int Width, int Height);

/// <summary>A keep's place in the world; the zones that hold keeps are the frontier.</summary>
internal sealed record KeepSpot(int RegionId, int X, int Y);

/// <summary>A bot or a player to place on a map.</summary>
internal sealed record PlacedThing(string Kind, string Name, string Realm, string ClassName, int Level, bool IsAlive, int RegionId, int X, int Y);

/// <summary>One map: the zones it draws (the client's zone images side by side) and where its corner is in the region's grid.</summary>
internal sealed record WorldMap(string Id, string Kind, string Realm, string Title, IReadOnlyList<ZoneInfo> Zones)
{
    /// <summary>The corner of the drawing, in blocks.</summary>
    public int OriginX => Zones.Min(zone => zone.OffsetX);
    public int OriginY => Zones.Min(zone => zone.OffsetY);

    /// <summary>The size of the drawing, in blocks.</summary>
    public int Columns => Zones.Max(zone => zone.OffsetX + zone.Width) - OriginX;
    public int Rows => Zones.Max(zone => zone.OffsetY + zone.Height) - OriginY;
}

/// <summary>
/// The maps of the web dashboard (owner 2026-11-18): for each realm its frontier, its classic zones and its Shrouded Isles zones, and the
/// other places (dungeons, cities) that have somebody in them. A bot is shown on the map of the zone it stands in.
/// </summary>
internal static class WorldMaps
{
    /// <summary>Units in a block of the region's grid.</summary>
    public const double BlockUnits = 8192;

    private static readonly (string Realm, int Region, int SiRegion)[] Realms =
    [
        ("Albion", 1, 51), ("Midgard", 100, 151), ("Hibernia", 200, 181),
    ];

    public static bool IsRealmRegion(int regionId) => Realms.Any(realm => realm.Region == regionId || realm.SiRegion == regionId);

    private static bool Holds(ZoneInfo zone, int regionId, double blockX, double blockY) =>
        zone.RegionId == regionId && blockX >= zone.OffsetX && blockX < zone.OffsetX + zone.Width &&
        blockY >= zone.OffsetY && blockY < zone.OffsetY + zone.Height;

    /// <summary>The three maps of each realm: frontier, classic and Shrouded Isles (a map is left out when it would have no zone).</summary>
    public static IReadOnlyList<WorldMap> Realm(IReadOnlyList<ZoneInfo> zones, IReadOnlyList<KeepSpot> keeps)
    {
        var maps = new List<WorldMap>();
        foreach ((string realm, int region, int siRegion) in Realms)
        {
            List<ZoneInfo> main = zones.Where(zone => zone.RegionId == region).OrderBy(zone => zone.ZoneId).ToList();
            List<ZoneInfo> frontier = main.Where(zone => keeps.Any(keep => keep.RegionId == region &&
                Holds(zone, region, keep.X / BlockUnits, keep.Y / BlockUnits))).ToList();
            List<ZoneInfo> classic = main.Except(frontier).ToList();
            List<ZoneInfo> shrouded = zones.Where(zone => zone.RegionId == siRegion).OrderBy(zone => zone.ZoneId).ToList();
            AddIfAny(maps, $"{realm.ToLowerInvariant()}-frontier", "frontier", realm, $"{realm} frontier", frontier);
            AddIfAny(maps, $"{realm.ToLowerInvariant()}-classic", "classic", realm, $"{realm} classic zones", classic);
            AddIfAny(maps, $"{realm.ToLowerInvariant()}-si", "si", realm, $"{realm} Shrouded Isles", shrouded);
        }
        return maps;
    }

    private static void AddIfAny(List<WorldMap> maps, string id, string kind, string realm, string title, List<ZoneInfo> zones)
    {
        if (zones.Count > 0) maps.Add(new WorldMap(id, kind, realm, title, zones));
    }

    /// <summary>The other places that hold somebody: one map per region that is not a realm's own, with every zone it has.</summary>
    public static IReadOnlyList<WorldMap> Places(IReadOnlyList<ZoneInfo> zones, IEnumerable<PlacedThing> things)
    {
        var maps = new List<WorldMap>();
        foreach (int region in things.Select(thing => thing.RegionId).Distinct().Where(id => !IsRealmRegion(id)).OrderBy(id => id))
        {
            List<ZoneInfo> inRegion = zones.Where(zone => zone.RegionId == region).OrderBy(zone => zone.ZoneId).ToList();
            if (inRegion.Count == 0) continue;
            string title = string.Join(" / ", inRegion.Select(zone => zone.Name).Distinct());
            maps.Add(new WorldMap($"place-{region}", "place", string.Empty, title, inRegion));
        }
        return maps;
    }

    /// <summary>The place of a thing on a map, in blocks from the drawing's corner, or null when it stands in none of the map's zones.</summary>
    public static (double Column, double Row)? Position(WorldMap map, PlacedThing thing)
    {
        double blockX = thing.X / BlockUnits, blockY = thing.Y / BlockUnits;
        if (!map.Zones.Any(zone => Holds(zone, thing.RegionId, blockX, blockY)))
            return null;
        return (blockX - map.OriginX, blockY - map.OriginY);
    }
}
