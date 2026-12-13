using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Numerics;
using DOL.GS.Keeps;
using DOL.GS.Scripts;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// Owner 2026-12-08: every RvR army musters around a placeholder NPC (<see cref="ArmyMusterMarker"/>) outside a keep: the opening
/// muster of a siege or raid outside the realm's portal keep (enemy frontier) or border keep (home frontier, on the frontier side),
/// and the relic raid's regroup outside the relic keep. The place is computed once, 2000 units out from the keep's outer gate on
/// the line from the keep's centre through it, put on reachable ground and saved as the NPC; after that the NPC's position is
/// used, also when a GM moved it. The groups stand on a tight spiral around it (<see cref="SpiralPost"/>).
/// </summary>
public static class ArmyMusterPoints
{
    private static readonly Logger Log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

    public const string PackagePrefix = "ArmyMuster:";

    /// <summary>How far outside the keep's outer gate the muster lies.</summary>
    public const float GateDistance = 2000f;

    /// <summary>
    /// Spiral step: post i lies SpiralSpacing * sqrt(i + 1) from the centre, i * 137.508 degrees round it. Two posts are then at least
    /// 208 units apart (a group's formation ring is about 180 units across): no overlap, yet close; 10 groups fit in 411 units.
    /// </summary>
    public const float SpiralSpacing = 130f;

    public const double GoldenAngleDegrees = 137.508;

    /// <summary>
    /// One muster place: its key, its keep's centre, and the outer gate (null: straight north of the centre). Owner 2026-12-11
    /// (dragon raid C4): a site with a fixed point is placed exactly there (the owner's coordinates), not computed from a gate.
    /// </summary>
    public sealed record Site(string Key, string Name, ushort Region, eRealm Realm, Vector3 Center, Vector3? Gate, Vector3? Fixed = null);

    // Verified in the database 2026-12-08: each portal keep has two gates on one line from its centre; the farther is the outer one.
    private static readonly Site[] PortalSites =
    [
        new("portal-albion-200", "the Albion portal keep in Emain Macha", 200, eRealm.Albion, new(475844, 343696, 4080), new(474816, 343055, 4131)),
        new("portal-midgard-200", "the Midgard portal keep in Emain Macha", 200, eRealm.Midgard, new(474129, 295207, 3871), new(473508, 296058, 3848)),
        new("portal-albion-100", "the Albion portal keep in Odin's Gate", 100, eRealm.Albion, new(596372, 631373, 5968), new(596693, 630282, 6038)),
        new("portal-hibernia-100", "the Hibernia portal keep in Odin's Gate", 100, eRealm.Hibernia, new(596157, 581610, 6031), new(596840, 582271, 6016)),
        new("portal-midgard-1", "the Midgard portal keep at Hadrian's Wall", 1, eRealm.Midgard, new(655269, 293142, 4879), new(654562, 293915, 4859)),
        new("portal-hibernia-1", "the Hibernia portal keep at Hadrian's Wall", 1, eRealm.Hibernia, new(605589, 293789, 4839), new(606557, 294445, 4824)),
    ];

    // Owner 2026-12-08: a border keep's muster lies on the frontier side. Castle Sauvage gate 11020502 (north, Forest Sauvage; the south
    // gate leads to Camelot Hills), Svasud Faste gate 111161301 (north, Uppland; the other leads to the Vale of Mularn). Druim Ligen has
    // no gate on the frontier side in the database: its muster lies straight north, towards the Cruachan Gorge border.
    private static readonly Site[] BorderSites =
    [
        new("border-albion", "Castle Sauvage", 1, eRealm.Albion, new(585085, 477504, 2600), new(585296, 476182, 2600)),
        new("border-midgard", "Svasud Faste", 100, eRealm.Midgard, new(766235, 669173, 5736), new(766382, 668602, 5736)),
        new("border-hibernia", "Druim Ligen", 200, eRealm.Hibernia, new(333229, 419539, 5336), null),
    ];

    // Owner 2026-12-11 (dragon raid C4): the dragon raid's muster at the realm's inland hub and its post before the dragon's lair,
    // at the owner's coordinates (/gloc in game). The front lies 3,850 to 5,700 units from the lair, the march 73,000 to 99,000.
    private static readonly Site[] DragonSites =
    [
        Fixed("dragon-muster-albion", "Yarley's Farm", 1, eRealm.Albion, new(372962, 678352, 5751)),
        Fixed("dragon-front-albion", "before Golestandt's lair", 1, eRealm.Albion, new(390975, 749650, 372)),
        Fixed("dragon-muster-midgard", "West Skona", 100, eRealm.Midgard, new(711526, 919086, 5032)),
        Fixed("dragon-front-midgard", "before Gjalpinulva's lair", 100, eRealm.Midgard, new(712974, 1017781, 2840)),
        Fixed("dragon-muster-hibernia", "Innis Carthaig", 200, eRealm.Hibernia, new(340953, 721407, 4632)),
        Fixed("dragon-front-hibernia", "before Cuuldurach's lair", 200, eRealm.Hibernia, new(412233, 705038, 2760)),
        // Owner 2026-12-13: a second marker inside each lair, so the army enters and waits there
        // instead of stopping outside. The points are the owner's /gloc coordinates.
        Fixed("dragon-inner-albion", "inside Golestandt's lair", 1, eRealm.Albion, new(392187, 754205, 200)),
        Fixed("dragon-inner-midgard", "inside Gjalpinulva's lair", 100, eRealm.Midgard, new(708765, 1019948, 2872)),
        Fixed("dragon-inner-hibernia", "inside Cuuldurach's lair", 200, eRealm.Hibernia, new(407297, 705990, 2760)),
    ];

    private static Site Fixed(string key, string name, ushort region, eRealm realm, Vector3 at) => new(key, name, region, realm, at, null, at);

    /// <summary>Owner 2026-12-11 (dragon raid C4): where a realm's dragon raid musters (its inland hub); null for no realm.</summary>
    public static Site DragonMusterSite(eRealm realm) => DragonSites.FirstOrDefault(site => site.Realm == realm && site.Key.StartsWith("dragon-muster-", StringComparison.Ordinal));

    /// <summary>Owner 2026-12-11 (dragon raid C4): where a realm's dragon raid waits before the lair; null for no realm.</summary>
    public static Site DragonFrontSite(eRealm realm) => DragonSites.FirstOrDefault(site => site.Realm == realm && site.Key.StartsWith("dragon-front-", StringComparison.Ordinal));

    /// <summary>Owner 2026-12-13: where the army enters and waits inside the lair, before the engage; null for no realm.</summary>
    public static Site DragonInnerSite(eRealm realm) => DragonSites.FirstOrDefault(site => site.Realm == realm && site.Key.StartsWith("dragon-inner-", StringComparison.Ordinal));

    /// <summary>The first place of a site before any mesh work: its fixed point, else the computed point out from its gate. Pure.</summary>
    public static Vector3 WantedPoint(Site site) => site.Fixed ?? DefaultPoint(site.Center, site.Gate);

    private static readonly ConcurrentDictionary<string, ArmyMusterMarker> Markers = new(StringComparer.Ordinal);
    private static bool _ensured;

    public static string PackageId(string key) => PackagePrefix + key;

    internal static void Register(ArmyMusterMarker marker)
    {
        if (marker?.PackageID?.StartsWith(PackagePrefix, StringComparison.Ordinal) == true)
            Markers[marker.PackageID.Substring(PackagePrefix.Length)] = marker;
    }

    internal static void Unregister(ArmyMusterMarker marker)
    {
        if (marker?.PackageID?.StartsWith(PackagePrefix, StringComparison.Ordinal) == true)
            Markers.TryRemove(new(marker.PackageID.Substring(PackagePrefix.Length), marker));
    }

    /// <summary>The first computed place: GateDistance out from the gate on the line from the centre (north of the centre without a gate). Pure.</summary>
    public static Vector3 DefaultPoint(Vector3 center, Vector3? gate)
    {
        if (gate is not { } door)
            return center with { Y = center.Y - GateDistance };
        Vector2 outward = new(door.X - center.X, door.Y - center.Y);
        if (outward.LengthSquared() < 1f)
            return center with { Y = center.Y - GateDistance };
        outward = Vector2.Normalize(outward);
        return new(door.X + outward.X * GateDistance, door.Y + outward.Y * GateDistance, door.Z);
    }

    /// <summary>The post of the group with muster index <paramref name="index"/> on the tight spiral round the centre. Pure.</summary>
    public static Vector3 SpiralPost(Vector3 center, int index)
    {
        index = Math.Max(0, index);
        double angle = index * GoldenAngleDegrees * Math.PI / 180d;
        float radius = SpiralSpacing * MathF.Sqrt(index + 1);
        return new(center.X + (float)Math.Cos(angle) * radius, center.Y + (float)Math.Sin(angle) * radius, center.Z);
    }

    /// <summary>The site of a realm's opening muster for a target in that region: the portal keep, or at home the border keep.</summary>
    public static Site OpeningSite(eRealm realm, ushort targetRegion)
    {
        var passage = AutonomousFrontierTransport.Destination(realm, targetRegion);
        if (passage != null && passage.Medallion != "home_necklace")
            return PortalSites.FirstOrDefault(site => site.Realm == realm && site.Region == passage.Region);
        return BorderSite(realm);
    }

    public static Site BorderSite(eRealm realm) => BorderSites.FirstOrDefault(site => site.Realm == realm);

    /// <summary>The relic raid's regroup site outside a relic keep: its gate 1 (the gate the old regroup point used).</summary>
    public static Site RelicKeepSite(AbstractGameKeep keep)
    {
        if (keep == null) return null;
        GameKeepDoor gate = keep.Doors.Values.OfType<GameKeepDoor>().FirstOrDefault(d => d.DoorId % 100 == 1);
        return new($"relic-keep-{keep.KeepID}", $"outside {keep.Name}", keep.Region, keep.OriginalRealm,
            new(keep.X, keep.Y, keep.Z), gate != null ? new Vector3(gate.X, gate.Y, gate.Z) : null);
    }

    /// <summary>The muster centre of a site: its placeholder's position, or (until it exists) the computed place.</summary>
    public static Vector3 Position(Site site)
    {
        if (site == null) return default;
        if (Markers.TryGetValue(site.Key, out ArmyMusterMarker marker) && marker.ObjectState == GameObject.eObjectState.Active &&
            marker.CurrentRegionID == site.Region)
            return new(marker.X, marker.Y, marker.Z);
        return Place(site);
    }

    /// <summary>The site's placeholder position when it is in the world (a lookup, no mesh work); else false.</summary>
    public static bool TryPlaced(Site site, out Vector3 at)
    {
        at = default;
        if (site == null || !Markers.TryGetValue(site.Key, out ArmyMusterMarker marker) ||
            marker.ObjectState != GameObject.eObjectState.Active || marker.CurrentRegionID != site.Region)
            return false;
        at = new(marker.X, marker.Y, marker.Z);
        return true;
    }

    /// <summary>
    /// Owner 2026-12-08: "l'esercito deve arrivare al army muster point". A relic raid's army marches to the relic keep's muster
    /// placeholder and has arrived when its leader is within <see cref="AutonomousRvrEventLayer.RaidLegMusterRadius"/> of it;
    /// without a placeholder, and for every other siege, the keep itself with the keep's arrival radius. Pure.
    /// </summary>
    public static (Vector3 At, int Radius) MarchArrival(bool relicRaidSiege, Vector3? marker, Vector3 keepCentre, int keepRadius) =>
        relicRaidSiege && marker is { } at ? (at, AutonomousRvrEventLayer.RaidLegMusterRadius) : (keepCentre, keepRadius);

    /// <summary>The computed place put on the mesh and proven reachable from the site's borders; the raw point without a mesh.</summary>
    private static Vector3 Place(Site site)
    {
        // Owner 2026-12-11 (dragon raid C4): the owner stood on this point; it is used as it is.
        if (site.Fixed is { } at)
            return at;
        Vector3 wanted = DefaultPoint(site.Center, site.Gate);
        Region region = WorldMgr.GetRegion(site.Region);
        Zone zone = region?.GetZone((int)wanted.X, (int)wanted.Y);
        IPathfindingMgr nav = PathfindingProvider.Instance;
        if (zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone))
            return wanted;
        Vector3 floor = nav.GetClosestPoint(zone, wanted, 256, 256, 1500, nav.DefaultFilters) ?? wanted;
        return AutonomousReachablePost.ResolveFromBorders(nav, region, zone, site.Realm, site.Center, floor);
    }

    /// <summary>
    /// Once after start, from the coordinator's serial tick: every site without its placeholder gets one, at the computed place,
    /// saved to the database. A GM-moved placeholder is never replaced.
    /// </summary>
    public static void Pulse()
    {
        if (_ensured) return;
        _ensured = true;
        try
        {
            var sites = PortalSites.Concat(BorderSites).Concat(DragonSites).ToList();
            foreach (ushort regionId in new ushort[] { 1, 100, 200 })
                foreach (AbstractGameKeep keep in GameServer.KeepManager.GetKeepsOfRegion(regionId).Where(k => k.IsRelic))
                    if (RelicKeepSite(keep) is { } site) sites.Add(site);
            foreach (Site site in sites)
                if (!Markers.ContainsKey(site.Key))
                    Create(site);
        }
        catch (Exception exception)
        {
            Log.Error("ARMY_MUSTER_MARKER placing failed", exception);
        }
    }

    private static void Create(Site site)
    {
        Region region = WorldMgr.GetRegion(site.Region);
        if (region == null) return;
        Vector3 place = Place(site);
        var marker = new ArmyMusterMarker
        {
            X = (int)place.X,
            Y = (int)place.Y,
            Z = (int)place.Z,
            CurrentRegion = region,
            Heading = 0,
            Level = 1,
            Realm = site.Realm,
            Name = ArmyMusterMarker.DisplayName,
            GuildName = string.Empty,
            Model = 63,
            Size = 50,
            PackageID = PackageId(site.Key),
            LoadedFromScript = false,
        };
        if (!marker.AddToWorld())
        {
            Log.Warn($"ARMY_MUSTER_MARKER key={site.Key} not added to the world at {(int)place.X},{(int)place.Y},{(int)place.Z}");
            return;
        }
        marker.SaveIntoDatabase();
        Log.Info($"ARMY_MUSTER_MARKER_PLACED key={site.Key} site=\"{site.Name}\" region={site.Region} at={(int)place.X},{(int)place.Y},{(int)place.Z} " +
                 $"wanted={(int)WantedPoint(site).X},{(int)WantedPoint(site).Y} gate={(site.Fixed.HasValue ? "fixed point" : site.Gate.HasValue ? "outer gate" : "none (north)")}");
    }
}
